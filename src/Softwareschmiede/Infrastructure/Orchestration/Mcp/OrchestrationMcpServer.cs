using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Infrastructure.Orchestration.Mcp;

/// <summary>Interner, ausschließlich auf dem Loopback-Interface lauschender MCP-Server der
/// Orchestrierung. Der Server bindet an einen dynamisch zugewiesenen Port, implementiert den
/// modernen <c>server/discover</c>-Handshake mit Legacy-<c>initialize</c>-Fallback und erzwingt
/// Bearer-Tokens, die ausschließlich als Hash serverseitig abgelegt werden und an genau ein
/// Projekt und eine Session gebunden sind. Er besitzt keine Netzwerk-Fernwirkung: sämtliche
/// mutierenden Werkzeuge laufen über dieselben koordinierten Services wie die manuellen UI-Pfade.</summary>
public sealed class OrchestrationMcpServer : IOrchestrationMcpServer, IDisposable
{
    private const int MaximumRequestBodyBytes = McpJsonUtilities.MaximumToolPayloadBytes + 8192;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OrchestrationMcpServer> _logger;
    private readonly ConcurrentDictionary<string, SessionRegistration> _sessionsByTokenHash = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Guid> _currentBatchBySessionId = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly HttpListener _listener;
    private readonly Task _receiveLoop;
    private bool _disposed;

    private sealed record SessionRegistration(Guid ProjectId, string SessionId, bool UserPromptOnly);

    /// <summary>Startet den Server sofort auf einem freien Loopback-Port.</summary>
    public OrchestrationMcpServer(IServiceScopeFactory scopeFactory, ILogger<OrchestrationMcpServer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        var port = GetFreeLoopbackPort();
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        EndpointUrl = $"http://127.0.0.1:{port}/mcp";
        _receiveLoop = Task.Run(ReceiveLoopAsync);
    }

    /// <inheritdoc/>
    public string EndpointUrl { get; }

    /// <inheritdoc/>
    public async Task<OrchestrationMcpSessionAccess> StartSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default, bool userPromptOnly = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var tokenBytes = RandomNumberGenerator.GetBytes(32);
        var bearerToken = Convert.ToBase64String(tokenBytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var hash = HashToken(bearerToken);
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        // Vor der Ausstellung des neuen Zugangs werden alle bisher aktiven Tokens desselben
        // Projekts widerrufen und aus dem aktiven Speicher entfernt: Je Projekt ist fachlich
        // genau eine aktive Agentensession vorgesehen (projektverankerter Singleton-Host ohne
        // Parallelbetrieb; beim Pluginwechsel endet die alte Session vor der neuen). Ein
        // überlebendes Vorgängertoken — etwa weil der kooperative Teardown nach einem Fehler
        // nicht oder nicht vollständig lief — verliert damit spätestens beim Ersatzzugang
        // seine Wirksamkeit, statt unbefristet autorisiert zu bleiben.
        var now = DateTimeOffset.UtcNow;
        // Durable Widerrufs-Wirkung gegen verspätete Erstregistrierungen: Ein Sessionzugang
        // entsteht pro Sessionstart genau einmal mit einem frischen Schlüssel. Wurde dieser
        // Schlüssel bereits widerrufen (etwa weil ein zeitlich gekappter, verwaister Start die
        // Registrierung erst nach dem Teardown vollendet), darf keine wirksame Registrierung
        // mehr entstehen — der Widerruf eines damals noch nicht existierenden Zugangs wäre
        // sonst ein No-op und die späte Registrierung danach wirksam.
        var alreadyRevoked = await db.OrchestrationMcpTokens
            .AnyAsync(x => x.ProjectId == projectId && x.SessionId == sessionId && x.RevokedUtc != null, ct);
        if (alreadyRevoked)
        {
            throw new InvalidOperationException("Der interne MCP-Sessionzugang dieser Session wurde bereits widerrufen; eine verspätete Erstregistrierung nach dem Widerruf ist nicht mehr zulässig.");
        }

        var predecessors = await db.OrchestrationMcpTokens
            .Where(x => x.ProjectId == projectId && x.RevokedUtc == null)
            .ToListAsync(ct);
        foreach (var predecessor in predecessors)
        {
            predecessor.RevokedUtc = now;
            _sessionsByTokenHash.TryRemove(predecessor.TokenHash, out _);
        }

        db.OrchestrationMcpTokens.Add(new Domain.Entities.OrchestrationMcpToken
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            SessionId = sessionId,
            TokenHash = hash,
            CreatedUtc = now,
        });
        await db.SaveChangesAsync(ct);
        _sessionsByTokenHash[hash] = new SessionRegistration(projectId, sessionId, userPromptOnly);
        _logger.LogInformation("Interner MCP-Session-Zugang für Projekt {ProjektId} (Session {SessionId}) erzeugt.", projectId, sessionId);
        return new OrchestrationMcpSessionAccess(EndpointUrl, bearerToken, projectId, sessionId);
    }

    /// <inheritdoc/>
    public async Task EndSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var now = DateTimeOffset.UtcNow;
        var tokens = await db.OrchestrationMcpTokens
            .Where(x => x.ProjectId == projectId && x.SessionId == sessionId && x.RevokedUtc == null)
            .ToListAsync(ct);
        foreach (var token in tokens)
        {
            token.RevokedUtc = now;
            _sessionsByTokenHash.TryRemove(token.TokenHash, out _);
        }

        await db.SaveChangesAsync(ct);
        _currentBatchBySessionId.TryRemove(sessionId, out _);
        _logger.LogInformation("Interner MCP-Session-Zugang für Projekt {ProjektId} (Session {SessionId}) widerrufen.", projectId, sessionId);
    }

    /// <inheritdoc/>
    public void OpenDeliveryBatch(string sessionId, Guid batchId) => _currentBatchBySessionId[sessionId] = batchId;

    /// <inheritdoc/>
    public void CloseDeliveryBatch(string sessionId, Guid batchId)
        => _currentBatchBySessionId.TryRemove(new KeyValuePair<string, Guid>(sessionId, batchId));

    /// <inheritdoc/>
    public Guid? GetCurrentDeliveryBatch(string sessionId)
        => _currentBatchBySessionId.TryGetValue(sessionId, out var batchId) ? batchId : null;

    private static string HashToken(string bearerToken)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(bearerToken))).ToLowerInvariant();

    // ---------- HTTP-Empfang ----------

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

            _ = Task.Run(() => HandleContextAsync(context));
        }
    }

    private async Task HandleContextAsync(HttpListenerContext context)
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

            if (context.Request.ContentLength64 > MaximumRequestBodyBytes)
            {
                await WriteTransportErrorAsync(context, default, "PAYLOAD_TOO_LARGE", "Die Anfrage überschreitet die erlaubte Größe von 1 MiB.", HttpStatusCode.RequestEntityTooLarge);
                return;
            }

            string body;
            using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
            {
                var buffer = new char[MaximumRequestBodyBytes + 1];
                var read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
                if (read > MaximumRequestBodyBytes)
                {
                    await WriteTransportErrorAsync(context, default, "PAYLOAD_TOO_LARGE", "Die Anfrage überschreitet die erlaubte Größe von 1 MiB.", HttpStatusCode.RequestEntityTooLarge);
                    return;
                }

                body = new string(buffer, 0, read);
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(body);
            }
            catch (JsonException)
            {
                await WriteTransportErrorAsync(context, default, "VALIDATION_FAILED", "Die Anfrage ist kein gültiges JSON.", HttpStatusCode.BadRequest);
                return;
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || McpJsonUtilities.GetDepth(root) > McpJsonUtilities.MaximumJsonDepth + 4)
                {
                    await WriteTransportErrorAsync(context, default, "PAYLOAD_TOO_LARGE", "Die Anfrage überschreitet die erlaubte JSON-Tiefe.", HttpStatusCode.BadRequest);
                    return;
                }

                var id = root.TryGetProperty("id", out var idElement) ? idElement.Clone() : default;
                var method = root.TryGetProperty("method", out var methodElement) ? methodElement.GetString() ?? string.Empty : string.Empty;

                // Authentifizierung vor jeder weiteren Verarbeitung.
                var auth = await AuthenticateAsync(context.Request.Headers["Authorization"], context);
                if (auth is null)
                {
                    return;
                }

                if (method.StartsWith("notifications/", StringComparison.Ordinal))
                {
                    context.Response.StatusCode = (int)HttpStatusCode.Accepted;
                    context.Response.Close();
                    return;
                }

                if (method is not ("server/discover" or "initialize" or "tools/list" or "tools/call"))
                {
                    WriteJsonRpcPayload(context, id, null, new { code = -32601, message = $"Die Methode '{method}' wird nicht unterstützt." });
                    return;
                }

                object resultPayload = method switch
                {
                    "server/discover" => BuildDiscoverResult(),
                    "initialize" => BuildInitializeResult(root),
                    "tools/list" => BuildToolsListResult(),
                    _ => await HandleToolCallAsync(auth, root),
                };
                WriteJsonRpcPayload(context, id, resultPayload, null);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError("Interner Fehler bei der MCP-Anfrageverarbeitung. Fehler: {Fehler}", OrchestrationSecretRedactor.Redact(ex.Message));
            try
            {
                context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                context.Response.Close();
            }
            catch (Exception)
            {
                // Antwort bereits teilweise geschrieben — Verbindung verworfen.
            }
        }
    }

    private async Task<McpSessionContext?> AuthenticateAsync(string? authorization, HttpListenerContext context)
    {
        const string prefix = "Bearer ";
        if (string.IsNullOrWhiteSpace(authorization) || !authorization.StartsWith(prefix, StringComparison.Ordinal))
        {
            await WriteTransportErrorAsync(context, default, "UNAUTHORIZED", "Die Anfrage erfordert ein gültiges Bearer-Token.", HttpStatusCode.Unauthorized);
            return null;
        }

        var token = authorization[prefix.Length..].Trim();
        var hash = HashToken(token);
        if (_sessionsByTokenHash.TryGetValue(hash, out var registration))
        {
            return new McpSessionContext(registration.ProjectId, registration.SessionId,
                GetCurrentDeliveryBatch(registration.SessionId), registration.UserPromptOnly);
        }

        // Persistierte Tokens werden nach einem Prozess-/Server-Neustart niemals wieder in die
        // Authentifizierung übernommen: Die aktive Menge ist ausschließlich der in-memory Speicher
        // der laufenden Servergeneration. Der Token-Lebenszyklus hängt damit nicht am kooperativen
        // Teardown derselben Prozessgeneration — ein nach Absturz/Kill unrevoked persistierter Token
        // eines verwaisten Agenten bleibt fail-closed ungültig. Die Persistenz dient hier nur noch
        // der Diagnoseunterscheidung: Widerrufene Tokens werden mit dem spezifischen stabilen
        // Fehlercode TOKEN_REVOKED abgelehnt, alle anderen als generisch ungültig.
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var stored = await db.OrchestrationMcpTokens.AsNoTracking().FirstOrDefaultAsync(x => x.TokenHash == hash);
        if (stored is not null && stored.RevokedUtc is not null)
        {
            await WriteTransportErrorAsync(context, default, "TOKEN_REVOKED", "Das Bearer-Token wurde mit dem Ende der Session widerrufen.", HttpStatusCode.Unauthorized);
            return null;
        }

        await WriteTransportErrorAsync(context, default, "UNAUTHORIZED", "Das Bearer-Token ist ungültig.", HttpStatusCode.Unauthorized);
        return null;
    }

    private async Task<object> HandleToolCallAsync(McpSessionContext session, JsonElement root)
    {
        var callParams = root.TryGetProperty("params", out var p) ? p : default;
        var toolName = callParams.ValueKind == JsonValueKind.Object && callParams.TryGetProperty("name", out var nameElement)
            ? nameElement.GetString() ?? string.Empty
            : string.Empty;
        JsonObject arguments;
        if (callParams.ValueKind == JsonValueKind.Object && callParams.TryGetProperty("arguments", out var argumentsElement))
        {
            if (argumentsElement.ValueKind != JsonValueKind.Object)
            {
                return BuildToolResultEnvelope(OrchestrationMcpToolService.ErrorResult("VALIDATION_FAILED", "Die Werkzeugargumente müssen ein JSON-Objekt sein.", false));
            }

            if (McpJsonUtilities.Utf8ByteCount(argumentsElement.GetRawText()) > McpJsonUtilities.MaximumToolPayloadBytes)
            {
                return BuildToolResultEnvelope(OrchestrationMcpToolService.ErrorResult("PAYLOAD_TOO_LARGE", "Die Werkzeugnutzlast überschreitet 1 MiB.", false));
            }

            if (McpJsonUtilities.GetDepth(argumentsElement) > McpJsonUtilities.MaximumJsonDepth)
            {
                return BuildToolResultEnvelope(OrchestrationMcpToolService.ErrorResult("PAYLOAD_TOO_LARGE", "Die Werkzeugnutzlast überschreitet die erlaubte JSON-Tiefe von 16.", false));
            }

            arguments = (JsonObject)McpJsonUtilities.ToNode(argumentsElement)!;
        }
        else
        {
            arguments = new JsonObject();
        }

        JsonNode? meta = null;
        if (callParams.ValueKind == JsonValueKind.Object && callParams.TryGetProperty("_meta", out var metaElement))
        {
            meta = McpJsonUtilities.ToNode(metaElement);
        }

        using var scope = _scopeFactory.CreateScope();
        var toolService = scope.ServiceProvider.GetRequiredService<OrchestrationMcpToolService>();
        var result = await toolService.ExecuteAsync(session, toolName, arguments, meta, CancellationToken.None);
        if (McpJsonUtilities.Utf8ByteCount(result.ToJsonString()) > McpJsonUtilities.MaximumToolPayloadBytes)
        {
            result = OrchestrationMcpToolService.ErrorResult("PAYLOAD_TOO_LARGE", "Das Werkzeughergebnis überschreitet 1 MiB.", false);
        }

        return BuildToolResultEnvelope(result);
    }

    private static object BuildToolResultEnvelope(JsonObject result)
    {
        var isError = result["ok"]?.GetValue<bool>() != true;
        return new
        {
            content = new object[]
            {
                new { type = "text", text = result.ToJsonString() },
            },
            structuredContent = JsonSerializer.Deserialize<object>(result.ToJsonString()),
            isError,
        };
    }

    private static object BuildDiscoverResult()
        => new Dictionary<string, object?>
        {
            ["resultType"] = "complete",
            ["supportedVersions"] = new[] { "2026-07-28" },
            ["capabilities"] = new Dictionary<string, object?> { ["tools"] = new Dictionary<string, object?>() },
            ["_meta"] = new Dictionary<string, object?>
            {
                ["io.modelcontextprotocol/serverInfo"] = new Dictionary<string, object?>
                {
                    ["name"] = "softwareschmiede-orchestration",
                    ["version"] = McpToolContract.Version,
                },
            },
            ["instructions"] = "Interner Orchestrierungs-MCP-Server der Softwareschmiede (loopback-only).",
            ["ttlMs"] = 0,
            ["cacheScope"] = "private",
        };

    private static object BuildInitializeResult(JsonElement root)
    {
        var requestedVersion = root.TryGetProperty("params", out var initializeParams)
            && initializeParams.TryGetProperty("protocolVersion", out var versionElement)
            && versionElement.ValueKind == JsonValueKind.String
                ? versionElement.GetString() ?? "2025-03-26"
                : "2025-03-26";
        return new
        {
            protocolVersion = requestedVersion,
            capabilities = new { tools = new { } },
            serverInfo = new { name = "softwareschmiede-orchestration", version = McpToolContract.Version },
            instructions = "Interner Orchestrierungs-MCP-Server der Softwareschmiede (Legacy-Fallback).",
        };
    }

    private static object BuildToolsListResult()
    {
        var tools = new JsonArray();
        foreach (var tool in McpToolContract.Tools)
        {
            tools.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = tool.CreateInputSchema(),
            });
        }

        return new { tools = JsonSerializer.Deserialize<object>(tools.ToJsonString()) };
    }

    private static async Task WriteTransportErrorAsync(HttpListenerContext context, JsonElement? id, string code, string message, HttpStatusCode statusCode)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            jsonrpc = "2.0",
            id = id is null || id.Value.ValueKind == JsonValueKind.Undefined ? null : JsonSerializer.Deserialize<object>(id.Value.GetRawText()),
            error = new
            {
                code = -32000,
                message,
                data = new { ok = false, error = new { code, message, retryable = false } },
            },
        });
        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = payload.Length;
        await context.Response.OutputStream.WriteAsync(payload);
        context.Response.Close();
    }

    private static void WriteJsonRpcPayload(HttpListenerContext context, JsonElement id, object? resultPayload, object? errorPayload)
    {
        var response = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.ValueKind == JsonValueKind.Undefined ? null : JsonSerializer.Deserialize<object>(id.GetRawText()),
        };
        if (errorPayload is not null)
        {
            response["error"] = errorPayload;
        }
        else
        {
            response["result"] = resultPayload;
        }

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

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop.Cancel();
        try { _listener.Stop(); } catch (Exception) { }
        try { _listener.Close(); } catch (Exception) { }
        try { _receiveLoop.Wait(TimeSpan.FromSeconds(2)); } catch (Exception) { }
        _stop.Dispose();
    }
}
