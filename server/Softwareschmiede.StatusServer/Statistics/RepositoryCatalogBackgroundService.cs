using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Options;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Verzögert startender Hintergrunddienst des Repository-Katalogs: führt einmalig
/// den historischen Webhook-Backfill batchweise (maximal 200 Zeilen je Batch) aus und scannt
/// danach alle 15 Minuten die kleinen indizierten Installations-/SCM-Bestände. Der Dienst
/// ruft keine Issue-Statistikdaten ab und ist per
/// <c>RepositoryStatistics:CatalogHostedServiceEnabled=false</c> abschaltbar.</summary>
public sealed class RepositoryCatalogBackgroundService : BackgroundService
{
    /// <summary>Fester <c>ServerSettings</c>-Schlüssel, der einen erfolgreich abgeschlossenen
    /// Backfill verhindert Wiederholung nach dem Neustart.</summary>
    public const string BackfillCompletedKey = "repository-catalog-webhook-backfill-completed";

    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMinutes(15);
    private const int BackfillBatchSize = 200;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RepositoryCatalogBackgroundService> _logger;
    private readonly RepositoryStatisticsOptions _options;

    /// <summary>Erstellt den Hintergrunddienst.</summary>
    /// <param name="scopeFactory">Die Scope-Factory.</param>
    /// <param name="options">Die Statistikoptionen.</param>
    /// <param name="logger">Der Logger.</param>
    public RepositoryCatalogBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<RepositoryStatisticsOptions> options,
        ILogger<RepositoryCatalogBackgroundService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.CatalogHostedServiceEnabled)
        {
            _logger.LogInformation("Repository-Katalog-Hintergrunddienst ist deaktiviert.");
            return;
        }

        try
        {
            await Task.Delay(InitialDelay, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunActivationAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Repository-Katalog-Aktivierung fehlgeschlagen; nächster Versuch folgt intervallgesteuert.");
            }

            try
            {
                await Task.Delay(ScanInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunActivationAsync(CancellationToken stoppingToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        var catalog = scope.ServiceProvider.GetRequiredService<RepositoryCatalogService>();

        var backfillDone = await db.ServerSettings
            .AnyAsync(s => s.Key == BackfillCompletedKey, stoppingToken)
            .ConfigureAwait(false);
        if (!backfillDone)
        {
            var processed = await catalog.BackfillWebhookRepositoriesAsync(
                BackfillBatchSize, stoppingToken).ConfigureAwait(false);
            var total = await catalog.CountWebhookDeliveriesAsync(stoppingToken).ConfigureAwait(false);

            // Nach dem vollständigen Durchlauf verhindert der feste ServerSettings-Schlüssel
            // die Wiederholung nach dem Neustart.
            db.ServerSettings.Add(new ServerSetting { Key = BackfillCompletedKey, Value = "true" });
            await db.SaveChangesAsync(stoppingToken).ConfigureAwait(false);
            _logger.LogInformation(
                "Webhook-Katalog-Backfill abgeschlossen: {Processed} Zeilen verarbeitet (insgesamt {Total} Deliverys bekannt).",
                processed,
                total);
        }

        // Periodischer Scan der kleinen indizierten Installations-/SCM-Bestände.
        await catalog.EnsureSystemSourcesAsync(stoppingToken).ConfigureAwait(false);
    }
}
