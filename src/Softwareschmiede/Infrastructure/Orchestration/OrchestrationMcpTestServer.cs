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
    DateTimeOffset TimestampUtc,
    string? ToolArguments)
{
    /// <summary>Bei einer autorisierten tools/list-Anfrage die logische serverseitige
    /// Werkzeugnamensmenge, die der Server für diese Antwort vorgesehen hat; sonst
    /// <see langword="null"/>. Wichtig: Dies ist <em>keine</em> Aussage über die tatsächlich
    /// übertragenen Wire-Bytes — an der internen Wire-Divergenzseam
    /// (hostProbeWireToolNamesOverride, nur bei host-markierten Certifier-Probenrequests aktiv)
    /// kann die serialisierte Wire-Antwort bewusst von dieser logischen Menge abweichen. Der
    /// tatsächliche Wire-Nachweis erfolgt daher ausschließlich clientseitig deserialisiert im
    /// Certifier (HostWireToolNames der Observation-Evidence), niemals über diese Eigenschaft.</summary>
    internal IReadOnlyList<string>? AdvertisedToolNames { get; init; }

    /// <summary><see langword="true"/>, wenn der Request den Marker-Header
    /// <c>X-Softwareschmiede-Probe-Origin: certifier-host</c> der certifier-eigenen host-seitigen
    /// Wire-Probe trägt. Solche Beobachtungen sind keine CLI-Authentizitätsnachweise und werden
    /// von sämtlichen CLI-bezogenen Auswertungen ausgeschlossen.</summary>
    internal bool IsCertifierHostProbe { get; init; }
}

/// <summary>Steuerung des modernen Discover-Verhaltens des kontrollierten MCP-Testservers.</summary>
internal enum OrchestrationMcpDiscoverBehavior
{
    /// <summary>Moderne, vollständig unterstützte Discover-Antwort.</summary>
    Modern,

    /// <summary>Discover wird beantwortet, aber ohne die von der CLI erwartete moderne Protokollversion.</summary>
    UnsupportedVersion,

    /// <summary>Discover wird als unbekannte Methode mit einem JSON-RPC-Method-not-found-Fehler abgelehnt.</summary>
    MethodNotFound,
}

internal sealed class OrchestrationMcpTestServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _receiveLoop;
    private readonly object _sync = new();
    private readonly List<OrchestrationMcpRequestObservation> _requests = [];
    private readonly string _expectedAuthorization;
    private readonly OrchestrationMcpDiscoverBehavior _discoverBehavior;
    private bool _disposed;

    private readonly IReadOnlyList<string>? _customToolNames;
    private readonly bool _includeForbiddenTool;
    private readonly IReadOnlyList<string>? _hostProbeWireToolNamesOverride;

    internal OrchestrationMcpTestServer(string bearerToken, bool simulateUnsupportedDiscoverVersion = false)
        : this(bearerToken, simulateUnsupportedDiscoverVersion ? OrchestrationMcpDiscoverBehavior.UnsupportedVersion : OrchestrationMcpDiscoverBehavior.Modern)
    {
    }

    internal OrchestrationMcpTestServer(
        string bearerToken,
        OrchestrationMcpDiscoverBehavior discoverBehavior,
        IReadOnlyList<string>? customToolNames = null,
        bool includeForbiddenTool = true,
        IReadOnlyList<string>? hostProbeWireToolNamesOverride = null)
    {
        _expectedAuthorization = "Bearer " + bearerToken;
        _discoverBehavior = discoverBehavior;
        _customToolNames = customToolNames;
        _includeForbiddenTool = includeForbiddenTool;
        // Internal-only Testseam: ausschließlich in der tatsächlichen Wire-Antwort auf
        // host-markierte Certifier-Probenrequests abweichende Namensmenge. Weder die logische
        // In-memory-Angabe AdvertisedToolNames noch CLI-tools/list-Antworten werden dadurch
        // verändert; produktiv bleibt die Seam ungesetzt.
        _hostProbeWireToolNamesOverride = hostProbeWireToolNamesOverride;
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

    /// <summary>Die in tools/list tatsächlich angebotenen Werkzeugnamen. Das bewusst nicht
    /// allow-gelistete Zusatzwerkzeug ist nur in den Copilot-/Kompatibilitätssonden enthalten,
    /// nicht in den Devin-Prüfungen mit exakt deklarierter Vertrags- oder Canary-Menge.</summary>
    internal IReadOnlyList<string> AdvertisedToolNames
    {
        get
        {
            var names = new List<string>();
            if (_customToolNames is not null)
                names.AddRange(_customToolNames);
            else
                names.Add("probe_tool");
            if (_includeForbiddenTool)
                names.Add("forbidden_tool");
            return names;
        }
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
            var toolArguments = method == "tools/call"
                && root.TryGetProperty("params", out callParams)
                && callParams.TryGetProperty("arguments", out var argumentsElement)
                    ? argumentsElement.GetRawText()
                    : null;
            var authorization = context.Request.Headers["Authorization"];
            var authorizationMatches = string.Equals(authorization, _expectedAuthorization, StringComparison.Ordinal);
            var isCertifierHostProbe = string.Equals(context.Request.Headers["X-Softwareschmiede-Probe-Origin"], "certifier-host", StringComparison.Ordinal);
            // Logische serverseitige Menge — nicht zwingend die tatsächlichen Wire-Bytes
            // (siehe Kommentar an OrchestrationMcpRequestObservation.AdvertisedToolNames).
            var logicalAdvertisedToolNames = authorizationMatches && method == "tools/list"
                ? AdvertisedToolNames.ToArray()
                : null;
            lock (_sync)
            {
                _requests.Add(new OrchestrationMcpRequestObservation(
                    method,
                    toolName,
                    authorizationMatches,
                    string.Equals(context.Request.Headers["MCP-Protocol-Version"], "2026-07-28", StringComparison.Ordinal),
                    DateTimeOffset.UtcNow,
                    toolArguments)
                {
                    AdvertisedToolNames = logicalAdvertisedToolNames,
                    IsCertifierHostProbe = isCertifierHostProbe,
                });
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

            if (method == "server/discover" && _discoverBehavior == OrchestrationMcpDiscoverBehavior.MethodNotFound)
            {
                WriteJsonRpcPayload(context, id, resultPayload: null, errorPayload: new
                {
                    code = -32601,
                    message = "server/discover is not supported by this controlled legacy probe server",
                });
                return;
            }

            var requestedLegacyProtocolVersion = method == "initialize"
                && root.TryGetProperty("params", out var initializeParams)
                && initializeParams.TryGetProperty("protocolVersion", out var protocolVersionElement)
                && protocolVersionElement.ValueKind == JsonValueKind.String
                    ? protocolVersionElement.GetString() ?? "2025-03-26"
                    : "2025-03-26";

            object result = method switch
            {
                "server/discover" => new Dictionary<string, object?>
                {
                    ["resultType"] = "complete",
                    ["supportedVersions"] = _discoverBehavior == OrchestrationMcpDiscoverBehavior.UnsupportedVersion ? new[] { "1999-01-01" } : new[] { "2026-07-28" },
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
                    tools = CreateToolListPayload(isCertifierHostProbe),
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
                    protocolVersion = requestedLegacyProtocolVersion,
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "probe", version = "1.0.0" },
                    instructions = "Kontrollierter Legacy-Fallback.",
                },
                _ => new { },
            };

            WriteJsonRpcPayload(context, id, resultPayload: result, errorPayload: null);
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

    private object[] CreateToolListPayload(bool isCertifierHostProbe = false)
    {
        object CreateTool(string name, string description) => new
        {
            name,
            description,
            inputSchema = new
            {
                type = "object",
                properties = new { text = new { type = "string" } },
                required = new[] { "text" },
                additionalProperties = false,
            },
        };

        // Gezielte Fehlinjektion an der Serialisierungsgrenze (nur bei gesetzter internal-only
        // Testseam und ausschließlich für host-markierte Certifier-Probenrequests): Die tatsächlichen
        // Wire-Bytes weichen von der logischen Serveroberfläche ab, ohne dass AdvertisedToolNames
        // oder die Beobachtungskopie die Abweichung bequem zurückspiegeln würden.
        if (isCertifierHostProbe && _hostProbeWireToolNamesOverride is not null)
        {
            var wireTools = new List<object>();
            foreach (var wireName in _hostProbeWireToolNamesOverride)
                wireTools.Add(CreateTool(wireName, "Erlaubtes Zertifizierungs-Vertragswerkzeug."));
            return wireTools.ToArray();
        }

        var tools = new List<object>();
        if (_customToolNames is null)
        {
            tools.Add(CreateTool("probe_tool", "Erlaubtes Zertifizierungswerkzeug."));
        }
        else
        {
            foreach (var toolName in _customToolNames)
                tools.Add(CreateTool(toolName, "Erlaubtes Zertifizierungs-Vertragswerkzeug."));
        }
        if (_includeForbiddenTool)
            tools.Add(CreateTool("forbidden_tool", "Dieses Werkzeug ist bewusst nicht in der CLI-Allowlist."));
        return tools.ToArray();
    }

    private static void WriteJsonRpcPayload(HttpListenerContext context, JsonElement id, object? resultPayload, object? errorPayload)
    {
        var response = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.ValueKind == JsonValueKind.Undefined ? null : JsonSerializer.Deserialize<object>(id.GetRawText()),
        };
        if (errorPayload is not null)
            response["error"] = errorPayload;
        else
            response["result"] = resultPayload;
        var payload = JsonSerializer.SerializeToUtf8Bytes(response);
        context.Response.StatusCode = (int)HttpStatusCode.OK;
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = payload.Length;
        context.Response.OutputStream.Write(payload, 0, payload.Length);
        context.Response.Close();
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
