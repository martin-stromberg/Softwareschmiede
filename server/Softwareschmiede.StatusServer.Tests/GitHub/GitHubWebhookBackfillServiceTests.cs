using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Tests der Fanout-Nachrüstung (<see cref="GitHubWebhookBackfillService"/>) und der
/// Watermark-Generationslogik (<see cref="ScmConsumerKindWatermarkService"/>): Der Horizont wird
/// niemals unterschritten, historische Belege bleiben definitionsgemäß unverarbeitet, und die
/// Nachrüstung ist idempotent.</summary>
public sealed class GitHubWebhookBackfillServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    /// <summary>T2/T4 (AK1/AK2/AK3): Belege mit <c>ReceivedUtc</c> vor dem effektiven Watermark
    /// werden niemals nachgerüstet — auch nicht die verwaisten Erprobungsereignisse vom
    /// 2026-12-20. Ausschließlich Belege ab dem Horizont erzeugen Aufträge der Consumer-Art;
    /// die Nachrüstung ist beim Wiederholungslauf vollständig idempotent (Dedupe).</summary>
    [Fact]
    public async Task BackfillNeverCrossesWatermarkAndIsIdempotent()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, time, ct);
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);

        // Bereitstellungs-Watermark: der nachrüstungsfähige Stand ging am 21.12. um 08:00 live.
        time.UtcNow = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);
        await watermarks.EnsureDeploymentWatermarkAsync(ct);
        var deploymentUtc = time.GetUtcNow();

        // Smart-Token wird um 10:00 erstregistriert → effektiver Horizont = 10:00.
        time.UtcNow = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var tokens = new RelayTokenService(testDb.Context, time, watermarks);
        await tokens.CreateAsync("smart", ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        var registrationUtc = time.GetUtcNow();
        registrationUtc.Should().BeAfter(deploymentUtc);

        // Belege: (a) Erprobungsereignis vom 20.12. (vor Bereitstellung), (b) zwischen
        // Bereitstellung und Erstregistrierung, (c) nach der Erstregistrierung.
        await SeedDeliveryAsync(testDb, connectionId, "delivery-alt-erprobung",
            new DateTimeOffset(2026, 12, 20, 15, 0, 0, TimeSpan.Zero), ct);
        await SeedDeliveryAsync(testDb, connectionId, "delivery-vor-registrierung",
            new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero), ct);
        await SeedDeliveryAsync(testDb, connectionId, "delivery-nach-registrierung",
            new DateTimeOffset(2026, 12, 21, 11, 0, 0, TimeSpan.Zero), ct);

        var sut = new GitHubWebhookBackfillService(
            testDb.Context, transformer, store, watermarks,
            NullLogger<GitHubWebhookBackfillService>.Instance);

        var result = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.SmartOrchestration, ct);

        result.WatermarkApplied.Should().BeTrue();
        result.Scanned.Should().Be(1, "nur der Beleg nach der Erstregistrierung liegt im Horizont");
        result.Created.Should().Be(1);
        var orders = await testDb.Context.ScmWorkOrders.AsNoTracking().ToListAsync(ct);
        orders.Should().ContainSingle();
        orders[0].ConsumerKind.Should().Be(ScmWorkOrderConsumerKind.SmartOrchestration);
        orders[0].SourceDeliveryKey.Should().Be("backfill/delivery-nach-registrierung");

        // Wiederholungslauf ohne neue Belege: Der persistierte Scan-Fortschritt
        // (rowid-Hochwassermarke) verhindert das erneute Lesen des Bestands — ohne
        // ihn würde das 15-Minuten-Intervall den kompletten Bestand erneut scannen.
        var second = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        second.Scanned.Should().Be(0, "der Scan-Cursor überstreicht bereits gelesene Belege dauerhaft");
        second.Created.Should().Be(0);
        (await testDb.Context.ScmWorkOrders.CountAsync(ct)).Should().Be(1);

        // Erneut zugestellter Beleg (neue rowid) desselben Ereignisses: Er wird gelesen,
        // aber die consumer-spezifische Dedupe erkennt den fachlich vorhandenen Auftrag.
        await SeedDeliveryAsync(testDb, connectionId, "delivery-nach-registrierung-redelivery",
            new DateTimeOffset(2026, 12, 21, 11, 30, 0, TimeSpan.Zero), ct);
        var third = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        third.Scanned.Should().Be(1);
        third.Created.Should().Be(0);
        third.AlreadyPresent.Should().Be(1, "die Dedupe macht die Nachrüstung idempotent");
        (await testDb.Context.ScmWorkOrders.CountAsync(ct)).Should().Be(1);
    }

    /// <summary>W4: Der Scan-Fortschritt ist je Consumer-Art getrennt — die Nachrüstung
    /// einer zweiten Art liest denselben Belegbestand einmal für sich, ohne die erste
    /// Art zu beeinflussen; neue Belege werden in den Folgeläufen beider Arten erfasst.</summary>
    [Fact]
    public async Task BackfillScanCursorIsPerConsumerKind()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, time, ct);
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);
        await watermarks.EnsureDeploymentWatermarkAsync(ct);
        var tokens = new RelayTokenService(testDb.Context, time, watermarks);
        await tokens.CreateAsync("classic", ScmWorkOrderConsumerKind.Classic, ct);
        await tokens.CreateAsync("smart", ScmWorkOrderConsumerKind.SmartOrchestration, ct);

        await SeedDeliveryAsync(testDb, connectionId, "delivery-geteilt",
            time.GetUtcNow().AddMinutes(1), ct);

        var sut = new GitHubWebhookBackfillService(
            testDb.Context, transformer, store, watermarks,
            NullLogger<GitHubWebhookBackfillService>.Instance);

        var classicRun = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.Classic, ct);
        classicRun.Scanned.Should().Be(1);
        // Der Fortschritt der Classic-Art darf den Scan der Smart-Art nicht überstreichen.
        var smartRun = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        smartRun.Scanned.Should().Be(1, "jede Consumer-Art hat ihren eigenen Scan-Cursor");
        (await testDb.Context.ScmWorkOrders.CountAsync(ct)).Should().Be(2);

        // Folgelauf beider Arten ohne neue Belege: nichts mehr zu lesen.
        (await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.Classic, ct)).Scanned.Should().Be(0);
        (await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.SmartOrchestration, ct)).Scanned.Should().Be(0);

        // Ein neu eingegangener Beleg wird von beiden Arten im nächsten Lauf erfasst.
        await SeedDeliveryAsync(testDb, connectionId, "delivery-neu",
            time.GetUtcNow().AddMinutes(5), ct);
        (await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.Classic, ct)).Scanned.Should().Be(1);
    }

    /// <summary>W4: Nicht rekonstruierbare Belege (payload-geleert) werden genau einmal
    /// gezählt — der Scan-Fortschritt verhindert die wiederholte Warnung im Intervall.</summary>
    [Fact]
    public async Task BackfillCountsUnreconstructableDeliveriesOnlyOnce()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, time, ct);
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);
        await watermarks.EnsureDeploymentWatermarkAsync(ct);
        var tokens = new RelayTokenService(testDb.Context, time, watermarks);
        await tokens.CreateAsync("classic", ScmWorkOrderConsumerKind.Classic, ct);

        await SeedDeliveryAsync(testDb, connectionId, "delivery-geleert-einmalig",
            time.GetUtcNow().AddMinutes(1), ct, payload: []);

        var sut = new GitHubWebhookBackfillService(
            testDb.Context, transformer, store, watermarks,
            NullLogger<GitHubWebhookBackfillService>.Instance);

        var first = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.Classic, ct);
        first.NotReconstructable.Should().Be(1);

        var second = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.Classic, ct);
        second.Scanned.Should().Be(0);
        second.NotReconstructable.Should().Be(0, "einmal gezählte defekte Belege warnen nicht erneut");
    }

    /// <summary>AK1: Ohne Bereitstellungs-Watermark wird gar nicht nachgerüstet —
    /// der Dienst verweigert den Scan lieber, als unbegrenzt in die Vergangenheit zu laufen.</summary>
    [Fact]
    public async Task BackfillWithoutDeploymentWatermarkIsNoOp()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, time, ct);
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);
        await SeedDeliveryAsync(testDb, connectionId, "delivery-x",
            new DateTimeOffset(2026, 12, 21, 11, 0, 0, TimeSpan.Zero), ct);

        var sut = new GitHubWebhookBackfillService(
            testDb.Context, transformer, store, watermarks,
            NullLogger<GitHubWebhookBackfillService>.Instance);
        var result = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.SmartOrchestration, ct);

        result.WatermarkApplied.Should().BeFalse();
        result.Created.Should().Be(0);
        (await testDb.Context.ScmWorkOrders.CountAsync(ct)).Should().Be(0);
    }

    /// <summary>Payload-geleerte Belege im Horizont (Retention hat den Rumpf entfernt) werden
    /// gezählt statt lautlos übergangen; nicht unterstützte Ereignistypen erzeugen keinen Auftrag.</summary>
    [Fact]
    public async Task BackfillCountsEmptiedAndUnsupportedDeliveries()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, time, ct);
        var store = new ScmWorkOrderStore(testDb.Context, time);
        var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);
        await watermarks.EnsureDeploymentWatermarkAsync(ct);
        var tokens = new RelayTokenService(testDb.Context, time, watermarks);
        await tokens.CreateAsync("classic", ScmWorkOrderConsumerKind.Classic, ct);

        // Geleerter Beleg (Payload durch Retention entfernt).
        await SeedDeliveryAsync(testDb, connectionId, "delivery-geleert",
            time.GetUtcNow().AddMinutes(1), ct, payload: []);
        // Nicht unterstützter Ereignistyp.
        testDb.Context.GitHubWebhookDeliveries.Add(new GitHubWebhookDelivery
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            DeliveryId = "delivery-unbekannt",
            EventType = "watch",
            RawPayload = Encoding.UTF8.GetBytes("{}"),
            PayloadSha256 = "x",
            ReceivedUtc = time.GetUtcNow().AddMinutes(2),
        });
        await testDb.Context.SaveChangesAsync(ct);

        var sut = new GitHubWebhookBackfillService(
            testDb.Context, transformer, store, watermarks,
            NullLogger<GitHubWebhookBackfillService>.Instance);
        var result = await sut.BackfillConsumerKindAsync(ScmWorkOrderConsumerKind.Classic, ct);

        result.Scanned.Should().Be(2);
        result.NotReconstructable.Should().Be(1);
        result.Unsupported.Should().Be(1);
        result.Created.Should().Be(0);
    }

    /// <summary>Generationslogik der Watermark: Solange aktive Tokens einer Art existieren,
    /// bleibt die Erstregistrierung stabil (weitere Tokens setzen sie nicht fort). Beginnt
    /// nach vollständigem Widerruf eine neue Generation, springt die Watermark auf den
    /// Neubeginn — Ereignisse der tokenlosen Zwischenzeit werden nicht nachgerüstet.</summary>
    [Fact]
    public async Task WatermarkFollowsGenerationsNotIndividualTokens()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);
        var tokens = new RelayTokenService(testDb.Context, time, watermarks);

        var first = await tokens.CreateAsync("smart-1", ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        var firstRegistered = time.GetUtcNow();

        // Zweites Token in derselben Generation: Watermark bleibt stabil.
        time.Advance(TimeSpan.FromHours(2));
        await tokens.CreateAsync("smart-2", ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        var watermark = await testDb.Context.ScmConsumerKindWatermarks.AsNoTracking().SingleAsync(ct);
        watermark.FirstRegisteredUtc.Should().Be(firstRegistered);

        // Widerruf nur eines Tokens: Generation besteht fort.
        await tokens.RevokeAsync(first.Token.Id, ct);
        time.Advance(TimeSpan.FromHours(1));
        await tokens.CreateAsync("smart-3", ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        watermark = await testDb.Context.ScmConsumerKindWatermarks.AsNoTracking().SingleAsync(ct);
        watermark.FirstRegisteredUtc.Should().Be(firstRegistered);

        // Vollständiger Widerruf aller Tokens, dann Neubeginn: neue Generation, neue Watermark.
        foreach (var token in await tokens.ListAsync(ct))
            await tokens.RevokeAsync(token.Id, ct);
        time.Advance(TimeSpan.FromDays(1));
        var restartUtc = time.GetUtcNow();
        await tokens.CreateAsync("smart-4", ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        watermark = await testDb.Context.ScmConsumerKindWatermarks.AsNoTracking().SingleAsync(ct);
        watermark.FirstRegisteredUtc.Should().Be(restartUtc);
    }

    /// <summary>Die Umhängung der Consumer-Art eines Tokens beginnt die Generation der Zielart,
    /// wenn dort zuvor kein aktives Token existierte — die Watermark der Zielart startet am
    /// Umhängezeitpunkt, niemals historisch.</summary>
    [Fact]
    public async Task ConsumerKindChangeStartsTargetGeneration()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);
        var tokens = new RelayTokenService(testDb.Context, time, watermarks);

        var created = await tokens.CreateAsync("instanz", ScmWorkOrderConsumerKind.Classic, ct);
        (await testDb.Context.ScmConsumerKindWatermarks.CountAsync(
            w => w.ConsumerKind == nameof(ScmWorkOrderConsumerKind.SmartOrchestration), ct)).Should().Be(0);

        time.Advance(TimeSpan.FromHours(3));
        var changeUtc = time.GetUtcNow();
        (await tokens.ChangeConsumerKindAsync(created.Token.Id, ScmWorkOrderConsumerKind.SmartOrchestration, ct))
            .Should().BeTrue();

        (await tokens.FindAsync(created.Token.Id, ct))!.ConsumerKind
            .Should().Be(ScmWorkOrderConsumerKind.SmartOrchestration);
        var smartWatermark = await testDb.Context.ScmConsumerKindWatermarks
            .AsNoTracking()
            .SingleAsync(w => w.ConsumerKind == nameof(ScmWorkOrderConsumerKind.SmartOrchestration), ct);
        smartWatermark.FirstRegisteredUtc.Should().Be(changeUtc);

        // Widerrufene und unbekannte Tokens sind nicht änderbar.
        await tokens.RevokeAsync(created.Token.Id, ct);
        (await tokens.ChangeConsumerKindAsync(created.Token.Id, ScmWorkOrderConsumerKind.Classic, ct)).Should().BeFalse();
        (await tokens.ChangeConsumerKindAsync(999_999, ScmWorkOrderConsumerKind.Classic, ct)).Should().BeFalse();
    }

    /// <summary>Der effektive Horizont ist das Maximum aus Bereitstellungs- und
    /// Erstregistrierungs-Watermark; fehlt die Art-Zeile (Bestands-Token vor der Migration),
    /// gilt allein der Bereitstellungs-Watermark.</summary>
    [Fact]
    public async Task EffectiveWatermarkIsMaxOfDeploymentAndFirstRegistration()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);

        (await watermarks.GetEffectiveWatermarkAsync(ScmWorkOrderConsumerKind.Classic, ct)).Should().BeNull();

        var deploymentUtc = time.GetUtcNow();
        await watermarks.EnsureDeploymentWatermarkAsync(ct);
        // Idempotenz: ein zweiter Start überschreibt den Zeitpunkt niemals.
        time.Advance(TimeSpan.FromDays(2));
        await watermarks.EnsureDeploymentWatermarkAsync(ct);
        (await watermarks.GetDeploymentWatermarkAsync(ct)).Should().Be(deploymentUtc);

        // Ohne Art-Zeile: allein der Bereitstellungs-Watermark.
        (await watermarks.GetEffectiveWatermarkAsync(ScmWorkOrderConsumerKind.Classic, ct))
            .Should().Be(deploymentUtc);

        // Erstregistrierung nach der Bereitstellung: sie gewinnt.
        time.Advance(TimeSpan.FromHours(5));
        var tokens = new RelayTokenService(testDb.Context, time, watermarks);
        await tokens.CreateAsync("classic", ScmWorkOrderConsumerKind.Classic, ct);
        (await watermarks.GetEffectiveWatermarkAsync(ScmWorkOrderConsumerKind.Classic, ct))
            .Should().Be(time.GetUtcNow());
    }

    private static async Task<(Guid ConnectionId, GitHubWebhookEventTransformer Transformer)> CreateTransformerAsync(
        StatusServerTestDb testDb,
        MutableTimeProvider time,
        CancellationToken cancellationToken)
    {
        var connection = new GitHubAppConnection
        {
            Id = Guid.NewGuid(),
            Name = "Backfill-Test-App",
            AppId = 9902,
            CreatedUtc = Now,
            UpdatedUtc = Now,
        };
        testDb.Context.GitHubAppConnections.Add(connection);
        await testDb.Context.SaveChangesAsync(cancellationToken);
        var store = new GitHubAppInstallationStore(testDb.Context, time);
        await store.UpsertInstallationAsync(connection.Id, 424242, "owner", "Organization", cancellationToken);
        await store.AddRepositoriesAsync(
            connection.Id,
            424242,
            [new GitHubInstallationRepositoryInfo(777001, "owner/repo")],
            cancellationToken);
        return (connection.Id, new GitHubWebhookEventTransformer(store, time));
    }

    private static async Task SeedDeliveryAsync(
        StatusServerTestDb testDb,
        Guid connectionId,
        string deliveryId,
        DateTimeOffset receivedUtc,
        CancellationToken cancellationToken,
        byte[]? payload = null)
    {
        testDb.Context.GitHubWebhookDeliveries.Add(new GitHubWebhookDelivery
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            DeliveryId = deliveryId,
            EventType = "issues",
            RawPayload = payload ?? Encoding.UTF8.GetBytes(IssueOpenedPayload()),
            PayloadSha256 = "seed",
            ReceivedUtc = receivedUtc,
        });
        await testDb.Context.SaveChangesAsync(cancellationToken);
    }

    private static string IssueOpenedPayload() => """
        {
          "action": "opened",
          "issue": {
            "id": 991,
            "node_id": "I_kwDOTestIssue",
            "number": 17,
            "title": "Issue",
            "body": "Bitte umsetzen.",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/issues/17",
            "user": { "id": 55, "node_id": "U_kwDOAuthor", "login": "author" }
          },
          "repository": {
            "id": 777001,
            "node_id": "R_kwDOTestRepo",
            "name": "repo",
            "full_name": "owner/repo",
            "owner": { "id": 44, "node_id": "O_kwDOOwner", "login": "owner" }
          },
          "installation": { "id": 424242 }
        }
        """;
}
