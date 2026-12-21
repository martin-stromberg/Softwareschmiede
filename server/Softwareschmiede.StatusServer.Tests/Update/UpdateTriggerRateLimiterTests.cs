using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Tests.TestSupport;
using Softwareschmiede.StatusServer.Update;

namespace Softwareschmiede.StatusServer.Tests.Update;

/// <summary>Tests des persistenten Installations-Rate-Limits des Update-Triggers (W3/N2):
/// rollierendes Stundenfenster, atomare Reservierung auch bei Gleichzeitigkeit, begrenzte
/// Höchstzahl und persistente Verzeichnung (überlebt den durch die Installation ausgelösten Neustart).</summary>
public sealed class UpdateTriggerRateLimiterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Bis zur Höchstzahl sind Installationsauslösungen zulässig; die
    /// (<see cref="UpdateTriggerRateLimiter.MaxInstallStartsPerHour"/>+1)-te innerhalb
    /// derselben Stunde wird bereits bei der Reservierung verweigert.</summary>
    [Fact]
    public async Task RateLimitAllowsUpToMaxInstallsPerHourThenRejects()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var sut = new UpdateTriggerRateLimiter(testDb.Context, time);

        for (var i = 0; i < UpdateTriggerRateLimiter.MaxInstallStartsPerHour; i++)
        {
            (await sut.TryReserveInstallStartAsync(ct)).Should().NotBeNull($"Auslösung {i + 1} muss zulässig sein");
        }

        (await sut.CountRecentInstallStartsAsync(ct)).Should().Be(UpdateTriggerRateLimiter.MaxInstallStartsPerHour);
        (await sut.TryReserveInstallStartAsync(ct)).Should().BeNull("die Höchstzahl der Stunde ist erreicht");
        (await sut.CountRecentInstallStartsAsync(ct)).Should().Be(UpdateTriggerRateLimiter.MaxInstallStartsPerHour,
            "eine abgelehnte Reservierung darf den Zähler nicht verändern");
    }

    /// <summary>Eine freigegebene Reservierung zählt nicht: Nur nachweislich gestartete
    /// Installationen verbrauchen dauerhaft einen Platz im Stundenfenster.</summary>
    [Fact]
    public async Task ReleasedReservationDoesNotConsumeRateLimit()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var sut = new UpdateTriggerRateLimiter(testDb.Context, time);

        var reservation = await sut.TryReserveInstallStartAsync(ct);
        reservation.Should().NotBeNull();
        (await sut.CountRecentInstallStartsAsync(ct)).Should().Be(1);

        await sut.ReleaseInstallStartAsync(reservation!, ct);

        (await sut.CountRecentInstallStartsAsync(ct)).Should().Be(0,
            "ein nachweislich nicht gestarteter Installationsanlauf darf das Limit nicht verbrauchen");
    }

    /// <summary>Auslösungen außerhalb des rollierenden Fensters zählen nicht mehr —
    /// nach einer Stunde ist die Begrenzung wieder frei.</summary>
    [Fact]
    public async Task RateLimitWindowSlidesAndIgnoresExpiredEntries()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var sut = new UpdateTriggerRateLimiter(testDb.Context, time);

        for (var i = 0; i < UpdateTriggerRateLimiter.MaxInstallStartsPerHour; i++)
            (await sut.TryReserveInstallStartAsync(ct)).Should().NotBeNull();
        (await sut.TryReserveInstallStartAsync(ct)).Should().BeNull();

        time.Advance(TimeSpan.FromMinutes(59));
        (await sut.TryReserveInstallStartAsync(ct)).Should().BeNull("innerhalb der Stunde bleibt die Sperre bestehen");

        time.Advance(TimeSpan.FromMinutes(2));
        (await sut.TryReserveInstallStartAsync(ct)).Should().NotBeNull(
            "nach Ablauf des Fensters ist die Begrenzung wieder frei");
    }

    /// <summary>Der Altbestand der ersten Rate-Limit-Generation (kommagetrennte Liste in
    /// <see cref="UpdateTriggerRateLimiter.SettingsKey"/>) bleibt nach der Umstellung
    /// wirksam — bereits vor einem Update verzeichnete Auslösungen dürfen nicht verloren gehen.</summary>
    [Fact]
    public async Task LegacyCsvEntriesStillConsumeRateLimit()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var nowMs = Now.ToUnixTimeMilliseconds();
        testDb.Context.ServerSettings.Add(new ServerSetting
        {
            Key = UpdateTriggerRateLimiter.SettingsKey,
            Value = string.Join(',', Enumerable.Repeat(nowMs, UpdateTriggerRateLimiter.MaxInstallStartsPerHour)),
        });
        await testDb.Context.SaveChangesAsync(ct);
        var sut = new UpdateTriggerRateLimiter(testDb.Context, time);

        (await sut.CountRecentInstallStartsAsync(ct)).Should().Be(UpdateTriggerRateLimiter.MaxInstallStartsPerHour);
        (await sut.TryReserveInstallStartAsync(ct)).Should().BeNull(
            "die vor dem Update bereits verzeichnete Höchstzahl muss über den Versionswechsel wirksam bleiben");
    }

    /// <summary>Die Verzeichnung liegt in der Datenbank, nicht im Prozessgedächtnis:
    /// Eine neue Instanz des Begrenzers (prozessualer „Neustart") sieht dieselben
    /// Auslösungen — genau der Neustart-Fall, den das Rate-Limit absichern soll.</summary>
    [Fact]
    public async Task RateLimitStateSurvivesReconstruction()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);

        for (var i = 0; i < UpdateTriggerRateLimiter.MaxInstallStartsPerHour; i++)
            (await new UpdateTriggerRateLimiter(testDb.Context, time).TryReserveInstallStartAsync(ct)).Should().NotBeNull();

        // Frische Instanz wie nach einem Prozessneustart.
        var restarted = new UpdateTriggerRateLimiter(testDb.Context, time);
        (await restarted.CountRecentInstallStartsAsync(ct)).Should().Be(UpdateTriggerRateLimiter.MaxInstallStartsPerHour);
        (await restarted.TryReserveInstallStartAsync(ct)).Should().BeNull(
            "der installationsbedingte Neustart darf den Zähler nicht zurücksetzen");
    }

    /// <summary>N2: Gleichzeitige Auslösungen über unabhängige Datenbankverbindungen dürfen
    /// die Höchstzahl nicht überschreiten. Zählung und Verzeichnung sind eine einzige atomare
    /// SQL-Anweisung; selbst wenn alle Versuche denselben Zeitstempel haben, erhält jede
    /// Reservierung einen eindeutigen Schlüssel.</summary>
    [Fact]
    public async Task ConcurrentReservationsNeverExceedRateLimit()
    {
        var ct = TestContext.Current.CancellationToken;
        var directory = Path.Combine(Path.GetTempPath(), $"rate-limiter-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var databasePath = Path.Combine(directory, "statusserver.db");
            var options = new DbContextOptionsBuilder<StatusServerDbContext>()
                .UseSqlite($"Data Source={databasePath}")
                .Options;
            await using (var seedContext = new StatusServerDbContext(options))
                await seedContext.Database.EnsureCreatedAsync(ct);

            var time = new MutableTimeProvider(Now);
            const int attempts = 12;
            var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tasks = Enumerable.Range(0, attempts).Select(async _ =>
            {
                await startGate.Task.WaitAsync(ct);
                await using var context = new StatusServerDbContext(options);
                var limiter = new UpdateTriggerRateLimiter(context, time);
                return await limiter.TryReserveInstallStartAsync(ct);
            }).ToArray();

            startGate.SetResult();
            var reservations = await Task.WhenAll(tasks);

            reservations.Count(r => r is not null).Should().Be(UpdateTriggerRateLimiter.MaxInstallStartsPerHour,
                "die atomare SQL-Reservierung darf auch im Gleichzeitigkeitsfall nur drei Plätze vergeben");
            await using var verificationContext = new StatusServerDbContext(options);
            var verification = new UpdateTriggerRateLimiter(verificationContext, time);
            (await verification.CountRecentInstallStartsAsync(ct)).Should().Be(UpdateTriggerRateLimiter.MaxInstallStartsPerHour);
            (await verification.TryReserveInstallStartAsync(ct)).Should().BeNull();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // Wie in der Web-Factory: kurz offene SQLite-Handles sind unkritische Temp-Reste.
            }
        }
    }
}
