using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Softwareschmiede.Orchestrator.Pull;

/// <summary>
/// Alarmierungs-Brücke: Das Betriebstagebuch ist die Wahrheit, aber eine Datei liest
/// niemand — ein Alarm, der niemanden erreicht, ist keiner. Dieser Dienst verfolgt das
/// Tagebuch kontinuierlich und meldet neue error-Einträge als enthaltsame Wecker
/// (Komponente, Ereignis, Zeitpunkt — keine Infrastrukturdetails, keine Payloads) an das
/// dedizierte Alarm-Issue. Der GitHub-API-Pfad ist bewusst unabhängig von der überwachten
/// Kette: Selbst wenn Server oder Webhook-Strecke tot sind, kommt der Wecker an.
///
/// Aggregation: je Komponente+Ereignis wird höchstens ein Wecker pro Stunde abgesetzt;
/// Wiederholungen im Fenster werden gezählt und im Wecker benannt — kein Kommentar-Echo.
/// </summary>
public sealed class DiaryAlertForwarderService(
    ILogger<DiaryAlertForwarderService> logger,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    OperationsDiary diary,
    ComponentHealthRegistry components) : BackgroundService
{
    private static readonly TimeSpan ScanIntervall = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AggregationsFenster = TimeSpan.FromHours(1);
    private static readonly string DiaryDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Softwareschmiede.Orchestrator",
        "diary");

    private const string Repository = "martin-stromberg/Sample-Calculator";
    private const int AlarmIssueNumber = 5;

    private readonly Dictionary<string, (DateTimeOffset LetzterVersand, int Unterdrueckte)> aggregationsstand = new();
    private long position;
    private string aktuelleDatei = string.Empty;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        components.Register("alarmweg");
        var tokenFilePath = configuration["Canary:GitHubTokenFilePath"]
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Softwareschmiede.Orchestrator", "secrets", "github-canary-token.txt");

        string gitHubToken;
        try
        {
            gitHubToken = (await File.ReadAllTextAsync(tokenFilePath, stoppingToken).ConfigureAwait(false)).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteDiary("error", "alarmweg", "token-unlesbar", new { fehler = ex.Message });
            logger.LogError(ex, "GitHub-Token nicht lesbar — Alarmweg deaktiviert.");
            return;
        }

        // Startposition: ans Ende der heutigen Datei — nur NEUE Fehler werden gemeldet.
        // Fehler während der eigenen Nichtlaufzeit gehen damit nicht in die Alarmierung ein;
        // der Wiederanlauf selbst ist hingegen im Tagebuch belegt.
        var startDatei = AktuelleTagebuchdatei();
        if (File.Exists(startDatei))
            position = new FileInfo(startDatei).Length;
        aktuelleDatei = startDatei;

        WriteDiary("info", "alarmweg", "start", new { ziel = $"{Repository}#{AlarmIssueNumber}" });

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ScanAsync(gitHubToken, stoppingToken).ConfigureAwait(false);
                components.MarkHealthy("alarmweg");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                WriteDiary("error", "alarmweg", "scan-fehler", new { fehler = ex.Message });
                logger.LogWarning(ex, "Alarmweg: Fehler im Scan-Zyklus.");
            }

            await Task.Delay(ScanIntervall, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ScanAsync(string gitHubToken, CancellationToken cancellationToken)
    {
        var datei = AktuelleTagebuchdatei();
        if (!File.Exists(datei))
            return;

        // Tagesrotation: bei Datumswechsel auf die neue Datei umstellen.
        if (!string.Equals(datei, aktuelleDatei, StringComparison.OrdinalIgnoreCase))
        {
            aktuelleDatei = datei;
            position = 0;
        }

        var laenge = new FileInfo(datei).Length;
        if (laenge <= position)
            return;

        string neuerInhalt;
        using (var stream = new FileStream(datei, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            stream.Seek(position, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            neuerInhalt = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            position = stream.Position;
        }

        foreach (var zeile in neuerInhalt.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string? component = null;
            string? eventName = null;
            try
            {
                using var document = JsonDocument.Parse(zeile);
                var root = document.RootElement;
                if (!root.TryGetProperty("level", out var level) || level.GetString() != "error")
                    continue;
                component = root.TryGetProperty("component", out var c) ? c.GetString() : null;
                eventName = root.TryGetProperty("event", out var e) ? e.GetString() : null;
            }
            catch (JsonException)
            {
                continue;
            }

            if (component is null || eventName is null)
                continue;
            // Der eigene Scan-Fehler darf nicht in die Alarmierung — er würde bei
            // anhaltendem Problem das Issue fluten und ist ohnehin nur lokal diagnostizierbar.
            if (component == "alarmweg")
                continue;

            await MeldeAsync(gitHubToken, component, eventName, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task MeldeAsync(string gitHubToken, string component, string eventName, CancellationToken cancellationToken)
    {
        var schluessel = $"{component}/{eventName}";
        var jetzt = DateTimeOffset.UtcNow;
        if (aggregationsstand.TryGetValue(schluessel, out var stand) && jetzt - stand.LetzterVersand < AggregationsFenster)
        {
            aggregationsstand[schluessel] = (stand.LetzterVersand, stand.Unterdrueckte + 1);
            return;
        }

        var unterdrueckte = aggregationsstand.TryGetValue(schluessel, out var vorher) ? vorher.Unterdrueckte : 0;
        var text = $"[orchestrator-alarm] komponente={component} ereignis={eventName} utc={jetzt:O}"
            + (unterdrueckte > 0 ? $" wiederholungen-seit-letztem-alarm={unterdrueckte}" : string.Empty)
            + " — Wecker ohne Details: Diagnose im Betriebstagebuch auf dem Arbeitsrechner.";

        using var client = httpClientFactory.CreateClient("github-alarme");
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://api.github.com/repos/{Repository}/issues/{AlarmIssueNumber}/comments");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", gitHubToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd("softwareschmiede-orchestrator-alarmweg/1.0");
        request.Content = JsonContent.Create(new { body = text });

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            aggregationsstand[schluessel] = (jetzt, 0);
            WriteDiary("info", "alarmweg", "alarm-zugestellt", new { komponente = component, ereignis = eventName, unterdrueckteWiederholungen = unterdrueckte });
        }
        else
        {
            WriteDiary("error", "alarmweg", "alarm-versand-fehlgeschlagen", new { komponente = component, ereignis = eventName, status = (int)response.StatusCode });
        }
    }

    private static string AktuelleTagebuchdatei()
        => Path.Combine(DiaryDirectory, $"diary-{DateTimeOffset.UtcNow:yyyy-MM-dd}.jsonl");

    private void WriteDiary(string level, string component, string eventName, object? data)
    {
        if (diary.TryWrite(level, component, eventName, data, out var error))
            components.MarkHealthy("diary");
        else
            components.MarkFailed("diary", error);
    }
}
