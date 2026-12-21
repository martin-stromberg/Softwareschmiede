using FluentAssertions;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Vollautomatisierte Nachweise der Verarbeitungskontinuität (Schritt 4):
/// Turn-Überwachung mit Timeout (Reproduktion des 19-Minuten-Schadens), Härtung des
/// Fehlerbehandlungs-/Cleanup-Pfads gegen den stillen Host-Tod, periodischer Watchdog für
/// liegengebliebene durable Arbeit und turn-blockierte Hosts, Eskalation dauerhaft erfolgloser
/// Wiederbelebung als verwertbare Anwender-Meldung sowie Vorrang der Schalter-Gates unter
/// Watchdog-Bedienung.</summary>
public sealed class ProjectOrchestrationHostContinuityTests
{
    private static bool IsBatchPrompt(string prompt) => prompt.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal);

    /// <summary>AK3 — der 19-Minuten-Erprobungsschaden als reproduzierter Testfall: Der Agent
    /// hängt im ersten Batch-Turn nicht-kooperativ (kehrt nie zurück und beachtet auch das
    /// Abbruchtoken nicht — exakt der Schadensfall). Nach der injizierten Turn-Frist wird der
    /// Turn kontrolliert beendet, die Session neu aufgebaut und der Batch mit Unsicherheitsmarker
    /// erneut zugestellt; die Folgeverarbeitung ist nicht unbegrenzt blockiert und schließt
    /// nach der Gesundung des Agenten vollständig ab.</summary>
    [Fact]
    public async Task TurnTimeout_ShouldEndHangingTurn_AndRebuildSessionWithUncertaintyMarker()
    {
        await using var harness = new OrchestrationSessionHarness(turnTimeout: TimeSpan.FromSeconds(1));
        harness.Manager.HostMinimumErrorBackoffOverride = TimeSpan.FromMilliseconds(150);
        await harness.EnableSmartOrchestrationAsync();

        var batchInvocations = 0;
        var hangFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (!IsBatchPrompt(context.Prompt))
                return;
            if (Interlocked.Increment(ref batchInvocations) == 1)
            {
                // Nicht-kooperativer Turn-Hänger: Der Agent lebt, quittiert aber nie das
                // Turn-Ende und beachtet auch das Abbruchtoken nicht — der 19-Minuten-Schaden.
                await Task.Delay(TimeSpan.FromSeconds(90));
                hangFinished.TrySetResult();
            }
        };

        await harness.IngestEventAsync("ev-haengender-turn");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Abschluss des zunächst gehängten Ereignisses nach Turn-Timeout und Neuaufbau",
            timeoutMilliseconds: 30000);

        harness.Backend.Launches.Count.Should().BeGreaterThanOrEqualTo(2,
            "der hängende Turn endet im kontrollierten Session-Neuaufbau statt unbegrenzt zu blockieren");
        var batchPrompts = harness.Backend.Prompts.Select(x => x.Prompt).Where(IsBatchPrompt).ToArray();
        batchPrompts.Length.Should().BeGreaterThanOrEqualTo(2, "die nicht quittierte Zustellung wird wieder vorgehalten und erneut zugestellt");
        batchPrompts.Skip(1).Should().OnlyContain(p => p.Contains("möglicherweise bereits") || p.Contains("teilweise verarbeitet"),
            "die Wiederzustellung trägt den verbindlichen Unsicherheits-/Recovery-Hinweis");

        // Kein unbegrenztes Blockieren der Folgezustellungen: Ein weiteres Ereignis wird
        // anschließend zügig verarbeitet.
        await harness.IngestEventAsync("ev-folgeereignis");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 2,
            "Abschluss des Folgeereignisses — die Zustellkette ist nicht dauerhaft blockiert");
    }

    /// <summary>AK3-Gegenprobe: Ein gesunder Turn innerhalb der Frist bleibt vollständig
    /// ungestört — das Timeout verändert das Normalverhalten nicht.</summary>
    [Fact]
    public async Task TurnTimeout_ShouldNotDisturb_HealthyTurnsWithinTheDeadline()
    {
        await using var harness = new OrchestrationSessionHarness(turnTimeout: TimeSpan.FromSeconds(30));
        await harness.EnableSmartOrchestrationAsync();

        harness.Backend.PromptHandler = async context =>
        {
            if (IsBatchPrompt(context.Prompt))
                await Task.Delay(150, context.CancellationToken);
        };

        await harness.IngestEventAsync("ev-gesunder-turn");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Abschluss des gesunden Turns innerhalb der Frist");
        harness.Backend.Launches.Should().HaveCount(1, "ein gesunder Turn löst keinen Neuaufbau aus");
    }

    /// <summary>AK2 — Catch-Block-Escape: Der Zustellfehler führt in die Fehlerbehandlung; der
    /// testseitig injizierte Ausfall des Cleanup-/Transcript-Teilschritts (z. B. ein
    /// lock-konkurrenzierter Datenbankzugriff) darf die Schleife nicht lautlos beenden.
    /// Der angekündigte kontrollierte Neustart erfolgt tatsächlich: Das Ereignis wird
    /// anschließend verarbeitet — wäre der Host still gestorben, bliebe es für immer offen.</summary>
    [Fact]
    public async Task ErrorCleanupFailure_ShouldNotKillHostLoop_ControlledRestartStillHappens()
    {
        var transcriptFailureArmed = true;
        Func<string, Task> cleanupHook = step =>
        {
            if (step == "transcript-after-error" && transcriptFailureArmed)
            {
                transcriptFailureArmed = false;
                throw new InvalidOperationException("Simulierter Cleanup-Fehler: database is locked.");
            }
            return Task.CompletedTask;
        };
        await using var harness = new OrchestrationSessionHarness(hostCleanupFailureHook: cleanupHook);
        harness.Manager.HostMinimumErrorBackoffOverride = TimeSpan.FromMilliseconds(150);
        await harness.EnableSmartOrchestrationAsync();

        var batchInvocations = 0;
        harness.Backend.PromptHandler = context =>
        {
            if (!IsBatchPrompt(context.Prompt))
                return Task.CompletedTask;
            if (Interlocked.Increment(ref batchInvocations) == 1)
                throw new InvalidOperationException("Simulierter Zustellfehler des ersten Batch-Turns.");
            return Task.CompletedTask;
        };

        await harness.IngestEventAsync("ev-cleanup-escape");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Abschluss trotz gefailter erster Zustellung UND gefailtem Cleanup-Teilschritt",
            timeoutMilliseconds: 30000);

        harness.Manager.ActiveHostCount.Should().Be(1, "die Host-Schleife lebt nach dem Cleanup-Fehler weiter");
    }

    /// <summary>AK4-Kern: Ein durable eingespeistes Ereignis wird ohne jedes externe
    /// Anschubs-Ereignis allein durch den periodischen Watchdog-Rescan verarbeitet —
    /// der Normalfall „Benachrichtigung verloren/Host tot, kein neues Ereignis".</summary>
    [Fact]
    public async Task Watchdog_ShouldProcessDurableWork_WithoutAnyExternalEvent()
    {
        await using var harness = new OrchestrationSessionHarness(watchdogInterval: TimeSpan.FromMilliseconds(150));
        await harness.EnableSmartOrchestrationAsync();

        // Bewusst KEIN NotifyEventIngestedAsync: Die Benachrichtigung ist verloren gegangen
        // (bzw. der Host war tot); nur der Watchdog darf die Verarbeitung wieder anstoßen.
        await harness.IngestEventAsync("ev-liegengeblieben");

        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Verarbeitung allein durch den Watchdog-Rescan ohne externes Ereignis",
            timeoutMilliseconds: 15000);
    }

    /// <summary>AK4 — turn-blockierter Host: Das schleifeninterne Timeout ist hier bewusst lang
    /// und greift nicht; der Watchdog-Backstop (harte Kappe als Vielfaches der Turn-Frist)
    /// erkennt die Blockade, bricht die Schleife kontrolliert ab und der Folgetakt belebt den
    /// Host neu — nach der Gesundung schließt das Ereignis vollständig ab.</summary>
    [Fact]
    public async Task Watchdog_ShouldAbortTurnBlockedHost_AndReviveProcessing()
    {
        await using var harness = new OrchestrationSessionHarness(
            turnTimeout: TimeSpan.FromSeconds(60),
            watchdogInterval: TimeSpan.FromMilliseconds(150));
        harness.Manager.HostMinimumErrorBackoffOverride = TimeSpan.FromMilliseconds(150);
        harness.Manager.WatchdogTurnHardCapFactor = 0.05;
        await harness.EnableSmartOrchestrationAsync();

        var releaseHangs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockHangs = true;
        harness.Backend.PromptHandler = async context =>
        {
            if (!IsBatchPrompt(context.Prompt) || !blockHangs)
                return;
            // Nicht-kooperativer Hänger bis zur testseitigen Gesundung: lebendiger Prozess ohne
            // Turn-Ende — das schleifeninterne Timeout (60 s) greift in dieser Testzeit nicht.
            await Task.Delay(TimeSpan.FromSeconds(90));
        };

        await harness.IngestEventAsync("ev-turnblockade");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        // Die Blockade muss vom Watchdog erkannt und der Host wiederholt neu belebt werden:
        // Jeder Abbruch führt über den Rescan zu einem erneuten Sessionstart.
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Launches.Count >= 2,
            "Wiederbelebung des turn-blockierten Hosts durch den Watchdog",
            timeoutMilliseconds: 20000);

        blockHangs = false;
        releaseHangs.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Abschluss nach der Gesundung des Agenten",
            timeoutMilliseconds: 20000);
    }

    /// <summary>AK5: Bei dauerhaft fehlschlagendem Sessionstart (die Wiederbelebung bleibt
    /// erfolglos) entsteht nach der Eskalationsschwelle eine verwertbare, das Projekt
    /// namentlich benennende Anwender-Meldung im sichtbaren Laufzeitstatus — und sie wird
    /// nach der Gesundung wieder gelöscht, statt zu verharren.</summary>
    [Fact]
    public async Task Watchdog_ShouldEscalateSustainedFailure_AsActionableUserMessage_AndClearAfterRecovery()
    {
        await using var harness = new OrchestrationSessionHarness(watchdogInterval: TimeSpan.FromMilliseconds(100));
        harness.Manager.HostMinimumErrorBackoffOverride = TimeSpan.FromMilliseconds(100);
        await harness.EnableSmartOrchestrationAsync();
        harness.Backend.FailNewSessionCount = 1_000_000;

        await harness.IngestEventAsync("ev-dauerversagen");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.RuntimeStatus.Snapshot().HasHostContinuity,
            "Eskalation der dauerhaft erfolglosen Wiederbelebung als Anwender-Meldung",
            timeoutMilliseconds: 15000);

        var snapshot = harness.RuntimeStatus.Snapshot();
        snapshot.HostContinuityMessage.Should().Contain("Orchestrierungs-Projekt",
            "die Meldung benennt das betroffene Projekt namentlich");
        snapshot.HostContinuityMessage.Should().Contain("gehen nicht verloren",
            "die Meldung ist verwertbar und benennt die durable Absicherung");

        // Gesundung: Der Sessionstart gelingt wieder; die Verarbeitung holt auf und die
        // Eskalation wird gelöscht.
        harness.Backend.FailNewSessionCount = 0;
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Aufholen der Verarbeitung nach der Gesundung",
            timeoutMilliseconds: 20000);
        await OrchestrationSessionHarness.WaitForAsync(
            () => !harness.RuntimeStatus.Snapshot().HasHostContinuity,
            "Löschung der Eskalation nach erfolgreicher Verarbeitung",
            timeoutMilliseconds: 15000);
    }

    /// <summary>AK4/Regression Schritt 1 — Schalter-Vorrang unter Watchdog-Bedienung: Ein
    /// deaktiviertes Projekt mit durablem pending Stand wird vom periodischen Rescan nicht
    /// geweckt (kein Host, kein Batch, keine Dauerverarbeitung) und erzeugt auch keine
    /// Kontinuitäts-Eskalation; erst die Reaktivierung setzt die Verarbeitung fort.</summary>
    [Fact]
    public async Task Watchdog_ShouldNotWakeDisabledProjects_NorEscalateThem()
    {
        await using var harness = new OrchestrationSessionHarness(watchdogInterval: TimeSpan.FromMilliseconds(100));
        await harness.EnableSmartOrchestrationAsync();
        await harness.SetSmartOrchestrationEnabledAsync(false);

        await harness.IngestEventAsync("ev-deaktiviert");
        // Bewusst keine Benachrichtigung; selbst eine wäre geschaltert blockiert.

        // Mehrere Watchdog-Takte abwarten: weder Host noch Zustellung noch Eskalation.
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        harness.Backend.Prompts.Where(x => IsBatchPrompt(x.Prompt)).Should().BeEmpty(
            "deaktivierte Projekte werden vom Watchdog nicht geweckt");
        harness.Manager.ActiveHostCount.Should().Be(0, "es entsteht kein Host für das deaktivierte Projekt");
        harness.RuntimeStatus.Snapshot().HasHostContinuity.Should().BeFalse(
            "bewusst ruhender Bestand ist keine Fehlverarbeitung und eskaliert niemals");
        (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed).Should().Be(0);

        // Reaktivierung: Der durable Bestand wird fortgesetzt — jetzt greift der Wiederanstoß.
        await harness.SetSmartOrchestrationEnabledAsync(true);
        await harness.Manager.NotifyProjectReactivatedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Fortsetzung des durable Bestands nach der Reaktivierung",
            timeoutMilliseconds: 15000);
    }
}
