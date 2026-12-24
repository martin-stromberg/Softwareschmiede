using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Acp;

/// <summary>Tests des zweiphasigen Prompt-Versandvertrags: Die Übergabe (<see cref="Softwareschmiede.Infrastructure.CliPromptSubmission.Handover"/>)
/// wird bereits mit dem Transport-Schreibvorgang bestätigt — lange vor dem Turn-Ende — und ein zweiter
/// Prompt wird bei einem in-flight Turn atomar vor dem ersten Transportbyte abgelehnt.</summary>
public sealed class AcpSessionTests_PromptSubmission
{
    /// <summary>Die Übergabe ist bestätigt, sobald der session/prompt-Frame transportiert ist — der Turn
    /// läuft zu diesem Zeitpunkt noch (kein Turn-Ende nötig); der in-flight-Zustand endet erst mit der
    /// korrelierten Response.</summary>
    [Fact]
    public async Task SendPrompt_HandoverCompletesBeforeTurnEnd()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        var submission = session.SendPromptAsync("Langsamer Turn", TestContext.Current.CancellationToken);

        await submission.Handover.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        submission.TurnCompletion.IsCompleted.Should().BeFalse("die Übergabe darf nicht erst am Turn-Ende bestätigt werden");
        session.IsTurnInFlight.Should().BeTrue("der Turn ist transportiert, aber noch nicht abgeschlossen");
        await WaitForConditionAsync(() => agent.LastPrompt == "Langsamer Turn" && agent.IsPromptHeld);

        agent.CompletePrompt();
        await submission.TurnCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        session.IsTurnInFlight.Should().BeFalse("mit dem Turn-Ende endet auch der in-flight-Zustand");
    }

    /// <summary>Ein zweiter Prompt bei in-flight Turn wird synchron und atomar abgelehnt — vor dem ersten
    /// Transportbyte (der Agent sieht keinen zweiten session/prompt), vor dem lokalen Echo und ohne den
    /// in-flight-Zustand zu verändern. Nach dem Turn-Ende ist ein erneuter Prompt wieder zulässig.</summary>
    [Fact]
    public async Task SendPrompt_WhileTurnInFlight_RejectedBeforeTransport()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        var first = session.SendPromptAsync("Erster Prompt", TestContext.Current.CancellationToken);
        await first.Handover.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var echoCountBefore = session.EventLog.Count(e => e.Kind == AcpSessionEventKind.UserMessage);

        var act = () => session.SendPromptAsync("Zweiter Prompt", TestContext.Current.CancellationToken);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*vorherigen Prompt*", "die Busy-Ablehnung muss eine frühe, verständliche Rückmeldung sein");
        await WaitForConditionAsync(() => agent.LastPrompt == "Erster Prompt" && agent.IsPromptHeld);
        agent.LastPrompt.Should().Be("Erster Prompt", "die Ablehnung muss vor dem ersten Transportbyte erfolgen — kein zweiter session/prompt-Frame");
        session.EventLog.Count(e => e.Kind == AcpSessionEventKind.UserMessage).Should().Be(echoCountBefore, "die Ablehnung erfolgt vor dem lokalen Echo");
        session.IsTurnInFlight.Should().BeTrue("die Ablehnung darf den laufenden Turn-Zustand nicht verändern");

        // Nach dem Turn-Ende ist der nächste Prompt wieder zulässig.
        agent.CompletePrompt();
        await first.TurnCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        var second = session.SendPromptAsync("Zweiter Prompt", TestContext.Current.CancellationToken);
        await second.Handover.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await WaitForConditionAsync(() => agent.LastPrompt == "Zweiter Prompt" && agent.IsPromptHeld);

        agent.CompletePrompt();
        await second.TurnCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    /// <summary>Ein Abbruch des Aufrufer-Tokens nach bestätigter Übergabe beendet weder den Turn noch
    /// den in-flight-Zustand: Der Request ist beim Agenten bereits wirksam, und der Turn-Abschluss
    /// richtet sich ausschließlich nach der korrelierten Response.</summary>
    [Fact]
    public async Task SendPrompt_CallerCancellationAfterHandover_TurnContinues()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var submission = session.SendPromptAsync("Trotz Abbruch wirksam", cts.Token);
        await submission.Handover.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await WaitForConditionAsync(() => agent.LastPrompt == "Trotz Abbruch wirksam" && agent.IsPromptHeld);

        await cts.CancelAsync();

        session.IsTurnInFlight.Should().BeTrue("der Abbruch des Aufrufers darf den wirksamen Turn nicht beenden");
        submission.TurnCompletion.IsCompleted.Should().BeFalse("der Turn läuft unabhängig vom Aufrufer-Token weiter");

        agent.CompletePrompt();
        await submission.TurnCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        session.IsTurnInFlight.Should().BeFalse();
    }

    /// <summary>Die Zulassungsprüfung ist atomar: Auch zwei unmittelbar aufeinanderfolgende Versuche
    /// dürfen nicht beide transportiert werden — genau einer gewinnt die Zulassung, der andere wird
    /// abgelehnt.</summary>
    [Fact]
    public async Task SendPrompt_ConcurrentAttempts_ExactlyOneAdmitted()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        var results = await Task.WhenAll(
            Task.Run(() => TrySend(session, "Parallel A"), TestContext.Current.CancellationToken),
            Task.Run(() => TrySend(session, "Parallel B"), TestContext.Current.CancellationToken));

        results.Count(r => r.admitted).Should().Be(1, "die atomare Zulassungsprüfung darf nur einen Turn transportieren");
        results.Count(r => !r.admitted).Should().Be(1, "der zweite Versuch muss vor dem Transport abgelehnt werden");
        await WaitForConditionAsync(() => agent.IsPromptHeld);

        agent.CompletePrompt();
        var admitted = results.Single(r => r.admitted).submission!;
        await admitted.TurnCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    private static (bool admitted, Softwareschmiede.Infrastructure.CliPromptSubmission? submission) TrySend(AcpSession session, string prompt)
    {
        try
        {
            return (true, session.SendPromptAsync(prompt, CancellationToken.None));
        }
        catch (InvalidOperationException)
        {
            return (false, null);
        }
    }

    private static async Task WaitForConditionAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (condition())
                return;
            await Task.Delay(20);
        }
        condition().Should().BeTrue("die Bedingung muss innerhalb des Zeitbudgets eintreten");
    }

    private static AcpSession CreateSession(AcpJsonRpcConnection connection)
        => new(new Process(), connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);
}
