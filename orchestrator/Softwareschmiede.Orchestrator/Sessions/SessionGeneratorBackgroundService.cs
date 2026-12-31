using Softwareschmiede.Orchestrator.Ingestion;

namespace Softwareschmiede.Orchestrator.Sessions;

/// <summary>Lastgenerator der Schicht (b): erzeugt synthetische Session-Lebenszyklen —
/// Absicht anlegen, vom Supervisor starten lassen, eine Weile idle leben lassen (mit
/// Liveness-Pings), dann kontrolliert beenden. Fehlerinjektion rotiert über die Szenarien,
/// die der ACP-Testserver beherrscht. Ziel des Gatters: ~36 volle Lebenszyklen in 72 h.</summary>
internal sealed class SessionGeneratorBackgroundService : BackgroundService
{
    /// <summary>Abstand zwischen zwei synthetischen Lebenszyklen (Gatter-Vereinbarung).</summary>
    internal static readonly TimeSpan ZyklusAbstand = TimeSpan.FromHours(2);

    /// <summary>Lebensdauer einer idle gehaltenen Session innerhalb eines Zyklus.</summary>
    internal static readonly TimeSpan Lebensdauer = TimeSpan.FromMinutes(20);

    /// <summary>Rotierende Fehlerinjektion: jeder n-te Zyklus nutzt ein Fehlerszenario.</summary>
    private static readonly (int Modulo, string Szenario)[] Injektionsplan =
    {
        (5, "handshake-error"),   // jeder 5. Zyklus: Handshake bricht → Startbudget greift
        (7, "exit"),              // jeder 7. Zyklus: Prozess steigt sofort aus → unerwartetes Ende
        (11, "auth-required"),    // jeder 11. Zyklus: Authentifizierungspfad (Auflage authentifizierung)
        (3, "stall"),             // jeder 3. Zyklus: haengender Turn — Stall-Erkennung + Neustart muessen greifen
    };

    private readonly IngestionStore _store;
    private readonly OperationsDiary _diary;
    private readonly SessionSupervisorBackgroundService _supervisor;
    private readonly ILogger<SessionGeneratorBackgroundService> _logger;
    private const string ZyklusZaehlerKey = "session-generator:zykluszaehler";

    public SessionGeneratorBackgroundService(
        IngestionStore store,
        OperationsDiary diary,
        SessionSupervisorBackgroundService supervisor,
        ILogger<SessionGeneratorBackgroundService> logger)
    {
        _store = store;
        _diary = diary;
        _supervisor = supervisor;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Der Supervisor muss zuerst seine Waisen-Erkennung abgeschlossen haben.
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunZyklusAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "session-generator zyklus fehlgeschlagen");
                _diary.Append("error", "session-generator", $"zyklus fehlgeschlagen: {ex.GetType().Name}: {ex.Message}");
            }

            try
            {
                await Task.Delay(ZyklusAbstand, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunZyklusAsync(CancellationToken ct)
    {
        // Laufende Absicht des Generators? Dann kein neuer Zyklus — Überlappung vermeiden.
        var laufende = _store.GetSessionIntentsByZustand("beabsichtigt", "startend", "lebend", "beendend")
            .Where(i => i.Zweck.StartsWith("generator", StringComparison.Ordinal))
            .ToList();
        if (laufende.Count > 0)
        {
            _diary.Append("info", "session-generator", $"zyklus übersprungen: {laufende.Count} absicht(en) noch offen");
            return;
        }

        // Der Zähler ist durable persistiert (service_state): Nach Redeploys und Neustarts
        // muss die Injektions-Rotation nahtlos weiterlaufen statt von vorn zu beginnen —
        // sonst verrutschen die geplanten Fehlerarten über das Gatter.
        var zaehlerText = _store.GetServiceState(ZyklusZaehlerKey);
        var zyklus = (int.TryParse(zaehlerText, out var bisher) ? bisher : 0) + 1;
        _store.SetServiceState(ZyklusZaehlerKey, zyklus.ToString());
        var szenario = Injektionsplan
            .Where(p => zyklus % p.Modulo == 0)
            .Select(p => (string?)p.Szenario)
            .FirstOrDefault();
        var zweck = $"generator-zyklus-{zyklus}";

        var intentId = _supervisor.BeginneSimulierteAbsicht(zweck, szenario);
        _diary.Append("info", "session-generator", $"zyklus {zyklus} begonnen: absicht {intentId} (szenario {szenario ?? "happy"})");

        // Fehlerszenarien, die schon im Start scheitern, brauchen keine Lebensdauer-Wartezeit —
        // der Supervisor korreliert sie von selbst. Nur erfolgreiche Starts idle halten.
        var lebensende = DateTimeOffset.UtcNow + Lebensdauer;
        while (DateTimeOffset.UtcNow < lebensende && !ct.IsCancellationRequested)
        {
            var zustand = _store.GetSessionIntentsByZustand("beabsichtigt", "startend", "lebend", "beendend")
                .FirstOrDefault(i => i.IntentId == intentId);
            if (zustand is null)
                break; // bereits ausgegangen (Fehlerpfad oder vorzeitiges Ende)
            await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        }

        // Kontrolliertes Ende — der eigentliche Nachweis, dass idle-Lebenszyklen sauber schließen.
        var nochOffen = _store.GetSessionIntentsByZustand("beabsichtigt", "startend", "lebend", "beendend")
            .FirstOrDefault(i => i.IntentId == intentId);
        if (nochOffen is not null)
        {
            await _supervisor.EndSessionAsync(intentId, "beendet: lebenszyklus regulär abgeschlossen", ct).ConfigureAwait(false);
            _diary.Append("info", "session-generator", $"zyklus {zyklus} regulär beendet: absicht {intentId}");
        }
    }
}
