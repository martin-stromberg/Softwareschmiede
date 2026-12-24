using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Statistics.Calculation;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Unit-Tests des <see cref="RepositoryStatisticsStore"/> gegen In-Memory-SQLite.</summary>
public sealed class RepositoryStatisticsStoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static (StatusServerTestDb Db, RepositoryStatisticsStore Store, MutableTimeProvider Time) CreateStore()
    {
        var db = new StatusServerTestDb();
        var time = new MutableTimeProvider(Start);
        return (db, new RepositoryStatisticsStore(db.Context, time), time);
    }

    /// <summary>UpsertCatalogEntry ErzeugtEintragBeiErsterSichtung.</summary>
    [Fact]
    public async Task UpsertCatalogEntry_ErzeugtEintragBeiErsterSichtung()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        var entry = await arrangement.Store.UpsertCatalogEntryAsync(42, "Octo", "Demo", "https://github.com/octo/demo", Start.AddYears(-2), RepositoryDiscoverySource.Configured, updateCanonicalMetadata: true, cancellationToken: TestContext.Current.CancellationToken);

        entry.RepositoryId.Should().Be(42);
        entry.FullName.Should().Be("Octo/Demo");
        entry.FullNameNormalized.Should().Be("octo/demo");
        entry.Sources.Should().Be((int)RepositoryDiscoverySource.Configured);
        entry.FirstSeenUtc.Should().Be(Start);
    }

    /// <summary>UpsertCatalogEntry VerknuepftQuellenflagsOhneDublette.</summary>
    [Fact]
    public async Task UpsertCatalogEntry_VerknuepftQuellenflagsOhneDublette()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await arrangement.Store.UpsertCatalogEntryAsync(42, "octo", "demo", null, null, RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
        arrangement.Time.Advance(TimeSpan.FromHours(1));
        var entry = await arrangement.Store.UpsertCatalogEntryAsync(42, "octo", "demo", null, null, RepositoryDiscoverySource.Webhook, false, TestContext.Current.CancellationToken);

        var count = await arrangement.Db.Context.GitHubRepositoryCatalogEntries.CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        count.Should().Be(1, "dieselbe numerische Id erzeugt keine Dublette");
        entry.Sources.Should().Be((int)(RepositoryDiscoverySource.Configured | RepositoryDiscoverySource.Webhook));
        entry.LastSeenUtc.Should().Be(Start.AddHours(1));
        entry.FirstSeenUtc.Should().Be(Start);
    }

    /// <summary>UpsertCatalogEntry UebernimmtKanonischeMetadatenNurVonVertrauenswuerdigenQuellen.</summary>
    [Fact]
    public async Task UpsertCatalogEntry_UebernimmtKanonischeMetadatenNurVonVertrauenswuerdigenQuellen()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await arrangement.Store.UpsertCatalogEntryAsync(42, "octo", "demo", "https://github.com/octo/demo", Start.AddYears(-1), RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);

        // Nicht vertrauenswürdige Sichtung mit abweichendem Namen: Metadaten bleiben.
        var entry = await arrangement.Store.UpsertCatalogEntryAsync(42, "angreifer", "faelschung", null, null, RepositoryDiscoverySource.AppSnapshot, false, TestContext.Current.CancellationToken);
        entry.FullName.Should().Be("octo/demo");

        // Vertrauenswürdige Quelle nach Umbenennung: kanonischer Name wird aktualisiert.
        var renamed = await arrangement.Store.UpsertCatalogEntryAsync(42, "octo", "demo-neu", "https://github.com/octo/demo-neu", null, RepositoryDiscoverySource.AppInstallation, true, TestContext.Current.CancellationToken);
        renamed.FullName.Should().Be("octo/demo-neu");
        renamed.FullNameNormalized.Should().Be("octo/demo-neu");
    }

    /// <summary>UpsertIssue IstIdempotentUndErhoehtNurLastSeen.</summary>
    [Fact]
    public async Task UpsertIssue_IstIdempotentUndErhoehtNurLastSeen()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);

        var first = new GitHubRepositoryIssue
        {
            RepositoryId = 42,
            Number = 7,
            IssueId = 7007,
            State = "open",
            CreatedUtc = Start.AddDays(-3),
            UpdatedUtc = Start.AddDays(-1),
        };
        await arrangement.Store.UpsertIssueAsync(first, Start, TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        arrangement.Time.Advance(TimeSpan.FromHours(2));
        var second = new GitHubRepositoryIssue
        {
            RepositoryId = 42,
            Number = 7,
            IssueId = 7007,
            State = "closed",
            CreatedUtc = Start.AddDays(-3),
            UpdatedUtc = Start,
            ClosedUtc = Start,
        };
        var upserted = await arrangement.Store.UpsertIssueAsync(second, arrangement.Time.GetUtcNow(), TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var count = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        count.Should().Be(1);
        upserted.State.Should().Be("closed");
        upserted.FirstSeenUtc.Should().Be(Start, "FirstSeen bleibt unverändert");
        upserted.LastSeenUtc.Should().Be(Start.AddHours(2));
    }

    /// <summary>MaintainReconstructedEvents SchreibtOpenedUndClosedIdempotent.</summary>
    [Fact]
    public async Task MaintainReconstructedEvents_SchreibtOpenedUndClosedIdempotent()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        var issue = new GitHubRepositoryIssue
        {
            RepositoryId = 42,
            Number = 7,
            IssueId = 7007,
            State = "closed",
            CreatedUtc = Start.AddDays(-3),
            UpdatedUtc = Start,
            ClosedUtc = Start.AddDays(-1),
        };
        await arrangement.Store.UpsertIssueAsync(issue, Start, TestContext.Current.CancellationToken);
        await arrangement.Store.MaintainReconstructedEventsAsync(issue, TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Zweite identische Pflege erzeugt keine Duplikate.
        await arrangement.Store.MaintainReconstructedEventsAsync(issue, TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var events = await arrangement.Db.Context.GitHubRepositoryIssueEvents.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        events.Should().HaveCount(2);
        events.Should().Contain(v => v.EventType == "opened" && v.OccurredUtc == Start.AddDays(-3) && v.IsReconstructed);
        events.Should().Contain(v => v.EventType == "closed" && v.OccurredUtc == Start.AddDays(-1) && v.IsReconstructed);
    }

    /// <summary>MaintainReconstructedEvents ErsetztVeralteteRekonstruierteClosedZeilen.</summary>
    [Fact]
    public async Task MaintainReconstructedEvents_ErsetztVeralteteRekonstruierteClosedZeilen()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        var issue = new GitHubRepositoryIssue
        {
            RepositoryId = 42,
            Number = 7,
            IssueId = 7007,
            State = "closed",
            CreatedUtc = Start.AddDays(-3),
            UpdatedUtc = Start,
            ClosedUtc = Start.AddDays(-1),
        };
        await arrangement.Store.UpsertIssueAsync(issue, Start, TestContext.Current.CancellationToken);
        await arrangement.Store.MaintainReconstructedEventsAsync(issue, TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Neuerer closed_at (Reopen + erneutes Schließen): alte rekonstruierte Zeile wird ersetzt.
        issue.ClosedUtc = Start;
        await arrangement.Store.MaintainReconstructedEventsAsync(issue, TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var closedEvents = await arrangement.Db.Context.GitHubRepositoryIssueEvents
            .Where(v => v.EventType == "closed")
            .ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        closedEvents.Should().ContainSingle();
        closedEvents[0].OccurredUtc.Should().Be(Start);
    }

    /// <summary>TryAcquireLease GewinntNurEinmalFuerDenselbenKandidaten.</summary>
    [Fact]
    public async Task TryAcquireLease_GewinntNurEinmalFuerDenselbenKandidaten()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.Queued,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            QueuedAtUtc = Start,
            CreatedUtc = Start,
            UpdatedUtc = Start,
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var leaseUntil = Start.AddMinutes(2);
        var firstWin = await arrangement.Store.TryAcquireLeaseAsync(42, "worker-a", leaseUntil, TestContext.Current.CancellationToken);
        firstWin.Should().BeTrue();

        // Zweites UPDATE verliert, weil der Status nun Running mit gültiger Lease ist.
        var secondWin = await arrangement.Store.TryAcquireLeaseAsync(42, "worker-b", leaseUntil, TestContext.Current.CancellationToken);
        secondWin.Should().BeFalse();

        var state = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Running);
        state.LeaseOwner.Should().Be("worker-a");
    }

    /// <summary>TryAcquireLease UebernimmtVerwaisteRunningLeaseNachAblauf.</summary>
    [Fact]
    public async Task TryAcquireLease_UebernimmtVerwaisteRunningLeaseNachAblauf()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.Running,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            LeaseOwner = "abgestuerzter-worker",
            LeaseUntilUtc = Start.AddMinutes(-1),
            QueuedAtUtc = Start.AddHours(-1),
            CreatedUtc = Start.AddHours(-1),
            UpdatedUtc = Start.AddHours(-1),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var win = await arrangement.Store.TryAcquireLeaseAsync(42, "neuer-worker", Start.AddMinutes(2), TestContext.Current.CancellationToken);
        win.Should().BeTrue("eine abgelaufene Lease gilt als verwaist");

        var state = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state!.LeaseOwner.Should().Be("neuer-worker");
    }

    /// <summary>FindNextDueCandidate SortiertNachQueuedAtUtcUndRepositoryId.</summary>
    [Fact]
    public async Task FindNextDueCandidate_SortiertNachQueuedAtUtcUndRepositoryId()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store, 42);
        await SeedCatalogAsync(arrangement.Store, 43);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.AddRange(
            new GitHubRepositoryStatisticsSyncState
            {
                RepositoryId = 43,
                Status = GitHubRepositoryStatisticsSyncStatus.Queued,
                QueuedAtUtc = Start.AddMinutes(5),
                CreatedUtc = Start,
                UpdatedUtc = Start,
            },
            new GitHubRepositoryStatisticsSyncState
            {
                RepositoryId = 42,
                Status = GitHubRepositoryStatisticsSyncStatus.Queued,
                QueuedAtUtc = Start,
                CreatedUtc = Start,
                UpdatedUtc = Start,
            });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var candidate = await arrangement.Store.FindNextDueCandidateAsync(TestContext.Current.CancellationToken);
        candidate!.RepositoryId.Should().Be(42, "der älteste Einreihzeitpunkt gewinnt");
    }

    /// <summary>FindNextDueCandidate IgnoriertNichtFaelligesWaitingForRetry.</summary>
    [Fact]
    public async Task FindNextDueCandidate_IgnoriertNichtFaelligesWaitingForRetry()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.WaitingForRetry,
            NextRetryUtc = Start.AddMinutes(10),
            QueuedAtUtc = Start,
            CreatedUtc = Start,
            UpdatedUtc = Start,
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var notDue = await arrangement.Store.FindNextDueCandidateAsync(TestContext.Current.CancellationToken);
        notDue.Should().BeNull("vor NextRetryUtc startet nichts");

        arrangement.Time.Advance(TimeSpan.FromMinutes(11));
        var due = await arrangement.Store.FindNextDueCandidateAsync(TestContext.Current.CancellationToken);
        due.Should().NotBeNull("nach NextRetryUtc wird der Lauf fällig");
    }

    /// <summary>ReplaceAggregates ErsetztSnapshotUndPunkteAtomar.</summary>
    [Fact]
    public async Task ReplaceAggregates_ErsetztSnapshotUndPunkteAtomar()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);

        var snapshot = new GitHubRepositoryStatisticsSnapshot
        {
            RepositoryId = 42,
            OpenIssuesCount = 3,
            ClosedIssuesCount = 5,
            TrendState = RepositoryStatisticsTrendState.Stable,
            ComputedUtc = Start,
            DataThroughUtc = Start.AddMinutes(-1),
        };
        var monthly = new[]
        {
            new GitHubRepositoryStatisticsMonthlyPoint
            {
                RepositoryId = 42,
                MonthKey = "2026-06",
                MonthStartUtc = Start,
                MonthEndUtc = Start.AddDays(30),
                NewIssuesCount = 4,
                ClosedIssuesCount = 2,
                BacklogEnd = 3,
            },
        };
        var backlog = new[]
        {
            new GitHubRepositoryStatisticsBacklogPoint { RepositoryId = 42, DateKey = "2026-06-01", BacklogEnd = 2 },
        };

        await arrangement.Store.ReplaceAggregatesAsync(snapshot, monthly, backlog, TestContext.Current.CancellationToken);
        // Zweites Ersetzen mit veränderten Werten: alte Aggregate werden entfernt.
        snapshot.OpenIssuesCount = 9;
        await arrangement.Store.ReplaceAggregatesAsync(snapshot, monthly, backlog, TestContext.Current.CancellationToken);

        var snapshots = await arrangement.Db.Context.GitHubRepositoryStatisticsSnapshots.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        snapshots.Should().ContainSingle();
        snapshots[0].OpenIssuesCount.Should().Be(9);
        var monthlyCount = await arrangement.Db.Context.GitHubRepositoryStatisticsMonthlyPoints.CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        monthlyCount.Should().Be(1);
    }

    /// <summary>DeleteIssue EntferntZeileNachVerifikation.</summary>
    [Fact]
    public async Task DeleteIssue_EntferntZeileNachVerifikation()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryIssues.Add(new GitHubRepositoryIssue
        {
            RepositoryId = 42,
            Number = 7,
            IssueId = 7007,
            State = "open",
            CreatedUtc = Start,
            UpdatedUtc = Start,
            FirstSeenUtc = Start,
            LastSeenUtc = Start,
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var deleted = await arrangement.Store.DeleteIssueAsync(42, 7, TestContext.Current.CancellationToken);
        deleted.Should().BeTrue();
        var count = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        count.Should().Be(0);

        var missing = await arrangement.Store.DeleteIssueAsync(42, 7, TestContext.Current.CancellationToken);
        missing.Should().BeFalse();
    }

    /// <summary>TryRenewLeaseOwnerChecked erneuert die Lease nur für den eigenen Besitzer
    /// und verweigert die Erneuerung bei Fremdbesitz oder nicht laufendem Status atomar.</summary>
    [Fact]
    public async Task TryRenewLeaseOwnerChecked_GewinntNurFuerEigenenBesitzerImLaufendenStatus()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.Running,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            LeaseOwner = "worker-a",
            LeaseUntilUtc = Start.AddMinutes(2),
            QueuedAtUtc = Start,
            CreatedUtc = Start,
            UpdatedUtc = Start,
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var foreignRenewal = await arrangement.Store.TryRenewLeaseOwnerCheckedAsync(
            42, "worker-b", Start.AddMinutes(4), TestContext.Current.CancellationToken);
        foreignRenewal.Should().BeFalse("eine fremde Lease darf nicht überschrieben werden");

        var ownRenewal = await arrangement.Store.TryRenewLeaseOwnerCheckedAsync(
            42, "worker-a", Start.AddMinutes(4), TestContext.Current.CancellationToken);
        ownRenewal.Should().BeTrue("die eigene laufende Lease wird erneuert");

        arrangement.Db.Context.ChangeTracker.Clear();
        var state = await arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates
            .AsNoTracking()
            .SingleAsync(s => s.RepositoryId == 42, TestContext.Current.CancellationToken);
        state.LeaseOwner.Should().Be("worker-a");
        state.LeaseUntilUtc.Should().Be(Start.AddMinutes(4),
            "nur die owner-geprüfte eigene Erneuerung wurde geschrieben");

        // Ein bereits abgeschlossener Lauf (kein Running-Status) verweigert die Erneuerung.
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 43,
            Status = GitHubRepositoryStatisticsSyncStatus.Succeeded,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            QueuedAtUtc = Start,
            CreatedUtc = Start,
            UpdatedUtc = Start,
        });
        arrangement.Db.Context.GitHubRepositoryCatalogEntries.Add(new GitHubRepositoryCatalogEntry
        {
            RepositoryId = 43,
            Owner = "octo",
            Name = "zwei",
            FullName = "octo/zwei",
            FullNameNormalized = "octo/zwei",
            FirstSeenUtc = Start,
            LastSeenUtc = Start,
            UpdatedUtc = Start,
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var completedRenewal = await arrangement.Store.TryRenewLeaseOwnerCheckedAsync(
            43, "worker-a", Start.AddMinutes(4), TestContext.Current.CancellationToken);
        completedRenewal.Should().BeFalse("ohne Running-Status gibt es keine aktive Lease dieser Aktivierung");
    }

    private static async Task SeedCatalogAsync(RepositoryStatisticsStore store, long repositoryId = 42)
    {
        await store.UpsertCatalogEntryAsync(
            repositoryId, "octo", "demo", null, null, RepositoryDiscoverySource.Configured, true);
    }
}
