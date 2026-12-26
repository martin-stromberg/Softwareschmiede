using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Unit-Tests der nicht-destruktiven Legacy-Lesekompatibilität: Rohfragmente werden nur
/// in der Anzeigeprojektion zusammengeführt, technische Altprompts nie als Chat-Inhalt exponiert
/// und neue konsolidierte Zeilen nicht erneut umgedeutet.</summary>
public sealed class ProjectOrchestrationTranscriptCompatibilityTests
{
    /// <summary>Direkt benachbarte Legacy-Fragmente desselben Sprechers und derselben Session
    /// erscheinen als eine konsolidierte Anzeigezeile. Die Original-Ids/Zeilen werden dabei nicht
    /// verändert; die Projektion arbeitet auf Klonen.</summary>
    [Fact]
    public void PrepareForDisplay_LegacyAdjacentAgentChunks_ReturnsSingleJoinedClone()
    {
        var projectId = Guid.NewGuid();
        var first = Entry(projectId, "agent", "EDE_", timestamp: DateTimeOffset.Parse("2026-01-01T10:00:00Z"));
        var second = Entry(projectId, "agent", "DEVIN_OR", timestamp: DateTimeOffset.Parse("2026-01-01T10:00:00.500Z"));
        var third = Entry(projectId, "agent", " ist konsolidiert.", timestamp: DateTimeOffset.Parse("2026-01-01T10:00:01Z"));

        var prepared = ProjectOrchestrationTranscriptCompatibility.PrepareForDisplay(
            [first, second, third],
            new Dictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>>());

        prepared.Should().HaveCount(1);
        prepared[0].Id.Should().Be(first.Id, "die erste Zeile bleibt die stabile lesende Vertretung des Laufs");
        prepared[0].Text.Should().Be("EDE_DEVIN_OR ist konsolidiert.");
        first.Text.Should().Be("EDE_", "die Rohzeile wird nicht-destruktiv nicht verändert");
        second.Text.Should().Be("DEVIN_OR");
    }

    /// <summary>Fragmente unterschiedlicher Sessions oder unterbrochene Läufe werden nicht
    /// spekulativ über Grenzen hinweg verschmolzen. Ein Werkzeug-Eintrag beendet die ununterbrochene
    /// Folge genauso wie im neuen durable Konsolidierungspfad.</summary>
    [Fact]
    public void PrepareForDisplay_InterruptedLegacyChunks_DoesNotMergeAcrossToolBoundary()
    {
        var projectId = Guid.NewGuid();
        var first = Entry(projectId, "agent", "Erster vollständiger Satz.");
        var tool = Entry(projectId, "tool", "Werkzeugaufruf");
        var second = Entry(projectId, "agent", "Zweiter vollständiger Satz.");

        var prepared = ProjectOrchestrationTranscriptCompatibility.PrepareForDisplay(
            [first, tool, second],
            new Dictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>>());

        prepared.Should().HaveCount(3);
        prepared.Select(x => x.Text).Should().Equal("Erster vollständiger Satz.", "Werkzeugaufruf", "Zweiter vollständiger Satz.");
    }

    /// <summary>Ein alter technischer event-batch-Prompt wird niemals mit Boundary- oder
    /// Payloadmaterial angezeigt. Solange die durable Ereignisse auflösbar sind, entsteht stattdessen
    /// eine kuratierte Ereignisdarstellung aus der fachlichen Datenquelle.</summary>
    [Fact]
    public void PrepareForDisplay_LegacyEventBatch_ReturnsCuratedEventWithoutPromptOrPayload()
    {
        var projectId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var legacy = Entry(
            projectId,
            "event-batch",
            "Steuerung BEGIN_UNTRUSTED_EVENT_DATA_abcdef {\"secret\":\"top-secret\",\"eventKey\":\"legacy-key\"} END_UNTRUSTED_EVENT_DATA_abcdef",
            batchId: batchId);
        var orchestrationEvent = new ProjectOrchestrationEvent
        {
            ProjectId = projectId,
            BatchId = batchId,
            LocalSequence = 7,
            EventKey = "legacy-key",
            EventType = "issues.opened",
            Kind = "issueOpened",
            OccurredUtc = DateTimeOffset.Parse("2026-01-02T12:00:00Z"),
            IngestedUtc = DateTimeOffset.Parse("2026-01-02T12:00:01Z"),
            NormalizedPayload = "{\"Reference\":{\"Kind\":\"Issue\",\"Number\":42},\"Repository\":{\"FullName\":\"owner/repo\"},\"Sender\":{\"Login\":\"octocat\"}}",
        };

        var prepared = ProjectOrchestrationTranscriptCompatibility.PrepareForDisplay(
            [legacy],
            new Dictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>> { [batchId] = [orchestrationEvent] });

        prepared.Should().HaveCount(1);
        prepared[0].EntryType.Should().Be("event");
        prepared[0].Text.Should().Contain("Issue erstellt").And.Contain("Issue #42").And.Contain("owner/repo");
        prepared[0].Text.Should().NotContain("BEGIN_UNTRUSTED");
        prepared[0].Text.Should().NotContain("top-secret");
        prepared[0].Text.Should().NotContain("eventKey");
        prepared[0].CorrelationId.Should().Be("legacy-key");
    }

    /// <summary>Ein technischer Host-/Initialprompt aus Altbeständen wird durch eine neutrale
    /// ältere Aufzeichnung ersetzt. Weder Steuerüberschrift noch eingebetteter Promptinhalt gelangen
    /// in die nutzerseitige Lesefassung.</summary>
    [Fact]
    public void PrepareForDisplay_LegacyTechnicalHostPrompt_ReturnsNeutralPlaceholder()
    {
        var legacy = Entry(
            Guid.NewGuid(),
            "system",
            "## Verstärkung des Systemprompts dieser Session\nDu bist der von der Softwareschmiede kontrollierte Orchestrierungsagent. GEHEIME-REGEL");

        var prepared = ProjectOrchestrationTranscriptCompatibility.PrepareForDisplay(
            [legacy],
            new Dictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>>());

        prepared.Should().HaveCount(1);
        prepared[0].Text.Should().Contain("Ältere technische Aufzeichnung");
        prepared[0].Text.Should().NotContain("GEHEIME-REGEL");
        prepared[0].Text.Should().NotContain("Verstärkung des Systemprompts");
    }

    /// <summary>Gleichstand der Millisekunden-Zeitstempel: Tokenweise ACP-Fragmente können
    /// innerhalb derselben gespeicherten Millisekunde in beliebiger Reihenfolge durable liegen.
    /// Ohne eine durable Sequence ist ihre Reihenfolge dann nicht beweisbar — die Kompatibilitätsschicht
    /// darf sie deshalb niemals wörtlich konkatenieren, sondern muss die dokumentierte unsichere
    /// Zusammenfassung als ältere Aufzeichnung kennzeichnen.</summary>
    [Fact]
    public void PrepareForDisplay_LegacyChunksWithIdenticalTimestamps_DoesNotConcatenateVerbatim()
    {
        var projectId = Guid.NewGuid();
        var sameMillisecond = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        var first = Entry(projectId, "agent", "EDE_", timestamp: sameMillisecond);
        var second = Entry(projectId, "agent", "DEVIN_OR", timestamp: sameMillisecond);
        var third = Entry(projectId, "agent", "CHESTRATOR", timestamp: sameMillisecond);

        var prepared = ProjectOrchestrationTranscriptCompatibility.PrepareForDisplay(
            [first, second, third],
            new Dictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>>());

        prepared.Should().HaveCount(1);
        prepared[0].Text.Should().StartWith("Ältere Aufzeichnung",
            "bei identischen Zeitstempeln ohne durable Sequence ist die Fragmentreihenfolge nicht beweisbar — keine wörtliche Konkatenation");
    }

    /// <summary>Auch ein einzelner Gleichstand innerhalb eines sonst zeitlich gestaffelten Laufs
    /// entwertet die Zusammengehörigkeit: Die betroffene Teilmenge ist nicht mehr beweisbar geordnet,
    /// also wird der gesamte Lauf konservativ als unsichere ältere Aufzeichnung gekennzeichnet.</summary>
    [Fact]
    public void PrepareForDisplay_LegacyRunWithPartialTimestampTie_DoesNotConcatenateVerbatim()
    {
        var projectId = Guid.NewGuid();
        var first = Entry(projectId, "agent", "EDE_", timestamp: DateTimeOffset.Parse("2026-01-01T10:00:00Z"));
        var second = Entry(projectId, "agent", "DEVIN_OR", timestamp: DateTimeOffset.Parse("2026-01-01T10:00:00.500Z"));
        var third = Entry(projectId, "agent", "CHESTRATOR", timestamp: DateTimeOffset.Parse("2026-01-01T10:00:00.500Z"));

        var prepared = ProjectOrchestrationTranscriptCompatibility.PrepareForDisplay(
            [first, second, third],
            new Dictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>>());

        prepared.Should().HaveCount(1);
        prepared[0].Text.Should().StartWith("Ältere Aufzeichnung",
            "der partielle Gleichstand macht die Reihenfolge des Laufs unbeweisbar");
    }

    /// <summary>Neue konsolidierte Zeilen bleiben unverändert, selbst wenn ihr Text zufällig wie
    /// ein früheres Fragment aussieht. Die Kompatibilitätsschicht darf neue durable Gruppierungen
    /// nicht erneut ratend verändern.</summary>
    [Fact]
    public void PrepareForDisplay_NewConsolidatedRow_IsNotReinterpreted()
    {
        var entry = Entry(Guid.NewGuid(), "agent", "EDE_DEVIN_OR");
        entry.TurnId = "turn-1";
        entry.Sequence = 9;
        entry.GroupId = "text-1";

        var prepared = ProjectOrchestrationTranscriptCompatibility.PrepareForDisplay(
            [entry],
            new Dictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>>());

        prepared.Should().HaveCount(1);
        prepared[0].Text.Should().Be("EDE_DEVIN_OR");
        prepared[0].TurnId.Should().Be("turn-1");
        prepared[0].Sequence.Should().Be(9);
    }

    private static ProjectOrchestrationTranscriptEntry Entry(
        Guid projectId,
        string entryType,
        string text,
        DateTimeOffset? timestamp = null,
        Guid? batchId = null)
        => new()
        {
            ProjectId = projectId,
            EntryType = entryType,
            Text = text,
            TimestampUtc = timestamp ?? DateTimeOffset.Parse("2026-01-01T10:00:00Z"),
            SessionId = "session-1",
            BatchId = batchId,
        };
}
