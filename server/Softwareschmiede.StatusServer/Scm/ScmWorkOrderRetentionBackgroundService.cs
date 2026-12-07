namespace Softwareschmiede.StatusServer.Scm;

/// <summary>Periodische SCM-neutrale Aufräumung abgeschlossener bzw. dauerhaft
/// fehlgeschlagener Transport-Arbeitsaufträge nach Ablauf der 30-Tage-Retention.
/// Fehler werden protokolliert und beim nächsten Intervall erneut versucht.</summary>
public sealed class ScmWorkOrderRetentionBackgroundService : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ScmWorkOrderRetentionBackgroundService> _logger;

    /// <summary>Erstellt den Retention-Hintergrunddienst.</summary>
    /// <param name="scopeFactory">Die Scope-Factory für den scoped Store.</param>
    /// <param name="logger">Der Logger.</param>
    public ScmWorkOrderRetentionBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<ScmWorkOrderRetentionBackgroundService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = InitialDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
                using var scope = _scopeFactory.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<ScmWorkOrderStore>();
                var removed = await store.CleanupRetainedAsync(stoppingToken).ConfigureAwait(false);
                if (removed > 0)
                    _logger.LogInformation("{Count} SCM-Arbeitsaufträge nach Ablauf der Retention entfernt.", removed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Die Retention-Bereinigung der SCM-Arbeitsaufträge ist fehlgeschlagen.");
            }
            delay = Interval;
        }
    }
}
