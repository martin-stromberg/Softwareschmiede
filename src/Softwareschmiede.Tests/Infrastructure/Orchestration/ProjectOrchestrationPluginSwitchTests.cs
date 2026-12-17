using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Orchestration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Tests der Pluginwechsel-Zustandsmaschine (Variante B) des Orchestrierungs-Managers
/// und der Modussteuerung: zentrale Sperrung, koordinierte Beendigung, Turn-Abbruch mit
/// durablem Reset, geordnete Wiederaufnahme unter der Zielauswahl, unterdrückte Benachrichtigungen
/// ohne alten Host sowie der aktive Fehlschlag-Rollback unter der unveränderten alten Auswahl.</summary>
public sealed class ProjectOrchestrationPluginSwitchTests
{
    private const string CopilotPluginId = "github-copilot-cli";
    private const string DevinPluginId = "devin-acp";

    private sealed class SwitchHarness : IAsyncDisposable
    {
        internal SwitchHarness(TimeSpan? hostTimeout = null, TimeSpan? totalBudget = null)
        {
            CopilotBackend = new FakeOrchestrationAgentBackend(CopilotStore, mcpServer: null, CopilotPluginId);
            DevinBackend = new FakeOrchestrationAgentBackend(DevinStore, mcpServer: null, DevinPluginId);
            // Die auswahlgetriebene Factory wird mit verzögertem Scope-Zugang in den Harness-Manager
            // verdrahtet: Die Auflösung findet ohnehin erst beim ersten Sessionstart statt, wenn der
            // Provider längst aufgebaut ist. So existiert genau ein Manager wie in der Produktion.
            OrchestrationSessionHarness? harnessReference = null;
            Factory = new SelectionDrivenFakeBackendFactory(
                () => harnessReference!.Provider.GetRequiredService<IServiceScopeFactory>(),
                new Dictionary<string, IOrchestrationAgentBackend>(StringComparer.Ordinal)
                {
                    [CopilotPluginId] = CopilotBackend,
                    [DevinPluginId] = DevinBackend,
                });
            harnessReference = new OrchestrationSessionHarness(hostTimeout, totalBudget, Factory);
            Harness = harnessReference;
        }

        internal OrchestrationSessionHarness Harness { get; }
        internal ProjectOrchestrationSessionManager Manager => Harness.Manager;
        internal FakeOrchestrationAgentBackend CopilotBackend { get; }
        internal FakeOrchestrationAgentBackend DevinBackend { get; }
        internal FakeOrchestrationAgentBackend.PersistedStore CopilotStore { get; } = new();
        internal FakeOrchestrationAgentBackend.PersistedStore DevinStore { get; } = new();
        internal SelectionDrivenFakeBackendFactory Factory { get; }

        public async ValueTask DisposeAsync()
        {
            await Harness.DisposeAsync();
        }
    }

    /// <summary>Erfolgreicher Wechsel: Die Beendigung entfernt alle Alt-Hosts, neue Benachrichtigungen
    /// werden unterdrückt statt Parallelität zu erzeugen, und nach dem atomaren Commit entsteht genau
    /// ein Host unter dem Ziel-Plugin, der den durablem Stand inklusive Recovery-Hinweis verarbeitet.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_CommitRebuildsUnderTargetPluginWithoutParallelism()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        await harness.Harness.IngestEventAsync("switch-commit-1");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Count >= 2,
            "Copilot-Session verarbeitet das erste Ereignis");

        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);

        begin.Success.Should().BeTrue("die prozesslose Fake-Beendigung ist kontrolliert möglich");
        harness.Manager.ActiveHostCount.Should().Be(0, "alle Alt-Hosts wurden aus der Tabelle entfernt");
        harness.Manager.SwitchState.Should().NotBe(OrchestrationPluginSwitchState.Stable, "der Übergang ist erst nach dem Commit abgeschlossen");
        harness.Manager.GetTerminatedSwitchProjects().Should().Contain(x => x.ProjectId == projectId && x.Outcome == "controlled");
        (await harness.Harness.GetPersistedSessionIdAsync()).Should().NotBeNull(
            "die Session-Bindung bleibt beim Pluginwechsel bewusst erhalten — sie steuert Load bzw. Neuaufbau der Wiederaufnahme");

        // Neue durable Arbeit während des Übergangs: unterdrückt, nicht angestoßen.
        await harness.Harness.IngestEventAsync("switch-commit-2");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        harness.Manager.GetSuppressedIngestProjectIds().Should().Contain(projectId);
        harness.Manager.ActiveHostCount.Should().Be(0, "während des Übergangs entsteht kein neuer Host");

        var copilotPromptsBeforeCommit = harness.CopilotBackend.Prompts.Count;
        await harness.Harness.SetPluginSelectionAsync(DevinPluginId);
        await harness.Manager.CommitPluginSwitchAsync(TestContext.Current.CancellationToken);

        harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable);
        harness.Manager.GetSuppressedIngestProjectIds().Should().BeEmpty("die Merkliste wurde beim Wiederanstoß geleert");
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.DevinBackend.Prompts.Count >= 2,
            "Devin-Session verarbeitet Initialprompt und wiederangestoßene Ereignisse");
        harness.Manager.ActiveHostCount.Should().Be(1, "genau ein Host — keine Parallelität");
        harness.CopilotBackend.Prompts.Count.Should().Be(copilotPromptsBeforeCommit,
            "das alte Plugin erhält nach dem Wechsel keinen einzigen weiteren Prompt");
        harness.DevinBackend.Prompts.Select(x => x.Prompt).Should().Contain(p => p.Contains("Kontrollierter Neuaufbau", StringComparison.Ordinal),
            "die pluginfremde Copilot-Bindung erzwingt den kontrollierten Neuaufbau unter Devin — niemals ein pluginfremdes session/load");
        await OrchestrationSessionHarness.WaitForAsync(async () =>
        {
            var state = await harness.Harness.GetProcessingStateAsync();
            return state.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) >= 2;
        }, "beide Ereignisse werden unter dem Ziel-Plugin abgeschlossen");
    }

    /// <summary>Test 102: Durable Ereignisse und Zwischenprompts eines Projekts ohne alten Host
    /// gehen während des Übergangs in die Merkliste und werden nach dem Commit ohne App-Neustart
    /// und ohne neues Ereignis verarbeitet; der Rescan bildet das Sicherheitsnetz.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_SuppressedIngestWithoutHost_ResumedAfterCommit()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;

        // Das Projekt besitzt absichtlich keinen alten Host: Die Beendigungsphase erfasst es nicht.
        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        begin.Success.Should().BeTrue();
        harness.Manager.GetTerminatedSwitchProjects().Should().BeEmpty("kein Host war vorhanden");
        harness.Manager.SwitchState.Should().NotBe(OrchestrationPluginSwitchState.Stable);

        await harness.Harness.IngestEventAsync("suppressed-event");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await harness.Harness.IngestUserPromptAsync("suppressed-zwischenprompt");
        harness.Manager.GetSuppressedIngestProjectIds().Should().Contain(projectId);
        harness.Manager.ActiveHostCount.Should().Be(0);

        await harness.Harness.SetPluginSelectionAsync(DevinPluginId);
        await harness.Manager.CommitPluginSwitchAsync(TestContext.Current.CancellationToken);

        harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.DevinBackend.Prompts.Count >= 3,
            "Initialprompt, unterdrücktes Ereignis und Zwischenprompt werden ohne neuen Auslöser verarbeitet");
        harness.DevinBackend.Prompts.Select(x => x.Prompt).Should().Contain(p => p.Contains("suppressed-zwischenprompt", StringComparison.Ordinal));
        await OrchestrationSessionHarness.WaitForAsync(async () =>
        {
            var state = await harness.Harness.GetProcessingStateAsync();
            return state.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) >= 1;
        }, "das unterdrückte durable Ereignis wird nach dem Commit abgeschlossen");
    }

    /// <summary>Test 102 (Fehlschlag-Fall): Unterdrückte durable Arbeit eines Projekts ohne alten
    /// Host wird nach dem fehlgeschlagenen Wechsel über denselben zweistufigen Wiederanstoß unter der
    /// unveränderten alten Auswahl verarbeitet — inklusive des Rescan-Sicherheitsnetzes für ein
    /// Ereignis, dessen Benachrichtigung den Manager nie erreicht hat.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_SuppressedIngestWithoutHost_ResumedUnderOldSelectionAfterFailure()
    {
        await using var harness = new SwitchHarness(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30));
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectA = harness.Harness.ProjectId;
        var projectB = await harness.Harness.AddProjectAsync("suppressed-failure-b");
        var releaseB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Nur Projekt B besitzt einen Host; sein hängender Agent verursacht den Terminierungsfehler.
        // Projekt A bleibt absichtlich ohne Host, damit seine Arbeit ausschließlich über die
        // Merkliste und den Rescan wieder angestoßen werden kann.
        harness.CopilotBackend.PromptHandler = async context =>
        {
            if (context.Launch.ProjectId == projectB)
                await releaseB.Task;
        };
        await harness.Harness.IngestEventAsync("suppressed-failure-b-seed", projectId: projectB);
        await harness.Manager.NotifyEventIngestedAsync(projectB, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Count >= 1,
            "Projekt B besitzt eine aktive Copilot-Session im hängenden Turn (der Initialprompt blockiert bereits)");

        var beginTask = harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.SwitchState != OrchestrationPluginSwitchState.Stable,
            "der Übergang hat begonnen");

        // Durable Arbeit für das hostlose Projekt A während des Übergangs: ein benachrichtigtes
        // Ereignis samt Zwischenprompt (Merklistenpfad) sowie ein Ereignis, dessen Benachrichtigung
        // den Manager nie erreicht — nur der pending-Rescan als Sicherheitsnetz kann es finden.
        await harness.Harness.IngestEventAsync("suppressed-failure-event");
        await harness.Manager.NotifyEventIngestedAsync(projectA, TestContext.Current.CancellationToken);
        await harness.Harness.IngestUserPromptAsync("suppressed-failure-zwischenprompt");
        await harness.Harness.IngestEventAsync("suppressed-failure-unnotified");
        harness.Manager.GetSuppressedIngestProjectIds().Should().Contain(projectA);
        harness.Manager.GetRuntimeSnapshot(projectA).Should().BeNull("für das hostlose Projekt A entsteht während des Übergangs kein neuer Host");

        var begin = await beginTask;
        try
        {
            begin.Success.Should().BeFalse("Projekt B kann nicht nachweisbar beendet werden");
            (await harness.Harness.GetPluginSelectionAsync()).Should().Be(CopilotPluginId, "die alte Auswahl bleibt unverändert wirksam");
            harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable, "der aktive Rollback ist bereits abgeschlossen");
            harness.DevinBackend.Launches.Should().BeEmpty("unter der alten Auswahl entsteht niemals ein Ziel-Plugin-Prozess");

            await OrchestrationSessionHarness.WaitForAsync(
                () => harness.CopilotBackend.Prompts.Any(x => x.Prompt.Contains("suppressed-failure-event", StringComparison.Ordinal))
                    && harness.CopilotBackend.Prompts.Any(x => x.Prompt.Contains("suppressed-failure-zwischenprompt", StringComparison.Ordinal))
                    && harness.CopilotBackend.Prompts.Any(x => x.Prompt.Contains("suppressed-failure-unnotified", StringComparison.Ordinal)),
                "Merkliste und Rescan-Sicherheitsnetz stoßen die unterdrückte Arbeit unter der alten Auswahl ohne neues Ereignis an");
            await OrchestrationSessionHarness.WaitForAsync(async () =>
            {
                var state = await harness.Harness.GetProcessingStateAsync();
                return state.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) >= 2;
            }, "die unterdrückten durable Ereignisse von Projekt A werden unter der alten Auswahl quittiert");
        }
        finally
        {
            releaseB.TrySetResult();
        }
    }

    /// <summary>Test 108: Schlägt die Beendigung eines Hosts fehl, bleibt die Auswahl unverändert
    /// und der aktive Rollback stößt das bereits kontrolliert beendete Projekt unter der alten
    /// Plugin-Auswahl ohne App-Neustart und ohne neues Ereignis wieder an — in-flight Arbeit trägt
    /// den Unsicherheitsvermerk und wird erneut zugestellt statt verloren zu gehen.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_RollbackResumesTerminatedOldHost()
    {
        await using var harness = new SwitchHarness(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30));
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectA = harness.Harness.ProjectId;
        var projectB = await harness.Harness.AddProjectAsync("rollback-b");
        var releaseB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Projekt A beendet seinen Turn ehrlich bei Turn-Abbruch; Projekt B simuliert einen
        // hängenden Agenten, dessen Turn auch die Abbruchanforderung ignoriert — der einzige
        // Ausweg ist das Budget mit erzwungener Beendigung, die ebenfalls nicht nachweisbar endet.
        // Der ehrliche Block von Projekt A wirkt nur bei der Erstzustellung: Die wiederangestoßene
        // Zustellung mit Wiederherstellungs-Hinweis muss anschließend zu Ende verarbeitet werden.
        var inflightBlockUsed = 0;
        harness.CopilotBackend.PromptHandler = async context =>
        {
            if (context.Launch.ProjectId == projectB)
            {
                await releaseB.Task;
                return;
            }

            if (context.Prompt.Contains("rollback-a-inflight", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref inflightBlockUsed, 1, 0) == 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(60), context.CancellationToken);
            }
        };

        await harness.Harness.IngestEventAsync("rollback-a-seed");
        await harness.Manager.NotifyEventIngestedAsync(projectA, TestContext.Current.CancellationToken);
        await harness.Harness.IngestEventAsync("rollback-b-seed", projectId: projectB);
        await harness.Manager.NotifyEventIngestedAsync(projectB, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Count >= 3,
            "beide Projekte besitzen aktive Copilot-Sessions (B bleibt im hängenden Initialprompt)");
        (await harness.Harness.GetPersistedSessionIdAsync()).Should().NotBeNull();

        // In-flight-Arbeit in Projekt A: der Turn läuft, wenn der Wechsel beginnt.
        await harness.Harness.IngestEventAsync("rollback-a-inflight");
        await harness.Manager.NotifyEventIngestedAsync(projectA, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Any(x => x.Prompt.Contains("rollback-a-inflight", StringComparison.Ordinal)),
            "der in-flight Turn von Projekt A hat begonnen");

        var copilotSessionCountBefore = harness.CopilotBackend.NewSessionCount + harness.CopilotBackend.LoadSessionCount;
        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        try
        {
            begin.Success.Should().BeFalse("Projekt B kann nicht nachweisbar beendet werden");
            begin.FailureReasons.Should().NotBeEmpty();
            harness.Manager.GetTerminatedSwitchProjects().Should().Contain(x => x.ProjectId == projectA && x.Outcome == "controlled",
                "Projekt A wurde kontrolliert beendet und ist in der Abschlussliste");
            harness.Manager.GetTerminatedSwitchProjects().Should().Contain(x => x.ProjectId == projectB && x.Outcome == "timeout-unresolved",
                "Projekt B verursacht den Fehlschlag und ist ebenfalls in der Abschlussliste");

            // Der Rollback hat Projekt A unter der unveränderten alten Auswahl wieder angestoßen:
            // dasselbe Copilot-Backend, kein Devin-Start, keine Parallelität.
            harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable);
            harness.DevinBackend.Launches.Should().BeEmpty("unter der alten Auswahl entsteht niemals ein Ziel-Plugin-Prozess");
            (await harness.Harness.GetPluginSelectionAsync()).Should().Be(CopilotPluginId, "die Auswahl wurde nie geändert");
            harness.Manager.GetRuntimeSnapshot(projectA).Should().NotBeNull(
                "Projekt A besitzt nach dem Rollback wieder genau seinen einen Host unter der alten Auswahl");
            harness.Manager.GetRuntimeSnapshot(projectB).Should().NotBeNull(
                "keine Parallelität: die projektbezogene Host-Tabelle hält je Projekt höchstens einen Host — die wieder angestoßenen Projekte laufen unter derselben alten Auswahl, niemals plugin-übergreifend");

            await OrchestrationSessionHarness.WaitForAsync(
                () => harness.CopilotBackend.Prompts.Any(x => x.Prompt.Contains("rollback-a-inflight", StringComparison.Ordinal)
                    && x.Prompt.Contains("Wiederherstellung", StringComparison.Ordinal)),
                "Projekt A wird unter der alten Auswahl mit Wiederherstellungs-Hinweis erneut zugestellt");
            (harness.CopilotBackend.NewSessionCount + harness.CopilotBackend.LoadSessionCount).Should().BeGreaterThan(copilotSessionCountBefore,
                "Projekt A erhält einen neuen Host unter der alten Auswahl (Load oder kontrollierter Neuaufbau)");
            await OrchestrationSessionHarness.WaitForAsync(async () =>
            {
                var state = await harness.Harness.GetProcessingStateAsync();
                return state.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) >= 2;
            }, "die wiederangestoßenen Ereignisse von Projekt A werden abgeschlossen");
        }
        finally
        {
            releaseB.TrySetResult();
        }
    }

    /// <summary>Test 86 (Service-Ebene): ChangeModeAsync ordnet Gate vor Terminierung vor dem
    /// atomaren Schreiben vor der Wiederaufnahme; erst nach vollständiger Beendigung steht die
    /// Zielauswahl persistent, und der Übergang erzeugt keine Parallelität.</summary>
    [Fact]
    public async Task ChangeModeAsync_PluginSwitch_WritesSelectionOnlyAfterTerminationAndResumes()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        // In-flight-Arbeit zum Wechselzeitpunkt: Der Turn wird ehrlich abgebrochen, mit
        // Unsicherheitsvermerk zurückgestellt und nach dem Commit unter der Zielauswahl
        // wieder angestoßen — erst so entsteht die verbindliche Wiederaufnahme.
        harness.CopilotBackend.PromptHandler = async context =>
        {
            if (context.Prompt.Contains("service-switch-seed", StringComparison.Ordinal))
            {
                await Task.Delay(TimeSpan.FromSeconds(60), context.CancellationToken);
            }
        };
        await harness.Harness.IngestEventAsync("service-switch-seed");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Any(x => x.Prompt.Contains("service-switch-seed", StringComparison.Ordinal)),
            "die Copilot-Ausgangssession verarbeitet den in-flight Turn");

        using var scope = harness.Harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext>();
        var admin = new Mock<IGitHubAppAdminService>();
        admin.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>.Ok(new GitHubAppAdminConnectionsStatus(1, 1, 0, true,
            [
                new GitHubAppAdminConnectionSummary(Guid.NewGuid(), "app", 12, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, true, true),
            ])));
        admin.Setup(x => x.GetMigrationDiagnosticsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>.Ok(new GitHubAppAdminMigrationDiagnostics(
            [
                new GitHubAppAdminConnectionMigrationDiagnostics(
                    Guid.NewGuid(), "app", 12, true, "app", null, false,
                    [new GitHubAppAdminMigrationEventTypeState("issues", true, true, true, true, [])]),
            ], [])));
        var certification = new Mock<IOrchestrationPluginCertificationService>();
        certification.Setup(x => x.ValidateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrchestrationPluginCertificationResult(true, null));
        var sut = new ScmProcessingModeService(
            db,
            new AppSettingService(db, NullLogger<AppSettingService>.Instance),
            admin.Object,
            certification.Object,
            harness.Manager,
            TimeProvider.System,
            NullLogger<ScmProcessingModeService>.Instance,
            new ScmProcessingModeTransitionLock());

        // Während der Terminierungsphase muss die alte Auswahl noch wirksam sein: Die Reihenfolge
        // wird über den Beobachtungspunkt im Zustandsmodell belegt — nach erfolgreichem Aufruf
        // steht die Zielauswahl und die Wiederaufnahme ist bereits angestoßen.
        var result = await sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration, DevinPluginId, TestContext.Current.CancellationToken);

        result.Succeeded.Should().BeTrue();
        result.EffectiveMode.Should().Be(ScmProcessingMode.SmartOrchestration);
        (await harness.Harness.GetPluginSelectionAsync()).Should().Be(DevinPluginId, "die Zielauswahl wurde atomar nach der Beendigung geschrieben");
        harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.DevinBackend.Prompts.Count >= 1,
            "die Wiederaufnahme unter der Zielauswahl ist angestoßen");
        harness.Manager.ActiveHostCount.Should().Be(1, "keine Parallelität während und nach dem Übergang");
    }

    /// <summary>Das prozessweite Übergangsschloss serialisiert Moduswechsel: Ein zweiter Wechsel
    /// wartet nachweisbar, bis der erste die Sperre freigegeben hat.</summary>
    [Fact]
    public async Task ScmProcessingModeTransitionLock_SerializesTransitions()
    {
        var gate = new ScmProcessingModeTransitionLock();
        using var first = await gate.AcquireAsync(TestContext.Current.CancellationToken);
        var secondAcquired = false;
        var second = Task.Run(async () =>
        {
            using var guard = await gate.AcquireAsync(TestContext.Current.CancellationToken);
            secondAcquired = true;
        }, TestContext.Current.CancellationToken);

        await Task.Delay(300, TestContext.Current.CancellationToken);
        secondAcquired.Should().BeFalse("die zweite Akquisition wartet hinter der ersten Sperre");
        first.Dispose();
        await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        secondAcquired.Should().BeTrue();
    }
}
