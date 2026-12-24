using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Options;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Genau ein Hintergrund-Worker der Repository-Statistik-Synchronisation.
/// Die SQLite-Sync-Tabelle ist die einzige fachlich maßgebliche Queue: beim Start, nach
/// jedem abgeschlossenen Lauf und spätestens alle <c>WorkerPollSeconds</c> sucht der Worker
/// deterministisch nach genau einem fälligen Kandidaten und versucht atomar, die Lease zu
/// gewinnen. Der Channel ist ausschließlich ein Wake-up-Hinweis; verpasste Wake-ups werden
/// durch das periodische DB-Polling aufgeholt. Verschiedene Repositories werden in Version 1
/// bewusst sequenziell verarbeitet.</summary>
public sealed class RepositoryStatisticsSyncBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RepositoryStatisticsSyncQueue _queue;
    private readonly ILogger<RepositoryStatisticsSyncBackgroundService> _logger;
    private readonly RepositoryStatisticsOptions _options;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Hintergrund-Worker.</summary>
    /// <param name="scopeFactory">Die Scope-Factory.</param>
    /// <param name="queue">Die Wake-up-Queue.</param>
    /// <param name="options">Die Statistikoptionen.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    /// <param name="logger">Der Logger.</param>
    public RepositoryStatisticsSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        RepositoryStatisticsSyncQueue queue,
        IOptions<RepositoryStatisticsOptions> options,
        TimeProvider timeProvider,
        ILogger<RepositoryStatisticsSyncBackgroundService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _scopeFactory = scopeFactory;
        _queue = queue;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.SyncWorkerEnabled)
        {
            _logger.LogInformation("Repository-Statistik-Sync-Worker ist deaktiviert.");
            return;
        }

        var pollInterval = TimeSpan.FromSeconds(Math.Clamp(_options.WorkerPollSeconds, 1, 300));
        _logger.LogInformation("Repository-Statistik-Sync-Worker aktiv: DB-Polling alle {PollSeconds} s.", pollInterval.TotalSeconds);

        // Beim Start sofort nach verwaisten/angehaltenen Läufen suchen.
        await ProcessDueCandidatesAsync(stoppingToken).ConfigureAwait(false);

        // Genau ein persistenter Read über alle Wartezyklen: Gewinnt das Poll-Delay,
        // bleibt derselbe Read für die nächste Iteration bestehen, statt dass pro Zyklus
        // ein neuer unbeobachteter Read im Channel akkumuliert. Dadurch completiont ein
        // späteres Wake-up garantiert den aktuell beobachteten Read und der schnelle
        // Wake-up-Pfad bleibt über die gesamte Laufzeit wirksam.
        Task<long>? pendingWakeRead = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            pendingWakeRead ??= _queue.ReadAsync(stoppingToken).AsTask();
            var delayTask = Task.Delay(pollInterval, stoppingToken);
            var completed = await Task.WhenAny(pendingWakeRead, delayTask).ConfigureAwait(false);
            if (completed == pendingWakeRead)
            {
                pendingWakeRead = null;
                if (stoppingToken.IsCancellationRequested)
                {
                    return;
                }

                // Gepufferte Folgehinweise verwerfen: der nachfolgende Poll verarbeitet
                // ohnehin alle fälligen Kandidaten; Hinweise, die erst während der
                // Verarbeitung eintreffen, bleiben erhalten und wirken erneut.
                _queue.Drain();
            }

            try
            {
                await ProcessDueCandidatesAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Statistik-Sync-Workerzyklus fehlgeschlagen; nächster Versuch folgt intervallgesteuert.");
            }
        }
    }

    private async Task ProcessDueCandidatesAsync(CancellationToken stoppingToken)
    {
        // Verarbeitet sequenziell alle derzeit fälligen Kandidaten (typischerweise genau einer),
        // damit ein Wake-up-Stau nicht unnötig Poll-Intervalle benötigt.
        for (; ; )
        {
            if (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            long? candidateId;
            string leaseOwner;
            using (var scope = _scopeFactory.CreateScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<RepositoryStatisticsStore>();
                var candidate = await store.FindNextDueCandidateAsync(stoppingToken).ConfigureAwait(false);
                if (candidate is null)
                {
                    return;
                }

                leaseOwner = "worker-" + Guid.NewGuid().ToString("N");
                var leaseUntil = _timeProvider.GetUtcNow() + TimeSpan.FromMinutes(Math.Max(1, _options.LeaseMinutes));
                var acquired = await store.TryAcquireLeaseAsync(candidate.RepositoryId, leaseOwner, leaseUntil, stoppingToken).ConfigureAwait(false);
                if (!acquired)
                {
                    // Das UPDATE gewann nicht: der Lauf wurde anderweitig übernommen; endlose
                    // Schleifen bei einem einzelnen verklemmten Kandidaten werden durch den
                    // deterministischen Lease-Zustand vermieden.
                    return;
                }

                candidateId = candidate.RepositoryId;
            }

            _logger.LogInformation("Statistik-Synchronisation für Repository {RepositoryId} wird ausgeführt.", candidateId);
            try
            {
                await using var runScope = _scopeFactory.CreateAsyncScope();
                var runner = runScope.ServiceProvider.GetRequiredService<RepositoryStatisticsSyncRunner>();
                await runner.RunAsync(candidateId.Value, leaseOwner, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Der Runner persistiert kontrollierte Fehler selbst; dieser Pfad ist die letzte
                // Absicherung gegen Infrastrukturfehler außerhalb der Stage-Maschine.
                _logger.LogWarning(ex, "Statistik-Synchronisation für Repository {RepositoryId} unerwartet fehlgeschlagen.", candidateId);
            }
        }
    }
}
