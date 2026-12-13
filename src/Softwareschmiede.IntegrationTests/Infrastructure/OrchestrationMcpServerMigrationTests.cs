using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using static Softwareschmiede.IntegrationTests.Infrastructure.MigrationTestSql;

namespace Softwareschmiede.IntegrationTests.Infrastructure;

/// <summary>Prüft die Migration <c>AddOrchestrationMcpServer</c> an einer echten SQLite-Datenbankdatei:
/// die drei neuen Tabellen des internen MCP-Servers sowie die neuen Spalten
/// (<c>Projects.OrchestrationPausedUntilUtc</c>, <c>AlertReferences.AlertNumber</c>) werden angelegt
/// und die Migration ist auf dem vorherigen Stand anwendbar.</summary>
public sealed class OrchestrationMcpServerMigrationTests
{
    private const string Migration = "20261213072145_AddOrchestrationMcpServer";
    private const string PreviousMigration = "20261213053406_AddOrchestrationDataFoundations";

    /// <summary>Die Migration legt Token-, Idempotenz- und Bestätigungstabelle sowie die neuen Spalten an.</summary>
    [Fact]
    public async Task Migration_CreatesMcpServerSchema()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);

        var migrate = () => db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);
        await migrate.Should().NotThrowAsync();

        (await TableExistsAsync(db, "OrchestrationMcpTokens")).Should().BeTrue();
        (await TableExistsAsync(db, "OrchestrationMcpIdempotentRequests")).Should().BeTrue();
        (await TableExistsAsync(db, "OrchestrationMcpConfirmations")).Should().BeTrue();

        var pauseColumn = await ExecuteScalarAsync(db,
            "SELECT COUNT(*) FROM pragma_table_info('Projekte') WHERE name = 'OrchestrationPausedUntilUtc'");
        Convert.ToInt32(pauseColumn).Should().Be(1);
        var alertNumberColumn = await ExecuteScalarAsync(db,
            "SELECT COUNT(*) FROM pragma_table_info('AlertReferenzen') WHERE name = 'AlertNumber'");
        Convert.ToInt32(alertNumberColumn).Should().Be(1);

        // Der Token-Hash ist eindeutig indiziert — Klartext-Token werden niemals persistiert.
        var hashIndex = await ExecuteScalarAsync(db,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'OrchestrationMcpTokens' AND sql LIKE '%TokenHash%'");
        Convert.ToInt32(hashIndex).Should().BeGreaterThan(0);
    }

    /// <summary>Die vollständige Migration bis zum aktuellen Stand bleibt anwendbar.</summary>
    [Fact]
    public async Task Migration_ToLatest_Succeeds()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        var migrate = () => db.Context.Database.MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);
        await migrate.Should().NotThrowAsync();
    }
}
