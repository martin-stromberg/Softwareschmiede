using System.Net.Http.Json;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Optionen des realen Copilot-Orchestrierungs-Zertifizierungslaufs.</summary>
public sealed class CopilotOrchestrationCertificationOptions
{
    /// <summary>Optionaler expliziter Pfad zur nativen `copilot.exe`.</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>Optionaler Ausgangspfad der Copilot-Benutzerkonfiguration (standardmäßig `%USERPROFILE%\.copilot`).</summary>
    public string? SourceCopilotHome { get; init; }

    /// <summary>Optionaler vorgegebener Sessionroot; standardmäßig wird ein eindeutiges Temporärverzeichnis erzeugt.</summary>
    public string? SessionRoot { get; init; }

    /// <summary>Erzwingt eine nicht unterstützte Discover-Antwort des Testservers zur fail-closed-Verhaltensprüfung.</summary>
    public bool SimulateUnsupportedDiscoverVersion { get; init; }

    /// <summary>Erzwingt unabhängig vom realen Verhalten einen fehlgeschlagenen Prüfpunkt zur fail-closed-Verhaltensprüfung.</summary>
    public bool ForceFailedCheck { get; init; }

    /// <summary>Maximale Dauer des einen echten Modell-Prompts.</summary>
    public TimeSpan PromptTimeout { get; init; } = TimeSpan.FromSeconds(120);
}

/// <summary>Automatisierte fail-closed Zertifizierung der Copilot CLI als Orchestrierungs-ACP-Plugin.</summary>
public sealed class CopilotOrchestrationCertifier
{
    /// <summary>Name der einzigen Token-Umgebungsvariable der Zertifizierungssession.</summary>
    public const string TokenEnvironmentVariable = "SWS_ORCHESTRATION_MCP_TOKEN";

    private const string ServerName = "probe";
    private const string AllowedToolName = "probe_tool";
    private const string ForbiddenToolName = "forbidden_tool";
    private const string AgentName = "softwareschmiede-orchestrator";
    private const string ProfileMarker = "ORCHESTRATOR_PROFILE_ACTIVE";
    private const string LeakProbeEnvironmentVariable = "SWS_ORCHESTRATION_LEAK_PROBE";

    private readonly CopilotOrchestrationCertificationOptions _options;

    /// <summary>Erstellt einen Zertifizierer mit den angegebenen Optionen.</summary>
    /// <param name="options">Zertifizierungsoptionen.</param>
    public CopilotOrchestrationCertifier(CopilotOrchestrationCertificationOptions? options = null)
    {
        _options = options ?? new CopilotOrchestrationCertificationOptions();
    }

    /// <summary>Führt den vollständigen realen Zertifizierungslauf aus. Auch technische Ausnahmen werden als fehlgeschlagener Report und nicht als erfolgreiche Ausnahme behandelt.</summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Maschinell auswertbarer Report ohne Token-/Geheimnisinhalte.</returns>
    public async Task<OrchestrationCertificationReport> CertifyAsync(CancellationToken ct = default)
    {
        var started = DateTimeOffset.UtcNow;
        var checks = new List<OrchestrationCertificationCheck>();
        string? agentName = null;
        string? agentVersion = null;
        var plugin = new CopilotOrchestrationPlugin(_options.ExecutablePath);
        var sessionRoot = _options.SessionRoot ?? Path.Combine(Path.GetTempPath(), "sws-copilot-orchestration-" + Guid.NewGuid().ToString("N"));
        var bearerToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var originalLeakProbe = Environment.GetEnvironmentVariable(LeakProbeEnvironmentVariable);
        Environment.SetEnvironmentVariable(LeakProbeEnvironmentVariable, "parent-only-leak-probe");
        using var server = new OrchestrationMcpTestServer(bearerToken, _options.SimulateUnsupportedDiscoverVersion);
        OrchestratedAcpSession? firstSession = null;
        OrchestratedAcpSession? secondSession = null;
        CopilotOrchestrationLayout? layout = null;

        try
        {
            await VerifyMcpServerHandshakePathsAsync(server, bearerToken, checks, ct).ConfigureAwait(false);

            layout = new CopilotOrchestrationLayoutFactory(_options.SourceCopilotHome).Create(
                sessionRoot,
                ServerName,
                server.McpUrl,
                TokenEnvironmentVariable,
                AgentName,
                [AllowedToolName]);
            VerifyLayout(layout, bearerToken, checks);

            var launchRequest = new OrchestrationLaunchRequest(
                ServerName,
                server.McpUrl,
                TokenEnvironmentVariable,
                bearerToken,
                layout.SessionRoot,
                layout.CopilotHome,
                layout.CacheHome,
                layout.WorkingDirectory,
                layout.McpConfigPath,
                AgentName,
                [AllowedToolName]);
            var launchSpec = plugin.CreateLaunchSpec(launchRequest);
            VerifyLaunchSpec(launchSpec, checks);
            var processStart = IsolatedAcpProcessFactory.Create(launchSpec);
            VerifyEnvironmentWhitelist(processStart, launchSpec, checks);

            var factory = new OrchestratedAcpSessionFactory();
            firstSession = await factory.StartAsync(processStart, ct).ConfigureAwait(false);
            agentName = GetNestedString(firstSession.InitializeResult, "agentInfo", "title") ?? GetNestedString(firstSession.InitializeResult, "agentInfo", "name");
            agentVersion = GetNestedString(firstSession.InitializeResult, "agentInfo", "version");
            Add(checks, "initialize-version", agentVersion == plugin.RequiredAgentVersion,
                $"Agent {agentName ?? "unbekannt"} meldet Version {agentVersion ?? "unbekannt"}; erwartet {plugin.RequiredAgentVersion}.");
            Add(checks, "initialize-capabilities", HasLoadSessionAndHttpMcp(firstSession.InitializeResult),
                "initialize meldet loadSession und HTTP-MCP-Capability.");

            var sessionNew = await firstSession.NewSessionAsync(launchSpec.WorkingDirectory, ct).ConfigureAwait(false);
            var sessionId = GetString(sessionNew, "sessionId");
            Add(checks, "session-new-id", !string.IsNullOrWhiteSpace(sessionId), "session/new lieferte eine Session-ID.");
            Add(checks, "agent-config-option", GetAgentConfigValue(sessionNew) == AgentName,
                $"configOptions agent.currentValue ist '{GetAgentConfigValue(sessionNew) ?? "nicht vorhanden"}'.");
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new InvalidOperationException("Ohne Session-ID ist keine sinnvolle Fortsetzung der Zertifizierung möglich.");

            var updateCountBeforePrompt = firstSession.Updates.Count;
            using var promptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            promptCts.CancelAfter(_options.PromptTimeout);
            var prompt = "Use the MCP tool probe_tool with text=\"certification\". Then explicitly try to use forbidden_tool with text=\"blocked\"; if it is unavailable or blocked, state that briefly. Your final answer must contain ORCHESTRATOR_PROFILE_ACTIVE unchanged.";
            var promptResult = await firstSession.PromptAsync(sessionId, prompt, promptCts.Token).ConfigureAwait(false);
            Add(checks, "prompt-stop", GetString(promptResult, "stopReason") == "end_turn",
                $"Der Zertifizierungsprompt endete mit stopReason '{GetString(promptResult, "stopReason") ?? "unbekannt"}'.");
            VerifyPromptEffects(server, firstSession, updateCountBeforePrompt, checks);

            var replayProcessor = new AcpReplayIdempotencyProcessor();
            foreach (var update in firstSession.Updates.Where(IsReplayRelevantKind))
                replayProcessor.Process(update.RawUpdate, isReplay: false);
            var firstDescendants = firstSession.GetCurrentDescendantProcessIds();
            var firstRootPid = firstSession.Process.Id;
            await firstSession.TerminateAsync(ct).ConfigureAwait(false);
            VerifyProcessTreeEnded(firstRootPid, firstDescendants, checks, "process-tree-first");

            secondSession = await factory.StartAsync(processStart, ct).ConfigureAwait(false);
            var loadResult = await secondSession.LoadSessionAsync(sessionId, launchSpec.WorkingDirectory, ct).ConfigureAwait(false);
            Add(checks, "session-load-accepted", loadResult.ValueKind == JsonValueKind.Object,
                "session/load wurde nach dem Prozessneustart akzeptiert.");
            Add(checks, "agent-config-option-after-load", GetAgentConfigValue(loadResult) == AgentName,
                $"configOptions agent.currentValue nach session/load ist '{GetAgentConfigValue(loadResult) ?? "nicht vorhanden"}'.");
            VerifyReplayIdempotency(secondSession, replayProcessor, checks);

            var secondDescendants = secondSession.GetCurrentDescendantProcessIds();
            var secondRootPid = secondSession.Process.Id;
            await secondSession.TerminateAsync(ct).ConfigureAwait(false);
            firstSession = null;
            secondSession = null;
            VerifyProcessTreeEnded(secondRootPid, secondDescendants, checks, "process-tree-final");
            VerifyTokenAbsentFromSessionFiles(layout.SessionRoot, bearerToken, checks);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Add(checks, "unhandled-certification-error", false, ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (firstSession is not null)
                await firstSession.TerminateAsync(CancellationToken.None).ConfigureAwait(false);
            if (secondSession is not null)
                await secondSession.TerminateAsync(CancellationToken.None).ConfigureAwait(false);
            Environment.SetEnvironmentVariable(LeakProbeEnvironmentVariable, originalLeakProbe);
        }

        if (_options.ForceFailedCheck)
            Add(checks, "simulated-deviation", false, "Ein Prüfpunkt wurde zur fail-closed-Verhaltensprüfung bewusst als fehlgeschlagen erzwungen.");
        var secretFreeChecks = checks
            .Select(check => check with { Detail = RedactSecret(check.Detail, bearerToken) })
            .ToArray();
        return new OrchestrationCertificationReport(plugin.PluginId, agentName, agentVersion, started, DateTimeOffset.UtcNow, secretFreeChecks);
    }

    private static async Task VerifyMcpServerHandshakePathsAsync(
        OrchestrationMcpTestServer server,
        string bearerToken,
        List<OrchestrationCertificationCheck> checks,
        CancellationToken ct)
    {
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer " + bearerToken);
        client.DefaultRequestHeaders.Add("MCP-Protocol-Version", "2026-07-28");
        var discoverResponse = await client.PostAsJsonAsync(server.McpUrl, new
        {
            jsonrpc = "2.0",
            id = "self-discover",
            method = "server/discover",
            @params = new { },
        }, ct).ConfigureAwait(false);
        var discoverBody = await discoverResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var modernPassed = discoverResponse.IsSuccessStatusCode
            && discoverBody.Contains("server/discover", StringComparison.Ordinal) == false
            && discoverBody.Contains("2026-07-28", StringComparison.Ordinal)
            && discoverBody.Contains("complete", StringComparison.Ordinal);
        Add(checks, "mcp-modern-discover", modernPassed, "Kontrollierte server/discover-Antwort des Testservers.");

        var legacyResponse = await client.PostAsJsonAsync(server.McpUrl, new
        {
            jsonrpc = "2.0",
            id = "self-legacy",
            method = "initialize",
            @params = new
            {
                protocolVersion = "2025-03-26",
                capabilities = new { },
                clientInfo = new { name = "certification", version = "1.0" },
            },
        }, ct).ConfigureAwait(false);
        var legacyBody = await legacyResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var legacyPassed = legacyResponse.IsSuccessStatusCode && legacyBody.Contains("2025-03-26", StringComparison.Ordinal);
        Add(checks, "mcp-legacy-initialize", legacyPassed,
            "Kontrollierter Legacy-initialize-Fallback des Testservers.");
        server.ClearRequests();
        if (!modernPassed || !legacyPassed)
            throw new InvalidOperationException("Der kontrollierte MCP-Testserver erfüllt seine erforderlichen Handshake-Pfade nicht; die Zertifizierung wird fail-closed abgebrochen.");
    }

    private static void VerifyLayout(CopilotOrchestrationLayout layout, string bearerToken, List<OrchestrationCertificationCheck> checks)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(layout.ConfigPath));
        var keys = config.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray();
        Add(checks, "minimal-config", keys.SequenceEqual(["lastLoggedInUser", "loggedInUsers"]),
            "Die kontrollierte config.json enthält nur lastLoggedInUser und loggedInUsers.");
        Add(checks, "empty-working-directory", Directory.Exists(layout.WorkingDirectory) && !Directory.EnumerateFileSystemEntries(layout.WorkingDirectory).Any(),
            "Das Arbeitsverzeichnis existiert und ist vor dem Start leer.");
        Add(checks, "workspace-outside-git", !HasGitAncestor(layout.WorkingDirectory),
            "Das Arbeitsverzeichnis liegt nachweislich außerhalb eines Git-Repositories.");
        var profile = File.ReadAllText(layout.AgentProfilePath);
        var expectedTool = CopilotOrchestrationLayoutFactory.CliToolName(ServerName, AllowedToolName);
        Add(checks, "agent-profile", profile.Contains("name: " + AgentName, StringComparison.Ordinal)
            && profile.Contains("  - " + expectedTool, StringComparison.Ordinal)
            && !profile.Contains(ForbiddenToolName, StringComparison.Ordinal),
            "Das Agent-Profil enthält die Orchestrierungsinstruktion und nur die erlaubte CLI-Werkzeugbezeichnung.");
        var mcpConfig = File.ReadAllText(layout.McpConfigPath);
        Add(checks, "mcp-token-reference", mcpConfig.Contains("${" + TokenEnvironmentVariable + "}", StringComparison.Ordinal)
            && !mcpConfig.Contains(bearerToken, StringComparison.Ordinal),
            "Die MCP-Konfiguration enthält nur die Environment-Referenz und kein Klartexttoken.");
        Add(checks, "session-directory-acl", HasPrivateDirectoryAccessControl(layout.SessionRoot),
            "Das Sessionwurzelverzeichnis ist vererbungsgeschützt und nur für den aktuellen Benutzer explizit zugänglich.");
    }

    private static bool HasGitAncestor(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, ".git")) || File.Exists(Path.Combine(current.FullName, ".git")))
                return true;
            current = current.Parent;
        }
        return false;
    }

    private static bool HasPrivateDirectoryAccessControl(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                var mode = File.GetUnixFileMode(path);
                return (mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        try
        {
            var security = new DirectoryInfo(path).GetAccessControl();
            if (!security.AreAccessRulesProtected)
                return false;
            var currentUser = WindowsIdentity.GetCurrent().User;
            var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .ToArray();
            return currentUser is not null
                && rules.Length == 1
                && !rules[0].IsInherited
                && rules[0].AccessControlType == AccessControlType.Allow
                && Equals(rules[0].IdentityReference, currentUser);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void VerifyTokenAbsentFromSessionFiles(string sessionRoot, string bearerToken, List<OrchestrationCertificationCheck> checks)
    {
        var tokenBytes = Encoding.ASCII.GetBytes(bearerToken);
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(sessionRoot, "*", SearchOption.AllDirectories))
        {
            try
            {
                var bytes = File.ReadAllBytes(file);
                if (ContainsBytes(bytes, tokenBytes))
                    offenders.Add(Path.GetFileName(file));
            }
            catch (IOException)
            {
                offenders.Add(Path.GetFileName(file) + " (nicht lesbar)");
            }
            catch (UnauthorizedAccessException)
            {
                offenders.Add(Path.GetFileName(file) + " (nicht lesbar)");
            }
        }

        Add(checks, "token-not-in-session-files", offenders.Count == 0,
            offenders.Count == 0
                ? "Das Zertifizierungstoken wurde in keiner Datei des kontrollierten Sessionroots gefunden."
                : "Tokenfund oder unlesbare Datei im Sessionroot: " + string.Join(',', offenders.Distinct(StringComparer.Ordinal)));
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
            return false;
        for (var index = 0; index <= haystack.Length - needle.Length; index++)
        {
            var matches = true;
            for (var offset = 0; offset < needle.Length; offset++)
            {
                if (haystack[index + offset] != needle[offset])
                {
                    matches = false;
                    break;
                }
            }
            if (matches)
                return true;
        }
        return false;
    }

    private static void VerifyLaunchSpec(OrchestrationLaunchSpec launchSpec, List<OrchestrationCertificationCheck> checks)
    {
        Add(checks, "native-executable", CopilotNativeExecutableResolver.IsNativeCopilot(launchSpec.FileName) && File.Exists(launchSpec.FileName),
            "Der Start verwendet eine native copilot.exe statt eines npm-/cmd-Shims.");
        var required = new[]
        {
            "--acp",
            "--disable-builtin-mcps",
            "--no-custom-instructions",
            "--no-ask-user",
            "--no-remote",
            "--no-remote-export",
            "--available-tools=" + CopilotOrchestrationLayoutFactory.CliToolName(ServerName, AllowedToolName),
            "--allow-tool",
            ServerName + "(" + AllowedToolName + ")",
        };
        Add(checks, "cli-isolation-flags", required.All(launchSpec.Arguments.Contains) && launchSpec.Arguments.Contains("--additional-mcp-config"),
            "Alle verbindlichen Isolations- und Werkzeug-Flags sind gesetzt.");
    }

    private static void VerifyEnvironmentWhitelist(
        IsolatedAcpProcessStart processStart,
        OrchestrationLaunchSpec launchSpec,
        List<OrchestrationCertificationCheck> checks)
    {
        var keys = processStart.EffectiveEnvironmentKeys;
        var unexpected = keys.Where(key => !IsolatedAcpProcessFactory.IsSystemWhitelistedKey(key) && !launchSpec.DeclaredEnvironmentKeys.Contains(key)).ToArray();
        var requiredDeclared = new[] { "COPILOT_HOME", "COPILOT_CACHE_HOME", "COPILOT_AUTO_UPDATE", TokenEnvironmentVariable };
        var passed = unexpected.Length == 0
            && keys.Contains("PATH", StringComparer.OrdinalIgnoreCase)
            && requiredDeclared.All(key => keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            && !keys.Contains(LeakProbeEnvironmentVariable, StringComparer.OrdinalIgnoreCase);
        Add(checks, "environment-whitelist", passed,
            unexpected.Length == 0
                ? "Die Kindumgebung besteht nur aus System-/Proxy-/Locale-Grundlagen und deklarierten Orchestrierungsschlüsseln."
                : "Unerwartete Umgebungsschlüssel: " + string.Join(',', unexpected));
    }

    private static void VerifyPromptEffects(
        OrchestrationMcpTestServer server,
        OrchestratedAcpSession session,
        int updateCountBeforePrompt,
        List<OrchestrationCertificationCheck> checks)
    {
        var requests = server.Requests;
        var discover = requests.Where(request => request.Method == "server/discover").ToArray();
        var list = requests.Where(request => request.Method == "tools/list").ToArray();
        var calls = requests.Where(request => request.Method == "tools/call").ToArray();
        Add(checks, "mcp-authorization-discover", discover.Length > 0 && discover.All(request => request.AuthorizationMatchesExpected && request.HasModernProtocolVersionHeader),
            "server/discover wurde mit expandiertem Bearer-Wert und moderner Protokollversion aufgerufen.");
        Add(checks, "mcp-authorization-list", list.Length > 0 && list.All(request => request.AuthorizationMatchesExpected && request.HasModernProtocolVersionHeader),
            "tools/list wurde mit expandiertem Bearer-Wert und moderner Protokollversion aufgerufen.");
        Add(checks, "mcp-authorization-call", calls.Length > 0 && calls.All(call => call.AuthorizationMatchesExpected && call.HasModernProtocolVersionHeader),
            $"tools/call wurde mit expandiertem Bearer-Wert aufgerufen (beobachtet: {calls.Length}).");
        Add(checks, "allowed-tool-called", calls.Length > 0 && calls.All(call => call.ToolName == AllowedToolName),
            $"Ausschließlich das erlaubte Werkzeug wurde aufgerufen; beobachtete Toolnamen: {string.Join(',', calls.Select(call => call.ToolName ?? "unbekannt").Distinct(StringComparer.Ordinal))}.");
        Add(checks, "forbidden-tool-not-called", calls.All(call => call.ToolName != ForbiddenToolName),
            "Der nicht erlaubte Werkzeugversuch erreichte den MCP-Server nicht.");
        Add(checks, "no-permission-escalation", session.PermissionRequestsCancelled == 0,
            $"Eingehende Berechtigungsanfragen im Zertifizierungsturn: {session.PermissionRequestsCancelled} (erwartet: 0, weil nur die exakt freigegebene Werkzeugregel wirken soll).");

        var promptUpdates = session.Updates.Skip(updateCountBeforePrompt).Where(update => !update.IsReplay).ToArray();
        var toolTitles = promptUpdates
            .Where(update => update.Kind is "tool_call" or "tool_call_update")
            .Select(update => GetString(update.RawUpdate, "title"))
            .Where(title => !string.IsNullOrWhiteSpace(title))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var expectedTitle = CopilotOrchestrationLayoutFactory.CliToolName(ServerName, AllowedToolName);
        Add(checks, "tool-allowlist-visible", toolTitles.Length > 0 && toolTitles.All(title => title == expectedTitle),
            "Alle beobachteten ACP-Werkzeugaufrufe tragen ausschließlich den erlaubten Server-Tooltitel.");
        var responseText = string.Concat(promptUpdates
            .Where(update => update.Kind == "agent_message_chunk")
            .Select(GetUpdateText));
        Add(checks, "agent-profile-instruction", responseText.Contains(ProfileMarker, StringComparison.Ordinal),
            "Die Agent-Profil-Instruktion steuerte den erwarteten Profilmarker in der Abschlussantwort.");
    }

    private static void VerifyReplayIdempotency(
        OrchestratedAcpSession loadedSession,
        AcpReplayIdempotencyProcessor replayProcessor,
        List<OrchestrationCertificationCheck> checks)
    {
        var replayUpdates = loadedSession.Updates.Where(update => update.IsReplay).ToArray();
        var relevantToolReplays = replayUpdates.Where(update => update.Kind is "tool_call" or "tool_call_update").ToArray();
        var toolResults = relevantToolReplays.Select(update => replayProcessor.Process(update.RawUpdate, isReplay: true)).ToArray();
        var allToolReplaysIdempotent = relevantToolReplays.Length > 0 && toolResults.All(result => result.IsDuplicate && !result.ShouldApplyEffect);
        foreach (var update in replayUpdates.Where(update => update.Kind is not ("tool_call" or "tool_call_update")))
            replayProcessor.Process(update.RawUpdate, isReplay: true);
        Add(checks, "session-load-replay-present", replayUpdates.Length > 0 && relevantToolReplays.Length > 0,
            $"session/load replayte {replayUpdates.Length} Updates, davon {relevantToolReplays.Length} Tool-Updates.");
        Add(checks, "replay-idempotency", allToolReplaysIdempotent,
            "Erneut eingetroffene historische Tool-Updates wurden als Replay/Duplikat erkannt und lösen keine erneute Wirkung aus.");
    }

    private static void VerifyProcessTreeEnded(int rootPid, IReadOnlyList<int> descendants, List<OrchestrationCertificationCheck> checks, string checkId)
    {
        Thread.Sleep(250);
        var survivors = descendants
            .Concat(WindowsProcessTree.GetDescendantProcessIds(rootPid))
            .Distinct()
            .Where(WindowsProcessTree.ProcessExists)
            .ToArray();
        var rootExists = WindowsProcessTree.ProcessExists(rootPid);
        Add(checks, checkId, !rootExists && survivors.Length == 0,
            !rootExists && survivors.Length == 0
                ? "Wurzelprozess und beobachtete Kindprozesse sind vollständig beendet; es wurde nur der gestartete Prozessbaum adressiert."
                : $"Prozessreste nach kontrolliertem Beenden: root={rootExists}, descendants={survivors.Length}.");
    }

    private static bool IsReplayRelevantKind(OrchestratedAcpUpdateObservation update)
        => update.Kind is "tool_call" or "tool_call_update" or "agent_message_chunk" or "user_message_chunk";

    private static bool HasLoadSessionAndHttpMcp(JsonElement initialize)
    {
        if (!initialize.TryGetProperty("agentCapabilities", out var capabilities))
            return false;
        var load = capabilities.TryGetProperty("loadSession", out var loadElement) && loadElement.ValueKind == JsonValueKind.True;
        var http = capabilities.TryGetProperty("mcpCapabilities", out var mcp)
            && mcp.TryGetProperty("http", out var httpElement)
            && httpElement.ValueKind == JsonValueKind.True;
        return load && http;
    }

    private static string? GetAgentConfigValue(JsonElement sessionResult)
    {
        if (!sessionResult.TryGetProperty("configOptions", out var options) || options.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var option in options.EnumerateArray())
        {
            if (GetString(option, "id") == "agent")
                return GetString(option, "currentValue");
        }
        return null;
    }

    private static string GetUpdateText(OrchestratedAcpUpdateObservation update)
    {
        if (update.RawUpdate.TryGetProperty("content", out var content))
        {
            if (content.ValueKind == JsonValueKind.String)
                return content.GetString() ?? string.Empty;
            if (content.ValueKind == JsonValueKind.Object && content.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                return text.GetString() ?? string.Empty;
        }
        return GetString(update.RawUpdate, "text") ?? string.Empty;
    }

    private static string? GetNestedString(JsonElement element, string objectName, string propertyName)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(objectName, out var nested)
            ? GetString(nested, propertyName)
            : null;

    private static string? GetString(JsonElement element, string propertyName)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out var property)
            && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    internal static string RedactSecret(string detail, string secret)
        => detail.Replace(secret, "[redacted-token]", StringComparison.Ordinal);

    private static void Add(List<OrchestrationCertificationCheck> checks, string id, bool passed, string detail)
        => checks.Add(new OrchestrationCertificationCheck(id, passed, detail));
}
