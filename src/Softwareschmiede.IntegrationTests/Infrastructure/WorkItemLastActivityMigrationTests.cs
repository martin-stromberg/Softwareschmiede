using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using static Softwareschmiede.IntegrationTests.Infrastructure.MigrationTestSql;

namespace Softwareschmiede.IntegrationTests.Infrastructure;

/// <summary>Prüft Migration und Upgrade-Backfill des persistenten Aufgaben-Aktivitätszeitstempels.</summary>
public sealed class WorkItemLastActivityMigrationTests
{
    private const string TargetMigration = "20261214212122_AddWorkItemLastActivityUtc";
    private const string PreviousMigration = "20261213154732_AddOrchestrationRetentionMarkers";

    /// <summary>Bestandsdaten erhalten beim Upgrade den dokumentierten Initialwert
    /// <c>LastCliStartUtc ?? CreatedAt</c>, ohne dass ihre übrigen Daten verloren gehen.</summary>
    [Fact]
    public async Task MigrateAsync_AddWorkItemLastActivityUtc_BackfillsExistingRowsWithoutDataLoss()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);

        var projectId = Guid.NewGuid().ToString();
        await ExecuteNonQueryAsync(
            db,
            "INSERT INTO Projekte (Id, Name, Beschreibung, ErstellungsDatum, Status) VALUES ($id, $name, NULL, $erstellt, $status);",
            ("$id", projectId),
            ("$name", "Backfill-Projekt"),
            ("$erstellt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            ("$status", "Aktiv"));

        const long createdWithCliStart = 1_767_000_100_001;
        const long lastCliStart = 1_767_000_200_002;
        const long createdWithoutCliStart = 1_767_000_300_003;
        var withCliStartId = await InsertLegacyWorkItemAsync(db, projectId, createdWithCliStart, lastCliStart, "Mit CLI-Start");
        var fallbackId = await InsertLegacyWorkItemAsync(db, projectId, createdWithoutCliStart, null, "Nur Erstellungsdatum");

        await db.Context.Database.MigrateAsync(TargetMigration, cancellationToken: TestContext.Current.CancellationToken);

        (await ReadLastActivityAsync(db, withCliStartId)).Should().Be(lastCliStart);
        (await ReadLastActivityAsync(db, fallbackId)).Should().Be(createdWithoutCliStart);
        (await ExecuteScalarAsync(db, "SELECT Titel FROM Aufgaben WHERE Id = $id;", ("$id", withCliStartId)))
            .Should().Be("Mit CLI-Start", "das Upgrade darf bestehende Aufgabeninhalte nicht verlieren");
    }

    /// <summary>Die additive Spalte ist nach gezieltem Downgrade wieder entfernt.</summary>
    [Fact]
    public async Task MigrateAsync_AddWorkItemLastActivityUtc_CanRollbackAdditiveColumn()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);

        (await ExecuteScalarAsync(db, "SELECT 1 FROM pragma_table_info('Aufgaben') WHERE name='LastActivityUtc';"))
            .Should().NotBeNull();

        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);

        (await ExecuteScalarAsync(db, "SELECT 1 FROM pragma_table_info('Aufgaben') WHERE name='LastActivityUtc';"))
            .Should().BeNull();
    }

    private static async Task<string> InsertLegacyWorkItemAsync(
        DatabaseFixture db,
        string projectId,
        long createdAtUnixMs,
        long? lastCliStartUnixMs,
        string title)
    {
        var id = Guid.NewGuid().ToString();
        await ExecuteNonQueryAsync(
            db,
            """
            INSERT INTO Aufgaben
                (Id, ProjektId, Titel, AnforderungsBeschreibung, Status, AusfuehrungsStatus,
                 ErstellungsDatum, AktiveRunId, LastHeartbeatUtc, LetzterCliStartUtc, LaufStatus,
                 RecoveryVersion, Auftragsart)
            VALUES
                ($id, $projektId, $titel, NULL, 'Gestartet', 'Aktiv',
                 $erstellt, NULL, NULL, $letzterCliStartUtc, NULL,
                 0, 'Anweisung');
            """,
            ("$id", id),
            ("$projektId", projectId),
            ("$titel", title),
            ("$erstellt", createdAtUnixMs),
            ("$letzterCliStartUtc", lastCliStartUnixMs));
        return id;
    }

    private static async Task<long?> ReadLastActivityAsync(DatabaseFixture db, string workItemId)
        => (long?)await ExecuteScalarAsync(
            db,
            "SELECT LastActivityUtc FROM Aufgaben WHERE Id = $id;",
            ("$id", workItemId));
}
