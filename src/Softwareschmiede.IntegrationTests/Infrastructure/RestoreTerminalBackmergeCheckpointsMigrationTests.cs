using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using static Softwareschmiede.IntegrationTests.Infrastructure.MigrationTestSql;

namespace Softwareschmiede.IntegrationTests.Infrastructure;

/// <summary>Prüft die Datenkorrektur terminaler Backmerge-Bewertungs-Checkpoints an einer SQLite-Datenbankdatei.</summary>
public sealed class RestoreTerminalBackmergeCheckpointsMigrationTests
{
    private const string TargetMigration = "20261212085726_RestoreTerminalBackmergeCheckpoints";
    private const string PreviousMigration = "20261201043847_AddScmEventResponseCorrection";

    /// <summary>Die Migration stellt den terminalen Prüfzeitpunkt bereits bewerteter Backmerge-Zeilen wieder her.</summary>
    /// <param name="errorCode">Terminaler Backmerge-Bewertungscode.</param>
    [Theory]
    [InlineData("Decided")]
    [InlineData("Merged")]
    public async Task Migration_RestoreTerminalBackmergeCheckpoints_RestoresTerminalNextAttempt(string errorCode)
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        const string sourceKey = "backmerge/softwareschmiede.github/github.com/owner%2Frepo/1";
        await InsertCheckpointAsync(db, sourceKey, errorCode, null);

        await db.Context.Database.MigrateAsync(TargetMigration, cancellationToken: TestContext.Current.CancellationToken);

        (await ReadNextAttemptAsync(db, sourceKey)).Should().Be(long.MaxValue);
    }

    /// <summary>Die Migration lässt wiederholbare Checkpoints und ihre bestehende Wiederholungsplanung unverändert.</summary>
    [Fact]
    public async Task Migration_RestoreTerminalBackmergeCheckpoints_LeavesRetryableCheckpointUntouched()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        const string sourceKey = "backmerge/softwareschmiede.github/github.com/owner%2Frepo/2";
        const long retryAt = 123456789;
        await InsertCheckpointAsync(db, sourceKey, "WaitingForMergeable", retryAt);

        await db.Context.Database.MigrateAsync(TargetMigration, cancellationToken: TestContext.Current.CancellationToken);

        (await ReadNextAttemptAsync(db, sourceKey)).Should().Be(retryAt);
    }

    private static Task InsertCheckpointAsync(DatabaseFixture db, string sourceKey, string errorCode, long? nextAttemptUtc)
        => ExecuteNonQueryAsync(
            db,
            """
            INSERT INTO ScmObservationCheckpoints (SourceKey, WatermarkUtc, Failures, NextAttemptUtc, ErrorCode, Diagnostic)
            VALUES ($sourceKey, NULL, 0, $nextAttemptUtc, $errorCode, NULL);
            """,
            ("$sourceKey", sourceKey),
            ("$nextAttemptUtc", nextAttemptUtc),
            ("$errorCode", errorCode));

    private static async Task<long?> ReadNextAttemptAsync(DatabaseFixture db, string sourceKey)
        => (long?)await ExecuteScalarAsync(
            db,
            "SELECT NextAttemptUtc FROM ScmObservationCheckpoints WHERE SourceKey = $sourceKey;",
            ("$sourceKey", sourceKey));
}
