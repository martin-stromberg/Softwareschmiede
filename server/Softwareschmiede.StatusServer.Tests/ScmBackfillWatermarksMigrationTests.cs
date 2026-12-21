using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>T9 (AK8): Migrationstest der zerstörungsfreien Backfill-Watermark-/Webhook-Ablehnungs-
/// Nachrüstung gegen eine echte SQLite-Datei mit Altbestand vor der Schritt-2-Migration —
/// bestehende Anbindungen bleiben erhalten, neue Zähler starten bei null, und die Migration
/// enthält ausschließlich additive Operationen.</summary>
public sealed class ScmBackfillWatermarksMigrationTests
{
    private const string PreFeatureMigration = "20261213031955_ScmConsumerSequences";

    /// <summary>Ein Altbestand (Anbindung mit Daten) übersteht die Migration unverändert;
    /// die neuen Ablehnungszähler starten bei 0/<see langword="null"/>, die Watermark-Tabelle
    /// entsteht leer, und der einmalig gesetzte Bereitstellungs-Watermark ist anschließend wirksam.</summary>
    [Fact]
    public async Task MigrationPreservesConnectionsAndAddsitiveColumnsOnly()
    {
        var path = Path.Combine(Path.GetTempPath(), "statusserver-backfill-migration-" + Guid.NewGuid().ToString("N") + ".db");
        var options = new DbContextOptionsBuilder<StatusServerDbContext>()
            .UseSqlite($"Data Source={path};Pooling=False")
            .Options;
        var ct = TestContext.Current.CancellationToken;
        try
        {
            var connectionId = Guid.NewGuid();
            await using (var db = new StatusServerDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync(PreFeatureMigration, ct);

                // Altbestand im damaligen Schema (rohes SQL — das aktuelle Modell trägt
                // bereits die neuen Spalten, die es vor der Migration nicht gab).
                await db.Database.ExecuteSqlAsync($$"""
                    INSERT INTO "GitHubAppConnections" (
                        "Id", "Name", "AppId", "CreatedUtc", "UpdatedUtc"
                    ) VALUES (
                        {{connectionId}}, 'Altbestand-App', 4711, 0, 0
                    )
                    """, cancellationToken: ct);

                // Zerstörungsfreiheits-Guard: Das Migrationsskript ab dem Pre-Feature-Stand
                // (nur die Schritt-2-Migration ist neuer) darf keine destruktiven
                // Operationen enthalten — reines Additiv-Schema (AK8).
                var script = db.GetService<IMigrator>().GenerateScript(fromMigration: PreFeatureMigration);
                script.ToUpperInvariant().Should().NotContain("DROP TABLE");
                script.ToUpperInvariant().Should().NotContain("DROP COLUMN");
                script.ToUpperInvariant().Should().NotContain("DROP INDEX");
                script.Should().Contain("ScmConsumerKindWatermarks");

                await db.Database.MigrateAsync(ct);

                // Bestand erhalten, neue Spalten mit rückwärtskompatiblen Defaults.
                var connection = await db.GitHubAppConnections.AsNoTracking().SingleAsync(ct);
                connection.Id.Should().Be(connectionId);
                connection.Name.Should().Be("Altbestand-App");
                connection.RejectedWebhookDeliveryCount.Should().Be(0);
                connection.LastRejectedWebhookUtc.Should().BeNull();

                // Watermark-Tabelle existiert und ist leer — Bestands-Tokens behalten
                // damit als Horizont allein den Bereitstellungs-Watermark.
                (await db.ScmConsumerKindWatermarks.CountAsync(ct)).Should().Be(0);

                // Der Bereitstellungs-Watermark lässt sich auf der migrierten Datenbank setzen
                // und begrenzt den effektiven Horizont (max-Logik ohne Art-Zeile).
                var time = new TestSupport.MutableTimeProvider(new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero));
                var watermarks = new ScmConsumerKindWatermarkService(db, time);
                await watermarks.EnsureDeploymentWatermarkAsync(ct);
                (await watermarks.GetEffectiveWatermarkAsync(
                    StatusContracts.ScmWorkOrderConsumerKind.Classic, ct))
                    .Should().Be(time.GetUtcNow());
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
