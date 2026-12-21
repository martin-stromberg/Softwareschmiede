using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Periodischer Hintergrunddienst der Fanout-Nachrüstung: Ein Startlauf kurz
/// nach dem Serverstart, danach im Intervall sowie auf ausdrückliche Anforderung
/// (<see cref="ScmBackfillRequestSignal"/>, z. B. nach Token-Anlage oder
/// Consumer-Art-Umhängung). Iteriert die jeweils aktivierten Consumer-Arten und
/// isoliert Fehler je Art, damit eine defekte Art die Nachrüstung der übrigen nicht
/// mitreißt. Die Nachrüstung ist idempotent — häufige Läufe sind gefahrlos.</summary>
public sealed class GitHubWebhookBackfillBackgroundService : BackgroundService
{
    /// <summary>Verzögerung des Startlaufs.</summary>
    public static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(60);

    /// <summary>Intervall der periodischen Läufe.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ScmBackfillRequestSignal _signal;
    private readonly ILogger<GitHubWebhookBackfillBackgroundService> _logger;

    /// <summary>Erstellt den Hintergrunddienst.</summary>
    /// <param name="scopeFactory">Die Scope-Factory für die scoped Nachrüstungsdienste.</param>
    /// <param name="signal">Der Trigger für vorzeitige Läufe.</param>
    /// <param name="logger">Der Logger.</param>
    public GitHubWebhookBackfillBackgroundService(
        IServiceScopeFactory scopeFactory,
        ScmBackfillRequestSignal signal,
        ILogger<GitHubWebhookBackfillBackgroundService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentNullException.ThrowIfNull(logger);
        _scopeFactory = scopeFactory;
        _signal = signal;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(InitialDelay, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            _signal.Drain();

            // Warten entweder auf das Intervall-Ende oder ein vorzeitiges Signal.
            var delayTask = Task.Delay(Interval, stoppingToken);
            var signalTask = _signal.WaitAsync(stoppingToken);
            await Task.WhenAny(delayTask, signalTask).ConfigureAwait(false);
            if (stoppingToken.IsCancellationRequested)
                break;
        }
    }

    /// <summary>Führt einen vollständigen Nachrüstungslauf über alle aktivierten
    /// Consumer-Arten aus (fehlerisolierend je Art).</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<ScmWorkOrderStore>();
            var backfill = scope.ServiceProvider.GetRequiredService<GitHubWebhookBackfillService>();
            var kinds = await store.ListEnabledConsumerKindsAsync(cancellationToken).ConfigureAwait(false);
            foreach (var kind in kinds)
            {
                try
                {
                    await backfill.BackfillConsumerKindAsync(kind, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Fanout-Nachrüstung für {ConsumerKind} ist fehlgeschlagen; übrige Arten werden fortgesetzt.", kind);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fanout-Nachrüstungslauf konnte nicht ausgeführt werden.");
        }
    }
}
