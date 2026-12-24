using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Endpoints;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Statistics.Calculation;
using Softwareschmiede.StatusServer.Statistics.Svg;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Fokussierte Regressionstests der Review-Korrekturen: atomarer Queue-Übergang
/// ohne Lease-Überschreibung (M1/N8), Frischeprüfung am fachlichen Datenstand (Priorität 2),
/// Wiedereröffnungs-Bereinigung rekonstruierter Events (N1) sowie Meta-Refresh- und
/// Trend-Darstellung der Statistikseite (Priorität 3, U7/U9).</summary>
public sealed class RepositoryStatisticsReviewRegressionTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static (StatusServerTestDb Db, RepositoryStatisticsStore Store, MutableTimeProvider Time) CreateStore()
    {
        var db = new StatusServerTestDb();
        var time = new MutableTimeProvider(Start);
        return (db, new RepositoryStatisticsStore(db.Context, time), time);
    }

    private static async Task SeedCatalogAsync(RepositoryStatisticsStore store, long repositoryId = 42)
    {
        await store.UpsertCatalogEntryAsync(
            repositoryId, "octo", "demo", null, null, RepositoryDiscoverySource.Configured, true);
    }

    private static GitHubRepositoryStatisticsSyncState SeedState(
        GitHubRepositoryStatisticsSyncStatus status,
        DateTimeOffset? leaseUntil = null) => new()
        {
            RepositoryId = 42,
            Status = status,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            LeaseOwner = leaseUntil is not null ? "worker-a" : null,
            LeaseUntilUtc = leaseUntil,
            QueuedAtUtc = Start.AddMinutes(-10),
            CreatedUtc = Start.AddMinutes(-10),
            UpdatedUtc = Start.AddMinutes(-5),
        };

    /// <summary>M1/N8: Eine fachliche Anforderung darf eine atomar gewonnene Worker-Lease niemals überschreiben.</summary>
    [Fact]
    public async Task TryEnqueueScan_UeberschreibtAktiveWorkerLeaseNicht()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(SeedState(
            GitHubRepositoryStatisticsSyncStatus.Running, leaseUntil: Start.AddMinutes(5)));
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var enqueued = await arrangement.Store.TryEnqueueScanAsync(
            42, resetScanWindow: true, GitHubRepositoryStatisticsScanKind.Full, TestContext.Current.CancellationToken);

        enqueued.Should().BeFalse("eine gültig laufende Lease ist ein verlorenes Rennen, kein Überschreiben");
        var state = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Running);
        state.LeaseOwner.Should().Be("worker-a");
        state.LeaseUntilUtc.Should().Be(Start.AddMinutes(5));
    }

    /// <summary>M1: Der atomare Übergang setzt Scanfenster/Fortschritt im selben Statement zurück.</summary>
    [Fact]
    public async Task TryEnqueueScan_SetztScanfensterUndFortschrittBeiResetAtomarZurueck()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.Failed,
            ScanKind = GitHubRepositoryStatisticsScanKind.Incremental,
            ScanStartedUtc = Start.AddHours(-2),
            ScanSinceUtc = Start.AddHours(-3),
            ScanThroughUtc = Start.AddHours(-2),
            NextPage = 7,
            ProcessedPages = 6,
            ProcessedIssueCount = 550,
            SkippedPullRequestCount = 40,
            LastError = "network: boom",
            LastErrorUtc = Start.AddMinutes(-30),
            QueuedAtUtc = Start.AddHours(-2),
            CreatedUtc = Start.AddHours(-2),
            UpdatedUtc = Start.AddMinutes(-30),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var enqueued = await arrangement.Store.TryEnqueueScanAsync(
            42, resetScanWindow: true, GitHubRepositoryStatisticsScanKind.Full, TestContext.Current.CancellationToken);

        enqueued.Should().BeTrue();
        var state = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Queued);
        state.ScanKind.Should().Be(GitHubRepositoryStatisticsScanKind.Full);
        state.ScanStartedUtc.Should().BeNull();
        state.ScanSinceUtc.Should().BeNull();
        state.ScanThroughUtc.Should().BeNull();
        state.NextPage.Should().Be(1);
        state.ProcessedPages.Should().Be(0);
        state.ProcessedIssueCount.Should().Be(0);
        state.SkippedPullRequestCount.Should().Be(0);
        state.LastError.Should().BeNull();
        state.LastErrorUtc.Should().BeNull();
    }

    /// <summary>M1: Ohne Reset bleiben die Fortsetzungsmarken eines unterbrochenen Laufs erhalten.</summary>
    [Fact]
    public async Task TryEnqueueScan_BehaeltFortsetzungsmarkenOhneReset()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.Running,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            ScanStartedUtc = Start.AddHours(-2),
            ScanSinceUtc = Start.AddYears(-1),
            ScanThroughUtc = Start.AddHours(-3),
            NextPage = 7,
            ProcessedPages = 6,
            ProcessedIssueCount = 550,
            LeaseOwner = "verwaist",
            LeaseUntilUtc = Start.AddMinutes(-1),
            QueuedAtUtc = Start.AddHours(-2),
            CreatedUtc = Start.AddHours(-2),
            UpdatedUtc = Start.AddMinutes(-1),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var enqueued = await arrangement.Store.TryEnqueueScanAsync(
            42, resetScanWindow: false, GitHubRepositoryStatisticsScanKind.Full, TestContext.Current.CancellationToken);

        enqueued.Should().BeTrue("eine abgelaufene Lease ist verwaist und blockiert nicht");
        var state = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Queued);
        state.ScanStartedUtc.Should().Be(Start.AddHours(-2), "die Fortsetzungsmarken bleiben unverändert");
        state.NextPage.Should().Be(7);
        state.ProcessedIssueCount.Should().Be(550);
        state.LeaseOwner.Should().BeNull("die verwaiste Lease wird atomar freigegeben");
    }

    /// <summary>M1/N8: Ein zukünftiger Wiederanlaufzeitpunkt blockiert das Einreihen.</summary>
    [Fact]
    public async Task TryEnqueueScan_BlockiertBeiZukuenftigemNextRetry()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        var state = SeedState(GitHubRepositoryStatisticsSyncStatus.WaitingForRetry);
        state.NextRetryUtc = Start.AddMinutes(10);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(state);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var enqueued = await arrangement.Store.TryEnqueueScanAsync(
            42, resetScanWindow: true, GitHubRepositoryStatisticsScanKind.Full, TestContext.Current.CancellationToken);

        enqueued.Should().BeFalse();
    }

    /// <summary>N1: Ein wiedereröffnetes Issue verliert sein rekonstruiertes closed-Event.</summary>
    [Fact]
    public async Task MaintainReconstructedEvents_EntferntClosedEventBeiWiedereroeffnung()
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

        // Wiedereröffnung: ClosedUtc wird null — das rekonstruierte closed-Event ist falsch.
        issue.State = "open";
        issue.ClosedUtc = null;
        await arrangement.Store.MaintainReconstructedEventsAsync(issue, TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var events = await arrangement.Db.Context.GitHubRepositoryIssueEvents
            .ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        events.Should().NotContain(v => v.EventType == "closed",
            "ein wiedereröffnetes Issue darf kein rekonstruiertes Abschluss-Event behalten");
        events.Should().Contain(v => v.EventType == "opened");
    }

    private static RepositoryStatisticsSyncRequestService CreateRequestService(
        RepositoryStatisticsStore store, TimeProvider time) =>
        new(store, new RepositoryStatisticsSyncQueue(), Microsoft.Extensions.Options.Options.Create(new RepositoryStatisticsOptions()), time);

    /// <summary>Priorität 2: Ein spät abgeschlossener Scan mit altem Datenstand gilt nicht als frisch.</summary>
    [Fact]
    public async Task RequestAsync_SpaetAbgeschlossenerScanMitAltemDatenstandIstNichtFrisch()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        // Der Scan endete vor 1 Minute (LastSuccessUtc frisch), der Datenstand reicht
        // aber nur bis vor 3 Stunden — typisch nach langer Unterbrechung.
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.Succeeded,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            LastSuccessUtc = Start.AddMinutes(-1),
            LastFullScanUtc = Start.AddMinutes(-1),
            WatermarkUtc = Start.AddHours(-3),
            QueuedAtUtc = Start.AddHours(-4),
            CreatedUtc = Start.AddHours(-4),
            UpdatedUtc = Start.AddMinutes(-1),
        });
        arrangement.Db.Context.GitHubRepositoryStatisticsSnapshots.Add(new GitHubRepositoryStatisticsSnapshot
        {
            RepositoryId = 42,
            ComputedUtc = Start.AddMinutes(-1),
            DataThroughUtc = Start.AddHours(-3),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var service = CreateRequestService(arrangement.Store, arrangement.Time);
        var result = await service.RequestAsync(42, force: false, "page-view", TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.Enqueued,
            "die Frische bemisst sich am fachlichen Datenstand, nicht am Abschlusszeitpunkt");
    }

    /// <summary>Priorität 2: Ein frischer Datenstand verhindert einen erneuten Scan beim Seitenaufruf.</summary>
    [Fact]
    public async Task RequestAsync_FrischerDatenstandVerhindertErneutenScan()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.Succeeded,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            LastSuccessUtc = Start.AddMinutes(-30),
            LastFullScanUtc = Start.AddMinutes(-30),
            WatermarkUtc = Start.AddMinutes(-30),
            QueuedAtUtc = Start.AddHours(-1),
            CreatedUtc = Start.AddHours(-1),
            UpdatedUtc = Start.AddMinutes(-30),
        });
        arrangement.Db.Context.GitHubRepositoryStatisticsSnapshots.Add(new GitHubRepositoryStatisticsSnapshot
        {
            RepositoryId = 42,
            ComputedUtc = Start.AddMinutes(-30),
            DataThroughUtc = Start.AddMinutes(-30),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var service = CreateRequestService(arrangement.Store, arrangement.Time);
        var result = await service.RequestAsync(42, force: false, "page-view", TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.AlreadyActive,
            "ein Datenstand innerhalb des Frischefensters löst keinen GitHub-Request aus");
        var state = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded, "nichts wurde eingereiht");
    }

    /// <summary>Priorität 2/N8: Der manuelle Refresh (force) umgeht die Frische, respektiert aber eine aktive Lease.</summary>
    [Fact]
    public async Task RequestAsync_ForceRespektiertTrotzdemAktiveLease()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(SeedState(
            GitHubRepositoryStatisticsSyncStatus.Running, leaseUntil: Start.AddMinutes(5)));
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var service = CreateRequestService(arrangement.Store, arrangement.Time);
        var result = await service.RequestAsync(42, force: true, "manual", TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.AlreadyActive);
        var state = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state!.LeaseOwner.Should().Be("worker-a", "die Lease bleibt auch bei force unberührt");
    }

    /// <summary>N1: Gebündelte Katalogbeobachtungen erzeugen alle Einträge und die
    /// Schreibdrossel lässt unveränderte, frische Sichtungsmarken unverändert.</summary>
    [Fact]
    public async Task UpsertCatalogEntries_BuendeltMehrereEintraegeUndDrosseltUnveraenderteSchreibungen()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        var items = new[]
        {
            new RepositoryCatalogUpsertItem(42, "octo", "demo", null, null, RepositoryDiscoverySource.Configured, true),
            new RepositoryCatalogUpsertItem(43, "octo", "zweites", null, null, RepositoryDiscoverySource.AutoDiscovered, true),
        };

        var first = await arrangement.Store.UpsertCatalogEntriesAsync(items, TestContext.Current.CancellationToken);
        first.Should().HaveCount(2);
        var firstSeen = first.ToDictionary(e => e.RepositoryId, e => e.LastSeenUtc);

        arrangement.Time.Advance(TimeSpan.FromMinutes(1));
        var second = await arrangement.Store.UpsertCatalogEntriesAsync(items, TestContext.Current.CancellationToken);

        second.Should().HaveCount(2);
        foreach (var entry in second)
        {
            entry.LastSeenUtc.Should().Be(firstSeen[entry.RepositoryId],
                "ohne Metadaten-/Quellenänderung wird innerhalb des Drosselfensters nicht erneut geschrieben");
        }

        var count = await arrangement.Db.Context.GitHubRepositoryCatalogEntries.CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(2);
    }

    /// <summary>N3: Die gebündelte Seitenverarbeitung erzeugt/aktualisiert Issues und ihre
    /// rekonstruierten Ereignisse fachlich korrekt, einschließlich Wiedereröffnung.</summary>
    [Fact]
    public async Task UpsertIssueBatch_VerarbeitetSeiteUndWiedereroeffnungKorrekt()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        GitHubRepositoryIssue[] page =
        [
            new GitHubRepositoryIssue
            {
                RepositoryId = 42,
                Number = 1,
                IssueId = 1001,
                State = "open",
                CreatedUtc = Start.AddDays(-4),
                UpdatedUtc = Start.AddDays(-1),
            },
            new GitHubRepositoryIssue
            {
                RepositoryId = 42,
                Number = 2,
                IssueId = 1002,
                State = "closed",
                CreatedUtc = Start.AddDays(-3),
                UpdatedUtc = Start.AddDays(-1),
                ClosedUtc = Start.AddDays(-2),
            },
        ];

        await arrangement.Store.UpsertIssueBatchAsync(page, Start, TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var events = await arrangement.Db.Context.GitHubRepositoryIssueEvents
            .ToListAsync(TestContext.Current.CancellationToken);
        events.Should().HaveCount(3, "zwei opened-Events und ein closed-Event werden rekonstruiert");

        await arrangement.Store.UpsertIssueBatchAsync(
            [
                new GitHubRepositoryIssue
                {
                    RepositoryId = 42,
                    Number = 2,
                    IssueId = 1002,
                    State = "open",
                    CreatedUtc = Start.AddDays(-3),
                    UpdatedUtc = Start,
                    ClosedUtc = null,
                },
            ],
            Start,
            TestContext.Current.CancellationToken);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var reopenedEvents = await arrangement.Db.Context.GitHubRepositoryIssueEvents
            .Where(e => e.IssueNumber == 2)
            .ToListAsync(TestContext.Current.CancellationToken);
        reopenedEvents.Should().ContainSingle(e => e.EventType == "opened");
        reopenedEvents.Should().NotContain(e => e.EventType == "closed",
            "die Wiedereröffnung entfernt auch im Batchpfad das veraltete rekonstruierte closed-Event");
    }

    /// <summary>N2: Der kritische Erfolgszustandswechsel bricht ab, wenn die Lease inzwischen
    /// einem anderen Worker gehört; der fremde laufende Zustand bleibt unverändert.</summary>
    [Fact]
    public async Task ReplaceAggregatesAndCompleteScan_LeaseFremderWorkerBrichtAb()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        var state = SeedState(GitHubRepositoryStatisticsSyncStatus.Running, leaseUntil: Start.AddMinutes(5));
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(state);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var snapshot = new GitHubRepositoryStatisticsSnapshot
        {
            RepositoryId = 42,
            ComputedUtc = Start,
            DataThroughUtc = Start,
        };

        var act = async () => await arrangement.Store.ReplaceAggregatesAndCompleteScanAsync(
            snapshot, [], [], state, "worker-b", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Lease*Aktivierung*");
        var unchanged = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        unchanged!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Running);
        unchanged.LeaseOwner.Should().Be("worker-a");
        var snapshots = await arrangement.Db.Context.GitHubRepositoryStatisticsSnapshots.CountAsync(TestContext.Current.CancellationToken);
        snapshots.Should().Be(0, "die abgebrochene Transaktion ersetzt keine Aggregate");
    }

    // ---- Seitendarstellung: Meta-Refresh, Trendklassen, Legenden-Swatches ----

    private static RepositoryStatisticsPageViewModel ComposerModel(
        bool scanActive = false,
        int? metaRefreshSeconds = null,
        string syncStatus = "Succeeded",
        RepositoryStatisticsSnapshotViewModel? snapshot = null) =>
        new(
            RepositoryId: 42,
            FullName: "octo/demo",
            HtmlUrl: "https://github.com/octo/demo",
            SourceLabels: ["Konfiguration"],
            LastSeenUtc: null,
            SyncStatus: syncStatus,
            Stage: null,
            ScanActive: scanActive,
            ScanStartedUtc: null,
            ProcessedPages: 0,
            ProcessedIssueCount: 0,
            SkippedPullRequestCount: 0,
            DeletionCandidateCount: 0,
            DeletionVerifiedCount: 0,
            NextRetryUtc: null,
            LastError: null,
            LastErrorUtc: null,
            LastSuccessUtc: null,
            Snapshot: snapshot,
            StatusMessage: null,
            StatusMessageKey: null,
            MetaRefreshSeconds: metaRefreshSeconds);

    /// <summary>Priorität 3: Bei aktivem Scan enthält die Seite einen wiederholenden Meta-Refresh.</summary>
    [Fact]
    public void Seite_AktiverScanRendertMetaRefresh()
    {
        var html = new RepositoryStatisticsPageComposer(TimeProvider.System)
            .Render(ComposerModel(scanActive: true, metaRefreshSeconds: 30, syncStatus: "Running"), null);

        html.Should().Contain("http-equiv=\"refresh\"");
        html.Should().Contain("content=\"30; url=/repositories/42/statistics\"",
            "der automatische Refresh kehrt auf die kanonische URL ohne Einmal-Meldungsparameter zurück");
    }

    /// <summary>PRG-Rückmeldungen sind Einmalzustände: die Erfolgsmeldung „eingereiht“
    /// verschwindet, sobald der Lauf nicht mehr queued ist, statt bei jedem Meta-Refresh
    /// widersprüchlich weiterzustehen.</summary>
    [Fact]
    public async Task ViewModel_VeraltetePrgErfolgsmeldungWirdNachAbschlussUnterdrueckt()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.Succeeded,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            QueuedAtUtc = Start.AddMinutes(-10),
            CreatedUtc = Start.AddMinutes(-10),
            UpdatedUtc = Start.AddMinutes(-1),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var factory = new RepositoryStatisticsViewModelFactory(
            arrangement.Store,
            Microsoft.Extensions.Options.Options.Create(new RepositoryStatisticsOptions()),
            Microsoft.Extensions.Options.Options.Create(new StatusServerOptions()),
            arrangement.Time);

        var model = await factory.BuildAsync(42, StatusMessages.StatisticsRefreshQueued, TestContext.Current.CancellationToken);

        model.Should().NotBeNull();
        model!.StatusMessage.Should().BeNull(
            "eine veraltete Einmal-Meldung darf nach Abschluss nicht durch den queryfreien Meta-Refresh konserviert werden");

        var state = await arrangement.Store.FindSyncStateAsync(42, TestContext.Current.CancellationToken);
        state!.Status = GitHubRepositoryStatisticsSyncStatus.Queued;
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var queuedModel = await factory.BuildAsync(42, StatusMessages.StatisticsRefreshQueued, TestContext.Current.CancellationToken);

        queuedModel!.StatusMessage.Should().Be("Die Aktualisierung wurde eingereiht und startet in Kürze.");
        queuedModel.StatusMessageSeverity.Should().Be("success", "Erfolg, Information und Blockade erhalten semantisch unterschiedliche Darstellungen");
    }

    /// <summary>Die Blockademeldung eines manuellen Refreshs ist ebenfalls eine Einmal-Rückmeldung:
    /// sobald der genannte Retry-Zeitpunkt erreicht ist, verschwindet sie statt eine inzwischen
    /// wieder mögliche Aktualisierung weiterhin als blockiert darzustellen.</summary>
    [Fact]
    public async Task ViewModel_VeralteteRetryBlockademeldungWirdNachErreichenDesZeitpunktsUnterdrueckt()
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = GitHubRepositoryStatisticsSyncStatus.WaitingForRetry,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            NextRetryUtc = Start.AddMinutes(-1),
            QueuedAtUtc = Start.AddMinutes(-10),
            CreatedUtc = Start.AddMinutes(-10),
            UpdatedUtc = Start.AddMinutes(-2),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var factory = new RepositoryStatisticsViewModelFactory(
            arrangement.Store,
            Microsoft.Extensions.Options.Options.Create(new RepositoryStatisticsOptions()),
            Microsoft.Extensions.Options.Options.Create(new StatusServerOptions()),
            arrangement.Time);

        var model = await factory.BuildAsync(42, StatusMessages.StatisticsRefreshNotBefore, TestContext.Current.CancellationToken);

        model.Should().NotBeNull();
        model!.StatusMessage.Should().BeNull(
            "ein verstrichener frühestmöglicher Zeitpunkt ist keine aktuelle Blockade mehr");
    }

    /// <summary>Die Refresh-Schaltfläche ist während eines aktiven Laufs sichtbar deaktiviert
    /// und erklärt den Grund barrierearm statt weiterhin eine unmögliche Aktion anzubieten.</summary>
    [Fact]
    public void Seite_AktiverScanDeaktiviertRefreshMitSichtbarerBegruendung()
    {
        var html = new RepositoryStatisticsPageComposer(TimeProvider.System)
            .Render(ComposerModel(scanActive: true, metaRefreshSeconds: 30, syncStatus: "Running"), null);

        html.Should().Contain("Aktualisierung läuft …");
        html.Should().Contain("disabled aria-disabled=\"true\" aria-describedby=\"refresh-blocked\"");
        html.Should().Contain("id=\"refresh-blocked\"");
        html.Should().Contain("vor&#252;bergehend deaktiviert");
        html.Should().Contain(".refresh-button{min-height:44px", "die Schaltfläche erreicht die geforderte Touch-Zielgröße");
    }

    /// <summary>Bei nicht fälligem Retry ist die Schaltfläche ebenfalls deaktiviert und nennt
    /// den frühestmöglichen Zeitpunkt als konkrete Handlungsinformation.</summary>
    [Fact]
    public void Seite_ZukuenftigerRetryDeaktiviertRefreshMitZeitpunkt()
    {
        var retry = DateTimeOffset.Now.AddMinutes(20);
        var model = ComposerModel(syncStatus: "WaitingForRetry") with { NextRetryUtc = retry };
        var html = new RepositoryStatisticsPageComposer(TimeProvider.System).Render(model, null);

        html.Should().Contain("Aktualisierung derzeit gesperrt");
        html.Should().Contain("disabled aria-disabled=\"true\"");
        html.Should().Contain("frühestens um");
    }

    /// <summary>Priorität 3: Nach Abschluss gibt es keinen automatischen Refresh mehr.</summary>
    [Fact]
    public void Seite_AbgeschlossenerScanRendertKeinMetaRefresh()
    {
        var html = new RepositoryStatisticsPageComposer(TimeProvider.System)
            .Render(ComposerModel(scanActive: false, metaRefreshSeconds: null), null);

        html.Should().NotContain("http-equiv=\"refresh\"",
            "nach Succeeded/Failed aktualisiert sich die Seite nicht mehr von allein");
    }

    /// <summary>U7: Der Trend trägt eine farbige CSS-Klasse, ein Symbol und den Deltawert.</summary>
    [Fact]
    public void Seite_TrendZeigtCssKlasseSymbolUndDelta()
    {
        var snapshot = new RepositoryStatisticsSnapshotViewModel(
            ComputedUtc: Start,
            DataThroughUtc: Start,
            IsStale: false,
            OpenIssuesCount: 10,
            ClosedIssuesCount: 5,
            AverageResolutionTime: null,
            MedianResolutionTime: null,
            Age0To7Count: 1,
            Age8To30Count: 2,
            Age31To90Count: 3,
            AgeOver90Count: 4,
            TrendState: RepositoryStatisticsTrendState.Shrinking,
            TrendDelta: -6,
            TrendThreshold: 5,
            TrendUsesShortHistory: false,
            HistoryDays: 40,
            MonthlyPoints: [],
            BacklogPoints: []);
        var html = new RepositoryStatisticsPageComposer(TimeProvider.System)
            .Render(ComposerModel(snapshot: snapshot), null);

        html.Should().Contain("trend-shrinking", "schrumpfend ist die positive (grüne) Entwicklung");
        html.Should().Contain("▼");
        html.Should().Contain("6", "der Deltawert wird am Trend genannt");
    }

    /// <summary>U9: Die Altersverteilungs-Legende nutzt sichtbare Swatch-Klassen.</summary>
    [Fact]
    public void AltersverteilungsLegende_NutztSwatchKlassenStattFillFarben()
    {
        var sb = new System.Text.StringBuilder();
        AgeDistributionChartRenderer.AppendLegend(sb);
        var legend = sb.ToString();

        legend.Should().Contain("swatch-age-0");
        legend.Should().Contain("swatch-age-3");
        legend.Should().NotContain("chart-age-", "fill wirkt nicht auf HTML-Elemente der Legende");
    }

    /// <summary>Diagramme sind nicht nur farbcodiert: sie verweisen korrekt auf eine konkrete
    /// SVG-Beschreibung und bieten exakte Werte zusätzlich als zugängliche Tabelle an.</summary>
    [Fact]
    public void Seite_DiagrammeHabenVerknuepfteBeschreibungUndExakteTabellenwerte()
    {
        var snapshot = new RepositoryStatisticsSnapshotViewModel(
            ComputedUtc: Start,
            DataThroughUtc: Start,
            IsStale: false,
            OpenIssuesCount: 10,
            ClosedIssuesCount: 5,
            AverageResolutionTime: null,
            MedianResolutionTime: null,
            Age0To7Count: 1,
            Age8To30Count: 2,
            Age31To90Count: 3,
            AgeOver90Count: 4,
            TrendState: RepositoryStatisticsTrendState.Stable,
            TrendDelta: 0,
            TrendThreshold: 5,
            TrendUsesShortHistory: false,
            HistoryDays: 40,
            MonthlyPoints:
            [
                new RepositoryStatisticsMonthlyCalculationPoint
                {
                    MonthKey = "2026-06",
                    MonthStartUtc = Start,
                    MonthEndUtc = Start.AddMonths(1),
                    NewIssuesCount = 7,
                    ClosedIssuesCount = 4,
                    BacklogEnd = 12,
                    IsCurrentMonth = true,
                },
            ],
            BacklogPoints: []);
        var html = new RepositoryStatisticsPageComposer(TimeProvider.System)
            .Render(ComposerModel(snapshot: snapshot), null);

        html.Should().Contain("aria-describedby=\"activity-chart-title-desc\"");
        html.Should().Contain("<desc id=\"activity-chart-title-desc\">");
        html.Should().Contain("neu 7, geschlossen 4, Backlog 12", "die SVG-Beschreibung nennt konkrete Werte statt nur abstrakter Achsen");
        html.Should().Contain("Monatswerte als Tabelle anzeigen");
        html.Should().Contain("<th scope=\"row\">06/2026 (laufend)</th><td>7</td><td>4</td><td>12</td>");
        html.Should().Contain("Alterswerte als Tabelle anzeigen");
        html.Should().Contain("<tr><th scope=\"row\">über 90 Tage</th><td>4</td></tr>");
        html.Should().Contain("--chart-blue:#1d4ed8", "helle Themes nutzen kontraststärkere Diagrammfarben");
        html.Should().Contain("--chart-blue:#93c5fd", "dunkle Themes erhalten eine eigene kontraststarke Palette");
    }

    /// <summary>U15/U12: Der Fehlerfall zeigt eine verständliche deutsche Erklärung statt Rohkategorie.</summary>
    [Fact]
    public void Seite_FehlerZeigtVerstaendlicheDeutscheErklaerung()
    {
        var model = ComposerModel() with
        {
            SyncStatus = "Failed",
            LastError = "authentication: token expired",
        };
        var html = new RepositoryStatisticsPageComposer(TimeProvider.System).Render(model, null);

        html.Should().Contain("Anmeldung des Statusservers bei GitHub ist fehlgeschlagen", "die Kategorie wird übersetzt");
        html.Should().NotContain("<p>authentication: token expired</p>",
            "die rohe Kategorie steht nicht als einzige Erklärung im Fließtext");
    }

    /// <summary>U14: Die Y-Achse dedupliziert gerundete Tick-Beschriftungen bei kleinen Maximalwerten.</summary>
    [Fact]
    public void YAchse_DedupliziertGerundeteTickLabelsBeiKleinenWerten()
    {
        var svg = new SvgChartBuilder(200, 100).Begin("t", "t", "d").YAxis(1).End();
        var labelOnes = System.Text.RegularExpressions.Regex.Matches(svg, ">1</text>").Count;

        labelOnes.Should().BeLessThanOrEqualTo(1,
            "gerundete Ticks dürfen denselben Wert nicht mehrfach beschriften");
    }


    /// <summary>N5: Negative Backlog-Werte werden auf der Achse und im Label konsistent negativ dargestellt.</summary>
    [Fact]
    public void AktivitaetsSvg_NegativeBacklogWerteWerdenNichtAnNullGekappt()
    {
        var points = Enumerable.Range(0, 11)
            .Select(i => new RepositoryStatisticsMonthlyCalculationPoint
            {
                MonthKey = "2025-" + (i + 1).ToString("00"),
                MonthStartUtc = Start,
                MonthEndUtc = Start,
                NewIssuesCount = 0,
                ClosedIssuesCount = 0,
                BacklogEnd = 0,
            })
            .Append(new RepositoryStatisticsMonthlyCalculationPoint
            {
                MonthKey = "2025-12",
                MonthStartUtc = Start,
                MonthEndUtc = Start,
                NewIssuesCount = 0,
                ClosedIssuesCount = 0,
                BacklogEnd = -3,
                IsCurrentMonth = true,
            })
            .ToList();

        var svg = IssueActivityChartRenderer.Render(points, "negative-backlog-test");

        svg.Should().Contain(">-3</text>", "der negative Wert wird als Text unverändert angezeigt");
        svg.Should().Contain("cy=\"260\"", "der negative Punkt liegt unterhalb der Nulllinie statt auf ihr gekappt zu sein");
    }

    /// <summary>U4: Der Fortschritt erklärt ausdrücklich, warum keine Prozent- oder Gesamtangabe möglich ist.</summary>
    [Fact]
    public void Seite_FortschrittErklaertUnbekannteGesamtmenge()
    {
        var model = ComposerModel(scanActive: true, metaRefreshSeconds: 30, syncStatus: "Running") with
        {
            ProcessedIssueCount = 47,
        };
        var html = new RepositoryStatisticsPageComposer(TimeProvider.System).Render(model, null);

        html.Should().Contain("Gesamtmenge");
        html.Should().Contain("ohne Prozentangabe");
    }

    /// <summary>Baut den Sync-Zustand im angegebenen Status, erzeugt das ViewModel über die
    /// echte Factory und rendert die Seite mit derselben Zeitquelle.</summary>
    private static async Task<(RepositoryStatisticsPageViewModel Model, string Html)> RenderSeiteMitZustandAsync(
        GitHubRepositoryStatisticsSyncStatus status, DateTimeOffset? nextRetryUtc)
    {
        var arrangement = CreateStore();
        using var db = arrangement.Db;
        await SeedCatalogAsync(arrangement.Store);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = 42,
            Status = status,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            NextRetryUtc = nextRetryUtc,
            LastError = "rate-limit: gedrosselt",
            LastErrorUtc = Start.AddMinutes(-2),
            QueuedAtUtc = Start.AddMinutes(-10),
            CreatedUtc = Start.AddMinutes(-10),
            UpdatedUtc = Start.AddMinutes(-2),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var factory = new RepositoryStatisticsViewModelFactory(
            arrangement.Store,
            Microsoft.Extensions.Options.Options.Create(new RepositoryStatisticsOptions()),
            Microsoft.Extensions.Options.Options.Create(new StatusServerOptions()),
            arrangement.Time);
        var model = await factory.BuildAsync(42, null, TestContext.Current.CancellationToken);
        var html = new RepositoryStatisticsPageComposer(arrangement.Time).Render(model!, null);
        return (model!, html);
    }

    /// <summary>U1: WaitingForRetry mit zukünftigem Retry-Zeitpunkt ist ein echter automatischer
    /// Wiederanlauf: Meta-Refresh zum Retry-Zeitpunkt und Wartehinweis bleiben zulässig.</summary>
    [Fact]
    public async Task Seite_WaitingForRetryZukuenftigZeigtAutomatischeWiederholung()
    {
        var (model, html) = await RenderSeiteMitZustandAsync(
            GitHubRepositoryStatisticsSyncStatus.WaitingForRetry, Start.AddMinutes(10));

        model.MetaRefreshSeconds.Should().NotBeNull("WaitingForRetry erhält einen Meta-Refresh zum Wiederanlaufzeitpunkt");
        html.Should().Contain("http-equiv=\"refresh\"");
        html.Should().Contain("automatisch fortgesetzt");
        html.Should().Contain("Sie müssen nichts weiter veranlassen");
        html.Should().Contain("bernimmt ihn dann automatisch");
        html.Should().Contain("disabled aria-disabled=\"true\"", "die Schaltfläche bleibt während der Sperrfrist deaktiviert");
    }

    /// <summary>U1: WaitingForRetry mit bereits fälligem Retry-Zeitpunkt zählt als aktiver
    /// automatischer Lauf mit wiederholendem Meta-Refresh.</summary>
    [Fact]
    public async Task Seite_WaitingForRetryFaelligZeigtLaufendeAutomatischeWiederholung()
    {
        var (model, html) = await RenderSeiteMitZustandAsync(
            GitHubRepositoryStatisticsSyncStatus.WaitingForRetry, Start.AddMinutes(-1));

        model.ScanActive.Should().BeTrue("ein fälliger Retry wird automatisch wieder aufgenommen");
        model.MetaRefreshSeconds.Should().NotBeNull();
        html.Should().Contain("http-equiv=\"refresh\"");
        html.Should().Contain("Die Wiederholung läuft bereits");
    }

    /// <summary>U1: Ein terminal fehlgeschlagener Lauf mit zukünftiger Sperrfrist darf nicht als
    /// automatische Wiederholung dargestellt werden: kein Meta-Refresh, keine Automatik-Zusage,
    /// sondern eine Erklärung des manuellen erneuten Versuchs nach Ablauf der Frist.</summary>
    [Fact]
    public async Task Seite_FailedZukuenftigZeigtKeineAutomatischeWiederholung()
    {
        var (model, html) = await RenderSeiteMitZustandAsync(
            GitHubRepositoryStatisticsSyncStatus.Failed, Start.AddMinutes(10));

        model.ScanActive.Should().BeFalse();
        model.MetaRefreshSeconds.Should().BeNull("Failed ist terminal und erhält keinen automatischen Seiten-Refresh");
        html.Should().NotContain("http-equiv=\"refresh\"");
        html.Should().NotContain("automatisch fortgesetzt", "ein terminaler Lauf wird nicht automatisch fortgesetzt");
        html.Should().NotContain("Sie müssen nichts weiter veranlassen", "ohne Automatik ist Abwarten eine Sackgasse");
        html.Should().NotContain("bernimmt ihn dann automatisch");
        html.Should().Contain("nicht automatisch", "die Seite muss die fehlende Automatik offenlegen");
        html.Should().Contain("neu oder rufen Sie sie erneut auf", "die Seite erklärt den manuellen erneuten Versuch nach der Sperrfrist");
        html.Should().Contain("Aktualisierung derzeit gesperrt");
        html.Should().Contain("disabled aria-disabled=\"true\"", "vor Ablauf der Sperrfrist bleibt die Schaltfläche deaktiviert");
    }

    /// <summary>U1: Ein terminal fehlgeschlagener Lauf mit abgelaufener Sperrfrist gibt die
    /// Schaltfläche frei und weist auf den jetzt möglichen manuellen erneuten Versuch hin.</summary>
    [Fact]
    public async Task Seite_FailedAbgelaufenErlaubtManuellenNeuversuch()
    {
        var (model, html) = await RenderSeiteMitZustandAsync(
            GitHubRepositoryStatisticsSyncStatus.Failed, Start.AddMinutes(-1));

        model.ScanActive.Should().BeFalse();
        model.MetaRefreshSeconds.Should().BeNull();
        html.Should().NotContain("http-equiv=\"refresh\"");
        html.Should().NotContain("disabled aria-disabled=\"true\"", "nach Ablauf der Sperrfrist ist die Schaltfläche wieder verfügbar");
        html.Should().NotContain("automatisch fortgesetzt");
        html.Should().Contain("Sperrfrist ist abgelaufen", "die Seite benennt den jetzt möglichen manuellen Neuversuch");
        html.Should().Contain("Jetzt aktualisieren");
    }

    /// <summary>U2-Nachweis: Jede Y-Achsenbeschriftung muss numerisch exakt auf der Höhe der
    /// Gitlinie liegen, die ihrem Wert entspricht, und kein Wert darf doppelt vorkommen.</summary>
    private static void AssertTickLabelsPassenZuGitlinien(string svg, int axisMin, int axisMax)
    {
        const int padTop = 18;
        const int plotHeight = 100 - 18 - 40; // Höhe 100 des Standard-Testcharts
        var matches = System.Text.RegularExpressions.Regex.Matches(
            svg, "<text x=\"39\" y=\"([\\d.,]+)\" class=\"chart-tick\" text-anchor=\"end\">(-?\\d+)</text>");
        matches.Should().NotBeEmpty("die Achse muss beschriftete Ticks enthalten");
        var span = axisMax - axisMin;
        var seen = new HashSet<int>();
        foreach (System.Text.RegularExpressions.Match match in matches)
        {
            var value = int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            var labelY = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - 3.5;
            var expectedY = padTop + plotHeight - (value - axisMin) / (double)span * plotHeight;
            labelY.Should().BeApproximately(expectedY, 0.01,
                "die Beschriftung {0} muss numerisch exakt zur Gitlinie dieses Werts passen", value);
            seen.Add(value).Should().BeTrue("der Wert {0} darf nicht mehrfach beschriftet werden", value);
        }
    }

    /// <summary>U2: Bei kleinen positiven Bereichen werden die Tick-Schritte ganzzahlig gewählt;
    /// die Beschriftungen nennen exakt die Werte ihrer Gitlinien statt gerundeter Zwischenwerte.</summary>
    [Fact]
    public void YAchse_KleinePositiveBereicheNutzenGanzzahligeKorrekteTicks()
    {
        var svg1 = new SvgChartBuilder(200, 100).Begin("t", "t", "d").YAxis(1).End();
        svg1.Should().Contain(">0</text>").And.Contain(">1</text>");
        System.Text.RegularExpressions.Regex.Matches(svg1, "class=\"chart-tick\" text-anchor=\"end\"").Count
            .Should().Be(2, "bei Maximalwert 1 gibt es genau die beiden ganzzahligen Linien 0 und 1");
        AssertTickLabelsPassenZuGitlinien(svg1, 0, 1);

        var svg2 = new SvgChartBuilder(200, 100).Begin("t", "t", "d").YAxis(2).End();
        svg2.Should().Contain(">2</text>", "die obere Gitlinie bleibt mit ihrem wahren Wert beschriftet");
        AssertTickLabelsPassenZuGitlinien(svg2, 0, 2);
    }

    /// <summary>U2: Gemischte negative/positive Bereiche werden mit ganzzahligen Schritten
    /// beschriftet; negative Werte stehen numerisch korrekt an ihren Linien.</summary>
    [Fact]
    public void YAchse_GemischterNegativPositiverBereichBeschriftetKorrekt()
    {
        var svg = new SvgChartBuilder(200, 100).Begin("t", "t", "d").YAxis(5, minValue: -3).End();

        svg.Should().Contain(">-3</text>", "der untere Achsenwert bleibt beschriftet");
        svg.Should().Contain(">5</text>", "der obere Achsenwert bleibt beschriftet");
        svg.Should().NotMatchRegex(">-\\d+,\\d</text>|>\\d+,\\d</text>|>\\d+\\.\\d</text>",
            "beschriftet werden nur ganzzahlige Tick-Werte");
        AssertTickLabelsPassenZuGitlinien(svg, -3, 5);
    }

    /// <summary>U2: Große Bereiche erhalten ganzzahlige Schritte; der obere Achsenwert wird
    /// auch dann beschriftet, wenn der Schritt nicht glatt aufgeht.</summary>
    [Fact]
    public void YAchse_GrosseBereicheNutzenGanzzahligeSchritteMitKorrektemMaximum()
    {
        var svg = new SvgChartBuilder(200, 100).Begin("t", "t", "d").YAxis(1000).End();
        svg.Should().Contain(">0</text>").And.Contain(">250</text>").And.Contain(">500</text>")
            .And.Contain(">750</text>").And.Contain(">1000</text>");
        AssertTickLabelsPassenZuGitlinien(svg, 0, 1000);

        var ungerade = new SvgChartBuilder(200, 100).Begin("t", "t", "d").YAxis(999).End();
        ungerade.Should().Contain(">999</text>", "das tatsächliche Maximum bleibt immer beschriftet");
        AssertTickLabelsPassenZuGitlinien(ungerade, 0, 999);
    }
}
