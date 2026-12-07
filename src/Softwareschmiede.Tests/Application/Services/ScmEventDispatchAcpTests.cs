using Softwareschmiede.TestSupport;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>SCM-Zustellung über das ACP-Profil (Issue #525): Prompts erreichen die gemockte
/// ACP-Session über denselben Orchestrierungspfad wie im Konsolen-Modus, und die Dateitool-Kanalprobe
/// bleibt als physikalische Vorbedingung erhalten — sie läuft ebenfalls als <c>session/prompt</c>
/// statt als Tasten-Simulation.</summary>
public sealed class ScmEventDispatchAcpTests
{
    /// <summary>Reguläre Zustellung im ACP-Modus über den vollständigen Orchestrierungspfad:
    /// Die Aufgabe startet eine ACP-Session statt eines Terminals, die Dateitool-Kanalprobe
    /// läuft als <c>session/prompt</c> durch dieselbe Session und bleibt eine ehrlich wartende
    /// Vorbedingung; nach ihrem Nachweis wird das SCM-Ereignis als Prompt zugestellt.</summary>
    [Fact]
    public async Task Dispatch_AcpProfile_ProbeGates_ThenDeliversPromptThroughAcpSession()
    {
        // Der Antwortkanal-Nachweis ist modusunabhängig Pflicht: Die Probe läuft hier ebenfalls
        // als session/prompt durch die ACP-Session und wird im selben Rutsch beantwortet.
        var eventPrompts = new List<string>();
        await using var fixture = new ScmDispatchFixture(ai: ScmAiProfile.AcpDevin(onWritePrompt: prompt =>
        {
            if (prompt.Contains("challengePath", StringComparison.Ordinal))
                return ScmDispatchFixture.CompleteProbeAsync(prompt);
            eventPrompts.Add(prompt);
            return Task.CompletedTask;
        }));
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);

        await fixture.DispatchAsync(eventId);

        // Erster Anlauf: Probe in der Session, Ereignis wartet ehrlich auf den Nachweis.
        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Contains("Antwortkanal", item.Reason);
        Assert.Empty(eventPrompts);

        await fixture.DispatchAsync(eventId);

        item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Single(eventPrompts);
        // Kein Terminal gestartet: Die Zustellung lief ausschließlich über die ACP-Session.
        Assert.Empty(fixture.Sessions);
    }
}
