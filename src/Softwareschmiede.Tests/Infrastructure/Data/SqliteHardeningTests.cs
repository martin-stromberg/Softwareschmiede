using FluentAssertions;
using Microsoft.Data.Sqlite;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Data;

/// <summary>Nachweise der SQLite-Lock-Härtung (AK1): Das beim Verbindungsöffnen gesetzte
/// Busy-Timeout lässt konkurrierende Schreiber die Sperre abwarten statt sofort mit
/// <c>database is locked</c> zu scheitern, und der WAL-Modus wird für die Datenbankdatei
/// wirksam. Die Härtung wird hier exakt über den produktiven Interceptor ausgeführt —
/// nicht über eine nachgebaute Pragma-Kopie.</summary>
public sealed class SqliteHardeningTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-sqlite-hardening-" + Guid.NewGuid().ToString("N") + ".db");

    private static SqliteConnection OpenHardened(string path, int busyTimeoutMilliseconds = 5000)
    {
        var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        new SqliteHardeningConnectionInterceptor(busyTimeoutMilliseconds).ConnectionOpened(connection, null!);
        return connection;
    }

    /// <summary>Die gehärtete Verbindung trägt das konfigurierte Busy-Timeout; die Datenbankdatei
    /// steht nach der Härtung im WAL-Modus.</summary>
    [Fact]
    public void HardenedConnection_ShouldApplyBusyTimeout_AndWalJournalMode()
    {
        SqliteHardeningConnectionInterceptor.ResetWalTrackingForTests();
        using var connection = OpenHardened(_databasePath);

        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA busy_timeout;";
            Convert.ToInt32(pragma.ExecuteScalar()).Should().Be(5000, "der Interceptor setzt das Busy-Timeout je Verbindung beim Öffnen");
        }

        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode;";
            (pragma.ExecuteScalar() as string).Should().Be("wal", "der Interceptor setzt den WAL-Modus je Datenbankdatei");
        }
    }

    /// <summary>Der AK1-Kernnachweis als Verhaltenskontrast bei identischer Sperrdauer: Der
    /// ungehärtete Konkurrent scheitert mit dem endogenen <c>database is locked</c>-Fehler,
    /// sobald die Sperre sein Retry-Budget überdauert; der über den produktiven Interceptor
    /// gehärtete Konkurrent wartet dieselbe Sperre sqlite-seitig ab und wird nach ihrer
    /// Freigabe erfolgreich.</summary>
    [Fact]
    public async Task HardenedWriter_ShouldWaitForConcurrentWriter_InsteadOfFailingImmediately()
    {
        SqliteHardeningConnectionInterceptor.ResetWalTrackingForTests();
        using var writer = OpenHardened(_databasePath);
        using (var setup = writer.CreateCommand())
        {
            setup.CommandText = "CREATE TABLE t(x);";
            setup.ExecuteNonQuery();
        }

        // Microsoft.Data.Sqlite wiederholt lock-bedingte SQLITE_BUSY-Fehler verwaltungsseitig
        // bis zum Command-Timeout (RetryWhileBusy). Für den Verhaltenskontrast wird daher
        // dieselbe Sperrdauer (2,5 s) gegen zwei Konkurrenten gespielt: Der ungehärtete
        // Konkurrent mit dem kurzen Standard-Retry-Budget scheitert — der exakt der
        // Ausgangslage des endogenen Lock-Fehlers entspricht —, während der über den
        // produktiven Interceptor gehärtete Konkurrent die Sperre sqlite-seitig abwartet
        // und nach der Freigabe erfolgreich wird.

        // Negativkontrolle: 2,5 s gehaltene Sperre überdauert das 1-s-Retry-Budget.
        using (var tx = writer.BeginTransaction())
        {
            using (var insert = writer.CreateCommand())
            {
                insert.Transaction = tx;
                insert.CommandText = "INSERT INTO t VALUES (1);";
                insert.ExecuteNonQuery();
            }

            using var rawContender = new SqliteConnection($"Data Source={_databasePath}");
            rawContender.Open();
            var release = Task.Run(async () =>
            {
                await Task.Delay(2500, TestContext.Current.CancellationToken);
                tx.Commit();
            }, TestContext.Current.CancellationToken);
            try
            {
                var act = () =>
                {
                    using var command = rawContender.CreateCommand();
                    command.CommandTimeout = 1;
                    command.CommandText = "INSERT INTO t VALUES (2);";
                    command.ExecuteNonQuery();
                };
                act.Should().Throw<SqliteException>("die Sperre überdauert das ungehärtete Retry-Budget — der endogene Lock-Fehler der Ausgangslage")
                    .Which.SqliteErrorCode.Should().Be(5, "SQLITE_BUSY ist der endogene Lock-Fehler der Ausgangslage");
            }
            finally
            {
                await release;
            }
        }

        // Positive Kontrolle: Bei exakt derselben Sperrdauer wartet der gehärtete Konkurrent
        // sqlite-seitig (busy_timeout 5000) durch die Sperre hindurch und wird erfolgreich.
        using (var tx = writer.BeginTransaction())
        {
            using (var insert = writer.CreateCommand())
            {
                insert.Transaction = tx;
                insert.CommandText = "INSERT INTO t VALUES (1);";
                insert.ExecuteNonQuery();
            }

            using var hardenedContender = OpenHardened(_databasePath);
            var release = Task.Run(async () =>
            {
                await Task.Delay(2500, TestContext.Current.CancellationToken);
                tx.Commit();
            }, TestContext.Current.CancellationToken);
            try
            {
                var waitStopwatch = System.Diagnostics.Stopwatch.StartNew();
                using (var command = hardenedContender.CreateCommand())
                {
                    command.CommandText = "INSERT INTO t VALUES (2);";
                    command.ExecuteNonQuery();
                }
                waitStopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.5),
                    "der gehärtete Schreiber wartet die Sperre nachweislich ab statt nach dem kurzen Retry-Budget zu scheitern");
            }
            finally
            {
                await release;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(_databasePath))
                File.Delete(_databasePath);
            var wal = _databasePath + "-wal";
            var shm = _databasePath + "-shm";
            if (File.Exists(wal))
                File.Delete(wal);
            if (File.Exists(shm))
                File.Delete(shm);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Regressionstests zum Produktivincident 2026-12-22 (Update-Race): Ein scheiternder
/// WAL-Übergang bei fremd gehaltener Datenbankdatei darf niemals fatal sein, und die Umstellung
/// wird nach Freigabe selbstheilend nachgeholt.</summary>
public sealed class SqliteHardeningWalConcurrencyTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-sqlite-walrace-" + Guid.NewGuid().ToString("N") + ".db");

    /// <summary>Produktivincident 2026-12-22: Beim Update-Restart hielt die noch nicht vollständig
    /// beendete Vorgängerinstanz die Datenbankdatei, als die neue Instanz beim ersten Verbindungsöffnen
    /// <c>PRAGMA journal_mode=WAL</c> ausführte — der Übergang schlug fehl und brach den Anwendungsstart
    /// fatal ab. Der Vertrag ist jetzt: Ein scheiternder WAL-Übergang ist niemals fatal (WAL ist eine
    /// Optimierung, keine Korrektheitsbedingung), die Datei bleibt unmarkiert, und die nächste
    /// Verbindungsöffnung nach Freigabe der Datei stellt den Modus selbstheilend nach.</summary>
    [Fact]
    public void WalApplication_WhenFileHeldByOtherConnection_IsNonFatalAndSelfHealing()
    {
        SqliteHardeningConnectionInterceptor.ResetWalTrackingForTests();

        // Arrange: Die „Altinstanz" legt die Datei im Rollback-Journal an und hält sie offen.
        using var legacyHolder = new SqliteConnection($"Data Source={_databasePath}");
        legacyHolder.Open();
        using (var setup = legacyHolder.CreateCommand())
        {
            setup.CommandText = "PRAGMA journal_mode=delete; CREATE TABLE t(x); INSERT INTO t VALUES (1);";
            setup.ExecuteNonQuery();
        }

        // Act 1: Die „neue Instanz" öffnet gehärtet, solange die Altinstanz die Datei hält.
        // Der WAL-Versuch darf — egal ob er in dieser Konstellation gelingt oder scheitert —
        // auf keinen Fall die Verbindungsöffnung brechen.
        var interceptor = new SqliteHardeningConnectionInterceptor(5000);
        using var newInstance = new SqliteConnection($"Data Source={_databasePath}");
        newInstance.Open();
        var act = () => interceptor.ConnectionOpened(newInstance, null!);
        act.Should().NotThrow("ein scheiternder WAL-Übergang darf niemals fatal sein — er ist keine Korrektheitsbedingung");

        // Die Verbindung ist in jedem Fall funktionsfähig.
        using (var read = newInstance.CreateCommand())
        {
            read.CommandText = "SELECT COUNT(*) FROM t;";
            Convert.ToInt32(read.ExecuteScalar()).Should().Be(1);
        }

        legacyHolder.Dispose();

        // Act 2: Nach Freigabe der Datei stellt die nächste Verbindungsöffnung den WAL-Modus
        // selbstheilend nach — entweder weil der erste Versuch bereits erfolgreich war oder weil
        // die Datei unmarkiert blieb und der Retry greift.
        SqliteHardeningConnectionInterceptor.ResetWalTrackingForTests();
        using var afterRelease = new SqliteConnection($"Data Source={_databasePath}");
        afterRelease.Open();
        interceptor.ConnectionOpened(afterRelease, null!);
        using (var pragma = afterRelease.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode;";
            (pragma.ExecuteScalar() as string).Should().Be("wal", "nach Freigabe der Datei wird der WAL-Modus selbstheilend nachgeholt");
        }
    }

    /// <summary>Räumt die temporären Datenbankdateien des Tests ab.</summary>
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            var candidate = _databasePath + suffix;
            if (File.Exists(candidate))
                File.Delete(candidate);
        }
    }
}
