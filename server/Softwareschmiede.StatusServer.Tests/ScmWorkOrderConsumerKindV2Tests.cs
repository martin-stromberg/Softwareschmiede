using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary>Tests der additiven Consumer-Art <see cref="ScmWorkOrderConsumerKind.SmartOrchestrationV2"/>
/// (Schritt 0c der Neuorientierung): Die neue eigenständige Orchestrierung ist eine vollständig
/// getrennte Consumer-Art — der Fanout erzeugt ihr Aufträge, sobald ein Token der Art existiert,
/// und die Pull-Schnittstelle behandelt sie fail-closed wie jede nicht-klassische Art.</summary>
public sealed class ScmWorkOrderConsumerKindV2Tests
{
    private const long TestInstallationId = 424242;
    private const long TestRepositoryId = 777001;

    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("""
        {
          "action": "opened",
          "issue": {
            "id": 992,
            "node_id": "I_kwDOTestIssueV2",
            "number": 21,
            "title": "V2-Fanout",
            "body": "Fanout-Nachweis.",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/issues/21",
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

    /// <summary>Sobald ein nicht-widerrufenes Token der Art SmartOrchestrationV2 existiert,
    /// erzeugt die Webhook-Ingestion je Ereignis eine eigene Auftragszeile dieser Art —
    /// der Fanout entsteht allein aus der Token-Registrierung, ohne jede weitere Umstellung.</summary>
    [Fact]
    public async Task Ingestion_WithV2TokenRegistered_CreatesV2WorkOrderInFanout()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var seeder = new StatusServerDbSeeder(factory);
        await seeder.SeedRelayTokenAsync($"v2-token-{Guid.NewGuid():N}", ScmWorkOrderConsumerKind.SmartOrchestrationV2);
        const string secret = "v2-webhook-secret";
        var connection = await CreateConnectionAsync(factory, 9001, secret, ct);

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(
            CreateRequest(connection.Id, Payload, secret, Guid.NewGuid().ToString("D")), ct);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        var orders = await db.ScmWorkOrders.AsNoTracking().ToListAsync(ct);
        orders.Should().ContainSingle(o => o.ConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestrationV2,
            "die Consumer-Art des registrierten Tokens bestimmt den Fanout — V2 erhält eigene Auftragszeilen");
        var v2Order = orders.Single(o => o.ConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestrationV2);
        v2Order.Status.Should().Be(ScmWorkOrderStatus.Pending);
        v2Order.DeduplicationKey.Should().StartWith("consumer/SmartOrchestrationV2/",
            "V2 ist eine nicht-klassische Art und erhält den consumer-spezifischen Deduplizierungsnamensraum");
        v2Order.EventStreamKey.Should().StartWith("SmartOrchestrationV2/");
    }

    /// <summary>Die Pull-Schnittstelle behandelt V2 fail-closed wie jede nicht-klassische Art:
    /// ohne oder mit abweichender Deklaration bleibt der V2-Strom unsichtbar; mit korrekter
    /// Deklaration SmartOrchestrationV2 erhält das V2-Token ausschließlich die V2-Aufträge.</summary>
    [Fact]
    public async Task PullEndpoint_V2TokenRequiresExplicitV2DeclarationAndSeesOnlyV2Orders()
    {
        await using var factory = new StatusWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        var v2Order = await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(
            factory, "v2-Auftrag", ct, ScmWorkOrderConsumerKind.SmartOrchestrationV2);
        await ScmWorkOrderEndpointTestHelpers.SeedOrderAsync(
            factory, "smart-v1-Auftrag", ct, ScmWorkOrderConsumerKind.SmartOrchestration);
        var created = await new StatusServerDbSeeder(factory)
            .SeedRelayTokenAsync($"v2-pull-{Guid.NewGuid():N}", ScmWorkOrderConsumerKind.SmartOrchestrationV2);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", created.Plaintext);

        using var undeclaredResponse = await client.GetAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2", ct);
        undeclaredResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "ohne explizite V2-Deklaration wird niemals ein V2-bestimmter Auftrag sichtbar");
        var undeclaredBody = await undeclaredResponse.Content.ReadAsStringAsync(ct);
        undeclaredBody.Should().Contain("SmartOrchestrationV2",
            "die Fehlermeldung nennt die erforderliche Deklaration der Token-Art");

        using var wrongKindResponse = await client.GetAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=SmartOrchestration", ct);
        wrongKindResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var declaredResponse = await client.GetAsync(
            $"{ScmWorkOrderEndpointTestHelpers.BaseRoute}/pending?eventContractVersion=2&consumerKind=SmartOrchestrationV2", ct);
        declaredResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await declaredResponse.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
        payload.Should().NotBeNull();
        payload!.Orders.Should().ContainSingle(o => o.OrderId == v2Order.Id);
        payload.Orders.Should().OnlyContain(o => o.ConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestrationV2);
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

    private static HttpRequestMessage CreateRequest(
        Guid connectionId,
        byte[] payload,
        string secret,
        string deliveryId)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/github-apps/{connectionId}/webhook")
        {
            Content = new ByteArrayContent(payload),
        };
        request.Headers.Add("X-GitHub-Delivery", deliveryId);
        request.Headers.Add("X-GitHub-Event", "issues");
        request.Headers.Add("X-Hub-Signature-256",
            "sha256=" + Convert.ToHexString(
                HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload)).ToLowerInvariant());
        return request;
    }
}
