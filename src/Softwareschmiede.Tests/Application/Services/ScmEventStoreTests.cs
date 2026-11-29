using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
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
