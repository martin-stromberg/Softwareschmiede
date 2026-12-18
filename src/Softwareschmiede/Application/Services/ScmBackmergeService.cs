using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Erkennt neu enumerierte Backmerge-Pull-Requests (head = Repository-Hauptbranch,
/// base = konfigurierter Projekt-Basisbranch) und mergt sie automatisiert. Der Merge läuft zuerst
/// regulär; nur bei aktivierter Option wird ein blockierter Merge per Admin-Merge erneut versucht.
/// Draft-Pull-Requests können optional vorab automatisch aktiviert werden.</summary>
/// <remarks>
/// Ein Backmerge aktualisiert lediglich den Arbeitsbranch und benötigt keine inhaltliche Prüfung.
/// Jede Pull-Request-Referenz wird genau einmal bewertet; der Bewertungsstand liegt in einem eigenen
/// <see cref="ScmObservationCheckpoint"/> unter dem Schlüssel <c>backmerge/{provider}/{host}/{repoId}/{nummer}</c>.
/// Solange ein passender Pull Request offen, aber noch nicht mergebar ist, wird die Bewertung
/// im Abstand des konfigurierten Poll-Intervalls wiederholt.
/// </remarks>
public sealed class ScmBackmergeService(
    SoftwareschmiedeDbContext db,
    AppSettingService settings,
    ScmEventChangeNotifier notifier,
    TimeProvider time,
    IOptions<ScmEventOptions> options,
    ILogger<ScmBackmergeService> logger)
{
    internal const string DecidedErrorCode = "Decided";
    internal const string MergedErrorCode = "Merged";

    /// <summary>Bewertet die enumerierten Referenzen eines Repositories auf das Backmerge-Muster und
    /// mergt zutreffende Pull Requests (regulärer Merge; optionaler Admin-Fallback).</summary>
    /// <param name="plugin">Das zuständige SCM-Plugin (führt Statusabfrage und Merge aus).</param>
    /// <param name="repository">Das kanonisch aufgelöste Ereignis-Repository.</param>
    /// <param name="discovered">Die in diesem Lauf enumerierten Referenzen des Repositories.</param>
    /// <param name="localRepositories">Die diesem Remote-Repository zugeordneten lokalen Projekt-Repositories.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public async Task EvaluateDiscoveredReferencesAsync(
        IGitPlugin plugin,
        ScmEventRepository repository,
        IReadOnlyList<ScmEventReference> discovered,
        IReadOnlyList<GitRepository> localRepositories,
        CancellationToken ct = default)
    {
        var mode = await settings.GetScmBackmergeModeAsync(ct);
        if (mode == ScmBackmergeMode.Disabled)
            return;
        var draftActivation = await settings.GetScmBackmergeDraftActivationAsync(ct);
        var adminMerge = await settings.GetScmBackmergeAdminMergeAsync(ct);
        // Ohne Schreibrecht des Tokens ist kein Merge möglich.
        if (!repository.CanWrite)
            return;
        var pullRequests = discovered.Where(x => x.Kind == ScmReferenceKind.PullRequest).ToList();
        if (pullRequests.Count == 0)
            return;
        var candidates = await FilterEnabledRepositoriesAsync(localRepositories
            .Where(x => x.Active && !string.IsNullOrWhiteSpace(x.DefaultSourceBranchName)).ToList(), mode, ct);
        if (candidates.Count == 0)
            return;

        var repositoryId = $"{repository.Owner}/{repository.Name}";
        var context = new EvaluationContext(plugin, repositoryId, candidates, new Dictionary<Guid, string?>(),
            time.GetUtcNow(), draftActivation, adminMerge);
        foreach (var reference in pullRequests)
        {
            var sourceKey = CheckpointKey(repository, reference.Number);
            var checkpoint = await db.ScmObservationCheckpoints.FindAsync([sourceKey], ct);
            if (checkpoint?.NextAttemptUtc > context.Now.ToUnixTimeMilliseconds())
                continue;
            if (checkpoint is null)
            {
                checkpoint = new ScmObservationCheckpoint { SourceKey = sourceKey };
                db.Add(checkpoint);
            }
            try
            {
                await EvaluatePullRequestAsync(reference, checkpoint, context, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                ScmCheckpointSupport.ApplyFailure(checkpoint, ex,
                    "Backmerge-Prüfung fehlgeschlagen: "
                    + ((ex as ScmProviderException)?.Message ?? "Status des Pull Requests konnte nicht gelesen werden."),
                    context.Now.ToUnixTimeMilliseconds());
            }
            await db.SaveChangesAsync(ct);
            notifier.Notify();
        }
    }

    /// <summary>Bewertet eine Pull-Request-Referenz in vier Schritten: offenen Status prüfen,
    /// Backmerge-Zuordnung zum Projekt-Repository finden, Mergebarkeit herstellen (optionale
    /// Draft-Aktivierung) und den Merge ausführen (optionaler Admin-Fallback).</summary>
    private async Task EvaluatePullRequestAsync(
        ScmEventReference reference,
        ScmObservationCheckpoint checkpoint, EvaluationContext context, CancellationToken ct)
    {
        var status = await context.Plugin.GetPullRequestStatusAsync(context.RepositoryId, reference.Number, ct);
        if (status.Status != PullRequestStatus.Open)
        {
            Decide(checkpoint, "Kein offener Pull Request; keine Backmerge-Aktion.");
            return;
        }

        var (match, mainBranchUnknown) = await FindBackmergeAssignmentAsync(status, context, ct);
        if (match is null)
        {
            if (mainBranchUnknown)
            {
                checkpoint.Diagnostic = "Hauptbranch konnte nicht ermittelt werden; Backmerge-Prüfung wird wiederholt.";
                checkpoint.NextAttemptUtc = NextRetryUtc(context.Now);
            }
            else
            {
                Decide(checkpoint, $"Kein Backmerge ({status.SourceBranch} → {status.TargetBranch}).");
            }
            return;
        }

        var mergeableStatus = await RestoreMergeabilityAsync(reference, status, checkpoint, context, ct);
        if (mergeableStatus is null)
            return;

        await ExecuteMergeAsync(reference, mergeableStatus, checkpoint, context, ct);
    }

    /// <summary>Sucht unter den aktivierten Kandidaten das Projekt-Repository, auf dessen vom
    /// Hauptbranch abweichenden Basisbranch das Pull-Request-Muster (Hauptbranch → Basisbranch)
    /// zutrifft. Hauptbranches werden pro Repository einmalig ermittelt und im
    /// <paramref name="context"/> zwischengespeichert.</summary>
    private async Task<(GitRepository? Match, bool MainBranchUnknown)> FindBackmergeAssignmentAsync(
        PullRequestStatusInfo status, EvaluationContext context, CancellationToken ct)
    {
        var mainBranchUnknown = false;
        foreach (var candidate in context.Candidates)
        {
            if (!context.MainBranches.TryGetValue(candidate.Id, out var hauptbranch))
            {
                hauptbranch = await LoadMainBranchAsync(context, candidate, ct);
                context.MainBranches[candidate.Id] = hauptbranch;
            }
            if (hauptbranch is null)
            {
                mainBranchUnknown = true;
                continue;
            }
            // Nur Repositories mit einem vom Hauptbranch abweichenden Basisbranch sind relevant.
            if (string.Equals(candidate.DefaultSourceBranchName, hauptbranch, StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.Equals(status.SourceBranch, hauptbranch, StringComparison.OrdinalIgnoreCase)
                && string.Equals(status.TargetBranch, candidate.DefaultSourceBranchName, StringComparison.OrdinalIgnoreCase))
                return (candidate, mainBranchUnknown);
        }
        return (null, mainBranchUnknown);
    }

    /// <summary>Ermittelt den Hauptbranch eines Projekt-Repositories; ein Lesefehler gilt als
    /// „unbekannt“ und verzögert die Prüfung statt sie zu beenden.</summary>
    private async Task<string?> LoadMainBranchAsync(EvaluationContext context, GitRepository candidate, CancellationToken ct)
    {
        try
        {
            return await context.Plugin.GetDefaultBranchAsync(candidate.RepositoryUrl, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Hauptbranch für Repository {RepositoryUrl} konnte nicht ermittelt werden.", candidate.RepositoryUrl);
            return null;
        }
    }

    /// <summary>Hebt bei aktivierter Option den Entwurfsstatus auf und prüft die Mergebarkeit.
    /// Gibt den mergefähigen Status zurück oder <see langword="null"/>, wenn der Checkpoint
    /// bereits auf „warten“/„fehlgeschlagen“ fortgeschrieben wurde.</summary>
    private async Task<PullRequestStatusInfo?> RestoreMergeabilityAsync(
        ScmEventReference reference, PullRequestStatusInfo status,
        ScmObservationCheckpoint checkpoint, EvaluationContext context, CancellationToken ct)
    {
        if (status.IsDraft)
        {
            if (!context.DraftActivation)
            {
                checkpoint.Diagnostic = $"Backmerge erkannt ({status.SourceBranch} → {status.TargetBranch}); wartet auf Mergebarkeit (Pull Request ist ein Entwurf).";
                checkpoint.ErrorCode = "WaitingForMergeable";
                checkpoint.NextAttemptUtc = NextRetryUtc(context.Now);
                logger.LogInformation("Backmerge-PR #{Nummer} in {RepositoryId} erkannt, ist aber ein Entwurf; Draft-Aktivierung ist deaktiviert.",
                    reference.Number, context.RepositoryId);
                return null;
            }

            var ready = await context.Plugin.MarkPullRequestReadyAsync(context.RepositoryId, reference.Number, ct);
            if (!ready.Success)
            {
                checkpoint.Failures++;
                checkpoint.ErrorCode = "Temporary";
                checkpoint.Diagnostic = $"Draft-Aktivierung fehlgeschlagen: {ready.Message ?? "Unbekannter Fehler."}";
                checkpoint.NextAttemptUtc = ScmEventStore.RetryAt(checkpoint.Failures, context.Now.ToUnixTimeMilliseconds());
                logger.LogWarning("Draft-Aktivierung von Backmerge-PR #{Nummer} in {RepositoryId} fehlgeschlagen: {Message}",
                    reference.Number, context.RepositoryId, ready.Message);
                return null;
            }

            logger.LogInformation("Draft-Status von Backmerge-PR #{Nummer} in {RepositoryId} automatisch aufgehoben.", reference.Number, context.RepositoryId);
            status = await context.Plugin.GetPullRequestStatusAsync(context.RepositoryId, reference.Number, ct);
        }

        if (status.MergeStatus != PullRequestMergeStatus.Mergeable)
        {
            var reviewOnlyBlocked = status.MergeStatus == PullRequestMergeStatus.Blocked
                && status.ReviewDecision == PullRequestReviewDecision.ReviewRequired
                && status.ChecksState is PullRequestChecksState.Success or PullRequestChecksState.None;
            if (reviewOnlyBlocked && checkpoint.ErrorCode != "ReviewApprovalSent")
            {
                // Die Review-Pflicht ist die einzige Blockade: zuerst über den Plugin-Vertrag
                // genehmigen — dafür genügt Schreibrecht. Nur wenn die Genehmigung die Pflicht
                // nicht erfüllt (z. B. fremder Reviewer gefordert), bleibt der Admin-Fallback.
                var approve = await context.Plugin.CompletePullRequestAsync(context.RepositoryId, reference.Number,
                    new PullRequestCompletionOptions(PullRequestCompletionStrategy.ApprovalOnly), ct);
                if (approve.Success)
                {
                    checkpoint.ErrorCode = "ReviewApprovalSent";
                    logger.LogInformation("Backmerge-PR #{Nummer} in {RepositoryId} automatisch genehmigt.",
                        reference.Number, context.RepositoryId);
                    status = await context.Plugin.GetPullRequestStatusAsync(context.RepositoryId, reference.Number, ct);
                }
                else
                {
                    logger.LogInformation("Automatische Genehmigung von Backmerge-PR #{Nummer} in {RepositoryId} nicht möglich: {Message}",
                        reference.Number, context.RepositoryId, approve.Message);
                }
            }

            if (status.MergeStatus != PullRequestMergeStatus.Mergeable
                && !(reviewOnlyBlocked && context.AdminMerge))
            {
                checkpoint.Diagnostic = reviewOnlyBlocked
                    ? $"Backmerge erkannt ({status.SourceBranch} → {status.TargetBranch}); wartet auf Mergebarkeit (Review erforderlich)."
                    : $"Backmerge erkannt ({status.SourceBranch} → {status.TargetBranch}); wartet auf Mergebarkeit (Status: {status.MergeStatus}).";
                if (checkpoint.ErrorCode != "ReviewApprovalSent")
                    checkpoint.ErrorCode = "WaitingForMergeable";
                checkpoint.NextAttemptUtc = NextRetryUtc(context.Now);
                logger.LogInformation("Backmerge-PR #{Nummer} in {RepositoryId} erkannt, aber noch nicht mergebar ({MergeStatus}).",
                    reference.Number, context.RepositoryId, status.MergeStatus);
                return null;
            }
        }
        return status;
    }

    /// <summary>Führt den Backmerge aus: zuerst regulär, bei aktivierter Option mit Admin-Merge-Fallback.</summary>
    private async Task ExecuteMergeAsync(
        ScmEventReference reference, PullRequestStatusInfo status,
        ScmObservationCheckpoint checkpoint, EvaluationContext context, CancellationToken ct)
    {
        var result = await context.Plugin.CompletePullRequestAsync(context.RepositoryId, reference.Number,
            new PullRequestCompletionOptions(PullRequestCompletionStrategy.Merge, PullRequestMergeMethod.Merge,
                AllowProtectedBranchBypass: false), ct);
        if ((!result.Success || !result.PullRequestMerged) && context.AdminMerge)
        {
            logger.LogInformation("Regulärer Merge von Backmerge-PR #{Nummer} in {RepositoryId} gescheitert; versuche Admin-Merge.",
                reference.Number, context.RepositoryId);
            result = await context.Plugin.CompletePullRequestAsync(context.RepositoryId, reference.Number,
                new PullRequestCompletionOptions(PullRequestCompletionStrategy.Merge, PullRequestMergeMethod.Merge,
                    AllowProtectedBranchBypass: true), ct);
        }
        if (result.Success && result.PullRequestMerged)
        {
            checkpoint.ErrorCode = MergedErrorCode;
            Decide(checkpoint, $"Backmerge ({status.SourceBranch} → {status.TargetBranch}) automatisch gemergt.");
            logger.LogInformation("Backmerge-PR #{Nummer} in {RepositoryId} automatisch gemergt.", reference.Number, context.RepositoryId);
            return;
        }

        checkpoint.Failures++;
        checkpoint.ErrorCode = result.Blocked ? "Blocked" : "Temporary";
        checkpoint.Diagnostic = $"Backmerge-Merge fehlgeschlagen: {result.Message ?? "Unbekannter Fehler."}";
        checkpoint.NextAttemptUtc = ScmEventStore.RetryAt(checkpoint.Failures, context.Now.ToUnixTimeMilliseconds());
        logger.LogWarning("Backmerge-Merge von PR #{Nummer} in {RepositoryId} fehlgeschlagen: {Message}",
            reference.Number, context.RepositoryId, result.Message);
    }

    /// <summary>Filtert die Kandidaten nach dem Aktivierungsmodus; im projektbezogenen Modus werden
    /// die Freigabe-Flags aller betroffenen Projekte in einer Abfrage gelesen.</summary>
    private async Task<IReadOnlyList<GitRepository>> FilterEnabledRepositoriesAsync(
        List<GitRepository> candidates, ScmBackmergeMode mode, CancellationToken ct)
    {
        if (mode == ScmBackmergeMode.Global || candidates.Count == 0)
            return candidates;
        var keys = candidates.Select(x => AppSettingService.BackmergeProjectKey(x.ProjectId)).Distinct().ToArray();
        var flags = await settings.GetSettingsAsync(keys, ct);
        return candidates.Where(x => flags.TryGetValue(AppSettingService.BackmergeProjectKey(x.ProjectId), out var value)
            && bool.TryParse(value, out var active) && active).ToList();
    }

    /// <summary>Markiert den Checkpoint als endgültig bewertet (keine weiteren Versuche). Ein
    /// Zwischencode aus früheren Versuchen (Temporary/Blocked/WaitingForMergeable) wird
    /// überschrieben; lediglich der vom Merge-Pfad gesetzte Code „Merged“ bleibt erhalten.</summary>
    private void Decide(ScmObservationCheckpoint checkpoint, string diagnostic)
    {
        if (checkpoint.ErrorCode is not MergedErrorCode)
            checkpoint.ErrorCode = DecidedErrorCode;
        checkpoint.Diagnostic = diagnostic;
        checkpoint.NextAttemptUtc = long.MaxValue;
    }

    private long NextRetryUtc(DateTimeOffset now)
        => now.Add(options.Value.PollInterval).ToUnixTimeMilliseconds();

    /// <summary>Checkpoint-Schlüssel der Backmerge-Bewertung einer Pull-Request-Referenz.</summary>
    public static string CheckpointKey(ScmEventRepository repository, int number)
        => string.Join('/', new[] { "backmerge", repository.ProviderPrefix.ToLowerInvariant(),
            repository.Host.ToLowerInvariant(), repository.RepositoryId,
            number.ToString(System.Globalization.CultureInfo.InvariantCulture) }.Select(Uri.EscapeDataString));

    /// <summary>Die über den Bewertungszyklus unveränderten Zyklusdaten (Plugin, Remote-Kennung,
    /// Kandidaten, Hauptbranch-Cache, Zeitpunkt und Merge-Optionen), gebündelt für die Teilmethoden
    /// der Pull-Request-Bewertung.</summary>
    private sealed record EvaluationContext(
        IGitPlugin Plugin,
        string RepositoryId,
        IReadOnlyList<GitRepository> Candidates,
        Dictionary<Guid, string?> MainBranches,
        DateTimeOffset Now,
        bool DraftActivation,
        bool AdminMerge);
}
