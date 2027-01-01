using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using static Softwareschmiede.IntegrationTests.Infrastructure.MigrationTestSql;

namespace Softwareschmiede.IntegrationTests.Infrastructure;

/// <summary>
/// Prüft die Migration <c>AddOrchestrationDataFoundations</c> an einer SQLite-Datenbankdatei mit
/// Altbeständen: historische Mehrfachzuordnungen desselben Repositorys dürfen die Migration nicht
/// scheitern lassen; der idempotente Start-Backfill kanonisiert die Altbestände anschließend,
/// markiert Mehrfachzuordnungen als sichtbar/auflösbare Eindeutigkeitskonflikte und nimmt sie über
/// den Konfliktmarker aus dem gefilterten Eindeutigkeitsindex. Testdaten werden per Roh-SQL gegen
/// das Schema angelegt und gelesen, damit spätere Modelländerungen diese Tests nicht beeinflussen.
/// </summary>
public sealed class ProjectOrchestrationDataMigrationTests
{
    private const string Migration = "20261213053406_AddOrchestrationDataFoundations";
    private const string PreviousMigration = "20261201043847_AddScmEventResponseCorrection";

    /// <summary>Die Migration selbst scheitert nicht an historischen Mehrfachzuordnungen, und der
    /// Start-Backfill kanonisiert HTTPS- und SCP-SSH-Adressen desselben Repositorys auf denselben
    /// kleingeschriebenen Schlüssel — beide Zeilen werden als Konflikt sichtbar markiert.</summary>
    [Fact]
    public async Task MigrationAndBackfill_CanonicalizesLegacyRows_UniformlyAcrossUrlForms()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        var projectA = await CreateProjectAsync(db);
        var projectB = await CreateProjectAsync(db);
        var httpsId = await CreateRepositoryAsync(db, projectA, "https://github.com/Owner/Repo.git");
        var sshId = await CreateRepositoryAsync(db, projectB, "git@github.com:Owner/Repo.git");

        var migrate = () => db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);
        await migrate.Should().NotThrowAsync("Mehrfachzuordnungen im Altbestand dürfen die Migration nicht scheitern lassen");

        await RunStartupBackfillAsync(db);

        var canonicalHttps = (string?)(await ReadRepositoryColumnAsync(db, httpsId, "CanonicalAddress"));
        var canonicalSsh = (string?)(await ReadRepositoryColumnAsync(db, sshId, "CanonicalAddress"));
        canonicalHttps.Should().Be("github|github.com/owner/repo",
            "die Kanonisierung ist pluginfamilienbasiert, host/pfad-förmig und kleingeschrieben");
        canonicalSsh.Should().Be(canonicalHttps,
            "SCP-SSH- und HTTPS-Adressformen desselben Repositorys ergeben denselben Schlüssel");
        (await ReadRepositoryColumnAsync(db, httpsId, "UniquenessConflict")).Should().Be(1L,
            "die Mehrfachzuordnung wird als sichtbarer Konflikt markiert");
        (await ReadRepositoryColumnAsync(db, sshId, "UniquenessConflict")).Should().Be(1L);
    }

    /// <summary>Historische Mehrfachzuordnungen des Kurzalias (<c>owner/repo</c> in abweichender
    /// Großschreibung) werden erkannt und markiert; der eindeutige Altbestand wird regulär
    /// kanonisiert und bleibt konfliktfrei.</summary>
    [Fact]
    public async Task MigrationAndBackfill_DetectsDuplicatesOfShortAlias_AndKeepsUniqueRowsClean()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        var projectA = await CreateProjectAsync(db);
        var projectB = await CreateProjectAsync(db);
        var projectC = await CreateProjectAsync(db);
        var first = await CreateRepositoryAsync(db, projectA, "owner/repo");
        var second = await CreateRepositoryAsync(db, projectB, "OWNER/Repo");
        var unique = await CreateRepositoryAsync(db, projectC, "anderer/eindeutig");

        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);
        await RunStartupBackfillAsync(db);

        var firstCanonical = (string)(await ReadRepositoryColumnAsync(db, first, "CanonicalAddress"))!;
        var secondCanonical = (string)(await ReadRepositoryColumnAsync(db, second, "CanonicalAddress"))!;
        firstCanonical.Should().Be("github|github.com/owner/repo", "der Kurzalias wird hostergänzt kanonisiert");
        secondCanonical.Should().Be(firstCanonical, "Großschreibung spielt für die Eindeutigkeit keine Rolle");
        (await ReadRepositoryColumnAsync(db, first, "UniquenessConflict")).Should().Be(1L);
        (await ReadRepositoryColumnAsync(db, second, "UniquenessConflict")).Should().Be(1L);
        var uniqueCanonical = (string)(await ReadRepositoryColumnAsync(db, unique, "CanonicalAddress"))!;
        uniqueCanonical.Should().Be("github|github.com/anderer/eindeutig");
        (await ReadRepositoryColumnAsync(db, unique, "UniquenessConflict")).Should().Be(0L);
    }

    /// <summary>Der Backfill ist idempotent: Ein zweiter Lauf (zweiter App-Start) ändert nichts mehr.</summary>
    [Fact]
    public async Task StartupBackfill_IsIdempotent()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        var projectA = await CreateProjectAsync(db);
        await CreateRepositoryAsync(db, projectA, "owner/repo");
        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);

        var firstRun = await RunStartupBackfillAsync(db);
        var secondRun = await RunStartupBackfillAsync(db);

        firstRun.Should().BeGreaterThan(0, "der erste Backfill kanonisiert den Altbestand");
        secondRun.Should().Be(0, "ein wiederholter Backfill ist eine Nulloperation");
    }

    /// <summary>Konfliktauflösung: Nach dem Entfernen der doppelten Zuordnung hebt der
    /// Reevaluationslauf die Konfliktmarkierung der verbleibenden Zeile wieder auf.</summary>
    [Fact]
    public async Task ConflictResolution_AfterRemovingDuplicateAssignment_ClearsTheFlag()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        var projectA = await CreateProjectAsync(db);
        var projectB = await CreateProjectAsync(db);
        var first = await CreateRepositoryAsync(db, projectA, "owner/repo");
        var second = await CreateRepositoryAsync(db, projectB, "owner/repo");
        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);
        await RunStartupBackfillAsync(db);
        (await ReadRepositoryColumnAsync(db, first, "UniquenessConflict")).Should().Be(1L, "Vorbedingung: Konflikt besteht");

        // Auflösung: Die Zuordnung im zweiten Projekt wird entfernt (wie über die Oberfläche).
        await ExecuteNonQueryAsync(db, "DELETE FROM GitRepositories WHERE Id = $id;", ("$id", second));
        await using (var context = db.CreateNewContext())
        {
            var service = new RepositoryUniquenessService(context, new RepositoryCanonicalizer(null), NullLogger<RepositoryUniquenessService>.Instance);
            await service.ReevaluateConflictFlagsAsync(ct: TestContext.Current.CancellationToken);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await ReadRepositoryColumnAsync(db, first, "UniquenessConflict")).Should().Be(0L,
            "die verbleibende Zeile ist nach der Auflösung wieder eindeutig zugeordnet");
    }

    /// <summary>Der gefilterte Eindeutigkeitsindex existiert nach der Migration: Neue Duplikate
    /// ohne Konfliktflag werden datenbankseitig abgelehnt, konfliktmarkierte Zeilen sind ausgenommen.</summary>
    [Fact]
    public async Task Migration_FilteredUniqueIndex_RejectsNewDuplicates_ButExcludesConflictRows()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);
        var projectA = await CreateProjectAsync(db);
        var projectB = await CreateProjectAsync(db);
        var conflictOne = await InsertRepositoryPostMigrationAsync(db, projectA, "conflict:x", conflict: true);
        var conflictTwo = await InsertRepositoryPostMigrationAsync(db, projectB, "conflict:x", conflict: true);
        conflictOne.Should().NotBe(conflictTwo, "Vorbedingung: zwei konfliktmarkierte Zeilen mit gleichem Schlüssel sind indexseitig ausgenommen");

        await InsertRepositoryPostMigrationAsync(db, projectA, "github|github.com/owner/repo", conflict: false);

        var insertDuplicate = async () =>
            await InsertRepositoryPostMigrationAsync(db, projectB, "github|github.com/owner/repo", conflict: false);
        await insertDuplicate.Should().ThrowAsync<Exception>(
            "ein neues Duplikat ohne Konfliktflag muss am gefilterten Eindeutigkeitsindex scheitern");
    }

    /// <summary>Die Orchestrierungs-Tabellen und Projekt-Spalten werden angelegt.</summary>
    [Fact]
    public async Task Migration_CreatesOrchestrationSchema_TablesAndProjectColumns()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);
        foreach (var table in new[] { "OrchestrationPrompts", "ProjectOrchestrationEvents", "ProjectOrchestrationAuditEntries" })
        {
            (await TableExistsAsync(db, table)).Should().BeFalse($"Vorbedingung: {table} existiert vor der Migration nicht");
        }

        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);

        foreach (var table in new[] { "OrchestrationPrompts", "ProjectOrchestrationEvents", "ProjectOrchestrationAuditEntries" })
        {
            (await TableExistsAsync(db, table)).Should().BeTrue($"{table} muss durch die Migration angelegt werden");
        }

        foreach (var column in new[] { "OrchestrationSessionId", "OrchestrationPrompt", "OrchestrationPaused" })
        {
            (await ColumnExistsAsync(db, "Projekte", column)).Should().BeTrue($"Projekte.{column} muss angelegt werden");
        }

        // Rohpayload-Trunkierungsfelder und Sequenzfelder am Ereignisspeicher.
        foreach (var column in new[] { "RawPayload", "RawPayloadSha256", "RawPayloadTruncated", "LocalSequence", "ServerSequence", "BatchId", "Status" })
        {
            (await ColumnExistsAsync(db, "ProjectOrchestrationEvents", column)).Should().BeTrue($"ProjectOrchestrationEvents.{column} muss angelegt werden");
        }

        // Audit-Pflichtfelder inklusive normalisierter Repository-Korrelation.
        foreach (var column in new[] { "CanonicalRepositoryAddress", "SessionId", "CliRunId", "BatchId", "ToolName", "RequestId", "RedactedParameters", "Outcome", "CorrelationId", "TimestampUtc" })
        {
            (await ColumnExistsAsync(db, "ProjectOrchestrationAuditEntries", column)).Should().BeTrue($"ProjectOrchestrationAuditEntries.{column} muss angelegt werden");
        }
    }

    /// <summary>Die Sequenz-Integrität ist datenbankseitig abgesichert: je Projekt darf es keine
    /// zwei Ereignisse mit derselben lokalen Zustellsequenz und keine zwei Aufnahmen desselben
    /// EventKeys geben.</summary>
    [Fact]
    public async Task Migration_EnforcesSequenceAndEventKeyUniqueness_PerProject()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);
        var projectId = await CreateProjectAsync(db);
        await InsertEventAsync(db, projectId, "key-1", localSequence: 1);

        var duplicateSequence = async () => await InsertEventAsync(db, projectId, "key-2", localSequence: 1);
        await duplicateSequence.Should().ThrowAsync<Exception>("die lokale Zustellsequenz ist je Projekt eindeutig");

        var duplicateKey = async () => await InsertEventAsync(db, projectId, "key-1", localSequence: 2);
        await duplicateKey.Should().ThrowAsync<Exception>("die Aufnahme desselben EventKeys ist dedupliziert");

        // Ein zweites Projekt besitzt einen eigenen Sequenzraum.
        var otherProject = await CreateProjectAsync(db);
        await InsertEventAsync(db, otherProject, "key-1", localSequence: 1);
    }

    /// <summary><c>Down()</c> entfernt das Orchestrierungsschema wieder.</summary>
    [Fact]
    public async Task Migration_Down_RemovesOrchestrationSchema()
    {
        await using var db = await DatabaseFixture.CreateAsync(TestContext.Current.CancellationToken);
        await db.Context.Database.MigrateAsync(Migration, cancellationToken: TestContext.Current.CancellationToken);

        await db.Context.Database.MigrateAsync(PreviousMigration, cancellationToken: TestContext.Current.CancellationToken);

        foreach (var table in new[] { "OrchestrationPrompts", "ProjectOrchestrationEvents", "ProjectOrchestrationAuditEntries" })
        {
            (await TableExistsAsync(db, table)).Should().BeFalse($"{table} muss durch Down() entfernt werden");
        }

        (await ColumnExistsAsync(db, "Projekte", "OrchestrationSessionId")).Should().BeFalse();
        (await ColumnExistsAsync(db, "GitRepositories", "CanonicalAddress")).Should().BeFalse();
    }

    /// <summary>Führt den idempotenten Start-Backfill auf einem frischen DbContext aus — so wie
    /// der Anwendungsstart nach der Schema-Migration.</summary>
    private static async Task<int> RunStartupBackfillAsync(DatabaseFixture db)
    {
        await using var context = db.CreateNewContext();
        var service = new RepositoryUniquenessService(context, new RepositoryCanonicalizer(null), NullLogger<RepositoryUniquenessService>.Instance);
        return await service.EnsureCanonicalAddressesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<bool> ColumnExistsAsync(DatabaseFixture db, string table, string column)
    {
        var count = (long)(await ExecuteScalarAsync(
            db,
            $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $column;",
            ("$column", column)))!;
        return count > 0;
    }

    private static async Task<string> CreateProjectAsync(DatabaseFixture db)
    {
        var id = NewId();
        await ExecuteNonQueryAsync(
            db,
            "INSERT INTO Projekte (Id, Name, Beschreibung, ErstellungsDatum, Status) VALUES ($id, $name, NULL, $erstellt, 'Aktiv');",
            ("$id", id),
            ("$name", $"Projekt {id[..8]}"),
            ("$erstellt", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        return id;
    }

    /// <summary>Legt eine Repository-Zeile im <em>Legacy-Schema</em> an (vor der Migration existieren
    /// CanonicalAddress/UniquenessConflict noch nicht).</summary>
    private static async Task<string> CreateRepositoryAsync(DatabaseFixture db, string projectId, string url)
    {
        var id = NewId();
        await ExecuteNonQueryAsync(
            db,
            """
            INSERT INTO GitRepositories
                (Id, ProjektId, PluginTyp, RepositoryUrl, RepositoryName, Aktiv, IssueAufbereitungAktiv, DefaultSourceBranchName)
            VALUES ($id, $projektId, 'GitHub', $url, 'repo', 1, 0, NULL);
            """,
            ("$id", id),
            ("$projektId", projectId),
            ("$url", url));
        return id;
    }

    /// <summary>Legt eine Repository-Zeile im <em>Zielschema</em> (nach der Migration) an.</summary>
    private static async Task<string> InsertRepositoryPostMigrationAsync(DatabaseFixture db, string projectId, string canonical, bool conflict)
    {
        var id = NewId();
        await ExecuteNonQueryAsync(
            db,
            """
            INSERT INTO GitRepositories
                (Id, ProjektId, PluginTyp, RepositoryUrl, RepositoryName, Aktiv, IssueAufbereitungAktiv,
                 DefaultSourceBranchName, CanonicalAddress, UniquenessConflict)
            VALUES ($id, $projektId, 'GitHub', 'owner/repo', 'repo', 1, 0, NULL, $canonical, $conflict);
            """,
            ("$id", id),
            ("$projektId", projectId),
            ("$canonical", canonical),
            ("$conflict", conflict ? 1 : 0));
        return id;
    }

    private static async Task InsertEventAsync(DatabaseFixture db, string projectId, string eventKey, long localSequence)
    {
        await ExecuteNonQueryAsync(
            db,
            """
            INSERT INTO ProjectOrchestrationEvents
                (Id, ProjectId, EventKey, EventType, Kind, DeliveryId, NormalizedPayload, RawPayload, RawPayloadSha256,
                 RawPayloadTruncated, OccurredUtc, ServerSequence, LocalSequence, Status, BatchId,
                 DeliveredUtc, CompletedUtc, ProcessingError, IngestedUtc)
            VALUES ($id, $projectId, $eventKey, 'issues.opened', 'IssueCreated', NULL, '{}', NULL, NULL,
                    0, $now, NULL, $sequence, 'Pending', NULL,
                    NULL, NULL, NULL, $now);
            """,
            ("$id", NewId()),
            ("$projectId", projectId),
            ("$eventKey", eventKey),
            ("$sequence", localSequence),
            ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    private static async Task<object?> ReadRepositoryColumnAsync(DatabaseFixture db, string repositoryId, string column)
    {
        var value = await ExecuteScalarAsync(db, $"SELECT [{column}] FROM GitRepositories WHERE Id = $id;", ("$id", repositoryId));
        return value is DBNull ? null : value;
    }

    private static string NewId() => Guid.NewGuid().ToString().ToUpperInvariant();
}
