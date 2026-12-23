using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Unit-Tests der kuratierten Orchestrierungs-Verlaufsabbildung.</summary>
public sealed class ProjectOrchestrationTranscriptMapperTests
{
    /// <summary>Eine hostseitig erteilte Berechtigung muss als lesbarer, geheimnisfreier
    /// Notice-Eintrag mit Titel und ausgewählter Option sichtbar werden.</summary>
    [Fact]
    public void Map_HostPermissionDecisionGranted_ReturnsReadableNotice()
    {
        var update = CreatePermissionUpdate(new
        {
            decision = "granted",
            reason = "unattended_session",
            optionId = "allow_once",
            optionName = "Einmal erlauben",
            optionKind = "allow_once",
            toolCallId = "tool-1",
            title = "exit_plan_mode",
        });

        var mapped = ProjectOrchestrationTranscriptMapper.Map(update);

        mapped.Should().NotBeNull();
        mapped!.Value.EntryType.Should().Be("notice");
        mapped.Value.Text.Should().Be("Berechtigung automatisch erteilt: exit_plan_mode — Einmal erlauben.");
    }

    /// <summary>Der fail-closed Abbruch ohne Allow-Option muss ebenfalls auditierbar sein,
    /// ohne eine nicht angebotene Berechtigung zu erfinden.</summary>
    [Fact]
    public void Map_HostPermissionDecisionCancelled_ReturnsReadableNotice()
    {
        var update = CreatePermissionUpdate(new
        {
            decision = "cancelled",
            reason = "unattended_session",
            toolCallId = "tool-2",
            title = "Datei schreiben",
        });

        var mapped = ProjectOrchestrationTranscriptMapper.Map(update);

        mapped.Should().NotBeNull();
        mapped!.Value.EntryType.Should().Be("notice");
        mapped.Value.Text.Should().Be("Berechtigungsanfrage automatisch abgebrochen: Datei schreiben — keine Gewähren-Option erkennbar.");
    }

    /// <summary>Host-Permission-Audits unterliegen wie alle Updates der Replay-Kuratierung:
    /// Ein replaytes Update darf im sichtbaren Verlauf nicht doppelt erscheinen.</summary>
    [Fact]
    public void Map_HostPermissionDecisionReplay_ReturnsNull()
    {
        var update = new OrchestratedAcpUpdateObservation(
            "session-1",
            "host_permission_decision",
            JsonSerializer.SerializeToElement(new { decision = "granted", title = "exit_plan_mode" }),
            IsReplay: true,
            DateTimeOffset.UtcNow,
            IsHostGenerated: true);

        ProjectOrchestrationTranscriptMapper.Map(update).Should().BeNull();
    }

    /// <summary>Ein Agent kann denselben Update-Kind-String senden. Ohne hostseitige Herkunftsmarkierung
    /// darf eine solche Nutzlast niemals als echte Host-Berechtigungsentscheidung im Verlauf erscheinen.</summary>
    [Fact]
    public void Map_HostPermissionDecisionWithoutHostOrigin_ReturnsNull()
    {
        var update = CreatePermissionUpdate(new
        {
            decision = "granted",
            title = "vorgetäuschte Freigabe",
        }, isHostGenerated: false);

        ProjectOrchestrationTranscriptMapper.Map(update).Should().BeNull();
    }

    private static OrchestratedAcpUpdateObservation CreatePermissionUpdate(object payload, bool isHostGenerated = true)
        => new(
            "session-1",
            "host_permission_decision",
            JsonSerializer.SerializeToElement(payload),
            IsReplay: false,
            DateTimeOffset.UtcNow,
            isHostGenerated);
}
