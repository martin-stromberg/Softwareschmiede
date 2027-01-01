using Microsoft.Extensions.Options;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Seltener periodischer Abgleich der Installation↔Repository-Zuordnung über
/// die GitHub-App-API als Korrektiv gegen verpasste Webhooks und Serverausfälle.
/// Der Dienst läuft einmal nach kurzer Initialverzögerung (deckt den Ausfallzeitraum
/// des Servers ab) und danach im konfigurierten Intervall. Fehler werden protokolliert
/// und beenden weder den Dienst noch den Host.</summary>
public sealed class GitHubAppInstallationSyncBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<GitHubAppInstallationSyncBackgroundService> _logger;
    private readonly GitHubInstallationSyncOptions _options;

    /// <summary>Erstellt den Hintergrunddienst.</summary>
    /// <param name="scopeFactory">Die Scope-Factory für scoped Abhängigkeiten.</param>
    /// <param name="options">Die Abgleichsoptionen.</param>
    /// <param name="logger">Der Logger.</param>
    public GitHubAppInstallationSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<GitHubInstallationSyncOptions> options,
        ILogger<GitHubAppInstallationSyncBackgroundService> logger)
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
        if (!_options.Enabled)
        {
            _logger.LogInformation("Periodischer GitHub-Installationsabgleich ist deaktiviert.");
            return;
        }

        var initialDelay = TimeSpan.FromSeconds(Math.Max(1, _options.InitialDelaySeconds));
        var interval = TimeSpan.FromMinutes(Math.Max(1, _options.IntervalMinutes));
        _logger.LogInformation(
            "Periodischer GitHub-Installationsabgleich aktiv: erster Lauf nach {InitialDelaySeconds} s, Intervall {IntervalMinutes} min.",
            initialDelay.TotalSeconds,
            interval.TotalMinutes);

        var nextDelay = initialDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(nextDelay, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            await RunSyncCycleAsync(stoppingToken).ConfigureAwait(false);
            nextDelay = interval;
        }
    }

    private async Task RunSyncCycleAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var syncService = scope.ServiceProvider.GetRequiredService<GitHubAppInstallationSyncService>();
            var results = await syncService.SyncAllAsync(stoppingToken).ConfigureAwait(false);
            foreach (var failure in results.Where(r => !r.Succeeded))
            {
                _logger.LogWarning(
                    "Installationsabgleich der Anbindung {ConnectionId} ({ConnectionName}) ohne Erfolg: {Error}",
                    failure.ConnectionId,
                    failure.ConnectionName,
                    failure.Error);
            }

            // Ergänzende Reconciliation verpasster Aktivität: Sie läuft bewusst im selben
            // seltenen Korrektivrhythmus unmittelbar nach dem Installationsabgleich, damit
            // nur die aktuell bestätigte Installation↔Repository-Zuordnung gelesen wird.
            // Eine fehlgeschlagene Anbindung wird übersprungen; ihre Aktivität wird nach
            // dem nächsten erfolgreichen Installationsabgleich bzw. durch GitHub-Wiederzustellung
            // der verworfenen Deliveries nachgeholt.
            var reconciliation = scope.ServiceProvider.GetRequiredService<GitHubWorkOrderReconciliationService>();
            foreach (var succeeded in results.Where(r => r.Succeeded))
            {
                var reconciliationResult = await reconciliation
                    .ReconcileConnectionAsync(succeeded.ConnectionId, stoppingToken)
                    .ConfigureAwait(false);
                foreach (var failure in reconciliationResult.Failures)
                {
                    _logger.LogWarning(
                        "GitHub-Reconciliation der Anbindung {ConnectionId}, Repository {Repository} ({RepositoryId}) ohne Erfolg: {Error}",
                        succeeded.ConnectionId,
                        failure.RepositoryFullName,
                        failure.RepositoryId,
                        failure.Error);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Herunterfahren — kein Fehler.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Periodischer GitHub-Installationsabgleich fehlgeschlagen.");
        }
    }
}

/// <summary>Konfiguration des periodischen Installationsabgleichs
/// (Konfigurationsabschnitt <c>GitHubInstallationSync</c>).</summary>
public sealed class GitHubInstallationSyncOptions
{
    /// <summary>Der Konfigurationsabschnitt.</summary>
    public const string SectionName = "GitHubInstallationSync";

    /// <summary>Ob der periodische Abgleich aktiv ist (Standard: aktiv).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Das Abgleichsintervall in Minuten (Standard: 360 = 6 Stunden —
    /// seltener Abgleich als Korrektiv, der Primärweg sind die Webhooks).</summary>
    public int IntervalMinutes { get; set; } = 360;

    /// <summary>Die Verzögerung des ersten Abgleichs nach Serverstart in Sekunden
    /// (Standard: 30 — deckt Ausfallzeiträume zeitnah ab, ohne den Start zu belasten).</summary>
    public int InitialDelaySeconds { get; set; } = 30;
}
