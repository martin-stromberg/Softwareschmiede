using Softwareschmiede.TestSupport;
using Softwareschmiede.Tests.Helpers;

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
        var activityRecorder = new FakeWorkItemActivityRecorder();
        await using var fixture = new ScmDispatchFixture(ai: ScmAiProfile.AcpDevin(onWritePrompt: prompt =>
        {
            if (prompt.Contains("challengePath", StringComparison.Ordinal))
                return ScmDispatchFixture.CompleteProbeAsync(prompt);
            eventPrompts.Add(prompt);
            return Task.CompletedTask;
        }), activityRecorder: activityRecorder);
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true);

        await fixture.DispatchAsync(eventId);

        // Erster Anlauf: Probe in der Session, Ereignis wartet ehrlich auf den Nachweis.
        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Contains("Antwortkanal", item.Reason);
        Assert.Empty(eventPrompts);
        Assert.Equal(0, activityRecorder.Count);
        // Auch nach abgeschlossener asynchroner Probe-Verarbeitung bleibt die technische
        // Kanalprobe ohne Aktivitätsaufzeichnung.
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(0, activityRecorder.Count);

        await fixture.DispatchAsync(eventId);

        item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        Assert.Single(eventPrompts);
        Assert.Equal(1, activityRecorder.Count);
        Assert.Equal(taskId, activityRecorder.RecordedWorkItemIds[0]);
        // Kein Terminal gestartet: Die Zustellung lief ausschließlich über die ACP-Session.
        Assert.Empty(fixture.Sessions);
    }

    /// <summary>Regression für die produktive Poll-Blockade: Mit echtem ACP-JSON-RPC-Stack muss der
    /// Dispatch nach dem technischen Prompt-Versand zurückkehren, obwohl der Agent seine
    /// session/prompt-Response für einen langen Turn noch offen hält.</summary>
    [Fact]
    public async Task Dispatch_AcpRealSessionTurnHeldOpen_ReturnsAfterPromptSubmission()
    {
        var eventPrompts = new List<string>();
        var profile = ScmAiProfile.RealAcpDevin(prompt =>
        {
            if (prompt.Contains("challengePath", StringComparison.Ordinal))
                return ScmDispatchFixture.CompleteProbeAsync(prompt);
            eventPrompts.Add(prompt);
            return Task.CompletedTask;
        })
        with
        { HoldAcpPromptOpen = prompt => !prompt.Contains("challengePath", StringComparison.Ordinal) };
        await using var fixture = new ScmDispatchFixture(ai: profile);
        await fixture.InitializeAsync();
        var (_, eventId) = await fixture.AddAsync(configured: true);

        await fixture.DispatchAsync(eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Wartend", item.Status);
        Assert.Empty(eventPrompts);

        await fixture.DispatchAsync(eventId)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        await ScmDispatchFixture.WaitForAsync(() => Task.FromResult(eventPrompts.Count == 1),
            "der gehaltene ACP-Agent muss den zugestellten Ereignis-Prompt erhalten");
        Assert.Empty(fixture.Sessions);
    }

    /// <summary>Recovery-Gegenstück zur entkoppelten Zustellung: Wird ein technisch übertragener
    /// ACP-Prompt erst danach protokollseitig abgelehnt, darf das Ereignis nicht dauerhaft in
    /// <c>Zugestellt</c> stehen bleiben. Sobald die korrelierte Session wieder bereit ist und die
    /// Annahme-Frist ohne <c>accepted.json</c> abgelaufen ist, muss der bestehende Abgleich den
    /// Versand als unklar ausweisen statt automatisch erneut zu senden.</summary>
    [Fact]
    public async Task Dispatch_AcpRealSessionPromptError_AfterAcceptanceTimeout_MarksProcessingUnclear()
    {
        var profile = ScmAiProfile.RealAcpDevin(prompt =>
        {
            if (prompt.Contains("challengePath", StringComparison.Ordinal))
                return ScmDispatchFixture.CompleteProbeAsync(prompt);
            return Task.CompletedTask;
        })
        with
        { HoldAcpPromptOpen = prompt => prompt.Contains("challengePath", StringComparison.Ordinal) };
        await using var fixture = new ScmDispatchFixture(ai: profile);
        await fixture.InitializeAsync();
        var (taskId, eventId) = await fixture.AddAsync(configured: true);

        await fixture.DispatchAsync(eventId);

        var agent = Assert.Single(fixture.AcpAgents);
        await ScmDispatchFixture.WaitForAsync(() => Task.FromResult(agent.LastPrompt?.Contains("challengePath", StringComparison.Ordinal) == true && agent.IsPromptHeld),
            "die gehaltene Kanalprobe muss zuerst beim ACP-Agenten angekommen sein");
        var adapter = fixture.Cli.GetScmPromptSession(taskId);
        Assert.NotNull(adapter);
        Assert.True(adapter.IsBusy);
        agent.CompletePrompt();
        await ScmDispatchFixture.WaitForAsync(() => Task.FromResult(!adapter.IsBusy),
            "die ACP-Session muss nach dem Ende der Kanalprobe wieder eingabebereit sein");

        agent.PromptErrorMessage = "Prompt wurde protokollseitig abgelehnt";
        await fixture.DispatchAsync(eventId);

        var item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);
        // Die Übergabe war bereits bestätigt: Der spätere protokollseitige Turn-Fehler entwertet
        // weder Zustellstatus noch die bereits aufgezeichnete fachliche Aktivität.
        await fixture.WaitForLastActivityAsync(taskId);
        await ScmDispatchFixture.WaitForAsync(() => Task.FromResult(!adapter.IsBusy),
            "die späte Fehlerresponse muss den ACP-Turn wieder als beendet nachführen");
        item = await fixture.EventAsync(eventId);
        Assert.Equal("Zugestellt", item.Status);

        Assert.IsType<TestTimeProvider>(fixture.Time).Advance(TimeSpan.FromMinutes(3));
        await fixture.DispatchAsync(eventId);

        item = await fixture.EventAsync(eventId);
        Assert.Equal("VerarbeitungUngeklärt", item.Status);
        Assert.Contains("Annahme fehlt", item.Reason);
        Assert.Contains("nicht mehr beschäftigt", item.Reason);
    }
}
