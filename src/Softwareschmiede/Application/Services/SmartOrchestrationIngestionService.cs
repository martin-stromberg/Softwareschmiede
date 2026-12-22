using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Application.Services;

/// <summary>Ergebnisart der smarten Aufnahme eines serverseitigen SCM-Arbeitsauftrags.</summary>
public enum SmartIngestionOutcome
{
    /// <summary>Der Transportauftrag ist abgeschlossen: durable im projektbezogenen Speicher
    /// (inklusive idempotentem Duplikat) oder als deterministisch geprüfte Policy-Verwerfung.</summary>
    Completed,

    /// <summary>Die Aufnahme ist vor dem durablen Commit fehlgeschlagen (serverseitiges Retry);
    /// bei einer unaufgelösten Repository-Mehrfachzuordnung mit redigierter Konfliktdiagnose.</summary>
    Failed,

    /// <summary>Der Auftrag gehört nicht zu einem lokal zuständigen Repository dieser Instanz
    /// und wird wieder freigegeben — ausschließlich bei lokaler Nichtzuständigkeit.</summary>
    NotApplicable,
}

/// <summary>Ergebnis der smarten Aufnahme.</summary>
/// <param name="Outcome">Die Ergebnisart.</param>
/// <param name="ProjectId">Das zugeordnete Projekt, soweit aufgelöst.</param>
/// <param name="Error">Geheimnisfreie, redigierte Diagnose bei <see cref="SmartIngestionOutcome.Failed"/>.</param>
/// <param name="PolicyRejected"><see langword="true"/>, wenn die Aufnahme eine protokollierte
/// deterministische Absender-Policy-Verwerfung war (transportseitig dennoch Completed).</param>
/// <param name="ProjectDisabled"><see langword="true"/>, wenn die Aufnahme eine protokollierte
/// deterministische Ablehnung wegen deaktivierter projektbezogener smarter Orchestrierung war
/// (transportseitig dennoch Completed — kein Endlos-Retry).</param>
public sealed record SmartIngestionResult(SmartIngestionOutcome Outcome, Guid? ProjectId, string? Error = null, bool PolicyRejected = false, bool ProjectDisabled = false);

/// <summary>Überführt serverseitige SCM-Arbeitsaufträge der Consumer-Art
/// <see cref="ScmWorkOrderConsumerKind.SmartOrchestration"/> in den durable projektbezogenen
/// Ereignisspeicher der Orchestrierung. Der Auftrag ist ein reiner Transportauftrag: Er gilt
/// als abgeschlossen, sobald das normalisierte Ereignis atomar und durable aufgenommen wurde
/// (inklusive idempotenter Duplikate) — nicht erst bei Batch-Zustellung, Turn-Ende oder
/// fachlicher Abarbeitung. Deterministische Absender-Policy-Verwerfungen werden nachvollziehbar
/// protokolliert (Audit) und als abgeschlossene Filterentscheidung gemeldet; Pause, nicht
/// laufende Orchestrierungs-Sessions oder spätere Zustellfehler verändern die Transportmeldung
/// niemals. <c>NotApplicable</c> ist ausschließlich lokaler Nichtzuständigkeit vorbehalten.</summary>
public sealed class SmartOrchestrationIngestionService(
    SoftwareschmiedeDbContext db,
    IPluginManager pluginManager,
    PluginActivationService pluginActivation,
    AppSettingService settings,
    ProjectOrchestrationEventStore eventStore,
    ProjectOrchestrationAuditService auditService,
    ILogger<SmartOrchestrationIngestionService> logger,
    SmartOrchestrationRuntimeStatus? runtimeStatus = null)
{
    /// <summary>Handlungsleitender Gesundungshinweis für serverseitige Fehlerdiagnosen. In der
    /// Statuszeile der Anwendung steht derselbe Hinweis einmalig am Ende
    /// (<see cref="SmartOrchestrationRuntimeStatus.AssignmentHealingHint"/>); die ereignisscharfen
    /// Meldungen selbst bleiben frei davon, damit er bei mehreren offenen Problemen nicht wiederholt wird.</summary>
    private const string HealingHint = SmartOrchestrationRuntimeStatus.AssignmentHealingHint;

    /// <summary>Mehrinstanzen-Hinweis ohne Einzelplatz-Jargon: Erklärt den Instanzbegriff nur dort,
    /// wo er für die Handlungsweise relevant ist.</summary>
    private const string MultiInstanceHint = "(Bei mehreren Installationen: auf der Installation, die das Projekt verwaltet.)";

    /// <summary>Mehrinstanzen-Hinweis der Plugin-Meldungen: Dort ist von keinem Projekt die Rede —
    /// die Klammer benennt den Bezug daher selbsttragend über die verarbeitende Installation.</summary>
    private const string MultiInstancePluginHint = "(Bei mehreren Installationen: auf der Installation, die Ereignisse dieses Anbieters verarbeiten soll.)";

    private static string AssignmentKey(ScmWorkOrderDto order, ScmNormalizedEvent normalized)
        => normalized.EventKey ?? normalized.DeliveryId ?? order.OrderId.ToString("N");

    private void ReportAssignmentProblem(ScmWorkOrderDto order, ScmNormalizedEvent normalized, string message)
        => runtimeStatus?.ReportAssignmentProblem(AssignmentKey(order, normalized), message, DateTimeOffset.UtcNow);

    private void ClearAssignmentProblem(ScmWorkOrderDto order, ScmNormalizedEvent normalized)
        => runtimeStatus?.ClearAssignmentProblem(AssignmentKey(order, normalized));

    /// <summary>Prüft Zuständigkeit und Berechtigung und nimmt das normalisierte Ereignis durable auf.</summary>
    /// <param name="order">Der reservierte Arbeitsauftrag der smarten Consumer-Art.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public async Task<SmartIngestionResult> IngestAsync(ScmWorkOrderDto order, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        var observation = order.Event ?? throw new InvalidOperationException("Der Arbeitsauftrag enthält keine generische SCM-Beobachtung.");
        var normalized = observation.NormalizedEvent;
        if (normalized is null)
        {
            // Der smarte Strom transportiert vertraglich immer normalisierte Ereignisse. Ohne
            // normalisierte Identität ist weder eine Absenderprüfung noch eine durable Aufnahme
            // zulässig — das ist ein Fehler vor dem durablen Commit, keine Nichtzuständigkeit.
            logger.LogWarning("Der smarte SCM-Arbeitsauftrag {OrderId} enthält kein normalisiertes Ereignis und endet als Failed.", order.OrderId);
            return new SmartIngestionResult(SmartIngestionOutcome.Failed, null,
                "Der Auftrag enthält kein normalisiertes Ereignis (Server-Vertragsverletzung der smarten Consumer-Art).");
        }

        var eventRepository = observation.Reference.Repository;
        // Aktivierungsbewusste Provider-Auflösung: Ein installiertes, aber deaktiviertes SCM-Plugin
        // ist nicht verfügbar und wird auch nicht für Verifikation oder Aufnahme benutzt. Die
        // Diagnose unterscheidet die drei Fälle deaktiviert / nicht vorhanden / ohne Ereignisquelle,
        // damit der Anwender die jeweils reale Handlung (aktivieren statt unmöglichem „installieren") erhält.
        var enabledPlugins = await pluginActivation.GetEnabledSourceCodeManagementPluginsAsync(ct);
        var plugin = enabledPlugins
            .FirstOrDefault(x => string.Equals(x.PluginPrefix, eventRepository.ProviderPrefix, StringComparison.OrdinalIgnoreCase));
        if (plugin is not IScmEventSource source)
        {
            var installedPlugin = pluginManager.GetSourceCodeManagementPlugins()
                .FirstOrDefault(x => string.Equals(x.PluginPrefix, eventRepository.ProviderPrefix, StringComparison.OrdinalIgnoreCase));
            string providerProblem;
            if (installedPlugin is not null && plugin is null)
            {
                providerProblem =
                    $"weil das Plugin ‚{installedPlugin.PluginName}' auf dieser Installation deaktiviert ist. " +
                    $"Aktivieren und richten Sie es unter Einstellungen → Plugins ein. {MultiInstancePluginHint}";
            }
            else if (installedPlugin is not null)
            {
                providerProblem =
                    $"weil das Plugin ‚{installedPlugin.PluginName}' keine SCM-Ereignisverarbeitung unterstützt.";
            }
            else
            {
                providerProblem =
                    $"weil auf dieser Installation kein SCM-Plugin für den Anbieter ‚{eventRepository.ProviderPrefix}' vorhanden ist. " +
                    $"Richten Sie das passende Plugin unter Einstellungen → Plugins ein. {MultiInstancePluginHint}";
            }

            logger.LogDebug("Der smarte SCM-Arbeitsauftrag {OrderId} gehört zu nicht aktiviertem/verfügbarem Provider {Provider} und wird freigegeben.", order.OrderId, eventRepository.ProviderPrefix);
            ReportAssignmentProblem(order, normalized,
                $"Ereignis {normalized.EventKey} ({eventRepository.Owner}/{eventRepository.Name}) wird nicht verarbeitet, {providerProblem}");
            return new SmartIngestionResult(SmartIngestionOutcome.NotApplicable, null);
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
            logger.LogDebug("Der smarte SCM-Arbeitsauftrag {OrderId} gehört zum lokal nicht registrierten Repository {Owner}/{Name} und wird freigegeben.",
                order.OrderId, eventRepository.Owner, eventRepository.Name);
            ReportAssignmentProblem(order, normalized,
                $"Ereignis {normalized.EventKey} ({eventRepository.Owner}/{eventRepository.Name}) wird nicht verarbeitet, weil das Repository auf dieser Installation keinem aktiven Projekt zugeordnet ist. " +
                $"Öffnen Sie das Projekt, zu dem das Repository gehört, und ordnen Sie das Repository dort im Abschnitt ‚Repository' zu. {MultiInstanceHint}");
            return new SmartIngestionResult(SmartIngestionOutcome.NotApplicable, null);
        }

        // Unaufgelöste Mehrfachzuordnung: kein stilles Verwerfen und keine Freigabe, sondern
        // Failed mit verständlicher, redigierter Konfliktdiagnose (serverseitiges Retry; nach
        // Konfliktauflösung wird eine erneute Zustellung wieder erfolgreich aufgenommen).
        var conflictedCandidates = candidates.Where(x => x.UniquenessConflict).ToList();
        if (candidates.Count > 1 || conflictedCandidates.Count > 0)
        {
            // Der Gesundungshinweis steht in der serverseitigen Fehlerdiagnose (einmalig je Auftrag);
            // die ereignisscharfe Statusmeldung bleibt frei davon — die Statuszeile ergänzt ihn selbst
            // einmalig am Ende (SmartOrchestrationRuntimeStatus.AssignmentHealingHint).
            var diagnosisCore = candidates.Count > 1
                ? $"Das Repository {eventRepository.Owner}/{eventRepository.Name} ist lokal mehreren Projekten zugeordnet (unaufgelöster Mehrfachzuordnungs-Konflikt) und daher nicht eindeutig zugeordnet. Lösen Sie den Konflikt in der Projektverwaltung, indem Sie die Zuordnung in allen bis auf ein Projekt entfernen."
                : $"Das Repository {eventRepository.Owner}/{eventRepository.Name} ist Teil einer unaufgelösten Mehrfachzuordnung aus einem älteren Datenbestand und daher nicht eindeutig zugeordnet. Lösen Sie den Konflikt in der Projektverwaltung.";
            var diagnosis = diagnosisCore + " " + HealingHint;
            logger.LogWarning("Der smarte SCM-Arbeitsauftrag {OrderId} betrifft ein nicht eindeutig zugeordnetes Repository {Owner}/{Name} und endet als Failed.",
                order.OrderId, eventRepository.Owner, eventRepository.Name);
            ReportAssignmentProblem(order, normalized, $"Ereignis {normalized.EventKey}: {diagnosisCore}");
            return new SmartIngestionResult(SmartIngestionOutcome.Failed, null, diagnosis);
        }

        var localRepository = candidates[0];
        try
        {
            // Der Kontomodus ist eine untergeordnete Dimension der klassischen Überwachung und
            // im smarten Modus keine anwenderwirksame Auswahl. Für die rein technische lokale
            // Repository-Auflösung wird daher deterministisch der Standardkontext verwendet;
            // eine Keyword-/Kontomodus-Auslöseprüfung existiert in diesem Pfad nicht.
            var resolvedRepository = await source.GetEventRepositoryAsync(
                new ScmRepositoryContext(localRepository.Id, plugin.PluginPrefix, localRepository.RepositoryUrl, ScmAccountMode.UserAccount), ct);
            if (!string.Equals(resolvedRepository.Host, eventRepository.Host, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(resolvedRepository.RepositoryId, eventRepository.RepositoryId, StringComparison.Ordinal)
                || !string.Equals(
                    ScmRepositoryAliasKey.CanonicalOrRaw(source, $"{resolvedRepository.Owner}/{resolvedRepository.Name}", logger),
                    expectedAlias,
                    StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Die lokale Repository-Auflösung für den smarten SCM-Arbeitsauftrag {OrderId} widerspricht der Auftragsidentität; der Auftrag wird freigegeben.", order.OrderId);
                ReportAssignmentProblem(order, normalized,
                    $"Ereignis {normalized.EventKey} ({eventRepository.Owner}/{eventRepository.Name}) wird nicht verarbeitet: Es ist zwar einem lokalen Repository zugeordnet, die Verifikation widerspricht jedoch der Ereignisidentität. " +
                    $"Prüfen Sie in der Projektverwaltung, ob die im Projekt hinterlegte Repository-Adresse noch zum Repository passt (z. B. nach einer Umbenennung beim SCM-Anbieter), und ordnen Sie es gegebenenfalls erneut zu.");
                return new SmartIngestionResult(SmartIngestionOutcome.NotApplicable, null);
            }

            ClearAssignmentProblem(order, normalized);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // Ein Auflösungsfehler ist ein Fehler vor dem durablen Commit — niemals NotApplicable,
            // weil die lokale Zuständigkeit grundsätzlich gegeben ist (Retry durch den Server).
            logger.LogWarning(ex, "Die Repository-Auflösung des smarten SCM-Arbeitsauftrags {OrderId} ist fehlgeschlagen.", order.OrderId);
            return new SmartIngestionResult(SmartIngestionOutcome.Failed, localRepository.ProjectId,
                "Die lokale Repository-Auflösung ist vor der durable Aufnahme fehlgeschlagen: " + ex.GetType().Name);
        }

        var projectId = localRepository.ProjectId;
        var canonicalAddress = localRepository.CanonicalAddress ?? localRepository.RepositoryUrl;

        // Retentionfeste idempotente Transportbestätigung: Nach der 30-Tage-Retention ist die
        // payloadtragende Ereigniszeile physikalisch entfernt, die minimale inhaltsfreie
        // Verarbeitungsmarke bleibt jedoch erhalten. Ein sehr später Serverrückstau oder eine
        // Reconciliation darf dadurch weder eine erneute inhaltliche Aufnahme noch eine erneute
        // Orchestrierungszustellung auslösen. Policy-Verwerfungen besitzen bewusst keine solche
        // Marke, weil sie nie smart verarbeitet wurden.
        var retainedMatch = await db.ProjectOrchestrationProcessedEventMarkers.AsNoTracking()
            .Where(x => x.EventKey == normalized.EventKey
                        || (normalized.DeliveryId != null && x.DeliveryId == normalized.DeliveryId))
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);
        if (retainedMatch is not null)
        {
            logger.LogDebug("Das Ereignis {EventKey} des smarten SCM-Arbeitsauftrags {OrderId} wurde bereits verarbeitet; die Retention-Marke {MarkerId} bestätigt den Transport idempotent.",
                normalized.EventKey, order.OrderId, retainedMatch);
            return new SmartIngestionResult(SmartIngestionOutcome.Completed, projectId);
        }

        // Projektbezogener Schalter der smarten Orchestrierung: Die Prüfung steht hinter der
        // eindeutigen Zuordnung inklusive Verifikations-Fallback (die NotApplicable-Semantik bei
        // lokaler Nichtzuständigkeit bleibt erhalten) und hinter der retention-festen Marke
        // (bereits verarbeitete Ereignisse werden weiterhin still idempotent bestätigt), aber vor
        // jeder durable Aufnahme. Das Flag wird je Ereignis aus der Datenbank gelesen — ein
        // Schalterwechsel wirkt daher ohne Neustart der Anwendung. Fehlt der Projektatensatz,
        // gilt fail-safe „deaktiviert".
        var projectEnabled = await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.SmartOrchestrationEnabled)
            .FirstOrDefaultAsync(ct);
        if (!projectEnabled)
        {
            // Deterministische projektbedingte Ablehnung nach dem Präzedenzfall der
            // Absender-Policy-Verwerfung: nicht zustellen, aber als vollständig geprüfte
            // Filterentscheidung nachvollziehbar protokollieren und transportseitig abschließen
            // (kein Endlos-Retry). Die endgültige transportseitige Endbehandlung abgelehnter
            // Ereignisse wird projektweit in einem späteren Schritt konsistent geklärt.
            logger.LogInformation("Das Ereignis {EventKey} des smarten SCM-Arbeitsauftrags {OrderId} wurde abgelehnt, weil die smarte Orchestrierung für Projekt {ProjektId} deaktiviert ist. Aktivieren Sie die smarte Orchestrierung in der Projektansicht, um künftige Ereignisse zu verarbeiten.",
                normalized.EventKey, order.OrderId, projectId);
            // Der ErrorCode folgt dem Format „<stabiler-code>: <handlungsanweisung>" — der
            // stabile Kurzcode vor dem Doppelpunkt bleibt maschinell auswertbar, die kompakte
            // deutsche Handlungsanweisung dahinter macht den Audit-Vermerk für die Anwenderin
            // verständlich. Die Gesamtlänge ist hart auf 100 Zeichen begrenzt (Spaltenlimit).
            return await RejectDeterministicAsync(projectId, canonicalAddress, normalized.Repository.NodeId,
                "ingestion_project_disabled",
                "project-smart-orchestration-disabled: Smarte Orchestrierung in der Projektansicht aktivieren",
                new SmartIngestionResult(SmartIngestionOutcome.Completed, projectId, null, ProjectDisabled: true), ct,
                normalized.EventKey, normalized.DeliveryId);
        }

        // Verbindliche Absenderprüfung vor jeder Aufnahme. Die Webhook-Authentizität (HMAC)
        // ist davon getrennt und bleibt dem Server vorbehalten.
        var verificationContext = new OrchestrationSenderVerificationContext(
            await settings.GetSmartOrchestrationAppBotLoginAsync(ct));
        var verdict = OrchestrationSenderPolicy.Evaluate(normalized, verificationContext);
        if (!verdict.Allowed)
        {
            // Deterministische Policy-Verwerfung: nicht zustellen, aber als vollständig geprüfte
            // Filterentscheidung nachvollziehbar protokollieren und transportseitig abschließen
            // (kein Endlos-Retry). Der Policy-Grund ist als „<stabiler-code>: <erläuterung>"
            // aufgebaut — in die schmale ErrorCode-Spalte gehört ausschließlich der stabile Code,
            // die Langbegründung bleibt dem Log vorbehalten.
            logger.LogInformation("Das Ereignis {EventKey} des smarten SCM-Arbeitsauftrags {OrderId} wurde von der Absenderprüfung verworfen: {Grund}",
                normalized.EventKey, order.OrderId, verdict.Reason);
            return await RejectDeterministicAsync(projectId, canonicalAddress, normalized.Repository.NodeId,
                "ingestion_sender_policy", StableRejectionCode(verdict.Reason),
                new SmartIngestionResult(SmartIngestionOutcome.Completed, projectId, null, PolicyRejected: true), ct,
                normalized.EventKey, normalized.DeliveryId);
        }

        // Durable atomare Aufnahme: Der Transportauftrag endet hier — nicht erst bei
        // Batch-Zustellung oder Turn-Ende. Ein bereits vorhandenes Duplikat desselben
        // EventKeys ist eine idempotente Transportbestätigung ohne Doppelaufnahme.
        try
        {
            var input = new ProjectOrchestrationEventInput(
                normalized.EventKey,
                normalized.EventType ?? order.EventType ?? string.Empty,
                normalized.Kind ?? string.Empty,
                JsonSerializer.Serialize(normalized),
                normalized.OccurredAt,
                normalized.RawPayload,
                order.ServerSequence != 0 ? order.ServerSequence : normalized.ServerSequence,
                normalized.DeliveryId);
            var result = await eventStore.IngestAsync(projectId, input, ct);
            await UpdateStreamWatermarkAsync(order, projectId, normalized.EventKey, input.ServerSequence, ct);
            logger.LogDebug("Das Ereignis {EventKey} des smarten SCM-Arbeitsauftrags {OrderId} wurde durable aufgenommen (Duplikat: {Duplikat}, Sequenz: {Sequenz}).",
                normalized.EventKey, order.OrderId, result.IsDuplicate, result.Event.LocalSequence);
            return new SmartIngestionResult(SmartIngestionOutcome.Completed, projectId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Die durable Aufnahme des smarten SCM-Arbeitsauftrags {OrderId} ist fehlgeschlagen.", order.OrderId);
            return new SmartIngestionResult(SmartIngestionOutcome.Failed, projectId,
                "Die durable Aufnahme in den projektbezogenen Ereignisspeicher ist fehlgeschlagen: " + ex.GetType().Name);
        }
    }

    /// <summary>Protokolliert eine deterministische Ablehnung (projektbedingt deaktiviert oder
    /// Absender-Policy-Verwerfung) als vollständig geprüfte Filterentscheidung im Audit und gibt
    /// das jeweilige abgeschlossene Ergebnis zurück. <paramref name="errorCode"/> ist ein stabiler
    /// maschinenlesbarer Kurzcode — die Spalte <c>ErrorCode</c> ist auf 100 Zeichen begrenzt;
    /// Langbegründungen gehören ausschließlich ins Log, niemals in diese Spalte.</summary>
    private async Task<SmartIngestionResult> RejectDeterministicAsync(
        Guid projectId,
        string canonicalAddress,
        string? repositoryNodeId,
        string toolName,
        string errorCode,
        SmartIngestionResult result,
        CancellationToken ct,
        string? eventKey = null,
        string? deliveryId = null)
    {
        await auditService.RecordAsync(new ProjectOrchestrationAuditEntry
        {
            ProjectId = projectId,
            CanonicalRepositoryAddress = canonicalAddress,
            RepositoryNodeId = repositoryNodeId,
            ToolName = toolName,
            Outcome = "rejected",
            ErrorCode = errorCode.Length > 100 ? errorCode[..100] : errorCode,
            CorrelationId = Guid.NewGuid().ToString("N"),
            // Ereignisbezogene Nachvollziehbarkeit: Die Delivery-ID steht als filterbare
            // Request-Kennung (Spaltenlimit 128), der EventKey als redigierte Parameterangabe —
            // beide sind geheimnisfreie SCM-Plattform-Kennungen und erlauben die Zuordnung der
            // Ablehnung zu einem konkreten SCM-Ereignis auch bei zeitnahen Mehrfachereignissen.
            RequestId = deliveryId is { Length: <= 128 } ? deliveryId : null,
            RedactedParameters = eventKey is null
                ? null
                : JsonSerializer.Serialize(new { eventKey, deliveryId }),
        }, ct);
        return result;
    }

    /// <summary>Extrahiert den stabilen maschinenlesbaren Kurzcode eines Policy-Grunds der Form
    /// „<c>&lt;code&gt;: &lt;erläuterung&gt;</c>" — die verständliche Langbegründung hinter dem
    /// Doppelpunkt ist dem Log vorbehalten und überschreitet den Vertrag der schmalen
    /// <c>ErrorCode</c>-Spalte (100 Zeichen).</summary>
    private static string StableRejectionCode(string reason)
    {
        var separator = reason.IndexOf(':', StringComparison.Ordinal);
        return separator > 0 ? reason[..separator] : reason;
    }

    /// <summary>Führt die durable monotone Verarbeitungsmarke des logischen serverseitigen
    /// Ereignisstroms nach. Sie ist bewusst unabhängig vom Zustell-/Turn-Lifecycle: Bereits die
    /// erfolgreiche durable Aufnahme zählt als smart verarbeitete Transportmarke, damit ein später
    /// klassischer Wiederanlauf diesen Zeitraum nicht erneut verarbeitet.</summary>
    private async Task UpdateStreamWatermarkAsync(
        ScmWorkOrderDto order,
        Guid projectId,
        string eventKey,
        long? serverSequence,
        CancellationToken ct)
    {
        if (serverSequence is not long sequence)
            return;
        var scmEvent = order.Event;
        var repository = scmEvent?.NormalizedEvent?.Repository;
        if (scmEvent is null || repository is null)
            return;

        var streamKey = string.Join('|', new[]
        {
            order.ProviderInstallationKey,
            scmEvent.Reference.Repository.Host.ToLowerInvariant(),
            repository.NodeId,
        }.Select(Uri.EscapeDataString));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(streamKey))).ToLowerInvariant();
        var row = await db.ProjectOrchestrationStreamWatermarks
            .FirstOrDefaultAsync(x => x.StreamKeySha256 == hash, ct);
        if (row is null)
        {
            row = new ProjectOrchestrationStreamWatermark
            {
                Id = Guid.NewGuid(),
                StreamKey = streamKey,
                StreamKeySha256 = hash,
                ProjectId = projectId,
                LastServerSequence = -1,
                UpdatedUtc = DateTimeOffset.UtcNow,
            };
            db.ProjectOrchestrationStreamWatermarks.Add(row);
        }

        if (sequence < row.LastServerSequence)
            return;
        if (sequence == row.LastServerSequence && string.Equals(row.LastEventKey, eventKey, StringComparison.Ordinal))
            return;

        row.ProjectId = projectId;
        row.LastServerSequence = sequence;
        row.LastEventKey = eventKey;
        row.UpdatedUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
