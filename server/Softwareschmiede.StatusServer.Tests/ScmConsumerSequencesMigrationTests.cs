using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Migrationstest der zerstörungsfreien Consumer-/Sequenz-Nachrüstung gegen
/// eine echte SQLite-Datei mit Altbestand vor der Schritt-3-Migration.</summary>
public sealed class ScmConsumerSequencesMigrationTests
{
    /// <summary>Bestehende Aufträge werden dem klassischen Strom zugeordnet, erhalten
    /// eine zerstörungsfrei vergebene Sequenz in Erstellungsreihenfolge und der durable
    /// Stream-Zähler startet anschließend hinter dem Bestand.</summary>
    [Fact]
    public async Task MigrationBackfillsExistingWorkOrdersIntoClassicSequencedStream()
    {
        var path = Path.Combine(Path.GetTempPath(), "statusserver-migration-" + Guid.NewGuid().ToString("N") + ".db");
        var options = new DbContextOptionsBuilder<StatusServerDbContext>()
            .UseSqlite($"Data Source={path};Pooling=False")
            .Options;
        try
        {
            await using (var db = new StatusServerDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync(
                    "20261213003351_GitHubWebhookPayloadTruncation",
                    TestContext.Current.CancellationToken);

                var newerId = Guid.NewGuid();
                var olderId = Guid.NewGuid();
                await InsertLegacyOrderAsync(db, newerId, 2_000, "dedup-newer", "version-newer");
                await InsertLegacyOrderAsync(db, olderId, 1_000, "dedup-older", "version-older");

                await db.Database.MigrateAsync(TestContext.Current.CancellationToken);

                var orders = await db.ScmWorkOrders.AsNoTracking()
                    .OrderBy(o => o.ServerSequence)
                    .ToListAsync(TestContext.Current.CancellationToken);
                orders.Select(o => o.Id).Should().Equal(olderId, newerId);
                orders.Select(o => o.ServerSequence).Should().Equal(1, 2);
                orders.Should().OnlyContain(o => o.ConsumerKind == ScmWorkOrderConsumerKind.Classic);
                var expectedStreamKey = "Classic/"
                    + Uri.EscapeDataString("github-app/00000000-0000-0000-0000-000000000001/installation/42")
                    + "/github.com/R_kwDOLegacy";
                orders.Should().OnlyContain(o => o.EventStreamKey == expectedStreamKey);
                var stream = await db.ScmWorkOrderEventStreams.AsNoTracking()
                    .SingleAsync(TestContext.Current.CancellationToken);
                stream.StreamKey.Should().Be(expectedStreamKey);
                stream.LastSequence.Should().Be(2);
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static async Task InsertLegacyOrderAsync(
        StatusServerDbContext db,
        Guid id,
        long createdUtc,
        string deduplicationKey,
        string eventVersionKey)
    {
        const string providerKey = "github-app/00000000-0000-0000-0000-000000000001/installation/42";
        const string eventJson = """{"reference":{"repository":{"host":"github.com","repositoryId":"R_kwDOLegacy"}}}""";
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ScmWorkOrders" (
                "Id", "ScmType", "ProviderInstallationKey", "Host", "RepositoryId",
                "NumericRepositoryId", "RepositoryOwner", "RepositoryName", "EventType",
                "ReferenceKind", "ReferenceNumber", "ReferenceNodeId", "ReferenceUrl",
                "EventTimestampUtc", "Status", "EventJson", "EventKey", "DeduplicationKey",
                "SourceDeliveryKey", "AttemptCount", "NextAttemptUtc", "LeaseOwner", "LeaseUntilUtc",
                "LastError", "CreatedUtc", "UpdatedUtc", "CompletedUtc", "FailedUtc", "EventVersionKey"
            ) VALUES (
                {id}, 'neutralscm', {providerKey}, 'github.com', 'R_kwDOLegacy',
                '777001', 'owner', 'repo', 'issues.opened',
                'Issue', 7, 'I_kwDOLegacy', 'https://github.com/owner/repo/issues/7',
                1000, 'Pending', {eventJson}, {"event-" + deduplicationKey}, {deduplicationKey},
                'legacy-delivery', 0, NULL, NULL, NULL,
                NULL, {createdUtc}, {createdUtc}, NULL, NULL, {eventVersionKey}
            )
            """, cancellationToken: TestContext.Current.CancellationToken);
    }
}
