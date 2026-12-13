using System.Net;
using System.Net.Http;
using System.Text;
using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Unit-Tests des produktiven HTTP-Clients für die GitHub-App-Admin-API.</summary>
public sealed class GitHubAppAdminClientTests
{
    private static readonly Uri ApiBase = new("https://status.example.org/unterpfad/api/admin/github-apps/");

    /// <summary>Der Statusaufruf nutzt den Unterpfad, den Bearer-Header und liest den aggregierten Status.</summary>
    [Fact]
    public async Task GetStatusAsync_SendsBearerTokenAndParsesStatus()
    {
        HttpRequestMessage? captured = null;
        var handler = new DelegateHandler((request, _) =>
        {
            captured = request;
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, """
                {
                  "totalCount": 1,
                  "completeCount": 1,
                  "incompleteCount": 0,
                  "isComplete": true,
                  "connections": []
                }
                """));
        });
        var sut = new GitHubAppAdminClient(new HttpClient(handler));

        var status = await sut.GetStatusAsync(ApiBase, "relay-geheim", TestContext.Current.CancellationToken);

        captured.Should().NotBeNull();
        captured!.RequestUri.Should().Be(new Uri("https://status.example.org/unterpfad/api/admin/github-apps/status"));
        captured.Headers.Authorization?.Scheme.Should().Be("Bearer");
        captured.Headers.Authorization?.Parameter.Should().Be("relay-geheim");
        status.IsComplete.Should().BeTrue();
        status.TotalCount.Should().Be(1);
    }

    /// <summary>Der Migrationsdiagnose-Aufruf nutzt den versionierten Unterpfad und liest die Ereignisdiagnose.</summary>
    [Fact]
    public async Task GetMigrationDiagnosticsAsync_SendsBearerTokenAndParsesDiagnostics()
    {
        HttpRequestMessage? captured = null;
        var handler = new DelegateHandler((request, _) =>
        {
            captured = request;
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, """
                {
                  "connections": [{
                    "connectionId": "11111111-1111-1111-1111-111111111111",
                    "name": "App",
                    "appId": 42,
                    "isConfigured": true,
                    "slug": "app",
                    "metadataError": null,
                    "requiresMigration": true,
                    "eventTypes": [{
                      "eventType": "workflow_run",
                      "canDeliver": false,
                      "hasRequiredPermission": false,
                      "isWebhookSubscribed": false,
                      "observed": false,
                      "missingRequirements": ["Repository-Berechtigung Actions (read)"]
                    }]
                  }],
                  "manualSteps": ["Registrierung öffnen."]
                }
                """));
        });
        var sut = new GitHubAppAdminClient(new HttpClient(handler));

        var diagnostics = await sut.GetMigrationDiagnosticsAsync(ApiBase, "relay-geheim", TestContext.Current.CancellationToken);

        captured.Should().NotBeNull();
        captured!.RequestUri.Should().Be(new Uri("https://status.example.org/unterpfad/api/admin/github-apps/migration"));
        captured.Headers.Authorization?.Parameter.Should().Be("relay-geheim");
        diagnostics.Connections.Should().ContainSingle();
        diagnostics.Connections[0].RequiresMigration.Should().BeTrue();
        diagnostics.Connections[0].EventTypes[0].MissingRequirements.Should().Contain("Repository-Berechtigung Actions (read)");
        diagnostics.ManualSteps.Should().ContainSingle("Registrierung öffnen.");
    }

    /// <summary>Beim Anlegen werden die camelCase-JSON-Felder inklusive Geheimnisse an die API gesendet.</summary>
    [Fact]
    public async Task CreateAsync_PostsCamelCasePayload()
    {
        string? body = null;
        var handler = new DelegateHandler(async (request, ct) =>
        {
            body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return JsonResponse(HttpStatusCode.Created, """
                {
                  "id": "11111111-1111-1111-1111-111111111111",
                  "name": "Meine App",
                  "appId": 42,
                  "createdUtc": "2026-01-01T00:00:00+00:00",
                  "updatedUtc": "2026-01-01T00:00:00+00:00",
                  "hasPrivateKey": true,
                  "hasWebhookSecret": true,
                  "isComplete": true
                }
                """);
        });
        var sut = new GitHubAppAdminClient(new HttpClient(handler));
        var input = new GitHubAppAdminConnectionInput("Meine App", 42, "pem", "hook");

        var created = await sut.CreateAsync(ApiBase, "relay-geheim", input, TestContext.Current.CancellationToken);

        body.Should().NotBeNull();
        body.Should().Contain("\"name\":\"Meine App\"");
        body.Should().Contain("\"appId\":42");
        body.Should().Contain("\"privateKey\":\"pem\"");
        body.Should().Contain("\"webhookSecret\":\"hook\"");
        created.IsComplete.Should().BeTrue();
    }

    /// <summary>Eine fachlich abgelehnte API-Antwort liefert den serverseitigen Detailtext in der Ausnahme.</summary>
    [Fact]
    public async Task CreateAsync_BadRequest_ExposesServerDetail()
    {
        var handler = new DelegateHandler((_, _) => Task.FromResult(JsonResponse(
            HttpStatusCode.BadRequest,
            """{"title":"ungültig","detail":"Der Private Key ist ungültig."}""")));
        var sut = new GitHubAppAdminClient(new HttpClient(handler));
        var input = new GitHubAppAdminConnectionInput("Meine App", 42, "kaputt", "hook");

        var act = () => sut.CreateAsync(ApiBase, "relay-geheim", input, TestContext.Current.CancellationToken);

        var exception = (await act.Should().ThrowAsync<GitHubAppAdminApiException>()).Which;
        exception.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        exception.Message.Should().Contain("Private Key ist ungültig");
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string body)
        => new(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
}
