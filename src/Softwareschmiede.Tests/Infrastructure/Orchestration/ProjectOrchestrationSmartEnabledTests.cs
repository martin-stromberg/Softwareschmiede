using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Tests der vollständigen Downstream-Wirkung des projektbezogenen Schalters der
/// smarten Orchestrierung: Bei deaktiviertem Projekt werden durable vorgehaltene Ereignisse
/// weder gebündelt noch zugestellt, es entsteht kein Host-/Sessionstart — weder über die
/// Ingest-Benachrichtigung noch über den pending-Rescan oder die Neustart-Wiederherstellung.
/// Der Bestand bleibt durable erhalten und wird bei der Reaktivierung ohne Neustart
/// fortgesetzt; laufende Turns werden niemals hart abgebrochen, und Benutzer-Zwischenprompts
/// bleiben als ausdrückliche Anwenderaktionen zustellbar. Das Pausieren ist Normalzustand
/// und erzeugt keine Audit-Ablehnungs-Einträge.</summary>
public sealed class ProjectOrchestrationSmartEnabledTests
{
    private static bool IsBatchPrompt(string prompt) => prompt.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal);

    /// <summary>Deaktiviertes Projekt mit durablem pending Bestand und persistierter Session:
    /// Die Ingest-Benachrichtigung erzeugt/weckt keinen Host, kein Agentenprozess startet,
    /// die Ereignisse bleiben unverändert vorgehalten und es entsteht kein Audit-Eintrag.</summary>
    [Fact]
    public async Task DisabledProject_ShouldNotStartHostOrDeliver_WhenEventNotified()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetSmartOrchestrationEnabledAsync(false);
        await harness.IngestEventAsync("ev-gesperrt-1");
        await harness.IngestEventAsync("ev-gesperrt-2");
        await harness.SetPersistedSessionIdAsync("persistierte-alt-session");

        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        // Auch die idempotente Wiederholung eines bereits aufgenommenen Ereignisses (dieselbe
        // Benachrichtigung ohne neue Aufnahme) darf kein Wecksignal für das deaktivierte
        // Projekt sein — der Nebenbefund der Abnahme wird durch die Manager-Prüfung abgefangen.
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await Task.Delay(900, TestContext.Current.CancellationToken);

        harness.Manager.ActiveHostCount.Should().Be(0, "für ein deaktiviertes Projekt wird kein Host erzeugt");
        harness.Backend.Launches.Should().BeEmpty("es startet kein Agentenprozess");
        var state = await harness.GetProcessingStateAsync();
        state.GetValueOrDefault(ProjectOrchestrationEventStatus.Pending).Should().Be(2, "beide Ereignisse bleiben durable vorgehalten");
        state.GetValueOrDefault(ProjectOrchestrationEventStatus.Delivered).Should().Be(0);

        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var auditCount = await db.ProjectOrchestrationAuditEntries.CountAsync(TestContext.Current.CancellationToken);
        auditCount.Should().Be(0, "das Pausieren ist Normalzustand und erzeugt keine Audit-Ablehnungs-Einträge");
    }

    /// <summary>Ein Sessionstart nur für einen Benutzer-Zwischenprompt verankert das
    /// Ereignis-Regelwerk nicht: Der eingeschränkte Modus bleibt prompt-only, obwohl globaler
    /// und projektbezogener Orchestrierungs-Prompt eingerichtet sind.</summary>
    [Fact]
    public async Task DisabledProject_UserPromptOnlySession_ShouldNotAnchorOrchestrationRulebook()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetGlobalPromptAsync("GLOBAL-REGELWERK-NICHT-IM-PROMPT-ONLY");
        await harness.SetProjectPromptAsync("PROJEKT-REGELWERK-NICHT-IM-PROMPT-ONLY");
        await harness.SetSmartOrchestrationEnabledAsync(false);

        await harness.IngestUserPromptAsync("nur-dieser-ausdrueckliche-auftrag");
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => p.Prompt.Contains("nur-dieser-ausdrueckliche-auftrag", StringComparison.Ordinal)),
            "Zustellung des Zwischenprompts im eingeschränkten Modus");

        harness.Backend.Launches.Should().HaveCount(1);
        var systemPrompt = harness.Backend.Launches.Single().SystemPromptMarkdown;
        systemPrompt.Should().NotContain("GLOBAL-REGELWERK-NICHT-IM-PROMPT-ONLY");
        systemPrompt.Should().NotContain("PROJEKT-REGELWERK-NICHT-IM-PROMPT-ONLY");
        systemPrompt.Should().Contain("ausschließlich die ausdrücklichen Aufträge");
        var initial = harness.Backend.Prompts.First().Prompt;
        initial.Should().Contain("Eingeschränkter Modus");
        initial.Should().NotContain("GLOBAL-REGELWERK-NICHT-IM-PROMPT-ONLY");
        initial.Should().NotContain("PROJEKT-REGELWERK-NICHT-IM-PROMPT-ONLY");
        harness.Backend.Prompts.Should().NotContain(p => IsBatchPrompt(p.Prompt), "es wird kein Ereignisbatch gebildet");
    }

    /// <summary>Der Übergang prompt-only → regelwerkverankert bei bereits bestehender Session ist
    /// ein kontrollierter Sessionübergang: Die alte Zwischenprompt-Session wird nicht einfach für
    /// Ereignisse weiterverwendet, sondern beendet; die durable Ereignisarbeit läuft unter einem
    /// neuen, regelwerkverankerten Profil weiter.</summary>
    [Fact]
    public async Task UserPromptOnlySession_ShouldRestartWithRulebook_WhenProjectBecomesGoverned()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetGlobalPromptAsync("GLOBAL-REGELWERK-FUER-UEBERGANG");
        await harness.SetSmartOrchestrationEnabledAsync(false);

        await harness.IngestUserPromptAsync("ausdruecklicher-zwischenprompt-vor-aktivierung");
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => p.Prompt.Contains("ausdruecklicher-zwischenprompt-vor-aktivierung", StringComparison.Ordinal)),
            "Zustellung des Zwischenprompts vor der Aktivierung");
        harness.Backend.Launches.Should().HaveCount(1);
        harness.Backend.Launches.Single().SystemPromptMarkdown.Should().NotContain("GLOBAL-REGELWERK-FUER-UEBERGANG");

        await harness.SetSmartOrchestrationEnabledAsync(true);
        await harness.IngestEventAsync("ev-nach-reaktivierung");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "regelwerkverankerte Zustellung nach dem kontrollierten Sessionübergang");

        harness.Backend.Launches.Should().HaveCount(2, "die prompt-only-Session wird nicht in-place weiterverwendet");
        harness.Backend.Launches.Should().ContainSingle(x => !x.SystemPromptMarkdown.Contains("GLOBAL-REGELWERK-FUER-UEBERGANG", StringComparison.Ordinal),
            "die ursprüngliche Zwischenprompt-Session bleibt regelwerklos");
        harness.Backend.Launches.Should().ContainSingle(x => x.SystemPromptMarkdown.Contains("GLOBAL-REGELWERK-FUER-UEBERGANG", StringComparison.Ordinal),
            "die Ersatzsession ist regelwerkverankert");
        harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt))
            .Should().ContainSingle(p => p.Prompt.Contains("ev-nach-reaktivierung", StringComparison.Ordinal)
                && p.Prompt.Contains("GLOBAL-REGELWERK-FUER-UEBERGANG", StringComparison.Ordinal),
                "der Ereignisbatch trägt denselben Regelwerk-Snapshot wie die neue Session");
    }

    /// <summary>DF-4-Laufzeitregel: Ein bereits aktivierter Bestand ohne wirksames Regelwerk
    /// verarbeitet nicht still weiter; nach Eintragung eines Regelwerks wird die durable Arbeit
    /// ohne manuellen Eingriff in die Durable-Daten fortgesetzt.</summary>
    [Fact]
    public async Task EnabledProject_WithoutRulebook_ShouldBlockEventDelivery_UntilRulebookExists()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetGlobalPromptAsync(string.Empty);
        await harness.IngestEventAsync("ev-ungesteuert");

        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await Task.Delay(1000, TestContext.Current.CancellationToken);

        harness.Backend.Launches.Should().BeEmpty("ohne Regelwerk startet keine Ereignisverarbeitung");
        var blockedState = await harness.GetProcessingStateAsync();
        blockedState.GetValueOrDefault(ProjectOrchestrationEventStatus.Pending).Should().Be(1, "das Ereignis bleibt durable vorgehalten");
        harness.Manager.GetRuntimeSnapshot(harness.ProjectId)?.LastUnhandledError.Should().Be(Softwareschmiede.Application.Services.ProjectOrchestrationService.MissingRulebookMessage);

        await harness.SetProjectPromptAsync("projektregel-nachgetragen");
        await harness.Manager.NotifyProjectReactivatedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Fortsetzung nach Eintragung des Regelwerks");
        harness.Backend.Launches.Should().HaveCount(1);
        harness.Backend.Launches.Single().SystemPromptMarkdown.Should().Contain("projektregel-nachgetragen");
    }

    /// <summary>Der kritische Bestandsfall: durable pending/delivered Bestand oder persistierte
    /// Session → Deaktivierung → Neustart/Rescan stellt nichts wieder her und liefert nichts zu;
    /// die Reaktivierung setzt den Bestand ohne Neustart fort.</summary>
    [Fact]
    public async Task DisabledProject_ShouldNotRestoreOrRescan_AfterRestart_ButResumeOnReactivation()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();

        // Aufbau des Bestands im aktivierten Zustand: ein abgeschlossenes Ereignis, dann ein
        // weiteres durable vorgehaltenes plus persistierte Session — der klassische Bestand
        // eines Upgrades/Neustarts mitten in der Verarbeitung.
        await harness.IngestEventAsync("ev-vorher-abgeschlossen");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "abgeschlossene Zustellung vor der Deaktivierung");
        var persistedId = await harness.GetPersistedSessionIdAsync();
        persistedId.Should().NotBeNullOrWhiteSpace();
        await harness.IngestEventAsync("ev-bestand-pending");

        // Deaktivierung und simulierter Anwendungsneustart: Der Manager wird entsorgt, ein
        // neuer Manager über denselben Diensten übernimmt die Wiederherstellung.
        await harness.SetSmartOrchestrationEnabledAsync(false);
        await harness.Manager.DisposeAsync();
        var backend2 = new FakeOrchestrationAgentBackend(harness.AgentStore);
        var manager2 = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            harness.McpServer,
            new FixedOrchestrationAgentBackendFactory(backend2),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-test-disabled-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120));
        await using (manager2)
        {
            await manager2.RestoreSessionsAsync(TestContext.Current.CancellationToken);
            await Task.Delay(900, TestContext.Current.CancellationToken);

            manager2.ActiveHostCount.Should().Be(0, "die Neustart-Wiederherstellung erzeugt für das deaktivierte Projekt keinen Host");
            backend2.Launches.Should().BeEmpty("es startet kein Agentenprozess — weder über die SessionId noch über den durable Bestand");
            var stateAfterRestore = await harness.GetProcessingStateAsync();
            stateAfterRestore.GetValueOrDefault(ProjectOrchestrationEventStatus.Pending).Should().Be(1, "der Bestand bleibt durable vorgehalten");
            stateAfterRestore.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed).Should().Be(1, "das abgeschlossene Ereignis bleibt unberührt");

            // Der idempotente pending-Rescan (Sicherheitsnetz-Invariante) weckt das deaktivierte
            // Projekt ebenfalls nicht — er läuft hier bereits implizit im Restore mit; der
            // explizite Aufruf bestätigt die Zählung.
            var resumed = await manager2.RunPendingWorkRescanAsync(TestContext.Current.CancellationToken);
            resumed.Should().Be(0, "der Rescan stößt deaktivierte Projekte nicht wieder an");
            await Task.Delay(600, TestContext.Current.CancellationToken);
            backend2.Launches.Should().BeEmpty();

            // Reaktivierung: Der Bestand wird ohne Anwendungsneustart fortgesetzt — dieselbe
            // Kette wie die produktive UI-Umschaltung (Flag setzen, dann gezielter Wiederanstoß
            // am lebenden Manager).
            await harness.SetSmartOrchestrationEnabledAsync(true);
            await manager2.NotifyProjectReactivatedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

            await OrchestrationSessionHarness.WaitForAsync(
                async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
                "Fortsetzung des durable Bestands nach der Reaktivierung");

            backend2.Launches.Should().HaveCount(1, "erst die Reaktivierung startet genau eine Session");
            backend2.Prompts.Where(p => IsBatchPrompt(p.Prompt))
                .Should().Contain(p => p.Prompt.Contains("ev-bestand-pending"),
                    "das vorgehaltene Ereignis wird nach der Reaktivierung zugestellt");
        }
    }

    /// <summary>Ein laufender Host liefert nach der Deaktivierung keine neuen Ereignis-Batches
    /// mehr zu, ohne hart beendet zu werden: Der Zwischenprompt des Anwenders bleibt zustellbar,
    /// das vorgehaltene Ereignis wird erst nach der Reaktivierung fortgesetzt.</summary>
    [Fact]
    public async Task RunningHost_ShouldPauseEventDelivery_WhenDisabled_ButKeepUserPromptsAndResumeOnReactivation()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-vor-deaktivierung");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "erste Zustellung vor der Deaktivierung");
        harness.Manager.ActiveHostCount.Should().Be(1);

        // Deaktivierung bei laufendem Host: kein harter Abbruch des Hosts, aber keine neue
        // ereignisgetriebene Zustellung mehr — auch nicht über die Ingest-Benachrichtigung.
        // Zusätzlich wird die regelwerkverankerte Session kontrolliert beendet (Vertragskontext-
        // Revokation): Sie trüge bereits gelesene Ereignisdaten und die Verarbeitungshoheit des
        // Regelwerks persistent in ihrem Gesprächskontext, obwohl die Steuerungsgrundlage
        // entfallen ist.
        await harness.SetSmartOrchestrationEnabledAsync(false);
        await harness.IngestEventAsync("ev-waehrend-deaktiviert");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        harness.Manager.NotifyExistingHost(harness.ProjectId);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.DisposeCallCount >= 1,
            "kontrollierte Revokation der regelwerkverankerten Session nach der Deaktivierung");

        var pausedState = await harness.GetProcessingStateAsync();
        pausedState.GetValueOrDefault(ProjectOrchestrationEventStatus.Pending).Should().Be(1, "das neue Ereignis wird während der Deaktivierung nicht zugestellt");
        harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt))
            .Should().NotContain(p => p.Prompt.Contains("ev-waehrend-deaktiviert"));
        harness.Manager.ActiveHostCount.Should().Be(1, "der laufende Host wird nicht hart beendet");

        // Der Benutzer-Zwischenprompt ist eine ausdrückliche Anwenderaktion und bleibt zustellbar —
        // nach der Revokation in einer frischen, eingeschränkten prompt-only-Session.
        await harness.IngestUserPromptAsync("zwischenprompt-bei-deaktiviertem-projekt");
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => p.Prompt.Contains("zwischenprompt-bei-deaktiviertem-projekt")),
            "Zustellung des Zwischenprompts trotz deaktivierter Ereignis-Orchestrierung");
        harness.Backend.Launches.Should().HaveCount(2, "der Zwischenprompt läuft in einer frischen prompt-only-Session, nicht in der revidierten Vertragskonversation");
        var stateAfterPrompt = await harness.GetProcessingStateAsync();
        stateAfterPrompt.GetValueOrDefault(ProjectOrchestrationEventStatus.Pending).Should().Be(1, "das Ereignis bleibt auch nach dem Zwischenprompt-Turn vorgehalten");

        // Reaktivierung: Der vorgehaltene Bestand wird ohne Anwendungsneustart sequenzgetreu
        // fortgesetzt — unter einer frischen regelwerkverankerten Session, weil der Übergang
        // prompt-only → governed ein kontrollierter Sessionübergang ist.
        await harness.SetSmartOrchestrationEnabledAsync(true);
        await harness.Manager.NotifyProjectReactivatedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
            "Fortsetzung des vorgehaltenen Ereignisses nach der Reaktivierung");
        harness.Backend.Launches.Should().HaveCount(3, "die regelwerkverankerte Fortsetzung läuft unter einer frischen Session — die alte Vertragskonversation wirkt nicht fort");
    }

    /// <summary>Die Aktivierung ohne durable Arbeit erzeugt keine Orchestrierung: Erst ein
    /// später eingehendes Ereignis startet die Verarbeitung — ein reines Umschalten ist
    /// für sich genommen kein Wecksignal.</summary>
    [Fact]
    public async Task Activation_ShouldNotStartHost_WithoutDurableWork()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetSmartOrchestrationEnabledAsync(false);

        // Bei deaktiviertem Projekt durable aufgenommene Ereignisse existieren hier bewusst
        // nicht (sie wurden an der Ingestion abgelehnt); die Reaktivierung ohne Bestand darf
        // daher keinen Host erzeugen.
        using (var scope = harness.Provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                .SetSmartOrchestrationEnabledAsync(harness.ProjectId, true, TestContext.Current.CancellationToken);
        }
        await harness.Manager.NotifyProjectReactivatedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await Task.Delay(700, TestContext.Current.CancellationToken);

        harness.Backend.Launches.Should().BeEmpty("ohne durable Arbeit startet die Aktivierung keine Session");
        harness.Manager.GetRuntimeSnapshot(harness.ProjectId)?.LastUnhandledError.Should().BeNull();
    }

    /// <summary>Die completing-Ausnahme der Neustart-Wiederherstellung gilt auch bei deaktiviertem
    /// Schalter: Ein Projekt im kontrollierten Abschluss wird trotz Deaktivierung wiederhergestellt,
    /// damit der globale Teardown des Moduswechsels terminiert — der persistente Abschlusszustand
    /// wird aufgelöst, die Session-Referenz entfernt und keine neue Orchestrierung gestartet.</summary>
    [Fact]
    public async Task DisabledProject_InControlledCompletion_ShouldStillTerminateTeardown_AfterRestart()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();

        // Bestand im aktivierten Zustand: eine abgeschlossene Zustellung mit persistierter Session,
        // dann Deaktivierung und der persistente Completing-Zustand eines unterbrochenen
        // Moduswechsels — der fehleranfälligste Wechselspiel-Fall beider Ausnahmeregeln.
        await harness.IngestEventAsync("ev-vor-abschluss");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "abgeschlossene Zustellung vor dem Abschluss");
        (await harness.GetPersistedSessionIdAsync()).Should().NotBeNullOrWhiteSpace();
        using (var scope = harness.Provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                .SetTransitionStateAsync(harness.ProjectId, ProjectOrchestrationTransitionState.Completing, TestContext.Current.CancellationToken);
        }
        await harness.SetSmartOrchestrationEnabledAsync(false);

        // Simulierter Anwendungsneustart: neuer Manager über derselben Datenbank.
        await harness.Manager.DisposeAsync();
        var backend2 = new FakeOrchestrationAgentBackend(harness.AgentStore);
        var manager2 = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            harness.McpServer,
            new FixedOrchestrationAgentBackendFactory(backend2),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-test-completing-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120));
        await using (manager2)
        {
            await manager2.RestoreSessionsAsync(TestContext.Current.CancellationToken);

            await OrchestrationSessionHarness.WaitForAsync(
                async () =>
                {
                    using var verifyScope = harness.Provider.CreateScope();
                    return await verifyScope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                        .GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken) == ProjectOrchestrationTransitionState.None;
                },
                "kontrolliertes Ende des wiederhergestellten Abschlusses trotz deaktiviertem Schalter");
            (await harness.GetPersistedSessionIdAsync()).Should().BeNull(
                "der kontrollierte Abschluss entfernt die Session-Referenz — der Teardown hängt nicht dauerhaft");
        }
    }

    /// <summary>Die Zwischenprompt-Ausnahme gilt konsistent über den Anwendungsneustart hinweg:
    /// Ein deaktiviertes Projekt mit ausschließlich durable vorgehaltenen/unterbrochenen
    /// Benutzer-Zwischenprompts (ausdrückliche Anwenderaktionen, keine Ereignisarbeit) wird
    /// wiederhergestellt und die Prompts werden zugestellt. Liegen zusätzlich vorgehaltene
    /// Ereignisse vor, wird die Ereignis-Verarbeitung dennoch nicht wiederhergestellt — die
    /// Ereignisse bleiben unverändert vorgehalten, während der Zwischenprompt zugestellt wird.</summary>
    [Fact]
    public async Task DisabledProject_ShouldDeliverHeldUserPrompts_AfterRestart_ButNeverEventWork()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetSmartOrchestrationEnabledAsync(false);

        // Fall 1: ausschließlich Zwischenprompt-Arbeit — ein vorgehaltener (Pending) und ein durch
        // den Neustart unterbrochener (Processing) Prompt, keinerlei Ereignisse und keine Session.
        await InsertDurableUserPromptAsync(harness, "prompt-vorgehalten", ProjectOrchestrationUserPromptStatus.Pending);
        await InsertDurableUserPromptAsync(harness, "prompt-unterbrochen", ProjectOrchestrationUserPromptStatus.Processing);
        await harness.Manager.DisposeAsync();

        var backend2 = new FakeOrchestrationAgentBackend(harness.AgentStore);
        var manager2 = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            harness.McpServer,
            new FixedOrchestrationAgentBackendFactory(backend2),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-test-prompts-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120));
        await using (manager2)
        {
            await manager2.RestoreSessionsAsync(TestContext.Current.CancellationToken);

            await OrchestrationSessionHarness.WaitForAsync(
                () => backend2.Prompts.Any(p => p.Prompt.Contains("prompt-vorgehalten"))
                    && backend2.Prompts.Any(p => p.Prompt.Contains("prompt-unterbrochen")),
                "Zustellung beider durable Zwischenprompts trotz deaktiviertem Schalter nach dem Neustart");
            backend2.Launches.Should().HaveCount(1, "genau eine Session wird für die Anwenderaktionen gestartet");
        }

        // Fall 2: deaktiviert + vorgehaltene Ereignisse zusätzlich zu einem weiteren Zwischenprompt.
        // Die Ereignis-Verarbeitung wird nicht wiederhergestellt: Die Ereignisse bleiben durable
        // vorgehalten und werden niemals gebündelt zugestellt; der Zwischenprompt hingegen schon.
        await harness.IngestEventAsync("ev-darf-nicht-zugestellt-werden");
        await InsertDurableUserPromptAsync(harness, "prompt-mischfall", ProjectOrchestrationUserPromptStatus.Pending);

        var backend3 = new FakeOrchestrationAgentBackend(harness.AgentStore);
        var manager3 = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            harness.McpServer,
            new FixedOrchestrationAgentBackendFactory(backend3),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-test-mixed-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120));
        await using (manager3)
        {
            await manager3.RestoreSessionsAsync(TestContext.Current.CancellationToken);

            await OrchestrationSessionHarness.WaitForAsync(
                () => backend3.Prompts.Any(p => p.Prompt.Contains("prompt-mischfall")),
                "Zustellung des Zwischenprompts auch im Mischfall");
            await Task.Delay(900, TestContext.Current.CancellationToken);
            var state = await harness.GetProcessingStateAsync();
            state.GetValueOrDefault(ProjectOrchestrationEventStatus.Pending).Should().Be(1,
                "das vorgehaltene Ereignis wird nicht wiederhergestellt — keine Ereignis-Verarbeitung bei deaktiviertem Schalter");
            backend3.Prompts.Where(p => IsBatchPrompt(p.Prompt))
                .Should().NotContain(p => p.Prompt.Contains("ev-darf-nicht-zugestellt-werden"),
                    "kein Ereignis-Batch wird gebündelt oder zugestellt");

            // Prompt-only-Sessionstart: Der Initialprompt der unter der Zwischenprompt-Ausnahme
            // gestarteten Session darf weder zur eigenständigen Ereignisrekonstruktion noch zur
            // Fortsetzung offener Ereignisvorgänge anweisen — hier mit geladener persistierter
            // Session (restarted), dem Fall, der zuvor ausdrücklich die Weiterarbeit offener
            // Vorgänge anwies. Die deterministische MCP-Sperre ergänzt dies auf Werkzeugebene.
            backend3.LoadSessionCount.Should().BeGreaterThan(0, "die persistierte Session aus dem ersten Fall wird geladen — der kritische Bestandsfall");
            var initialPrompt = backend3.Prompts.First().Prompt;
            initialPrompt.Should().Contain("ausschließlich Benutzer-Zwischenprompts",
                "der eingeschränkte Initialprompt richtet die Session auf die Zwischenprompt-Entgegennahme aus");
            initialPrompt.Should().NotContain("Neustart der Orchestrierungs-Session");
            initialPrompt.Should().NotContain("arbeite die noch nicht abgeschlossenen Vorgänge weiter ab",
                "keine Anweisung zur Fortsetzung offener Ereignisvorgänge bei deaktiviertem Schalter");
            initialPrompt.Should().NotContain("Du bewertest SCM-Ereignisse",
                "die Ereignisbewertung wird nicht als Aufgabe dieser Session beschrieben");
        }
    }

    /// <summary>Nimmt einen Benutzer-Zwischenprompt direkt durable im gewünschten Status auf,
    /// ohne den Host zu wecken — die Nachbildung eines über den Neustart hinweg durable
    /// vorgehaltenen Bestands, dessen Wiederherstellung geprüft wird.</summary>
    private static async Task InsertDurableUserPromptAsync(
        OrchestrationSessionHarness harness,
        string promptText,
        ProjectOrchestrationUserPromptStatus status)
    {
        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        db.ProjectOrchestrationUserPrompts.Add(new ProjectOrchestrationUserPrompt
        {
            ProjectId = harness.ProjectId,
            PromptText = promptText,
            Status = status,
            CreatedUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
