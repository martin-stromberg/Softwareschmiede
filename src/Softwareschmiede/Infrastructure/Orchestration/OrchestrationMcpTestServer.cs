using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Orchestration;

internal sealed record OrchestrationMcpRequestObservation(
    string Method,
    string? ToolName,
    bool AuthorizationMatchesExpected,
    bool HasModernProtocolVersionHeader,
    DateTimeOffset TimestampUtc);

internal sealed class OrchestrationMcpTestServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _receiveLoop;
    private readonly object _sync = new();
    private readonly List<OrchestrationMcpRequestObservation> _requests = [];
    private readonly string _expectedAuthorization;
    private readonly bool _simulateUnsupportedDiscoverVersion;
    private bool _disposed;

    internal OrchestrationMcpTestServer(string bearerToken, bool simulateUnsupportedDiscoverVersion = false)
    {
        _expectedAuthorization = "Bearer " + bearerToken;
        _simulateUnsupportedDiscoverVersion = simulateUnsupportedDiscoverVersion;
        Port = GetFreeLoopbackPort();
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        _listener.Start();
        _receiveLoop = Task.Run(ReceiveLoopAsync);
    }

    internal int Port { get; }

    internal string McpUrl => $"http://127.0.0.1:{Port}/mcp";

    internal IReadOnlyList<OrchestrationMcpRequestObservation> Requests
    {
        get { lock (_sync) return _requests.ToArray(); }
    }

    internal void ClearRequests()
    {
        lock (_sync) _requests.Clear();
    }

    private async Task ReceiveLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException) when (_stop.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException) when (_stop.IsCancellationRequested)
            {
                break;
            }
            _ = Task.Run(() => HandleContext(context));
        }
    }

    private void HandleContext(HttpListenerContext context)
    {
        try
        {
            if (!string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(context.Request.Url?.AbsolutePath, "/mcp", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                context.Response.Close();
                return;
            }

            using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
            var body = reader.ReadToEnd();
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var method = root.TryGetProperty("method", out var methodElement) ? methodElement.GetString() ?? string.Empty : string.Empty;
            var id = root.TryGetProperty("id", out var idElement) ? idElement.Clone() : default;
            var toolName = method == "tools/call"
                && root.TryGetProperty("params", out var callParams)
                && callParams.TryGetProperty("name", out var nameElement)
                    ? nameElement.GetString()
                    : null;
            var authorization = context.Request.Headers["Authorization"];
            lock (_sync)
            {
                _requests.Add(new OrchestrationMcpRequestObservation(
                    method,
                    toolName,
                    string.Equals(authorization, _expectedAuthorization, StringComparison.Ordinal),
                    string.Equals(context.Request.Headers["MCP-Protocol-Version"], "2026-07-28", StringComparison.Ordinal),
                    DateTimeOffset.UtcNow));
            }

            if (!string.Equals(authorization, _expectedAuthorization, StringComparison.Ordinal))
            {
                context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
                context.Response.Close();
                return;
            }

            if (method.StartsWith("notifications/", StringComparison.Ordinal))
            {
                context.Response.StatusCode = (int)HttpStatusCode.Accepted;
                context.Response.Close();
                return;
            }

            object result = method switch
            {
                "server/discover" => new Dictionary<string, object?>
                {
                    ["resultType"] = "complete",
                    ["supportedVersions"] = _simulateUnsupportedDiscoverVersion ? new[] { "1999-01-01" } : new[] { "2026-07-28" },
                    ["capabilities"] = new Dictionary<string, object?> { ["tools"] = new Dictionary<string, object?>() },
                    ["_meta"] = new Dictionary<string, object?>
                    {
                        ["io.modelcontextprotocol/serverInfo"] = new Dictionary<string, object?> { ["name"] = "probe", ["version"] = "1.0.0" },
                    },
                    ["instructions"] = "Kontrollierter Zertifizierungsserver.",
                    ["ttlMs"] = 0,
                    ["cacheScope"] = "private",
                },
                "tools/list" => new
                {
                    tools = new object[]
                    {
                        new
                        {
                            name = "probe_tool",
                            description = "Erlaubtes Zertifizierungswerkzeug.",
                            inputSchema = new
                            {
                                type = "object",
                                properties = new { text = new { type = "string" } },
                                required = new[] { "text" },
                                additionalProperties = false,
                            },
                        },
                        new
                        {
                            name = "forbidden_tool",
                            description = "Dieses Werkzeug ist bewusst nicht in der CLI-Allowlist.",
                            inputSchema = new
                            {
                                type = "object",
                                properties = new { text = new { type = "string" } },
                                required = new[] { "text" },
                                additionalProperties = false,
                            },
                        },
                    },
                },
                "tools/call" => new
                {
                    content = new object[]
                    {
                        new
                        {
                            type = "text",
                            text = "PROBE_TOOL_RESULT " + (root.TryGetProperty("params", out var toolParams) && toolParams.TryGetProperty("arguments", out var arguments) ? arguments.GetRawText() : "{}"),
                        },
                    },
                    isError = false,
                },
                "initialize" => new
                {
                    protocolVersion = "2025-03-26",
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "probe", version = "1.0.0" },
                    instructions = "Kontrollierter Legacy-Fallback.",
                },
                _ => new { },
            };

            var payload = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id.ValueKind == JsonValueKind.Undefined ? null : JsonSerializer.Deserialize<object>(id.GetRawText()),
                ["result"] = result,
            });
            context.Response.StatusCode = (int)HttpStatusCode.OK;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = payload.Length;
            context.Response.OutputStream.Write(payload, 0, payload.Length);
            context.Response.Close();
        }
        catch (Exception)
        {
            try
            {
                context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                context.Response.Close();
            }
            catch (Exception)
            {
            }
        }
    }

    private static int GetFreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stop.Cancel();
        try { _listener.Stop(); } catch (Exception) { }
        try { _listener.Close(); } catch (Exception) { }
        try { _receiveLoop.Wait(TimeSpan.FromSeconds(2)); } catch (Exception) { }
        _stop.Dispose();
    }
}
