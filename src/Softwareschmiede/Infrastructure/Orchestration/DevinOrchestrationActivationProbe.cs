namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>In-flight-deduplizierter, gecachter Zugang zur Devin-Aktivierungsprobe.
/// Gleichzeitige Aufrufer teilen sich denselben laufenden Probe-Task; ein erfolgreicher Report
/// wird 15 Minuten, ein fehlgeschlagener 30 Sekunden wiederverwendet. Die Probe selbst bleibt
/// fail-closed: Ein technischer Fehlschlag des Laufs erzeugt niemals eine Freigabe.</summary>
public sealed class DevinOrchestrationActivationProbe
{
    /// <summary>Cache-Dauer eines erfolgreichen Aktivierungsreports.</summary>
    public static readonly TimeSpan SuccessCacheDuration = TimeSpan.FromMinutes(15);

    /// <summary>Cache-Dauer eines fehlgeschlagenen Aktivierungsreports.</summary>
    public static readonly TimeSpan NegativeCacheDuration = TimeSpan.FromSeconds(30);

    private readonly Func<CancellationToken, Task<OrchestrationCertificationReport>> _runner;
    private readonly TimeProvider _timeProvider;
    private readonly object _sync = new();
    private Task<OrchestrationCertificationReport>? _inFlight;
    private OrchestrationCertificationReport? _cachedReport;
    private DateTimeOffset _cachedUntil = DateTimeOffset.MinValue;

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

    /// <summary>Liefert den gecachten Report oder startet genau einen dedupliziert geteilten Probelauf.
    /// Der Abbruch eines einzelnen Aufrufers bricht den geteilten Lauf nicht ab; die Ergebnisbewertung
    /// bleibt für alle Aufrufer konsistent.</summary>
    public Task<OrchestrationCertificationReport> GetOrRunAsync(CancellationToken ct = default)
    {
        lock (_sync)
        {
            var now = _timeProvider.GetUtcNow();
            if (_cachedReport is not null && now < _cachedUntil)
                return Task.FromResult(_cachedReport);
            // Ein bereits abgeschlossener in-flight Lauf hat sein Ergebnis immer vor Abschluss in den
            // Cache geschrieben (oder ist fehlgeschlagen und darf erneut laufen): Er ist kein laufender
            // Lauf mehr und darf die Cache-Logik nicht überstimmen.
            if (_inFlight is { IsCompleted: false })
                return _inFlight;

            var run = RunAndCacheAsync();
            _inFlight = run;
            return run;
        }
    }

    private async Task<OrchestrationCertificationReport> RunAndCacheAsync()
    {
        try
        {
            // Der geteilte Lauf ist bewusst nicht an den Abbruch eines einzelnen Aufrufers gekoppelt:
            // Ein abgebrochener Aufrufer darf die für alle verbindliche Freigabeentscheidung nicht zerstören.
            var report = await _runner(CancellationToken.None).ConfigureAwait(false);
            lock (_sync)
            {
                _cachedReport = report;
                _cachedUntil = _timeProvider.GetUtcNow() + (report.Succeeded ? SuccessCacheDuration : NegativeCacheDuration);
            }
            return report;
        }
        finally
        {
            lock (_sync)
            {
                _inFlight = null;
            }
        }
    }
}
