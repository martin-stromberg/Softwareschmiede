using System.Net.Http;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Ende-zu-Ende-Kette des Schritts 6: ingestiertes Ereignis → Batch-Prompt an die
/// Orchestrierungs-Session → simulierter Agent ruft über den echten Loopback-HTTP-Transport des
/// internen MCP-Servers ein Vertragswerkzeug auf → die Wirkung entsteht in denselben Services,
/// die auch manuelle Aktionen verwenden (hier: projektbezogene Pause und Ereignisliste).</summary>
public sealed class OrchestrationEndToEndMcpChainTests
{
    private static async Task<JsonDocument> PostAsync(HttpClient client, string url, string bearerToken, string method, object? parameters = null, int id = 1)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Authorization", "Bearer " + bearerToken);
        var payload = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null)
        {
            payload["params"] = parameters;
        }

        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(body);
    }

    /// <summary>Die vollständige Kette: Ereignisaufnahme → Batch-Prompt → echter MCP-Werkzeugaufruf
    /// über Loopback-HTTP → Wirkung in denselben Services wie manuelle Aktionen.</summary>
    [Fact]
    public async Task Chain_ShouldCarryEvent_ThroughBatchPrompt_ToMcpToolEffect()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();

        var mcpResults = new List<(string Tool, JsonDocument Response)>();
        using var client = new HttpClient();
        harness.Backend.PromptHandler = async context =>
        {
            if (!context.Prompt.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal))
                return;

            // Der simulierte Agent nutzt exakt die produktive Anbindung: Token und Endpunkt aus
            // dem sessiongebundenen Zugang, den das Backend beim Prozessstart erzeugt hat.
            var access = harness.Backend.AccessBySessionKey[context.Launch.SessionKey];
            var list = await PostAsync(client, access.EndpointUrl, access.BearerToken, "tools/call", new
            {
                name = "list_project_events",
                arguments = new { limit = 10 },
            });
            mcpResults.Add(("list_project_events", list));
            var pause = await PostAsync(client, access.EndpointUrl, access.BearerToken, "tools/call", new
            {
                name = "set_project_pause",
                arguments = new { requestId = "chain-test-1", paused = true },
            });
            mcpResults.Add(("set_project_pause", pause));
        };

        await harness.IngestEventAsync("ev-chain");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);

        await OrchestrationSessionHarness.WaitForAsync(
            () => mcpResults.Count >= 2,
            "beide MCP-Werkzeugaufrufe durch die Orchestrierungs-Session");

        // Lesewerkzeug: Das ingestierte Ereignis ist über die kontrollierte Schnittstelle sichtbar.
        var listResult = mcpResults.First(x => x.Tool == "list_project_events").Response.RootElement;
        var listText = listResult.GetProperty("result").ToString();
        listText.Should().Contain("ev-chain", "das Ereignis erreicht den Agenten über die kontrollierte MCP-Schnittstelle");

        // Mutierendes Werkzeug: Die Wirkung entsteht in denselben Services wie manuelle Aktionen.
        var pauseResult = mcpResults.First(x => x.Tool == "set_project_pause").Response.RootElement;
        pauseResult.GetProperty("result").ToString().Should().NotContain("error",
            "das mutierende Werkzeug wird innerhalb des Batch-Kontexts ohne Fehler ausgeführt");
        using var scope = harness.Provider.CreateScope();
        var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
        var isPaused = await projectService.IsPausedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        isPaused.Should().BeTrue(
            "die Pause ist über denselben ProjectOrchestrationService wirksam wie eine manuelle Aktion");
    }
}
