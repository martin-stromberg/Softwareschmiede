using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Unit-Tests der Verschmutzungserkennung des Isolationsbruchs (Issue #604, AK-1):
/// Segment-genau Erkennung session-interner PATH-Einträge, kein Substring-Fehlgriff auf
/// unbeteiligte Verzeichnisse, robuster Umgang mit leeren und ungültigen Werten.</summary>
public sealed class OrchestrationUserEnvironmentInspectorTests
{
    /// <summary>Ein gemischter PATH-Wert liefert genau die session-internen Einträge —
    /// produktive und unbeteiligte Einträge bleiben unberührt.</summary>
    [Fact]
    public void FindSessionInternalEntries_ReturnsExactlyTheSessionInternalEntries()
    {
        var productive = Path.Combine(Path.GetTempPath(), "devin-real", "bin");
        var sessionInternal = Path.Combine(Path.GetTempPath(), "Softwareschmiede", "orchestration-sessions", "abc123", "plugins", "devin-acp", "home", "bin");
        var unrelated = Path.Combine(Path.GetTempPath(), "tools");
        var pathValue = string.Join(Path.PathSeparator, productive, sessionInternal, unrelated);

        var result = OrchestrationUserEnvironmentInspector.FindSessionInternalEntries(pathValue);

        result.Should().Equal([sessionInternal],
            "nur der Eintrag unterhalb des orchestration-sessions-Segments ist session-intern");
    }

    /// <summary>Segment- statt Substringvergleich: Verzeichnisse wie
    /// <c>orchestration-sessions-backup</c> oder <c>my-orchestration-sessions</c> dürfen niemals
    /// als session-intern gelten, sonst würde die Abhilfeanleitung fremde Benutzer-Pfade treffen.</summary>
    [Theory]
    [InlineData("orchestration-sessions-backup")]
    [InlineData("my-orchestration-sessions")]
    [InlineData("orchestration-sessionsx")]
    public void IsSessionInternalPath_RejectsLookAlikeSegments(string lookAlikeSegment)
    {
        var path = Path.Combine(Path.GetTempPath(), lookAlikeSegment, "bin");

        OrchestrationUserEnvironmentInspector.IsSessionInternalPath(path).Should().BeFalse(
            "nur das exakte Segment orchestration-sessions kennzeichnet die produktseitige Isolation");
    }

    /// <summary>Das exakte Segment wird an beliebiger Pfadtiefe und groß-/kleinschreibungs-unabhängig erkannt.</summary>
    [Theory]
    [InlineData("orchestration-sessions")]
    [InlineData("Orchestration-Sessions")]
    [InlineData("ORCHESTRATION-SESSIONS")]
    public void IsSessionInternalPath_AcceptsExactSegmentCaseInsensitively(string segment)
    {
        var path = Path.Combine(Path.GetTempPath(), segment, "9811a494", "plugins", "devin-acp", "bin");

        OrchestrationUserEnvironmentInspector.IsSessionInternalPath(path).Should().BeTrue();
    }

    /// <summary>Leere, null und whitespace PATH-Werte liefern leere Ergebnisse statt Ausnahmen.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FindSessionInternalEntries_ToleratesEmptyValues(string? pathValue)
    {
        OrchestrationUserEnvironmentInspector.FindSessionInternalEntries(pathValue).Should().BeEmpty();
    }

    /// <summary>Mehrere verschmutzte Einträge (wiederholte Updates mehrerer Sessions) werden alle erkannt.</summary>
    [Fact]
    public void FindSessionInternalEntries_ReturnsAllPollutedEntries()
    {
        var first = Path.Combine(Path.GetTempPath(), "orchestration-sessions", "aaa", "bin");
        var second = Path.Combine(Path.GetTempPath(), "orchestration-sessions", "bbb", "bin");
        var clean = Path.Combine(Path.GetTempPath(), "devin", "cli", "bin");
        var pathValue = string.Join(Path.PathSeparator, first, clean, second);

        var result = OrchestrationUserEnvironmentInspector.FindSessionInternalEntries(pathValue);

        result.Should().Equal([first, second]);
    }

    /// <summary>Der kombinierte Befund trägt die IsPolluted-Logik korrekt: sauber erst, wenn
    /// weder persistierte noch prozesserbte Einträge vorliegen.</summary>
    [Fact]
    public void PollutionReport_IsPollutedOnlyWhenEntriesExist()
    {
        new OrchestrationPathPollutionReport([], []).IsPolluted.Should().BeFalse();
        new OrchestrationPathPollutionReport(["x"], []).IsPolluted.Should().BeTrue();
        new OrchestrationPathPollutionReport([], ["y"]).IsPolluted.Should().BeTrue();
    }
}
