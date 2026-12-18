using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using static Softwareschmiede.IntegrationTests.Infrastructure.MigrationTestSql;

namespace Softwareschmiede.IntegrationTests.Infrastructure;

/// <summary>
/// Prüft die Migration <c>AddOrchestrationSessionPluginId</c> an einer SQLite-Datenbankdatei mit
/// Altbeständen: die Spalte wird angelegt, nichtleere Legacy-Orchestrierungssessions werden als
/// Copilot-Bindungen backfilled (Copilot-only-Orchestrierung vor der Pluginauswahl), leere oder
/// fehlende Session-IDs bleiben neutral ohne Plugin-Zuordnung, das Backfill ist idempotent und
/// überschreibt keine bereits gesetzte Zuordnung, <c>Down()</c> entfernt die Spalte wieder und die
/// Migration läuft im vollständigen Kettendurchlauf bis zum aktuellen Stand. Testdaten werden per
/// Roh-SQL gegen das jeweilige Schema angelegt und gelesen, damit spätere Modelländerungen diese
/// Tests nicht beeinflussen.
/// </summary>
public sealed class AddOrchestrationSessionPluginIdMigrationTests
{
    private const string Migration = "20261216202100_AddOrchestrationSessionPluginId";
    private const string PreviousMigration = "20261214212122_AddWorkItemLastActivityUtc";

    /// <summary>Die Spalte wird angelegt und nichtleere Legacy-Session-IDs werden als
    /// Copilot-Bindung backfilled; NULL-, leere und reine Leerzeichen-Session-IDs bleiben neutral.</summary>
    [Fact]
    public async Task Migration_CreatesColumn_AndBackfillsCopilotOnlyForNonEmptyLegacySessions()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        (await ColumnExistsAsync(db, "Projekte", "OrchestrationSessionPluginId")).Should().BeFalse(
            "Vorbedingung: die Spalte existiert vor der Migration nicht");

        var withSession = await CreateProjectAsync(db, orchestrationSessionId: "legacy-copilot-session-1");
        var withoutSession = await CreateProjectAsync(db, orchestrationSessionId: null);
        var emptySession = await CreateProjectAsync(db, orchestrationSessionId: string.Empty);
        var whitespaceSession = await CreateProjectAsync(db, orchestrationSessionId: "   ");

        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);

        (await ColumnExistsAsync(db, "Projekte", "OrchestrationSessionPluginId")).Should().BeTrue(
            "Projekte.OrchestrationSessionPluginId muss angelegt werden");
        (await ReadPluginIdAsync(db, withSession)).Should().Be("github-copilot-cli",
            "Bestandssessions stammen aus der Copilot-only-Orchestrierung und werden als Copilot-Bindung backfilled");
        (await ReadPluginIdAsync(db, withoutSession)).Should().BeNull(
            "ohne Orchestrierungssession gibt es keine Plugin-Bindung");
        (await ReadPluginIdAsync(db, emptySession)).Should().BeNull(
            "eine leere Session-ID ist keine Bestandssession und bleibt neutral");
        (await ReadPluginIdAsync(db, whitespaceSession)).Should().BeNull(
            "eine reine Leerzeichen-Session-ID ist keine Bestandssession und bleibt neutral");
    }

    /// <summary>Das Backfill ist idempotent und überschreibt keine bereits gesetzte Plugin-Zuordnung:
    /// Ein erneutes Anwenden desselben Backfill-SQL ändert weder den Copilot-Backfill noch einen
    /// zwischenzeitlich abweichend gesetzten Wert.</summary>
    [Fact]
    public async Task Migration_Backfill_IsIdempotent_AndDoesNotOverwriteExistingBindings()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        var first = await CreateProjectAsync(db, orchestrationSessionId: "session-a");
        var second = await CreateProjectAsync(db, orchestrationSessionId: "session-b");
        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);
        (await ReadPluginIdAsync(db, first)).Should().Be("github-copilot-cli", "Vorbedingung: Backfill hat gegriffen");

        // Zwischenzeitlich abweichend gesetzte Zuordnung (z. B. kontrollierter Neuaufbau unter Devin).
        await ExecuteNonQueryAsync(db,
            "UPDATE Projekte SET OrchestrationSessionPluginId = 'devin-acp' WHERE Id = $id;",
            ("$id", second));

        // Erneutes Anwenden desselben idempotenten Backfill-SQL (wie ihn die Migration enthält).
        await ExecuteNonQueryAsync(db, """
            UPDATE Projekte
            SET OrchestrationSessionPluginId = 'github-copilot-cli'
            WHERE OrchestrationSessionId IS NOT NULL
              AND TRIM(OrchestrationSessionId) <> ''
              AND (OrchestrationSessionPluginId IS NULL OR TRIM(OrchestrationSessionPluginId) = '')
            """);

        (await ReadPluginIdAsync(db, first)).Should().Be("github-copilot-cli",
            "der bereits backfillte Wert bleibt unverändert");
        (await ReadPluginIdAsync(db, second)).Should().Be("devin-acp",
            "eine bereits gesetzte abweichende Plugin-Zuordnung wird nicht überschrieben");
    }

    /// <summary><c>Down()</c> entfernt die Spalte wieder vollständig.</summary>
    [Fact]
    public async Task Migration_Down_DropsColumn()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);
        (await ColumnExistsAsync(db, "Projekte", "OrchestrationSessionPluginId")).Should().BeTrue("Vorbedingung: Spalte existiert");

        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);

        (await ColumnExistsAsync(db, "Projekte", "OrchestrationSessionPluginId")).Should().BeFalse(
            "Down() muss die Spalte wieder entfernen");
        (await ColumnExistsAsync(db, "Projekte", "OrchestrationSessionId")).Should().BeTrue(
            "die übrigen Orchestrierungsspalten bleiben unangetastet");
    }

    /// <summary>Die Migration läuft im vollständigen Kettendurchlauf vom Vorgänger bis zum aktuellen
    /// Modellstand fehlerfrei durch; der Copilot-Backfill des Altbestands bleibt dabei erhalten.</summary>
    [Fact]
    public async Task Migration_Chain_ToLatest_Succeeds_WithBackfillIntact()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        var withSession = await CreateProjectAsync(db, orchestrationSessionId: "legacy-chain-session");

        var migrate = () => db.Context.Database.MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);
        await migrate.Should().NotThrowAsync("die vollständige Migrationskette bis zum aktuellen Stand muss fehlerfrei laufen");

        (await ColumnExistsAsync(db, "Projekte", "OrchestrationSessionPluginId")).Should().BeTrue();
        (await ReadPluginIdAsync(db, withSession)).Should().Be("github-copilot-cli",
            "der Copilot-Backfill des Altbestands übersteht den vollständigen Kettendurchlauf");
    }

    private static async Task<bool> ColumnExistsAsync(DatabaseFixture db, string table, string column)
    {
        var count = (long)(await ExecuteScalarAsync(
            db,
            $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $column;",
            ("$column", column)))!;
        return count > 0;
    }

    private static async Task<string?> ReadPluginIdAsync(DatabaseFixture db, string projectId)
        => (await ExecuteScalarAsync(
            db,
            "SELECT OrchestrationSessionPluginId FROM Projekte WHERE Id = $id;",
            ("$id", projectId))) as string;

    private static async Task<string> CreateProjectAsync(DatabaseFixture db, string? orchestrationSessionId)
    {
        var id = Guid.NewGuid().ToString("N");
        await ExecuteNonQueryAsync(
            db,
            "INSERT INTO Projekte (Id, Name, Beschreibung, ErstellungsDatum, Status, OrchestrationSessionId) VALUES ($id, $name, NULL, $erstellt, 'Aktiv', $session);",
            ("$id", id),
            ("$name", $"Projekt {id[..8]}"),
            ("$erstellt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            ("$session", orchestrationSessionId));
        return id;
    }
}
