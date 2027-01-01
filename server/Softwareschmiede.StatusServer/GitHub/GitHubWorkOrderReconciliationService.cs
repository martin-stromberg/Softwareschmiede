using System.Security.Cryptography;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Ergänzende Reconciliation verpasster GitHub-Aktivitäten nach einem
/// StatusServer-Ausfall. Der Dienst bildet API-Beobachtungen als webhook-äquivalente
/// Payloads durch denselben Transformer wie der Webhook-Primärweg ab und stellt nur
/// fachlich noch nicht vorhandene SCM-Arbeitsaufträge ein. Der Primärweg bleibt die
/// originalgetreue GitHub-Wiederzustellung verworfener Deliveries; dieser Dienst ist
/// das periodische API-Korrektiv.</summary>
public sealed class GitHubWorkOrderReconciliationService
{
    /// <summary>Überlappung der Scanfenster gegen Uhren- und Leserennen.</summary>
    public static readonly TimeSpan ScanOverlap = TimeSpan.FromMinutes(5);

    private readonly GitHubReconciliationCheckpointStore _checkpoints;
    private readonly GitHubReconciliationApiClient _apiClient;
    private readonly GitHubWebhookEventTransformer _transformer;
    private readonly ScmWorkOrderStore _workOrders;
    private readonly ScmConsumerKindWatermarkService _watermarks;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GitHubWorkOrderReconciliationService> _logger;

    /// <summary>Erstellt den Reconciliation-Dienst.</summary>
    /// <param name="checkpoints">Der persistente Fortschrittsspeicher.</param>
    /// <param name="apiClient">Der GitHub-Aktivitäts-API-Client.</param>
    /// <param name="transformer">Der vorhandene Webhook-Transformer.</param>
    /// <param name="workOrders">Der SCM-neutrale Auftragsspeicher.</param>
    /// <param name="watermarks">Der Watermark-Dienst des Backfill-Horizonts.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    /// <param name="logger">Der Logger.</param>
    public GitHubWorkOrderReconciliationService(
        GitHubReconciliationCheckpointStore checkpoints,
        GitHubReconciliationApiClient apiClient,
        GitHubWebhookEventTransformer transformer,
        ScmWorkOrderStore workOrders,
        ScmConsumerKindWatermarkService watermarks,
        TimeProvider timeProvider,
        ILogger<GitHubWorkOrderReconciliationService> logger)
    {
        ArgumentNullException.ThrowIfNull(checkpoints);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(transformer);
        ArgumentNullException.ThrowIfNull(workOrders);
        ArgumentNullException.ThrowIfNull(watermarks);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _checkpoints = checkpoints;
        _apiClient = apiClient;
        _transformer = transformer;
        _workOrders = workOrders;
        _watermarks = watermarks;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Gleicht alle aktuell zugeordneten Repositories einer Anbindung ab.
    /// Fehler eines Repositories werden isoliert und setzen nur dessen Fortschritt nicht fort.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das aggregierte Reconciliation-Ergebnis.</returns>
    public async Task<GitHubWorkOrderReconciliationResult> ReconcileConnectionAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default)
    {
        var targets = await _checkpoints.ListTargetsAsync(connectionId, cancellationToken).ConfigureAwait(false);
        var repositoriesScanned = 0;
        var candidatesSeen = 0;
        var ordersCreated = 0;
        var failures = new List<GitHubWorkOrderReconciliationFailure>();
        var enabledConsumerKinds = await _workOrders.ListEnabledConsumerKindsAsync(cancellationToken).ConfigureAwait(false);

        // Backfill-Horizont der Reconciliation (verbindlich, AK2): Der effektive
        // Watermark je Consumer-Art begrenzt sowohl das initiale Scanfenster als auch
        // jeden einzelnen Kandidaten — Ereignisse vor dem Horizont der Art werden
        // niemals eingestellt, auch dann nicht, wenn sie im Scanfenster liegen.
        var deploymentWatermarkUtc = await _watermarks.GetDeploymentWatermarkAsync(cancellationToken).ConfigureAwait(false);
        var effectiveWatermarks = new Dictionary<ScmWorkOrderConsumerKind, DateTimeOffset?>();
        foreach (var kind in enabledConsumerKinds)
        {
            effectiveWatermarks[kind] = await _watermarks.GetEffectiveWatermarkAsync(kind, cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var target in targets)
        {
            var scanStartedUtc = _timeProvider.GetUtcNow();
            // Initial-Baseline-Floor: Ohne je gesetzten Scan-Fortschritt startet das
            // Fenster niemals vor der Bereitstellung des nachrüstungsfähigen Serverstands
            // (die RepositoryLinkedUtc-Massenanlage-Falle). Fortschreitende Checkpoints
            // laufen unverändert weiter — das 5-Minuten-Überlappungsfenster ist per
            // Konstruktion massenanlagesicher, und die consumer-art-scharfe Begrenzung
            // übernimmt der Kandidatenfilter unten.
            var initialBaselineUtc = deploymentWatermarkUtc is not null && target.RepositoryLinkedUtc < deploymentWatermarkUtc
                ? deploymentWatermarkUtc.Value
                : target.RepositoryLinkedUtc;
            var baselineUtc = target.LastScanUtc ?? initialBaselineUtc;
            var sinceUtc = baselineUtc.Subtract(ScanOverlap);
            try
            {
                var candidates = await _apiClient.ListCreatedActivityAsync(
                        connectionId,
                        target.InstallationId,
                        target.FullName,
                        sinceUtc,
                        cancellationToken)
                    .ConfigureAwait(false);
                candidatesSeen += candidates.Count;

                var candidateErrors = 0;
                var createdForTarget = 0;
                foreach (var candidate in candidates)
                {
                    try
                    {
                        var sourceDeliveryKey = CreateSourceDeliveryKey(candidate);
                        var transformation = await _transformer.TransformAsync(
                                connectionId,
                                candidate.EventType,
                                candidate.Payload,
                                sourceDeliveryKey,
                                cancellationToken)
                            .ConfigureAwait(false);
                        if (!transformation.IsSupported || transformation.WorkOrder is null)
                            continue;

                        foreach (var consumerKind in enabledConsumerKinds)
                        {
                            // Kandidaten-Watermark-Filter (gleiche Watermark-Logik wie
                            // die Fanout-Nachrüstung): Ereignisse vor dem Horizont der
                            // Art werden auch innerhalb des Scanfensters nicht eingestellt.
                            // Ein fehlender Horizont ist nur auf nie initialisierten
                            // Datenbanken möglich (der Initializer setzt den
                            // Bereitstellungs-Watermark beim Serverstart zwingend) —
                            // dort gilt unverändert das bisherige Verhalten.
                            var kindWatermark = effectiveWatermarks.GetValueOrDefault(consumerKind);
                            if (kindWatermark is not null && candidate.CreatedAtUtc < kindWatermark.Value)
                                continue;

                            if (await _workOrders.TryAddPendingIfAbsentAsync(
                                    transformation.WorkOrder with { ConsumerKind = consumerKind },
                                    cancellationToken).ConfigureAwait(false))
                            {
                                createdForTarget++;
                            }
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        candidateErrors++;
                        _logger.LogWarning(
                            ex,
                            "Reconciliation-Kandidat {EventType} von {Repository} (Installation {InstallationId}) konnte nicht übernommen werden.",
                            candidate.EventType,
                            target.FullName,
                            target.InstallationId);
                    }
                }

                if (candidateErrors == 0)
                {
                    await _checkpoints.MarkScanCompletedAsync(
                            connectionId,
                            target.InstallationId,
                            target.RepositoryId,
                            scanStartedUtc,
                            cancellationToken)
                        .ConfigureAwait(false);
                    repositoriesScanned++;
                    ordersCreated += createdForTarget;
                    _logger.LogInformation(
                        "GitHub-Reconciliation von {Repository} (Anbindung {ConnectionId}, Installation {InstallationId}): {CandidateCount} Kandidaten, {CreatedCount} neue Aufträge, Scanfenster seit {SinceUtc}.",
                        target.FullName,
                        connectionId,
                        target.InstallationId,
                        candidates.Count,
                        createdForTarget,
                        sinceUtc);
                }
                else
                {
                    ordersCreated += createdForTarget;
                    failures.Add(new GitHubWorkOrderReconciliationFailure(
                        target.InstallationId,
                        target.RepositoryId,
                        target.FullName,
                        $"{candidateErrors} Kandidaten konnten nicht übernommen werden."));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures.Add(new GitHubWorkOrderReconciliationFailure(
                    target.InstallationId,
                    target.RepositoryId,
                    target.FullName,
                    ex.Message));
                _logger.LogWarning(
                    ex,
                    "GitHub-Reconciliation von {Repository} (Anbindung {ConnectionId}, Installation {InstallationId}) fehlgeschlagen; der Checkpoint bleibt unverändert.",
                    target.FullName,
                    connectionId,
                    target.InstallationId);
            }
        }

        return new GitHubWorkOrderReconciliationResult(
            connectionId,
            targets.Count,
            repositoriesScanned,
            candidatesSeen,
            ordersCreated,
            failures);
    }

    private static string CreateSourceDeliveryKey(GitHubReconciliationCandidate candidate)
    {
        var payloadHash = Convert.ToHexString(SHA256.HashData(candidate.Payload)).ToLowerInvariant()[..16];
        return $"api-reconciliation/{candidate.EventType}/{candidate.CreatedAtUtc.ToUnixTimeSeconds()}/{payloadHash}";
    }
}

/// <summary>Aggregiertes Ergebnis der Aktivitäts-Reconciliation einer Anbindung.</summary>
/// <param name="ConnectionId">Die serverseitige Anbindungs-Id.</param>
/// <param name="TargetsFound">Die Anzahl aktuell zugeordneter Repositories.</param>
/// <param name="RepositoriesScanned">Die Anzahl vollständig erfolgreich gescannter Repositories.</param>
/// <param name="CandidatesSeen">Die Anzahl im Scanfenster gesehener Aktivitätskandidaten.</param>
/// <param name="OrdersCreated">Die Anzahl neu persistierter SCM-Arbeitsaufträge.</param>
/// <param name="Failures">Die repository-bezogenen Fehler.</param>
public sealed record GitHubWorkOrderReconciliationResult(
    Guid ConnectionId,
    int TargetsFound,
    int RepositoriesScanned,
    int CandidatesSeen,
    int OrdersCreated,
    IReadOnlyList<GitHubWorkOrderReconciliationFailure> Failures);

/// <summary>Fehler der Reconciliation eines einzelnen Repositories.</summary>
/// <param name="InstallationId">Die numerische GitHub-Installations-Id.</param>
/// <param name="RepositoryId">Die numerische GitHub-Repository-Id.</param>
/// <param name="RepositoryFullName">Der vollständige Repository-Name.</param>
/// <param name="Error">Die credentialfreie Fehlerbeschreibung.</param>
public sealed record GitHubWorkOrderReconciliationFailure(
    long InstallationId,
    long RepositoryId,
    string RepositoryFullName,
    string Error);
