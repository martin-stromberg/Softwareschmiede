using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests der mengenbeschränkten Klärungsabfrage des <see cref="ScmEventStore"/>.</summary>
public sealed class ScmEventStoreTests : IDisposable
{
    private readonly Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext _db = TestDbContextFactory.Create();
    private readonly ScmEventStore _sut;

    /// <summary>Initialisiert die Testdatenbank.</summary>
    public ScmEventStoreTests()
    {
        _sut = new ScmEventStore(_db, new ScmEventChangeNotifier(), TimeProvider.System);
    }

    /// <summary>Dispose.</summary>
    public void Dispose() => _db.Dispose();

    /// <summary>Ein Ereignis im Klärungsstatus markiert seine Aufgabe als klärungsbedürftig.</summary>
    [Theory]
    [InlineData(ScmIncomingEventStatus.VerarbeitungUngeklärt)]
    [InlineData(ScmIncomingEventStatus.ZustellungUngewiss)]
    public async Task GetWorkItemIdsNeedingClarificationAsync_ShouldReturnTaskId_WhenEventInClarificationStatus(string status)
    {
        var workItemId = Guid.NewGuid();
        AddEvent(workItemId, status);

        var result = await _sut.GetWorkItemIdsNeedingClarificationAsync([workItemId], TestContext.Current.CancellationToken);

        result.Should().BeEquivalentTo([workItemId]);
    }

    /// <summary>Ein Wartend-Ereignis mit Hard-Stop (NextAttemptUtc = long.MaxValue) zählt als klärungsbedürftig.</summary>
    [Fact]
    public async Task GetWorkItemIdsNeedingClarificationAsync_ShouldReturnTaskId_WhenEventIsHardStoppedWaiting()
    {
        var workItemId = Guid.NewGuid();
        AddEvent(workItemId, ScmIncomingEventStatus.Wartend, nextAttemptUtc: long.MaxValue);

        var result = await _sut.GetWorkItemIdsNeedingClarificationAsync([workItemId], TestContext.Current.CancellationToken);

        result.Should().BeEquivalentTo([workItemId]);
    }

    /// <summary>Ein reguläres Wartend-Ereignis (mit geplantem Neuversuch) zählt nicht als klärungsbedürftig.</summary>
    [Fact]
    public async Task GetWorkItemIdsNeedingClarificationAsync_ShouldNotReturnTaskId_WhenEventIsRegularWaiting()
    {
        var workItemId = Guid.NewGuid();
        AddEvent(workItemId, ScmIncomingEventStatus.Wartend,
            nextAttemptUtc: DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds());

        var result = await _sut.GetWorkItemIdsNeedingClarificationAsync([workItemId], TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    /// <summary>Ereignisse anderer Aufgaben oder ohne Klärungsstatus markieren die Aufgabe nicht.</summary>
    [Fact]
    public async Task GetWorkItemIdsNeedingClarificationAsync_ShouldIgnoreOtherTasksAndNonClarificationStatuses()
    {
        var workItemId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        AddEvent(otherId, ScmIncomingEventStatus.VerarbeitungUngeklärt);
        AddEvent(workItemId, ScmIncomingEventStatus.InBearbeitung);
        AddEvent(workItemId, ScmIncomingEventStatus.Verarbeitet);

        var result = await _sut.GetWorkItemIdsNeedingClarificationAsync([workItemId], TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    /// <summary>Eine leere Id-Menge liefert eine leere Menge ohne Fehler.</summary>
    [Fact]
    public async Task GetWorkItemIdsNeedingClarificationAsync_ShouldReturnEmpty_WhenIdSetIsEmpty()
    {
        var result = await _sut.GetWorkItemIdsNeedingClarificationAsync([], TestContext.Current.CancellationToken);

        result.Should().BeEmpty();
    }

    /// <summary>Der Push-Eingang erzeugt ein normales persistentes Kernereignis, ohne einen Pull-Checkpoint zu schreiben.</summary>
    [Fact]
    public async Task AcceptPushedObservationAsync_ShouldCreateCoreEvent_WithoutCheckpoint()
    {
        var workItemId = Guid.NewGuid();
        var observation = CreateObservation("$Softwareschmiede bitte prüfen");

        using var db = CreateSqliteDb(out var sut);
        var eventId = await sut.AcceptPushedObservationAsync(workItemId, observation, ct: TestContext.Current.CancellationToken);

        eventId.Should().NotBeNull();
        var item = await db.ScmIncomingEvents.SingleAsync(x => x.EventKey == observation.EventKey, TestContext.Current.CancellationToken);
        item.WorkItemId.Should().Be(workItemId);
        item.Status.Should().Be(ScmIncomingEventStatus.Aufgenommen);
        (await db.ScmObservationCheckpoints.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Der Push-Eingang dedupliziert über denselben EventKey wie der Pull-Eingang.</summary>
    [Fact]
    public async Task AcceptPushedObservationAsync_ShouldDeduplicateSameEventKey()
    {
        var workItemId = Guid.NewGuid();
        var observation = CreateObservation("$Softwareschmiede bitte prüfen");
        using var db = CreateSqliteDb(out var sut);
        var first = await sut.AcceptPushedObservationAsync(workItemId, observation, ct: TestContext.Current.CancellationToken);

        var second = await sut.AcceptPushedObservationAsync(workItemId, observation, ct: TestContext.Current.CancellationToken);

        second.Should().Be(first);
        (await db.ScmIncomingEvents.CountAsync(x => x.EventKey == observation.EventKey, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Eine nicht triggernde Beobachtung bleibt eine validierte Verwerfung des Kerns und erzeugt keinen Parallelweg.</summary>
    [Fact]
    public async Task AcceptPushedObservationAsync_ShouldReturnNull_WhenTriggerValidationRejects()
    {
        var observation = CreateObservation("ohne auslösendes keyword");

        using var db = CreateSqliteDb(out var sut);
        var eventId = await sut.AcceptPushedObservationAsync(Guid.NewGuid(), observation, ct: TestContext.Current.CancellationToken);

        eventId.Should().BeNull();
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        (await db.ScmContentSnapshots.CountAsync(x => x.ContentKey == observation.ContentKey, TestContext.Current.CancellationToken)).Should().Be(1);
        (await db.ScmObservationCheckpoints.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }


    private static Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext CreateSqliteDb(out ScmEventStore store)
    {
        var path = Path.Combine(Path.GetTempPath(), "scm-event-store-" + Guid.NewGuid().ToString("N") + ".db");
        var db = TestDbContextFactory.CreateSqlite($"Data Source={path};Pooling=False");
        db.Database.EnsureCreated();
        store = new ScmEventStore(db, new ScmEventChangeNotifier(), TimeProvider.System);
        return db;
    }

    private static ScmEventObservation CreateObservation(string body)
    {
        var repository = new ScmEventRepository("test-scm", "github.com", "R_1", "owner", "repo", "U_1", "U_1", "owner", true);
        var now = DateTimeOffset.UtcNow;
        return new ScmEventObservation(new ScmEventReference(repository, ScmReferenceKind.Issue, 7),
            ScmContentKind.IssueComment, "C_1", "42", now, now, null, "U_1", "owner", null, null,
            body, "https://github.com/owner/repo/issues/7#issuecomment-1", now);
    }

    private void AddEvent(Guid workItemId, string status, long? nextAttemptUtc = null)
    {
        _db.ScmIncomingEvents.Add(new ScmIncomingEvent
        {
            WorkItemId = workItemId,
            EventKey = $"test/{Guid.NewGuid():N}",
            Status = status,
            NextAttemptUtc = nextAttemptUtc,
            ReceivedUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });
        _db.SaveChanges();
    }
}
