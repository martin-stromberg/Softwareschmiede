using System.Data.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>N2-Regressionstests der Rennsicherheit von <see cref="RepositoryStatisticsStore.UpsertCatalogEntriesAsync"/>:
/// eine parallele Erstsichtung derselben numerischen Repository-Id zwischen dem gebündelten
/// SELECT und dem SaveChanges darf weder den Batch verlieren noch als Fehler propagieren.</summary>
public sealed class RepositoryStatisticsCatalogUpsertRaceTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Geteilter Synchronisationszustand: hält die gebündelten SELECTs beider
    /// paralleler Upsert-Tasks solange an, bis beide angekommen sind — dadurch ist das
    /// Rennen „beide lesen leer, dann gewinnt ein Insert" deterministisch hergestellt.</summary>
    private sealed class SelectBarrierState
    {
        private int _arrived;
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task WaitForBothAsync()
        {
            if (Interlocked.Increment(ref _arrived) >= 2)
            {
                _release.TrySetResult();
            }

            // Sicherheitsnetz gegen Teststillstand: spätestens nach 15 Sekunden wird weitergegeben.
            await Task.WhenAny(_release.Task, Task.Delay(TimeSpan.FromSeconds(15))).ConfigureAwait(false);
        }
    }

    /// <summary>Interceptor, der den gebündelten Katalog-SELECT eines Upserts an der
    /// Barriere warten lässt. Nur der erste SELECT je Task wird angehalten; Retry-SELECTs
    /// nach einer erkannten Unique-Verletzung laufen ungehindert durch.</summary>
    private sealed class SelectBarrierInterceptor : DbCommandInterceptor
    {
        private readonly SelectBarrierState _state;
        private int _held;

        public SelectBarrierInterceptor(SelectBarrierState state) => _state = state;

        /// <inheritdoc/>
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM \"GitHubRepositoryCatalogEntries\"", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref _held, 1, 0) == 0)
            {
                await _state.WaitForBothAsync().ConfigureAwait(false);
            }

            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string CreateFileDatabase(out string directory)
    {
        directory = Path.Combine(Path.GetTempPath(), "sws-catalog-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "race.db");
        var options = new DbContextOptionsBuilder<StatusServerDbContext>()
            .UseSqlite("Data Source=" + path)
            .Options;
        using (var context = new StatusServerDbContext(options))
        {
            context.Database.EnsureCreated();
        }

        return path;
    }

    private static void DeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static async Task<(Exception? Error, IReadOnlyList<GitHubRepositoryCatalogEntry>? Entries)> RunUpsertAsync(
        string path,
        SelectBarrierState? barrier,
        RepositoryDiscoverySource source,
        IReadOnlyCollection<RepositoryCatalogUpsertItem> items,
        CancellationToken cancellationToken)
    {
        try
        {
            var builder = new DbContextOptionsBuilder<StatusServerDbContext>()
                .UseSqlite("Data Source=" + path);
            if (barrier is not null)
            {
                builder.AddInterceptors(new SelectBarrierInterceptor(barrier));
            }

            await using var context = new StatusServerDbContext(builder.Options);
            var store = new RepositoryStatisticsStore(context, new MutableTimeProvider(Now));
            var entries = await store.UpsertCatalogEntriesAsync(items, cancellationToken);
            return (null, entries);
        }
        catch (Exception ex)
        {
            return (ex, null);
        }
    }

    /// <summary>N2-Regression: Zwei parallele Upsert-Tasks lesen nachweislich beide einen
    /// leeren Bestand (Barriere am SELECT), bevor beide denselben neuen Schlüssel einfügen.
    /// Das verlierende Rennen muss kontrolliert wiederholt und quellenverbindend
    /// zusammengeführt werden — ohne Ausnahme, ohne Dublette, ohne verlorenen Batch-Eintrag.</summary>
    [Fact(Timeout = 90000)]
    public async Task UpsertCatalogEntries_ParalleleErstsichtungWirdZusammengefuehrt()
    {
        var path = CreateFileDatabase(out var directory);
        try
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var barrier = new SelectBarrierState();

            // Beide Tasks upserten denselben neuen Schlüssel 42 (unterschiedliche Quelle)
            // plus je einen eigenen weiteren Batch-Eintrag.
            var sharedItems = new Func<RepositoryDiscoverySource, long, IReadOnlyCollection<RepositoryCatalogUpsertItem>>(
                (source, ownId) =>
                [
                    new RepositoryCatalogUpsertItem(42, "octo", "demo", null, null, source, true),
                    new RepositoryCatalogUpsertItem(ownId, "octo", "repo" + ownId, null, null, source, true),
                ]);

            var taskA = RunUpsertAsync(path, barrier, RepositoryDiscoverySource.Configured,
                sharedItems(RepositoryDiscoverySource.Configured, 100), cancellationToken);
            var taskB = RunUpsertAsync(path, barrier, RepositoryDiscoverySource.Webhook,
                sharedItems(RepositoryDiscoverySource.Webhook, 200), cancellationToken);

            var results = await Task.WhenAll(taskA, taskB);

            foreach (var (error, entries) in results)
            {
                error.Should().BeNull(
                    "die parallele Erstsichtung wird kontrolliert zusammengeführt statt als DbUpdateException zu propagieren"
                    + (error is null ? string.Empty : ": " + error.GetType().Name + ": " + error.Message));
                entries.Should().HaveCount(2, "kein Batch-Eintrag geht durch das verlorene Rennen verloren");
            }

            await using var verification = new StatusServerDbContext(
                new DbContextOptionsBuilder<StatusServerDbContext>().UseSqlite("Data Source=" + path).Options);
            var rows = await verification.GitHubRepositoryCatalogEntries
                .OrderBy(e => e.RepositoryId)
                .ToListAsync(cancellationToken);
            rows.Should().HaveCount(3, "jede numerische Id existiert genau einmal");
            rows.Single(e => e.RepositoryId == 42).Sources.Should().Be(
                (int)(RepositoryDiscoverySource.Configured | RepositoryDiscoverySource.Webhook),
                "die konkurrierenden Erstsichtungen werden quellenverbindend zusammengeführt");
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    /// <summary>N2-Regression: Zwei echte parallele Upsert-Tasks über getrennte Kontexte mit
    /// überlappenden neuen Ids erzeugen auch ohne synchronisierte Anordnung weder Ausnahmen
    /// noch Dubletten oder verlorene Einträge.</summary>
    [Fact(Timeout = 60000)]
    public async Task UpsertCatalogEntries_ParalleleTasksErzeugenKeineDubletten()
    {
        var path = CreateFileDatabase(out var directory);
        try
        {
            const int rounds = 8;
            var cancellationToken = TestContext.Current.CancellationToken;
            var exceptions = new List<Exception>();
            var tasks = Enumerable.Range(0, 2).Select(worker => Task.Run(async () =>
            {
                try
                {
                    var options = new DbContextOptionsBuilder<StatusServerDbContext>()
                        .UseSqlite("Data Source=" + path)
                        .Options;
                    await using var context = new StatusServerDbContext(options);
                    var time = new MutableTimeProvider(Now);
                    var store = new RepositoryStatisticsStore(context, time);
                    for (var round = 0; round < rounds; round++)
                    {
                        var source = worker == 0 ? RepositoryDiscoverySource.Configured : RepositoryDiscoverySource.Webhook;
                        var items = Enumerable.Range(100, 10)
                            .Select(id => new RepositoryCatalogUpsertItem(id, "octo", "repo" + id, null, null, source, true))
                            .ToArray();
                        await store.UpsertCatalogEntriesAsync(items, cancellationToken);
                        time.Advance(TimeSpan.FromMinutes(6));
                    }
                }
                catch (Exception ex)
                {
                    lock (exceptions)
                    {
                        exceptions.Add(ex);
                    }
                }
            }, cancellationToken)).ToArray();

            await Task.WhenAll(tasks);

            exceptions.Should().BeEmpty(
                "parallele Erstsichtungen werden kontrolliert zusammengeführt statt als DbUpdateException zu propagieren: "
                + string.Join(" | ", exceptions.Select(e => e.GetType().Name + ": " + e.Message)));

            await using var verification = new StatusServerDbContext(
                new DbContextOptionsBuilder<StatusServerDbContext>().UseSqlite("Data Source=" + path).Options);
            var rows = await verification.GitHubRepositoryCatalogEntries
                .ToListAsync(cancellationToken);
            rows.Should().HaveCount(10, "alle zehn Ids sind genau einmal katalogisiert");
            rows.Should().OnlyContain(e =>
                e.Sources == (int)(RepositoryDiscoverySource.Configured | RepositoryDiscoverySource.Webhook),
                "beide parallelen Quellen sind in jedem Eintrag zusammengeführt");
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }
}
