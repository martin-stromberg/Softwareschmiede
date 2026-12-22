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
        internal SwitchHarness(TimeSpan? hostTimeout = null, TimeSpan? totalBudget = null, TimeSpan? sessionDisposeTimeout = null)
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
            harnessReference = new OrchestrationSessionHarness(hostTimeout, totalBudget, Factory, sessionDisposeTimeout: sessionDisposeTimeout);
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
        await using var harness = new SwitchHarness(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(3));
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectA = harness.Harness.ProjectId;
        var projectB = await harness.Harness.AddProjectAsync("suppressed-failure-b");
        var releaseB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Nur Projekt B besitzt einen Host; seine nicht endende Session-Entsorgung verursacht den
        // Terminierungsfehler. Seit der verbindlichen Turn-Überwachung (Schritt 4) blockiert ein
        // hängender Turn die kontrollierte Beendigung nicht mehr — der verbleibende ehrliche
        // Nicht-Ende-Nachweis ist ein Teardown, dessen Prozessentsorgung nicht endet (z. B. ein
        // nicht reagierender Agentenprozess); genau diese Lage simuliert die Entsorgungsbarriere.
        // Projekt A bleibt absichtlich ohne Host, damit seine Arbeit ausschließlich über die
        // Merkliste und den Rescan wieder angestoßen werden kann.
        harness.CopilotBackend.DisposeCompletionBarriersByProjectId[projectB] = releaseB.Task;
        await harness.Harness.IngestEventAsync("suppressed-failure-b-seed", projectId: projectB);
        await harness.Manager.NotifyEventIngestedAsync(projectB, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Count >= 1,
            "Projekt B besitzt eine aktive Copilot-Session, deren spätere Entsorgung nicht endet");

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
        await using var harness = new SwitchHarness(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(3));
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectA = harness.Harness.ProjectId;
        var projectB = await harness.Harness.AddProjectAsync("rollback-b");
        var releaseB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Projekt A beendet seinen Turn ehrlich bei Turn-Abbruch; Projekt B simuliert einen
        // Agentenprozess, dessen Entsorgung nicht endet — seit der verbindlichen Turn-Überwachung
        // (Schritt 4) blockiert ein hängender Turn die Beendigung nicht mehr, der verbleibende
        // ehrliche Nicht-Ende-Nachweis ist der nicht endende Teardown. Die Beendigung über das
        // Budget mit erzwungener Entsorgung wird damit ebenfalls nicht nachweisbar.
        // Der ehrliche Block von Projekt A wirkt nur bei der Erstzustellung: Die wiederangestoßene
        // Zustellung mit Wiederherstellungs-Hinweis muss anschließend zu Ende verarbeitet werden.
        var inflightBlockUsed = 0;
        harness.CopilotBackend.DisposeCompletionBarriersByProjectId[projectB] = releaseB.Task;
        harness.CopilotBackend.PromptHandler = async context =>
        {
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
            harness.Manager.GetRuntimeSnapshot(projectB).Should().BeNull(
                "Projekt B wurde nicht nachweisbar beendet und darf im Rollback niemals erneut angestoßen werden — sonst entstünde genau die verbotene Parallelität mit seinem möglicherweise weiterlaufenden Alt-Host");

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

    /// <summary>Ein ausdrücklich unbewiesener Teardown ist kein kontrollierter Erfolg: Der
    /// Wechsel schlägt fail-closed fehl, das Projekt wird quarantäniert und auch eine spätere
    /// Ereignisbenachrichtigung erzeugt keinen parallelen Ersatz-Host.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_UnverifiedTeardown_IsFailClosedAndQuarantined()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        await harness.Harness.IngestEventAsync("unverified-seed");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Count >= 1,
            "die Copilot-Ausgangssession ist aktiv");

        harness.CopilotBackend.IsAgentProcessTreeTerminatedAfterDispose = false;
        harness.CopilotBackend.AgentProcessTerminationErrorAfterDispose = "Simulierter fehlender Prozessbaum-Endenachweis.";
        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);

        begin.Success.Should().BeFalse("ein Teardown ohne Prozessbaum-Endenachweis ist niemals controlled");
        harness.Manager.GetTerminatedSwitchProjects().Should().Contain(x => x.ProjectId == projectId && x.Outcome == "error:unverified-teardown");
        harness.Manager.GetQuarantinedProjects().Should().Contain(x => x.ProjectId == projectId && x.Outcome == "error:unverified-teardown");
        harness.Manager.ActiveHostCount.Should().Be(0, "der Alt-Host ist aus der aktiven Registry entfernt, aber projektbezogen gesperrt");

        await harness.Harness.IngestEventAsync("unverified-after-failure");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken);

        harness.Manager.ActiveHostCount.Should().Be(0, "ein unbewiesen beendeter Alt-Host darf niemals parallel ersetzt werden");
        harness.Manager.GetQuarantinedProjects().Should().Contain(x => x.ProjectId == projectId, "die Quarantäne bleibt ohne Endenachweis sichtbar bestehen");
        harness.DevinBackend.Launches.Should().BeEmpty("die fehlgeschlagene Zielauswahl startet keinen Prozess");
    }

    /// <summary>Ein zunächst unaufgelöster Timeout-Host bleibt quarantäniert und wird nicht
    /// parallel neu gestartet. Endet seine Schleife später nachweisbar, hebt der Reaper die
    /// Quarantäne kontrolliert auf und stößt durable pending Arbeit genau einmal wieder an.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_UnresolvedHost_IsNotRehostedUntilLateProvenEnd()
    {
        await using var harness = new SwitchHarness(TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(700), TimeSpan.FromMilliseconds(400));
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        var releasePrompt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Die nicht endende Session-Entsorgung ist seit der verbindlichen Turn-Überwachung
        // (Schritt 4) der verbleibende ehrliche Nich-Ende-Nachweis: Ein hängender Turn blockiert
        // die kontrollierte Beendigung nicht mehr, wohl aber ein Teardown, dessen
        // Prozessentsorgung nicht endet. Erst die späte Freigabe der Entsorgung macht das Ende
        // nachträglich nachweisbar — genau die Reaper-Lage dieses Tests.
        harness.CopilotBackend.DisposeCompletionBarriersByProjectId[projectId] = releasePrompt.Task;

        // Der Batch-Turn des Seed-Ereignisses bleibt kooperativ in-flight (einmalig), damit das
        // Ereignis zum Zeitpunkt des Wechsels nachweislich unquittiert ist und die durable
        // Rückstellung nach dem spät nachgewiesenen Ende etwas wieder anzustoßen hat. Der Block
        // honoriert den Turn-Abbruch ehrlich — er verzögert die Beendigung selbst nicht.
        var batchBlockUsed = 0;
        harness.CopilotBackend.PromptHandler = async context =>
        {
            if (context.Prompt.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref batchBlockUsed, 1, 0) == 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(60), context.CancellationToken);
            }
        };

        await harness.Harness.IngestEventAsync("late-end-pending");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Count >= 1,
            "der Alt-Host besitzt eine aktive Session, deren spätere Entsorgung nicht endet");

        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);

        begin.Success.Should().BeFalse();
        harness.Manager.GetTerminatedSwitchProjects().Should().Contain(x => x.ProjectId == projectId && x.Outcome == "timeout-unresolved");
        harness.Manager.GetQuarantinedProjects().Should().Contain(x => x.ProjectId == projectId);
        harness.Manager.GetRuntimeSnapshot(projectId).Should().BeNull("der unaufgelöste Alt-Host ist nicht Teil der aktiven Hostsicht");

        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        harness.Manager.ActiveHostCount.Should().Be(0, "auch eine neue Benachrichtigung darf keinen Parallelhost erzeugen");

        var promptsBeforeLateEnd = harness.CopilotBackend.Prompts.Count;
        releasePrompt.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.GetQuarantinedProjects().Count == 0,
            "der Reaper erkennt das spät nachgewiesene Ende und hebt die Quarantäne auf");
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Count > promptsBeforeLateEnd,
            "durable pending Arbeit wird erst nach dem nachgewiesenen Ende unter der alten Auswahl wieder angestoßen");
        harness.Manager.ActiveHostCount.Should().Be(1, "erst nach Ende-Nachweis entsteht kontrolliert genau ein neuer Host");
    }

    /// <summary>Session-Wiederherstellung während eines laufenden Pluginwechsels registriert
    /// keinen Host am Übergang vorbei. Die Projekt-ID geht stattdessen in die atomare Merkliste
    /// und wird nach dem Commit über die kontrollierte Wiederaufnahme gestartet.</summary>
    [Fact]
    public async Task SessionManager_RestoreSessionsDuringPluginSwitch_DoesNotBypassTransition()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        await harness.Harness.SetPersistedSessionIdAsync("restore-during-switch");

        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        begin.Success.Should().BeTrue();
        harness.Manager.SwitchState.Should().NotBe(OrchestrationPluginSwitchState.Stable);

        await harness.Manager.RestoreSessionsAsync(TestContext.Current.CancellationToken);

        harness.Manager.ActiveHostCount.Should().Be(0, "Restore erzeugt während des Wechsels keinen Host außerhalb der Übergangskontrolle");
        harness.Manager.GetSuppressedIngestProjectIds().Should().Contain(projectId, "die verschobene Wiederherstellung ist atomar vorgemerkt");

        await harness.Harness.SetPluginSelectionAsync(DevinPluginId);
        await harness.Manager.CommitPluginSwitchAsync(TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.DevinBackend.Prompts.Count >= 1,
            "die vorgemerkte Wiederherstellung wird nach dem Commit kontrolliert angestoßen");
        harness.Manager.ActiveHostCount.Should().Be(1);
    }

    /// <summary>Der kontrollierte Abschluss während eines laufenden Pluginwechsels erzeugt
    /// ebenfalls keinen Umgehungs-Host; der persistente Completing-Zustand bleibt führend.</summary>
    [Fact]
    public async Task SessionManager_ControlledCompletionDuringPluginSwitch_DoesNotBypassTransition()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        await harness.Harness.SetPersistedSessionIdAsync("completion-during-switch");

        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        begin.Success.Should().BeTrue();

        var marked = await harness.Manager.BeginControlledCompletionAsync(TestContext.Current.CancellationToken);

        marked.Should().Be(1);
        harness.Manager.ActiveHostCount.Should().Be(0, "der kontrollierte Abschluss registriert keinen neuen Host am Pluginwechsel vorbei");
        harness.Manager.GetSuppressedIngestProjectIds().Should().Contain(projectId, "der verschobene Abschluss ist in der Übergangs-Merkliste sichtbar");
    }

    /// <summary>Ein transienter Fehler des Commit-Rescans verklemmt weder die Zustandsmaschine
    /// noch lässt er durable pending Arbeit bis zum nächsten Zufallsereignis liegen: Der Manager
    /// stößt den Rescan kontrolliert erneut an und startet erst dann den Ziel-Host.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitchCommit_TransientRescanFailure_IsRetriedInBackground()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        var rescanInvocations = 0;
        harness.Manager.PendingWorkRescanFailureHook = (invocation, _) =>
        {
            rescanInvocations = invocation;
            return invocation == 1
                ? Task.FromException(new InvalidOperationException("Simulierter transienter Rescan-Fehler."))
                : Task.CompletedTask;
        };

        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        begin.Success.Should().BeTrue();
        await harness.Harness.IngestEventAsync("commit-rescan-transient");
        await harness.Harness.SetPluginSelectionAsync(DevinPluginId);

        await harness.Manager.CommitPluginSwitchAsync(TestContext.Current.CancellationToken);

        harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable, "der transiente Fehler verklemmt die Zustandsmaschine nicht");
        harness.Manager.ActiveHostCount.Should().Be(0, "der erste Rescan scheiterte, bevor ein Host entstand");
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.DevinBackend.Prompts.Count >= 1,
            "der begrenzte Hintergrund-Requeue stößt durable pending Arbeit ohne neues Ereignis erneut an");
        harness.Manager.ActiveHostCount.Should().Be(1, "der Recovery-Rescan startet genau einen Host");
        rescanInvocations.Should().BeGreaterThanOrEqualTo(2, "der erste Fehler wurde durch mindestens einen erneuten Rescan-Versuch überwunden");
    }

    /// <summary>Ein transienter Fehler, der nur einzelne Projekte des Commit-Rescans betrifft
    /// (z. B. SQLite-Lock-Kontention beim gleichzeitigen Host-Neustart), darf nicht verschluckt
    /// werden: Der Rescan signalisiert den Teilausfall aggregiert als Misserfolg, der begrenzte
    /// Recovery-Requeue läuft erneut und das Projekt erhält seinen Host ohne neues Ereignis.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitchCommit_TransientPerProjectFailure_IsRetriedInBackground()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        var resumeAttempts = 0;
        harness.Manager.ResumeProjectFailureHook = (id, _) =>
        {
            if (id != projectId)
                return Task.CompletedTask;
            var attempt = Interlocked.Increment(ref resumeAttempts);
            // Die ersten beiden Versuche (Merklisten-Wiederanstoß und erster Rescan desselben
            // Commit-Durchlaufs) scheitern transient; erst der Recovery-Requeue überwindet sie.
            return attempt <= 2
                ? Task.FromException(new InvalidOperationException("Simulierter transienter Einzelprojekt-Fehler."))
                : Task.CompletedTask;
        };

        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        begin.Success.Should().BeTrue();
        await harness.Harness.IngestEventAsync("commit-per-project-transient");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await harness.Harness.SetPluginSelectionAsync(DevinPluginId);

        await harness.Manager.CommitPluginSwitchAsync(TestContext.Current.CancellationToken);

        harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable, "der Einzelprojekt-Fehler verklemmt die Zustandsmaschine nicht");
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.DevinBackend.Prompts.Count >= 1,
            "der begrenzte Recovery-Requeue stößt das transient fehlgeschlagene Projekt ohne neues Ereignis erneut an");
        harness.Manager.ActiveHostCount.Should().Be(1, "nach dem transienten Fehler entsteht genau ein Host unter dem Ziel-Plugin");
        resumeAttempts.Should().BeGreaterThanOrEqualTo(3, "die beiden transienten Einzelprojekt-Fehler wurden durch einen erneuten Wiederanstoß überwunden");
    }

    /// <summary>Beim ersten Copilot-Sessionstart wird ein flacher Legacy-Bestand genau einmal
    /// durch den produktiven Hostpfad in den plugin-eigenen Copilot-Teilbaum übernommen.</summary>
    [Fact]
    public async Task SessionManager_CopilotStart_MigratesLegacyFlatSessionRootThroughHostPath()
    {
        await using var harness = new SwitchHarness();
        await harness.Harness.EnableSmartOrchestrationAsync();
        var projectId = harness.Harness.ProjectId;
        var projectRoot = harness.Harness.SessionRootPath;
        var legacyHome = Directory.CreateDirectory(Path.Combine(projectRoot, "copilot-home"));
        File.WriteAllText(Path.Combine(legacyHome.FullName, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");
        var sessionStore = Directory.CreateDirectory(Path.Combine(legacyHome.FullName, "session-store"));
        File.WriteAllText(Path.Combine(sessionStore.FullName, "session-alt.json"), """{"messages":["hostpfad-migration"]}""");
        File.WriteAllText(Path.Combine(projectRoot, "mcp-config.json"), """{"mcpServers":{}}""");

        await harness.Harness.IngestEventAsync("legacy-copilot-migration");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.CopilotBackend.Prompts.Count >= 1,
            "der produktive Hostpfad startet die Copilot-Session nach der Migration");

        var copilotRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(projectRoot, CopilotPluginId);
        File.Exists(Path.Combine(copilotRoot, "copilot-home", "session-store", "session-alt.json")).Should().BeTrue(
            "die Legacy-Session-Historie wurde vor dem Backendstart in den plugin-eigenen Copilot-Teilbaum übernommen");
        Directory.Exists(Path.Combine(projectRoot, "copilot-home")).Should().BeFalse("die Migration ist einmalig und hinterlässt keinen flachen Duplikatbestand");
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
            new ScmProcessingModeTransitionLock(), new Softwareschmiede.Tests.Helpers.FakeSmartOrchestrationPullProbe());

        // Während der Terminierungsphase muss die alte Auswahl noch wirksam sein: Die Reihenfolge
        // wird über den Beobachtungspunkt im Zustandsmodell belegt — nach erfolgreichem Aufruf
        // steht die Zielauswahl und die Wiederaufnahme ist bereits angestoßen.
        var result = await sut.ChangeModeAsync(ScmProcessingMode.SmartOrchestration, DevinPluginId, ct: TestContext.Current.CancellationToken);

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
