using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Fokussierte Tests des State-Failsafes der Pluginwechsel-Zustandsmaschine: Tritt nach
/// dem erfolgreichen Begin eine unerwartete Ausnahme vor dem regulären Ausgang auf, darf der
/// Koordinator niemals permanent non-Stable verbleiben. Der Test arbeitet mit dem echten
/// <see cref="ProjectOrchestrationSessionManager"/> und dem echten Koordinator des produktiven
/// Harness — die Ausnahme wird über den vorhandenen internen Testeingriffspunkt exakt an der
/// produktiv möglichen Stelle (nach Begin und Host-Entfernung, vor der Beendigungsaufsetzung)
/// injiziert.</summary>
public sealed class ProjectOrchestrationPluginSwitchFailsafeTests
{
    private const string DevinPluginId = "devin-acp";

    /// <summary>Unerwartete Ausnahme nach dem Begin: Die Zustandsmaschine wird dennoch wieder
    /// stabil, der entfernte Alt-Host wird quarantäniert statt parallel neu gestartet, und ein
    /// späterer Pluginwechsel schlägt nicht mit „Es läuft bereits ein Pluginwechsel" fehl.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_UnexpectedExceptionAfterBegin_RestoresStableStateAndQuarantinesUnprovenHosts()
    {
        await using var harness = new OrchestrationSessionHarness(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(30));
        await harness.EnableSmartOrchestrationAsync();
        var projectId = harness.ProjectId;
        await harness.IngestEventAsync("failsafe-seed");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Count >= 1,
            "das Projekt besitzt eine aktive Session unter der bisherigen Auswahl");
        harness.Manager.ActiveHostCount.Should().Be(1);

        // Das gefälschte Backend meldet das Prozessbaumende zunächst als nicht nachgewiesen:
        // Dadurch bleibt die Quarantäne deterministisch bestehen (statt vom Reaper-Timing
        // abzuhängen) und der nachträgliche dynamische Nachweis des Reapers wird real geprüft.
        harness.Backend.IsAgentProcessTreeTerminatedAfterDispose = false;

        harness.Manager.PluginSwitchPostBeginFailureHook = _ =>
            throw new InvalidOperationException("simulierter unerwarteter Fehler nach dem Begin des Pluginwechsels");

        var act = async () => await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>(
            "die unerwartete Ausnahme wird nicht verschluckt, sondern nach der Absicherung weitergemeldet");

        harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable,
            "der Failsafe überführt die Zustandsmaschine auch nach der unerwarteten Ausnahme wieder in den stabilen Zustand");
        harness.Manager.GetQuarantine(projectId).Should().NotBeNull(
            "der nicht nachweisbar beendete Alt-Host bleibt quarantäniert — kein Parallelbetrieb");
        harness.Manager.ActiveHostCount.Should().Be(0,
            "es entsteht kein paralleler neuer Host für dasselbe Projekt");

        // Der Wiederanstoß respektiert die Quarantäne: Auch eine erneute Benachrichtigung darf
        // für das quarantänierte Projekt keinen neuen Host erzeugen.
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        harness.Manager.ActiveHostCount.Should().Be(0,
            "die Quarantäne unterdrückt den Neustart desselben Projekts zuverlässig");

        // Die Zustandsmaschine ist wieder voll funktionsfähig: Ein erneuter Wechselversuch
        // scheitert nicht mehr an einer verklemmten Übergangssperre — aber fail-closed an der
        // bestehenden Quarantäne: Solange der Beendigungsnachweis des Alt-Hosts aussteht, darf
        // kein erneuter Wechsel als erfolgreich committet werden (die quarantänierten Hosts sind
        // aus der aktiven Registry entfernt und würden vom Nachweis des neuen Wechsels nicht mehr
        // erfasst). Die Ablehnung trägt einen verständlichen Grund.
        harness.Manager.PluginSwitchPostBeginFailureHook = null;
        var rejectedBegin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        rejectedBegin.Success.Should().BeFalse(
            "bei bestehender Quarantäne wird ein erneuter Pluginwechsel fail-closed abgelehnt");
        rejectedBegin.FailureReasons.Should().ContainSingle(
            "die Ablehnung erklärt den ausstehenden Beendigungsnachweis verständlich");
        rejectedBegin.FailureReasons[0].Should().Contain("Nachweis");
        harness.Manager.SwitchState.Should().Be(OrchestrationPluginSwitchState.Stable,
            "die Ablehnung verklemmt die Übergangssperre nicht erneut");

        // Der Quarantäne-Reaper wiederholt den Nachweis im Hintergrund mit begrenztem Backoff.
        // Solange das Backend das Prozessbaumende verweigert, bleibt die Quarantäne bestehen;
        // der eingefrorene Erstnachweis allein würde sie niemals aufheben.
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.RuntimeStatus.Snapshot().HasQuarantine,
            "der projektbezogene Quarantänezustand wird als unabhängige Fehlerquelle im sichtbaren Laufzeitstatus gemeldet");
        var quarantineSnapshot = harness.RuntimeStatus.Snapshot();
        quarantineSnapshot.QuarantineMessage.Should().Contain("Quarantäne");
        quarantineSnapshot.QuarantineSinceUtc.Should().NotBeNull();
        await Task.Delay(900, TestContext.Current.CancellationToken);
        harness.Manager.GetQuarantine(projectId).Should().NotBeNull(
            "solange das Prozessbaumende nicht nachweisbar ist, bleibt die Quarantäne trotz Reaper-Wiederholungen bestehen");

        // Meldet das Backend das Ende nachträglich, erkennt der dynamische Nachweis der
        // Reaper-Wiederholung es anhand der beim Teardown behaltenen nicht-geheimen Referenz —
        // ein transienter Nachweisfehler ist nicht terminal.
        harness.Backend.IsAgentProcessTreeTerminatedAfterDispose = true;
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.GetQuarantine(projectId) is null,
            "die Quarantäne wird nach dem nachträglich erbrachten Beendigungsnachweis aufgehoben");
        await OrchestrationSessionHarness.WaitForAsync(
            () => !harness.RuntimeStatus.Snapshot().HasQuarantine,
            "mit der Aufhebung der letzten Quarantäne verschwindet auch ihre sichtbare Laufzeitdiagnose");

        var secondBegin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);
        secondBegin.Success.Should().BeTrue(
            "nach Aufhebung der Quarantäne ist der Pluginwechsel wieder möglich — kein dauerhaftes „Es läuft bereits ein Pluginwechsel“");
        await harness.Manager.RollbackPluginSwitchAsync(CancellationToken.None);
    }

    /// <summary>M1: Ein positiver, aber degraderter PID-/Startzeit-Endennachweis ist für den
    /// irreversiblen Pluginwechsel kein reliables Prozessende. Selbst wenn alle beobachteten
    /// Prozesse als beendet gelten, bleibt der Wechsel fail-closed quarantäniert, weil spät
    /// erzeugte Nachkommen ohne OS-Job-Gruppierung nicht ausgeschlossen sind.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_DegradedPositiveProcessProof_RemainsUnreliableAndQuarantined()
    {
        await using var harness = new OrchestrationSessionHarness(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(5));
        await harness.EnableSmartOrchestrationAsync();
        var projectId = harness.ProjectId;
        await harness.IngestEventAsync("degraded-proof-seed");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Count >= 1,
            "das Projekt besitzt eine aktive Session unter der bisherigen Auswahl");

        harness.Backend.IsAgentProcessTreeTerminatedAfterDispose = true;
        harness.Backend.IsAgentProcessTerminationProofDegradedAfterDispose = true;

        var begin = await harness.Manager.BeginPluginSwitchAsync(DevinPluginId, TestContext.Current.CancellationToken);

        begin.Success.Should().BeFalse(
            "ein degraderter Endenachweis darf den irreversiblen Pluginwechsel nicht freigeben");
        harness.Manager.GetQuarantine(projectId).Should().NotBeNull(
            "der Alt-Host bleibt trotz positiv gemeldetem Snapshot-Ende quarantäniert");
        await Task.Delay(900, TestContext.Current.CancellationToken);
        harness.Manager.GetQuarantine(projectId).Should().NotBeNull(
            "auch Reaper-Wiederholungen dürfen den degradierten Nachweis nicht nachträglich als reliable einstufen");

        harness.Backend.IsAgentProcessTerminationProofDegradedAfterDispose = false;
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.GetQuarantine(projectId) is null,
            "erst ein nicht mehr degradierter vollständiger Nachweis hebt die Quarantäne auf");
        await harness.Manager.RollbackPluginSwitchAsync(CancellationToken.None);
    }

    /// <summary>Überlappung des kontrollierten Teardowns mit der erzwungenen Host-Entsorgung:
    /// Der reentrante zweite Teardown darf die bereits aus dem aktiven Zustand entfernten, aber
    /// als Teardown-Referenz behaltenen Session/Token-Daten nicht als „nie vorhanden" missdeuten.
    /// Dadurch wird verhindert, dass eine falsche vollständig zuverlässige Evidence den tatsächlich
    /// unbewiesenen Prozessendenzustand zementiert und den Wechsel als timeout-kill freigibt.</summary>
    [Fact]
    public async Task SessionManager_PluginSwitch_OverlappingForcedDispose_DoesNotCementFalseTeardownEvidence()
    {
        await using var harness = new OrchestrationSessionHarness(TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(5));
        await harness.EnableSmartOrchestrationAsync();
        var projectId = harness.ProjectId;
        await harness.IngestEventAsync("overlap-dispose-seed");
        await harness.Manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Backend.Prompts.Count >= 1,
            "das Projekt besitzt eine aktive Session unter der bisherigen Auswahl");

        harness.Backend.IsAgentProcessTreeTerminatedAfterDispose = false;
        var disposeBarrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.DisposeCompletionBarrier = disposeBarrier.Task;

        var beginTask = harness.Manager.BeginPluginSwitchAsync(DevinPluginId, CancellationToken.None);
        try
        {
            await OrchestrationSessionHarness.WaitForAsync(
                () => harness.Backend.DisposeCallCount >= 1,
                "der kontrollierte erste Teardown hat die blockierte Session-Entsorgung erreicht");

            // Deutlich nach Ablauf des hostbezogenen kontrollierten Budgets: Die erzwungene
            // Host-Entsorgung hatte Gelegenheit, reentrant in denselben Teardown einzutreten.
            // Sie darf daraus keine falsche leere „zuverlässige" Evidence erzeugen.
            await Task.Delay(650, TestContext.Current.CancellationToken);
        }
        finally
        {
            disposeBarrier.TrySetResult();
        }

        var begin = await beginTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        begin.Success.Should().BeFalse(
            "der überlappende erzwungene Teardown darf den nicht nachgewiesenen Prozessendenzustand nicht als zuverlässig zementieren");
        harness.Manager.GetQuarantine(projectId).Should().NotBeNull(
            "der nicht nachweisbar beendete Alt-Host bleibt stattdessen fail-closed quarantäniert");

        // Der anschließende Reaper-Nachweis bleibt trotz der Überlappung fachlich dynamisch:
        // Meldet das Backend das Ende nachträglich, wird genau derselbe behaltene Teardown-
        // Nachweis erneut gelesen und die Quarantäne erst dann aufgehoben.
        harness.Backend.IsAgentProcessTreeTerminatedAfterDispose = true;
        await OrchestrationSessionHarness.WaitForAsync(
            () => harness.Manager.GetQuarantine(projectId) is null,
            "die Quarantäne wird erst nach dem nachträglich erbrachten Prozessendenachweis aufgehoben");
        await harness.Manager.RollbackPluginSwitchAsync(CancellationToken.None);
    }
}
