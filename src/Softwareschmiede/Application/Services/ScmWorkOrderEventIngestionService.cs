using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Application.Services;

/// <summary>Ergebnisart der lokalen Aufnahme eines serverseitigen SCM-Arbeitsauftrags.</summary>
public enum ScmWorkOrderIngestionKind
{
    /// <summary>Die Beobachtung wurde dem lokalen Ereigniskern angeboten.</summary>
    Offered,

    /// <summary>Der Auftrag gehört nicht zu einem lokal aktiven Repository dieser Instanz.</summary>
    NotApplicable,
}

/// <summary>Ergebnis der Aufnahme eines Arbeitsauftrags in den generischen Ereigniskern.</summary>
/// <param name="Kind">Die Ergebnisart.</param>
/// <param name="EventId">Die Id des vorhandenen oder neu aufgenommenen Kernereignisses; <c>null</c>, wenn die Beobachtung validierungsseitig ohne Ereignis endete.</param>
/// <param name="ProcessingError">Providerneutrale Diagnose eines fehlgeschlagenen Aufnahme-/Zuordnungsversuchs;
/// <c>null</c> bei erfolgreicher Aufnahme oder deterministischer Trigger-Verwerfung.</param>
public sealed record ScmWorkOrderIngestionResult(ScmWorkOrderIngestionKind Kind, Guid? EventId, string? ProcessingError = null)
{
    /// <summary>Der Auftrag ist für diese Instanz nicht zuständig und sollte wieder freigegeben werden.</summary>
    public static readonly ScmWorkOrderIngestionResult NotApplicable = new(ScmWorkOrderIngestionKind.NotApplicable, null);
}

/// <summary>Überführt serverseitig gepufferte SCM-Arbeitsaufträge in den vorhandenen generischen
/// Ereigniskern. Der Dienst besitzt keine eigene Verarbeitungspipeline: Er löst nur lokale
/// Zuständigkeit und Aufgabenzuordnung auf und übergibt die generische Beobachtung an
/// <see cref="ScmEventStore.AcceptPushedObservationAsync"/>.</summary>
public sealed class ScmWorkOrderEventIngestionService(
    SoftwareschmiedeDbContext db,
    PluginActivationService pluginActivation,
    AppSettingService settings,
    ScmEventTaskResolver taskResolver,
    ScmEventStore eventStore,
    ILogger<ScmWorkOrderEventIngestionService> logger)
{
    /// <summary>Prüft die lokale Zuständigkeit und nimmt die generische Beobachtung des Auftrags in den Kern auf.</summary>
    /// <param name="order">Der reservierte Arbeitsauftrag im geteilten Pull-Vertrag.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public async Task<ScmWorkOrderIngestionResult> IngestAsync(ScmWorkOrderDto order, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        var observation = order.Event ?? throw new InvalidOperationException("Der Arbeitsauftrag enthält keine generische SCM-Beobachtung.");

        // Der klassische Ereigniskern verarbeitet ausschließlich die drei ursprünglich
        // freigegebenen Textkombinationen. Erweiterte oder künftig unbekannte normalisierte
        // Ereignisarten sind Transportdaten für die smarte Orchestrierung und werden hier
        // deterministisch als nicht zuständig freigegeben, statt als Fehler retryt oder als
        // Pull-Request falsch interpretiert zu werden.
        if (order.EventType is not ("issues.opened" or "issue_comment.created" or "pull_request.opened"))
        {
            logger.LogDebug("SCM-Arbeitsauftrag {OrderId} mit nicht klassischem Ereignistyp {EventType} wird freigegeben.", order.OrderId, order.EventType);
            return ScmWorkOrderIngestionResult.NotApplicable;
        }

        var eventRepository = observation.Reference.Repository;
        // Aktivierungsbewusste Provider-Auflösung wie im smarten Pfad: Ein installiertes, aber
        // deaktiviertes SCM-Plugin wird auch im klassischen Ereigniskern nicht benutzt — die
        // ausdrückliche Anwenderentscheidung gilt consumerübergreifend. Die Instanz ist für
        // Aufträge dieses Providers dann schlicht nicht zuständig (Freigabe wie bislang bei
        // fehlendem Plugin); fehlende Aktivierungseinträge gelten weiterhin als aktiviert.
        var plugin = (await pluginActivation.GetEnabledSourceCodeManagementPluginsAsync(ct))
            .FirstOrDefault(x => string.Equals(x.PluginPrefix, eventRepository.ProviderPrefix, StringComparison.OrdinalIgnoreCase));
        if (plugin is not IScmEventSource source)
        {
            logger.LogDebug("SCM-Arbeitsauftrag {OrderId} gehört zu unbekanntem Provider {Provider} und wird freigegeben.", order.OrderId, eventRepository.ProviderPrefix);
            return ScmWorkOrderIngestionResult.NotApplicable;
        }

        var repositories = await db.GitRepositories.AsNoTracking()
            .Where(x => x.Active)
            .ToListAsync(ct);
        var expectedAlias = ScmRepositoryAliasKey.CanonicalOrRaw(source,
            $"{eventRepository.Owner}/{eventRepository.Name}", logger);
        var candidates = repositories
            .Where(x => ScmPluginMatcher.MatchesPlugin(plugin, x) && !string.IsNullOrWhiteSpace(x.RepositoryUrl))
            .Where(x => string.Equals(
                ScmRepositoryAliasKey.CanonicalOrRaw(source, x.RepositoryUrl, logger),
                expectedAlias,
                StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 0)
        {
            logger.LogDebug("SCM-Arbeitsauftrag {OrderId} gehört zum lokal nicht registrierten Repository {Owner}/{Name} und wird freigegeben.",
                order.OrderId, eventRepository.Owner, eventRepository.Name);
            return ScmWorkOrderIngestionResult.NotApplicable;
        }

        // Bereits im Kern bekannte EventKeys sind eine vollständige Dedup-Entscheidung. Sie dürfen
        // nicht erneut von der Verfügbarkeit der Repository-/Referenzauflösung abhängen: Sonst könnte
        // ein vorübergehender Providerfehler einen bereits verarbeiteten Auftrag falsch als Failed melden.
        var existingEventId = await db.ScmIncomingEvents.AsNoTracking()
            .Where(x => x.EventKey == observation.EventKey)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);
        if (existingEventId is not null)
            return new ScmWorkOrderIngestionResult(ScmWorkOrderIngestionKind.Offered, existingEventId);

        // Neuverarbeitungsschutz über die smarte Event-/Zustellungsmarke: Ereignisse, die bereits
        // smart durable aufgenommen wurden, dürfen beim Zurückschalten nicht klassisch erneut
        // verarbeitet werden (Reconciliation-Überlappungsfall: Der serverseitige Abgleich erzeugt
        // den klassischen Arbeitsauftrag für einen Zustandsübergang aus der smarten Phase
        // möglicherweise erst nach dem Rückwechsel). Die Prüfung ist bewusst eine exakte
        // Ereignisidentität — über den vertraglich pull-kompatiblen EventKey der drei klassischen
        // Textkombinationen sowie über die Webhook-Zustellungs-Id — und keine reine
        // Sequenzbereichs-Unterdrückung unterhalb der Strommarke: Ereignisse, die smart
        // NICHT verarbeitet hat (Absender-Policy-Verwerfung, damals nicht vorhandenes Projekt,
        // Fehler vor dem durablen Commit), stehen nicht im projektbezogenen Speicher und müssen
        // klassisch nachverarbeitet werden dürfen. Wie die Kern-Deduplizierung hängt auch diese
        // Entscheidung nicht von der Verfügbarkeit der Repository-/Referenzauflösung ab.
        // Zusätzlich zu den noch retentionbehafteten Ereigniszeilen werden die minimalen,
        // inhaltsfreien Verarbeitungsmarken geprüft; sie überleben die 30-Tage-Retention
        // und verhindern Doppelverarbeitung auch nach langem Serverrückstau/Reconciliation.
        var smartEventKeyMatch = await db.ProjectOrchestrationEvents.AsNoTracking()
            .Where(x => x.EventKey == observation.EventKey)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);
        var retainedEventKeyMatch = await db.ProjectOrchestrationProcessedEventMarkers.AsNoTracking()
            .Where(x => x.EventKey == observation.EventKey)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);
        var deliveryId = observation.NormalizedEvent?.DeliveryId;
        var smartDeliveryMatch = string.IsNullOrEmpty(deliveryId)
            ? null
            : await db.ProjectOrchestrationEvents.AsNoTracking()
                .Where(x => x.DeliveryId == deliveryId)
                .Select(x => (Guid?)x.Id)
                .FirstOrDefaultAsync(ct);
        var retainedDeliveryMatch = string.IsNullOrEmpty(deliveryId)
            ? null
            : await db.ProjectOrchestrationProcessedEventMarkers.AsNoTracking()
                .Where(x => x.DeliveryId == deliveryId)
                .Select(x => (Guid?)x.Id)
                .FirstOrDefaultAsync(ct);
        if (smartEventKeyMatch is not null || smartDeliveryMatch is not null
            || retainedEventKeyMatch is not null || retainedDeliveryMatch is not null)
        {
            logger.LogDebug("SCM-Arbeitsauftrag {OrderId} wurde bereits smart verarbeitet (Ereignis {SmartEventId}) und wird klassisch nicht erneut verarbeitet.",
                order.OrderId, smartEventKeyMatch ?? smartDeliveryMatch ?? retainedEventKeyMatch ?? retainedDeliveryMatch);
            return new ScmWorkOrderIngestionResult(ScmWorkOrderIngestionKind.Offered, null);
        }

        var accountMode = await settings.GetScmAccountModeAsync(ct);
        var triggerKeyword = await settings.GetScmTriggerKeywordAsync(ct);
        var delayKeyword = await settings.GetScmDelayKeywordAsync(ct);
        // Keine stille candidates[0]-Willkür: Repositories mit unaufgelöster Mehrfachzuordnung
        // gelten als nicht eindeutig zugeordnet. Die Aufnahme endet mit einer verständlichen,
        // redigierten Konfliktdiagnose als Failed (serverseitige Retry-Semantik); nach der
        // Konfliktauflösung kann eine erneute Zustellung wieder erfolgreich aufgenommen werden.
        var conflictedCandidates = candidates.Where(x => x.UniquenessConflict).ToList();
        if (candidates.Count > 1 || conflictedCandidates.Count > 0)
        {
            var diagnosis = candidates.Count > 1
                ? $"Das Repository {eventRepository.Owner}/{eventRepository.Name} ist lokal mehreren Projekten zugeordnet (unaufgelöster Mehrfachzuordnungs-Konflikt) und daher nicht eindeutig zugeordnet. Lösen Sie den Konflikt, indem Sie die Zuordnung in allen bis auf ein Projekt entfernen."
                : $"Das Repository {eventRepository.Owner}/{eventRepository.Name} ist Teil einer unaufgelösten Mehrfachzuordnung aus einem älteren Datenbestand und daher nicht eindeutig zugeordnet. Lösen Sie den Konflikt in der Projektverwaltung.";
            logger.LogWarning("SCM-Arbeitsauftrag {OrderId} betrifft ein nicht eindeutig zugeordnetes Repository {Owner}/{Name} und endet als Failed.",
                order.OrderId, eventRepository.Owner, eventRepository.Name);
            return new ScmWorkOrderIngestionResult(ScmWorkOrderIngestionKind.Offered, null, diagnosis);
        }

        var localRepository = candidates[0];
        var resolvedRepository = await source.GetEventRepositoryAsync(
            new ScmRepositoryContext(localRepository.Id, plugin.PluginPrefix, localRepository.RepositoryUrl, accountMode), ct);
        if (!string.Equals(resolvedRepository.Host, eventRepository.Host, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(resolvedRepository.RepositoryId, eventRepository.RepositoryId, StringComparison.Ordinal)
            || !string.Equals(
                ScmRepositoryAliasKey.CanonicalOrRaw(source, $"{resolvedRepository.Owner}/{resolvedRepository.Name}", logger),
                expectedAlias,
                StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Die lokale Repository-Auflösung für SCM-Arbeitsauftrag {OrderId} widerspricht der Auftragsidentität; der Auftrag wird freigegeben.", order.OrderId);
            return ScmWorkOrderIngestionResult.NotApplicable;
        }

        // Viewer-, Konto- und Owner-Identität sind lokale Sicht auf dasselbe fachliche Repository.
        // Die EventKey-tragenden Felder ProviderPrefix/Host/RepositoryId/Kind/Nummer/Content/Revision
        // bleiben unverändert, damit Push- und Pull-Beobachtung denselben Kernschlüssel besitzen.
        var rebasedRepository = eventRepository with
        {
            OwnerId = resolvedRepository.OwnerId ?? eventRepository.OwnerId,
            ViewerId = resolvedRepository.ViewerId,
            ViewerLogin = resolvedRepository.ViewerLogin,
            CanWrite = resolvedRepository.CanWrite,
            Account = resolvedRepository.Account,
        };
        var rebased = observation with
        {
            Reference = observation.Reference with { Repository = rebasedRepository }
        };
        if (!string.Equals(rebased.EventKey, observation.EventKey, StringComparison.Ordinal))
            throw new InvalidOperationException("Die lokale Repository-Rebasierung hat die SCM-Ereignisidentität verändert.");

        Guid? workItemId = null;
        var unassigned = true;
        string? processingError = null;
        if (ScmEventValidationService.GetRejection(rebased, triggerKeyword) is null)
        {
            var resolution = await taskResolver.ResolveAsync(rebased.Reference, source, rebased, candidates, ct);
            workItemId = resolution.WorkItemId;
            // Wie im Pull-Eingang bleibt Mehrdeutigkeit von „keine Aufgabe“ unterscheidbar:
            // unassigned=false ohne workItemId bildet im Store die AmbiguousAssignmentDiagnostic.
            unassigned = resolution.Kind == ScmTaskResolutionKind.Unassigned;
            // Eine triggerlose Beobachtung ist eine erfolgreiche Filterentscheidung. Ein
            // auslösender Auftrag ohne zuordenbare Aufgabe ist dagegen kein abgeschlossener
            // Transport: Der Pull-Weg würde die unaufgelöste Identität später erneut prüfen;
            // der Serverauftrag muss daher als fehlgeschlagen gemeldet werden statt verloren zu gehen.
            processingError = resolution.Kind switch
            {
                ScmTaskResolutionKind.Assigned => null,
                ScmTaskResolutionKind.Ambiguous => ScmEventStore.AmbiguousAssignmentDiagnostic,
                _ => ScmEventStore.UnassignedDiagnostic,
            };
        }

        var eventId = await eventStore.AcceptPushedObservationAsync(
            workItemId, rebased, unassigned, triggerKeyword, delayKeyword, ct);
        return new ScmWorkOrderIngestionResult(ScmWorkOrderIngestionKind.Offered, eventId, processingError);
    }
}
