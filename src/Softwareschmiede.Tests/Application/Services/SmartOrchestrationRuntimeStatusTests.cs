using FluentAssertions;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests des sichtbaren Laufzeitstatus der smarten Orchestrierung: Pull-/Verbindungsdiagnose
/// und Quarantänezustand sind unabhängige Fehlerquellen, die nebeneinander bestehen und sich
/// gegenseitig niemals löschen dürfen.</summary>
public sealed class SmartOrchestrationRuntimeStatusTests
{
    /// <summary>Quarantäne und Pull-Fehler bestehen unabhängig nebeneinander: Das Löschen des
    /// Pull-Fehlerzustands nach einem erfolgreichen Pull darf den Quarantänezustand niemals
    /// mitlöschen — und umgekehrt.</summary>
    [Fact]
    public void QuarantineAndError_AreIndependentAndNeverClearEachOther()
    {
        var now = DateTimeOffset.Parse("2026-01-01T12:00:00Z");
        var status = new SmartOrchestrationRuntimeStatus();

        status.ReportQuarantine("Quarantäne-Diagnose für ein Projekt", now);
        var snapshot = status.Snapshot();
        snapshot.HasQuarantine.Should().BeTrue();
        snapshot.HasError.Should().BeFalse();
        snapshot.QuarantineSinceUtc.Should().Be(now);

        // Ein zusätzlicher Pull-/Verbindungsfehler verdeckt die Quarantäne nicht.
        status.ReportError("Verbindungsfehler", now);
        snapshot = status.Snapshot();
        snapshot.HasError.Should().BeTrue();
        snapshot.HasQuarantine.Should().BeTrue("beide unabhängigen Fehlerquellen bestehen nebeneinander");

        // Der erfolgreiche Pull löscht ausschließlich die Pull-/Verbindungsdiagnose.
        status.Clear();
        snapshot = status.Snapshot();
        snapshot.HasError.Should().BeFalse();
        snapshot.HasQuarantine.Should().BeTrue(
            "das Löschen des Pull-Fehlers darf den unabhängigen Quarantänezustand niemals mitlöschen");

        // Die Aufhebung der Quarantäne lässt umgekehrt einen erneut gemeldeten Pull-Fehler unangetastet.
        status.ReportError("Erneuter Verbindungsfehler", now);
        status.ClearQuarantine();
        snapshot = status.Snapshot();
        snapshot.HasQuarantine.Should().BeFalse();
        snapshot.HasError.Should().BeTrue(
            "das Aufheben der Quarantäne darf die Pull-/Verbindungsdiagnose niemals mitlöschen");
    }

    /// <summary>Gleiche Quarantänemeldungen behalten ihren ersten Sichtbarkeitszeitpunkt;
    /// geänderte Meldungen (z. B. andere Projektanzahl) setzen ihn neu.</summary>
    [Fact]
    public void ReportQuarantine_KeepsFirstVisibilityForSameMessage()
    {
        var first = DateTimeOffset.Parse("2026-01-01T12:00:00Z");
        var later = first.AddMinutes(5);
        var status = new SmartOrchestrationRuntimeStatus();

        status.ReportQuarantine("gleiche Meldung", first);
        status.ReportQuarantine("gleiche Meldung", later);
        status.Snapshot().QuarantineSinceUtc.Should().Be(first,
            "eine unveränderte Meldung behält ihren ersten Sichtbarkeitszeitpunkt");

        status.ReportQuarantine("geänderte Meldung", later);
        status.Snapshot().QuarantineSinceUtc.Should().Be(later,
            "eine geänderte Meldung ist ein neuer Zustand mit eigenem Sichtbarkeitszeitpunkt");
    }

    /// <summary>Ereignisscharfe Zuordnungsprobleme bleiben nebeneinander sichtbar, behalten den
    /// ersten Sichtbarkeitszeitpunkt und werden durch eine erfolgreiche Zuordnung einzeln gelöscht.</summary>
    [Fact]
    public void AssignmentProblems_AreEventScopedVisibleAndClearIndividually()
    {
        var first = DateTimeOffset.Parse("2026-01-01T12:00:00Z");
        var later = first.AddMinutes(5);
        var status = new SmartOrchestrationRuntimeStatus();

        status.ReportAssignmentProblem("ev-1", "Ereignis ev-1 ist keinem aktiven lokalen Projekt zugeordnet.", first);
        status.ReportAssignmentProblem("ev-2", "Ereignis ev-2 ist konfliktbehaftet.", later);
        var snapshot = status.Snapshot();
        snapshot.HasAssignmentProblems.Should().BeTrue();
        snapshot.AssignmentProblemCount.Should().Be(2);
        snapshot.AssignmentSinceUtc.Should().Be(first);
        snapshot.AssignmentMessage.Should().Contain("ev-1").And.Contain("ev-2");

        status.ClearAssignmentProblem("ev-1");
        snapshot = status.Snapshot();
        snapshot.AssignmentProblemCount.Should().Be(1);
        snapshot.AssignmentMessage.Should().Contain("ev-2").And.NotContain("ev-1");

        status.ClearAssignmentProblem("ev-2");
        status.Snapshot().HasAssignmentProblems.Should().BeFalse();
    }

    /// <summary>Viele verschiedene Ereignisse derselben Ursache lassen den Speicher nicht unbegrenzt
    /// wachsen: Die ereignisscharfen Einträge sind hart begrenzt und verdrängen die ältesten Meldungen.</summary>
    [Fact]
    public void AssignmentProblems_AreBoundedAndEvictOldest()
    {
        var start = DateTimeOffset.Parse("2026-01-01T12:00:00Z");
        var status = new SmartOrchestrationRuntimeStatus();

        for (var index = 0; index < SmartOrchestrationRuntimeStatus.MaxAssignmentProblems + 20; index++)
        {
            status.ReportAssignmentProblem($"ev-{index}", $"Ereignis ev-{index} ist nicht zugeordnet.", start.AddMinutes(index));
        }

        var snapshot = status.Snapshot();
        snapshot.AssignmentProblemCount.Should().Be(SmartOrchestrationRuntimeStatus.MaxAssignmentProblems);
        snapshot.AssignmentMessage.Should().NotContain("ev-0", "die älteste Meldung wurde verdrängt");
        snapshot.AssignmentMessage.Should().Contain("und");
    }
}
