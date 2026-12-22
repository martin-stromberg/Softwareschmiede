using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Eigenständiger Entdeckungszyklus der Issue-Aufbereitung („Issue erstellt“): enumeriert
/// freigeschaltete Projekt-Repositories repository-weit und reiht neu angelegte Issues über
/// <see cref="ScmIssuePreparationService.DetectAndEnqueueAsync"/> ein. Läuft unabhängig vom
/// konfigurierten Überwachungsmodus und immer unter dem Benutzerkonto
/// (<see cref="ScmAccountMode.UserAccount"/>), damit die Entdeckung auch im SeparatesKonto-Modus
/// funktioniert, in dem die Notifications-Inbox die Enumeration der Ereignisüberwachung ersetzt.</summary>
/// <remarks>
/// Repository-Auflösungen werden je kanonischem Alias unter <c>issueaufbereitung-repository/{prefix}/{alias}</c>,
/// die repository-weite Enumeration unter <c>issueaufbereitung-enumeration/{provider}/{host}/{repoId}</c>
/// und die abgeschlossene Auswertung je Issue unter
/// <c>issueaufbereitung-issue/{provider}/{host}/{repoId}/{number}</c> in
/// <see cref="ScmObservationCheckpoint"/>-Einträgen geführt. Der je-Issue-Checkpoint begrenzt
/// Beschreibungs-Reads strikt auf neue bzw. fehlerbehaftete Referenzen und isoliert deren Fehler;
/// Fehler einzelner Repositories isolieren jeweils nur dieses Repository.
/// </remarks>
public sealed class ScmIssuePreparationMonitoringService(
    IServiceScopeFactory scopes, TimeProvider time, IOptions<ScmEventOptions> options,
    ScmEventStartupGate startup, ILogger<ScmIssuePreparationMonitoringService> logger)
    : PeriodicBackgroundService(options.Value.PollInterval, time, logger, "SCM-Issue-Aufbereitung fehlgeschlagen.")
{
    private readonly TimeProvider _time = time;

    /// <inheritdoc/>
    public override async Task RunOnceAsync(CancellationToken ct = default)
    {
        await startup.WaitAsync(ct);
        using var scope = scopes.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        // Laufzeit-Schalter (Einstellungen → Automatisierung → Issue-Aufbereitung): Bei deaktivierter
        // Aufbereitung wird nicht enumeriert. Die Ereignisüberwachung ist davon unabhängig.
        if (!await settings.GetScmIssuePreparationEnabledAsync(ct))
        {
            logger.LogDebug("Issue-Aufbereitung ist deaktiviert; Durchlauf wird übersprungen.");
            return;
        }
        var accountMode = await settings.GetScmAccountModeAsync(ct);
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        // Die Vorfilterung auf die Aufbereitungs-Freischaltung spart Enumeration und
        // Beschreibungs-Reads für nicht freigeschaltete Repositories.
        var repositories = await db.GitRepositories.AsNoTracking()
            .Where(x => x.Active && x.IssuePreparationEnabled).ToListAsync(ct);
        var plugins = await scope.ServiceProvider.GetRequiredService<PluginActivationService>().GetEnabledSourceCodeManagementPluginsAsync(ct);
        foreach (var plugin in plugins)
        {
            if (plugin is not IScmEventSource source)
                continue;
            var repositoriesForEnumeration = new List<ScmEventRepository>();
            var localRepositories = new Dictionary<ScmEventRepository, List<GitRepository>>();
            // Kanonische Alias-Gruppierung: HTTPS-/SSH-URL, owner/name- und .git-Formen desselben
            // Remote laufen auf eine Gruppe, einen Checkpoint und eine Auflösung zusammen.
            var aliasGroups = repositories
                .Where(x => ScmPluginMatcher.MatchesPlugin(plugin, x) && !string.IsNullOrWhiteSpace(x.RepositoryUrl))
                .GroupBy(x => ScmRepositoryAliasKey.CanonicalOrRaw(source, x.RepositoryUrl, logger), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.ToList(), StringComparer.OrdinalIgnoreCase);
            // Verwaiste Auflösungs-Checkpoints (Alt-Alias-Keys, entfernte Repositories) entfernen,
            // bevor die aktuellen Gruppen aufgelöst werden.
            await ScmCheckpointSupport.PruneResolutionCheckpointsAsync(scopes,
                $"issueaufbereitung-repository/{plugin.PluginPrefix.ToLowerInvariant()}/", aliasGroups.Keys, ct);
            foreach (var (alias, aliasGroup) in aliasGroups)
            {
                using var resolutionScope = scopes.CreateScope();
                var resolutionDb = resolutionScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                var resolutionKey = ScmCheckpointSupport.ResolutionKey(
                    $"issueaufbereitung-repository/{plugin.PluginPrefix.ToLowerInvariant()}/", alias);
                var checkpoint = await resolutionDb.ScmObservationCheckpoints.FindAsync([resolutionKey], ct);
                if (checkpoint?.NextAttemptUtc > _time.GetUtcNow().ToUnixTimeMilliseconds())
                    continue;
                try
                {
                    // Die Aufbereitungs-Entdeckung läuft immer unter dem Benutzerkonto — unabhängig
                    // vom konfigurierten Überwachungsmodus der Ereignisüberwachung.
                    var repository = await source.GetEventRepositoryAsync(
                        new ScmRepositoryContext(aliasGroup[0].Id, plugin.PluginPrefix, alias, ScmAccountMode.UserAccount), ct);
                    if (!localRepositories.TryGetValue(repository, out var candidates))
                        localRepositories[repository] = candidates = [];
                    foreach (var lokal in aliasGroup)
                        if (candidates.All(x => x.Id != lokal.Id))
                            candidates.Add(lokal);
                    if (checkpoint is not null)
                    {
                        resolutionDb.Remove(checkpoint);
                        await resolutionDb.SaveChangesAsync(ct);
                        resolutionScope.ServiceProvider.GetRequiredService<ScmEventChangeNotifier>().Notify();
                    }
                    repositoriesForEnumeration.Add(repository);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    // Repository-Auflösungen werden auch bei „Permanent“ (z. B. 404 nach entzogenem
                    // oder noch fehlendem Zugriff) per Backoff erneut versucht, statt dauerhaft
                    // gesperrt zu bleiben; der Fehler isoliert nur dieses Repository.
                    await ScmCheckpointSupport.RecordFailureAsync(scopes, _time, resolutionKey, ex, ct,
                        " Bis zur erfolgreichen Repositoryauflösung wird dieses Repository für die Issue-Aufbereitung ausgelassen.",
                        retryPermanent: true);
                }
            }
            // Aufgelöste Repositories werden über den Enumerations-Checkpoint dedupliziert;
            // Enumerationsfehler blockieren die übrigen Repositories nicht.
            var enumerated = new HashSet<string>(StringComparer.Ordinal);
            foreach (var repository in repositoriesForEnumeration)
            {
                var lokale = localRepositories.TryGetValue(repository, out var candidates) ? candidates : new List<GitRepository>();
                await ScmCheckpointSupport.EnumerateRepositoryAsync(
                    scopes, _time, options.Value.PollInterval, source, repository,
                    "issueaufbereitung-enumeration", enumerated, null,
                    async (discovered, token) =>
                    {
                        // Die Issue-Auswertung ist unabhängig vom Enumerations-Checkpoint: Ein Fehler
                        // darf den erfolgreichen Enumerations-Watermark nicht zurücksetzen.
                        try
                        {
                            await EvaluateDiscoveredIssuesAsync(source, repository, discovered, lokale, accountMode, token);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                        catch (Exception ex)
                        {
                            logger.LogWarning(ex, "Issue-Aufbereitung: Auswertung für Repository {RepositoryId} fehlgeschlagen.", repository.RepositoryId);
                        }
                    }, ct);
            }
        }
        // Sofort fällige Aufbereitungsereignisse werden auch bei deaktivierter Ereignisüberwachung
        // zugestellt — der Zyklus stößt die Zustellung daher selbst an.
        using var dispatchScope = scopes.CreateScope();
        await dispatchScope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>().DispatchDueEventsAsync(ct);
    }

    /// <summary>Wertet die enumerierten Referenzen eines Repositories aus: Beim ersten Lauf wird
    /// nur die Baseline angelegt und der Bestand ohne Beschreibungs-Read als ausgewertet markiert;
    /// danach werden nicht ausgewertete Issue-Referenzen einzeln gelesen und eingereiht.</summary>
    private async Task EvaluateDiscoveredIssuesAsync(
        IScmEventSource source, ScmEventRepository repository,
        IReadOnlyList<ScmEventReference> discovered, IReadOnlyList<GitRepository> localRepositories,
        ScmAccountMode accountMode, CancellationToken ct)
    {
        var issues = discovered.Where(x => x.Kind == ScmReferenceKind.Issue).ToList();
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var baseline = await db.ScmObservationCheckpoints.FindAsync([ScmIssuePreparationService.BaselineKey(repository)], ct);
        if (baseline is null)
        {
            // Erstlauf: Beobachtungsbeginn festlegen und alle enumerierten Issue-Referenzen als
            // ausgewertet markieren — kein Retro-Scan, keine Beschreibungs-Reads.
            await scope.ServiceProvider.GetRequiredService<ScmIssuePreparationService>()
                .CreateBaselineAsync(repository, issues, ct);
            return;
        }
        foreach (var issue in issues)
        {
            try
            {
                await EvaluateIssueAsync(source, issue, localRepositories, accountMode, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // Ein Auswertungsfehler isoliert nur dieses Issue (Standard-Backoff;
                // „Permanent“/„Permission“/„Authentication“ sperren nur dieses Issue dauerhaft).
                await ScmCheckpointSupport.RecordFailureAsync(scopes, _time,
                    ScmIssuePreparationService.EvaluationCheckpointKey(issue), ex, ct,
                    " Bis zur erfolgreichen Auswertung wird dieses Issue für die Aufbereitung ausgelassen.");
            }
        }
    }

    /// <summary>Liest die Beschreibung einer nicht ausgewerteten Issue-Referenz und übergibt sie an
    /// <see cref="ScmIssuePreparationService.DetectAndEnqueueAsync"/>; danach steht der
    /// Auswertungs-Checkpoint auf Endzustand.</summary>
    private async Task EvaluateIssueAsync(
        IScmEventSource source, ScmEventReference issue,
        IReadOnlyList<GitRepository> localRepositories, ScmAccountMode accountMode, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var preparation = scope.ServiceProvider.GetRequiredService<ScmIssuePreparationService>();
        // Bereits ausgewertet (kein offener Fehler) bzw. Fehler-Backoff noch nicht erreicht:
        // kein Beschreibungs-Read (Rate-Limit-Schonung).
        if (await preparation.SkipEvaluationAsync(issue, ct))
            return;
        // Die erzeugte Referenz trägt das konfigurierte Monitoring-Konto: Remote-Aktionen des
        // Ausführungspfads wählen ihr Credential über ScmEventRepository.Account. Im
        // SeparatesKonto-Modus wird die Referenz unter dem Ausführungskonto neu aufgelöst, damit
        // der persistierte Snapshot die Viewer-Identität dieses Kontos trägt — ein nur umgetaggter
        // Benutzerkonto-Snapshot ließe den Umleitungsschutz der Antwortausführung fälschlich
        // anschlagen. Der Auflösungscache ist je Konto getrennt und nach dem ersten Call
        // transportlos; im Benutzerkonto-Modus bleibt die bisherige Referenz unverändert.
        var repository = issue.Repository;
        if (accountMode != ScmAccountMode.UserAccount)
        {
            var resolved = await source.GetEventRepositoryAsync(
                new ScmRepositoryContext(localRepositories[0].Id, repository.ProviderPrefix,
                    $"https://{repository.Host}/{repository.Owner}/{repository.Name}", accountMode), ct);
            if (resolved.RepositoryId != repository.RepositoryId)
                throw new ScmProviderException(ScmProviderFailureKind.Permanent,
                    "Die Auflösung unter dem Ausführungskonto liefert eine andere Repository-Identität als die Entdeckung.");
            repository = resolved;
        }
        var tagged = issue with { Repository = repository with { Account = accountMode } };
        var batch = await source.ReadEventsAsync(
            new ScmEventReadRequest(tagged, ScmContentKind.Description, null, _time.GetUtcNow()), ct);
        await preparation.DetectAndEnqueueAsync(source, tagged, batch, localRepositories, ct);
        // Endzustand je Issue: Folgezyklen überspringen die Referenz ohne Beschreibungs-Read.
        await preparation.CompleteEvaluationAsync(tagged, ct);
    }
}
