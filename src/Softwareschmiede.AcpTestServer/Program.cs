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
    => token is "exit" or "stderr-exit" or "handshake-error" or "no-permission" or "permission" or "happy" or "auth-required";

// Szenario-Datei (%TEMP%\acp-testserver-scenario.txt): Steuerkanal für E2E-Tests, die den Server
// über die echte Plugin-Kette starten. Positionsargumente und unbekannte Optionen werden seit der
// ACP-Parameterfilterung des Hosts nicht mehr durchgereicht (reale Agenten wie die Devin CLI
// lehnen sie mit clap-Fehler ab) — die Datei umgeht die Arg-Übergabe, ohne das Produktivverhalten
// zu verfälschen. Vorrang hat die explizite Umgebungsvariable der Integrationstests.
static string? ReadScenarioFile()
{
    try
    {
        var path = Path.Combine(Path.GetTempPath(), "acp-testserver-scenario.txt");
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }
    catch (IOException)
    {
        return null;
    }
}

var scenarioCandidate = Environment.GetEnvironmentVariable("ACP_TEST_SCENARIO")
    ?? ReadScenarioFile()
    ?? (args.Length > 0 && args[0] == "acp" ? (args.Length > 1 ? args[1] : null) : args.Length > 0 ? args[0] : null);
var scenario = IsKnownScenario(scenarioCandidate) ? scenarioCandidate! : "permission";
if (string.Equals(scenario, "exit", StringComparison.OrdinalIgnoreCase))
    return 2;
if (string.Equals(scenario, "stderr-exit", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("ACP_TEST_STDERR_DETAIL");
    return 4;
}

// Optionaler Beobachtungskanal für Tests: Ist ACP_TEST_PROMPT_LOG gesetzt, schreibt der Server je
// eingehendem session/prompt-Request eine Zeile mit dem Prompttext in die benannte Datei. Damit ist
// serverseitig nachweisbar, welche Prompts den Transport tatsächlich erreicht haben (z. B. dass ein
// vertragsseitig abgelehnter zweiter Prompt während eines Busy-Turns niemals beim Server ankam).
var promptLogPath = Environment.GetEnvironmentVariable("ACP_TEST_PROMPT_LOG");
var requestLogPath = Environment.GetEnvironmentVariable("ACP_TEST_REQUEST_LOG");
var expectedApiKey = Environment.GetEnvironmentVariable("ACP_TEST_EXPECTED_API_KEY");

void LogRawFrame(string line)
{
    if (string.IsNullOrWhiteSpace(requestLogPath))
        return;
    try
    {
        var safeLine = !string.IsNullOrEmpty(expectedApiKey)
            ? line.Replace(expectedApiKey, "[expected-api-key]", StringComparison.Ordinal)
            : line;
        File.AppendAllText(requestLogPath, safeLine + "\n");
    }
    catch (Exception)
    {
        // Der Beobachtungskanal ist Testdiagnose und darf den Serverablauf nie brechen.
    }
}

var loadSessionCapability = !string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_LOAD_CAPABILITY"), "false", StringComparison.OrdinalIgnoreCase);
var failSessionLoad = string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_LOAD_FAILURE"), "1", StringComparison.OrdinalIgnoreCase);
var protocolVersion = int.TryParse(Environment.GetEnvironmentVariable("ACP_TEST_PROTOCOL_VERSION"), out var configuredProtocolVersion)
    ? configuredProtocolVersion
    : 1;
var requiresAuthentication = string.Equals(scenario, "auth-required", StringComparison.OrdinalIgnoreCase);
var includeModes = string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_MODES"), "1", StringComparison.Ordinal);
var includeLoadModes = string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_LOAD_MODES"), "1", StringComparison.Ordinal);
// Modi-Simulation: Die Vorgabe bildet die reale Devin-CLI nach (accept-edits, smart, ask, plan,
// bypass) — inklusive des für die Orchestrierung verbindlichen Modus `smart`. Über
// ACP_TEST_AVAILABLE_MODES lässt sich die Menge für Positiv-/Negativtests gezielt verändern.
var availableModeIds = (Environment.GetEnvironmentVariable("ACP_TEST_AVAILABLE_MODES") ?? "accept-edits,smart,ask,plan,bypass")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var advertisedAuthMethodId = Environment.GetEnvironmentVariable("ACP_TEST_AUTH_METHOD_ID") ?? "test-auth";
var authMethods = string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_AUTH"), "1", StringComparison.Ordinal) || requiresAuthentication
    ? new object[] { new { id = advertisedAuthMethodId, name = "Testanmeldung" } }
    : Array.Empty<object>();
var authenticated = false;
// Nicht-interaktive `_meta.api_key`-Authentifizierung (Devin-Simulation): Der konfigurierbare
// Metafeldname (Vorgabe `api_key`, wie bei der Devin-Orchestrierung) bestimmt, welches Feld des
// `_meta`-Objekts als Secret interpretiert wird. Drei Stufen:
//  - Ohne weitere Steuerung verhält sich authenticate wie die interaktive Anmeldung (immer erfolgreich).
//  - Ist ACP_TEST_EXPECTED_API_KEY gesetzt und der Client präsentiert das Metafeld, muss der Wert
//    exakt passen — ein falsches Secret wird wie bei der echten CLI abgelehnt.
//  - ACP_TEST_REQUIRE_META_KEY=1 macht das Metafeld verbindlich (orchestrierte Nicht-Interaktivität):
//    Ein authenticate ohne nicht-leeres `_meta.<metaKey>` scheitert, statt still interaktiv durchzugehen.
var authMetaKeyName = Environment.GetEnvironmentVariable("ACP_TEST_AUTH_META_KEY") ?? "api_key";
var requireMetaKey = string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_REQUIRE_META_KEY"), "1", StringComparison.Ordinal);
var authLogPath = Environment.GetEnvironmentVariable("ACP_TEST_AUTH_LOG");
var authenticationDelayMilliseconds = int.TryParse(Environment.GetEnvironmentVariable("ACP_TEST_AUTH_DELAY_MS"), out var configuredAuthenticationDelay)
    ? configuredAuthenticationDelay
    : 0;

using var rawInput = Console.OpenStandardInput();
using var output = Console.OpenStandardOutput();

// Strikter BOM-Modus (ACP_TEST_STRICT_BOM=1): Echte ACP-Agenten wie die Devin CLI parsen NDJSON
// strikt und verwerfen eine führende UTF-8-BOM als Parse-Error. Der StreamReader unten ist dagegen
// implizit BOM-tolerant, sodass ein BOM-defekter Client sonst unbemerkt bliebe. Im Strict-Modus
// werden die ersten Bytes roh geprüft und der Server beendet sich bei BOM wie ein strikter Agent.
Stream input = rawInput;
if (string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_STRICT_BOM"), "1", StringComparison.Ordinal))
{
    var prefix = new List<byte>(3);
    var first = rawInput.ReadByte();
    if (first >= 0)
    {
        prefix.Add((byte)first);
        if (first == 0xEF)
        {
            var second = rawInput.ReadByte();
            if (second >= 0)
            {
                prefix.Add((byte)second);
                if (second == 0xBB)
                {
                    var third = rawInput.ReadByte();
                    if (third >= 0)
                        prefix.Add((byte)third);
                    if (third == 0xBF)
                    {
                        Console.Error.WriteLine("ACP_TEST_BOM_DETECTED");
                        return 5;
                    }
                }
            }
        }
    }
    input = new PrefixInputStream(prefix.ToArray(), rawInput);
}

using var reader = new StreamReader(input, Encoding.UTF8, false, 8192, leaveOpen: true);
await using var writer = new StreamWriter(output, new UTF8Encoding(false), 8192, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

string? sessionId = null;
var currentModeId = "accept-edits";
JsonElement? pendingPromptId = null;
string? pendingPromptText = null;
var nextServerRequestId = 9000;
var activePermissionId = 0;
var activeToolCallId = "tool-1";
var toolCallCounter = 1;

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
        LogRawFrame(line);
        var root = document.RootElement;
        var hasId = root.TryGetProperty("id", out var idElement);
        var hasMethod = root.TryGetProperty("method", out var methodElement) && methodElement.ValueKind == JsonValueKind.String;

        if (!hasMethod && hasId && pendingPromptId is not null && activePermissionId != 0
            && idElement.ValueKind == JsonValueKind.Number && idElement.GetInt32() == activePermissionId)
        {
            activePermissionId = 0;
            // ACP_TEST_FAILTOOL-Prompts schließen den Tool-Call bewusst mit "failed" ab, damit
            // E2E-Nachweise der semantischen Statusfarben (✗ ErrorBrush) möglich sind.
            var finalToolStatus = pendingPromptText is not null && pendingPromptText.StartsWith("ACP_TEST_FAILTOOL", StringComparison.Ordinal)
                ? "failed"
                : "completed";
            await SessionUpdateAsync(new { sessionUpdate = "tool_call_update", toolCallId = activeToolCallId, status = finalToolStatus });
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
                if (authenticationDelayMilliseconds > 0)
                    await Task.Delay(authenticationDelayMilliseconds);
                // `_meta.api_key`-Auswertung der nicht-interaktiven Devin-Anmeldung. Das Secret selbst
                // wird niemals protokolliert — der Beobachtungskanal schreibt nur methodId, Präsenz
                // und den Vergleichsausgang, nicht den Schlüsselwert.
                string? presentedMetaKey = null;
                var metaKeyPresent = false;
                if (parameters.ValueKind == JsonValueKind.Object
                    && parameters.TryGetProperty("_meta", out var metaElement)
                    && metaElement.ValueKind == JsonValueKind.Object
                    && metaElement.TryGetProperty(authMetaKeyName, out var metaKeyElement)
                    && metaKeyElement.ValueKind == JsonValueKind.String)
                {
                    presentedMetaKey = metaKeyElement.GetString();
                    metaKeyPresent = !string.IsNullOrEmpty(presentedMetaKey);
                }
                var metaKeyMatches = metaKeyPresent
                    && !string.IsNullOrEmpty(expectedApiKey)
                    && string.Equals(presentedMetaKey, expectedApiKey, StringComparison.Ordinal);
                if (requireMetaKey && !metaKeyPresent)
                {
                    await RespondErrorAsync(idElement, -32602, "missing non-interactive api key in _meta");
                    break;
                }
                if (metaKeyPresent && !string.IsNullOrEmpty(expectedApiKey) && !metaKeyMatches)
                {
                    await RespondErrorAsync(idElement, -32000, "invalid api key");
                    break;
                }
                authenticated = true;
                if (!string.IsNullOrWhiteSpace(authLogPath))
                {
                    try
                    {
                        var observedMethodId = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("methodId", out var authMethodElement)
                            ? authMethodElement.GetString() ?? "<none>"
                            : "<none>";
                        File.AppendAllText(authLogPath,
                            $"authenticate methodId={observedMethodId} metaKeyPresent={(metaKeyPresent ? 1 : 0)} metaKeyMatches={(metaKeyMatches ? 1 : 0)}\n");
                    }
                    catch (Exception)
                    {
                        // Der Beobachtungskanal ist Testdiagnose und darf den Serverablauf nie brechen.
                    }
                }
                await RespondAsync(idElement, new { });
                break;
            case "session/new":
                if (requiresAuthentication && !authenticated)
                {
                    await RespondErrorAsync(idElement, -32000, "auth_required");
                    break;
                }
                sessionId = "acp-test-session-1";
                object sessionNewResult = includeModes
                    ? new
                    {
                        sessionId,
                        modes = new
                        {
                            currentModeId,
                            availableModes = availableModeIds.Select(id => new { id, name = id }).ToArray(),
                        },
                    }
                    : new { sessionId };
                await RespondAsync(idElement, sessionNewResult);
                break;
            case "session/set_mode":
                var requestedModeId = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("modeId", out var modeIdElement)
                    ? modeIdElement.GetString()
                    : null;
                if (!availableModeIds.Contains(requestedModeId, StringComparer.Ordinal))
                {
                    await RespondErrorAsync(idElement, -32602, "unknown mode");
                    break;
                }
                currentModeId = requestedModeId;
                await RespondAsync(idElement, new { });
                var reportedModeId = Environment.GetEnvironmentVariable("ACP_TEST_MODE_UPDATE_OVERRIDE") ?? currentModeId;
                await SessionUpdateAsync(new { sessionUpdate = "current_mode_update", currentModeId = reportedModeId });
                break;
            case "session/load":
                if (requiresAuthentication && !authenticated)
                {
                    await RespondErrorAsync(idElement, -32000, "auth_required");
                    break;
                }
                if (failSessionLoad)
                {
                    await RespondErrorAsync(idElement, -32001, "session not found");
                    break;
                }
                sessionId = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("sessionId", out var requestedId)
                    ? requestedId.GetString() ?? "acp-test-session-1"
                    : "acp-test-session-1";
                // ACP v1: LoadSessionResponse enthält keine sessionId — sie ist dem Client
                // bereits aus dem session/load-Request bekannt. Für Mode-Validierungstests kann
                // der Server optional dieselbe Mode-Struktur wie session/new liefern.
                object loadResult = includeLoadModes
                    ? new
                    {
                        modes = new
                        {
                            currentModeId,
                            availableModes = availableModeIds.Select(id => new { id, name = id }).ToArray(),
                        },
                    }
                    : new { };
                await RespondAsync(idElement, loadResult);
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
                if (!string.IsNullOrWhiteSpace(promptLogPath))
                {
                    try
                    {
                        File.AppendAllText(promptLogPath, promptText.ReplaceLineEndings(" ") + "\n");
                    }
                    catch (Exception)
                    {
                        // Der Beobachtungskanal ist Testdiagnose und darf den Serverablauf nie brechen.
                    }
                }
                if (promptText.StartsWith("ACP_TEST_BUSY:", StringComparison.Ordinal))
                    await Task.Delay(2500);
                await SessionUpdateAsync(new { sessionUpdate = "user_message_chunk", content = new { type = "text", text = promptText } });
                await SessionUpdateAsync(new { sessionUpdate = "agent_thought_chunk", content = new { type = "text", text = "ACP_TEST_THOUGHT" } });
                await SessionUpdateAsync(new { sessionUpdate = "plan", entries = new object[] { new { content = "ACP_TEST_PLAN_STEP", priority = "medium", status = "in_progress" } } });
                activeToolCallId = $"tool-{toolCallCounter++}";
                await SessionUpdateAsync(new { sessionUpdate = "tool_call", toolCallId = activeToolCallId, title = "ACP_TEST_TOOL", status = "running", kind = "execute" });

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
                            toolCall = new { toolCallId = activeToolCallId, title = "ACP_TEST_PERMISSION" },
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
                    await SessionUpdateAsync(new { sessionUpdate = "tool_call_update", toolCallId = activeToolCallId, status = "completed" });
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

/// <summary>Lesestream, der zuerst bereits vorgelesene Prefix-Bytes und danach den zugrunde
/// liegenden Stream liefert — für die BOM-Prüfung ohne Datenverlust am Streamanfang.</summary>
internal sealed class PrefixInputStream : Stream
{
    private readonly byte[] _prefix;
    private readonly Stream _inner;
    private int _prefixOffset;

    public PrefixInputStream(byte[] prefix, Stream inner)
    {
        _prefix = prefix;
        _inner = inner;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_prefixOffset < _prefix.Length)
        {
            var available = Math.Min(count, _prefix.Length - _prefixOffset);
            Array.Copy(_prefix, _prefixOffset, buffer, offset, available);
            _prefixOffset += available;
            return available;
        }
        return _inner.Read(buffer, offset, count);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_prefixOffset < _prefix.Length)
        {
            var available = Math.Min(buffer.Length, _prefix.Length - _prefixOffset);
            _prefix.AsMemory(_prefixOffset, available).CopyTo(buffer);
            _prefixOffset += available;
            return available;
        }
        return await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
