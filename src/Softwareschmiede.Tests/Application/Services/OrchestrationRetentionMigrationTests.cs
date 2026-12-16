using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Migrationstest gegen einen echten Altbestand: Die Datenbank wird zunächst exakt
/// auf die letzte Migration vor den retentionfesten Verarbeitungsmarken gebracht, mit einer
/// bereits durable aufgenommenen Ereigniszeile befüllt und anschließend auf den aktuellen Stand
/// migriert. Der Neuverarbeitungsschutz des Altbestands muss dabei erhalten bleiben.</summary>
public sealed class OrchestrationRetentionMigrationTests : IDisposable
{
    private const string PreRetentionMigration = "20261213141534_AddProjectOrchestrationUiState";
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-retention-migration-" + Guid.NewGuid().ToString("N") + ".db");

    /// <summary>Entfernt die SQLite-Testdatenbank.</summary>
    public void Dispose()
    {
        try { if (File.Exists(_databasePath)) File.Delete(_databasePath); } catch (IOException) { }
    }

    private SoftwareschmiedeDbContext CreateContext()
        => TestDbContextFactory.CreateSqlite($"Data Source={_databasePath}");

    /// <summary>Die Migration erzeugt für bereits vorhandene durable Ereignisse inhaltsfreie
    /// Verarbeitungsmarken mit identischem EventKey, DeliveryId, Serversequenz und Aufnahmezeitpunkt.</summary>
    [Fact]
    public async Task Migration_BackfillsRetentionSafeMarkers_ForExistingDurableEvents()
    {
        var projectId = Guid.NewGuid();
        var ingestedUtc = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);
        using (var db = CreateContext())
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(PreRetentionMigration, TestContext.Current.CancellationToken);

            // Das Projekt wird bewusst per Roh-SQL statt über das aktuelle EF-Modell eingefügt:
            // Die Datenbank steht hier absichtlich auf einer älteren Migration, in der spätere
            // Modellspalten (z. B. OrchestrationSessionPluginId) noch nicht existieren. EF würde
            // alle aktuell gemappten Spalten schreiben und damit am Altschema scheitern.
            // Die Guid wird in der von Microsoft.Data.Sqlite verwendeten Großschreibung geschrieben, damit der Fremdschlüssel
            // der anschließend per EF eingefügten Ereigniszeile exakt übereinstimmt.
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Projekte (Id, Name, ErstellungsDatum, Status) VALUES ({0}, {1}, {2}, {3})",
                projectId.ToString().ToUpperInvariant(),
                "Altbestand",
                ingestedUtc.AddDays(-1).ToUnixTimeMilliseconds(),
                "Aktiv");
            db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                LocalSequence = 1,
                ServerSequence = 4711,
                EventKey = "altbestand-event-key",
                EventType = "issues.opened",
                Kind = "issueOpened",
                DeliveryId = "altbestand-delivery",
                NormalizedPayload = "{}",
                RawPayload = "altbestand-rohpayload",
                OccurredUtc = ingestedUtc.AddMinutes(-1),
                IngestedUtc = ingestedUtc,
                Status = ProjectOrchestrationEventStatus.Completed,
                CompletedUtc = ingestedUtc.AddMinutes(1),
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);

            await migrator.MigrateAsync(cancellationToken: TestContext.Current.CancellationToken);
        }

        using (var verifyDb = CreateContext())
        {
            var marker = await verifyDb.ProjectOrchestrationProcessedEventMarkers.SingleAsync(TestContext.Current.CancellationToken);
            marker.ProjectId.Should().Be(projectId);
            marker.EventKey.Should().Be("altbestand-event-key");
            marker.DeliveryId.Should().Be("altbestand-delivery");
            marker.ServerSequence.Should().Be(4711);
            marker.IngestedUtc.Should().Be(ingestedUtc);
            marker.Id.Should().NotBeEmpty("die Migration muss für jede Bestandszeile eine gültige GUID erzeugen");
        }
    }
}
