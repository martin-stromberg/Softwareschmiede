using System.Net;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>HTTP-Integrationstests des reaktiven Primärwegs: eingehende
/// <c>installation</c>/<c>installation_repositories</c>-Webhooks aktualisieren die
/// persistente Zuordnung zeitnah über denselben signaturvalidierten Endpunkt.</summary>
public sealed class GitHubInstallationWebhookEndpointTests
{
    /// <summary>Ein vollständiger reaktiver Lebenslauf über HTTP: created legt die
    /// Zuordnung an, added/removed verändern sie, deleted entfernt sie — zeitnah beim
    /// jeweiligen Webhook-Eingang und getrennt pro Installation.</summary>
    [Fact]
    public async Task InstallationWebhooksUpdateMappingEndToEnd()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "installation-secret";
        var connection = await CreateConnectionAsync(factory, 7001, secret, ct);

        // 1. installation/created → Zuordnung entsteht.
        using var createdResponse = await client.SendAsync(
            CreateRequest(
                connection.Id,
                InstallationPayload("created", 123456),
                secret,
                "installation"),
            ct);
        createdResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var installations = await ReadInstallationsAsync(factory, ct);
        installations.Should().HaveCount(1);
        installations[0].InstallationId.Should().Be(123456);
        installations[0].AccountLogin.Should().Be("octo-org");
        installations[0].Repositories.Should().BeEquivalentTo(
            new[]
            {
                new GitHubInstallationRepositoryInfo(111, "octo-org/alpha"),
                new GitHubInstallationRepositoryInfo(222, "octo-org/beta"),
            });

        // 2. installation_repositories/added → Repository ergänzt.
        using var addedResponse = await client.SendAsync(
            CreateRequest(
                connection.Id,
                RepositoriesPayload("added", 123456),
                secret,
                "installation_repositories"),
            ct);
        addedResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ReadInstallationsAsync(factory, ct))[0].Repositories
            .Select(r => r.RepositoryId).Should().BeEquivalentTo(new[] { 111L, 222L, 333L });

        // 3. installation_repositories/removed → Repository entfernt.
        using var removedResponse = await client.SendAsync(
            CreateRequest(
                connection.Id,
                RepositoriesPayload("removed", 123456),
                secret,
                "installation_repositories"),
            ct);
        removedResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ReadInstallationsAsync(factory, ct))[0].Repositories
            .Select(r => r.RepositoryId).Should().BeEquivalentTo(new[] { 222L, 333L });

        // 4. installation/deleted → Installation samt Zuordnung entfernt.
        using var deletedResponse = await client.SendAsync(
            CreateRequest(
                connection.Id,
                InstallationPayload("deleted", 123456),
                secret,
                "installation"),
            ct);
        deletedResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ReadInstallationsAsync(factory, ct)).Should().BeEmpty();
    }

    /// <summary>Die Zuordnung ist nach den Webhooks über den Abfragepfad des Speichers
    /// für nachgelagerte Verarbeitungsschritte abrufbar — auch nach einem Server-Neustart.</summary>
    [Fact]
    public async Task MappingIsQueryableForDownstreamProcessingAndSurvivesRestart()
    {
        var rootDirectory = Path.Combine(Path.GetTempPath(), $"github-installation-tests-{Guid.NewGuid():N}");
        var databasePath = Path.Combine(rootDirectory, "statusserver.db");
        var secretsDirectory = Path.Combine(rootDirectory, "secrets");
        var ct = TestContext.Current.CancellationToken;

        try
        {
            Guid connectionId;
            await using (var firstFactory = new StatusWebApplicationFactory
            {
                DatabasePathOverride = databasePath,
                SecretsDirectoryOverride = secretsDirectory,
            })
            {
                using var client = firstFactory.CreateClient();
                var connection = await CreateConnectionAsync(firstFactory, 7002, "restart-installation-secret", ct);
                connectionId = connection.Id;
                using var response = await client.SendAsync(
                    CreateRequest(
                        connection.Id,
                        InstallationPayload("created", 654321),
                        "restart-installation-secret",
                        "installation"),
                    ct);
                response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            }

            await using var secondFactory = new StatusWebApplicationFactory
            {
                DatabasePathOverride = databasePath,
                SecretsDirectoryOverride = secretsDirectory,
            };

            await using var scope = secondFactory.Services.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<GitHubAppInstallationStore>();
            var hits = await store.FindMappingsByRepositoryIdAsync(111, ct);
            hits.Should().HaveCount(1);
            hits[0].ConnectionId.Should().Be(connectionId);
            hits[0].InstallationId.Should().Be(654321);
            hits[0].FullName.Should().Be("octo-org/alpha");

            var byName = await store.FindMappingsByFullNameAsync("octo-org/beta", ct);
            byName.Should().HaveCount(1);
            byName[0].RepositoryId.Should().Be(222);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(rootDirectory, recursive: true);
            }
            catch (IOException)
            {
                // Temp-Rest ist unkritisch.
            }
        }
    }

    /// <summary>Ein signaturgültiger, aber inhaltlich defekter Installations-Webhook wird
    /// trotzdem mit 202 quittiert (durable Rohablage bleibt), erzeugt aber keine Zuordnung —
    /// der Verarbeitungsfehler beeinflusst die Zustellquittierung nicht.</summary>
    [Fact]
    public async Task MalformedInstallationWebhookStillAcceptedButWithoutEffect()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "malformed-secret";
        var connection = await CreateConnectionAsync(factory, 7003, secret, ct);

        using var response = await client.SendAsync(
            CreateRequest(
                connection.Id,
                Encoding.UTF8.GetBytes("{\"action\":\"created\",\"installation\":{}}"),
                secret,
                "installation"),
            ct);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);

        (await ReadInstallationsAsync(factory, ct)).Should().BeEmpty();

        // Der Rohbeleg liegt trotzdem dauerhaft vor.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        (await db.GitHubWebhookDeliveries.CountAsync(ct)).Should().Be(1);
    }

    private static byte[] InstallationPayload(string action, long installationId)
        => Encoding.UTF8.GetBytes($$"""
        {
          "action": "{{action}}",
          "installation": {
            "id": {{installationId}},
            "account": { "login": "octo-org", "type": "Organization" }
          },
          "repositories": [
            { "id": 111, "name": "alpha", "full_name": "octo-org/alpha" },
            { "id": 222, "name": "beta", "full_name": "octo-org/beta" }
          ]
        }
        """);

    private static byte[] RepositoriesPayload(string action, long installationId)
        => Encoding.UTF8.GetBytes($$"""
        {
          "action": "{{action}}",
          "installation": {
            "id": {{installationId}},
            "account": { "login": "octo-org", "type": "Organization" }
          },
          "repositories_added": [
            { "id": 333, "full_name": "octo-org/gamma" }
          ],
          "repositories_removed": [
            { "id": 111, "full_name": "octo-org/alpha" }
          ]
        }
        """);

    private static async Task<GitHubAppConnectionSummary> CreateConnectionAsync(
        StatusWebApplicationFactory factory,
        long appId,
        string webhookSecret,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<GitHubAppConnectionService>();
        return await service.CreateAsync(
            new GitHubAppConnectionInput(
                $"Test-App {appId}",
                appId,
                TestRsaKey.CreatePrivateKeyPem(),
                webhookSecret),
            cancellationToken);
    }

    private static async Task<List<GitHubInstallationMapping>> ReadInstallationsAsync(
        StatusWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<GitHubAppInstallationStore>();
        return (await store.GetAllInstallationsAsync(cancellationToken)).ToList();
    }

    private static HttpRequestMessage CreateRequest(
        Guid connectionId,
        byte[] payload,
        string secret,
        string eventType)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/github-apps/{connectionId}/webhook")
        {
            Content = new ByteArrayContent(payload),
        };
        request.Headers.Add("X-GitHub-Delivery", Guid.NewGuid().ToString("D"));
        request.Headers.Add("X-GitHub-Event", eventType);
        request.Headers.Add("X-Hub-Signature-256", CreateSignature(secret, payload));
        return request;
    }

    private static string CreateSignature(string secret, byte[] payload)
        => "sha256=" + Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload)).ToLowerInvariant();
}
