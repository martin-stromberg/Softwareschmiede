using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests des projektbezogenen durable Ereignisspeichers: verlustfreie Vorhaltung
/// (Neustartfestigkeit), Dedup, 256-KiB-Rohpayload-Trunkierung mit SHA-256 vor der Trunkierung,
/// lokale monotone lückenlose Zustellsequenz je Projekt, Serversequenz als Korrelationsfeld und
/// der Batch-Lifecycle.</summary>
public sealed class ProjectOrchestrationEventStoreTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-eventstore-" + Guid.NewGuid().ToString("N") + ".db");

    /// <summary>Entfernt die SQLite-Testdatenbank.</summary>
    public void Dispose()
    {
        try { if (File.Exists(_databasePath)) File.Delete(_databasePath); }
        catch (IOException) { /* SQLite-Datei-Verweis wird prozessintern freigegeben */ }
    }

    private SoftwareschmiedeDbContext CreateContext()
    {
        var db = TestDbContextFactory.CreateSqlite($"Data Source={_databasePath}");
        db.Database.Migrate();
        return db;
    }

    private static async Task<Guid> AddProjectAsync(SoftwareschmiedeDbContext db, string name = "Ereignisprojekt")
    {
        // Die transaktionale Enabled-Sperre der Batchbildung (TOCTOU-Fix) verweigert Batches
        // für deaktivierte Projekte; der reguläre Zustellpfad dieser Tests spiegelt daher den
        // produktiven Normalfall eines aktivierten Projekts.
        var project = new Project { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTimeOffset.UtcNow, SmartOrchestrationEnabled = true };
        db.Projects.Add(project);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return project.Id;
    }

    private static ProjectOrchestrationEventInput CreateInput(string eventKey, string payload = "{}", long? serverSequence = null)
        => new(eventKey, "issues.opened", "IssueCreated", payload, DateTimeOffset.UtcNow, ServerSequence: serverSequence, RawPayload: payload);

    /// <summary>Aufgenommene Ereignisse überstehen einen App-Neustart (neuer DbContext auf derselben Datei) verlustfrei.</summary>
    [Fact]
    public async Task IngestedEvents_SurviveRestart_WithUnmodifiedPayload()
    {
        var projectId = Guid.Empty;
        var eventKey = "github|issue|7|opened";
        using (var db = CreateContext())
        {
            projectId = await AddProjectAsync(db);
            var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
            await sut.IngestAsync(projectId, CreateInput(eventKey, "{\"kind\":\"IssueCreated\"}", serverSequence: 4711), TestContext.Current.CancellationToken);
        }

        // „Neustart": neuer DbContext auf derselben SQLite-Datei.
        using (var db = CreateContext())
        {
            var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
            var events = await sut.ListAfterSequenceAsync(projectId, 0, ct: TestContext.Current.CancellationToken);

            events.Should().HaveCount(1, "der durable Speicher verliert über einen Neustart keinen unverarbeiteten Eintrag");
            events[0].EventKey.Should().Be(eventKey);
            events[0].NormalizedPayload.Should().Be("{\"kind\":\"IssueCreated\"}");
            events[0].Status.Should().Be(ProjectOrchestrationEventStatus.Pending);
            events[0].ServerSequence.Should().Be(4711, "die serverseitige Sequenz liegt als Herkunfts-/Korrelationsfeld am Ereignis");
            events[0].LocalSequence.Should().Be(1);
        }
    }

    /// <summary>Die lokale Zustellsequenz ist je Projekt strikt monoton und lückenlos — auch über Neustarts hinweg.</summary>
    [Fact]
    public async Task LocalSequence_IsStrictlyMonotonicAndGapless_PerProject_AcrossRestarts()
    {
        Guid firstProject, secondProject;
        using (var db = CreateContext())
        {
            firstProject = await AddProjectAsync(db, "Projekt 1");
            secondProject = await AddProjectAsync(db, "Projekt 2");
            var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
            for (var i = 0; i < 5; i++)
            {
                await sut.IngestAsync(firstProject, CreateInput($"p1-{i}"), TestContext.Current.CancellationToken);
            }

            await sut.IngestAsync(secondProject, CreateInput("p2-0"), TestContext.Current.CancellationToken);
        }

        using (var db = CreateContext())
        {
            var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
            // Nach dem „Neustart" werden weitere Ereignisse aufgenommen: die Sequenz setzt lückenlos fort.
            for (var i = 5; i < 8; i++)
            {
                await sut.IngestAsync(firstProject, CreateInput($"p1-{i}"), TestContext.Current.CancellationToken);
            }

            var events = await sut.ListAfterSequenceAsync(firstProject, 0, ct: TestContext.Current.CancellationToken);
            events.Select(x => x.LocalSequence).Should().BeEquivalentTo(Enumerable.Range(1, 8).Select(i => (long)i),
                "die Sequenz muss lückenlos von 1 bis n vergeben werden");
            events.Select(x => x.LocalSequence).Should().BeInAscendingOrder("die Ordnung ist strikt monoton");
            events.Select(x => x.LocalSequence).Should().OnlyHaveUniqueItems();

            var otherProject = await sut.ListAfterSequenceAsync(secondProject, 0, ct: TestContext.Current.CancellationToken);
            otherProject.Select(x => x.LocalSequence).Should().Equal(new[] { 1L },
                "jedes Projekt besitzt einen eigenen Sequenzraum");
            (await sut.GetCurrentSequenceAsync(firstProject, TestContext.Current.CancellationToken)).Should().Be(8);
        }
    }

    /// <summary>Die afterSequence-Abrufsemantik liefert ausschließlich jüngere Ereignisse in Sequenzreihenfolge.</summary>
    [Fact]
    public async Task ListAfterSequence_ReturnsOnlyNewerEvents_InSequenceOrder()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        for (var i = 0; i < 5; i++)
        {
            await sut.IngestAsync(projectId, CreateInput($"ev-{i}"), TestContext.Current.CancellationToken);
        }

        var events = await sut.ListAfterSequenceAsync(projectId, 3, ct: TestContext.Current.CancellationToken);

        events.Select(x => x.LocalSequence).Should().Equal(new[] { 4L, 5L });
    }

    /// <summary>Derselbe EventKey ist eine idempotente Aufnahme ohne Duplikat und ohne Sequenzlücke.</summary>
    [Fact]
    public async Task Ingest_DeduplicatesSameEventKey_WithoutGap()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);

        var first = await sut.IngestAsync(projectId, CreateInput("dup-key"), TestContext.Current.CancellationToken);
        var duplicate = await sut.IngestAsync(projectId, CreateInput("dup-key"), TestContext.Current.CancellationToken);
        var next = await sut.IngestAsync(projectId, CreateInput("next-key"), TestContext.Current.CancellationToken);

        first.IsDuplicate.Should().BeFalse();
        duplicate.IsDuplicate.Should().BeTrue();
        duplicate.Event.Id.Should().Be(first.Event.Id);
        next.Event.LocalSequence.Should().Be(2, "eine deduplizierte Aufnahme vergibt keine Sequenz und reißt keine Lücke");
        (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(2);
    }

    /// <summary>Rohpayloads bis 256 KiB bleiben unverändert; der Hash wird dennoch vollständig geführt.</summary>
    [Fact]
    public async Task RawPayload_WithinLimit_IsStoredUntruncated_WithFullHash()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        var payload = new string('r', ProjectOrchestrationEventStore.MaximumRawPayloadUtf8Bytes);
        var input = CreateInput("raw-limit") with { RawPayload = payload };

        var result = await sut.IngestAsync(projectId, input, TestContext.Current.CancellationToken);

        result.Event.RawPayloadTruncated.Should().BeFalse();
        result.Event.RawPayload.Should().Be(payload);
        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        result.Event.RawPayloadSha256.Should().Be(expectedHash);
    }

    /// <summary>Übergroße Rohpayloads werden trunkiert — mit Flag und dem SHA-256 der vollständigen
    /// Originalpayload, der vor der Trunkierung gebildet wird.</summary>
    [Fact]
    public async Task RawPayload_OverLimit_IsTruncatedWithPreTruncationHash()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        var payload = new string('r', ProjectOrchestrationEventStore.MaximumRawPayloadUtf8Bytes + 5000);
        var input = CreateInput("raw-over") with { RawPayload = payload };

        var result = await sut.IngestAsync(projectId, input, TestContext.Current.CancellationToken);

        result.Event.RawPayloadTruncated.Should().BeTrue();
        Encoding.UTF8.GetByteCount(result.Event.RawPayload!).Should().BeLessThanOrEqualTo(ProjectOrchestrationEventStore.MaximumRawPayloadUtf8Bytes);
        var fullHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        result.Event.RawPayloadSha256.Should().Be(fullHash, "der Hash bezieht sich auf die vollständige Originalpayload vor der Trunkierung");
        result.Event.RawPayloadSha256.Should().NotBe(
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(result.Event.RawPayload!))).ToLowerInvariant(),
            "der Hash darf nicht auf die trunkierte Payload gebildet worden sein");
    }

    /// <summary>Die Trunkierung zerreißt keine UTF-8-Multibyte-Sequenzen.</summary>
    [Fact]
    public void RawPayloadTruncation_NeverSplitsMultibyteCharacters()
    {
        // Fülle bis exakt an die Grenze mit ASCII, gefolgt von Multibyte-Zeichen über der Grenze.
        var filler = new string('a', ProjectOrchestrationEventStore.MaximumRawPayloadUtf8Bytes - 2);
        var payload = filler + "üüü" + new string('b', 100);

        var (truncated, truncatedFlag, _) = ProjectOrchestrationEventStore.PrepareRawPayload(payload);

        truncatedFlag.Should().BeTrue();
        truncated.Should().NotBeNull();
        var bytes = Encoding.UTF8.GetBytes(truncated!);
        bytes.Length.Should().BeLessThanOrEqualTo(ProjectOrchestrationEventStore.MaximumRawPayloadUtf8Bytes);
        // Gültigkeit: Der String enthält kein Ersatzzeichen einer zerrissenen Sequenz.
        truncated.Should().NotContain("�");
        truncated.Should().Be(filler + "ü", "das erste vollständige 'ü' passt noch, das zweite wird sauber abgeschnitten");
    }

    /// <summary>Die reine Leseabfrage der Warteschlange zeigt nur unabgeschlossene Ereignisse und
    /// ordnet bereits zugestellte/in Verarbeitung befindliche Arbeit sichtbar vor weiterhin
    /// vorgehaltenen Ereignissen — innerhalb beider Gruppen bleibt die lokale durable Sequenz
    /// verbindlich. Abgeschlossene Ereignisse bleiben im Verlauf, aber nicht in der Warteschlange.</summary>
    [Fact]
    public async Task ListQueueVisible_FiltersCompletedAndPrioritizesActiveStatesInSequence()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        for (var i = 0; i < 5; i++)
        {
            await sut.IngestAsync(projectId, CreateInput($"queue-{i}"), TestContext.Current.CancellationToken);
        }
        var rows = await db.ProjectOrchestrationEvents.OrderBy(x => x.LocalSequence).ToListAsync(TestContext.Current.CancellationToken);
        rows[0].Status = ProjectOrchestrationEventStatus.Delivered;
        rows[1].Status = ProjectOrchestrationEventStatus.Processing;
        rows[2].Status = ProjectOrchestrationEventStatus.Pending;
        rows[3].Status = ProjectOrchestrationEventStatus.Completed;
        rows[4].Status = ProjectOrchestrationEventStatus.Pending;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var visible = await sut.ListQueueVisibleAsync(projectId, ct: TestContext.Current.CancellationToken);

        visible.Select(x => x.LocalSequence).Should().Equal(1L, 2L, 3L, 5L);
        visible.Should().NotContain(x => x.LocalSequence == 4,
            "abgeschlossene Ereignisse sind keine vorgehaltene oder laufende Arbeit mehr");
        visible.Select(x => x.Status).Should().Equal(
            ProjectOrchestrationEventStatus.Delivered,
            ProjectOrchestrationEventStatus.Processing,
            ProjectOrchestrationEventStatus.Pending,
            ProjectOrchestrationEventStatus.Pending);
    }

    /// <summary>Der Batch-Lifecycle führt vorgehaltene Ereignisse nachvollziehbar über zugestellt
    /// und in Verarbeitung nach abgeschlossen — in Sequenzreihenfolge und mit Batch-Bezug.</summary>
    [Fact]
    public async Task BatchLifecycle_TracksDeliveryProcessingAndCompletion()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        for (var i = 0; i < 4; i++)
        {
            await sut.IngestAsync(projectId, CreateInput($"batch-{i}"), TestContext.Current.CancellationToken);
        }

        var (batchId, delivered) = await sut.CreateDeliveryBatchAsync(projectId, 3, TestContext.Current.CancellationToken);

        batchId.Should().NotBeNull();
        delivered.Should().HaveCount(3, "der Batch umfasst höchstens die vorgegebene Ereigniszahl");
        delivered.Select(x => x.LocalSequence).Should().Equal(new[] { 1L, 2L, 3L },
            "die Batchbildung folgt strikt der lokalen Zustellsequenz");
        delivered.Should().OnlyContain(x => x.Status == ProjectOrchestrationEventStatus.Delivered && x.BatchId == batchId);

        await sut.MarkBatchProcessingAsync(batchId!.Value, TestContext.Current.CancellationToken);
        var states = await sut.GetProcessingStateAsync(projectId, TestContext.Current.CancellationToken);
        states[ProjectOrchestrationEventStatus.Processing].Should().Be(3);
        states[ProjectOrchestrationEventStatus.Pending].Should().Be(1);

        await sut.CompleteBatchAsync(batchId.Value, ct: TestContext.Current.CancellationToken);
        states = await sut.GetProcessingStateAsync(projectId, TestContext.Current.CancellationToken);
        states[ProjectOrchestrationEventStatus.Completed].Should().Be(3);
        var completed = await db.ProjectOrchestrationEvents
            .Where(x => x.BatchId == batchId)
            .ToListAsync(TestContext.Current.CancellationToken);
        completed.Should().OnlyContain(x => x.CompletedUtc != null && x.DeliveredUtc != null);

        // Der vierte (vorgehaltene) Eintrag bildet den nächsten Batch.
        var (nextBatchId, nextDelivered) = await sut.CreateDeliveryBatchAsync(projectId, 32, TestContext.Current.CancellationToken);
        nextBatchId.Should().NotBeNull();
        nextDelivered.Select(x => x.LocalSequence).Should().Equal(new[] { 4L });
    }

    /// <summary>Batch-Obergrenze von 32 Ereignissen wird service-seitig durchgesetzt.</summary>
    [Fact]
    public async Task CreateDeliveryBatch_EnforcesMaximumOf32Events()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);

        var act = () => sut.CreateDeliveryBatchAsync(projectId, 33, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>Im kontrollierten Abschluss bündelt der Recovery-Filter ausschließlich durable
    /// markierte Wiederzustellungen; neue, niemals zugestellte Pending-Ereignisse bleiben ausgeschlossen.</summary>
    [Fact]
    public async Task CreateDeliveryBatch_RecoveryOnly_ExcludesNeverDeliveredPendingEvents()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        var recovery = await sut.IngestAsync(projectId, CreateInput("recovery-marker"), TestContext.Current.CancellationToken);
        await sut.IngestAsync(projectId, CreateInput("neu-nie-zugestellt"), TestContext.Current.CancellationToken);
        var recoveryRow = await db.ProjectOrchestrationEvents.SingleAsync(x => x.Id == recovery.Event.Id, TestContext.Current.CancellationToken);
        recoveryRow.ProcessingError = ProjectOrchestrationEventStore.RedeliveryUncertaintyMarker;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var (batchId, events) = await sut.CreateDeliveryBatchAsync(projectId, 32, TestContext.Current.CancellationToken, recoveryOnly: true);

        batchId.Should().NotBeNull();
        events.Select(x => x.EventKey).Should().Equal(new[] { "recovery-marker" },
            "nur früher zugestellte Ereignisse mit durablem Unsicherheitsmarker dürfen im Abschluss erneut gebündelt werden");
        var neverDelivered = await db.ProjectOrchestrationEvents.SingleAsync(x => x.EventKey == "neu-nie-zugestellt", TestContext.Current.CancellationToken);
        neverDelivered.Status.Should().Be(ProjectOrchestrationEventStatus.Pending);
        neverDelivered.BatchId.Should().BeNull("ein niemals zugestelltes Ereignis darf im kontrollierten Abschluss nicht neu zugestellt werden");
    }

    /// <summary>Die Retention-Löschung entfernt nur abgeschlossene Ereignisse nach der Frist.</summary>
    [Fact]
    public async Task DeleteCompletedBefore_RemovesOnlyCompletedEvents()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        for (var i = 0; i < 3; i++)
        {
            await sut.IngestAsync(projectId, CreateInput($"ret-{i}"), TestContext.Current.CancellationToken);
        }

        var (batchId, _) = await sut.CreateDeliveryBatchAsync(projectId, 2, TestContext.Current.CancellationToken);
        await sut.CompleteBatchAsync(batchId!.Value, ct: TestContext.Current.CancellationToken);

        var removed = await sut.DeleteCompletedBeforeAsync(projectId, DateTimeOffset.UtcNow.AddMinutes(1), TestContext.Current.CancellationToken);

        removed.Should().Be(2);
        var remaining = await db.ProjectOrchestrationEvents.ToListAsync(TestContext.Current.CancellationToken);
        remaining.Should().HaveCount(1);
        remaining[0].Status.Should().Be(ProjectOrchestrationEventStatus.Pending);
    }

    /// <summary>Die inhaltsfreie Verarbeitungsmarke entsteht atomar mit der durable Aufnahme
    /// und überlebt die physische Ereignis-Retention als exakter Neuverarbeitungsschutz.</summary>
    [Fact]
    public async Task IngestAndRetention_KeepProcessedEventMarkerWithoutPayload()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        var input = CreateInput("retention-marker-event", "{\"secret\":\"payload\"}", serverSequence: 42) with
        {
            DeliveryId = "delivery-42",
        };

        await sut.IngestAsync(projectId, input, TestContext.Current.CancellationToken);
        var (batchId, _) = await sut.CreateDeliveryBatchAsync(projectId, 1, TestContext.Current.CancellationToken);
        await sut.CompleteBatchAsync(batchId!.Value, ct: TestContext.Current.CancellationToken);

        var removed = await sut.DeleteCompletedBeforeAsync(projectId, DateTimeOffset.UtcNow.AddMinutes(1), TestContext.Current.CancellationToken);

        removed.Should().Be(1);
        (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
            "die payloadtragende Ereigniszeile wird physikalisch entfernt");
        var marker = await db.ProjectOrchestrationProcessedEventMarkers.SingleAsync(TestContext.Current.CancellationToken);
        marker.ProjectId.Should().Be(projectId);
        marker.EventKey.Should().Be("retention-marker-event");
        marker.DeliveryId.Should().Be("delivery-42");
        marker.ServerSequence.Should().Be(42);
        db.Entry(marker).CurrentValues.Properties.Select(x => x.Name).Should().NotContain(x => x.Contains("Payload"),
            "die retentionfeste Marke darf keine Payload- oder Inhaltsfelder besitzen");
    }

    /// <summary>Die fensterbewusste Batchbildung unterdrückt atomar einen Batch, dessen ältestes
    /// Ereignis noch innerhalb des Sammelfensters liegt: Die Ereignisse bleiben unveraendert
    /// vorgehalten und werden erst nach Ablauf der am Aufnahmezeitpunkt verankerten Deadline
    /// gebündelt. Damit kann kein frisches Ereignis das Fenster über die Lücke zwischen
    /// vorgelagerter Fensterbewertung und Batchbildung umgehen.</summary>
    [Fact]
    public async Task CreateDeliveryBatchWithCollectionWindow_WithholdsFreshOldestEvent_UntilWindowDeadline()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        var window = TimeSpan.FromMinutes(5);
        await sut.IngestAsync(projectId, CreateInput("fenster-frisch"), TestContext.Current.CancellationToken);

        var withheld = await sut.CreateDeliveryBatchWithCollectionWindowAsync(
            projectId, 32, 1024 * 1024, window, TestContext.Current.CancellationToken);

        withheld.WithheldByCollectionWindow.Should().BeTrue("das älteste Ereignis liegt noch im Sammelfenster");
        withheld.BatchId.Should().BeNull();
        var unveraendert = await db.ProjectOrchestrationEvents.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        unveraendert.Status.Should().Be(ProjectOrchestrationEventStatus.Pending, "die unterdrückte Batchbildung verändert den durable Bestand nicht");
        unveraendert.BatchId.Should().BeNull();
        unveraendert.DeliveredUtc.Should().BeNull();

        // Gealterte Aufnahme (Deadline bereits überschritten): dieselbe Bewertung bildet den Batch.
        var entry = await db.ProjectOrchestrationEvents.SingleAsync(TestContext.Current.CancellationToken);
        entry.IngestedUtc = DateTimeOffset.UtcNow.Add(-window).AddSeconds(-1);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var formed = await sut.CreateDeliveryBatchWithCollectionWindowAsync(
            projectId, 32, 1024 * 1024, window, TestContext.Current.CancellationToken);

        formed.WithheldByCollectionWindow.Should().BeFalse();
        formed.BatchId.Should().NotBeNull();
        formed.Events.Should().HaveCount(1);
    }

    /// <summary>Gemischter Bestand: Gehört das älteste Ereignis bereits hinter dem Fenster, werden
    /// frische Folgeereignisse desselben Bursts vollständig mitgebündelt — das Fenster frischer
    /// Folgeereignisse verzögert einen bereits reifen Batch niemals erneut.</summary>
    [Fact]
    public async Task CreateDeliveryBatchWithCollectionWindow_AgedOldestEvent_IncludesFreshFollowers()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        var window = TimeSpan.FromMinutes(5);
        await sut.IngestAsync(projectId, CreateInput("burst-alt"), TestContext.Current.CancellationToken);
        await sut.IngestAsync(projectId, CreateInput("burst-frisch"), TestContext.Current.CancellationToken);
        var oldest = await db.ProjectOrchestrationEvents.SingleAsync(x => x.EventKey == "burst-alt", TestContext.Current.CancellationToken);
        oldest.IngestedUtc = DateTimeOffset.UtcNow.Add(-window).AddSeconds(-1);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var formed = await sut.CreateDeliveryBatchWithCollectionWindowAsync(
            projectId, 32, 1024 * 1024, window, TestContext.Current.CancellationToken);

        formed.WithheldByCollectionWindow.Should().BeFalse();
        formed.Events.Should().HaveCount(2, "das frische Folgeereignis gehört zum selben Burst und wird mitgebündelt");
    }

    /// <summary>Transaktionale Enabled-Sperre der Batchbildung (TOCTOU-Fix): Ein nach der
    /// Deaktivierung des Projekts durable vorgehaltenes Ereignis darf unabhängig von jeder
    /// vorgelagerten Gate-Bewertung niemals in einen Batch gelangen — weder im normalen Pfad
    /// noch im fensterbewussten noch im Recovery-Pfad des kontrollierten Abschlusses. Die
    /// Schalterstellung wird dafür innerhalb derselben Transaktion wie die Batchbildung erneut
    /// gelesen; der Bestand bleibt unverändert vorgehalten und wird nach der Reaktivierung
    /// sequenzgetreu fortgesetzt. Der Test beweist die Sperre deterministisch direkt am Store,
    /// statt sich auf ein Timing-Rennen zu verlassen.</summary>
    [Fact]
    public async Task CreateDeliveryBatch_DisabledProject_NeverFormsBatch_UntilReactivation()
    {
        using var db = CreateContext();
        var projectId = await AddProjectAsync(db);
        var sut = new ProjectOrchestrationEventStore(db, NullLogger<ProjectOrchestrationEventStore>.Instance);
        var window = TimeSpan.Zero;
        await sut.IngestAsync(projectId, CreateInput("toctou-frisch"), TestContext.Current.CancellationToken);
        // Recovery-Kandidat: früher zugestellt und wegen ungeklärtem Verarbeitungsstand zurückgestellt.
        await sut.IngestAsync(projectId, CreateInput("toctou-recovery"), TestContext.Current.CancellationToken);
        var recoveryEntry = await db.ProjectOrchestrationEvents.SingleAsync(x => x.EventKey == "toctou-recovery", TestContext.Current.CancellationToken);
        recoveryEntry.ProcessingError = ProjectOrchestrationEventStore.RedeliveryUncertaintyMarker;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Deaktivierung nach der Aufnahme — genau der Bewirkungsfall der bewiesenen Race.
        var project = await db.Projects.SingleAsync(x => x.Id == projectId, TestContext.Current.CancellationToken);
        project.SmartOrchestrationEnabled = false;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var normal = await sut.CreateDeliveryBatchAsync(projectId, 32, 1024 * 1024, TestContext.Current.CancellationToken);
        normal.BatchId.Should().BeNull("ein deaktiviertes Projekt bildet keinen normalen Batch — der vorgelagerte Host-Gate kann die Race nicht abfangen");
        normal.Events.Should().BeEmpty();

        var windowed = await sut.CreateDeliveryBatchWithCollectionWindowAsync(
            projectId, 32, 1024 * 1024, window, TestContext.Current.CancellationToken);
        windowed.BatchId.Should().BeNull("die fensterbewusste Bildung nutzt denselben transaktionalen Rückhalt");
        windowed.WithheldByCollectionWindow.Should().BeFalse("die Unterdrückung ist keine Fensterwirkung, sondern die Schalter-Sperre");

        var recovery = await sut.CreateDeliveryBatchAsync(projectId, 32, 1024 * 1024, TestContext.Current.CancellationToken, recoveryOnly: true);
        recovery.BatchId.Should().BeNull("die Schalter-Sperre gilt fachlich auch für Wiederzustellungen mit ungeklärtem Verarbeitungsstand");
        recovery.Events.Should().BeEmpty();

        var bestand = await db.ProjectOrchestrationEvents.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        bestand.Should().HaveCount(2);
        bestand.Should().OnlyContain(x => x.Status == ProjectOrchestrationEventStatus.Pending && x.BatchId == null && x.DeliveredUtc == null,
            "die unterdrückte Batchbildung verändert den durable Bestand nicht");

        // Reaktivierung: der vorgehaltene Bestand setzt sequenzgetreu fort.
        var reaktiviert = await db.Projects.SingleAsync(x => x.Id == projectId, TestContext.Current.CancellationToken);
        reaktiviert.SmartOrchestrationEnabled = true;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var formed = await sut.CreateDeliveryBatchAsync(projectId, 32, 1024 * 1024, TestContext.Current.CancellationToken);
        formed.BatchId.Should().NotBeNull("nach der Reaktivierung wird der vorgehaltene Bestand wieder gebündelt");
        formed.Events.Should().HaveCount(2);
        formed.Events.Select(x => x.LocalSequence).Should().BeInAscendingOrder("die Fortsetzung folgt der lokalen Zustellsequenz");
    }
}
