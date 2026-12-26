using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Xunit;

namespace Softwareschmiede.Tests.E2E;

/// <summary>Testseitiger Orchestrierer-Client für den echten internen MCP-Server der laufenden
/// Test-App. Spricht unverändertes JSON-RPC über den Loopback-Endpunkt mit Bearer-Token, dessen
/// Zugangsdaten die test-only Aufzeichnungsnaht des Orchestrierungs-Backends in einer Datei
/// veröffentlicht. Jeder Aufruf geht über denselben HTTP-/Authentifizierungs-/Werkzeugweg wie
/// ein produktiver Orchestrierungs-Agent.</summary>
internal sealed class McpOrchestratorClient : IDisposable
{
    private readonly HttpClient _http = new();
    private readonly string _endpointUrl;
    private int _nextId;

    private McpOrchestratorClient(string endpointUrl, string bearerToken)
    {
        _endpointUrl = endpointUrl;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
    }

    /// <summary>Wartet auf die Zugangsdatei des Aufzeichnungs-Backends und erzeugt den Client.</summary>
    public static async Task<McpOrchestratorClient> WaitForAccessAsync(string accessFilePath, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(accessFilePath))
            {
                try
                {
                    using var document = JsonDocument.Parse(await File.ReadAllTextAsync(accessFilePath, ct));
                    var root = document.RootElement;
                    var endpoint = root.GetProperty("endpointUrl").GetString()!;
                    var token = root.GetProperty("bearerToken").GetString()!;
                    if (!string.IsNullOrWhiteSpace(endpoint) && !string.IsNullOrWhiteSpace(token))
                        return new McpOrchestratorClient(endpoint, token);
                }
                catch (JsonException)
                {
                    // Atomarität ist über tmp+rename gegeben; ein Lesefehler wäre ein Setupfehler,
                    // aber ein erneuter Versuch im Zeitfenster schadet nicht.
                }
            }

            await Task.Delay(150, ct);
        }

        throw new TimeoutException("Die MCP-Zugangsdatei des Orchestrierungs-Testseams erschien nicht: " + accessFilePath);
    }

    /// <summary>Führt den initialize-Handshake des Servers aus (protokolltreu, aber nicht vorgeschrieben).</summary>
    public async Task InitializeAsync(CancellationToken ct)
    {
        using var document = await SendAsync("initialize", new
        {
            protocolVersion = "2025-03-26",
            capabilities = new { },
            clientInfo = new { name = "e2e-orchestrator", version = "1.0" },
        }, ct);
        Assert.Null(document.RootElement.TryGetProperty("error", out var error) ? error : null);
    }

    /// <summary>Ruft ein MCP-Werkzeug auf und liefert das eingebettete Werkzeugergebnis-JSON
    /// (das Objekt mit <c>ok</c>/<c>result</c> bzw. <c>ok</c>/<c>error</c>).</summary>
    public async Task<JsonDocument> CallToolAsync(string toolName, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        using var rpc = await SendAsync("tools/call", new
        {
            name = toolName,
            arguments,
        }, ct);

        if (rpc.RootElement.TryGetProperty("error", out var rpcError))
            throw new InvalidOperationException($"JSON-RPC-Fehler bei {toolName}: {rpcError.GetRawText()}");

        var result = rpc.RootElement.GetProperty("result");
        var text = result.GetProperty("content")[0].GetProperty("text").GetString()
            ?? throw new InvalidOperationException($"Leere Werkzeugantwort bei {toolName}.");
        return JsonDocument.Parse(text);
    }

    private async Task<JsonDocument> SendAsync(string method, object parameters, CancellationToken ct)
    {
        var id = ++_nextId;
        var payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id,
            method,
            @params = parameters,
        });
        using var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(_endpointUrl, content, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.True(response.IsSuccessStatusCode, $"MCP-HTTP {(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body);
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>Typsichere Sicht auf ein Werkzeugergebnis des Orchestrierungs-MCP.</summary>
internal static class McpToolResult
{
    public static bool Ok(JsonDocument toolResult) => toolResult.RootElement.GetProperty("ok").GetBoolean();

    public static string? ErrorCode(JsonDocument toolResult)
        => toolResult.RootElement.TryGetProperty("error", out var error) ? error.GetProperty("code").GetString() : null;

    public static string? ConfirmationId(JsonDocument toolResult)
        => toolResult.RootElement.TryGetProperty("error", out var error)
            && error.TryGetProperty("details", out var details)
            && details.TryGetProperty("confirmationId", out var id)
            ? id.GetString() : null;

    public static JsonElement Result(JsonDocument toolResult) => toolResult.RootElement.GetProperty("result").Clone();
}
