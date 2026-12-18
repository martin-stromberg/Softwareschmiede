using System.Collections.Concurrent;
using System.Reflection;
using FluentAssertions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Übergabesemantik des produktiven Orchestrierungs-Gateways: nur eine bestätigte
/// Transportübergabe gilt als zugestellt und darf fachliche Aktivität aufzeichnen.</summary>
public sealed class OrchestrationExecutionGatewayTests
{
    /// <summary>Die bestätigte Übergabe genügt für <c>delivered</c> und die einmalige
    /// Aktivitätsaufzeichnung — ein später noch offener oder fehlschlagender Turn ändert daran nichts.</summary>
    [Fact]
    public async Task SendPromptAsync_ConfirmedHandover_RecordsActivityWithoutWaitingForTurn()
    {
        using var aiExecution = TestAiExecutionServiceFactory.Create();
        var workItemId = Guid.NewGuid();
        var handover = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = CreateSession(new CliPromptSubmission(handover.Task, turn.Task));
        RegisterSession(aiExecution, workItemId, session.Object);
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var sut = CreateGateway(aiExecution, activityRecorder);

        var sendTask = sut.SendPromptAsync(workItemId, "Prompt", TestContext.Current.CancellationToken);

        sendTask.IsCompleted.Should().BeFalse("das Gateway wartet auf die Übergabebestätigung");
        handover.SetResult();
        (await sendTask).Should().BeTrue();
        turn.Task.IsCompleted.Should().BeFalse("delivered hängt nicht vom Turn-Ende ab");
        activityRecorder.RecordedWorkItemIds.Should().HaveCount(1);
        activityRecorder.RecordedWorkItemIds[0].Should().Be(workItemId);
    }

    /// <summary>Ein Turn-Fehler nach bereits bestätigter Übergabe bleibt eine erfolgreiche Zustellung.</summary>
    [Fact]
    public async Task SendPromptAsync_TurnFailureAfterConfirmedHandover_StillRecordsActivity()
    {
        using var aiExecution = TestAiExecutionServiceFactory.Create();
        var workItemId = Guid.NewGuid();
        var failedTurn = Task.FromException(new InvalidOperationException("Turn fehlgeschlagen"));
        var session = CreateSession(new CliPromptSubmission(Task.CompletedTask, failedTurn));
        RegisterSession(aiExecution, workItemId, session.Object);
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var sut = CreateGateway(aiExecution, activityRecorder);

        (await sut.SendPromptAsync(workItemId, "Prompt", TestContext.Current.CancellationToken)).Should().BeTrue();

        activityRecorder.RecordedWorkItemIds.Should().HaveCount(1);
        activityRecorder.RecordedWorkItemIds[0].Should().Be(workItemId);
        failedTurn.Exception.Should().NotBeNull("der Turn-Fehler ist bewusst Teil des Szenarios");
    }

    /// <summary>Eine asynchron fehlschlagende Übergabe ist keine Zustellung und zeichnet keine Aktivität auf.</summary>
    [Fact]
    public async Task SendPromptAsync_FailedHandover_ReturnsFalseWithoutActivity()
    {
        using var aiExecution = TestAiExecutionServiceFactory.Create();
        var workItemId = Guid.NewGuid();
        var failure = Task.FromException(new InvalidOperationException("Transportkanal gebrochen"));
        var session = CreateSession(new CliPromptSubmission(failure, failure));
        RegisterSession(aiExecution, workItemId, session.Object);
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var sut = CreateGateway(aiExecution, activityRecorder);

        (await sut.SendPromptAsync(workItemId, "Prompt", TestContext.Current.CancellationToken)).Should().BeFalse();

        activityRecorder.Count.Should().Be(0);
    }

    /// <summary>Die synchrone vertragsseitige Busy-Ablehnung eines in-flight Turns ist keine Zustellung
    /// und darf niemals Aktivität aufzeichnen.</summary>
    [Fact]
    public async Task SendPromptAsync_SynchronousBusyRejection_ReturnsFalseWithoutActivity()
    {
        using var aiExecution = TestAiExecutionServiceFactory.Create();
        var workItemId = Guid.NewGuid();
        var session = new Mock<ICliSession>();
        session.SetupGet(x => x.Process).Returns(System.Diagnostics.Process.GetCurrentProcess());
        session.Setup(x => x.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Throws(new InvalidOperationException("Die ACP-Session verarbeitet noch den vorherigen Prompt."));
        RegisterSession(aiExecution, workItemId, session.Object);
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var sut = CreateGateway(aiExecution, activityRecorder);

        (await sut.SendPromptAsync(workItemId, "Prompt", TestContext.Current.CancellationToken)).Should().BeFalse();

        activityRecorder.Count.Should().Be(0);
    }

    /// <summary>Ohne Session ist die Zustellung unbestätigt und aktivitätsfrei.</summary>
    [Fact]
    public async Task SendPromptAsync_WithoutSession_ReturnsFalseWithoutActivity()
    {
        using var aiExecution = TestAiExecutionServiceFactory.Create();
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var sut = CreateGateway(aiExecution, activityRecorder);

        (await sut.SendPromptAsync(Guid.NewGuid(), "Prompt", TestContext.Current.CancellationToken)).Should().BeFalse();

        activityRecorder.Count.Should().Be(0);
    }

    private static OrchestrationExecutionGateway CreateGateway(
        AiExecutionService aiExecution,
        FakeWorkItemActivityRecorder activityRecorder)
        // Start-/Stopp-/Planungsmitarbeiter werden im Prompt-Pfad nicht berührt; die Naht ist bewusst schmal.
        => new(null!, aiExecution, null!, activityRecorder);

    private static Mock<ICliSession> CreateSession(CliPromptSubmission submission)
    {
        var session = new Mock<ICliSession>();
        session.SetupGet(x => x.Process).Returns(System.Diagnostics.Process.GetCurrentProcess());
        session.Setup(x => x.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(submission);
        return session;
    }

    private static void RegisterSession(AiExecutionService aiExecution, Guid workItemId, ICliSession session)
    {
        var handle = new CliProcessHandle(workItemId, System.Diagnostics.Process.GetCurrentProcess())
        {
            Session = session,
        };
        var handlesField = typeof(AiExecutionService).GetField("_handles", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var handles = (ConcurrentDictionary<Guid, CliProcessHandle>)handlesField.GetValue(aiExecution)!;
        handles[workItemId] = handle;
    }
}
