using FluentAssertions;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Plugin-Laufzeitdiagnose der Projektdetail-Anzeige: Datenvertrag aus Plugin-ID,
/// Anzeigename und Laufzeitzustand sowie die verständlichen bereit/aktiv/fehlerhaft-Texte.
/// Fehleranzeigen sind geheimnisfrei auf die erste Fehlerzeile begrenzt; ohne Plugin-Kontext
/// wird keine falsche Zuordnung vorgetäuscht.</summary>
public sealed class ProjectDetailOrchestrationPluginStatusTests
{
    private static ProjectOrchestrationInsight CreateInsight(
        string? activePluginId = null,
        string? activePluginDisplayName = null,
        string? boundSessionPluginId = null,
        OrchestrationPluginRuntimeState state = OrchestrationPluginRuntimeState.Inactive,
        string? persistedSessionId = null,
        string? lastError = null)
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
            null,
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

    /// <summary>Offene Fehler zeigen den fehlerhaft-Text mit geheimnisfreiem Fehlerauszug
    /// in einer einzigen Zeile.</summary>
    [Fact]
    public void ProjectDetail_OrchestrationPluginStatus_Faulted_ShowsSecretFreeErrorExcerpt()
    {
        var text = ProjectDetailViewModel.BuildPluginStatusText(CreateInsight(
            activePluginId: "devin-acp",
            activePluginDisplayName: "Devin ACP",
            state: OrchestrationPluginRuntimeState.Faulted,
            lastError: "Verbindung zum internen MCP-Server fehlgeschlagen\nweitere Diagnosezeile mit Details"));
        text.Should().StartWith("Plugin: Devin ACP — fehlerhaft: ");
        text.Should().Contain("Verbindung zum internen MCP-Server fehlgeschlagen");
        text.Should().NotContain("weitere Diagnosezeile", "nur die erste Fehlerzeile wird in der Statuszeile gezeigt");
        text.Should().NotContain("\n");
    }

    /// <summary>Ohne jeden Plugin-Kontext bleibt die Zeile leer statt eine falsche
    /// Plugin-Zuordnung vorzutäuschen.</summary>
    [Fact]
    public void ProjectDetail_OrchestrationPluginStatus_WithoutContext_StaysEmpty()
    {
        ProjectDetailViewModel.BuildPluginStatusText(CreateInsight()).Should().BeEmpty();
    }
}
