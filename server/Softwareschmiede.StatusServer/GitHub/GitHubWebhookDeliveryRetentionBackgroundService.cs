namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Periodische Retention der GitHub-Webhook-Eingangsbelege. Der Dienst bleibt
/// bewusst in der providerbezogenen GitHub-Komponente: Die SCM-neutrale Auftragsverwaltung
/// kennt weder Webhook-Rohpayloads noch Providerdetails. Fehler werden protokolliert und
/// beim nächsten Intervall erneut versucht.</summary>
public sealed class GitHubWebhookDeliveryRetentionBackgroundService : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<GitHubWebhookDeliveryRetentionBackgroundService> _logger;

    /// <summary>Erstellt den Hintergrunddienst.</summary>
    /// <param name="scopeFactory">Scope-Fabrik für den scoped Retention-Dienst.</param>
    /// <param name="logger">Logger.</param>
    public GitHubWebhookDeliveryRetentionBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<GitHubWebhookDeliveryRetentionBackgroundService> logger)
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
                var retention = scope.ServiceProvider.GetRequiredService<GitHubWebhookDeliveryRetentionService>();
                var scrubbed = await retention.CleanupRetainedAsync(stoppingToken).ConfigureAwait(false);
                if (scrubbed > 0)
                    _logger.LogInformation("{Count} GitHub-Webhook-Rohpayloads nach Ablauf der Retention entfernt; Delivery-Metadaten und Hashes bleiben als Deduplizierungsschutz erhalten.", scrubbed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Die Retention-Bereinigung der GitHub-Webhook-Rohpayloads ist fehlgeschlagen.");
            }
            delay = Interval;
        }
    }
}
