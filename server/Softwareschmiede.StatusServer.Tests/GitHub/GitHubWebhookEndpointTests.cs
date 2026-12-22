using System.Net;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>HTTP-Integrationstests des öffentlichen GitHub-Webhook-Endpunkts.</summary>
public sealed class GitHubWebhookEndpointTests
{
    private const long TestInstallationId = 424242;
    private const long TestRepositoryId = 777001;

    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("""
        {
          "action": "opened",
          "issue": {
            "id": 991,
            "node_id": "I_kwDOTestIssue",
            "number": 17,
            "title": "Unicode äöü ✓",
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
        """);

    /// <summary>Eine korrekt signierte Zustellung wird ohne Cookie- oder Relay-Token-Anmeldung
    /// mit 202 angenommen und genau einmal dauerhaft gespeichert; eine erneute Zustellung
    /// derselben Delivery-Kennung wird quittiert, aber nicht erneut gespeichert.</summary>
    [Fact]
    public async Task Webhook_ValidSignatureAcceptedAndDuplicateDeduplicated()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "webhook-secret-alpha";
        var connection = await CreateConnectionAsync(factory, 1001, secret, ct);
        var deliveryId = Guid.NewGuid().ToString("D");

        using var firstResponse = await client.SendAsync(
            CreateRequest(connection.Id, Payload, secret, deliveryId), ct);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var firstBody = await firstResponse.Content.ReadAsStringAsync(ct);
        firstBody.Should().Contain("accepted");

        using var duplicateResponse = await client.SendAsync(
            CreateRequest(connection.Id, Payload, secret, deliveryId), ct);
        duplicateResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var duplicateBody = await duplicateResponse.Content.ReadAsStringAsync(ct);
        duplicateBody.Should().Contain("duplicate");

        var deliveries = await ReadDeliveriesAsync(factory, ct);
        deliveries.Should().HaveCount(1);
        var stored = deliveries[0];
        stored.ConnectionId.Should().Be(connection.Id);
        stored.DeliveryId.Should().Be(deliveryId);
        stored.EventType.Should().Be("issues");
        stored.RawPayload.Should().Equal(Payload);
        stored.PayloadSha256.Should().Be(Convert.ToHexString(SHA256.HashData(Payload)).ToLowerInvariant());
        stored.ReceivedUtc.Should().BeAfter(DateTimeOffset.MinValue);
    }

    /// <summary>Fehlende, malformed und falsche Signaturen werden mit 401 verworfen
    /// und erzeugen keinerlei persistenten Zustellbeleg; unbekannte Anbindungen liefern 404.</summary>
    [Fact]
    public async Task Webhook_InvalidOrMissingSignatureIsDiscardedWithoutEffect()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "webhook-secret-alpha";
        var connection = await CreateConnectionAsync(factory, 1002, secret, ct);

        using var missingSignature = CreateRequest(connection.Id, Payload, secret, Guid.NewGuid().ToString("D"));
        missingSignature.Headers.Remove("X-Hub-Signature-256");
        using var missingResponse = await client.SendAsync(missingSignature, ct);
        missingResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var malformedSignature = CreateRequest(connection.Id, Payload, secret, Guid.NewGuid().ToString("D"));
        malformedSignature.Headers.Remove("X-Hub-Signature-256");
        malformedSignature.Headers.Add("X-Hub-Signature-256", "sha256=nicht-hex");
        using var malformedResponse = await client.SendAsync(malformedSignature, ct);
        malformedResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var wrongSignatureResponse = await client.SendAsync(
            CreateRequest(connection.Id, Payload, "anderes-secret", Guid.NewGuid().ToString("D")), ct);
        wrongSignatureResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var unknownConnectionResponse = await client.SendAsync(
            CreateRequest(Guid.NewGuid(), Payload, secret, Guid.NewGuid().ToString("D")), ct);
        unknownConnectionResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await ReadDeliveriesAsync(factory, ct)).Should().BeEmpty();

        // T7 (AK5): Die drei 401-Ablehnungen dieser Anbindung werden persistent gezählt
        // (GitHub wiederholt abgelehnte Zustellungen nicht — der Zähler macht den
        // endgültigen Verlust ohne Log-Lektüre sichtbar); die 404 der unbekannten
        // Anbindung zählt nicht mit.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        var persisted = await db.GitHubAppConnections.SingleAsync(c => c.Id == connection.Id, ct);
        persisted.RejectedWebhookDeliveryCount.Should().Be(3);
        persisted.LastRejectedWebhookUtc.Should().NotBeNull();
    }

    /// <summary>T7 (AK5): Die Fehlersicht <c>/admin/events/errors</c> zeigt die gezählten
    /// Webhook-Ablehnungen der Anbindung und endgültig fehlgeschlagene Aufträge —
    /// dauerhafte Fehlerzustände sind ohne Log-Lektüre auffindbar.</summary>
    [Fact]
    public async Task EventErrorStatesPageSurfacesRejectionsAndFailedOrders()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "webhook-secret-errors";
        var connection = await CreateConnectionAsync(factory, 1003, secret, ct);

        // Eine abgelehnte Zustellung erzeugen.
        using var client = factory.CreateClient();
        using var rejected = await client.SendAsync(
            CreateRequest(connection.Id, Payload, "falsches-secret", Guid.NewGuid().ToString("D")), ct);
        rejected.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Einen endgültig fehlgeschlagenen Auftrag seeden.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();
            var store = new ScmWorkOrderStore(db, timeProvider);
            var input = ScmWorkOrderTestData.CreateInput("fehlschlagender Auftrag", identitySeed: "errors-page");
            (await store.TryAddPendingIfAbsentAsync(input, ct)).Should().BeTrue();
            var order = await db.ScmWorkOrders.SingleAsync(o => o.ReferenceNumber == 7, ct);
            order.Status = ScmWorkOrderStatus.Failed;
            order.FailedUtc = timeProvider.GetUtcNow();
            order.AttemptCount = ScmWorkOrderStore.MaxAttempts;
            order.LastError = "dauerhafter Konflikt bei der Verarbeitung";
            await db.SaveChangesAsync(ct);
        }

        // Die Seite ist admin-geschützt: ohne Anmeldung Redirect auf den Login.
        using var anonymous = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        using var anonymousResponse = await anonymous.GetAsync("/admin/events/errors", ct);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Redirect);

        // Als Admin: Zähler der Anbindung und der fehlgeschlagene Auftrag sind sichtbar.
        using var admin = AuthTestClient.Create(factory);
        (await admin.RegisterFirstUserAsync("admin", "Geheim-123", ct)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        var html = await admin.Http.GetStringAsync("/admin/events/errors", ct);
        html.Should().Contain("Ereignis-Fehlerzust");
        html.Should().Contain("Webhook-Zustellungen");
        html.Should().Contain("Test-App 1003");
        html.Should().Contain("fehlgeschlagene");
        (html.Contains("owner/repo") || html.Contains("dauerhafter Konflikt")).Should().BeTrue("der fehlgeschlagene Auftrag muss in der Fehlersicht auftauchen");
    }

    /// <summary>Bei zwei Anbindungen mit unterschiedlichen Secrets wird an jedem Endpunkt
    /// ausschließlich das Secret dieser Anbindung akzeptiert.</summary>
    [Fact]
    public async Task Webhook_UsesCorrectSecretForEachConfiguredAppConnection()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string firstSecret = "secret-erste-app";
        const string secondSecret = "secret-zweite-app";
        var first = await CreateConnectionAsync(factory, 2001, firstSecret, ct);
        var second = await CreateConnectionAsync(factory, 2002, secondSecret, ct);

        using var wrongOnFirst = await client.SendAsync(
            CreateRequest(first.Id, Payload, secondSecret, Guid.NewGuid().ToString("D")), ct);
        wrongOnFirst.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var wrongOnSecond = await client.SendAsync(
            CreateRequest(second.Id, Payload, firstSecret, Guid.NewGuid().ToString("D")), ct);
        wrongOnSecond.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var firstDelivery = Guid.NewGuid().ToString("D");
        var secondDelivery = Guid.NewGuid().ToString("D");
        using var correctOnFirst = await client.SendAsync(
            CreateRequest(first.Id, Payload, firstSecret, firstDelivery), ct);
        correctOnFirst.StatusCode.Should().Be(HttpStatusCode.Accepted);
        using var correctOnSecond = await client.SendAsync(
            CreateRequest(second.Id, Payload, secondSecret, secondDelivery), ct);
        correctOnSecond.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var deliveries = await ReadDeliveriesAsync(factory, ct);
        deliveries.Should().HaveCount(2);
        deliveries.Single(d => d.DeliveryId == firstDelivery).ConnectionId.Should().Be(first.Id);
        deliveries.Single(d => d.DeliveryId == secondDelivery).ConnectionId.Should().Be(second.Id);

        // Dieselbe Repository-/Inhaltsidentität wird wegen der installationsbezogenen
        // Auftragsidentität nicht app- bzw. instanzübergreifend zusammengefasst.
        var orders = await ReadWorkOrdersAsync(factory, ct);
        orders.Should().HaveCount(2);
        orders.Select(o => o.ProviderInstallationKey).Distinct().Should().HaveCount(2);
        orders.Select(o => o.EventKey).Distinct().Should().HaveCount(1);
    }

    /// <summary>Fehlende GitHub-Pflichtheader werden ohne Speicherung mit 400 abgelehnt;
    /// derselbe öffentliche Endpunkt ist im Reverse-Proxy-Betrieb unter einer PathBase erreichbar.</summary>
    [Fact]
    public async Task Webhook_RequiresGitHubHeadersAndWorksBelowPathBase()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "pathbase-secret";
        var connection = await CreateConnectionAsync(factory, 3001, secret, ct);

        using var missingDelivery = CreateRequest(connection.Id, Payload, secret, Guid.NewGuid().ToString("D"));
        missingDelivery.Headers.Remove("X-GitHub-Delivery");
        using var missingDeliveryResponse = await client.SendAsync(missingDelivery, ct);
        missingDeliveryResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var missingEvent = CreateRequest(connection.Id, Payload, secret, Guid.NewGuid().ToString("D"));
        missingEvent.Headers.Remove("X-GitHub-Event");
        using var missingEventResponse = await client.SendAsync(missingEvent, ct);
        missingEventResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadDeliveriesAsync(factory, ct)).Should().BeEmpty();

        await using var pathBaseFactory = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("PathBase", "/softwareschmiede"));
        using var pathBaseClient = pathBaseFactory.CreateClient();
        using var pathBaseResponse = await pathBaseClient.SendAsync(
            CreateRequest(connection.Id, Payload, secret, Guid.NewGuid().ToString("D"), "/softwareschmiede"), ct);
        pathBaseResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ReadDeliveriesAsync(factory, ct)).Should().HaveCount(1);
    }

    /// <summary>Ein Fehler vor bzw. bei der dauerhaften Speicherung wird mit 5xx beantwortet,
    /// damit GitHub die Zustellung erneut versucht; es entsteht kein Annahmebeleg.</summary>
    [Fact]
    public async Task Webhook_StorageFailureReturnsServerErrorForRedelivery()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "storage-failure-secret";
        var connection = await CreateConnectionAsync(factory, 4001, secret, ct);

        await using var failingFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IGitHubWebhookIngestionService>();
                services.AddScoped<IGitHubWebhookIngestionService, FailingWebhookIngestionService>();
            }));
        using var client = failingFactory.CreateClient();
        using var response = await client.SendAsync(
            CreateRequest(connection.Id, Payload, secret, Guid.NewGuid().ToString("D")), ct);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await ReadDeliveriesAsync(factory, ct)).Should().BeEmpty();
    }

    /// <summary>Angenommene Zustellbelege überstehen einen Server-Neustart und bleiben
    /// damit als durable Eingangsgrundlage für den späteren Transformationsschritt erhalten.</summary>
    [Fact]
    public async Task Webhook_AcceptedDeliveriesSurviveServerRestart()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"github-webhook-tests-{Guid.NewGuid():N}");
        var databasePath = Path.Combine(rootDirectory, "statusserver.db");
        var secretsDirectory = Path.Combine(rootDirectory, "secrets");
        var ct = TestContext.Current.CancellationToken;
        var deliveryId = Guid.NewGuid().ToString("D");

        try
        {
            await using (var firstFactory = new StatusWebApplicationFactory
            {
                DatabasePathOverride = databasePath,
                SecretsDirectoryOverride = secretsDirectory,
            })
            {
                using var client = firstFactory.CreateClient();
                var connection = await CreateConnectionAsync(firstFactory, 5001, "restart-secret", ct);
                using var response = await client.SendAsync(
                    CreateRequest(connection.Id, Payload, "restart-secret", deliveryId), ct);
                response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            }

            await using var secondFactory = new StatusWebApplicationFactory
            {
                DatabasePathOverride = databasePath,
                SecretsDirectoryOverride = secretsDirectory,
            };
            var deliveries = await ReadDeliveriesAsync(secondFactory, ct);
            deliveries.Should().HaveCount(1);
            deliveries[0].DeliveryId.Should().Be(deliveryId);
            deliveries[0].RawPayload.Should().Equal(Payload);
            var orders = await ReadWorkOrdersAsync(secondFactory, ct);
            orders.Should().HaveCount(1);
            orders[0].EventType.Should().Be("issues.opened");
            orders[0].Status.Should().Be(ScmWorkOrderStatus.Pending);
            orders[0].EventKey.Should().NotBeNullOrWhiteSpace();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(rootDirectory))
                Directory.Delete(rootDirectory, recursive: true);
        }
    }

    /// <summary>M2: Die 401-Ablehnungszählung erfasst ausschließlich Zustellungen mit
    /// GitHub-Delivery-Format (GUID). Präparierter Internet-Traffic mit beliebiger
    /// Kennung erzeugt zwar weiterhin die Antwort 401, aber keinen Zählerstand — der
    /// Dauerfehler-Alarm bedeutet damit echte verlorene GitHub-Zustellungen und nicht
    /// Hintergrundrauschen des öffentlichen Endpunkts.</summary>
    [Fact]
    public async Task Webhook_RejectionCounterIgnoresNonGitHubDeliveryFormats()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "webhook-secret-formats";
        var connection = await CreateConnectionAsync(factory, 6001, secret, ct);

        // Scanner-Traffic mit nicht formatierter Kennung: 401, aber keine Zählung.
        using var scannerResponse = await client.SendAsync(
            CreateRequest(connection.Id, Payload, "falsches-secret", "definitely-not-a-guid"), ct);
        scannerResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Echte GitHub-formatige Zustellung mit falschem Secret: 401 und Zählung.
        using var githubResponse = await client.SendAsync(
            CreateRequest(connection.Id, Payload, "falsches-secret", Guid.NewGuid().ToString("D")), ct);
        githubResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        var persisted = await db.GitHubAppConnections.SingleAsync(c => c.Id == connection.Id, ct);
        persisted.RejectedWebhookDeliveryCount.Should().Be(1,
            "nur die GitHub-formatige Zustellung zählt als endgültig verlorenes Ereignis");
        persisted.LastRejectedWebhookUtc.Should().NotBeNull();
    }

    /// <summary>W5: Handlungspfad der Fehlersicht — ein endgültig fehlgeschlagener
    /// Auftrag kann als Admin erneut freigegeben (Requeue) oder über die
    /// Bestätigungsseite quittiert (Dismiss) werden; beide Wege sind PRG-verlinkt
    /// und wirken atomar auf den Endstatus.</summary>
    [Fact]
    public async Task EventErrorStatesRequeueAndDismissFlows()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;

        // Zwei endgültig fehlgeschlagene Aufträge seeden.
        Guid requeueId;
        Guid dismissId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();
            var store = new ScmWorkOrderStore(db, timeProvider);
            foreach (var seed in new[] { "requeue-order", "dismiss-order" })
            {
                var input = ScmWorkOrderTestData.CreateInput($"Auftrag {seed}", identitySeed: seed);
                (await store.TryAddPendingIfAbsentAsync(input, ct)).Should().BeTrue();
            }

            var orders = await db.ScmWorkOrders.ToListAsync(ct);
            orders.Should().HaveCount(2);
            foreach (var order in orders)
            {
                order.Status = ScmWorkOrderStatus.Failed;
                order.FailedUtc = timeProvider.GetUtcNow();
                order.AttemptCount = ScmWorkOrderStore.MaxAttempts;
                order.LastError = "dauerhafter Konflikt";
            }

            await db.SaveChangesAsync(ct);
            requeueId = orders[0].Id;
            dismissId = orders[1].Id;
        }

        using var admin = AuthTestClient.Create(factory);
        (await admin.RegisterFirstUserAsync("admin", "Geheim-123", ct)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        // Die Fehlersicht bietet beide Handlungen direkt an.
        var html = await admin.RefreshAntiforgeryAsync("/admin/events/errors", ct);
        html.Should().Contain("Erneut freigeben");
        html.Should().Contain("Quittieren");
        html.Should().Contain($"/admin/events/errors/{requeueId}/requeue");
        html.Should().Contain($"/admin/events/errors/{dismissId}/dismiss");
        // Ehrliche Einleitung: keine falsche „bis die Ursache behoben ist"-Semantik mehr.
        html.Should().Contain("niemals automatisch erneut verarbeitet");

        // Requeue: Inline-POST → Redirect auf die Fehlersicht mit Erfolgsschlüssel.
        var requeue = await admin.PostFormAsync($"/admin/events/errors/{requeueId}/requeue", cancellationToken: ct);
        requeue.StatusCode.Should().Be(HttpStatusCode.Redirect);
        requeue.Headers.Location!.OriginalString.Should().Be("/admin/events/errors?msg=work-order-requeued");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            var order = await db.ScmWorkOrders.SingleAsync(o => o.Id == requeueId, ct);
            order.Status.Should().Be(ScmWorkOrderStatus.Pending);
            order.AttemptCount.Should().Be(0);
        }

        // Erneuter Requeue desselben Auftrags: nicht mehr Failed → Fehlerschlüssel.
        var requeueAgain = await admin.PostFormAsync($"/admin/events/errors/{requeueId}/requeue", cancellationToken: ct);
        requeueAgain.Headers.Location!.OriginalString.Should().Be("/admin/events/errors?err=work-order-not-failed");

        // Dismiss: GET-Bestätigungsseite → POST ohne Checkbox rendert mit Fehler,
        // POST mit Checkbox löscht den Auftrag.
        var confirmHtml = await admin.Http.GetStringAsync($"/admin/events/errors/{dismissId}/dismiss", ct);
        confirmHtml.Should().Contain("Auftrag quittieren");
        confirmHtml.Should().Contain("name=\"confirmDismiss\"");
        admin.ExtractAntiforgery(confirmHtml, "Quittierungs-Bestätigungsseite");

        var unconfirmed = await admin.PostFormAsync($"/admin/events/errors/{dismissId}/dismiss", cancellationToken: ct);
        var unconfirmedHtml = await unconfirmed.Content.ReadAsStringAsync(ct);
        unconfirmedHtml.Should().Contain("msg err");
        unconfirmedHtml.Should().Contain("markieren Sie dazu");

        var dismissed = await admin.PostFormAsync($"/admin/events/errors/{dismissId}/dismiss",
            [new KeyValuePair<string, string>("confirmDismiss", "true")], cancellationToken: ct);
        dismissed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        dismissed.Headers.Location!.OriginalString.Should().Be("/admin/events/errors?msg=work-order-dismissed");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            (await db.ScmWorkOrders.AnyAsync(o => o.Id == dismissId, ct)).Should().BeFalse(
                "der quittierte Auftrag ist entfernt");
        }

        // Die Abschlussmeldungen werden auf der Fehlersicht als feste Schlüssel aufgelöst.
        var finalPage = await admin.FollowRedirectAsync(dismissed, ct);
        finalPage.Should().Contain("quittiert");
    }

    private static async Task<GitHubAppConnectionSummary> CreateConnectionAsync(
        StatusWebApplicationFactory factory,
        long appId,
        string webhookSecret,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<GitHubAppConnectionService>();
        var summary = await service.CreateAsync(
            new GitHubAppConnectionInput(
                $"Test-App {appId}",
                appId,
                TestRsaKey.CreatePrivateKeyPem(),
                webhookSecret),
            cancellationToken);
        var installationStore = scope.ServiceProvider.GetRequiredService<GitHubAppInstallationStore>();
        await installationStore.UpsertInstallationAsync(summary.Id, TestInstallationId, "owner", "Organization", cancellationToken);
        await installationStore.AddRepositoriesAsync(
            summary.Id,
            TestInstallationId,
            [new GitHubInstallationRepositoryInfo(TestRepositoryId, "owner/repo")],
            cancellationToken);
        return summary;
    }

    private static async Task<List<GitHubWebhookDelivery>> ReadDeliveriesAsync(
        WebApplicationFactory<Program> factory,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        return await db.GitHubWebhookDeliveries
            .AsNoTracking()
            .OrderBy(d => d.ReceivedUtc)
            .ToListAsync(cancellationToken);
    }

    private static async Task<List<ScmWorkOrder>> ReadWorkOrdersAsync(
        WebApplicationFactory<Program> factory,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        return await db.ScmWorkOrders
            .AsNoTracking()
            .OrderBy(o => o.CreatedUtc)
            .ToListAsync(cancellationToken);
    }

    private static HttpRequestMessage CreateRequest(
        Guid connectionId,
        byte[] payload,
        string secret,
        string deliveryId,
        string pathPrefix = "")
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{pathPrefix}/api/github-apps/{connectionId}/webhook")
        {
            Content = new ByteArrayContent(payload),
        };
        request.Headers.Add("X-GitHub-Delivery", deliveryId);
        request.Headers.Add("X-GitHub-Event", "issues");
        request.Headers.Add("X-Hub-Signature-256", CreateSignature(secret, payload));
        return request;
    }

    private static string CreateSignature(string secret, byte[] payload)
        => "sha256=" + Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload)).ToLowerInvariant();

    private sealed class FailingWebhookIngestionService : IGitHubWebhookIngestionService
    {
        public Task<GitHubWebhookIngestionResult> StoreAsync(
            Guid connectionId,
            string deliveryId,
            string eventType,
            byte[] rawPayload,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Simulierter Speicherfehler");
    }
}
