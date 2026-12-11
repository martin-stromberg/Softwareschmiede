using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Statistics.Calculation;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Führt genau einen Repository-Statistiklauf in einem eigenen DI-Scope aus.
/// Implementiert die persistente Stage-Maschine (<c>Metadaten</c>, <c>Issues</c>,
/// <c>Loeschpruefung</c>, <c>Berechnung</c>) mit festem Scanfenster in der GitHub-Zeitdomäne,
/// Seitentransaktionen, binärer Neuverankerung, verifizierter Löschprüfung, Catch-up-Kette
/// und persistenter Backoff-Klassifikation. Der Runner löscht niemals Daten allein aufgrund
/// von Scan-Lücken; der einzige destruktive Pfad ist die direkte 404/410-Einzelverifikation.</summary>
public sealed class RepositoryStatisticsSyncRunner
{
    private const string StageMetadaten = "Metadaten";
    private const string StageIssues = "Issues";
    private const string StageLoeschpruefung = "Loeschpruefung";
    private const string StageBerechnung = "Berechnung";

    private readonly RepositoryStatisticsStore _store;
    private readonly GitHubStatisticsAccessService _accessService;
    private readonly GitHubRepositoryStatisticsApiClient _apiClient;
    private readonly RepositoryStatisticsSyncRequestService _requestService;
    private readonly RepositoryStatisticsOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RepositoryStatisticsSyncRunner> _logger;

    private int _pagesThisActivation;
    private DateTimeOffset _activationStartedUtc;

    /// <summary>Erstellt den Runner.</summary>
    /// <param name="store">Der Statistikspeicher.</param>
    /// <param name="accessService">Der Zugriffsdienst für Token der gewählten Credential-Identität.</param>
    /// <param name="apiClient">Der Statistik-API-Client.</param>
    /// <param name="requestService">Der Anforderungsdienst für die Catch-up-Kette.</param>
    /// <param name="options">Die Statistikoptionen.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    /// <param name="logger">Der Logger.</param>
    public RepositoryStatisticsSyncRunner(
        RepositoryStatisticsStore store,
        GitHubStatisticsAccessService accessService,
        GitHubRepositoryStatisticsApiClient apiClient,
        RepositoryStatisticsSyncRequestService requestService,
        IOptions<RepositoryStatisticsOptions> options,
        TimeProvider timeProvider,
        ILogger<RepositoryStatisticsSyncRunner> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(accessService);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(requestService);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _accessService = accessService;
        _apiClient = apiClient;
        _requestService = requestService;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Führt eine Lease-Aktivierung des Laufs aus. Endet bei Scan-Abschluss,
    /// Budget-Ausschöpfung (kooperatives Yield mit Status <c>Queued</c>), kontrolliertem
    /// Fehler oder Abbruch.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="leaseOwner">Die Lease-Besitzerkennung dieser Aktivierung.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task RunAsync(long repositoryId, string leaseOwner, CancellationToken cancellationToken)
    {
        _activationStartedUtc = _timeProvider.GetUtcNow();
        _pagesThisActivation = 0;

        try
        {
            await RunCoreAsync(repositoryId, leaseOwner, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Kooperative Cancellation: nach der letzten committed Seite wird der Status
            // best-effort wieder auf Queued gesetzt, damit der Lauf ohne Lease-Verwaistungswartezeit
            // fortgesetzt werden kann. Bereits persistierte Daten bleiben unverändert erhalten.
            await TryRequeueOnShutdownAsync(repositoryId, leaseOwner).ConfigureAwait(false);
        }
        catch (RepositoryStatisticsLeaseLostException)
        {
            // Die owner-geprüfte Lease-Erneuerung hat eine Fremdübernahme erkannt: Diese
            // Aktivierung endet still und schreibt weder Fortschritt noch Fehlerzustand —
            // der neue Lease-Besitzer führt den Lauf weiter.
            _logger.LogInformation(
                "Statistik-Lauf für Repository {RepositoryId} wird beendet, weil die Lease von einem anderen Worker übernommen wurde.",
                repositoryId);
        }
        catch (GitHubRepositoryStatisticsApiException ex)
        {
            await WriteFailureAsync(repositoryId, leaseOwner, ex).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await WriteFailureAsync(
                repositoryId,
                leaseOwner,
                new GitHubRepositoryStatisticsApiException(
                    GitHubRepositoryStatisticsApiException.CategoryNetwork,
                    "Netzwerk- oder Timeoutfehler während der Synchronisation.",
                    innerException: ex)).ConfigureAwait(false);
        }
    }

    private async Task RunCoreAsync(long repositoryId, string leaseOwner, CancellationToken cancellationToken)
    {
        var state = await _store.FindSyncStateAsync(repositoryId, cancellationToken).ConfigureAwait(false);
        var catalogEntry = await _store.FindCatalogEntryAsync(repositoryId, cancellationToken).ConfigureAwait(false);
        if (state is null || catalogEntry is null)
        {
            return;
        }

        for (; ; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsBudgetExhausted())
            {
                // Kooperatives Budget-Yield: Fortschrittsmarken sind committed; der Status
                // geht zurück auf Queued, damit der nächste Aktivierungszyklus ohne
                // Lease-Verwaistungswartezeit an derselben Stage fortsetzt.
                await PersistYieldAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
                return;
            }

            var stage = state.Stage ?? StageMetadaten;
            switch (stage)
            {
                case StageMetadaten:
                    await RunMetadataStageAsync(state, catalogEntry, leaseOwner, cancellationToken).ConfigureAwait(false);
                    break;
                case StageIssues:
                    var traversalDone = await RunIssueStageAsync(state, catalogEntry, leaseOwner, cancellationToken).ConfigureAwait(false);
                    if (!traversalDone)
                    {
                        // Budget innerhalb der Paginierung erschöpft: Schleifenrückkehr prüft das Budget erneut.
                        if (IsBudgetExhausted())
                        {
                            await PersistYieldAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
                            return;
                        }
                    }

                    break;
                case StageLoeschpruefung:
                    await RunDeletionVerificationStageAsync(state, catalogEntry, leaseOwner, cancellationToken).ConfigureAwait(false);
                    break;
                case StageBerechnung:
                    await RunCalculationStageAsync(state, catalogEntry, leaseOwner, cancellationToken).ConfigureAwait(false);
                    return;
                default:
                    // Unbekannte persistierte Stage: sicherheitshalber die Listenpaginierung fortsetzen.
                    state.Stage = StageIssues;
                    break;
            }

            // Der frisch gelesene Zustand kann durch die Stage-Übergänge jeweils committed worden sein.
            if (state.Status == GitHubRepositoryStatisticsSyncStatus.Succeeded
                || state.Status == GitHubRepositoryStatisticsSyncStatus.Failed
                || state.Status == GitHubRepositoryStatisticsSyncStatus.WaitingForRetry
                || state.Status == GitHubRepositoryStatisticsSyncStatus.Queued)
            {
                return;
            }
        }
    }

    // ---- Stage: Metadaten ----

    private async Task RunMetadataStageAsync(
        GitHubRepositoryStatisticsSyncState state,
        GitHubRepositoryCatalogEntry catalogEntry,
        string leaseOwner,
        CancellationToken cancellationToken)
    {
        // Frühe Besitzprüfung vor allen Stage-Mutationen: Der kanonische Katalog-Upsert
        // weiter unten speichert den Kontext vollständig (inklusive der verfolgten
        // Fortschrittsfelder); ein fremd übernommener Runner muss daher bereits hier enden.
        await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);

        var now = _timeProvider.GetUtcNow();
        var isNewScan = state.ScanStartedUtc is null;
        if (isNewScan)
        {
            state.ScanStartedUtc = now;
            state.ScanSinceUtc = state.ScanKind == GitHubRepositoryStatisticsScanKind.Incremental
                && state.WatermarkUtc is { } watermark
                    ? watermark - TimeSpan.FromMinutes(Math.Max(0, _options.ScanOverlapMinutes))
                    : null;
        }

        GitHubStatisticsCredential credential;
        GitHubRepositoryMetadataResult metadata;
        if (state.CredentialKind is null)
        {
            // Erstauswahl: Kandidatenreihenfolge Installation(en), PAT, anonym; ein Kandidat
            // gilt erst mit lesbaren Metadaten UND valider Issues-Probe als verwendbar.
            var selection = await _accessService.SelectCredentialForScanAsync(
                state.RepositoryId,
                catalogEntry.FullName,
                state.ScanKind,
                state.ScanSinceUtc,
                cancellationToken).ConfigureAwait(false);
            credential = selection.Credential;
            metadata = selection.Metadata;
            state.CredentialKind = credential.Kind;
            state.CredentialConnectionId = credential.ConnectionId;
            state.CredentialInstallationId = credential.InstallationId;
        }
        else
        {
            // Fortsetzung: ausschließlich die persistierte Scan-Credential-Identität; kein Wechsel.
            credential = ReconstructCredential(state);
            metadata = await ExecuteWithTokenRefreshAsync(
                credential,
                (t, ct) => _apiClient.GetRepositoryByIdAsync(state.RepositoryId, catalogEntry.FullName, t, ct),
                cancellationToken).ConfigureAwait(false);
        }

        // Kanonische Metadaten der vertrauenswürdigen API-Quelle in den Katalog übernehmen.
        if (metadata.RepositoryId > 0)
        {
            await _store.UpsertCatalogEntryAsync(
                metadata.RepositoryId,
                metadata.Owner,
                metadata.Name,
                metadata.HtmlUrl,
                metadata.CreatedUtc,
                RepositoryDiscoverySource.None,
                updateCanonicalMetadata: true,
                cancellationToken).ConfigureAwait(false);
        }

        // Die feste Scan-Obergrenze wird einmalig beim fachlichen Scanstart aus dem
        // GitHub-Date-Header der prüfenden Metadatenantwort bestimmt und niemals ersetzt.
        if (state.ScanThroughUtc is null)
        {
            state.ScanThroughUtc = metadata.ResponseDateUtc is { } githubDate
                ? FloorToSeconds(githubDate - TimeSpan.FromSeconds(10))
                : FloorToSeconds(now - TimeSpan.FromSeconds(Math.Max(0, _options.ClockSkewSafetySeconds)));
        }

        state.Stage = StageIssues;
        state.LastAttemptUtc = now;
        await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
        await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---- Stage: Issues ----

    /// <summary>Führt die Listenpaginierung fort. Rückgabe <c>true</c>, wenn die Traversierung
    /// das feste Scanfenster-Ende erreichte und die nächste Stage persistiert wurde.</summary>
    private async Task<bool> RunIssueStageAsync(
        GitHubRepositoryStatisticsSyncState state,
        GitHubRepositoryCatalogEntry catalogEntry,
        string leaseOwner,
        CancellationToken cancellationToken)
    {
        var credential = ReconstructCredential(state);

        // Neuverankerung nach Wiederaufnahme eines bereits begonnenen Scans.
        if (state.ResumeAnchorUtc is not null && state.NextPage > 1)
        {
            state.NextPage = await ReanchorAsync(state, catalogEntry, credential, leaseOwner, cancellationToken).ConfigureAwait(false);
            state.ResumeAnchorUtc = null;
            await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
            await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var pageSize = Math.Clamp(_options.PageSize, 1, 100);
        while (!IsBudgetExhausted())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var page = await ExecuteWithTokenRefreshAsync(
                credential,
                (t, ct) => _apiClient.GetIssuePageAsync(
                    state.RepositoryId, catalogEntry.FullName, state.ScanKind, state.ScanSinceUtc,
                    state.NextPage, pageSize, t, ct),
                cancellationToken).ConfigureAwait(false);
            _pagesThisActivation++;

            var scanThrough = state.ScanThroughUtc ?? _timeProvider.GetUtcNow();
            var boundaryReached = false;
            DateTimeOffset? previousKey = null;
            var inWindow = new List<GitHubRepositoryIssueItem>();
            foreach (var item in page.Items)
            {
                var key = state.ScanKind == GitHubRepositoryStatisticsScanKind.Full ? item.CreatedUtc : item.UpdatedUtc;
                if (previousKey is { } previous && key < previous)
                {
                    throw new GitHubRepositoryStatisticsApiException(
                        GitHubRepositoryStatisticsApiException.CategoryInvalidResponse,
                        "Die Sortierschlüssel der Issues-Rohseite sind nicht monoton nichtfallend.");
                }

                previousKey = key;
                if (key > scanThrough)
                {
                    // Erster Rohdatensatz oberhalb der festen Obergrenze: die Paginierung endet
                    // nach dieser Seite; Datensätze oberhalb werden nicht persistiert.
                    boundaryReached = true;
                    break;
                }

                inWindow.Add(item);
            }

            // Seitentransaktion: validierte In-Fenster-Datensätze upserten, rekonstruierte
            // Ereignisse pflegen und erst danach Fortschrittsmarken committen.
            await using (var transaction = await _store.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
            {
                var seenUtc = _timeProvider.GetUtcNow();
                var skippedPullRequests = 0;
                var issueRows = new List<GitHubRepositoryIssue>(inWindow.Count);
                foreach (var item in inWindow)
                {
                    if (item.IsPullRequest)
                    {
                        skippedPullRequests++;
                        continue;
                    }

                    issueRows.Add(new GitHubRepositoryIssue
                    {
                        RepositoryId = state.RepositoryId,
                        Number = item.Number,
                        IssueId = item.IssueId,
                        State = item.State,
                        CreatedUtc = item.CreatedUtc,
                        UpdatedUtc = item.UpdatedUtc,
                        ClosedUtc = item.ClosedUtc,
                    });
                }

                // Mengenorientierte Seitenverarbeitung: Stammdaten und rekonstruierte Events
                // der gesamten Seite werden mit wenigen gebündelten Datenbankzugriffen
                // vorbereitet und erst zusammen mit den Fortschrittsmarken committed.
                await _store.UpsertIssueBatchAsync(issueRows, seenUtc, cancellationToken).ConfigureAwait(false);

                state.ProcessedPages++;
                state.ProcessedIssueCount += inWindow.Count(i => !i.IsPullRequest);
                state.SkippedPullRequestCount += skippedPullRequests;
                state.NextPage++;
                if (page.Items.Count > 0)
                {
                    var lastRaw = page.Items[^1];
                    state.ResumeAnchorUtc = state.ScanKind == GitHubRepositoryStatisticsScanKind.Full
                        ? lastRaw.CreatedUtc
                        : lastRaw.UpdatedUtc;
                }

                state.Stage = StageIssues;
                state.NoProgressFailureCount = 0;
                // Owner-geprüfte Lease-Erneuerung innerhalb der Seitentransaktion: Das bedingte
                // UPDATE hält den SQLite-Schreib-Lock bis zum Commit; bei Fremdübernahme wird
                // die gesamte Seite zurückgerollt und die Aktivierung kontrolliert beendet.
                await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
                await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            // Deterministisches Ende: Fenstergrenze erreicht oder rohe Elementzahl kleiner PageSize.
            if (boundaryReached || page.Items.Count < pageSize)
            {
                state.Stage = state.ScanKind == GitHubRepositoryStatisticsScanKind.Full
                    ? StageLoeschpruefung
                    : StageBerechnung;
                await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
                await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
        }

        return false;
    }

    /// <summary>Binäre Neuverankerung über mutable Offset-Paginierung. Sondierungsseiten
    /// zählen auf das Seitenbudget, aber nicht als verarbeitete Scanseiten; ihre Inhalte
    /// werden nicht upsertet. Ein Rewind auf Seite 1 erfolgt nur bei leerem Kandidaten oder
    /// nachgewiesener Ordnungsverletzung; Sondierungsfehler (auch vorübergehende) werden
    /// ungefiltert weitergeworfen und über den regulären Fehler-/Retry-Pfad behandelt, weil
    /// ein vorübergehender Fehler keinen destruktiven Neubeginn der Traversierung rechtfertigt.</summary>
    private async Task<int> ReanchorAsync(
        GitHubRepositoryStatisticsSyncState state,
        GitHubRepositoryCatalogEntry catalogEntry,
        GitHubStatisticsCredential credential,
        string leaseOwner,
        CancellationToken cancellationToken)
    {
        var anchor = state.ResumeAnchorUtc;
        if (anchor is null)
        {
            return 1;
        }

        var pageSize = Math.Clamp(_options.PageSize, 1, 100);
        var low = 1;
        var high = Math.Max(1, state.NextPage - 1);
        int? candidate = null;
        while (low <= high)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsBudgetExhausted())
            {
                // Budgetschonende Fortsetzung: konservativ bei der zuletzt bekannten Position bleiben.
                // Ohne bereits gefundenen Kandidaten ist das die zuletzt committed Seite
                // (state.NextPage), nicht Seite 1 — sonst würde ein einzelnes unglückliches
                // Budget-Timing die gesamte bisherige Traversierung erneut auslösen.
                return candidate is null ? Math.Max(1, state.NextPage) : Math.Max(1, candidate.Value - 1);
            }

            var mid = (low + high) / 2;
            // Sondierungsfehler jeder Kategorie werden bewusst ungefiltert weitergeworfen:
            // ein Fallback auf Seite 1 wäre destruktiv für den Fortschritt, deshalb übernimmt
            // der reguläre Fehler-/Retry-Pfad der Stage-Maschine die Behandlung.
            var probe = await ExecuteWithTokenRefreshAsync(
                credential,
                (t, ct) => _apiClient.GetIssuePageAsync(
                    state.RepositoryId, catalogEntry.FullName, state.ScanKind, state.ScanSinceUtc,
                    mid, pageSize, t, ct),
                cancellationToken).ConfigureAwait(false);

            _pagesThisActivation++;
            await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
            await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            if (probe.Items.Count == 0)
            {
                high = mid - 1;
                continue;
            }

            DateTimeOffset? previousKey = null;
            var ordered = true;
            foreach (var item in probe.Items)
            {
                var key = state.ScanKind == GitHubRepositoryStatisticsScanKind.Full ? item.CreatedUtc : item.UpdatedUtc;
                if (previousKey is { } previous && key < previous)
                {
                    ordered = false;
                    break;
                }

                previousKey = key;
            }

            if (!ordered)
            {
                // Ordnungsverletzung: sicherheitshalber bei Seite 1 neu beginnen; nichts wird gelöscht.
                return 1;
            }

            var lastRaw = probe.Items[^1];
            var lastKey = state.ScanKind == GitHubRepositoryStatisticsScanKind.Full ? lastRaw.CreatedUtc : lastRaw.UpdatedUtc;
            if (lastKey < anchor.Value)
            {
                low = mid + 1;
            }
            else
            {
                candidate = mid;
                high = mid - 1;
            }
        }

        // Konservatives Rewind um eine Seite; Upserts und Event-Dedup sind idempotent.
        return candidate is null ? 1 : Math.Max(1, candidate.Value - 1);
    }

    // ---- Stage: Loeschpruefung ----

    private async Task RunDeletionVerificationStageAsync(
        GitHubRepositoryStatisticsSyncState state,
        GitHubRepositoryCatalogEntry catalogEntry,
        string leaseOwner,
        CancellationToken cancellationToken)
    {
        var credential = ReconstructCredential(state);

        // Vor der ersten Einzelprüfung werden die Repository-Metadaten mit derselben
        // Scan-Credential erneut gelesen; ein Fehlschlag überführt ohne jede Löschung
        // in den Fehler-/Retry-Pfad. Die Antwort wird diesmal ausgewertet: die frisch
        // kanonische full_name-Adresse verkleinert das Umbenennungsfenster der nachfolgenden
        // Einzelverifikationen, und eine numerische Id-Abweichung ist ein Identitätszweifel,
        // bei dem konservativ keinerlei Löschung erfolgt.
        var verificationMetadata = await ExecuteWithTokenRefreshAsync(
            credential,
            (t, ct) => _apiClient.GetRepositoryByIdAsync(state.RepositoryId, catalogEntry.FullName, t, ct),
            cancellationToken).ConfigureAwait(false);

        if (verificationMetadata.RepositoryId != state.RepositoryId)
        {
            // Die numerische Route und die Namensroute liefern widersprüchliche Identitäten
            // (Umbenennung mit Namenswiedervergabe): Mehrdeutigkeit — kein destruktiver Pfad.
            _logger.LogWarning(
                "Löschprüfung von Repository {RepositoryId} wird übersprungen, weil die numerische Identität nicht bestätigt werden konnte (aufgelöste Id {ResolvedId}).",
                state.RepositoryId,
                verificationMetadata.RepositoryId);
            state.Stage = StageBerechnung;
            await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
            await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var verificationFullName = string.IsNullOrWhiteSpace(verificationMetadata.FullName)
            ? catalogEntry.FullName
            : verificationMetadata.FullName;

        var scanStarted = state.ScanStartedUtc ?? _timeProvider.GetUtcNow();
        var candidates = (await _store.ListDeletionCandidatesAsync(state.RepositoryId, scanStarted, cancellationToken).ConfigureAwait(false))
            .ToList();
        if (state.DeletionCandidateCount == 0 && candidates.Count > 0)
        {
            state.DeletionCandidateCount = candidates.Count;
            await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
            await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var budget = Math.Max(1, _options.MaxDeletionVerificationsPerFullScan);
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (state.DeletionVerifiedCount >= budget || IsBudgetExhausted())
            {
                break;
            }

            // Jede Einzelprüfung wird in einer eigenen kleinen Transaktion committed.
            GitHubRepositoryIssueItem? verified = null;
            var deleted = false;
            try
            {
                verified = await ExecuteWithTokenRefreshAsync(
                    credential,
                    (t, ct) => _apiClient.GetIssueByNumberAsync(verificationFullName, candidate.Number, t, ct),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (GitHubRepositoryStatisticsApiException ex) when (
                ex.Category == GitHubRepositoryStatisticsApiException.CategoryNotFound
                && ex.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
            {
                // Einziger destruktiver Pfad: direkte 404/410-Einzelverifikation nach
                // erfolgreicher erneuter Metadatenprüfung — allerdings nur, wenn der
                // verwendete owner/name-Pfad in diesem Moment nachweislich noch demselben
                // numerischen Repository gehört. Wurde das Repository während des Scans
                // umbenannt und der Name anschließend von einem fremden Repository
                // übernommen, bezieht sich ein 404/410 auf das fremde namensgleiche
                // Repository und ist kein Löschbeweis: Bei Identitätszweifel wird
                // konservativ nicht gelöscht.
                deleted = await ConfirmDeletionIdentityAsync(
                    state.RepositoryId, verificationFullName, credential, cancellationToken).ConfigureAwait(false);
                if (!deleted)
                {
                    _logger.LogWarning(
                        "Löschprüfung von Repository {RepositoryId}: Nummer {Number} bleibt erhalten, weil die numerische Repository-Identität des Namenspfads nicht bestätigt werden konnte.",
                        state.RepositoryId,
                        candidate.Number);
                }
            }

            if (deleted)
            {
                await _store.DeleteIssueAsync(state.RepositoryId, candidate.Number, cancellationToken).ConfigureAwait(false);
            }
            else if (verified is not null)
            {
                if (verified.IsPullRequest)
                {
                    // PR-Antwort: inkonsistent, die Zeile bleibt vorsorglich erhalten.
                    _logger.LogWarning(
                        "Löschprüfung von Repository {RepositoryId}: Nummer {Number} ist ein Pull Request; Zeile bleibt erhalten.",
                        state.RepositoryId,
                        candidate.Number);
                }
                else
                {
                    // Auch der nicht-destruktive 200-Zweig darf fremde Stammdaten nicht über die
                    // lokale Zeile schreiben: Wurde das Repository nach der Metadatenprüfung
                    // umbenannt und der Name von einem fremden Repository mit kollidierender
                    // Issue-Nummer übernommen, liefert die Prüfung unter dem inzwischen fremden
                    // Namenspfad ein 200 mit fremden Issue-Daten. Die Antwort wird daher vor
                    // dem Upsert identitätsgeprüft; bei Zweifel bleibt die Zeile unverändert.
                    var identityConfirmed = await ConfirmVerifiedIssueIdentityAsync(
                        state.RepositoryId, verificationFullName, verified, credential, cancellationToken).ConfigureAwait(false);
                    if (!identityConfirmed)
                    {
                        _logger.LogWarning(
                            "Löschprüfung von Repository {RepositoryId}: Nummer {Number} wird nicht aktualisiert, weil die numerische Repository-Identität der 200-Antwort nicht bestätigt werden konnte.",
                            state.RepositoryId,
                            candidate.Number);
                    }
                    else
                    {
                        await using var transaction = await _store.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                        var entity = await _store.UpsertIssueAsync(
                            new GitHubRepositoryIssue
                            {
                                RepositoryId = state.RepositoryId,
                                Number = verified.Number,
                                IssueId = verified.IssueId,
                                State = verified.State,
                                CreatedUtc = verified.CreatedUtc,
                                UpdatedUtc = verified.UpdatedUtc,
                                ClosedUtc = verified.ClosedUtc,
                            },
                            _timeProvider.GetUtcNow(),
                            cancellationToken).ConfigureAwait(false);
                        await _store.MaintainReconstructedEventsAsync(entity, cancellationToken).ConfigureAwait(false);
                        await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            state.DeletionVerifiedCount++;
            state.NoProgressFailureCount = 0;
            await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
            await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        // Übrige Kandidaten über dem Budget bleiben ausdrücklich erhalten und werden in
        // einem späteren Full-Scan erneut geprüft.
        state.Stage = StageBerechnung;
        await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
        await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Identitätsprüfung einer 200-Einzelissue-Antwort vor dem Upsert ihrer Stammdaten.
    /// Das im Payload enthaltene <c>repository_url</c>-Feld wird zunächst streng gegen den
    /// verwendeten Namenspfad validiert: Ein fehlender Wert ist unkritisch, ein vorhandener,
    /// aber abweichender oder unstrukturierter Wert (z. B. nach einer Umleitung auf einen
    /// zwischenzeitlich erneut umbenannten Namen) ist ein Identitätszweifel und verhindert
    /// den Upsert ohne weiteren Request. Weil <c>repository_url</c> namens- und nicht
    /// id-basiert ist, kann selbst ein exakt passender Wert die numerische Identität nicht
    /// beweisen — bei Namenswiedervergabe zeigt das Feld des fremden Repositories auf denselben
    /// Namen wie die Anfrage. Daher ist in jedem verbleibenden Fall (passend oder fehlend)
    /// dieselbe numerische Bestätigung des Namenspfads wie im 404/410-Löschzweig erforderlich;
    /// nur bei bestätigter numerischer Identität wird upsertet. Infrastrukturfehler der
    /// Bestätigung werden wie dort nicht verschluckt.</summary>
    private async Task<bool> ConfirmVerifiedIssueIdentityAsync(
        long repositoryId,
        string fullName,
        GitHubRepositoryIssueItem item,
        GitHubStatisticsCredential credential,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(item.RepositoryUrl)
            && !RepositoryUrlMatchesNamePath(item.RepositoryUrl, fullName))
        {
            return false;
        }

        return await ConfirmDeletionIdentityAsync(repositoryId, fullName, credential, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Strenge strukturelle Prüfung des namensbasierten <c>repository_url</c>-Feldes:
    /// Es muss eine absolute HTTPS-URL mit genau dem Pfad <c>/repos/{owner}/{name}</c> des
    /// verwendeten Namenspfads sein (Groß-/Kleinschreibung irrelevant, weil GitHub-Namen
    /// case-insensitiv sind). Jede Abweichung gilt als Identitätszweifel.</summary>
    private static bool RepositoryUrlMatchesNamePath(string repositoryUrl, string fullName)
    {
        if (!Uri.TryCreate(repositoryUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        var expectedPath = "/repos/" + fullName;
        return string.Equals(uri.AbsolutePath.TrimEnd('/'), expectedPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Numerische Identitätsbestätigung des verwendeten Namenspfads unmittelbar
    /// nach einer Einzelissue-Verifikation: Nur wenn <c>GET /repos/{owner}/{repo}</c>
    /// denselben numerischen Adressraum wie den des Scans bestätigt, ist das Fehlen der
    /// Issue-Nummer ein eindeutiger Löschbeweis bzw. eine 200-Antwort diesem Repository
    /// zuzuordnen. Ein 404/410 der Metadaten oder eine
    /// abweichende numerische Id (Umbenennung mit Namenswiedervergabe) gilt als
    /// Mehrdeutigkeit und verhindert die Löschung bzw. den Upsert. Infrastrukturfehler
    /// (Rate-Limit, Netzwerk, Server) werden nicht verschluckt, sondern über die reguläre
    /// Fehler-/Retry-Behandlung der Stage-Maschine weitergereicht.</summary>
    private async Task<bool> ConfirmDeletionIdentityAsync(
        long repositoryId,
        string fullName,
        GitHubStatisticsCredential credential,
        CancellationToken cancellationToken)
    {
        var parts = fullName.Split('/', 2);
        if (parts.Length != 2)
        {
            return false;
        }

        try
        {
            var confirmation = await ExecuteWithTokenRefreshAsync(
                credential,
                (t, ct) => _apiClient.GetRepositoryByNameAsync(parts[0], parts[1], t, ct),
                cancellationToken).ConfigureAwait(false);
            return confirmation.RepositoryId == repositoryId;
        }
        catch (GitHubRepositoryStatisticsApiException ex) when (
            ex.Category == GitHubRepositoryStatisticsApiException.CategoryNotFound)
        {
            // Der Namenspfad existiert nicht (mehr) — das eigentliche numerische Repository
            // wurde umbenannt; der 404 der Einzelprüfung ist kein Löschbeweis.
            return false;
        }
    }

    // ---- Stage: Berechnung ----

    private async Task RunCalculationStageAsync(
        GitHubRepositoryStatisticsSyncState state,
        GitHubRepositoryCatalogEntry catalogEntry,
        string leaseOwner,
        CancellationToken cancellationToken)
    {
        // Stammdaten batchweise mit Lease-Erneuerung je Batch laden.
        await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
        await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var inputs = new List<RepositoryIssueCalculationInput>();
        const int batchSize = 1000;
        for (var skip = 0; ; skip += batchSize)
        {
            var batch = await _store.ListIssuesBatchAsync(state.RepositoryId, skip, batchSize, cancellationToken).ConfigureAwait(false);
            if (batch.Count == 0)
            {
                break;
            }

            inputs.AddRange(batch.Select(i => new RepositoryIssueCalculationInput
            {
                Number = i.Number,
                State = i.State,
                CreatedUtc = i.CreatedUtc,
                ClosedUtc = i.ClosedUtc,
            }));
            if (batch.Count < batchSize)
            {
                break;
            }

            await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
            await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var now = _timeProvider.GetUtcNow();
        var calculationInput = inputs;
        var repositoryCreatedUtc = catalogEntry.RepositoryCreatedUtc;
        // Historienstart für leere Repositories: der Erstellungszeitpunkt des Sync-Zustands
        // markiert die erste Scananforderung und bleibt über alle Scans unverändert.
        var firstScanUtc = (DateTimeOffset?)state.CreatedUtc;
        var calculationTask = Task.Run(
            () => RepositoryStatisticsCalculator.Calculate(calculationInput, repositoryCreatedUtc, now, TimeZoneInfo.Local, firstScanUtc),
            CancellationToken.None);

        // Während der Runner auf die CPU-Arbeit wartet, erneuert er die Lease im halben
        // Lease-Intervall über eine davon unabhängige kleine Store-Operation.
        var halfLease = TimeSpan.FromMinutes(Math.Max(1, _options.LeaseMinutes) / 2.0);
        while (!calculationTask.IsCompleted)
        {
            var delay = Task.Delay(halfLease, cancellationToken);
            await Task.WhenAny(calculationTask, delay).ConfigureAwait(false);
            if (!calculationTask.IsCompleted)
            {
                await RenewLeaseOwnerCheckedAsync(state, leaseOwner, cancellationToken).ConfigureAwait(false);
                await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        var result = await calculationTask.ConfigureAwait(false);

        var snapshot = new GitHubRepositoryStatisticsSnapshot
        {
            RepositoryId = state.RepositoryId,
            ComputedUtc = now,
            DataThroughUtc = state.ScanThroughUtc ?? now,
            OpenIssuesCount = result.OpenIssuesCount,
            ClosedIssuesCount = result.ClosedIssuesCount,
            AverageResolutionTicks = result.AverageResolutionTicks,
            MedianResolutionTicks = result.MedianResolutionTicks,
            Age0To7Count = result.Age0To7Count,
            Age8To30Count = result.Age8To30Count,
            Age31To90Count = result.Age31To90Count,
            AgeOver90Count = result.AgeOver90Count,
            TrendState = result.TrendState,
            TrendDelta = result.TrendDelta,
            TrendThreshold = result.TrendThreshold,
            TrendUsesShortHistory = result.TrendUsesShortHistory,
            HistoryDays = result.HistoryDays,
        };
        var monthlyPoints = result.MonthlyPoints.Select(p => new GitHubRepositoryStatisticsMonthlyPoint
        {
            RepositoryId = state.RepositoryId,
            MonthKey = p.MonthKey,
            MonthStartUtc = p.MonthStartUtc,
            MonthEndUtc = p.MonthEndUtc,
            NewIssuesCount = p.NewIssuesCount,
            ClosedIssuesCount = p.ClosedIssuesCount,
            BacklogEnd = p.BacklogEnd,
        }).ToList();
        var backlogPoints = result.BacklogPoints.Select(p => new GitHubRepositoryStatisticsBacklogPoint
        {
            RepositoryId = state.RepositoryId,
            DateKey = p.DateKey,
            BacklogEnd = p.BacklogEnd,
        }).ToList();

        // Vor dem Erfolgs-Commit den vorherigen Erfolgszeitpunkt festhalten: das
        // Catch-up-Schutzventil misst den Abstand zwischen den Abschlüssen verketteter
        // Läufe, nicht die Dauer des gerade abgeschlossenen Scans allein.
        var previousSuccessUtc = state.LastSuccessUtc;
        await _store.ReplaceAggregatesAndCompleteScanAsync(
            snapshot,
            monthlyPoints,
            backlogPoints,
            state,
            leaseOwner,
            cancellationToken).ConfigureAwait(false);

        // Catch-up-Kette: dauerte der Scan in Serverzeit länger als die Überlappung, wird
        // ein Incremental-Catch-up als neuer persistenter Queue-Eintrag angestoßen.
        // Zwei Schutzventile gegen endlose Ketten/API-Dauerdruck: ohne im Scanfenster
        // beobachtete Aktivität ist keine neue Aktivität plausibel, und nach einem
        // kürzlich abgeschlossenen vorherigen Lauf endet die automatische Kette bis zum
        // regulären frischegetriebenen Rhythmus.
        var scanDuration = _timeProvider.GetUtcNow() - (state.ScanStartedUtc ?? now);
        var activityObserved = state.ProcessedIssueCount > 0 || state.SkippedPullRequestCount > 0;
        var catchUpMinInterval = TimeSpan.FromMinutes(Math.Max(0, _options.CatchUpMinIntervalMinutes));
        var enoughDistanceSincePreviousSuccess = previousSuccessUtc is null
            || _timeProvider.GetUtcNow() - previousSuccessUtc.Value >= catchUpMinInterval;
        if (scanDuration > TimeSpan.FromMinutes(Math.Max(0, _options.ScanOverlapMinutes))
            && activityObserved
            && enoughDistanceSincePreviousSuccess)
        {
            await _requestService.RequestAsync(state.RepositoryId, force: true, "catch-up", cancellationToken).ConfigureAwait(false);
        }
    }

    // ---- Fehler-/Backoff-Pfade ----

    private async Task WriteFailureAsync(long repositoryId, string leaseOwner, GitHubRepositoryStatisticsApiException error)
    {
        try
        {
            // Nach einem Seitenfehler wird der ChangeTracker verworfen, damit zurückgerollte
            // Entities nicht versehentlich erneut gespeichert werden.
            _store.DetachAllTracked();
            var state = await _store.FindSyncStateAsync(repositoryId, CancellationToken.None).ConfigureAwait(false);
            if (state is null)
            {
                return;
            }

            // Lease-Owner-Verifikation am kritischen Fehlerzustandswechsel: wurde die
            // verwaist geglaubte Aktivierung inzwischen von einem anderen Worker übernommen,
            // darf dieser alt gewordene Runner den fremden Zustand nicht überschreiben.
            if (state.Status != GitHubRepositoryStatisticsSyncStatus.Running
                || !string.Equals(state.LeaseOwner, leaseOwner, StringComparison.Ordinal))
            {
                _logger.LogWarning(
                    "Fehlerzustand des Statistik-Laufs für Repository {RepositoryId} wird nicht geschrieben, weil die Lease nicht mehr dieser Aktivierung gehört.",
                    repositoryId);
                return;
            }

            var now = _timeProvider.GetUtcNow();
            state.NoProgressFailureCount++;
            state.LastError = error.Category + ": " + error.Message;
            if (state.LastError.Length > 1000)
            {
                state.LastError = state.LastError[..1000];
            }

            state.LastErrorUtc = now;
            state.LeaseOwner = null;
            state.LeaseUntilUtc = null;

            var exhausted = state.NoProgressFailureCount >= Math.Max(1, _options.MaxNoProgressFailures);
            switch (error.Category)
            {
                case GitHubRepositoryStatisticsApiException.CategoryRateLimit:
                case GitHubRepositoryStatisticsApiException.CategorySecondaryRateLimit:
                    state.NextRetryUtc = error.RetryAtUtc ?? now + TimeSpan.FromMinutes(15);
                    break;
                case GitHubRepositoryStatisticsApiException.CategoryNetwork:
                case GitHubRepositoryStatisticsApiException.CategoryTimeout:
                case GitHubRepositoryStatisticsApiException.CategoryServer:
                    var backoffSeconds = Math.Min(
                        Math.Max(1, _options.RetryMaxSeconds),
                        Math.Max(1, _options.RetryBaseSeconds) * Math.Pow(2, state.NoProgressFailureCount - 1));
                    state.NextRetryUtc = now + TimeSpan.FromSeconds(backoffSeconds);
                    break;
                default:
                    // Authentication/Not-found/Invalid-response: terminal ohne automatischen Sofort-Retry.
                    exhausted = true;
                    break;
            }

            if (exhausted)
            {
                state.Status = GitHubRepositoryStatisticsSyncStatus.Failed;
                state.NextRetryUtc = error.Category is GitHubRepositoryStatisticsApiException.CategoryRateLimit
                    or GitHubRepositoryStatisticsApiException.CategorySecondaryRateLimit
                    or GitHubRepositoryStatisticsApiException.CategoryNetwork
                    or GitHubRepositoryStatisticsApiException.CategoryTimeout
                    or GitHubRepositoryStatisticsApiException.CategoryServer
                        ? state.NextRetryUtc
                        : null;
            }
            else
            {
                state.Status = GitHubRepositoryStatisticsSyncStatus.WaitingForRetry;
                // Fällige Wiederholungen ordnen sich fair nach ihrem tatsächlichen
                // Wiederanlaufzeitpunkt in die persistente Queue ein.
                state.QueuedAtUtc = state.NextRetryUtc ?? now;
            }

            state.UpdatedUtc = now;
            await _store.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fehlerstatus der Statistik-Synchronisation für Repository {RepositoryId} konnte nicht persistiert werden.", repositoryId);
        }
    }

    private async Task TryRequeueOnShutdownAsync(long repositoryId, string leaseOwner)
    {
        try
        {
            _store.DetachAllTracked();
            var state = await _store.FindSyncStateAsync(repositoryId, CancellationToken.None).ConfigureAwait(false);
            if (state is null
                || state.Status != GitHubRepositoryStatisticsSyncStatus.Running
                || !string.Equals(state.LeaseOwner, leaseOwner, StringComparison.Ordinal))
            {
                return;
            }

            state.Status = GitHubRepositoryStatisticsSyncStatus.Queued;
            state.LeaseOwner = null;
            state.LeaseUntilUtc = null;
            state.QueuedAtUtc = _timeProvider.GetUtcNow();
            state.UpdatedUtc = _timeProvider.GetUtcNow();
            await _store.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Kooperative Rückstellung des Statistik-Laufs für Repository {RepositoryId} fehlgeschlagen.", repositoryId);
        }
    }

    private async Task PersistYieldAsync(GitHubRepositoryStatisticsSyncState state, string leaseOwner, CancellationToken cancellationToken)
    {
        _store.DetachAllTracked();
        var fresh = await _store.FindSyncStateAsync(state.RepositoryId, cancellationToken).ConfigureAwait(false);
        if (fresh is null
            || fresh.Status != GitHubRepositoryStatisticsSyncStatus.Running
            || !string.Equals(fresh.LeaseOwner, leaseOwner, StringComparison.Ordinal))
        {
            return;
        }

        fresh.Status = GitHubRepositoryStatisticsSyncStatus.Queued;
        fresh.LeaseOwner = null;
        fresh.LeaseUntilUtc = null;
        fresh.QueuedAtUtc = _timeProvider.GetUtcNow();
        fresh.UpdatedUtc = _timeProvider.GetUtcNow();
        await _store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---- Hilfsfunktionen ----

    private GitHubStatisticsCredential ReconstructCredential(GitHubRepositoryStatisticsSyncState state)
    {
        if (state.CredentialKind == GitHubRepositoryStatisticsCredentialKind.Installation
            && state.CredentialConnectionId is { } connectionId
            && state.CredentialInstallationId is { } installationId)
        {
            return GitHubStatisticsCredential.Installation(connectionId, installationId);
        }

        if (state.CredentialKind == GitHubRepositoryStatisticsCredentialKind.Pat)
        {
            var pat = _accessService.ConfiguredPat
                ?? throw new GitHubRepositoryStatisticsApiException(
                    GitHubRepositoryStatisticsApiException.CategoryAuthentication,
                    "Das für diesen Scan gewählte PAT ist nicht mehr konfiguriert.");
            return GitHubStatisticsCredential.Pat(pat);
        }

        if (state.CredentialKind == GitHubRepositoryStatisticsCredentialKind.Anonymous)
        {
            return GitHubStatisticsCredential.Anonymous();
        }

        throw new GitHubRepositoryStatisticsApiException(
            GitHubRepositoryStatisticsApiException.CategoryAuthentication,
            "Die persistierte Credential-Identität des Scans ist unvollständig.");
    }

    /// <summary>Führt einen API-Aufruf mit dem Token der Scan-Credential aus. Ein als
    /// abgelaufen klassifizierter 401 einer Installation löst genau eine Token-Erneuerung
    /// bei identischer Connection/Installation aus; es gibt kein stilles Downgrade.</summary>
    private async Task<T> ExecuteWithTokenRefreshAsync<T>(
        GitHubStatisticsCredential credential,
        Func<string?, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            var token = await _accessService.GetTokenAsync(credential, cancellationToken).ConfigureAwait(false);
            try
            {
                return await operation(token, cancellationToken).ConfigureAwait(false);
            }
            catch (GitHubRepositoryStatisticsApiException ex) when (
                ex.Category == GitHubRepositoryStatisticsApiException.CategoryAuthentication
                && ex.StatusCode == System.Net.HttpStatusCode.Unauthorized
                && credential.Kind == GitHubRepositoryStatisticsCredentialKind.Installation)
            {
                _accessService.InvalidateInstallationToken(credential);
                token = await _accessService.GetTokenAsync(credential, cancellationToken).ConfigureAwait(false);
                return await operation(token, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (GitHubAppAuthenticationException ex)
        {
            // Der Token-Bezug einer bereits gewählten Installation ist kein Kandidatenfehler
            // mehr und darf insbesondere nicht zu PAT/anonym downgraden. Die Stage-Maschine
            // erhält hier eine kontrollierte, tokenfreie authentication-Ausnahme.
            throw new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryAuthentication,
                "Die Authentifizierung der gewählten GitHub-App-Installation schlug fehl.",
                innerException: ex);
        }
    }

    private bool IsBudgetExhausted()
    {
        if (_pagesThisActivation >= Math.Max(1, _options.MaxPagesPerActivation))
        {
            return true;
        }

        return _timeProvider.GetUtcNow() - _activationStartedUtc
            >= TimeSpan.FromSeconds(Math.Max(1, _options.MaxActivationSeconds));
    }

    /// <summary>Erneuert die Lease dieser Aktivierung als bedingtes, owner-geprüftes UPDATE
    /// und spiegelt die neuen Werte in der verfolgten Entität. Gehört die persistierte Lease
    /// nicht mehr dieser Aktivierung (Fremdübernahme nach verwaist geglaubter Lease oder
    /// bereits erfolgter Abschluss), endet die Aktivierung über eine
    /// <see cref="RepositoryStatisticsLeaseLostException"/> kontrolliert, statt fremde
    /// Fortschrittszähler und Stage-Marken last-writer-wins zu überschreiben.</summary>
    private async Task RenewLeaseOwnerCheckedAsync(
        GitHubRepositoryStatisticsSyncState state,
        string leaseOwner,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        var leaseUntil = now + TimeSpan.FromMinutes(Math.Max(1, _options.LeaseMinutes));
        var renewed = await _store.TryRenewLeaseOwnerCheckedAsync(
            state.RepositoryId, leaseOwner, leaseUntil, cancellationToken).ConfigureAwait(false);
        if (!renewed)
        {
            throw new RepositoryStatisticsLeaseLostException(state.RepositoryId);
        }

        state.LeaseOwner = leaseOwner;
        state.LeaseUntilUtc = leaseUntil;
        state.UpdatedUtc = now;
    }

    private static DateTimeOffset FloorToSeconds(DateTimeOffset value)
        => new(value.Year, value.Month, value.Day, value.Hour, value.Minute, value.Second, TimeSpan.Zero);
}
