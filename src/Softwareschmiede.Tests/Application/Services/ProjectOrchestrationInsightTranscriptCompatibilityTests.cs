using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Datenbanknahe Lesetests des Insight-Service: Die Anzeigequelle liefert keine rohen
/// Legacy-Chunkzeilen oder technischen Altprompts mehr, ohne die gespeicherten Originalzeilen zu
/// verändern, und nutzt die neue durable Sequence als exakten Tiebreaker gleicher Zeitstempel.</summary>
public sealed class ProjectOrchestrationInsightTranscriptCompatibilityTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), "sws-insight-transcript-" + Guid.NewGuid().ToString("N") + ".db");

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            if (File.Exists(_dbPath))
                File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Legacy-Fragmente werden im Service bereits konsolidiert geliefert; alte
    /// event-batch-Prompts werden aus den durable Ereignissen kuratiert. In der Datenbank bleiben
    /// die Originaltexte anschließend unverändert erhalten.</summary>
    [Fact]
    public async Task ListTranscript_LegacyRows_ReturnsCuratedNonDestructiveProjection()
    {
        var projectId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        await SeedLegacyTranscriptAsync(projectId, batchId);

        var result = await CreateService().ListTranscriptAsync(projectId, ct: TestContext.Current.CancellationToken);

        var agentRows = result.Where(x => x.EntryType == "agent").ToArray();
        agentRows.Should().HaveCount(1, "die Lesefassung zeigt den direkten Fragmentlauf als eine Nachricht");
        agentRows[0].Text.Should().Be("EDE_DEVIN_OR vollständig.");
        result.Should().NotContain(x => x.Text.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal));
        result.Should().NotContain(x => x.Text.Contains("top-secret", StringComparison.Ordinal));
        var eventRows = result.Where(x => x.EntryType == "event").ToArray();
        eventRows.Should().HaveCount(1);
        eventRows[0].Text.Should().Contain("Issue erstellt").And.Contain("Issue #42");

        await using var verification = TestDbContextFactory.CreateSqlite($"Data Source={_dbPath}");
        var persistedTexts = await verification.ProjectOrchestrationTranscriptEntries.AsNoTracking()
            .Where(x => x.ProjectId == projectId)
            .OrderBy(x => x.TimestampUtc)
            .Select(x => x.Text)
            .ToListAsync(TestContext.Current.CancellationToken);
        persistedTexts.Should().Contain("EDE_");
        persistedTexts.Should().Contain(x => x.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal),
            "die Kompatibilität ist nicht-destruktiv und verändert die Altzeilen nicht");
    }

    /// <summary>Bei gleichen Zeitstempeln entscheidet bei neuen Zeilen die durable Sequence über
    /// die Lesefolge — nicht die zufällige Guid- oder Einfügereihenfolge.</summary>
    [Fact]
    public async Task ListTranscript_NewRowsWithSameTimestamp_OrdersByDurableSequence()
    {
        var projectId = Guid.NewGuid();
        var timestamp = DateTimeOffset.Parse("2026-01-03T10:00:00Z");
        await using (var seed = TestDbContextFactory.CreateSqlite($"Data Source={_dbPath}"))
        {
            await seed.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
            seed.Projects.Add(new Project { Id = projectId, Name = "Transkriptfolge", CreatedAt = DateTimeOffset.UtcNow });
            seed.ProjectOrchestrationTranscriptEntries.Add(NewEntry(projectId, "agent", "zweite Zeile", timestamp, sequence: 2, turnId: "turn-a"));
            seed.ProjectOrchestrationTranscriptEntries.Add(NewEntry(projectId, "agent", "erste Zeile", timestamp, sequence: 1, turnId: "turn-a"));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var result = await CreateService().ListTranscriptAsync(projectId, ct: TestContext.Current.CancellationToken);

        result.Select(x => x.Text).Should().Equal("erste Zeile", "zweite Zeile");
    }

    private async Task SeedLegacyTranscriptAsync(Guid projectId, Guid batchId)
    {
        await using var db = TestDbContextFactory.CreateSqlite($"Data Source={_dbPath}");
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        db.Projects.Add(new Project { Id = projectId, Name = "Legacy-Transkript", CreatedAt = DateTimeOffset.UtcNow });
        var baseTime = DateTimeOffset.Parse("2026-01-01T10:00:00Z");
        db.ProjectOrchestrationTranscriptEntries.Add(LegacyEntry(projectId, "agent", "EDE_", baseTime));
        db.ProjectOrchestrationTranscriptEntries.Add(LegacyEntry(projectId, "agent", "DEVIN_OR", baseTime.AddMilliseconds(500)));
        db.ProjectOrchestrationTranscriptEntries.Add(LegacyEntry(projectId, "agent", " vollständig.", baseTime.AddSeconds(1)));
        db.ProjectOrchestrationTranscriptEntries.Add(LegacyEntry(
            projectId,
            "event-batch",
            "Prompt BEGIN_UNTRUSTED_EVENT_DATA_abcdef {\"secret\":\"top-secret\"} END_UNTRUSTED_EVENT_DATA_abcdef",
            baseTime.AddSeconds(2),
            batchId));
        db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            ProjectId = projectId,
            BatchId = batchId,
            LocalSequence = 1,
            EventKey = "legacy-event",
            EventType = "issues.opened",
            Kind = "issueOpened",
            OccurredUtc = baseTime.AddSeconds(2),
            IngestedUtc = baseTime.AddSeconds(2),
            NormalizedPayload = "{\"Reference\":{\"Kind\":\"Issue\",\"Number\":42},\"Repository\":{\"FullName\":\"owner/repo\"}}",
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static ProjectOrchestrationTranscriptEntry LegacyEntry(Guid projectId, string entryType, string text, DateTimeOffset timestamp, Guid? batchId = null)
        => new()
        {
            ProjectId = projectId,
            EntryType = entryType,
            Text = text,
            TimestampUtc = timestamp,
            SessionId = "legacy-session",
            BatchId = batchId,
        };

    private static ProjectOrchestrationTranscriptEntry NewEntry(Guid projectId, string entryType, string text, DateTimeOffset timestamp, long sequence, string turnId)
        => new()
        {
            ProjectId = projectId,
            EntryType = entryType,
            Text = text,
            TimestampUtc = timestamp,
            SessionId = "session",
            Sequence = sequence,
            TurnId = turnId,
        };

    private ProjectOrchestrationInsightService CreateService()
    {
        var db = TestDbContextFactory.CreateSqlite($"Data Source={_dbPath}");
        return new ProjectOrchestrationInsightService(db, null!);
    }
}
