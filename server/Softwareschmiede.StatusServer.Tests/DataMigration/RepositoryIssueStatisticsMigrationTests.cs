using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.Tests.DataMigration;

/// <summary>Migrationstest mit Bestandsdaten: migriert eine SQLite-Datei zunächst explizit
/// auf den letzten Stand vor dem Feature, fügt repräsentative Zeilen ein, migriert dann auf
/// <c>latest</c> und prüft Schema/Indizes sowie unveränderte Bestandsdaten.</summary>
public sealed class RepositoryIssueStatisticsMigrationTests
{
    private const string PreFeatureMigration = "20261205150426_ScmWorkOrderEventVersionKeys";

    /// <summary>MigrationAufLatest ErhaltBestandsdatenUndErzeugtNeueTabellen.</summary>
    [Fact]
    public async Task MigrationAufLatest_ErhaltBestandsdatenUndErzeugtNeueTabellen()
    {
        var path = Path.Combine(Path.GetTempPath(), "sws-migration-test-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var connectionString = "Data Source=" + path;
            var connectionId = Guid.NewGuid();
            var installationRowId = Guid.NewGuid();
            var workOrderId = Guid.NewGuid();

            // 1. Explizit auf den letzten Migrationsstand vor diesem Feature migrieren.
            await using (var preContext = CreateContext(connectionString))
            {
                await preContext.GetService<IMigrator>().MigrateAsync(PreFeatureMigration, TestContext.Current.CancellationToken);
            }

            // 2. Repräsentative Bestandsdaten einfügen.
            await using (var seedContext = CreateContext(connectionString))
            {
                // Die Anbindung wird — wie die übrigen Altbestände unten — über rohes SQL
                // mit dem damaligen Spaltenstand eingefügt: Das aktuelle Modell trägt inzwischen
                // die Spalten der Webhook-Ablehnungszählung, die es im Pre-Feature-Schema nicht gab.
                await seedContext.Database.ExecuteSqlAsync($$"""
                    INSERT INTO "GitHubAppConnections" (
                        "Id", "Name", "AppId", "CreatedUtc", "UpdatedUtc"
                    ) VALUES (
                        {{connectionId}}, 'Test-App', 12345, 0, 0
                    )
                    """, cancellationToken: TestContext.Current.CancellationToken);
                seedContext.GitHubAppInstallations.Add(new GitHubAppInstallation
                {
                    Id = installationRowId,
                    ConnectionId = connectionId,
                    InstallationId = 987654,
                    AccountLogin = "octo",
                    AccountType = "Organization",
                    CreatedUtc = DateTimeOffset.UnixEpoch,
                    UpdatedUtc = DateTimeOffset.UnixEpoch,
                });
                seedContext.GitHubAppInstallationRepositories.Add(new GitHubAppInstallationRepository
                {
                    Id = Guid.NewGuid(),
                    InstallationRowId = installationRowId,
                    RepositoryId = 123456789,
                    FullName = "octo/demo",
                    CreatedUtc = DateTimeOffset.UnixEpoch,
                });
                await seedContext.SaveChangesAsync(TestContext.Current.CancellationToken);

                // Webhook-Deliveries und ScmWorkOrders haben nach dem Pre-Feature-Stand zusätzliche
                // Spalten erhalten (RawPayloadTruncated bzw. ConsumerKind/EventStreamKey/ServerSequence);
                // der Altbestand wird daher modellunabhängig über rohe SQL-Inserts mit dem damaligen
                // Spaltenstand eingefügt, damit der Test gegen das reale Pre-Feature-Schema arbeitet.
                await seedContext.Database.ExecuteSqlAsync($$"""
                    INSERT INTO "GitHubWebhookDeliveries" (
                        "Id", "ConnectionId", "DeliveryId", "EventType",
                        "RawPayload", "PayloadSha256", "ReceivedUtc"
                    ) VALUES (
                        {{Guid.NewGuid()}}, {{connectionId}}, 'delivery-1', 'issues',
                        X'010203', {{new string('a', 64)}}, 0
                    )
                    """, cancellationToken: TestContext.Current.CancellationToken);
                const string eventJson = """{"reference":{"repository":{"host":"github.com","repositoryId":"octo/demo"}}}""";
                await seedContext.Database.ExecuteSqlAsync($$"""
                    INSERT INTO "ScmWorkOrders" (
                        "Id", "ScmType", "ProviderInstallationKey", "Host", "RepositoryId",
                        "NumericRepositoryId", "RepositoryOwner", "RepositoryName", "EventType",
                        "ReferenceKind", "ReferenceNumber", "ReferenceNodeId", "ReferenceUrl",
                        "EventTimestampUtc", "Status", "EventJson", "EventKey", "DeduplicationKey",
                        "SourceDeliveryKey", "AttemptCount", "NextAttemptUtc", "LeaseOwner", "LeaseUntilUtc",
                        "LastError", "CreatedUtc", "UpdatedUtc", "CompletedUtc", "FailedUtc", "EventVersionKey"
                    ) VALUES (
                        {{workOrderId}}, 'github', 'inst-key', 'github.com', 'octo/demo',
                        '123456789', 'octo', 'demo', 'issues',
                        'Issue', 7, 'node-1', 'https://github.com/octo/demo/issues/7',
                        0, 'Pending', {{eventJson}}, 'key-1', 'dedup-1',
                        'delivery-1', 0, NULL, NULL, NULL,
                        NULL, 0, 0, NULL, NULL, 'version-1'
                    )
                    """, cancellationToken: TestContext.Current.CancellationToken);
            }

            // 3. Auf latest migrieren.
            await using (var latestContext = CreateContext(connectionString))
            {
                await latestContext.Database.MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);
            }

            // 4. Bestandsdaten unverändert.
            await using (var verifyContext = CreateContext(connectionString))
            {
                var workOrder = await verifyContext.ScmWorkOrders.SingleAsync(o => o.Id == workOrderId, cancellationToken: TestContext.Current.CancellationToken);
                workOrder.NumericRepositoryId.Should().Be("123456789");
                workOrder.EventKey.Should().Be("key-1");

                var installation = await verifyContext.GitHubAppInstallations.SingleAsync(i => i.Id == installationRowId, cancellationToken: TestContext.Current.CancellationToken);
                installation.InstallationId.Should().Be(987654);

                var deliveryCount = await verifyContext.GitHubWebhookDeliveries.CountAsync(cancellationToken: TestContext.Current.CancellationToken);
                deliveryCount.Should().Be(1);
            }

            // 5. Schema: neue Tabellen und der Index auf ScmWorkOrders.NumericRepositoryId vorhanden.
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(TestContext.Current.CancellationToken);

            var tables = await QueryStringsAsync(connection, "SELECT name FROM sqlite_master WHERE type = 'table'");
            tables.Should().Contain("GitHubRepositoryCatalogEntries");
            tables.Should().Contain("GitHubRepositoryIssues");
            tables.Should().Contain("GitHubRepositoryIssueEvents");
            tables.Should().Contain("GitHubRepositoryStatisticsSyncStates");
            tables.Should().Contain("GitHubRepositoryStatisticsSnapshots");
            tables.Should().Contain("GitHubRepositoryStatisticsMonthlyPoints");
            tables.Should().Contain("GitHubRepositoryStatisticsBacklogPoints");

            var syncColumns = await QueryStringsAsync(connection,
                "SELECT name FROM pragma_table_info('GitHubRepositoryStatisticsSyncStates')");
            syncColumns.Should().NotContain("AttemptCount",
                "die ungepflegte Versuchszählung wurde vor der ersten Auslieferung aus dem unreleased Statistikschema entfernt");

            var indexes = await QueryStringsAsync(connection,
                "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'ScmWorkOrders'");
            indexes.Should().Contain(name => name.Contains("NumericRepositoryId"),
                "die Migration erzeugt einen nicht-eindeutigen Index auf ScmWorkOrders.NumericRepositoryId");
        }
        finally
        {
            TryDelete(path);
        }
    }

    private static StatusServerDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<StatusServerDbContext>()
            .UseSqlite(connectionString)
            .Options;
        return new StatusServerDbContext(options);
    }

    private static async Task<List<string>> QueryStringsAsync(SqliteConnection connection, string sql)
    {
        var results = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(reader.GetString(0));
        }

        return results;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Temp-Datei kann im Fehlerfall verbleiben; der Test ist bereits entschieden.
        }
    }
}
