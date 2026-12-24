using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Regressionstests des Wake-up-Verhaltens des <see cref="RepositoryStatisticsSyncBackgroundService"/>:
/// wiederholte Poll-Zyklen ohne Wake-up dürfen die Wirksamkeit späterer Wake-ups nicht
/// schwächen — ein eingereihter Kandidat muss deutlich vor dem nächsten Poll-Intervall starten.</summary>
public sealed class RepositoryStatisticsSyncBackgroundServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>M2-Regression: Nach mehreren Poll-Zyklen ohne Wake-up (in denen früher je
    /// Zyklus ein unbeobachteter Read im Channel verwaiste) muss ein einzelnes Wake-up den
    /// Worker noch immer sofort wecken. Der Nachweis erfolgt über die atomar vergebene Lease,
    /// die deutlich vor Ablauf des viersekündigen Poll-Intervalls gesetzt sein muss; im
    /// fehlerhaften Verhalten bliebe der Hinweis in einem verwaisten Read hängen und die
    /// Verarbeitung begänne erst zum nächsten Poll-Zeitpunkt (vier Sekunden später).</summary>
    [Fact(Timeout = 30000)]
    public async Task WakeUp_NachMehrerenPollsOhneWakeUpWirktSofort()
    {
        // Dateibasierte SQLite-Datenbank mit je scope-eigenem DbContext: der Worker und
        // der testende Thread arbeiten nebenläufig auf eigenen Kontexten (DbContext ist
        // nicht thread-sicher), die In-Memory-Einzelverbindung wäre das nicht.
        var directory = Path.Combine(Path.GetTempPath(), "sws-worker-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "worker.db");
        var dbContextOptions = new DbContextOptionsBuilder<StatusServerDbContext>()
            .UseSqlite("Data Source=" + databasePath)
            .Options;
        using (var setup = new StatusServerDbContext(dbContextOptions))
        {
            setup.Database.EnsureCreated();
        }

        var time = new MutableTimeProvider(Now);
        var queue = new RepositoryStatisticsSyncQueue();
        var statisticsOptions = new RepositoryStatisticsOptions
        {
            SyncWorkerEnabled = true,
            WorkerPollSeconds = 4,
            LeaseMinutes = 2,
        };

        var services = new ServiceCollection();
        services.AddSingleton(dbContextOptions);
        services.AddScoped<StatusServerDbContext>();
        services.AddSingleton<TimeProvider>(time);
        services.AddScoped<RepositoryStatisticsStore>();
        await using var provider = services.BuildServiceProvider();
        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();

        var service = new RepositoryStatisticsSyncBackgroundService(
            scopeFactory,
            queue,
            Microsoft.Extensions.Options.Options.Create(statisticsOptions),
            time,
            NullLogger<RepositoryStatisticsSyncBackgroundService>.Instance);

        using var cancellation = new CancellationTokenSource();
        await service.StartAsync(cancellation.Token);
        try
        {
            // Zwei vollständige Poll-Zyklen (je vier Sekunden) ohne jedes Wake-up abwarten:
            // Start bei t=0, Polls bei etwa t=4 und t=8. Im fehlerhaften Verhalten blieben
            // dabei zwei Reads unbeobachtet im Channel registriert.
            await Task.Delay(TimeSpan.FromSeconds(9), TestContext.Current.CancellationToken);

            // Jetzt erst den Kandidaten persistent einreihen und genau einmal wecken.
            await using (var seedContext = new StatusServerDbContext(dbContextOptions))
            {
                var store = new RepositoryStatisticsStore(seedContext, time);
                await store.UpsertCatalogEntryAsync(
                    42, "octo", "demo", null, null, RepositoryDiscoverySource.Configured, true,
                    TestContext.Current.CancellationToken);
                var inserted = await store.TryInsertQueuedStateAsync(
                    42, GitHubRepositoryStatisticsScanKind.Full, TestContext.Current.CancellationToken);
                inserted.Should().BeTrue();
            }

            queue.WakeUp(42);

            // Die Lease muss deutlich vor dem nächsten Poll-Zeitpunkt (t=12) gesetzt sein.
            var deadline = DateTime.UtcNow.AddMilliseconds(2500);
            var acquired = false;
            await using var verifyContext = new StatusServerDbContext(dbContextOptions);
            while (DateTime.UtcNow < deadline)
            {
                var state = await verifyContext.GitHubRepositoryStatisticsSyncStates
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.RepositoryId == 42, TestContext.Current.CancellationToken);
                if (state?.LeaseOwner is not null)
                {
                    acquired = true;
                    break;
                }

                await Task.Delay(100, TestContext.Current.CancellationToken);
            }

            acquired.Should().BeTrue(
                "das Wake-up muss den aktuell beobachteten Read erreichen — nicht einen verwaisten Rest früherer Poll-Zyklen");
        }
        finally
        {
            await cancellation.CancelAsync();
            await service.StopAsync(CancellationToken.None);
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
