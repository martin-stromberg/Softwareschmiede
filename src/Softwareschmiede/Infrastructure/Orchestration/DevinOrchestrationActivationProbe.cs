namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>In-flight-deduplizierter, gecachter Zugang zur Devin-Aktivierungsprobe.
/// Gleichzeitige Aufrufer teilen sich denselben laufenden Probe-Task; ein erfolgreicher Report
/// wird 15 Minuten, ein fehlgeschlagener 30 Sekunden wiederverwendet. Die Probe besitzt ein
/// eigenes CancellationToken: Gewöhnliche Cancellation eines einzelnen Aufrufers löst nur diesen
/// Warter von der geteilten Probe; die Probe selbst wird abgebrochen, wenn der letzte Warter
/// abgemeldet ist oder die explizite UI-Aktion <see cref="CancelActiveProbe"/> den Probe-Token
/// auslöst. Ein Abbruch erzeugt weder ein Ergebnis noch einen Cache-Eintrag — die nächste
/// Anforderung startet eine vollständig neue Probe. Die Probe bleibt fail-closed: Ein technischer
/// Fehlschlag des Laufs erzeugt niemals eine Freigabe.</summary>
public sealed class DevinOrchestrationActivationProbe
{
    /// <summary>Cache-Dauer eines erfolgreichen Aktivierungsreports.</summary>
    public static readonly TimeSpan SuccessCacheDuration = TimeSpan.FromMinutes(15);

    /// <summary>Cache-Dauer eines fehlgeschlagenen Aktivierungsreports.</summary>
    public static readonly TimeSpan NegativeCacheDuration = TimeSpan.FromSeconds(30);

    private readonly Func<CancellationToken, Task<OrchestrationCertificationReport>> _runner;
    private readonly TimeProvider _timeProvider;
    private readonly object _sync = new();
    private InFlightRun? _inFlight;
    private OrchestrationCertificationReport? _cachedReport;
    private DateTimeOffset _cachedUntil = DateTimeOffset.MinValue;

    private sealed class InFlightRun(
        CancellationTokenSource probeCts,
        Task<OrchestrationCertificationReport> task)
    {
        public CancellationTokenSource ProbeCts { get; } = probeCts;
        public Task<OrchestrationCertificationReport> Task { get; } = task;
        public int Waiters;
    }

    /// <summary>Erstellt den produktiven Probe-Zugang auf Grundlage des realen <see cref="DevinOrchestrationCertifier"/>.</summary>
    public DevinOrchestrationActivationProbe()
        : this(null, null)
    {
    }

    /// <summary>Erstellt einen Probe-Zugang mit injizierbarem Lauf (nur für Tests).</summary>
    /// <param name="runner">Injizierter Probelauf; <see langword="null"/> verwendet den produktiven Zertifizierer.</param>
    /// <param name="timeProvider">Injizierbare Zeitquelle; <see langword="null"/> verwendet die Systemzeit.</param>
    internal DevinOrchestrationActivationProbe(
        Func<CancellationToken, Task<OrchestrationCertificationReport>>? runner,
        TimeProvider? timeProvider)
    {
        _runner = runner ?? (ct => new DevinOrchestrationCertifier().CertifyActivationAsync(ct));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Liefert den gecachten Report oder beteiligt den Aufrufer als Warter an genau einem
    /// dedupliziert geteilten Probelauf. Die Cancellation des Aufrufers löst ausschließlich diesen
    /// Warter; erst wenn kein Warter mehr an der Probe hängt, wird ihr probe-eigenes Token ausgelöst.</summary>
    public Task<OrchestrationCertificationReport> GetOrRunAsync(CancellationToken ct = default)
    {
        InFlightRun run;
        lock (_sync)
        {
            var now = _timeProvider.GetUtcNow();
            if (_cachedReport is not null && now < _cachedUntil)
                return Task.FromResult(_cachedReport);
            // Ein bereits abgeschlossener in-flight Lauf hat sein Ergebnis immer vor Abschluss in den
            // Cache geschrieben (oder ist ohne Ergebnis geendet und darf erneut laufen): Er ist kein
            // laufender Lauf mehr und darf die Cache-Logik nicht überstimmen.
            if (_inFlight is { Task.IsCompleted: false })
            {
                run = _inFlight;
            }
            else
            {
                var probeCts = new CancellationTokenSource();
                run = new InFlightRun(probeCts, RunAndCacheAsync(probeCts.Token));
                _inFlight = run;
            }
            run.Waiters++;
        }
        return AwaitAsWaiterAsync(run, ct);
    }

    /// <summary>Bricht die aktuell laufende geteilte Probe über ihren probe-eigenen CancellationToken
    /// ausdrücklich ab (explizite UI-Aktion `Probe abbrechen` sowie kontrollierte Anwendungsbeendigung).
    /// Ohne laufende Probe ist der Aufruf wirkungslos. Ein abgebrochener Lauf hinterlässt keinen
    /// Cache-Eintrag; die nächste Anforderung startet eine neue Probe.</summary>
    public void CancelActiveProbe()
    {
        InFlightRun? run;
        lock (_sync)
        {
            run = _inFlight is { Task.IsCompleted: false } ? _inFlight : null;
        }
        run?.ProbeCts.Cancel();
    }

    private async Task<OrchestrationCertificationReport> AwaitAsWaiterAsync(InFlightRun run, CancellationToken ct)
    {
        try
        {
            return await run.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            var cancelProbe = false;
            lock (_sync)
            {
                run.Waiters--;
                // Erst wenn kein einziger Warter mehr an der geteilten Probe hängt, wird sie
                // abgebrochen — solange ein anderer Aufrufer das Ergebnis noch erwartet, läuft sie weiter.
                if (run.Waiters <= 0 && !run.Task.IsCompleted)
                    cancelProbe = true;
            }
            if (cancelProbe)
                run.ProbeCts.Cancel();
        }
    }

    private async Task<OrchestrationCertificationReport> RunAndCacheAsync(CancellationToken probeCt)
    {
        // Der geteilte Lauf ist an den probe-eigenen Token gekoppelt, nicht an einen einzelnen
        // Aufrufer: Ein abgemeldeter Warter darf die für alle verbindliche Freigabeentscheidung
        // nicht zerstören. Ausnahmen und Abbrüche erzeugen bewusst keinen Cache-Eintrag.
        var report = await _runner(probeCt).ConfigureAwait(false);
        lock (_sync)
        {
            _cachedReport = report;
            _cachedUntil = _timeProvider.GetUtcNow() + (report.Succeeded ? SuccessCacheDuration : NegativeCacheDuration);
        }
        return report;
    }
}
