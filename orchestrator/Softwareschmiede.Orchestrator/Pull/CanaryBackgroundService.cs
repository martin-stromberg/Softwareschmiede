using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Softwareschmiede.Orchestrator.Ingestion;

namespace Softwareschmiede.Orchestrator.Pull;

/// <summary>
/// Kanarien-End-to-end-Sonden (verbindlicher Bestandteil der Schicht a): Die Anwendung
/// kommentiert stündlich über die GitHub-API das dedizierte Sonden-Issue und misst die
/// Durchlaufzeit vom Absenden bis zum Eintreffen der eigenen Sonde im Pull-Strom. Der
/// Pull-Herzschlag allein bewiese nur, dass der Pull-Endpunkt antwortet — nicht, dass
/// serverseitig Webhooks eingehen; genau dieses Glied war der Erzeuger des 36h-Blackouts.
///
/// Selbstauslösung statt externem Trigger: Ein separater Auslöser würde die
/// Überwachungsfrage nur verschieben. Die Sonde sitzt in derselben Komponente, deren
/// Lebendigkeit ohnehin über Prozess-Herzschlag und Status-Schnittstelle überwacht wird.
/// </summary>
public sealed class CanaryBackgroundService(
    ILogger<CanaryBackgroundService> logger,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    OperationsDiary diary,
    ComponentHealthRegistry components,
    IngestionStore store) : BackgroundService
{
    private static readonly TimeSpan PostKadenz = TimeSpan.FromHours(1);
    private static readonly TimeSpan RueckkehrToleranz = TimeSpan.FromHours(3);
    private static readonly TimeSpan DurchlaufWarnschwelle = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ScanIntervall = TimeSpan.FromMinutes(1);

    private readonly HashSet<long> alarmierteSonden = new();

    private const string Repository = "martin-stromberg/Sample-Calculator";
    private const int IssueNumber = 4;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        components.Register("canary");
        var tokenFilePath = configuration["Canary:GitHubTokenFilePath"]
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Softwareschmiede.Orchestrator", "secrets", "github-canary-token.txt");

        string? gitHubToken = null;
        try
        {
            gitHubToken = (await File.ReadAllTextAsync(tokenFilePath, stoppingToken).ConfigureAwait(false)).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteDiary("error", "canary", "token-unlesbar", new { datei = tokenFilePath, fehler = ex.Message });
            logger.LogError(ex, "GitHub-Token für Kanarien nicht lesbar — Sonden deaktiviert.");
            return;
        }

        WriteDiary("info", "canary", "start", new { issue = $"{Repository}#{IssueNumber}" });
        var naechsterPost = DateTimeOffset.UtcNow; // erste Sonde sofort

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // 1. Fällige Sonde absenden
                if (DateTimeOffset.UtcNow >= naechsterPost)
                {
                    await PostCanaryAsync(gitHubToken, stoppingToken).ConfigureAwait(false);
                    naechsterPost = DateTimeOffset.UtcNow + PostKadenz;
                }

                // 2. Rückkehr-Vervollständigung
                foreach (var (lauf, roundtrip) in store.CompleteReturnedCanaries())
                {
                    var langsam = roundtrip > DurchlaufWarnschwelle.TotalSeconds;
                    WriteDiary(langsam ? "warn" : "info", "canary", "sonde-rueckkehr", new
                    {
                        lauf,
                        durchlaufSekunden = Math.Round(roundtrip, 1),
                        ueberWarnschwelle = langsam,
                    });
                    if (langsam)
                    {
                        logger.LogWarning("Kanarien-Sonde {Lauf} Durchlaufzeit {Sekunden}s über der Warnschwelle.", lauf, roundtrip);
                    }
                }

                // 3. Überfällige Sonden — das blackout-erzeugende Glied bekommt seine Stimme
                var alarmInDiesemZyklus = false;
                foreach (var (lauf, alter) in store.GetOverdueCanaries(RueckkehrToleranz))
                {
                    if (!alarmierteSonden.Add(lauf))
                        continue; // bereits gemeldet — das Tagebuch ist kein Minuten-Echo
                    alarmInDiesemZyklus = true;
                    WriteDiary("error", "canary", "sonde-ausgeblieben", new
                    {
                        lauf,
                        alterMinuten = Math.Round(alter.TotalMinutes, 0),
                        meldung = "Kanarien-Sonde nicht zurückgekehrt: serverseitige Ingestion oder Webhook-Zustellung unterbrochen (Pull-Endpunkt kann weiterhin antworten) — Zustellung im Server-Adminbereich und Server-Protokoll prüfen.",
                    });
                    components.MarkFailed("canary", $"Sonde {lauf} seit {alter.TotalMinutes:F0} min ausstehend");
                }

                if (!alarmInDiesemZyklus)
                    components.MarkHealthy("canary");
                await Task.Delay(ScanIntervall, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                WriteDiary("error", "canary", "sondenfehler", new { fehler = ex.Message });
                logger.LogWarning(ex, "Kanarien-Dienst: Fehler im Zyklus, nächster Versuch in einer Minute.");
                await Task.Delay(ScanIntervall, stoppingToken).ConfigureAwait(false);
            }
        }

        WriteDiary("info", "canary", "stop", new { });
    }

    private async Task PostCanaryAsync(string gitHubToken, CancellationToken cancellationToken)
    {
        var lauf = store.GetLatestCanaryLauf() + 1;
        var postedUtc = DateTimeOffset.UtcNow;
        var body = $"[kanarien-sonde] lauf={lauf} utc={postedUtc:O}";

        using var client = httpClientFactory.CreateClient("github-canary");
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://api.github.com/repos/{Repository}/issues/{IssueNumber}/comments");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", gitHubToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd("softwareschmiede-orchestrator-canary/1.0");
        request.Content = JsonContent.Create(new { body });

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            WriteDiary("error", "canary", "post-fehlgeschlagen", new { lauf, status = (int)response.StatusCode });
            logger.LogWarning("Kanarien-Post {Lauf} fehlgeschlagen: HTTP {Status}", lauf, (int)response.StatusCode);
            return;
        }

        store.RecordCanaryPost(lauf, postedUtc);
        WriteDiary("info", "canary", "sonde-abgesendet", new { lauf, utc = postedUtc });
    }

    private void WriteDiary(string level, string component, string eventName, object? data)
    {
        if (diary.TryWrite(level, component, eventName, data, out var error))
            components.MarkHealthy("diary");
        else
            components.MarkFailed("diary", error);
    }
}
