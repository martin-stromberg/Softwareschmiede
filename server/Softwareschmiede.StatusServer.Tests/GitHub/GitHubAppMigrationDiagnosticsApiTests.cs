using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>HTTP-Tests der serverseitigen GitHub-App-Migrationsdiagnose. Die GitHub-API
/// ist hermetisch ersetzt; die Admin-API wird echt über ASP.NET aufgerufen.</summary>
public sealed class GitHubAppMigrationDiagnosticsApiTests
{
    private const string BaseRoute = "/api/admin/github-apps";

    /// <summary>Eine nicht migrierte App benennt Berechtigung und Webhook-Abonnement je
    /// Zielereignis konkret und liefert den manuellen Migrationsweg ohne Geheimnisse.</summary>
    [Fact]
    public async Task MigrationDiagnostics_UnmigratedApp_NamesMissingPermissionsAndWebhooks()
    {
        var appMetadata = """
            {
              "slug": "schmiede-app",
              "permissions": { "issues": "read", "pull_requests": "read" },
              "events": ["issues", "issue_comment", "pull_request", "pull_request_review", "pull_request_review_comment"]
            }
            """;
        await using var factory = CreateFactory(appMetadata);
        using var client = factory.CreateClient();
        var (connectionId, privateKey, webhookSecret) = await CreateConnectionAsync(client, factory);

        var response = await client.GetAsync($"{BaseRoute}/migration", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().NotContain(privateKey).And.NotContain(webhookSecret);
        using var document = JsonDocument.Parse(body);
        var connection = document.RootElement.GetProperty("connections").EnumerateArray().Single();
        connection.GetProperty("connectionId").GetGuid().Should().Be(connectionId);
        connection.GetProperty("requiresMigration").GetBoolean().Should().BeTrue();
        var eventTypes = connection.GetProperty("eventTypes").EnumerateArray().ToArray();
        eventTypes.Select(e => e.GetProperty("eventType").GetString()).Should().BeEquivalentTo(
            ["issues", "issue_comment", "pull_request", "pull_request_review", "pull_request_review_comment", "dependabot_alert", "workflow_run"]);
        var workflow = eventTypes.Single(e => e.GetProperty("eventType").GetString() == "workflow_run");
        workflow.GetProperty("canDeliver").GetBoolean().Should().BeFalse();
        workflow.GetProperty("missingRequirements").EnumerateArray().Select(e => e.GetString()).Should().Contain(
            ["Repository-Berechtigung Actions (read)", "Webhook-Abonnement Workflow runs"]);
        var dependabot = eventTypes.Single(e => e.GetProperty("eventType").GetString() == "dependabot_alert");
        dependabot.GetProperty("missingRequirements").EnumerateArray().Select(e => e.GetString()).Should().Contain(
            "Repository-Berechtigung Dependabot alerts (read)");
        document.RootElement.GetProperty("manualSteps").GetArrayLength().Should().BeGreaterThanOrEqualTo(3);
    }

    /// <summary>Eine vollständig migrierte App wird serverseitig als nicht migrationsbedürftig erkannt.</summary>
    [Fact]
    public async Task MigrationDiagnostics_MigratedApp_ReportsNoMigrationRequired()
    {
        var appMetadata = """
            {
              "slug": "schmiede-app",
              "permissions": {
                "issues": "read",
                "pull_requests": "read",
                "vulnerability_alerts": "read",
                "actions": "read"
              },
              "events": [
                "issues", "issue_comment", "pull_request", "pull_request_review",
                "pull_request_review_comment", "dependabot_alert", "workflow_run"
              ]
            }
            """;
        await using var factory = CreateFactory(appMetadata);
        using var client = factory.CreateClient();
        var (connectionId, _, _) = await CreateConnectionAsync(client, factory);

        var body = await client.GetStringAsync($"{BaseRoute}/migration", TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(body);
        var connection = document.RootElement.GetProperty("connections").EnumerateArray().Single();
        connection.GetProperty("connectionId").GetGuid().Should().Be(connectionId);
        connection.GetProperty("requiresMigration").GetBoolean().Should().BeFalse();
        connection.GetProperty("eventTypes").EnumerateArray().Should().OnlyContain(e => e.GetProperty("canDeliver").GetBoolean());
    }

    /// <summary>Eine bereits beobachtete Zustellung wird als empirischer Zustellbeleg ausgewiesen,
    /// auch wenn die Registrierungsmetadaten das Ereignis noch nicht zeigen.</summary>
    [Fact]
    public async Task MigrationDiagnostics_ObservedEvent_IsReportedAsDeliveryEvidence()
    {
        var appMetadata = """
            {
              "slug": "schmiede-app",
              "permissions": { "issues": "read" },
              "events": ["issues"]
            }
            """;
        await using var factory = CreateFactory(appMetadata);
        using var client = factory.CreateClient();
        var (connectionId, _, _) = await CreateConnectionAsync(client, factory);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            db.GitHubWebhookDeliveries.Add(new GitHubWebhookDelivery
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                DeliveryId = "delivery-workflow",
                EventType = "workflow_run",
                RawPayload = [1],
                PayloadSha256 = new string('0', 64),
                ReceivedUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var body = await client.GetStringAsync($"{BaseRoute}/migration", TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(body);
        var workflow = document.RootElement.GetProperty("connections")[0]
            .GetProperty("eventTypes").EnumerateArray().Single(e => e.GetProperty("eventType").GetString() == "workflow_run");
        workflow.GetProperty("observed").GetBoolean().Should().BeTrue();
        workflow.GetProperty("canDeliver").GetBoolean().Should().BeTrue();
    }

    private static StatusWebApplicationFactory CreateFactory(string appMetadataJson)
        => new MigrationDiagnosticsFactory(appMetadataJson);

    private sealed class MigrationDiagnosticsFactory(string appMetadataJson) : StatusWebApplicationFactory
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<GitHubAppInstallationApiClient>();
                services.AddScoped(provider => new GitHubAppInstallationApiClient(
                    new HttpClient(new StaticGitHubAppMetadataHandler(appMetadataJson))
                    {
                        BaseAddress = new Uri("https://api.github.com/"),
                    },
                    provider.GetRequiredService<GitHubAppAuthService>()));
            });
        }
    }

    private static async Task<(Guid ConnectionId, string PrivateKey, string WebhookSecret)> CreateConnectionAsync(
        HttpClient client,
        StatusWebApplicationFactory factory)
    {
        var seeder = new StatusServerDbSeeder(factory);
        var relayToken = await seeder.SeedRelayTokenAsync("github-migration-diagnostics");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", relayToken.Plaintext);
        var privateKey = TestRsaKey.CreatePrivateKeyPem();
        const string webhookSecret = "migration-hook-secret";
        var response = await client.PostAsJsonAsync(BaseRoute, new
        {
            name = "Migrationsdiagnose-App",
            appId = 424242,
            privateKey,
            webhookSecret,
        }, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return (document.RootElement.GetProperty("id").GetGuid(), privateKey, webhookSecret);
    }

    private sealed class StaticGitHubAppMetadataHandler(string appMetadataJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri!.AbsolutePath.Should().Be("/app");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(appMetadataJson, Encoding.UTF8, "application/json"),
            });
        }
    }
}
