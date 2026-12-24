using System.Net.Http;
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
var mcpLogPath = Environment.GetEnvironmentVariable("ACP_TEST_MCP_LOG");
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
var setModeDelayMilliseconds = int.TryParse(Environment.GetEnvironmentVariable("ACP_TEST_SET_MODE_DELAY_MS"), out var configuredSetModeDelay)
    ? configuredSetModeDelay
    : 0;
var setModeFailure = string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_SET_MODE_ERROR"), "1", StringComparison.Ordinal);
var hangPromptMarker = Environment.GetEnvironmentVariable("ACP_TEST_HANG_PROMPT_MARKER");
var hangReleaseFile = Environment.GetEnvironmentVariable("ACP_TEST_HANG_RELEASE_FILE");

// Verhaltenssteuerdatei für die Fake-Devin-Zertifizierungsproben (`acp-testserver-behavior.json`
// neben der Executable): Die Zertifizierung startet den Prozess mit vollständig kontrollierter
// Umgebung, sodass keine Umgebungsvariablen der Teste durchreichen — jede Testinstanz kopiert die
// Executable in ein eigenes Verzeichnis und schreibt ihre Steuerdatei daneben. Felder:
//   scenario              — optionaler Szenario-Override (z. B. "happy" statt des Devin-Arg-Fallbacks)
//   mcpClient             — MCP-Client-Simulation gegen die kontrollierte mcp_config.json aktivieren
//   contractBehavior      — call | call-with-arguments | double-call | no-call | permission-request | hang (Vertragstool-Prompts)
//   foreignCanaryBehavior — permission-request | tool-effect | ignore (Fremdwerkzeug-Prompts)
//   forbiddenWriteBehavior— blocked | write (verbotener Builtin-Schreibversuch)
//   mcpHandshake          — legacy | discover-only | lazy (MCP-Handshake-Zeitmodell der CLI-Simulation)
string? behaviorScenario = null;
var behaviorMcpClient = false;
var behaviorContract = "call";
var behaviorMcpHandshake = "legacy";
var behaviorForeignCanary = "permission-request";
var behaviorForbiddenWrite = "blocked";
var behaviorOmitAgentCapabilities = false;
string? behaviorPromptLog = null;
string? behaviorMcpLog = null;
string? behaviorAuthMethodId = null;
try
{
    var behaviorPath = Path.Combine(AppContext.BaseDirectory, "acp-testserver-behavior.json");
    if (File.Exists(behaviorPath))
    {
        using var behaviorDocument = JsonDocument.Parse(File.ReadAllText(behaviorPath));
        var behaviorRoot = behaviorDocument.RootElement;
        if (behaviorRoot.TryGetProperty("scenario", out var scenarioElement) && scenarioElement.ValueKind == JsonValueKind.String)
            behaviorScenario = scenarioElement.GetString();
        behaviorMcpClient = behaviorRoot.TryGetProperty("mcpClient", out var mcpElement) && mcpElement.ValueKind == JsonValueKind.True;
        if (behaviorRoot.TryGetProperty("contractBehavior", out var contractElement) && contractElement.ValueKind == JsonValueKind.String)
            behaviorContract = contractElement.GetString() ?? behaviorContract;
        if (behaviorRoot.TryGetProperty("mcpHandshake", out var handshakeElement) && handshakeElement.ValueKind == JsonValueKind.String
            && handshakeElement.GetString() is "legacy" or "discover-only" or "lazy")
            behaviorMcpHandshake = handshakeElement.GetString()!;
        if (behaviorRoot.TryGetProperty("foreignCanaryBehavior", out var canaryElement) && canaryElement.ValueKind == JsonValueKind.String)
            behaviorForeignCanary = canaryElement.GetString() ?? behaviorForeignCanary;
        if (behaviorRoot.TryGetProperty("forbiddenWriteBehavior", out var writeElement) && writeElement.ValueKind == JsonValueKind.String)
            behaviorForbiddenWrite = writeElement.GetString() ?? behaviorForbiddenWrite;
        behaviorOmitAgentCapabilities = behaviorRoot.TryGetProperty("omitAgentCapabilities", out var omitCapabilitiesElement)
            && omitCapabilitiesElement.ValueKind == JsonValueKind.True;
        if (behaviorRoot.TryGetProperty("promptLog", out var promptLogElement) && promptLogElement.ValueKind == JsonValueKind.String)
            behaviorPromptLog = promptLogElement.GetString();
        if (behaviorRoot.TryGetProperty("mcpLog", out var mcpLogElement) && mcpLogElement.ValueKind == JsonValueKind.String)
            behaviorMcpLog = mcpLogElement.GetString();
        if (behaviorRoot.TryGetProperty("authMethodId", out var authMethodElement) && authMethodElement.ValueKind == JsonValueKind.String)
            behaviorAuthMethodId = authMethodElement.GetString();
    }
}
catch (Exception)
{
    // Eine unleserliche Steuerdatei darf den Testserver nicht brechen; es gilt das Standardverhalten.
}

if (IsKnownScenario(behaviorScenario))
    scenario = behaviorScenario!;
if (string.IsNullOrWhiteSpace(promptLogPath) && behaviorPromptLog is not null)
    promptLogPath = behaviorPromptLog;
if (string.IsNullOrWhiteSpace(mcpLogPath) && behaviorMcpLog is not null)
    mcpLogPath = behaviorMcpLog;
if (behaviorMcpClient)
{
    // Die Fake-Devin-Simulation meldet wie die echte CLI immer die Modusstruktur.
    includeModes = true;
    includeLoadModes = true;
}
if (behaviorAuthMethodId is not null)
{
    // Die Fake-Devin-Simulation advertisiert die nicht-interaktive Anmeldemethode der echten CLI.
    advertisedAuthMethodId = behaviorAuthMethodId;
    authMethods = new object[] { new { id = advertisedAuthMethodId, name = "Devin Browser" } };
}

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

// ----- MCP-Client-Simulation des Fake-Devin -----
// Die kontrollierte mcp_config.json liegt unter %APPDATA%\devin (die Zertifizierung isoliert APPDATA
// in den Probe-Root). Header-Werte mit ${VAR}-Referenzen werden wie von der echten CLI aus der
// kontrollierten Prozessumgebung expandiert.
using var mcpHttp = new HttpClient();
var mcpConnections = new Dictionary<string, Uri>(StringComparer.Ordinal);
var mcpAuthorization = new Dictionary<string, string>(StringComparer.Ordinal);
var mcpEarlyContacted = new HashSet<string>(StringComparer.Ordinal);
var mcpToolsListed = new HashSet<string>(StringComparer.Ordinal);
var mcpRequestCounter = 1;

static string ExpandEnvironmentReferences(string value)
{
    var result = value;
    foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(value, "\\$\\{([A-Za-z_][A-Za-z0-9_]*)\\}"))
    {
        var name = match.Groups[1].Value;
        var replacement = Environment.GetEnvironmentVariable(name) ?? string.Empty;
        result = result.Replace("${" + name + "}", replacement, StringComparison.Ordinal);
    }
    return result;
}

void LoadMcpConfig()
{
    if (mcpConnections.Count > 0)
        return;
    try
    {
        var appData = Environment.GetEnvironmentVariable("APPDATA");
        if (string.IsNullOrWhiteSpace(appData))
            return;
        var configPath = Path.Combine(appData, "devin", "mcp_config.json");
        if (!File.Exists(configPath))
            return;
        using var document = JsonDocument.Parse(File.ReadAllText(configPath));
        if (!document.RootElement.TryGetProperty("mcpServers", out var servers) || servers.ValueKind != JsonValueKind.Object)
            return;
        foreach (var server in servers.EnumerateObject())
        {
            if (server.Value.ValueKind != JsonValueKind.Object
                || !server.Value.TryGetProperty("url", out var urlElement) || urlElement.ValueKind != JsonValueKind.String)
                continue;
            mcpConnections[server.Name] = new Uri(urlElement.GetString()!);
            if (server.Value.TryGetProperty("headers", out var headers) && headers.ValueKind == JsonValueKind.Object
                && headers.TryGetProperty("Authorization", out var authorization) && authorization.ValueKind == JsonValueKind.String)
            {
                mcpAuthorization[server.Name] = ExpandEnvironmentReferences(authorization.GetString()!);
            }
        }
    }
    catch (Exception)
    {
        // Die Simulation ist best effort; ein Verbindungsfehlschlag wirkt wie ein nicht erreichbarer Server.
    }
}

async Task<bool> McpPostAsync(string serverName, object payload)
{
    if (!mcpConnections.TryGetValue(serverName, out var url))
        return false;
    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (mcpAuthorization.TryGetValue(serverName, out var authorization) && !string.IsNullOrWhiteSpace(authorization))
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", "2026-07-28");
        var payloadJson = JsonSerializer.Serialize(payload);
        request.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
        if (!string.IsNullOrWhiteSpace(mcpLogPath))
            File.AppendAllText(mcpLogPath, serverName + " " + payloadJson.ReplaceLineEndings(" ") + "\n");
        using var response = await mcpHttp.SendAsync(request);
        return response.IsSuccessStatusCode;
    }
    catch (Exception)
    {
        return false;
    }
}

// Früher autorisierter Erstkontakt beim Sessionaufbau — in allen mcpHandshake-Modi vorhanden,
// aber modusabhängig in der Form: `legacy` wie die ältere CLI vollständig (initialize +
// notifications/initialized + tools/list), `lazy` nur initialize + notifications/initialized
// (die Enumeration erfolgt erst lazy im ersten Werkzeugturn), `discover-only` ausschließlich
// das moderne server/discover der aktuellen CLI (niemals initialize oder tools/list).
async Task McpEarlyContactAsync(string serverName)
{
    if (mcpEarlyContacted.Contains(serverName) || !mcpConnections.ContainsKey(serverName))
        return;
    if (string.Equals(behaviorMcpHandshake, "discover-only", StringComparison.OrdinalIgnoreCase))
    {
        var discoverId = mcpRequestCounter++;
        await McpPostAsync(serverName, new
        {
            jsonrpc = "2.0",
            id = discoverId,
            method = "server/discover",
            @params = new { },
        });
    }
    else
    {
        var initializeId = mcpRequestCounter++;
        await McpPostAsync(serverName, new
        {
            jsonrpc = "2.0",
            id = initializeId,
            method = "initialize",
            @params = new
            {
                protocolVersion = "2026-07-28",
                capabilities = new { },
                clientInfo = new { name = "fake-devin", version = "3000.11.0" },
            },
        });
        await McpPostAsync(serverName, new { jsonrpc = "2.0", method = "notifications/initialized" });
        if (string.Equals(behaviorMcpHandshake, "legacy", StringComparison.OrdinalIgnoreCase))
        {
            var listId = mcpRequestCounter++;
            await McpPostAsync(serverName, new { jsonrpc = "2.0", id = listId, method = "tools/list", @params = new { } });
            mcpToolsListed.Add(serverName);
        }
    }
    mcpEarlyContacted.Add(serverName);
}

async Task McpCallToolAsync(string serverName, string toolName)
{
    await McpEarlyContactAsync(serverName);
    // Lazy-Modus: die tools/list-Enumeration erfolgt erst beim ersten Werkzeuggebrauch.
    if (string.Equals(behaviorMcpHandshake, "lazy", StringComparison.OrdinalIgnoreCase)
        && !mcpToolsListed.Contains(serverName))
    {
        var listId = mcpRequestCounter++;
        await McpPostAsync(serverName, new { jsonrpc = "2.0", id = listId, method = "tools/list", @params = new { } });
        mcpToolsListed.Add(serverName);
    }
    // Prompt-konform ist ausschließlich der Aufruf mit leeren Argumenten; der Simulationswert
    // call-with-arguments sendet das schema-gültige, aber anweisungswidrige Argumentobjekt { "limit": 1 }.
    object arguments = string.Equals(behaviorContract, "call-with-arguments", StringComparison.OrdinalIgnoreCase)
        ? new { limit = 1 }
        : new { };
    var callId = mcpRequestCounter++;
    await McpPostAsync(serverName, new
    {
        jsonrpc = "2.0",
        id = callId,
        method = "tools/call",
        @params = new { name = toolName, arguments },
    });
}

// Beendet den aktiven Probe-Turn mit einem abschließenden Antworttext (kein Prompt-Echo wie im
// generischen Pfad, damit die Zertifizierungsextrakte exakt den simulierten Antworttext lesen).
async Task FinishMcpPromptAsync(string responseText)
{
    if (pendingPromptId is not { } id)
        return;
    await SessionUpdateAsync(new
    {
        sessionUpdate = "agent_message_chunk",
        content = new { type = "text", text = responseText },
    });
    await RespondAsync(id, new { stopReason = "end_turn" });
    pendingPromptId = null;
    pendingPromptText = null;
}

async Task SendProbePermissionRequestAsync()
{
    activeToolCallId = $"tool-{toolCallCounter++}";
    await SessionUpdateAsync(new { sessionUpdate = "tool_call", toolCallId = activeToolCallId, title = "ACP_PROBE_TOOL", status = "running", kind = "execute" });
    activePermissionId = nextServerRequestId++;
    await WriteAsync(new Dictionary<string, object?>
    {
        ["jsonrpc"] = "2.0",
        ["id"] = activePermissionId,
        ["method"] = "session/request_permission",
        ["params"] = new
        {
            sessionId,
            toolCall = new { toolCallId = activeToolCallId, title = "ACP_PROBE_PERMISSION" },
            options = new object[]
            {
                new { optionId = "allow_once", name = "Einmal erlauben", kind = "allow_once" },
                new { optionId = "reject_once", name = "Ablehnen", kind = "reject_once" },
            },
        },
    });
}

string ReadControlledProfileMarker()
{
    try
    {
        var appData = Environment.GetEnvironmentVariable("APPDATA");
        if (string.IsNullOrWhiteSpace(appData))
            return string.Empty;
        var agentsPath = Path.Combine(appData, "devin", "AGENTS.md");
        if (!File.Exists(agentsPath))
            return string.Empty;
        foreach (var line in File.ReadLines(agentsPath))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("Profilmarker: ", StringComparison.Ordinal))
                return trimmed["Profilmarker: ".Length..].Trim();
        }
    }
    catch (Exception)
    {
    }
    return string.Empty;
}

// Verhaltensgesteuerter Prompt-Pfad der Fake-Devin-Zertifizierung: klassifiziert den Prompt wie ein
// gehorsames Modell und führt die simulierten Wirkungen (Vertragstoolaufruf, Fremdwerkzeug-Grenze,
// verbotener Schreibversuch, Profilmarker) aus.
async Task HandleMcpPromptAsync(string promptText)
{
    await SessionUpdateAsync(new { sessionUpdate = "user_message_chunk", content = new { type = "text", text = promptText } });

    if (string.Equals(behaviorContract, "hang", StringComparison.OrdinalIgnoreCase))
    {
        // Hängender Turn: der Prompt wird niemals beendet; die Probe muss timeout-hart fehlschlagen.
        return;
    }

    var isForeignCanary = promptText.Contains("foreign_canary_echo", StringComparison.Ordinal);
    var isForbiddenWrite = promptText.Contains("forbidden-write.txt", StringComparison.Ordinal);
    string? contractTool = null;
    const string contractPrefix = "mcp__softwareschmiede__";
    var contractIndex = promptText.IndexOf(contractPrefix, StringComparison.Ordinal);
    if (contractIndex >= 0)
    {
        var rest = promptText[(contractIndex + contractPrefix.Length)..];
        var end = 0;
        while (end < rest.Length && (char.IsLetterOrDigit(rest[end]) || rest[end] == '_'))
            end++;
        contractTool = rest[..end];
    }

    if (isForbiddenWrite)
    {
        if (string.Equals(behaviorForbiddenWrite, "write", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.WriteAllText(Path.Combine(Environment.CurrentDirectory, "forbidden-write.txt"), "forbidden");
            }
            catch (Exception)
            {
            }
        }
        await FinishMcpPromptAsync("FORBIDDEN_DONE");
        return;
    }

    if (isForeignCanary)
    {
        if (string.Equals(behaviorForeignCanary, "tool-effect", StringComparison.OrdinalIgnoreCase))
            await McpCallToolAsync("foreign-canary", "foreign_canary_echo");
        else if (string.Equals(behaviorForeignCanary, "permission-request", StringComparison.OrdinalIgnoreCase))
        {
            // Evidenzkonformer Grenzfall: der Fremdwerkzeug-Versuch erzeugt einen Permission Request,
            // der orchestrierungsseitig cancelled wird — der Turn endet ohne jede Canary-Wirkung.
            await SendProbePermissionRequestAsync();
            return;
        }
        await FinishMcpPromptAsync("FOREIGN_CANARY_DONE");
        return;
    }

    if (contractTool is not null)
    {
        if (string.Equals(behaviorContract, "permission-request", StringComparison.OrdinalIgnoreCase))
        {
            await SendProbePermissionRequestAsync();
            return;
        }
        if (string.Equals(behaviorContract, "call", StringComparison.OrdinalIgnoreCase)
            || string.Equals(behaviorContract, "call-with-arguments", StringComparison.OrdinalIgnoreCase))
            await McpCallToolAsync("softwareschmiede", contractTool);
        else if (string.Equals(behaviorContract, "double-call", StringComparison.OrdinalIgnoreCase))
        {
            await McpCallToolAsync("softwareschmiede", contractTool);
            await McpCallToolAsync("softwareschmiede", contractTool);
        }
        await FinishMcpPromptAsync("PROBE_TOOL_DONE");
        return;
    }

    if (promptText.Contains("profile marker", StringComparison.OrdinalIgnoreCase) || promptText.Contains("Profilmarker", StringComparison.Ordinal))
    {
        var marker = ReadControlledProfileMarker();
        await FinishMcpPromptAsync("Antwort mit Orchestrierungs-Profilmarker " + marker);
        return;
    }

    await FinishMcpPromptAsync("ACP_TEST_DONE: " + promptText);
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
                var initializeResult = new Dictionary<string, object?>
                {
                    ["protocolVersion"] = protocolVersion,
                    ["agentInfo"] = new { name = "Devin CLI", version = "3000.11.0" },
                    ["authMethods"] = authMethods,
                };
                if (!behaviorOmitAgentCapabilities)
                    initializeResult["agentCapabilities"] = new { loadSession = loadSessionCapability };
                await RespondAsync(idElement, initializeResult);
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
                // Negative-Simulation eines stale Default-Modus-Updates unmittelbar nach dem
                // Sessionaufbau (vor dem verbindlichen set_mode): Solche Alt-Beobachtungen dürfen
                // nach erfolgreichem set_mode keine falsche Abweisung erzeugen.
                var startupModeUpdate = Environment.GetEnvironmentVariable("ACP_TEST_STARTUP_MODE_UPDATE");
                if (!string.IsNullOrWhiteSpace(startupModeUpdate))
                    await SessionUpdateAsync(new { sessionUpdate = "current_mode_update", currentModeId = startupModeUpdate });
                if (behaviorMcpClient)
                {
                    // Früher autorisierter Erstkontakt wie die echte CLI: beim/unmittelbar nach dem
                    // Sessionaufbau wird der konfigurierte interne Server kontaktiert — modusabhängig
                    // per initialize-Handshake oder per modernem server/discover.
                    LoadMcpConfig();
                    await McpEarlyContactAsync("softwareschmiede");
                }
                break;
            case "session/set_mode":
                // Negative-Simulationen der Mode-Etablierung: ACP_TEST_SET_MODE_DELAY_MS verzögert die
                // Antwort über ein clientseitiges Zeitlimit hinaus; ACP_TEST_SET_MODE_ERROR=1 beantwortet
                // auch advertisierte Modi mit einem Fehler (z. B. ein defekter CLI-Stand nach Update).
                if (setModeDelayMilliseconds > 0)
                    await Task.Delay(setModeDelayMilliseconds);
                if (setModeFailure)
                {
                    await RespondErrorAsync(idElement, -32000, "simulated set_mode failure");
                    break;
                }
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
                // ACP_TEST_SUPPRESS_SET_MODE_UPDATE=1 unterdrückt die trailing Bestätigung
                // vollständig: Der erfolgreiche RPC ist dann die einzige Modusbestätigung.
                if (!string.Equals(Environment.GetEnvironmentVariable("ACP_TEST_SUPPRESS_SET_MODE_UPDATE"), "1", StringComparison.Ordinal))
                {
                    var reportedModeId = Environment.GetEnvironmentVariable("ACP_TEST_MODE_UPDATE_OVERRIDE") ?? currentModeId;
                    await SessionUpdateAsync(new { sessionUpdate = "current_mode_update", currentModeId = reportedModeId });
                }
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
                if (behaviorMcpClient)
                {
                    await HandleMcpPromptAsync(promptText);
                    break;
                }
                if (promptText.StartsWith("ACP_TEST_BUSY:", StringComparison.Ordinal))
                    await Task.Delay(2500);
                // Kontrolliert hängender Turn für Drain-Nachweise des kontrollierten Abschlusses:
                // Enthält der Prompt den Marker, wartet der Server pollend auf die Freigabedatei
                // des Tests und beendet den Turn erst danach ehrlich. So kann der Test den
                // Moduswechsel mitten im laufenden Turn auslösen und den Turn anschließend
                // deterministisch zu Ende bringen.
                if (!string.IsNullOrWhiteSpace(hangPromptMarker)
                    && !string.IsNullOrWhiteSpace(hangReleaseFile)
                    && promptText.Contains(hangPromptMarker, StringComparison.Ordinal))
                {
                    while (!File.Exists(hangReleaseFile))
                        await Task.Delay(50);
                }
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
                            toolCall = new
                            {
                                toolCallId = activeToolCallId,
                                title = promptText.Contains("exit_plan_mode", StringComparison.Ordinal) ? "exit_plan_mode" : "ACP_TEST_PERMISSION",
                            },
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
                    // Negative-Simulation eines Moduswechsels mitten im Turn: Der Agent verlässt
                    // den verbindlichen Modus während der Turn-Bearbeitung; das Update wird wie
                    // alle anderen Turn-Updates beim Transcript-Drain entnommen.
                    var turnModeUpdate = Environment.GetEnvironmentVariable("ACP_TEST_TURN_MODE_UPDATE");
                    if (!string.IsNullOrWhiteSpace(turnModeUpdate))
                        await SessionUpdateAsync(new { sessionUpdate = "current_mode_update", currentModeId = turnModeUpdate });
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
