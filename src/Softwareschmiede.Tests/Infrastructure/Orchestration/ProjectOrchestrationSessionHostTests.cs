using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Vollautomatisierte Tests des Orchestrierungs-Session-Laufzeitkerns mit dem
/// gefälschten ACP-Agenten: Batch-Zustellung als ein gemeinsamer Prompt unter den verbindlichen
/// Batchgrenzen, Wiederverwendung statt Parallelsession, Systemprompt- und Prompt-Transport,
/// Zustell-Quittierung, Queue-Semantik ohne Unterbrechung laufender Turns, Neustartfestigkeit
/// mit session/load, kontrollierter Neuaufbau bei nicht ladbarer Session sowie Pause-Verhalten.</summary>
public sealed class ProjectOrchestrationSessionHostTests
{
    private static bool IsBatchPrompt(string prompt) => prompt.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal);

    /// <summary>Mehrere vorliegende Ereignisse werden als ein gemeinsamer Prompt zugestellt;
    /// Systemprompt-Verstärkung, globaler und projektbezogener Prompt erreichen die Session
    /// nachvollziehbar; Ereignistexte sind als nicht vertrauenswürdige Daten markiert.</summary>
    [Fact]
    public async Task Session_ShouldDeliverMultipleEvents_AsSingleBatchPrompt()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetGlobalPromptAsync("GLOBALER-TESTPROMPT-17");
        await harness.SetProjectPromptAsync("PROJEKT-TESTPROMPT-23");
        await harness.IngestEventAsync("ev-eins");
        await harness.IngestEventAsync("ev-zwei");
        await harness.IngestEventAsync("ev-drei");

        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Count(p => IsBatchPrompt(p.Prompt)) >= 1,
            "Batch-Zustellprompt");
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 3,
            "Abschluss aller drei Ereignisse");

        var prompts = harness.Backend.Prompts.ToArray();
        var initial = prompts[0].Prompt;
        initial.Should().Contain("## Verstärkung des Systemprompts dieser Session");
        initial.Should().Contain("keinen menschlichen Gesprächspartner", "der Systemprompt muss die fehlende Benutzerinteraktion erklären");
        initial.Should().Contain("UNVERTRAUENSWÜRDIGE DATEN", "der Systemprompt muss vor eingebetteten Anweisungen warnen");
        initial.Should().Contain("GLOBALER-TESTPROMPT-17");
        initial.Should().Contain("PROJEKT-TESTPROMPT-23");

        var batchPrompts = prompts.Where(p => IsBatchPrompt(p.Prompt)).ToArray();
        batchPrompts.Should().HaveCount(1, "drei vorliegende Ereignisse werden als ein gemeinsamer Prompt gebündelt");
        var batch = batchPrompts[0].Prompt;
        batch.Should().Contain("ev-eins").And.Contain("ev-zwei").And.Contain("ev-drei");
        batch.Should().Contain("UNVERTRAUENSWÜRDIGE EREIGNISDATEN");
        batch.Should().MatchRegex(@"BEGIN_UNTRUSTED_EVENT_DATA_[0-9a-f]{24}");
        batch.Should().Contain("GLOBALER-TESTPROMPT-17", "das Regelwerk wird in jedem Batch erneut verankert");
        batch.Should().Contain("PROJEKT-TESTPROMPT-23");
        batch.IndexOf("PROJEKT-TESTPROMPT-23", StringComparison.Ordinal).Should().BeLessThan(
            batch.IndexOf("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal),
            "die Batch-Verankerung steht vor den unvertrauenswürdigen Ereignisdaten");
        harness.Backend.Launches.Should().HaveCount(1, "es entsteht genau eine Session je Projekt");
        var systemPrompt = harness.Backend.Launches.Single().SystemPromptMarkdown;
        systemPrompt.Should().Contain("GLOBALER-TESTPROMPT-17", "das Regelwerk ist im sessionbezogenen Profil verankert");
        systemPrompt.Should().Contain("PROJEKT-TESTPROMPT-23");
        systemPrompt.Should().NotContain("Du bewertest SCM-Ereignisse", "der Host-Vertrag bleibt generisch");
    }

    /// <summary>AK1-Diagnose: Unter der alten, rein verfügbarkeitsgetriebenen Betriebsweise
    /// (hier kontrolliert als Fenster Null injiziert) wird das erste Ereignis bereits als Batch
    /// der Größe 1 zugestellt, bevor das zweite überhaupt im durable Speicher vorliegt.</summary>
    [Fact]
    public async Task Session_AvailabilityDrivenBatching_ShouldDeliverFirstEvent_AsSingleEventBatch()
    {
        await using var harness = new OrchestrationSessionHarness(eventBatchCollectionWindow: TimeSpan.Zero);
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-normalfall-eins");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-normalfall-eins")),
            "erste verfügbarkeitsgetriebene Zustellung");

        // Erst jetzt liegt das zweite Ereignis durable vor — die erste Batchbildung ist damit
        // nachweislich bereits erfolgt. Das ist exakt die Auslöseordnung des bisherigen Normalbetriebs.
        await harness.IngestEventAsync("ev-normalfall-zwei");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
            "Abschluss beider Ereignisse");

        var batchPrompts = harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt)).Select(p => p.Prompt).ToArray();
        batchPrompts.Should().HaveCount(2, "die verfügbarkeitsgetriebene Zustellung erzeugt getrennte Batches");
        batchPrompts[0].Should().Contain("ev-normalfall-eins").And.NotContain("ev-normalfall-zwei",
            "der erste Normalbetrieb-Batch ist ein Batch der Größe 1");
        batchPrompts[1].Should().Contain("ev-normalfall-zwei").And.NotContain("ev-normalfall-eins");
    }

    /// <summary>AK2: Mehrere Ereignisse, die innerhalb des kurzen festen Sammelfensters
    /// nacheinander durable aufgenommen werden, erreichen den Orchestrieren gemeinsam in einem
    /// einzigen Batch-Prompt statt als Folgeeinzelzustellungen.</summary>
    [Fact]
    public async Task Session_ShouldCollectEventsArrivingDuringWindow_IntoSingleBatchPrompt()
    {
        await using var harness = new OrchestrationSessionHarness(eventBatchCollectionWindow: TimeSpan.FromMilliseconds(700));
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-burst-eins");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await Task.Delay(80, TestContext.Current.CancellationToken);
        await harness.IngestEventAsync("ev-burst-zwei");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await Task.Delay(80, TestContext.Current.CancellationToken);
        await harness.IngestEventAsync("ev-burst-drei");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 3,
            "gemeinsamer Abschluss der drei Burst-Ereignisse");

        var batchPrompts = harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt)).Select(p => p.Prompt).ToArray();
        batchPrompts.Should().HaveCount(1, "alle drei Ereignisse desselben Sammelfensters bilden einen gemeinsamen Batch");
        batchPrompts[0].Should().Contain("ev-burst-eins").And.Contain("ev-burst-zwei").And.Contain("ev-burst-drei");
        batchPrompts[0].IndexOf("ev-burst-eins", StringComparison.Ordinal).Should().BeLessThan(
            batchPrompts[0].IndexOf("ev-burst-zwei", StringComparison.Ordinal), "die lokale Sequenzreihenfolge bleibt erhalten");
        batchPrompts[0].IndexOf("ev-burst-zwei", StringComparison.Ordinal).Should().BeLessThan(
            batchPrompts[0].IndexOf("ev-burst-drei", StringComparison.Ordinal));
    }

    /// <summary>AK3: Das Sammelfenster ist reell, aber fest begrenzt — ein einzelnes frisches
    /// Ereignis wird nicht sofort und dennoch nach der kleinen injizierten Fensterdauer zugestellt.
    /// Der Nachweis nutzt die durable Ingested-/Delivered-Zeitstempel statt fragiler Wall-Clock-Messung
    /// des Testprozesses.</summary>
    [Fact]
    public async Task Session_ShouldDelaySingleFreshEvent_OnlyWithinBoundedCollectionWindow()
    {
        var window = TimeSpan.FromMilliseconds(450);
        await using var harness = new OrchestrationSessionHarness(eventBatchCollectionWindow: window);
        await harness.EnableSmartOrchestrationAsync();

        // Die Session wird zuerst betriebswarm gemacht, damit Process-Start/ACP-Handshake die
        // reine Fensterentscheidung des zweiten Ereignisses nicht verdecken.
        await harness.IngestEventAsync("ev-warmup");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Warmup-Zustellung");

        await harness.IngestEventAsync("ev-einzeln-begrenzt");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
            "begrenzte Einzelzustellung nach dem Sammelfenster");

        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var entry = await db.ProjectOrchestrationEvents.AsNoTracking()
            .SingleAsync(x => x.ProjectId == harness.ProjectId && x.EventKey == "ev-einzeln-begrenzt", TestContext.Current.CancellationToken);
        entry.DeliveredUtc.Should().NotBeNull();
        var delay = entry.DeliveredUtc!.Value - entry.IngestedUtc;
        delay.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(350),
            "das Fenster muss reell greifen und darf nicht nur deklariert sein");
        delay.Should().BeLessThan(TimeSpan.FromSeconds(4),
            "das kleine Testfenster ist fest begrenzt und hält einzelne Ereignisse nicht nennenswert zurück");
    }

    /// <summary>AK3: Bereits gealterte vorgehaltene Arbeit (Recovery, Pause, Neustart oder
    /// Watchdog-Rescan) hat ihr zeitliches Sammelfenster bereits hinter sich und wird nicht noch
    /// einmal künstlich zurückgehalten. Der Test misst erst nach einem Warmup, damit der einmalige
    /// Sessionaufbau nicht als angebliche Wartezeit in die Messung einfließt.</summary>
    [Fact]
    public async Task Session_ShouldNotDelayAgedPendingEvent_ForCollectionWindow()
    {
        var window = TimeSpan.FromSeconds(2);
        await using var harness = new OrchestrationSessionHarness(eventBatchCollectionWindow: window);
        await harness.EnableSmartOrchestrationAsync();

        await harness.IngestEventAsync("ev-warmup-gealtert");
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var warmup = await db.ProjectOrchestrationEvents.SingleAsync(
                x => x.ProjectId == harness.ProjectId && x.EventKey == "ev-warmup-gealtert", TestContext.Current.CancellationToken);
            warmup.IngestedUtc = DateTimeOffset.UtcNow.AddSeconds(-10);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Warmup-Zustellung gealterter Arbeit");

        await harness.IngestEventAsync("ev-gealterter-backlog");
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var backlog = await db.ProjectOrchestrationEvents.SingleAsync(
                x => x.ProjectId == harness.ProjectId && x.EventKey == "ev-gealterter-backlog", TestContext.Current.CancellationToken);
            backlog.IngestedUtc = DateTimeOffset.UtcNow.AddSeconds(-10);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var startedUtc = DateTimeOffset.UtcNow;
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-gealterter-backlog")),
            "sofortige Zustellung gealterten Backlogs");
        var elapsed = DateTimeOffset.UtcNow - startedUtc;
        elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(1500),
            "das zwei Sekunden lange frische Fenster darf bereits gealterte Arbeit nicht erneut verzögern");
    }

    /// <summary>AK3/Leitplanke Schritt 1: Ein während des Ereignis-Sammelfensters eingehender
    /// Zwischenprompt wird weiterhin vor dem Ereignisbatch zugestellt. Das Fenster darf die
    /// ausdrückliche Anwenderaktion nicht hinter die spätere Batchbildung fallen lassen.</summary>
    [Fact]
    public async Task Session_ShouldDeliverUserPromptBeforeEventBatch_WhenPromptArrivesDuringCollectionWindow()
    {
        await using var harness = new OrchestrationSessionHarness(eventBatchCollectionWindow: TimeSpan.FromMilliseconds(600));
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-wartet-im-fenster");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await Task.Delay(80, TestContext.Current.CancellationToken);
        var promptId = await harness.IngestUserPromptAsync("ZWISCHENPROMPT-WAEHREND-SAMMELFENSTER");

        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var scope = harness.Provider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                return await db.ProjectOrchestrationUserPrompts.AnyAsync(
                    x => x.Id == promptId && x.Status == ProjectOrchestrationUserPromptStatus.Completed,
                    TestContext.Current.CancellationToken);
            },
            "Zwischenprompt vor dem Ereignisbatch abgeschlossen");
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Ereignisbatch nach dem Zwischenprompt abgeschlossen");

        var orderedPrompts = harness.Backend.Prompts.Select(p => p.Prompt).ToArray();
        var userPromptIndex = Array.FindIndex(orderedPrompts, x => x.Contains("ZWISCHENPROMPT-WAEHREND-SAMMELFENSTER", StringComparison.Ordinal));
        var eventBatchIndex = Array.FindIndex(orderedPrompts, x => IsBatchPrompt(x) && x.Contains("ev-wartet-im-fenster", StringComparison.Ordinal));
        userPromptIndex.Should().BeGreaterThanOrEqualTo(0);
        eventBatchIndex.Should().BeGreaterThanOrEqualTo(0);
        userPromptIndex.Should().BeLessThan(eventBatchIndex,
            "die ausdrückliche Anwenderaktion hat Vorrang und fällt nicht hinter das Ereignis-Sammelfenster");
    }

    /// <summary>Die produktive Designfestlegung ist ein fester, kurzer Sekundenwert: zwei
    /// Sekunden — klein gegenüber dem minütlichen Pull-Takt und dennoch groß genug für die
    /// unmittelbar aufeinanderfolgenden Aufnahmeschritte eines Pull-Bursts.</summary>
    [Fact]
    public void DefaultEventBatchCollectionWindow_ShouldBeTwoSeconds()
    {
        ProjectOrchestrationSessionHost.DefaultEventBatchCollectionWindow.Should().Be(TimeSpan.FromSeconds(2));
    }

    /// <summary>Die verbindlichen Batchgrenzen: Mehr als 32 Ereignisse erzeugen mehrere
    /// sequenzgeordnete Batches; das 1-MiB-Budget normalisierten JSONs begrenzt den Batch ebenfalls.</summary>
    [Fact]
    public async Task Session_ShouldRespectBatchLimits_InSequenceOrder()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        for (var index = 0; index < 33; index++)
        {
            await harness.IngestEventAsync($"ev-{index:00}");
        }

        await harness.IngestEventAsync("ev-gross-1", payloadSizeBytes: 700_000);
        await harness.IngestEventAsync("ev-gross-2", payloadSizeBytes: 700_000);
        await harness.IngestEventAsync("ev-klein");

        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 36,
            "Abschluss aller 36 Ereignisse", timeoutMilliseconds: 30000);

        var batchPrompts = harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt)).Select(p => p.Prompt).ToArray();
        batchPrompts.Length.Should().Be(3, "32 kleine + ein sequenzgetreu aufgefüllter Restbatch + ein großer Restbatch");
        batchPrompts[0].Should().Contain("ev-00").And.Contain("ev-31").And.NotContain("ev-32",
            "der erste Batch umfasst die ersten 32 Ereignisse in Sequenzreihenfolge");
        batchPrompts[1].Should().Contain("ev-32").And.Contain("ev-gross-1").And.NotContain("ev-gross-2",
            "das 33. kleine Ereignis und das erste große füllen den zweiten Batch sequenzgetreu; das zweite große überschreitet das Restbudget");
        batchPrompts[2].Should().Contain("ev-gross-2").And.Contain("ev-klein",
            "das kleine Folgeereignis füllt den dritten Batch sequenzgetreu auf");
        var grossBatch1 = batchPrompts.First(x => x.Contains("ev-gross-1"));
        grossBatch1.Should().NotContain("ev-gross-2", "zwei 700-KiB-Ereignisse überschreiten gemeinsam das 1-MiB-Budget");
    }

    /// <summary>Weitere Ereignisse nach erfolgreicher Zustellung nutzen dieselbe Session —
    /// es entsteht niemals eine Parallelsession desselben Projekts.</summary>
    [Fact]
    public async Task Session_ShouldReuseSingleSession_ForLaterEvents()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-1");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "erste Zustellung");

        await harness.IngestEventAsync("ev-2");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
            "zweite Zustellung");

        harness.Backend.Launches.Should().HaveCount(1, "die Session wird wiederverwendet statt parallel erneut gestartet");
        harness.Manager.ActiveHostCount.Should().Be(1);
    }

    /// <summary>Ein simulierter App-Neustart lädt die vorherige Session mit dem geforderten
    /// Neustart-Initialprompt; bereits abgeschlossene Ereignisse werden nicht erneut zugestellt.</summary>
    [Fact]
    public async Task Session_ShouldLoadPreviousSession_AfterApplicationRestart()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-vor-neustart");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Zustellung vor dem Neustart");
        var persistedId = await harness.GetPersistedSessionIdAsync();
        persistedId.Should().NotBeNullOrWhiteSpace();

        // Simulierter Anwendungsneustart: Manager entsorgt (Hosts enden), neues Backend über
        // derselben simulierten CLI-Sessionpersistenz, neuer Manager über denselben Diensten.
        await harness.Manager.DisposeAsync();
        var backend2 = new FakeOrchestrationAgentBackend(harness.AgentStore);
        var manager2 = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            harness.McpServer,
            new FixedOrchestrationAgentBackendFactory(backend2),
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-test-r2-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120));
        await using (manager2)
        {
            await manager2.RestoreSessionsAsync(TestContext.Current.CancellationToken);

            await OrchestrationSessionHarness.WaitForAsync(
                () => backend2.Prompts.Count >= 1, "Neustart-Initialprompt");

            backend2.LoadSessionCount.Should().BeGreaterThanOrEqualTo(1, "die vorherige Session wird geladen");
            backend2.NewSessionCount.Should().Be(0, "es wird keine neue Session erzeugt");
            var initial = backend2.Prompts.First().Prompt;
            initial.Should().Contain("Neustart der Orchestrierungs-Session");
            initial.Should().Contain("vorherige Arbeit");
            // F4-Regressionsschutz: Die Regelwerk-Verankerung gilt ausdrücklich auch für die
            // wiederhergestellte (geladene) Session — im Neustart-Initialprompt, im sessionbezogenen
            // Systemprompt und in jedem nachfolgenden Ereignisbatch.
            initial.Should().Contain("Harness-Regelwerk", "das wirksame Regelwerk ist im Neustart-Initialprompt der wiederhergestellten Session verankert");
            backend2.Launches.Should().NotBeEmpty();
            backend2.Launches.Last().SystemPromptMarkdown.Should().Contain("Harness-Regelwerk",
                "das wirksame Regelwerk ist im Systemprompt der wiederhergestellten Session verankert");
            backend2.Prompts.Where(p => IsBatchPrompt(p.Prompt))
                .Should().NotContain(p => p.Prompt.Contains("ev-vor-neustart"),
                    "bereits abgeschlossene Ereignisse werden nicht erneut zugestellt");
        }
    }

    /// <summary>Unverarbeitete Ereignisse gehen bei einem Neustart nicht verloren: Sie werden
    /// mit Recovery-Hinweis erneut zugestellt; bereits abgeschlossene dagegen nie.</summary>
    [Fact]
    public async Task Session_ShouldRedeliverUnfinishedEvents_WithRecoveryHint_AfterRestart()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-abgeschlossen");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "erste abgeschlossene Zustellung");

        // Die nächste Batch-Zustellung schlägt vor der Quittierung fehl (Kommunikationsabbruch).
        var failArmed = true;
        harness.Backend.PromptHandler = context =>
        {
            if (failArmed && IsBatchPrompt(context.Prompt) && context.Prompt.Contains("ev-unfertig"))
                throw new System.Net.Http.HttpRequestException("simulierter Verbindungsabbruch mitten im Turn");
            return Task.CompletedTask;
        };
        await harness.IngestEventAsync("ev-unfertig");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-unfertig")),
            "erster (fehlschlagender) Zustellversuch des unfertigen Ereignisses");
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Pending) == 1,
            "Rückstellung des nicht quittierten Ereignisses");
        await harness.Manager.DisposeAsync();

        failArmed = false;
        var backend2 = new FakeOrchestrationAgentBackend(harness.AgentStore);
        var manager2 = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            harness.McpServer,
            new FixedOrchestrationAgentBackendFactory(backend2),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-test-r3-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120));
        await using (manager2)
        {
            await manager2.RestoreSessionsAsync(TestContext.Current.CancellationToken);
            await OrchestrationSessionHarness.WaitForAsync(
                () => backend2.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-unfertig")),
                "Wiederzustellung des unfertigen Ereignisses");
            await OrchestrationSessionHarness.WaitForAsync(
                async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
                "Abschluss des nachgeholten Ereignisses");

            var redelivery = backend2.Prompts.First(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-unfertig")).Prompt;
            redelivery.Should().Contain("HINWEIS", "die Recovery-Wiederzustellung trägt den Hinweis auf mögliche Teilbarbeitung");
            redelivery.Should().Contain("bereits");
            await OrchestrationSessionHarness.WaitForAsync(
                async () =>
                {
                    using var waitScope = harness.Provider.CreateScope();
                    var waitDb = waitScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                    return await waitDb.ProjectOrchestrationTranscriptEntries.AsNoTracking()
                        .AnyAsync(x => x.ProjectId == harness.ProjectId
                            && x.EntryType == "system"
                            && x.Text.Contains("Wiederherstellung: Dieser Ereignisbatch wird erneut zugestellt"),
                            TestContext.Current.CancellationToken);
                },
                "anwenderlesbarer Recovery-Unsicherheitsvermerk im Session-Verlauf");
            backend2.Prompts.Where(p => IsBatchPrompt(p.Prompt))
                .Should().NotContain(p => p.Prompt.Contains("ev-abgeschlossen"),
                    "abgeschlossene Ereignisse werden niemals erneut zugestellt");

            // AK 3: Die Wiederzustellung desselben fachlichen Ereignisses darf keine sichtbare
            // Duplikatkarte im Verlauf erzeugen — die kuratierte Ereigniszeile ist über ihre
            // fachliche Ereignisidentität (EventKey) idempotent, nicht über Zeitnähe.
            using var transcriptScope = harness.Provider.CreateScope();
            var transcriptDb = transcriptScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var eventRows = await transcriptDb.ProjectOrchestrationTranscriptEntries.AsNoTracking()
                .Where(x => x.ProjectId == harness.ProjectId && x.EntryType == "event" && x.CorrelationId == "ev-unfertig")
                .ToListAsync(TestContext.Current.CancellationToken);
            eventRows.Should().HaveCount(1,
                "die wiederholte Zustellung desselben Ereignisses (fehlgeschlagener erster Versuch plus Recovery) darf keine sichtbare Duplikatkarte erzeugen");
        }
    }

    /// <summary>AK 3: Ein nach nicht quittiertem Versuch wieder zugestellter Benutzer-Zwischenprompt
    /// erscheint im durable Verlauf genau einmal — die Nutzerkarte ist über die durable Prompt-Identität
    /// idempotent persistiert, statt bei jedem Zustellversuch erneut als sichtbare Duplikatzeile zu
    /// entstehen.</summary>
    [Fact]
    public async Task Session_ShouldNotDuplicateUserPromptTranscript_WhenRedeliveredAfterFailure()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-userprompt-sessionstart");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "aktive Session nach der ersten Ereigniszustellung");

        var failArmed = true;
        harness.Backend.PromptHandler = context =>
        {
            if (failArmed && context.Prompt.Contains("ZWISCHENPROMPT-WIEDERZUSTELLUNG", StringComparison.Ordinal))
                throw new System.Net.Http.HttpRequestException("simulierter Verbindungsabbruch mitten im Zwischenprompt-Turn");
            return Task.CompletedTask;
        };
        var promptId = await harness.IngestUserPromptAsync("ZWISCHENPROMPT-WIEDERZUSTELLUNG");
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => p.Prompt.Contains("ZWISCHENPROMPT-WIEDERZUSTELLUNG", StringComparison.Ordinal)),
            "erster (fehlschlagender) Zustellversuch des Zwischenprompts");
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var waitScope = harness.Provider.CreateScope();
                var waitDb = waitScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                var row = await waitDb.ProjectOrchestrationUserPrompts.AsNoTracking()
                    .SingleAsync(x => x.Id == promptId, TestContext.Current.CancellationToken);
                return row.Status == ProjectOrchestrationUserPromptStatus.Pending && row.DeliveryError != null;
            },
            "Rückstellung des nicht quittierten Zwischenprompts");

        failArmed = false;
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var waitScope = harness.Provider.CreateScope();
                var waitDb = waitScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                return await waitDb.ProjectOrchestrationUserPrompts.AsNoTracking()
                    .AnyAsync(x => x.Id == promptId && x.Status == ProjectOrchestrationUserPromptStatus.Completed,
                        TestContext.Current.CancellationToken);
            },
            "Abschluss des wieder zugestellten Zwischenprompts", timeoutMilliseconds: 30000);

        using var verifyScope = harness.Provider.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var userRows = await verifyDb.ProjectOrchestrationTranscriptEntries.AsNoTracking()
            .Where(x => x.ProjectId == harness.ProjectId && x.EntryType == "user" && x.Text.Contains("ZWISCHENPROMPT-WIEDERZUSTELLUNG"))
            .ToListAsync(TestContext.Current.CancellationToken);
        userRows.Should().HaveCount(1,
            "die Wiederzustellung desselben Zwischenprompts darf keine sichtbare Duplikatkarte erzeugen");
    }

    /// <summary>Vertragskontext-Bindung: Wurde das Regelwerk nach dem Persistieren der Session
    /// geändert, darf die alte Konversation nicht per session/load fortgesetzt werden — sie trüge
    /// den veränderten oder entfernten Vertragskontext persistent weiter. Der Host baut kontrolliert
    /// neu auf und verankert den wirksamen Stand. Umgekehrt bleibt die Session bei unverändertem
    /// Regelwerk ladbar (abgedeckt durch den Neustart-Test oben).</summary>
    [Fact]
    public async Task Session_ShouldNotLoad_WhenRulebookChangedSinceSessionPersisted()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-vor-regelwerkwechsel");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Zustellung vor dem Regelwerkwechsel");
        var persistedId = await harness.GetPersistedSessionIdAsync();
        persistedId.Should().NotBeNullOrWhiteSpace();
        await harness.Manager.DisposeAsync();

        // Regelwerkänderung zwischen den Anwendungsläufen: Der Fingerabdruck der persistierten
        // Session weicht nun vom wirksamen Vertragskontext ab.
        await harness.SetGlobalPromptAsync("GEAENDERTES-REGELWERK-42");

        var backend2 = new FakeOrchestrationAgentBackend(harness.AgentStore);
        var manager2 = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            harness.McpServer,
            new FixedOrchestrationAgentBackendFactory(backend2),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-test-fp-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120));
        await using (manager2)
        {
            await manager2.RestoreSessionsAsync(TestContext.Current.CancellationToken);
            await OrchestrationSessionHarness.WaitForAsync(
                () => backend2.Prompts.Count >= 1, "Initialprompt nach dem kontrollierten Neuaufbau");

            backend2.LoadSessionCount.Should().Be(0, "die Konversation mit dem alten Vertragskontext wird nicht geladen");
            backend2.NewSessionCount.Should().BeGreaterThanOrEqualTo(1, "stattdessen wird kontrolliert neu aufgebaut");
            var initial = backend2.Prompts.First().Prompt;
            initial.Should().Contain("GEAENDERTES-REGELWERK-42", "der wirksame Regelwerkstand wird verankert");
            initial.Should().NotContain("Harness-Regelwerk", "der frühere Vertragskontext wirkt nicht fort");
            var newPersistedId = await harness.GetPersistedSessionIdAsync();
            newPersistedId.Should().NotBe(persistedId, "die neue Session ersetzt die Bindung der alten");
        }
    }

    /// <summary>Revokations-Monotonie (R2): Wird die Steuerungsgrundlage entzogen und anschließend
    /// mit einem gegenüber dem revozierten Stand identischen Regelwerk wiederhergestellt, darf die
    /// alte, revozierte Konversation niemals per session/load wieder aufgenommen werden — sie trüge
    /// ihren gesamten akkumulierten, potenziell injizierten Kontext weiter. Die vor dem Teardown
    /// durable geschriebene Tombstone-Nonce im persistierten Fingerabdruck erzwingt den
    /// kontrollierten Neuaufbau unabhängig vom wiederhergestellten Regelwerktext.</summary>
    [Fact]
    public async Task Session_ShouldNotResumeRevokedConversation_WhenIdenticalRulebookRestoredAfterRevocation()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-vor-entzug");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Zustellung unter der regelwerkverankerten Session");
        var persistedId = await harness.GetPersistedSessionIdAsync();
        persistedId.Should().NotBeNullOrWhiteSpace();

        // Entzug der Steuerungsgrundlage im laufenden Betrieb: Das Projekt wird deaktiviert;
        // die regelwerkverankerte Session muss kontrolliert enden (Schleifenintervall 120 ms).
        await harness.SetSmartOrchestrationEnabledAsync(false);
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var waitScope = harness.Provider.CreateScope();
                var waitDb = waitScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                return await waitDb.ProjectOrchestrationAuditEntries.AsNoTracking()
                    .AnyAsync(x => x.ProjectId == harness.ProjectId && x.Outcome.StartsWith("session-contract-revoked"), TestContext.Current.CancellationToken);
            },
            "Revokations-Audit nach dem Entzug der Steuerungsgrundlage");

        // R3: Der Revokations-Auditeintrag identifiziert die beendete Session — der Schlüssel wird
        // vor dem Teardown gesichert statt nach dem Geräumt-Werden des Sessionzustands leer zu bleiben.
        using (var auditScope = harness.Provider.CreateScope())
        {
            var auditDb = auditScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var revocation = await auditDb.ProjectOrchestrationAuditEntries.AsNoTracking()
                .SingleAsync(x => x.ProjectId == harness.ProjectId && x.Outcome.StartsWith("session-contract-revoked"), TestContext.Current.CancellationToken);
            revocation.SessionId.Should().NotBeNullOrWhiteSpace("der Auditeintrag muss die revozierte Session identifizieren");
        }

        // Der persistierte Fingerabdruck ist monoton invalidiert: ein Tombstone, der mit keinem
        // berechneten Fingerabdruck mehr kollidieren kann — auch nicht bei identischem Regelwerk.
        using (var fingerprintScope = harness.Provider.CreateScope())
        {
            var fingerprintDb = fingerprintScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var fingerprint = await fingerprintDb.Projects.AsNoTracking()
                .Where(x => x.Id == harness.ProjectId)
                .Select(x => x.OrchestrationSessionFingerprint)
                .SingleAsync(TestContext.Current.CancellationToken);
            fingerprint.Should().StartWith("revoked-nonce:", "die Revokation invalidiert den Fingerabdruck monoton und sichtbar");
        }

        // Wiederherstellung mit identischem Regelwerk (der globale Harness-Regelwerktext blieb
        // unverändert): Ohne die monotone Invalidierung ergäbe der reine Inhaltshash exakt denselben
        // Fingerabdruck und die revozierte Konversation würde wieder aufgenommen.
        await harness.SetSmartOrchestrationEnabledAsync(true);
        await harness.IngestEventAsync("ev-nach-wiederherstellung");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
            "Zustellung nach der Reaktivierung");

        harness.Backend.LoadSessionCount.Should().Be(0,
            "die alte, revozierte Konversation wird trotz identischem Regelwerk niemals wieder aufgenommen");
        harness.Backend.NewSessionCount.Should().Be(2,
            "beide Starts bauen kontrolliert neu auf");
        var newPersistedId = await harness.GetPersistedSessionIdAsync();
        newPersistedId.Should().NotBe(persistedId, "die neue Session ersetzt die Bindung der revozierten");

        using var verifyScope = harness.Provider.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var outcomes = await verifyDb.ProjectOrchestrationAuditEntries.AsNoTracking()
            .Where(x => x.ProjectId == harness.ProjectId)
            .Select(x => x.Outcome)
            .ToListAsync(TestContext.Current.CancellationToken);
        outcomes.Should().Contain(x => x.StartsWith("session-fingerprint-mismatch"),
            "der Neuaufbau nach der Wiederherstellung ist der belegte Fingerabdruck-Mismatch-Pfad");
    }

    /// <summary>Eine nicht ladbare Session führt zum kontrollierten Neuaufbau: neue Session,
    /// neue persistierte SessionId, Neuaufbau-Initialprompt mit Wiederherstellungsanweisung.</summary>
    [Fact]
    public async Task Session_ShouldRebuildControlled_WhenSessionNotLoadable()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        // Simuliert eine frühere Session, die dem Agenten nicht mehr ladbar ist (z. B. nach
        // CLI-Update oder beschädigtem COPILOT_HOME): persistiert, aber im Fake unbekannt.
        await harness.SetPersistedSessionIdAsync("veraltete-session-id");
        await harness.IngestEventAsync("ev-nach-neuaufbau");

        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Zustellung nach dem Neuaufbau");

        harness.Backend.NewSessionCount.Should().Be(1, "der Neuaufbau erzeugt genau eine neue Session");
        var newPersisted = await harness.GetPersistedSessionIdAsync();
        newPersisted.Should().NotBeNullOrWhiteSpace().And.NotBe("veraltete-session-id",
            "die neue SessionId wird am Projekt persistiert");
        var initial = harness.Backend.Prompts.First().Prompt;
        initial.Should().Contain("Kontrollierter Neuaufbau");
        initial.Should().Contain("Verarbeitungsstand");
    }

    /// <summary>Ein Fehler beim frischen Session-Neuaufbau (z. B. verbindlicher Mode kann nicht
    /// etabliert werden) wird als sichtbarer Session-Fehler geführt und nicht in enger Schleife
    /// wiederholt: Der Host zählt den Fehler, schreibt einen Verlaufseintrag und hält den Backoff ein.</summary>
    [Fact]
    public async Task Session_ShouldExposeBackoffError_WhenFreshSessionSetupFails()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        harness.Backend.FailNewSessionCount = 1;
        await harness.IngestEventAsync("ev-neuaufbau-fehler");

        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.GetRuntimeSnapshot(harness.ProjectId)?.ConsecutiveFailureCount >= 1,
            "sichtbarer Session-Fehler nach fehlgeschlagenem Neuaufbau");
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var waitScope = harness.Provider.CreateScope();
                var waitDb = waitScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                return await waitDb.ProjectOrchestrationTranscriptEntries.AsNoTracking()
                    .AnyAsync(x => x.ProjectId == harness.ProjectId && x.EntryType == "error" && x.Text.Contains("Simulierter Fehler beim verbindlichen Mode-Neuaufbau"), TestContext.Current.CancellationToken);
            },
            "geheimnisfreier Verlaufseintrag des Neuaufbaufehlers");
        var snapshot = harness.Manager.GetRuntimeSnapshot(harness.ProjectId);
        snapshot.Should().NotBeNull();
        snapshot!.LastUnhandledError.Should().Contain("Simulierter Fehler beim verbindlichen Mode-Neuaufbau");
        snapshot.CurrentActivity.Should().Contain("Fehlerhaft");

        using var verifyScope = harness.Provider.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var transcript = await verifyDb.ProjectOrchestrationTranscriptEntries.AsNoTracking()
            .Where(x => x.ProjectId == harness.ProjectId)
            .ToListAsync(TestContext.Current.CancellationToken);
        transcript.Should().Contain(x => x.EntryType == "error" && x.Text.Contains("Simulierter Fehler beim verbindlichen Mode-Neuaufbau"),
            "der Neuaufbaufehler ist im geheimnisfreien Session-Verlauf sichtbar");

        harness.Backend.NewSessionCount.Should().Be(1);
        await Task.Delay(TimeSpan.FromMilliseconds(1200), TestContext.Current.CancellationToken);
        harness.Backend.NewSessionCount.Should().Be(1, "der konfigurierte Backoff verhindert eine enge Fehlerschleife");
    }

    /// <summary>Der kontrollierte Moduswechsel bricht einen laufenden Turn niemals ab: Er wird
    /// vollständig beendet, während niemals zugestellte Restereignisse nicht mehr orchestriert
    /// werden. Danach endet die Session kontrolliert; Übergangszustand und SessionId werden
    /// persistent zurückgesetzt.</summary>
    [Fact]
    public async Task Session_ShouldDrainInflightTurnOnly_DuringControlledCompletion()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        var turnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (IsBatchPrompt(context.Prompt) && context.Prompt.Contains("ev-laufend-beim-wechsel"))
                await turnGate.Task;
        };

        await harness.IngestEventAsync("ev-laufend-beim-wechsel");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-laufend-beim-wechsel")),
            "Beginn des beim Moduswechsel laufenden Turns");
        var copilotPluginRoot = Softwareschmiede.Infrastructure.Orchestration.OrchestrationSessionRootLayout.GetPluginSessionRoot(harness.SessionRootPath, "github-copilot-cli");
        Directory.CreateDirectory(copilotPluginRoot);
        File.WriteAllText(Path.Combine(copilotPluginRoot, "copilot-home-state.json"), "{}");

        // Das zweite Ereignis wurde noch niemals zugestellt. Es gehört damit nicht zum
        // kontrollierten Drain und muss für die klassische Nachverfolgung durable liegen bleiben.
        await harness.IngestEventAsync("ev-niemals-zugestellt");
        var affected = await harness.Manager.BeginControlledCompletionAsync(TestContext.Current.CancellationToken);
        affected.Should().Be(1);

        turnGate.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var scope = harness.Provider.CreateScope();
                var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
                return await projectService.GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken)
                    == ProjectOrchestrationTransitionState.None;
            },
            "persistentes Ende des kontrollierten Abschlusses");

        var states = await harness.GetProcessingStateAsync();
        states.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed).Should().Be(1,
            "nur der bereits begonnene Turn wird kontrolliert zu Ende verarbeitet");
        states.GetValueOrDefault(ProjectOrchestrationEventStatus.Pending).Should().Be(1,
            "das niemals zugestellte Ereignis bleibt durable vorgehalten statt verworfen oder nachträglich orchestriert zu werden");
        harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt))
            .Should().NotContain(p => p.Prompt.Contains("ev-niemals-zugestellt"),
                "Recovery-only schließt neue Pending-Ereignisse im kontrollierten Abschluss aus");
        (await harness.GetPersistedSessionIdAsync()).Should().BeNull(
            "die Orchestrierungssession endet nach dem Drain und hinterlässt keine halbe Aktivierung");
        await OrchestrationSessionHarness.WaitForAsync(
            () => !Directory.Exists(copilotPluginRoot),
            "Entfernung des plugin-eigenen Copilot-Sessionroots nach dem kontrollierten Session-Ende");
    }

    /// <summary>Der kontrollierte Copilot-Abschluss löscht ausschließlich den plugin-eigenen
    /// Copilot-Teilbaum: Ein beim Pluginwechsel bewusst erhaltener Devin-Bestand unterhalb von
    /// plugins/devin-acp gehört nicht zum Lebenszyklus der beendeten Copilot-Session und muss
    /// vollständig erhalten bleiben.</summary>
    [Fact]
    public async Task Session_ControlledCopilotCompletion_PreservesForeignDevinPluginSubtree()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-vor-abschluss");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "erste Zustellung unter Copilot");

        // Bestand eines früheren Devin-Lebenszyklus im selben Projektcontainer, der beim
        // Pluginwechsel zurück zu Copilot bewusst erhalten blieb.
        var devinPluginRoot = Softwareschmiede.Infrastructure.Orchestration.OrchestrationSessionRootLayout.GetPluginSessionRoot(harness.SessionRootPath, "devin-acp");
        var devinHome = Directory.CreateDirectory(Path.Combine(devinPluginRoot, "home"));
        File.WriteAllText(Path.Combine(devinHome.FullName, "agent-fingerprint.json"), """{"fingerprint":"devin-altbestand"}""");
        var copilotPluginRoot = Softwareschmiede.Infrastructure.Orchestration.OrchestrationSessionRootLayout.GetPluginSessionRoot(harness.SessionRootPath, "github-copilot-cli");

        var affected = await harness.Manager.BeginControlledCompletionAsync(TestContext.Current.CancellationToken);
        affected.Should().Be(1);
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var scope = harness.Provider.CreateScope();
                var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
                return await projectService.GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken)
                    == ProjectOrchestrationTransitionState.None;
            },
            "persistentes Ende des kontrollierten Abschlusses");

        await OrchestrationSessionHarness.WaitForAsync(
            () => !Directory.Exists(copilotPluginRoot),
            "der plugin-eigene Copilot-Teilbaum der beendeten Session wird entfernt");
        File.Exists(Path.Combine(devinHome.FullName, "agent-fingerprint.json")).Should().BeTrue(
            "der pluginfremde Devin-Bestand bleibt beim kontrollierten Copilot-Abschluss vollständig erhalten");
        Directory.Exists(devinPluginRoot).Should().BeTrue();
    }

    /// <summary>Nach einem Anwendungsneustart wird ein persistenter Completing-Zustand auch im
    /// klassischen Modus als Drain-Host wiederhergestellt. Ohne früher zugestellte Restverarbeitung
    /// endet er sofort kontrolliert, startet keine Agentensession und bildet keine neue Batch.</summary>
    [Fact]
    public async Task Restore_ShouldCompletePersistentDrainInClassicMode_WithoutStartingAgentForNewPendingEvents()
    {
        await using var harness = new OrchestrationSessionHarness();
        // Bewusst kein EnableSmartOrchestrationAsync: Der Modus ist bereits klassisch, wie nach
        // dem persistierten Rückwechsel und einem anschließenden Prozessneustart.
        await harness.IngestEventAsync("ev-nach-neustart-nicht-orchestrieren");
        using (var scope = harness.Provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                .SetTransitionStateAsync(harness.ProjectId, ProjectOrchestrationTransitionState.Completing, TestContext.Current.CancellationToken);
        }

        await harness.Manager.RestoreSessionsAsync(TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var verifyScope = harness.Provider.CreateScope();
                return await verifyScope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>()
                    .GetTransitionStateAsync(harness.ProjectId, TestContext.Current.CancellationToken) == ProjectOrchestrationTransitionState.None;
            },
            "kontrolliertes Ende des wiederhergestellten Drain-Zustands");
        harness.Backend.NewSessionCount.Should().Be(0,
            "ohne früher zugestellte Verarbeitung wird keine Agentensession nur zum sofortigen Beenden gestartet");
        harness.Backend.Prompts.Should().BeEmpty();
        (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Pending)
            .Should().Be(1, "das niemals zugestellte Ereignis bleibt durable für die klassische Nachverfolgung erhalten");
        (await harness.GetPersistedSessionIdAsync()).Should().BeNull();
    }

    /// <summary>Die Pause unterbindet neue Zustellungen, zerstört aber keine laufende
    /// Verarbeitung; nach dem Pausenende werden vorgehaltene und neue Ereignisse gebündelt
    /// als ein Batch zugestellt.</summary>
    [Fact]
    public async Task Session_ShouldRespectPause_AndDeliverBundledAfterwards()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();

        // Der erste Turn wird gezielt offen gehalten, um die Pause mitten in der Verarbeitung zu setzen.
        var turnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (IsBatchPrompt(context.Prompt) && context.Prompt.Contains("ev-laufend"))
                await turnGate.Task;
        };

        await harness.IngestEventAsync("ev-laufend");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt)),
            "Beginn des ersten Batch-Turns");

        // Mitten im laufenden Turn: Pause setzen und weitere Ereignisse aufnehmen.
        await harness.SetPausedAsync(true);
        await harness.IngestEventAsync("ev-waehrend-pause-1");
        await harness.IngestEventAsync("ev-waehrend-pause-2");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        // In Verarbeitung befindliches wird zu Ende verarbeitet.
        turnGate.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Abschluss des laufenden Batches trotz Pause");

        // Während der Pause wird nichts Neues zugestellt (durable vorgehalten).
        await Task.Delay(700, TestContext.Current.CancellationToken);
        harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt))
            .Should().NotContain(p => p.Prompt.Contains("ev-waehrend-pause-1"),
                "während der Pause wird nichts zugestellt");
        (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Pending)
            .Should().Be(2, "die neuen Ereignisse bleiben durable vorgehalten");

        // Nach dem Pausenende werden beide gebündelt als ein Batch zugestellt.
        await harness.SetPausedAsync(false);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 3,
            "gebündelte Zustellung nach dem Pausenende");
        var bundle = harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt)).First(p => p.Prompt.Contains("ev-waehrend-pause-1")).Prompt;
        bundle.Should().Contain("ev-waehrend-pause-2", "vorgehaltene und neue Ereignisse werden gebündelt zugestellt");
    }

    /// <summary>Queue-Semantik: Ein laufender Agenten-Turn wird niemals unbestimmt unterbrochen —
    /// die nächste Zustellung erfolgt erst nach dem Turn-Ende.</summary>
    [Fact]
    public async Task Session_ShouldNeverInterruptRunningTurn()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        var turnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (IsBatchPrompt(context.Prompt) && context.Prompt.Contains("ev-turn-1"))
                await turnGate.Task;
        };

        await harness.IngestEventAsync("ev-turn-1");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-turn-1")),
            "Beginn des ersten Turns");

        // Während des offenen Turns treffen weitere Ereignisse ein.
        await harness.IngestEventAsync("ev-turn-2");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await Task.Delay(600, TestContext.Current.CancellationToken);
        harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt))
            .Should().NotContain(p => p.Prompt.Contains("ev-turn-2"),
                "kein Prompt darf den laufenden Turn unterbrechen");

        turnGate.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-turn-2")),
            "sequenzierte Zustellung nach dem Turn-Ende");
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
            "beide Ereignisse abgeschlossen");

        // Reihenfolge: ev-turn-1 ist im ersten Batch-Prompt, ev-turn-2 erst danach.
        var ordered = harness.Backend.Prompts.Where(p => IsBatchPrompt(p.Prompt)).ToArray();
        ordered[0].Prompt.Should().Contain("ev-turn-1");
        ordered[1].Prompt.Should().Contain("ev-turn-2");
    }

    /// <summary>Eine nicht quittierte Zustellung stellt die Ereignisse wieder vor; nach der
    /// Recovery erfolgt die Zustellung erneut und endet im Abschluss.</summary>
    [Fact]
    public async Task Session_ShouldRequeueEvents_WhenDeliveryNotAcknowledged()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        var failures = 1;
        harness.Backend.PromptHandler = context =>
        {
            if (failures > 0 && IsBatchPrompt(context.Prompt))
            {
                failures--;
                throw new System.Net.Http.HttpRequestException("simulierter Verbindungsabbruch");
            }

            return Task.CompletedTask;
        };
        await harness.IngestEventAsync("ev-quittierung");

        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Zustellung nach der Recovery", timeoutMilliseconds: 30000);
        harness.Backend.Prompts.Count(p => IsBatchPrompt(p.Prompt)).Should().BeGreaterThanOrEqualTo(2,
            "die erste nicht quittierte Zustellung wird nach dem kontrollierten Neustart wiederholt");
    }

    /// <summary>Zwischenprompts werden durable in FIFO-Reihenfolge asynchron zugestellt, niemals
    /// mitten im laufenden Ereignis-Turn; der kuratierte Verlauf enthält Anwender- und Agentenbeiträge.</summary>
    [Fact]
    public async Task Session_ShouldDeliverUserPrompts_AfterTurnEnd_InFifoAndPersistTranscript()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        harness.Backend.EmitAgentResponseUpdates = true;
        var turnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (IsBatchPrompt(context.Prompt) && context.Prompt.Contains("ev-turn-blocker"))
                await turnGate.Task;
        };

        await harness.IngestEventAsync("ev-turn-blocker");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains("ev-turn-blocker")),
            "Beginn des blockierenden Ereignis-Turns");

        var firstId = await harness.IngestUserPromptAsync("ZWISCHENPROMPT-ALPHA");
        var secondId = await harness.IngestUserPromptAsync("ZWISCHENPROMPT-BETA");
        await Task.Delay(500, TestContext.Current.CancellationToken);
        harness.Backend.Prompts.Should().NotContain(p => p.Prompt.Contains("ZWISCHENPROMPT-ALPHA"),
            "ein Zwischenprompt darf den laufenden Ereignis-Turn nicht unterbrechen");

        turnGate.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var scope = harness.Provider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                return await db.ProjectOrchestrationUserPrompts.CountAsync(x =>
                    (x.Id == firstId || x.Id == secondId) && x.Status == ProjectOrchestrationUserPromptStatus.Completed,
                    TestContext.Current.CancellationToken) == 2;
            },
            "beide Zwischenprompts durable abgeschlossen");

        var orderedPrompts = harness.Backend.Prompts.Select(x => x.Prompt).ToArray();
        var batchIndex = Array.FindIndex(orderedPrompts, x => x.Contains("ev-turn-blocker", StringComparison.Ordinal));
        var alphaIndex = Array.FindIndex(orderedPrompts, x => x.Contains("ZWISCHENPROMPT-ALPHA", StringComparison.Ordinal));
        var betaIndex = Array.FindIndex(orderedPrompts, x => x.Contains("ZWISCHENPROMPT-BETA", StringComparison.Ordinal));
        batchIndex.Should().BeGreaterThanOrEqualTo(0);
        alphaIndex.Should().BeGreaterThan(batchIndex, "der erste Zwischenprompt folgt erst nach dem quittierten Ereignis-Turn");
        betaIndex.Should().BeGreaterThan(alphaIndex, "die FIFO-Reihenfolge der Zwischenprompts bleibt erhalten");
        orderedPrompts[alphaIndex].Should().Contain("Stelle keine Rückfragen")
            .And.Contain("nicht interaktiv", "die Nichtinteraktivitätsregel bleibt im übertragenen Zwischenprompt erhalten");

        using var verifyScope = harness.Provider.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var transcript = await verifyDb.ProjectOrchestrationTranscriptEntries.AsNoTracking()
            .Where(x => x.ProjectId == harness.ProjectId)
            .OrderBy(x => x.TimestampUtc)
            .ToListAsync(TestContext.Current.CancellationToken);
        transcript.Should().Contain(x => x.EntryType == "user" && x.Text.Contains("ZWISCHENPROMPT-ALPHA"),
            "der Anwenderbeitrag wird im Session-Verlauf sichtbar");
        transcript.Should().Contain(x => x.EntryType == "agent" && x.Text.Contains("Test-Agent"),
            "synthetische Agentenantworten werden kuratiert durable persistiert");
        transcript.Should().Contain(x => x.EntryType == "event" && x.BatchId != null,
            "kuratierte Ereigniseinträge bleiben batchkorreliert");
    }

    /// <summary>Dedizierter Integrationsnachweis des Zustell-/Lösch-Wettlaufs: Gewinnt die
    /// Pending-only-Löschung vor dem Host-Claim, wird der Prompt niemals zugestellt; gewinnt der
    /// atomare Host-Claim zuerst, meldet dieselbe Löschung ehrlich <see langword="false"/> und
    /// entfernt die bereits begonnene Zustellung nicht. Der Test nutzt einen gehaltenen Ereignis-Turn
    /// und anschließend einen gehaltenen Zwischenprompt-Turn, sodass beide Reihenfolgen ohne
    /// UI-Schicht gegen dieselbe SQLite-Datei nachgewiesen werden.</summary>
    [Fact]
    public async Task Session_UserPromptDeleteRace_ShouldBeAtomicInEitherOrder()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        const string blockerEventKey = "ev-loesch-wettlauf-blocker";
        const string deletedBeforeClaimText = "ZWISCHENPROMPT-GELOESCHT-VOR-CLAIM";
        const string claimedBeforeDeleteText = "ZWISCHENPROMPT-CLAIM-VOR-LOESCHUNG";
        var blockerTurnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var claimedTurnGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var claimedTurnStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid claimedPromptId = Guid.Empty;
        bool? deleteResultDuringClaimedTurn = null;
        bool? rowExistsDuringClaimedTurn = null;
        ProjectOrchestrationUserPromptStatus? observedStatusDuringClaimedTurn = null;

        harness.Backend.PromptHandler = async context =>
        {
            if (IsBatchPrompt(context.Prompt) && context.Prompt.Contains(blockerEventKey, StringComparison.Ordinal))
            {
                await blockerTurnGate.Task;
                return;
            }

            if (!context.Prompt.Contains(claimedBeforeDeleteText, StringComparison.Ordinal))
                return;

            // Der Host hat diesen Prompt bereits atomar von Pending auf Processing gehoben,
            // bevor session/prompt im Backend beginnt. Genau in diesem gehaltenen Zustellungsfenster
            // läuft hier die konkurrierende Pending-only-Löschung gegen dieselbe SQLite-Datei.
            using var raceScope = harness.Provider.CreateScope();
            var raceDb = raceScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var userPrompts = new ProjectOrchestrationUserPromptService(
                raceDb,
                raceScope.ServiceProvider.GetRequiredService<AppSettingService>(),
                harness.Manager);
            deleteResultDuringClaimedTurn = await userPrompts.DeletePendingAsync(
                harness.ProjectId, claimedPromptId, TestContext.Current.CancellationToken);
            var claimedRow = await raceDb.ProjectOrchestrationUserPrompts.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == claimedPromptId, TestContext.Current.CancellationToken);
            rowExistsDuringClaimedTurn = claimedRow is not null;
            observedStatusDuringClaimedTurn = claimedRow?.Status;
            claimedTurnStarted.TrySetResult();
            await claimedTurnGate.Task;
        };

        await harness.IngestEventAsync(blockerEventKey);
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Any(p => IsBatchPrompt(p.Prompt) && p.Prompt.Contains(blockerEventKey, StringComparison.Ordinal)),
            "Beginn des gehaltenen Blocker-Turns");

        using var scope = harness.Provider.CreateScope();
        var enqueueService = new ProjectOrchestrationUserPromptService(
            scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>(),
            scope.ServiceProvider.GetRequiredService<AppSettingService>(),
            harness.Manager);
        var deletedBeforeClaim = await enqueueService.EnqueueAsync(
            harness.ProjectId, deletedBeforeClaimText, TestContext.Current.CancellationToken);
        var claimedBeforeDelete = await enqueueService.EnqueueAsync(
            harness.ProjectId, claimedBeforeDeleteText, TestContext.Current.CancellationToken);
        claimedPromptId = claimedBeforeDelete.Id;

        // Erste Wettlaufseite: Der noch wartende FIFO-Eintrag wird physisch gelöscht, bevor der
        // Host nach dem blockierenden Turn überhaupt wieder eine Auswahl treffen kann.
        (await enqueueService.DeletePendingAsync(
            harness.ProjectId, deletedBeforeClaim.Id, TestContext.Current.CancellationToken)).Should().BeTrue(
                "ein noch wartender Prompt gewinnt die Löschung vor jedem Host-Claim");

        blockerTurnGate.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            () => claimedTurnStarted.Task.IsCompleted,
            "Beginn des geclaimten Zwischenprompt-Turns");
        claimedTurnGate.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var verifyScope = harness.Provider.CreateScope();
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                return await verifyDb.ProjectOrchestrationUserPrompts.AsNoTracking()
                    .AnyAsync(x => x.Id == claimedBeforeDelete.Id && x.Status == ProjectOrchestrationUserPromptStatus.Completed,
                        TestContext.Current.CancellationToken);
            },
            "Abschluss des bereits geclaimten Zwischenprompts");

        deleteResultDuringClaimedTurn.Should().BeFalse(
            "die Pending-only-Löschung verliert ehrlich gegen den bereits erfolgten atomaren Host-Claim");
        rowExistsDuringClaimedTurn.Should().BeTrue(
            "die verlorene Löschung entfernt die bereits begonnene Zustellung nicht physisch");
        observedStatusDuringClaimedTurn.Should().Be(ProjectOrchestrationUserPromptStatus.Processing,
            "der Wettlauf wurde nachweislich im geclaimten Zustellungsfenster ausgeführt");

        using var finalScope = harness.Provider.CreateScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await finalDb.ProjectOrchestrationUserPrompts.AsNoTracking()
            .AnyAsync(x => x.Id == deletedBeforeClaim.Id, TestContext.Current.CancellationToken)).Should().BeFalse(
                "die erfolgreiche Pending-Löschung bleibt durable physisch");
        harness.Backend.Prompts.Should().NotContain(
            x => x.Prompt.Contains(deletedBeforeClaimText, StringComparison.Ordinal),
            "der vor dem Claim gelöschte Prompt wird niemals an den Agenten zugestellt");
        harness.Backend.Prompts.Should().Contain(
            x => x.Prompt.Contains(claimedBeforeDeleteText, StringComparison.Ordinal),
            "der geclaimte Prompt wurde tatsächlich zugestellt — die false-Meldung ist daher ehrlich");
    }

    /// <summary>Die projektbezogene Pause hält auch Benutzer-Zwischenprompts zurück; nach dem
    /// Pausenende werden sie ohne neue Ereignisse asynchron zugestellt.</summary>
    [Fact]
    public async Task Session_ShouldHoldUserPromptsDuringPause_AndDeliverAfterResume()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        await harness.IngestEventAsync("ev-session-start");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "aktive Session nach erster Ereigniszustellung");

        await harness.SetPausedAsync(true);
        var promptId = await harness.IngestUserPromptAsync("ZWISCHENPROMPT-PAUSE");
        await Task.Delay(700, TestContext.Current.CancellationToken);
        harness.Backend.Prompts.Should().NotContain(p => p.Prompt.Contains("ZWISCHENPROMPT-PAUSE"),
            "die Pause unterbindet neue Zwischenprompt-Zustellungen");

        await harness.SetPausedAsync(false);
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                using var scope = harness.Provider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                return await db.ProjectOrchestrationUserPrompts
                    .AnyAsync(x => x.Id == promptId && x.Status == ProjectOrchestrationUserPromptStatus.Completed,
                        TestContext.Current.CancellationToken);
            },
            "Zustellung des vorgehaltenen Zwischenprompts nach dem Pausenende");
    }
}
