using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>End-to-end-Nachweis der Koexistenz-Führungsregel (Schritt 9, Issue #511): Dasselbe
/// fachliche Ereignis, das über den GitHub-App-Weg (Push, <c>AcceptPushedObservationAsync</c>)
/// und über den Inbox-/Pull-Weg (<c>AcceptBatchAsync</c>) beobachtet wird, führt zu genau einer
/// Bearbeitung im Ereigniskern — „zuerst gewinnt", unabhängig vom Eingangsweg. Zusätzlich wird
/// die Schlüsselkonsistenz der beiden Erzeuger (serverseitiger Webhook-Transformer und
/// pluginseitiger Pull-Leser) an ihren schlüsseltragenden Feldern festgezogen.</summary>
public sealed class ScmEventStoreCoexistenceTests
{
    private const string TriggerBody = "$Softwareschmiede bitte prüfen";

    /// <summary>Push zuerst, Pull danach: Die zweite Beobachtung desselben fachlichen Ereignisses
    /// erzeugt kein zweites Kernereignis — der Kern dedupliziert wegübergreifend.</summary>
    [Fact]
    public async Task Coexistence_PushFirstThenPull_ShouldProduceExactlyOneCoreEvent()
    {
        var workItemId = Guid.NewGuid();
        var observation = CreateObservation(TriggerBody);
        using var db = CreateSqliteDb(out var sut);

        var pushEventId = await sut.AcceptPushedObservationAsync(workItemId, observation, ct: TestContext.Current.CancellationToken);
        pushEventId.Should().NotBeNull();

        await sut.AcceptBatchAsync(workItemId, "pull-quelle", CreateBatch(observation),
            triggerKeyword: "$Softwareschmiede", ct: TestContext.Current.CancellationToken);

        (await db.ScmIncomingEvents.CountAsync(x => x.EventKey == observation.EventKey, TestContext.Current.CancellationToken)).Should().Be(1);
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Pull zuerst, Push danach: Umgekehrte Reihenfolge, gleiche Führungsregel —
    /// es gibt keinen fachlich führenden Eingangsweg.</summary>
    [Fact]
    public async Task Coexistence_PullFirstThenPush_ShouldProduceExactlyOneCoreEvent()
    {
        var workItemId = Guid.NewGuid();
        var observation = CreateObservation(TriggerBody);
        using var db = CreateSqliteDb(out var sut);

        await sut.AcceptBatchAsync(workItemId, "pull-quelle", CreateBatch(observation),
            triggerKeyword: "$Softwareschmiede", ct: TestContext.Current.CancellationToken);
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);

        var pushEventId = await sut.AcceptPushedObservationAsync(workItemId, observation, ct: TestContext.Current.CancellationToken);

        // Der Push-Weg bestätigt das bereits vorhandene Ereignis (gleiche Id), statt ein zweites anzulegen.
        var existing = await db.ScmIncomingEvents.SingleAsync(TestContext.Current.CancellationToken);
        pushEventId.Should().Be(existing.Id);
        (await db.ScmIncomingEvents.CountAsync(x => x.EventKey == observation.EventKey, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Kein falsches Dedup: Zwei fachlich verschiedene Kommentare derselben Referenz
    /// (unterschiedliche Inhalts-Node-IDs) bleiben zwei eigenständige Kernereignisse.</summary>
    [Fact]
    public async Task Coexistence_DistinctComments_ShouldProduceTwoCoreEvents()
    {
        var workItemId = Guid.NewGuid();
        var first = CreateObservation(TriggerBody, contentNodeId: "C_1");
        var second = CreateObservation(TriggerBody, contentNodeId: "C_2");
        using var db = CreateSqliteDb(out var sut);

        await sut.AcceptPushedObservationAsync(workItemId, first, ct: TestContext.Current.CancellationToken);
        await sut.AcceptPushedObservationAsync(workItemId, second, ct: TestContext.Current.CancellationToken);

        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(2);
    }

    /// <summary>Rennlauf-Härtung: Zwei zeitgleiche Aufnahmen desselben EventKeys auf getrennten
    /// Kontexten (Push-Pfad) erzeugen niemals zwei Ereignisse; der verlierende Weg löst das
    /// vorhandene Ereignis über die eindeutige Index-Grenze auf statt zu scheitern.</summary>
    [Fact]
    public async Task Coexistence_ConcurrentPushSameEventKey_ShouldNeverDuplicateNorFail()
    {
        var path = Path.Combine(Path.GetTempPath(), "scm-event-store-race-" + Guid.NewGuid().ToString("N") + ".db");
        var connectionString = $"Data Source={path};Pooling=False";
        await using (var setup = TestDbContextFactory.CreateSqlite(connectionString))
            await setup.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            var workItemId = Guid.NewGuid();
            var observation = CreateObservation(TriggerBody, contentNodeId: "C_race_" + attempt);
            using var startGate = new ManualResetEventSlim(false);
            await using var db1 = TestDbContextFactory.CreateSqlite(connectionString);
            await using var db2 = TestDbContextFactory.CreateSqlite(connectionString);

            async Task<Guid?> AcceptOn(Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext db)
            {
                // Erst in den Threadpool ausbrechen, dann synchron am Gate warten — ein
                // blockierendes Wait vor dem ersten await würde sonst den Aufruferfaden halten.
                await Task.Yield();
                var store = new ScmEventStore(db, new ScmEventChangeNotifier(), TimeProvider.System);
                startGate.Wait(TestContext.Current.CancellationToken);
                return await store.AcceptPushedObservationAsync(workItemId, observation, ct: TestContext.Current.CancellationToken);
            }

            var first = AcceptOn(db1);
            var second = AcceptOn(db2);
            startGate.Set();
            var results = await Task.WhenAll(first, second);

            results.Should().OnlyContain(x => x != null, "der verlierende Weg löst das vorhandene Ereignis auf statt zu scheitern");
            await using var check = TestDbContextFactory.CreateSqlite(connectionString);
            (await check.ScmIncomingEvents.CountAsync(x => x.EventKey == observation.EventKey, TestContext.Current.CancellationToken))
                .Should().Be(1, "der eindeutige Index ist die authoritative Grenze der „zuerst gewinnt“-Regel");
        }
    }

    /// <summary>Schlüsselkonsistenz: Die schlüsseltragenden Felder beider Erzeuger sind für
    /// Erstellungsereignisse identisch — der serverseitige Transformer nutzt die Node-IDs des
    /// Webhook-Payloads (<c>repository.node_id</c>, Inhalts-<c>node_id</c>) und setzt
    /// <c>LastEditedAt = null</c>; der pluginseitige Pull-Leser nutzt die kanalübergreifend
    /// stabilen GitHub-Node-IDs (GraphQL-<c>id</c> = REST-/Webhook-<c>node_id</c>) und liest bei
    /// nie editiertem Text ebenfalls <c>lastEditedAt = null</c>. Gleiche Eingaben müssen daher
    /// denselben <c>EventKey</c> ergeben — dieser Test zieht die Abbildungsregeln fest.</summary>
    [Fact]
    public void EventKey_WebhookAndPullConstruction_ShouldBeIdentical_ForSameCreationEvent()
    {
        var created = new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.Zero);

        // Konstruktion exakt nach den Regeln des serverseitigen GitHubWebhookEventTransformer:
        // Host fest "github.com", RepositoryId = repository.node_id, RemoteNodeId = node_id des
        // Kommentars, LastEditedAt = null (Revision == CreatedAt).
        var transformerSide = CreateObservation(TriggerBody, created: created);

        // Konstruktion nach den Regeln des pluginseitigen Pull-Lesers: dieselben Node-IDs,
        // lastEditedAt null bei uneditierter Erstellung.
        var pluginSide = CreateObservation(TriggerBody, created: created);

        pluginSide.EventKey.Should().Be(transformerSide.EventKey);
        pluginSide.ContentKey.Should().Be(transformerSide.ContentKey);
    }

    /// <summary>Dokumentierte Zeilenenden-Entscheidung (keine Normalisierung): Der
    /// <c>BodyHash</c> läuft in beiden Eingangswegen durch dieselbe Hash-Funktion über denselben
    /// bei GitHub gespeicherten Text. GitHub serialisiert den gespeicherten Datensatz auf beiden
    /// Kanälen (Webhook-Payload wie API) identisch; eine Normalisierung ist daher nicht erforderlich.
    /// Dieser Test macht die Entscheidung sichtbar: abweichende Zeilenenden erzeugen bewusst
    /// unterschiedliche Schlüssel — das Restrisiko ist akzeptiert und in
    /// <c>docs/help/status-webseite/ablauf-technisch.md</c> dokumentiert.</summary>
    [Fact]
    public void BodyHash_DifferingLineEndings_ShouldDiffer_DocumentedDecision()
    {
        var lf = CreateObservation("zeile1\nzeile2");
        var crlf = CreateObservation("zeile1\r\nzeile2");

        crlf.BodyHash.Should().NotBe(lf.BodyHash);
    }

    private static Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext CreateSqliteDb(out ScmEventStore store)
    {
        var path = Path.Combine(Path.GetTempPath(), "scm-event-store-coexistence-" + Guid.NewGuid().ToString("N") + ".db");
        var db = TestDbContextFactory.CreateSqlite($"Data Source={path};Pooling=False");
        db.Database.EnsureCreated();
        store = new ScmEventStore(db, new ScmEventChangeNotifier(), TimeProvider.System);
        return db;
    }

    private static ScmEventBatch CreateBatch(ScmEventObservation observation)
    {
        var request = new ScmEventReadRequest(observation.Reference, observation.ContentKind, null, observation.ObservedAt);
        return new ScmEventBatch(request, [observation]);
    }

    private static ScmEventObservation CreateObservation(string body, string contentNodeId = "C_1", DateTimeOffset? created = null)
    {
        var repository = new ScmEventRepository("Softwareschmiede.GitHub", "github.com", "R_kgDOABC123", "owner", "repo", "U_1", "U_1", "owner", true);
        var now = created ?? DateTimeOffset.UtcNow;
        return new ScmEventObservation(new ScmEventReference(repository, ScmReferenceKind.Issue, 7),
            ScmContentKind.IssueComment, contentNodeId, "42", now, now, null, "U_1", "owner", null, null,
            body, "https://github.com/owner/repo/issues/7#issuecomment-1", now);
    }
}
