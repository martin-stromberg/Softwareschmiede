using System.Text;
using System.Text.Json;

if (args.Length > 0 && args[0] is "--version" or "-v")
{
    Console.WriteLine("acp-test-server 3000.11.0");
    return 0;
}
if (args.Length > 0 && args[0] is "--help" or "-h")
{
    Console.WriteLine("acp-test-server: kontrollierter NDJSON-ACP-Testserver");
    return 0;
}

// Szenario-Auflösung: explizit bekannte Token werden als Szenario interpretiert; unbekannte
// Token (z. B. echte CLI-Parameter wie "--permission-mode", die aus der Host-Konfiguration in die
// ACP-Argumente gelangen) fallen auf das Standardszenario "permission" zurück, statt stillschweigend
// den Berechtigungsfluss zu deaktivieren.
static bool IsKnownScenario(string? token)
    => token is "exit" or "stderr-exit" or "handshake-error" or "no-permission" or "permission" or "happy";

var scenarioCandidate = Environment.GetEnvironmentVariable("ACP_TEST_SCENARIO")
    ?? (args.Length > 0 && args[0] == "acp" ? (args.Length > 1 ? args[1] : null) : args.Length > 0 ? args[0] : null);
var scenario = IsKnownScenario(scenarioCandidate) ? scenarioCandidate! : "permission";
if (string.Equals(scenario, "exit", StringComparison.OrdinalIgnoreCase))
    return 2;
if (string.Equals(scenario, "stderr-exit", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("ACP_TEST_STDERR_DETAIL");
    return 4;
}

var loadSessionCapability = !string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_LOAD_CAPABILITY"), "false", StringComparison.OrdinalIgnoreCase);
var protocolVersion = int.TryParse(Environment.GetEnvironmentVariable("ACP_TEST_PROTOCOL_VERSION"), out var configuredProtocolVersion)
    ? configuredProtocolVersion
    : 1;
var authMethods = string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_AUTH"), "1", StringComparison.Ordinal)
    ? new object[] { new { id = "test-auth", name = "Testanmeldung" } }
    : Array.Empty<object>();

using var input = Console.OpenStandardInput();
using var output = Console.OpenStandardOutput();
using var reader = new StreamReader(input, Encoding.UTF8, false, 8192, leaveOpen: true);
await using var writer = new StreamWriter(output, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

string? sessionId = null;
JsonElement? pendingPromptId = null;
string? pendingPromptText = null;
var nextServerRequestId = 9000;
var activePermissionId = 0;

async Task WriteAsync(object message)
{
    var json = JsonSerializer.Serialize(message);
    await writer.WriteLineAsync(json);
    await writer.FlushAsync();
}

static JsonElement Clone(JsonElement element) => JsonDocument.Parse(element.GetRawText()).RootElement;

async Task RespondAsync(JsonElement id, object? result)
    => await WriteAsync(new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = Clone(id), ["result"] = result });

async Task RespondErrorAsync(JsonElement id, int code, string message)
    => await WriteAsync(new Dictionary<string, object?>
    {
        ["jsonrpc"] = "2.0",
        ["id"] = Clone(id),
        ["error"] = new Dictionary<string, object?> { ["code"] = code, ["message"] = message },
    });

async Task NotifyAsync(string method, object parameters)
    => await WriteAsync(new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

async Task SessionUpdateAsync(object update)
    => await NotifyAsync("session/update", new { sessionId, update });

async Task FinishPromptAsync(string stopReason)
{
    if (pendingPromptId is not { } id)
        return;
    await SessionUpdateAsync(new
    {
        sessionUpdate = "agent_message_chunk",
        content = new { type = "text", text = $"ACP_TEST_DONE: {pendingPromptText}" },
    });
    await RespondAsync(id, new { stopReason });
    pendingPromptId = null;
    pendingPromptText = null;
}

while (await reader.ReadLineAsync() is { } line)
{
    if (string.IsNullOrWhiteSpace(line))
        continue;
    if (string.Equals(scenario, "handshake-error", StringComparison.OrdinalIgnoreCase))
    {
        await writer.WriteLineAsync("this-is-not-json");
        return 3;
    }

    JsonDocument document;
    try { document = JsonDocument.Parse(line); }
    catch (JsonException) { continue; }

    using (document)
    {
        var root = document.RootElement;
        var hasId = root.TryGetProperty("id", out var idElement);
        var hasMethod = root.TryGetProperty("method", out var methodElement) && methodElement.ValueKind == JsonValueKind.String;

        if (!hasMethod && hasId && pendingPromptId is not null && activePermissionId != 0
            && idElement.ValueKind == JsonValueKind.Number && idElement.GetInt32() == activePermissionId)
        {
            activePermissionId = 0;
            await SessionUpdateAsync(new { sessionUpdate = "tool_call_update", toolCallId = "tool-1", status = "completed" });
            await FinishPromptAsync("end_turn");
            continue;
        }

        if (!hasMethod)
            continue;

        var method = methodElement.GetString()!;
        var parameters = root.TryGetProperty("params", out var parameterElement) ? parameterElement : default;

        if (!hasId)
        {
            if (method == "session/cancel")
                await FinishPromptAsync("cancelled");
            continue;
        }

        switch (method)
        {
            case "initialize":
                await RespondAsync(idElement, new
                {
                    protocolVersion,
                    agentInfo = new { name = "Devin CLI", version = "3000.11.0" },
                    agentCapabilities = new { loadSession = loadSessionCapability },
                    authMethods,
                });
                break;
            case "authenticate":
                await RespondAsync(idElement, new { });
                break;
            case "session/new":
                sessionId = "acp-test-session-1";
                await RespondAsync(idElement, new { sessionId });
                break;
            case "session/load":
                sessionId = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("sessionId", out var requestedId)
                    ? requestedId.GetString() ?? "acp-test-session-1"
                    : "acp-test-session-1";
                // ACP v1: LoadSessionResponse enthält keine sessionId — sie ist dem Client
                // bereits aus dem session/load-Request bekannt.
                await RespondAsync(idElement, new { });
                break;
            case "session/prompt":
                var promptText = string.Empty;
                if (parameters.ValueKind == JsonValueKind.Object
                    && parameters.TryGetProperty("prompt", out var promptElement)
                    && promptElement.ValueKind == JsonValueKind.Array
                    && promptElement.GetArrayLength() > 0)
                {
                    var first = promptElement[0];
                    promptText = first.ValueKind == JsonValueKind.Object && first.TryGetProperty("text", out var textElement)
                        ? textElement.GetString() ?? string.Empty
                        : string.Empty;
                }

                pendingPromptId = Clone(idElement);
                pendingPromptText = promptText;
                await SessionUpdateAsync(new { sessionUpdate = "user_message_chunk", content = new { type = "text", text = promptText } });
                await SessionUpdateAsync(new { sessionUpdate = "agent_thought_chunk", content = new { type = "text", text = "ACP_TEST_THOUGHT" } });
                await SessionUpdateAsync(new { sessionUpdate = "plan", entries = new object[] { new { content = "ACP_TEST_PLAN_STEP", priority = "medium", status = "in_progress" } } });
                await SessionUpdateAsync(new { sessionUpdate = "tool_call", toolCallId = "tool-1", title = "ACP_TEST_TOOL", status = "running", kind = "execute" });

                if (string.Equals(scenario, "permission", StringComparison.OrdinalIgnoreCase) || string.Equals(scenario, "happy", StringComparison.OrdinalIgnoreCase))
                {
                    activePermissionId = nextServerRequestId++;
                    await WriteAsync(new Dictionary<string, object?>
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = activePermissionId,
                        ["method"] = "session/request_permission",
                        ["params"] = new
                        {
                            sessionId,
                            toolCall = new { toolCallId = "tool-1", title = "ACP_TEST_PERMISSION" },
                            options = new object[]
                            {
                                new { optionId = "allow_once", name = "Einmal erlauben", kind = "allow_once" },
                                new { optionId = "reject_once", name = "Ablehnen", kind = "reject_once" },
                            },
                        },
                    });
                }
                else
                {
                    await SessionUpdateAsync(new { sessionUpdate = "tool_call_update", toolCallId = "tool-1", status = "completed" });
                    await FinishPromptAsync("end_turn");
                }
                break;
            default:
                await RespondErrorAsync(idElement, -32601, $"Methode '{method}' ist nicht implementiert.");
                break;
        }
    }
}

return 0;
