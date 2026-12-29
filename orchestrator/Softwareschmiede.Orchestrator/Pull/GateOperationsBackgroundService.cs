using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Softwareschmiede.Orchestrator.Ingestion;

namespace Softwareschmiede.Orchestrator.Pull;

/// <summary>
/// Gatter-Betrieb der Schicht (a), zwei Aufgaben in einem Dienst:
///
/// 1. **Laststeuerung (N4):** Das Gatter verlangt eine Mindestereigniszahl in mindestens
///    drei Arten — die zuverlässige Quelle ist die Maschine selbst, nicht die Anwesenheit
///    eines Agenten. Rotation je Zyklus: neue Testausgabe öffnen (opened), die vorige
///    zuweisen (assigned), die vorvorige schließen (closed). Ab dem zweiten Zyklus fallen
///    so alle drei Arten je Zyklus an. Die Testausgaben sind als Infrastruktur markiert.
///
/// 2. **Gatter-Uhr mit Selbsterinnerung:** Erinnerungen auf Nutzergedächtnis oder Kalender
///    sind die fragile Konstruktion, die dieses Projekt abreißt. Die Maschine kennt das
///    Gatter-Ende — also veröffentlicht sie bei Erreichen den Datenstand des Fensters
///    selbständig am Berichts-Issue, wo die Benachrichtigung den Nutzer von selbst erreicht.
///    Der Bericht ist Rohmaterial; die Auswertung erfolgt in der Gatter-Session.
/// </summary>
public sealed class GateOperationsBackgroundService(
    ILogger<GateOperationsBackgroundService> logger,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    OperationsDiary diary,
    ComponentHealthRegistry components,
    IngestionStore store) : BackgroundService
{
    private static readonly TimeSpan LastKadenz = TimeSpan.FromHours(6);
    private const string Repository = "martin-stromberg/Sample-Calculator";
    private const int BerichtsIssueNumber = 6;
    private const string AssigneeLogin = "martin-stromberg";

    private readonly List<int> offeneTestausgaben = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        components.Register("gatterbetrieb");
        var tokenFilePath = configuration["Canary:GitHubTokenFilePath"]
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Softwareschmiede.Orchestrator", "secrets", "github-canary-token.txt");
        var gatterEndeText = configuration["Gate:EndUtc"] ?? "2026-12-31T09:30:00Z";
        var gatterEnde = DateTimeOffset.Parse(gatterEndeText, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal);

        string gitHubToken;
        try
        {
            gitHubToken = (await File.ReadAllTextAsync(tokenFilePath, stoppingToken).ConfigureAwait(false)).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteDiary("error", "gatterbetrieb", "token-unlesbar", new { fehler = ex.Message });
            return;
        }

        WriteDiary("info", "gatterbetrieb", "start", new { gatterEnde });

        // Wartezeit-Ansage (Nutzerpraxis): einmal je Gatter durable markiert ans Berichts-Issue —
        // die Ansage erklärt, worauf gewartet wird und wann es weitergeht.
        var ansageKey = $"gate-announcement:{gatterEnde:O}";
        if (store.GetServiceState(ansageKey) is null)
        {
            try
            {
                await PosteWartezeitAnsageAsync(gitHubToken, gatterEnde, stoppingToken).ConfigureAwait(false);
                store.SetServiceState(ansageKey, DateTimeOffset.UtcNow.ToString("O"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                WriteDiary("error", "gatterbetrieb", "ansage-fehlgeschlagen", new { fehler = ex.Message });
            }
        }

        // Offene Testausgaben aus der GitHub-Wahrheit rekonstruieren — der Prozessspeicher
        // ist fluechtig, nach einem Neustart waeren die offenen Lastgenerator-Issues sonst
        // Leichen (Befund aus dem Wirt-Neustart 2026-12-29).
        try
        {
            await RekonstruiereOffeneTestausgabenAsync(gitHubToken, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WriteDiary("error", "gatterbetrieb", "rekonstruktion-fehlgeschlagen", new { fehler = ex.Message });
        }

        var naechsteLast = DateTimeOffset.UtcNow; // erste Last sofort — Verifikationswert

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (DateTimeOffset.UtcNow >= naechsteLast && DateTimeOffset.UtcNow < gatterEnde)
                {
                    await ErzeugeLastzyklusAsync(gitHubToken, stoppingToken).ConfigureAwait(false);
                    naechsteLast = DateTimeOffset.UtcNow + LastKadenz;
                }

                var berichtKey = $"gate-report:{gatterEnde:O}";
                if (store.GetServiceState(berichtKey) is null && DateTimeOffset.UtcNow >= gatterEnde)
                {
                    await VeroeffentlicheGatterBerichtAsync(gitHubToken, stoppingToken).ConfigureAwait(false);
                    store.SetServiceState(berichtKey, DateTimeOffset.UtcNow.ToString("O"));
                }

                components.MarkHealthy("gatterbetrieb");
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                WriteDiary("error", "gatterbetrieb", "zyklus-fehler", new { fehler = ex.Message });
                logger.LogWarning(ex, "Gatterbetrieb: Fehler im Zyklus.");
                await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task PosteWartezeitAnsageAsync(string gitHubToken, DateTimeOffset gatterEnde, CancellationToken cancellationToken)
    {
        var text = $"**[wartezeit-ansage] schicht-a-gatter laeuft**\n\n"
            + $"seit: 2026-12-28T09:30:00Z (schicht-vollstaendigkeit)\n"
            + $"bis: {gatterEnde:O}\n\n"
            + "worauf gewartet wird: der 72-stunden-dauerbetrieb der schicht (a) — die maschine arbeitet in dieser zeit selbst\n"
            + "- stuendliche kanarien-sonden mit durchlaufzeitmessung\n"
            + "- taeglicher vollstaendigkeitsabgleich gegen die produktion\n"
            + "- gesteuerte last in drei ereignisarten (alle 6 h, dieser dienst)\n\n"
            + "wie es weitergeht: bei erreichen der zeitmarke veroeffentlicht die maschine hier selbst den gatter-bericht mit dem datenstand — die benachrichtigung ist das signal fuer die auswertungssession. stoerungen melden sich zuvor jederzeit selbst ueber das alarm-issue #5.";
        await GitHubAsync(gitHubToken, HttpMethod.Post,
            $"repos/{Repository}/issues/{BerichtsIssueNumber}/comments", new { body = text }, cancellationToken).ConfigureAwait(false);
        WriteDiary("info", "gatterbetrieb", "wartezeit-ansage-abgesetzt", new { gatterEnde });
    }

    private async Task RekonstruiereOffeneTestausgabenAsync(string gitHubToken, CancellationToken cancellationToken)
    {
        var offen = await GitHubAsync(gitHubToken, HttpMethod.Get,
            $"repos/{Repository}/issues?state=open&per_page=100", null, cancellationToken).ConfigureAwait(false);
        offeneTestausgaben.Clear();
        if (offen.ValueKind == JsonValueKind.Array)
        {
            var nummern = new List<int>();
            foreach (var issue in offen.EnumerateArray())
            {
                if (issue.TryGetProperty("title", out var t) && t.GetString()?.StartsWith("[lastgenerator]") == true
                    && issue.TryGetProperty("number", out var n))
                    nummern.Add(n.GetInt32());
            }
            nummern.Sort();
            offeneTestausgaben.AddRange(nummern);
        }
        WriteDiary("info", "gatterbetrieb", "offene-testausgaben-rekonstruiert",
            new { anzahl = offeneTestausgaben.Count, nummern = offeneTestausgaben.ToArray() });
    }

    private async Task ErzeugeLastzyklusAsync(string gitHubToken, CancellationToken cancellationToken)
    {
        var lauf = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // 1. neue Testausgabe öffnen
        var titel = $"[lastgenerator] testausgabe {lauf} — infrastruktur, keine bearbeitung";
        var neu = await GitHubAsync(gitHubToken, HttpMethod.Post,
            $"repos/{Repository}/issues",
            new { title = titel, body = "Automatisch erzeugte Last des Gatter-Betriebs. Kein fachlicher Inhalt, wird automatisch geschlossen." },
            cancellationToken).ConfigureAwait(false);
        int? neueNummer = neu.ValueKind == JsonValueKind.Object && neu.TryGetProperty("number", out var n) ? n.GetInt32() : null;

        // 2. vorige zuweisen, 3. vorvorige schließen
        int? zugewiesen = null;
        int? geschlossen = null;
        if (offeneTestausgaben.Count >= 1)
        {
            zugewiesen = offeneTestausgaben[^1];
            try
            {
                await GitHubAsync(gitHubToken, HttpMethod.Post,
                    $"repos/{Repository}/issues/{zugewiesen}/assignees", new { assignees = new[] { AssigneeLogin } }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                WriteDiary("error", "gatterbetrieb", "zuweisung-fehlgeschlagen", new { ausgabe = zugewiesen, fehler = ex.Message });
                zugewiesen = null;
            }
        }
        if (offeneTestausgaben.Count >= 2)
        {
            geschlossen = offeneTestausgaben[0];
            try
            {
                await GitHubAsync(gitHubToken, new HttpMethod("PATCH"),
                    $"repos/{Repository}/issues/{geschlossen}", new { state = "closed" }, cancellationToken).ConfigureAwait(false);
                offeneTestausgaben.RemoveAt(0);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                WriteDiary("error", "gatterbetrieb", "schliessung-fehlgeschlagen", new { ausgabe = geschlossen, fehler = ex.Message });
                geschlossen = null;
            }
        }
        if (neueNummer is not null)
            offeneTestausgaben.Add(neueNummer.Value);

        WriteDiary("info", "gatterbetrieb", "last-zyklus", new { eroeffnet = neueNummer, zugewiesen, geschlossen });
    }

    private async Task RaeumeTestausgabenAufAsync(string gitHubToken, CancellationToken cancellationToken)
    {
        await RekonstruiereOffeneTestausgabenAsync(gitHubToken, cancellationToken).ConfigureAwait(false);
        foreach (var nummer in offeneTestausgaben.ToArray())
        {
            try
            {
                await GitHubAsync(gitHubToken, new HttpMethod("PATCH"),
                    $"repos/{Repository}/issues/{nummer}", new { state = "closed" }, cancellationToken).ConfigureAwait(false);
                WriteDiary("info", "gatterbetrieb", "testausgabe-aufgeraeumt", new { ausgabe = nummer });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                WriteDiary("error", "gatterbetrieb", "aufraeumung-fehlgeschlagen", new { ausgabe = nummer, fehler = ex.Message });
            }
        }
        offeneTestausgaben.Clear();
    }

    private async Task VeroeffentlicheGatterBerichtAsync(string gitHubToken, CancellationToken cancellationToken)
    {
        // Testausgaben des Gatters schliessen — nach dem Berichtszeitpunkt bleibt nichts offen.
        await RaeumeTestausgabenAufAsync(gitHubToken, cancellationToken).ConfigureAwait(false);

        var kanarien = store.GetCanaryStatistics();
        var ereignisse = store.GetEventTypeStatistics();
        var luecken = store.CountSequenceGaps();
        var orders = store.CountStoredOrders();

        var zeilen = new System.Text.StringBuilder();
        zeilen.AppendLine("**[gatter-bericht] schicht-a-fenster beendet — rohmaterial zur auswertung**");
        zeilen.AppendLine();
        zeilen.AppendLine($"erstellt utc: {DateTimeOffset.UtcNow:O}");
        zeilen.AppendLine();
        zeilen.AppendLine($"- durable angenommene orders gesamt: {orders}");
        zeilen.AppendLine($"- sequenz-lücken: {luecken}");
        zeilen.AppendLine($"- kanarien-sonden: {kanarien.Gesamt} gesendet, {kanarien.Zurueckgekehrt} zurückgekehrt, {kanarien.Offen} offen");
        if (kanarien.Zurueckgekehrt > 0)
            zeilen.AppendLine($"- durchlaufzeiten s: min {kanarien.MinSekunden:F1}, mittel {kanarien.MittelSekunden:F1}, max {kanarien.MaxSekunden:F1}");
        zeilen.AppendLine("- ereignisarten:");
        foreach (var (typ, anzahl) in ereignisse)
            zeilen.AppendLine($"  - {typ}: {anzahl}");
        zeilen.AppendLine();
        zeilen.AppendLine("auswertungspflichten der gatter-session: tagebuch nach error/warn durchsuchen, provozierte-ausfall-nachweise prüfen, wahrheitsabgleich-ergebnisse der 72 h gegenlesen.");

        await GitHubAsync(gitHubToken, HttpMethod.Post,
            $"repos/{Repository}/issues/{BerichtsIssueNumber}/comments", new { body = zeilen.ToString() }, cancellationToken).ConfigureAwait(false);

        WriteDiary("info", "gatterbetrieb", "gatter-bericht-abgesetzt", new { orders, luecken, kanarien = kanarien.Gesamt });
    }

    private async Task<JsonElement> GitHubAsync(string token, HttpMethod method, string relativ, object? body, CancellationToken cancellationToken)
    {
        using var client = httpClientFactory.CreateClient("github-gatter");
        using var request = new HttpRequestMessage(method, $"https://api.github.com/{relativ}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd("softwareschmiede-orchestrator-gatter/1.0");
        if (body is not null)
            request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"GitHub {method} {relativ}: HTTP {(int)response.StatusCode}");
        if (string.IsNullOrWhiteSpace(text))
            return default;
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private void WriteDiary(string level, string component, string eventName, object? data)
    {
        if (diary.TryWrite(level, component, eventName, data, out var error))
            components.MarkHealthy("diary");
        else
            components.MarkFailed("diary", error);
    }
}
