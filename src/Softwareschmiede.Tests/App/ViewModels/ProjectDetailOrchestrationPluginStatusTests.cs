using FluentAssertions;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using System.Reflection;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Plugin-Laufzeitdiagnose der Projektdetail-Anzeige: Datenvertrag aus Plugin-ID,
/// Anzeigename und Laufzeitzustand sowie die verständlichen bereit/aktiv/fehlerhaft-Texte.
/// Die Statuszeile zeigt im Fehlerfall nur den knappen Zustand ohne Fehlerauszug; ohne
/// Plugin-Kontext wird keine falsche Zuordnung vorgetäuscht.</summary>
public sealed class ProjectDetailOrchestrationPluginStatusTests
{
    private static ProjectOrchestrationInsight CreateInsight(
        string? activePluginId = null,
        string? activePluginDisplayName = null,
        string? boundSessionPluginId = null,
        OrchestrationPluginRuntimeState state = OrchestrationPluginRuntimeState.Inactive,
        string? persistedSessionId = null,
        string? lastError = null,
        string? lastUserPromptError = null)
        => new(
            persistedSessionId,
            RuntimeSessionId: null,
            "Wartet auf Ereignisse",
            lastError,
            lastError is null ? 0 : 1,
            ControlledCompletionRequested: false,
            IsPaused: false,
            PausedUntilUtc: null,
            ProjectOrchestrationTransitionState.None,
            string.Empty,
            0, 0, 0, 0,
            lastUserPromptError,
            null,
            activePluginId,
            activePluginDisplayName,
            boundSessionPluginId,
            state);

    /// <summary>Aktive Agentensession zeigt den aktiven Plugin-Text.</summary>
    [Fact]
    public void ProjectDetail_OrchestrationPluginStatus_Active_ShowsActiveText()
    {
        var text = ProjectDetailViewModel.BuildPluginStatusText(CreateInsight(
            activePluginId: "devin-acp",
            activePluginDisplayName: "Devin ACP",
            boundSessionPluginId: "devin-acp",
            state: OrchestrationPluginRuntimeState.Active,
            persistedSessionId: "session-1"));
        text.Should().Be("Plugin: Devin ACP — aktiv");
    }

    /// <summary>Host ohne aktive Session zeigt den bereit-Text; eine Legacy-Bindung ohne
    /// Plugin-ID wird geheimnisfrei als Copilot aufgelöst.</summary>
    [Fact]
    public void ProjectDetail_OrchestrationPluginStatus_Ready_ResolvesLegacyBindingAsCopilot()
    {
        var text = ProjectDetailViewModel.BuildPluginStatusText(CreateInsight(
            boundSessionPluginId: null,
            state: OrchestrationPluginRuntimeState.Ready,
            persistedSessionId: "legacy-session"));
        text.Should().Be("Plugin: GitHub Copilot CLI — bereit");
    }

    /// <summary>Offene Fehler zeigen in der Statuszeile nur den knappen fehlerhaft-Zustand;
    /// die Fehlerdetails stehen ausschließlich im Fehlerbereich und werden nicht redundant wiederholt.</summary>
    [Fact]
    public void ProjectDetail_OrchestrationPluginStatus_Faulted_ShowsCompactStateWithoutErrorExcerpt()
    {
        var text = ProjectDetailViewModel.BuildPluginStatusText(CreateInsight(
            activePluginId: "devin-acp",
            activePluginDisplayName: "Devin ACP",
            state: OrchestrationPluginRuntimeState.Faulted,
            lastError: "Verbindung zum internen MCP-Server fehlgeschlagen\nweitere Diagnosezeile mit Details"));
        text.Should().Be("Plugin: Devin ACP — fehlerhaft",
            "die Statuszeile zeigt nur den Zustand; Fehlerdetails stehen im Fehlerbereich darunter");
    }

    /// <summary>Ohne jeden Plugin-Kontext bleibt die Zeile leer statt eine falsche
    /// Plugin-Zuordnung vorzutäuschen.</summary>
    [Fact]
    public void ProjectDetail_OrchestrationPluginStatus_WithoutContext_StaysEmpty()
    {
        ProjectDetailViewModel.BuildPluginStatusText(CreateInsight()).Should().BeEmpty();
    }

    /// <summary>Deaktivierte Zwischenprompts erhalten einen konkreten Grund je Zustand statt
    /// einer unerklärten nicht klickbaren Schaltfläche; bei zustellfähiger Session bleibt der
    /// Hinweis ausgeblendet.</summary>
    [Fact]
    public void ProjectDetail_IntermediatePromptAvailability_ExplainsDisabledStates()
    {
        ProjectDetailViewModel.BuildIntermediatePromptAvailabilityText(deliverable: false, quarantined: false, controlledCompletionRequested: false)
            .Should().Contain("keine Orchestrierungs-Session", "ohne Session ist die Schaltfläche verständlich deaktiviert");
        ProjectDetailViewModel.BuildIntermediatePromptAvailabilityText(deliverable: false, quarantined: true, controlledCompletionRequested: false)
            .Should().Contain("nicht vollständig nachgewiesen", "die Quarantäne erklärt Schutzgrund und automatische Prüfung");
        ProjectDetailViewModel.BuildIntermediatePromptAvailabilityText(deliverable: false, quarantined: false, controlledCompletionRequested: true)
            .Should().Contain("kontrolliert abgeschlossen", "der kontrollierte Abschluss erklärt die vorübergehende Nichtverfügbarkeit");
        ProjectDetailViewModel.BuildIntermediatePromptAvailabilityText(deliverable: true, quarantined: false, controlledCompletionRequested: false)
            .Should().BeNull("bei zustellfähiger Session gibt es keinen Deaktivierungsgrund");
    }

    /// <summary>Offene Session- und Zwischenpromptfehler sind handlungsorientiert eingeordnet:
    /// automatische Wiederherstellung bzw. nicht erneut senden steht vor der technischen Ursache,
    /// die diagnostisch erhalten bleibt.</summary>
    [Fact]
    public void ProjectDetail_OpenOrchestrationErrors_AreActionOrientedAndKeepTechnicalCause()
    {
        var insight = CreateInsight(
            lastError: "Connection reset by peer",
            lastUserPromptError: "prompt transport timeout");

        var text = ProjectDetailViewModel.BuildOpenOrchestrationErrorText(insight);

        text.Should().Contain("automatisch kontrolliert neu aufgebaut");
        text.Should().Contain("nicht erneut senden");
        text.Should().Contain("Technische Ursache: Connection reset by peer");
        text.Should().Contain("Technische Ursache: prompt transport timeout");
    }

    /// <summary>Die Quarantäne erklärt Unsicherheit, Schutzmaßnahme und automatische weitere
    /// Prüfung in Anwendersprache statt interne Outcome-Codes unkommentiert anzuzeigen.</summary>
    [Fact]
    public void ProjectDetail_QuarantineStatus_ExplainsUncertaintyAndAutomaticRecovery()
    {
        var text = ProjectDetailViewModel.BuildQuarantineStatusText(
            new ProjectOrchestrationQuarantineSnapshot(Guid.NewGuid(), "timeout-unresolved", DateTimeOffset.UtcNow.AddMinutes(-3)));

        text.Should().Contain("nicht rechtzeitig vollständig nachgewiesen");
        text.Should().Contain("vorübergehend von der Orchestrierung ausgeschlossen");
        text.Should().Contain("automatisch wiederholt");
        text.Should().NotContain("timeout-unresolved");
    }

    /// <summary>Der Orchestrierungsbereich besitzt eine kurze automatische Aktualisierung
    /// (zwei Sekunden) und ist damit nicht mehr ausschließlich eine manuelle Momentaufnahme;
    /// der Timer ist aktiviert und wird mit dem ViewModel entsorgt.</summary>
    [Fact]
    public void ProjectDetail_OrchestrationStatus_HasNearLiveAutomaticRefreshTimer()
    {
        using var sut = new ProjectDetailViewModel(
            projectService: null!,
            workItemService: null!,
            serviceProvider: null!,
            dialogService: null!,
            pluginManager: null!,
            logger: NullLogger<ProjectDetailViewModel>.Instance);

        var field = typeof(ProjectDetailViewModel).GetField("_orchestrationRefreshTimer", BindingFlags.Instance | BindingFlags.NonPublic);
        field.Should().NotBeNull("die automatische Orchestrierungsaktualisierung ist verbindlicher Bestandteil der Ansicht");
        var timer = field!.GetValue(sut).Should().BeOfType<DispatcherTimer>().Subject;
        timer.Interval.Should().Be(TimeSpan.FromSeconds(2));
        timer.IsEnabled.Should().BeTrue();
    }

    /// <summary>Audit-Zeilen übersetzen interne Werkzeug- und Ergebnisnamen vollständig in
    /// verständliche deutsche Begriffe; die Korrelation bleibt als abgesetzte technische
    /// Detailzeile nachvollziehbar, ohne die Primärzeile mit Kennungen zu belasten.</summary>
    [Fact]
    public void ProjectDetail_AuditFormatting_UsesGermanToolAndOutcomeLabels()
    {
        var entry = new ProjectOrchestrationAuditEntry
        {
            ProjectId = Guid.NewGuid(),
            CanonicalRepositoryAddress = "github.com/example/repo",
            ToolName = "start_pull_request_task",
            Outcome = "Success",
            CorrelationId = "corr-1",
            TimestampUtc = DateTimeOffset.UtcNow,
        };

        var item = OrchestrationAuditDisplayItem.FromDomain(entry);

        item.ToolLabel.Should().Be("Pull-Request-Aufgabe starten");
        item.OutcomeLabel.Should().Be("erfolgreich");
        item.TechnicalLabel.Should().Contain("Vorgang corr-1");
        item.ToolLabel.Should().NotContain("start_pull_request_task");
        item.OutcomeLabel.Should().NotContain("Success");
        item.IsSuccess.Should().BeTrue();
        item.IsFailure.Should().BeFalse();
    }

    /// <summary>Batch- und Vorgangskennungen stehen nicht mehr in der Primärzeile, sondern
    /// abgesetzt und gekürzt in einer eigenen technischen Detailzeile.</summary>
    [Fact]
    public void ProjectDetail_AuditFormatting_MovesFullLengthTechnicalIdsIntoShortenedDetailLine()
    {
        var batchId = Guid.NewGuid();
        var correlationId = Guid.NewGuid().ToString();
        var entry = new ProjectOrchestrationAuditEntry
        {
            ProjectId = Guid.NewGuid(),
            CanonicalRepositoryAddress = "github.com/example/repo",
            ToolName = "list_work_items",
            Outcome = "Success",
            BatchId = batchId,
            CorrelationId = correlationId,
            TimestampUtc = DateTimeOffset.UtcNow,
        };

        var item = OrchestrationAuditDisplayItem.FromDomain(entry);

        item.ToolLabel.Should().NotContain(batchId.ToString(), "die vollständige Batch-GUID belastet die Kopfzeile nicht");
        item.TechnicalLabel.Should().NotContain(batchId.ToString(), "die Batch-GUID wird nirgends vollständig ausgeschrieben");
        item.TechnicalLabel.Should().NotContain(correlationId, "die Vorgangskennung wird nirgends vollständig ausgeschrieben");
        item.TechnicalLabel.Should().Contain("Batch " + batchId.ToString()[..8], "die Batch-Kennung bleibt gekürzt nachvollziehbar");
        item.TechnicalLabel.Should().Contain("Vorgang " + correlationId[..8], "die Vorgangskennung bleibt gekürzt nachvollziehbar");
    }

    /// <summary>Lebenszyklus-Auditeinträge der Session werden in der produktiven Datenform
    /// gebildet: Das Werkzeug ist die Orchestrierungs-Session selbst, der Lebenszykluswert steht
    /// im Ergebnisfeld. Beide Achsen erhalten deutsche Fachbegriffe statt interner
    /// snake-case-Protokollkennungen.</summary>
    [Fact]
    public void ProjectDetail_AuditFormatting_UsesGermanLifecycleLabels()
    {
        var entry = new ProjectOrchestrationAuditEntry
        {
            ProjectId = Guid.NewGuid(),
            CanonicalRepositoryAddress = "github.com/example/repo",
            ToolName = "orchestration_session",
            Outcome = "session-terminated-plugin-switch",
            CorrelationId = "corr-2",
            TimestampUtc = DateTimeOffset.UtcNow,
        };

        var item = OrchestrationAuditDisplayItem.FromDomain(entry);

        item.ToolLabel.Should().Be("Orchestrierungs-Session");
        item.OutcomeLabel.Should().Be("Session für Pluginwechsel beendet");
        item.ToolLabel.Should().NotContain("orchestration_session");
        item.OutcomeLabel.Should().NotContain("session-terminated-plugin-switch");
    }

    /// <summary>Zusammengesetzte Lebenszyklus-Ergebnisse der produktiven Form
    /// „schlüssel:detail" (z. B. ein Sessionfehler mit der Ausnahmeart als technischem Detail)
    /// zeigen den deutschen Fachbegriff des Schlüssels und behalten das Detail als
    /// nachvollziehbaren Anhang, statt den Rohwert unübersetzt stehen zu lassen.</summary>
    [Fact]
    public void ProjectDetail_AuditFormatting_TranslatesCompositeLifecycleOutcome()
    {
        var entry = new ProjectOrchestrationAuditEntry
        {
            ProjectId = Guid.NewGuid(),
            CanonicalRepositoryAddress = "github.com/example/repo",
            ToolName = "orchestration_session",
            Outcome = "session-error:InvalidOperationException",
            CorrelationId = "corr-3",
            TimestampUtc = DateTimeOffset.UtcNow,
        };

        var item = OrchestrationAuditDisplayItem.FromDomain(entry);

        item.ToolLabel.Should().Be("Orchestrierungs-Session");
        item.OutcomeLabel.Should().Be("Sessionfehler aufgetreten — InvalidOperationException");
        item.OutcomeLabel.Should().NotContain("session-error");
    }

    /// <summary>Die Batch-Kennung des Session-Verlaufs steht wie in der Audit-Einsicht
    /// abgesetzt und gekürzt in einer eigenen Detailzeile statt voll ausgeschrieben in der
    /// Primärzeile; beide Ansichten zeigen dasselbe Präfix, sodass die visuelle Korrelation
    /// erhalten bleibt.</summary>
    [Fact]
    public void ProjectDetail_TranscriptFormatting_ShowsBatchIdShortenedInDetailLine()
    {
        var batchId = Guid.NewGuid();
        var entry = new ProjectOrchestrationTranscriptEntry
        {
            ProjectId = Guid.NewGuid(),
            EntryType = "event-batch",
            Text = "Zwei Ereignisse zugestellt.",
            BatchId = batchId,
            TimestampUtc = DateTimeOffset.UtcNow,
        };

        var items = OrchestrationTranscriptDisplayItem.BuildList([entry]);
        var item = items.OfType<OrchestrationTranscriptEntryItem>().Single();

        item.TechnicalLabel.Should().NotContain(batchId.ToString(), "die Batch-GUID wird nirgends vollständig ausgeschrieben");
        item.TechnicalLabel.Should().Contain(batchId.ToString()[..8], "die gekürzte Kennung bleibt zur Korrelation mit der Audit-Einsicht nachvollziehbar");
        item.EntryKind.Should().Be("event-batch");
        item.TypeLabel.Should().Be("Ereignisbatch");
    }

    /// <summary>Einträge ohne Batch-Bezug erzeugen keine technische Detailzeile.</summary>
    [Fact]
    public void ProjectDetail_TranscriptFormatting_WithoutBatchOmitsTechnicalDetailLine()
    {
        var entry = new ProjectOrchestrationTranscriptEntry
        {
            ProjectId = Guid.NewGuid(),
            EntryType = "agent",
            Text = "Antworttext",
            BatchId = null,
            TimestampUtc = DateTimeOffset.UtcNow,
        };

        var items = OrchestrationTranscriptDisplayItem.BuildList([entry]);
        var item = items.OfType<OrchestrationTranscriptEntryItem>().Single();

        item.TechnicalLabel.Should().BeEmpty();
        item.Text.Should().Be("Antworttext");
        item.EntryKind.Should().Be("agent");
        item.IsError.Should().BeFalse();
        items.OfType<OrchestrationDateHeaderItem>().Should().ContainSingle("die Timeline beginnt mit einem Datumstrenner");
        items.OfType<OrchestrationSectionHeaderItem>().Should().ContainSingle("die Zeitabschnitte gliedern die Chronologie");
    }
}
