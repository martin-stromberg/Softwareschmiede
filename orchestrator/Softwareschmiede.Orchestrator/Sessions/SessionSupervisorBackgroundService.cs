using Softwareschmiede.Orchestrator.Ingestion;
using Softwareschmiede.Orchestrator.Sessions.Acp;

namespace Softwareschmiede.Orchestrator.Sessions;

/// <summary>Herzstück der Schicht (b): Fährt die durable Zustandsmaschine der Session-Absichten
/// (B1), das Startbudget mit exponentiellem Backoff (B4), den Liveness-Nachweis mit
/// Stall-Erkennung (B5) und die Waisen-Erkennung nach Prozess-/Host-Neustart.
///
/// Die Zustände: beabsichtigt → startend → lebend → beendend → beendet | fehlgeschlagen.
/// Keine Absicht darf verwaist enden: Jeder Übergang ist durable persistiert, und beim
/// Orchestrierer-Start werden alle offenen Absichten gegen die Prozesswirklichkeit geprüft.</summary>
internal sealed class SessionSupervisorBackgroundService : BackgroundService
{
    /// <summary>Maximale Startfehlschläge in Folge, bevor das Budget als erschöpft gilt (B4).</summary>
    internal const int MaxStartFehlschlaege = 5;

    /// <summary>Basis des exponentiellen Backoffs bei Startfehlschlägen.</summary>
    internal static readonly TimeSpan BackoffBasis = TimeSpan.FromMinutes(2);

    /// <summary>Liveness-Intervall: so oft wird die Idle-Session angepingt.</summary>
    internal static readonly TimeSpan LivenessIntervall = TimeSpan.FromMinutes(2);

    /// <summary>Stall-Schwelle: nach so langer Aktivitätslosigkeit gilt die Session als hängend (Ziel ≤ 10 min).</summary>
    internal static readonly TimeSpan StallSchwelle = TimeSpan.FromMinutes(8);

    /// <summary>Roundtrip-Timeout eines einzelnen Pings.</summary>
    internal static readonly TimeSpan PingTimeout = TimeSpan.FromMinutes(3);

    private readonly IngestionStore _store;
    private readonly OperationsDiary _diary;
    private readonly ILogger<SessionSupervisorBackgroundService> _logger;
    private readonly SimulatedBackendFactory _backendFactory;
    private readonly ExecutableIntegrityCheck _integrityCheck;

    /// <summary>Laufende Hosts der verwalteten Sessions (prozessflüchtig — die durable Wahrheit liegt im Store).</summary>
    private readonly Dictionary<string, AcpSessionHost> _hosts = new(StringComparer.Ordinal);

    public SessionSupervisorBackgroundService(
        IngestionStore store,
        OperationsDiary diary,
        SimulatedBackendFactory backendFactory,
        ILogger<SessionSupervisorBackgroundService> logger)
    {
        _store = store;
        _diary = diary;
        _backendFactory = backendFactory;
        _integrityCheck = new ExecutableIntegrityCheck(store);
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Waisen-Erkennung vor allem anderen (B4): Was blieb beim letzten Prozessende offen?
        ReconcileOrphansAtStartup();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "session-supervisor tick fehlgeschlagen");
                _diary.Append("fehler", "session-supervisor", $"tick fehlgeschlagen: {ex.GetType().Name}: {ex.Message}");
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        // Kontrolliertes Herunterfahren: offene Sessions in den beendend-Pfad überführen.
        foreach (var pair in _hosts.ToArray())
        {
            await StopHostAsync(pair.Key, pair.Value, "orchestrierer-shutdown").ConfigureAwait(false);
        }
    }

    /// <summary>Bricht eine offene Absicht kontrolliert ab (Generator-Ende, Stall-Neustart).</summary>
    internal async Task EndSessionAsync(string intentId, string ausgang, CancellationToken ct)
    {
        var intents = _store.GetSessionIntentsByZustand("lebend", "startend");
        var intent = intents.FirstOrDefault(i => i.IntentId == intentId);
        if (intent is null)
            return;
        _store.SetSessionIntentZustand(intentId, "beendend");
        _diary.Append("info", "session-supervisor", $"absicht {intentId} → beendend ({ausgang})");
        if (_hosts.Remove(intentId, out var host))
        {
            await StopHostAsync(intentId, host, ausgang).ConfigureAwait(false);
        }
        else
        {
            _store.CompleteSessionIntent(intentId, ausgang);
            _diary.Append("info", "session-supervisor", $"absicht {intentId} ausgegangen: {ausgang} (kein host im prozess)");
        }
    }

    /// <summary>Erstellt und fährt eine neue simulierte Absicht — Einstiegspunkt des Generators.</summary>
    internal string BeginneSimulierteAbsicht(string zweck, string? szenario = null)
    {
        var intentId = $"sess-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        _store.InsertSessionIntent(intentId, zweck, "projekt-ereignisverarbeitung", "simuliert");
        if (szenario is not null)
            _backendFactory.SetSzenarioFuer(intentId, szenario);
        _diary.Append("info", "session-supervisor", $"absicht {intentId} beabsichtigt (zweck {zweck}, szenario {szenario ?? "happy"})");
        return intentId;
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var offene = _store.GetSessionIntentsByZustand("beabsichtigt", "startend", "lebend", "beendend");

        foreach (var intent in offene)
        {
            switch (intent.Zustand)
            {
                case "beabsichtigt":
                    await TryStartAsync(intent, ct).ConfigureAwait(false);
                    break;
                case "startend":
                    // startend ohne Host im Prozess = wir waren mitten im Start abgestürzt → fehlgeschlagen
                    if (!_hosts.ContainsKey(intent.IntentId))
                    {
                        _store.RecordStartFehlschlag(intent.Zweck, MaxStartFehlschlaege, BackoffBasis);
                        _store.CompleteSessionIntent(intent.IntentId, "fehlgeschlagen", "start abgebrochen: host nicht im prozess (waise)");
                        _diary.Append("error", "session-supervisor", $"absicht {intent.IntentId} in startend verwaist — fehlgeschlagen, budget gemerkt");
                    }
                    break;
                case "lebend":
                    await SuperviseLebendAsync(intent, ct).ConfigureAwait(false);
                    break;
                case "beendend":
                    // beendend ohne Host: der Stop wurde abgebrochen → Absicht sauber ausgehen lassen
                    if (!_hosts.ContainsKey(intent.IntentId))
                    {
                        _store.CompleteSessionIntent(intent.IntentId, "beendet", "stop abgebrochen: host nicht im prozess");
                        _diary.Append("warn", "session-supervisor", $"absicht {intent.IntentId} in beendend verwaist — als beendet korreliert");
                    }
                    break;
            }
        }

        // Liveness-Pings für alle lebenden Hosts
        foreach (var pair in _hosts.ToArray())
        {
            var intent = offene.FirstOrDefault(i => i.IntentId == pair.Key);
            if (intent?.Zustand != "lebend")
                continue;
            await PingHostAsync(pair.Key, pair.Value, ct).ConfigureAwait(false);
        }
    }

    private async Task TryStartAsync(IngestionStore.SessionIntent intent, CancellationToken ct)
    {
        var (fehlschlaege, naechsterVersuch, erschoepft) = _store.GetStartBudget(intent.Zweck);
        if (erschoepft)
        {
            _store.CompleteSessionIntent(intent.IntentId, "fehlgeschlagen", "start-budget-erschoepft");
            _diary.Append("error", "session-supervisor", $"absicht {intent.IntentId}: start-budget-erschoepft nach {fehlschlaege} fehlschlägen — kein restart-loop");
            return;
        }
        if (naechsterVersuch is not null && DateTimeOffset.Parse(naechsterVersuch) > DateTimeOffset.UtcNow)
        {
            _store.CompleteSessionIntent(intent.IntentId, "fehlgeschlagen", $"backoff aktiv bis {naechsterVersuch} — absicht nicht erneut versucht");
            _diary.Append("warn", "session-supervisor", $"absicht {intent.IntentId}: backoff aktiv, absicht korreliert fehlgeschlagen statt restart-loop");
            return;
        }

        _store.SetSessionIntentZustand(intent.IntentId, "startend");
        try
        {
            var spec = _backendFactory.CreateLaunchSpec(intent.IntentId);
            // B3: Isolations-/Integritätsprüfung vor jedem Start (fail-closed)
            _integrityCheck.PruefeVorStart(spec.FileName);
            var host = await AcpSessionHost.StartAsync(
                spec,
                requiresAuthentication: _backendFactory.RequiresAuthentication(intent.IntentId),
                authMethodId: _backendFactory.AuthMethodId(intent.IntentId),
                authApiKey: _backendFactory.AuthApiKey(intent.IntentId),
                handshakeTimeout: TimeSpan.FromSeconds(30),
                log: nachricht => _diary.Append("info", "session-host", $"{intent.IntentId}: {nachricht}"),
                ct).ConfigureAwait(false);

            _hosts[intent.IntentId] = host;
            _store.SetSessionIntentZustand(intent.IntentId, "lebend", prozessId: host.ProcessId);
            _store.TouchSessionLiveness(intent.IntentId);
            _store.ResetStartBudget(intent.Zweck);
            _diary.Append("info", "session-supervisor", $"absicht {intent.IntentId} lebend (pid {host.ProcessId}, session {host.SessionId})");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // echte Supervisor-Cancellation — kein Startfehlschlag
        }
        catch (Exception ex)
        {
            // Auch das Handshake-Timeout (OperationCanceledException ohne externe Cancellation)
            // ist ein Startfehlschlag und gehoert ins Budget.
            _store.RecordStartFehlschlag(intent.Zweck, MaxStartFehlschlaege, BackoffBasis);
            _store.CompleteSessionIntent(intent.IntentId, "fehlgeschlagen", $"start fehlgeschlagen: {ex.GetType().Name}: {ex.Message}");
            _diary.Append("error", "session-supervisor", $"absicht {intent.IntentId} start fehlgeschlagen: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private async Task SuperviseLebendAsync(IngestionStore.SessionIntent intent, CancellationToken ct)
    {
        if (!_hosts.TryGetValue(intent.IntentId, out var host))
        {
            // lebend ohne Host im Prozess = wir wurden neu gestartet; der durable Prozess-Beleg steht im intent
            if (intent.ProzessId is not null && ProzessLebt((int)intent.ProzessId.Value))
            {
                _diary.Append("warn", "session-supervisor", $"absicht {intent.IntentId}: prozess {intent.ProzessId} lebt, aber host nach neustart unbekannt — als verloren korreliert");
            }
            _store.CompleteSessionIntent(intent.IntentId, "fehlgeschlagen", "lebend-waise nach orchestrierer-neustart");
            return;
        }

        if (host.HasExited)
        {
            _hosts.Remove(intent.IntentId);
            _store.CompleteSessionIntent(intent.IntentId, "fehlgeschlagen", "prozess unerwartet beendet");
            _diary.Append("error", "session-supervisor", $"absicht {intent.IntentId}: prozess unerwartet beendet");
        }
    }

    private async Task PingHostAsync(string intentId, AcpSessionHost host, CancellationToken ct)
    {
        var liveness = _store.GetSessionLiveness().FirstOrDefault(l => l.IntentId == intentId);
        if (liveness.LetzteAktivitaet is not null)
        {
            var letzteAktivitaet = DateTimeOffset.Parse(liveness.LetzteAktivitaet);
            if (DateTimeOffset.UtcNow - letzteAktivitaet < LivenessIntervall)
                return;
        }

        try
        {
            var dauer = await host.PingRoundtripAsync("ping", PingTimeout, ct).ConfigureAwait(false);
            _store.TouchSessionLiveness(intentId);
            _diary.Append("info", "session-host", $"{intentId}: liveness-ping beantwortet in {dauer.TotalSeconds:F1}s");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // echte Supervisor-Cancellation (Host-Shutdown) — keine Stall-Situation
        }
        catch (Exception ex)
        {
            // Stall-Erkennung (B5): Roundtrip scheitert oder Aktivität zu alt.
            // Achtung: der Ping-Roundtrip-Timeout meldet sich als OperationCanceledException —
            // er gehoert genau hierher und darf den Tick nicht zerreissen.
            var livenessNow = _store.GetSessionLiveness().FirstOrDefault(l => l.IntentId == intentId);
            var zuAlt = livenessNow.LetzteAktivitaet is null
                || DateTimeOffset.UtcNow - DateTimeOffset.Parse(livenessNow.LetzteAktivitaet) > StallSchwelle;
            if (zuAlt)
            {
                _store.MarkSessionStall(intentId);
                _diary.Append("error", "session-supervisor", $"{intentId}: stall erkannt — kontrollierter neustart beginnt");
                await EndSessionAsync(intentId, "fehlgeschlagen: stall", ct).ConfigureAwait(false);
            }
            else
            {
                _diary.Append("warn", "session-host", $"{intentId}: ping fehlgeschlagen ({ex.GetType().Name}), noch innerhalb der stall-schwelle");
            }
        }
    }

    private async Task StopHostAsync(string intentId, AcpSessionHost host, string ausgang)
    {
        await host.StopAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        host.Dispose();
        _store.CompleteSessionIntent(intentId, ausgang);
        _diary.Append("info", "session-supervisor", $"absicht {intentId} ausgegangen: {ausgang}");
    }

    private void ReconcileOrphansAtStartup()
    {
        var offene = _store.GetSessionIntentsByZustand("beabsichtigt", "startend", "lebend", "beendend");
        foreach (var intent in offene)
        {
            if (intent.Zustand == "beabsichtigt")
                continue; // harmlos: wird regulär gestartet
            var prozessLebt = intent.ProzessId is not null && ProzessLebt((int)intent.ProzessId.Value);
            var befund = prozessLebt
                ? $"waise in {intent.Zustand}: prozess {intent.ProzessId} lebt noch, host aber verloren"
                : $"waise in {intent.Zustand}: prozess nicht mehr vorhanden";
            _store.CompleteSessionIntent(intent.IntentId, "fehlgeschlagen", befund);
            _diary.Append("error", "session-supervisor", $"waisen-erkennung beim start: absicht {intent.IntentId} — {befund}");
        }
    }

    private static bool ProzessLebt(int pid)
    {
        try
        {
            using var prozess = System.Diagnostics.Process.GetProcessById(pid);
            return !prozess.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
