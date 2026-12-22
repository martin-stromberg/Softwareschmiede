using System.Collections.Concurrent;
using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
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

    /// <summary>Ein deaktiviertes Aufgaben-Plugin wird nicht gestartet; die aktivierungsbewusste
    /// Fallbackkette wählt stattdessen den aktivierten Projekt-Default und übergibt genau diesen Prefix strict.</summary>
    [Fact]
    public async Task StartOrRestartAsync_DisabledTaskPlugin_UsesEnabledProjectDefault()
    {
        await using var db = TestDbContextFactory.Create();
        var ct = TestContext.Current.CancellationToken;
        var projectId = Guid.NewGuid();
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        var defaults = new PluginDefaultSettingsService(db, NullLogger<PluginDefaultSettingsService>.Instance);
        await defaults.SaveProjectDefaultPluginPrefixAsync(projectId, PluginType.DevelopmentAutomation, "Softwareschmiede.ProjectKi", ct);
        var taskPlugin = CreateAiPlugin("Task CLI", "Softwareschmiede.TaskKi");
        var projectPlugin = CreateAiPlugin("Project CLI", "Softwareschmiede.ProjectKi");
        var pluginManager = CreatePluginManager([taskPlugin, projectPlugin]);
        var activation = new PluginActivationService(settings, pluginManager.Object, NullLogger<PluginActivationService>.Instance);
        await activation.SetPluginEnabledAsync("Softwareschmiede.TaskKi", false, ct);
        var selection = new PluginSelectionService(pluginManager.Object, defaults, activation, NullLogger<PluginSelectionService>.Instance, settings);
        var starter = new FakeWorkItemStarter();
        var sut = new OrchestrationExecutionGateway(null!, null!, null!, selection, starter);
        var workItem = new WorkItem { Id = Guid.NewGuid(), ProjectId = projectId, Title = "t", AiPluginPrefix = "Softwareschmiede.TaskKi" };
        var repository = new GitRepository { Id = Guid.NewGuid(), ProjectId = projectId, RepositoryUrl = "https://example.invalid/repo" };

        await sut.StartOrRestartAsync(workItem, repository, ct);

        starter.Calls.Should().Be(1);
        starter.LastPluginPrefix.Should().Be("Softwareschmiede.ProjectKi");
    }

    /// <summary>Ohne installiertes und aktiviertes Plugin in der gesamten Kette wird fail-closed
    /// abgebrochen: kein Prozessstart und eine fachliche PLUGIN_CONFIGURATION-Diagnose.</summary>
    [Fact]
    public async Task StartOrRestartAsync_NoEnabledPlugin_ThrowsBeforeProcessStart()
    {
        await using var db = TestDbContextFactory.Create();
        var ct = TestContext.Current.CancellationToken;
        var settings = new AppSettingService(db, NullLogger<AppSettingService>.Instance);
        var defaults = new PluginDefaultSettingsService(db, NullLogger<PluginDefaultSettingsService>.Instance);
        var plugin = CreateAiPlugin("Disabled CLI", "Softwareschmiede.DisabledKi");
        var pluginManager = CreatePluginManager([plugin]);
        var activation = new PluginActivationService(settings, pluginManager.Object, NullLogger<PluginActivationService>.Instance);
        await activation.SetPluginEnabledAsync("Softwareschmiede.DisabledKi", false, ct);
        var selection = new PluginSelectionService(pluginManager.Object, defaults, activation, NullLogger<PluginSelectionService>.Instance, settings);
        var starter = new FakeWorkItemStarter();
        var sut = new OrchestrationExecutionGateway(null!, null!, null!, selection, starter);
        var projectId = Guid.NewGuid();
        var workItem = new WorkItem { Id = Guid.NewGuid(), ProjectId = projectId, Title = "t", AiPluginPrefix = "Softwareschmiede.DisabledKi" };
        var repository = new GitRepository { Id = Guid.NewGuid(), ProjectId = projectId, RepositoryUrl = "https://example.invalid/repo" };

        var act = () => sut.StartOrRestartAsync(workItem, repository, ct);

        var failure = await act.Should().ThrowAsync<PluginConfigurationException>();
        failure.Which.IgnoredPluginPrefixes.Should().Contain("Softwareschmiede.DisabledKi");
        starter.Calls.Should().Be(0, "fail-closed bedeutet: kein Prozess und kein beliebiges Ersatzplugin");
    }

    private sealed class FakeWorkItemStarter : IOrchestratedWorkItemStarter
    {
        public int Calls { get; private set; }
        public string? LastPluginPrefix { get; private set; }

        public Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, string aiPluginPrefix, CancellationToken ct)
        {
            Calls++;
            LastPluginPrefix = aiPluginPrefix;
            return Task.CompletedTask;
        }
    }

    private static Mock<IPluginManager> CreatePluginManager(IReadOnlyList<IAiPlugin> plugins)
    {
        var pluginManager = new Mock<IPluginManager>();
        pluginManager.Setup(x => x.GetDevelopmentAutomationPlugins()).Returns(plugins);
        pluginManager.Setup(x => x.GetDefaultDevelopmentAutomationPlugin()).Returns(plugins[0]);
        return pluginManager;
    }

    private static IAiPlugin CreateAiPlugin(string name, string prefix)
    {
        var plugin = new Mock<IAiPlugin>();
        plugin.SetupGet(p => p.PluginName).Returns(name);
        plugin.SetupGet(p => p.PluginPrefix).Returns(prefix);
        plugin.SetupGet(p => p.PluginType).Returns(PluginType.DevelopmentAutomation);
        plugin.Setup(p => p.GetSettingGroups()).Returns([]);
        return plugin.Object;
    }

    private static OrchestrationExecutionGateway CreateGateway(
        AiExecutionService aiExecution,
        FakeWorkItemActivityRecorder activityRecorder)
        // Start-/Stopp-/Planungsmitarbeiter werden im Prompt-Pfad nicht berührt; die Naht ist bewusst schmal.
        => new(null!, aiExecution, null!, null!, null!, activityRecorder);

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
