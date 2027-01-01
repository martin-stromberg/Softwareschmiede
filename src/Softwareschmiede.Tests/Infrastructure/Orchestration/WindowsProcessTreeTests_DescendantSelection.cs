using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Tests der rein logischen Descendant-Auswahl von <see cref="WindowsProcessTree"/>
/// über synthetischen Prozess-Snapshots: Kausalitätsfilter gegen Fehladoption durch
/// Parent-PID-Wiederverwendung sowie fail-closed-Behandlung unbekannter Startzeiten.</summary>
public sealed class WindowsProcessTreeTests_DescendantSelection
{
    private static readonly DateTime RootStartUtc = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Prüft SelectDescendantProcessIds ChildStartedBeforeRootIsExcludedAlongWithItsGrandchild.</summary>
    [Fact]
    public void SelectDescendantProcessIds_ChildStartedBeforeRootIsExcludedAlongWithItsGrandchild()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (100, 4, RootStartUtc),
            // Fremdprozess aus einer früheren PID-Inkarnation: Parent-Verweis auf die
            // wiederverwendete Root-PID, aber nachweislich vor dem Root-Start erzeugt.
            (200, 100, RootStartUtc.AddMinutes(-10)),
            (300, 200, RootStartUtc.AddMinutes(5)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEmpty("der vor der Wurzel gestartete scheinbare Kindprozess ist ein Fremdprozess und sein Teilbaum darf nicht traversiert werden");
    }

    /// <summary>Prüft SelectDescendantProcessIds ChildStartedAfterOrAtRootRemainsIncludedAlongWithItsGrandchild.</summary>
    [Fact]
    public void SelectDescendantProcessIds_ChildStartedAfterOrAtRootRemainsIncludedAlongWithItsGrandchild()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (100, 4, RootStartUtc),
            (200, 100, RootStartUtc.AddMinutes(1)),
            (300, 200, RootStartUtc.AddMinutes(2)),
            (400, 100, RootStartUtc),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEquivalentTo([200, 300, 400], "nach oder zeitgleich mit der Wurzel gestartete Nachkommen sind kausal möglich und bleiben enthalten");
    }

    /// <summary>Prüft SelectDescendantProcessIds UnknownStartTimeRemainsIncludedFailClosed.</summary>
    [Fact]
    public void SelectDescendantProcessIds_UnknownStartTimeRemainsIncludedFailClosed()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (100, 4, RootStartUtc),
            (200, 100, null),
            (300, 200, null),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEquivalentTo([200, 300], "Kandidaten ohne lesbare Startzeit werden fail-closed nicht gefiltert; ihre Teilbäume bleiben traversierbar");
    }

    /// <summary>Prüft SelectDescendantProcessIds GrandchildOfIncludedChildWithUnknownStartTimeIsExcludedOnlyByOwnStartTime.</summary>
    [Fact]
    public void SelectDescendantProcessIds_GrandchildStartedBeforeRootUnderIncludedChildRemainsExcluded()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (100, 4, RootStartUtc),
            (200, 100, RootStartUtc.AddMinutes(1)),
            // Ein echter Grandchild kann frühestens nach seinem Elternprozess starten; eine
            // lesbare Vor-Root-Startzeit entlarvt auch in der Tiefe die Fehladoption.
            (300, 200, RootStartUtc.AddMinutes(-5)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEquivalentTo([200]);
    }

    /// <summary>Prüft SelectDescendantProcessIds MissingRootStartTimeIsDerivedFromSnapshot.</summary>
    [Fact]
    public void SelectDescendantProcessIds_MissingRootStartTimeIsDerivedFromSnapshot()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (100, 4, RootStartUtc),
            (200, 100, RootStartUtc.AddMinutes(-10)),
            (201, 100, RootStartUtc.AddMinutes(1)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, null);

        result.Should().BeEquivalentTo([201], "ohne übergebenen Root-Startzeitpunkt wird er konsistent aus demselben Snapshot abgeleitet");
    }

    /// <summary>Prüft SelectDescendantProcessIds NoRootStartTimeAnywhereIncludesAllDescendants.</summary>
    [Fact]
    public void SelectDescendantProcessIds_NoRootStartTimeAnywhereIncludesAllDescendants()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (200, 100, RootStartUtc.AddMinutes(-10)),
            (300, 200, RootStartUtc.AddMinutes(-5)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, null);

        result.Should().BeEquivalentTo([200, 300], "ohne jede verwertbare Root-Startzeit ist kein Kausalitätsausschluss möglich; fail-closed bleibt die volle Parent-Kette enthalten");
    }

    /// <summary>Prüft SelectDescendantProcessIds ForeignGrandchildStartedBeforeItsApparentParentIsExcludedAlongWithItsSubtree.</summary>
    [Fact]
    public void SelectDescendantProcessIds_ForeignGrandchildStartedBeforeItsApparentParentIsExcludedAlongWithItsSubtree()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (100, 4, RootStartUtc),
            (200, 100, RootStartUtc.AddMinutes(5)),
            // Fremdprozess aus einer früheren Inkarnation der wiederverwendeten PID 200:
            // Nach der Wurzel gestartet (der reine Root-Vergleich greift nicht), aber
            // nachweislich vor dem scheinbaren Elternprozess 200 — er kann nicht Kind
            // dieser Inkarnation sein.
            (300, 200, RootStartUtc.AddMinutes(2)),
            // Zeitlich plausibler Nachkomme des Fremdprozesses: Er wird allein dadurch
            // ausgeschlossen, dass der Fremdprozess nicht traversiert wird.
            (400, 300, RootStartUtc.AddMinutes(6)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEquivalentTo([200], "der vor seinem scheinbaren Elternprozess gestartete Fremd-Grandchild wird kantenkausal ausgeschlossen und sein Teilbaum nicht traversiert");
    }

    /// <summary>Prüft SelectDescendantProcessIds GenuineGrandchildStartedAfterItsParentRemainsIncluded.</summary>
    [Fact]
    public void SelectDescendantProcessIds_GenuineGrandchildStartedAfterItsParentRemainsIncluded()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (100, 4, RootStartUtc),
            (200, 100, RootStartUtc.AddMinutes(5)),
            (300, 200, RootStartUtc.AddMinutes(2)),
            // Kontrolle im selben Snapshot: Ein echter, nach seinem Elternprozess
            // gestarteter Grandchild desselben scheinbaren Parents bleibt enthalten.
            (500, 200, RootStartUtc.AddMinutes(6)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEquivalentTo([200, 500], "die kantenbasierte Kausalitätsprüfung schließt nur den nachweislich fremden Kandidaten aus, nicht den kausal möglichen Grandchild");
    }

    /// <summary>Prüft SelectDescendantProcessIds RootEntryWithDeviatingStartTimeYieldsEmptySelection.</summary>
    [Fact]
    public void SelectDescendantProcessIds_RootEntryWithDeviatingStartTimeYieldsEmptySelection()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            // Die Root-PID wurde nach dem Kill recycelt: Der sichtbare Eintrag gehört
            // nachweislich einer anderen Inkarnation (Abweichung weit über der
            // Identitätstoleranz von ca. 2 s).
            (100, 4, RootStartUtc.AddMinutes(10)),
            // Kinder der neuen Inkarnation sind zeitlich plausibel — nach der alten
            // Root-Startzeit und nach der neuen Parent-Startzeit — und würden ohne
            // Inkarnationsprüfung adoptiert.
            (200, 100, RootStartUtc.AddMinutes(11)),
            (300, 200, RootStartUtc.AddMinutes(12)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEmpty("die sichtbare Root-Inkarnation ist nachweislich eine andere; die Expansion von der recycelten PID muss verworfen werden");
    }

    /// <summary>Prüft SelectDescendantProcessIds RootEntryWithinIdentityToleranceKeepsSameIncarnation.</summary>
    [Fact]
    public void SelectDescendantProcessIds_RootEntryWithinIdentityToleranceKeepsSameIncarnation()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            // Rundungsunschärfe der Systemstartzeit: Eine Abweichung innerhalb der
            // Identitätstoleranz ist dieselbe Inkarnation und darf nichts verwerfen.
            (100, 4, RootStartUtc.AddSeconds(1)),
            (200, 100, RootStartUtc.AddMinutes(1)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEquivalentTo([200], "gleiche/nahe Startzeit ist dieselbe Root-Inkarnation; die Enumeration läuft regulär");
    }

    /// <summary>Prüft SelectDescendantProcessIds MissingRootEntryKeepsEnumeratingOrphans.</summary>
    [Fact]
    public void SelectDescendantProcessIds_MissingRootEntryKeepsEnumeratingOrphans()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            // Kein Root-Eintrag: die beendete, nicht wiederverwendete Wurzel — der
            // Normalfall nach dem Kill. Verwaiste echte Nachkommen müssen auffindbar
            // bleiben.
            (200, 100, RootStartUtc.AddMinutes(1)),
            (300, 200, RootStartUtc.AddMinutes(2)),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIds(snapshot, 100, RootStartUtc);

        result.Should().BeEquivalentTo([200, 300]);
    }

    /// <summary>Prüft SelectDescendantProcessIdentities UnknownStartTimeProjectsNullIdentity.</summary>
    [Fact]
    public void SelectDescendantProcessIdentities_UnknownStartTimeProjectsNullIdentity()
    {
        var snapshot = new (int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)[]
        {
            (100, 4, RootStartUtc),
            (200, 100, RootStartUtc.AddMinutes(1)),
            (300, 200, null),
        };

        var result = WindowsProcessTree.SelectDescendantProcessIdentities(snapshot, 100, RootStartUtc);

        result.Should().BeEquivalentTo(
            [(200, (DateTime?)RootStartUtc.AddMinutes(1)), (300, (DateTime?)null)],
            "die Identitätsprojektion übernimmt die Startzeit aus demselben Snapshot; unlesbare Startzeiten verschwinden nicht still, sondern bleiben als null-Identität fail-closed prüfbar");
    }
}
