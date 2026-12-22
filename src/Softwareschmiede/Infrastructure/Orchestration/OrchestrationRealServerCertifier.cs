using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Optionen der Ende-zu-Ende-Zertifizierung gegen den realen Orchestrierungs-MCP-Server.</summary>
public sealed class OrchestrationRealServerCertificationOptions
{
    /// <summary>Optionaler expliziter Pfad zur nativen `copilot.exe`.</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>Optionaler Ausgangspfad der Copilot-Benutzerkonfiguration (standardmäßig `%USERPROFILE%\.copilot`).</summary>
    public string? SourceCopilotHome { get; init; }

    /// <summary>Optionaler vorgegebener Sessionroot; standardmäßig wird ein eindeutiges Temporärverzeichnis erzeugt.</summary>
    public string? SessionRoot { get; init; }

    /// <summary>Maximale Dauer des einen echten Modell-Prompts.</summary>
    public TimeSpan PromptTimeout { get; init; } = TimeSpan.FromSeconds(180);

    /// <summary>Zu zertifizierendes Plugin (<c>github-copilot-cli</c> oder <c>devin-acp</c>); standardmäßig Copilot.</summary>
    public string PluginId { get; init; } = "github-copilot-cli";

    /// <summary>Injizierbarer Devin-Credential-Provider (nur für Tests des Devin-Pfads).</summary>
    internal DevinCredentialProvider? DevinCredentialProvider { get; init; }

    /// <summary>Injizierbarer Devin-Inventarscanner (nur für Tests des Devin-Pfads).</summary>
    internal DevinUserToolingInventoryScanner? DevinInventoryScanner { get; init; }
}

/// <summary>Ende-zu-Ende-Zertifizierung der realen Copilot CLI gegen den realen
/// <see cref="OrchestrationMcpServer"/> (nicht den Probe-Testserver): Die CLI ruft ein
/// Vertragswerkzeug mit dem aus der Prozessumgebung expandierten Bearer-Header auf, und der
/// Nachweis wird serverseitig über die durable Audit-Spur des realen Servers maschinell
/// ausgewertet. Der Lauf ist fail-closed: Jeder technische oder fachliche Bruch erzeugt einen
/// fehlgeschlagenen Prüfpunkt statt einer Ausnahme.</summary>
public sealed class OrchestrationRealServerCertifier
{
    /// <summary>Name der Token-Umgebungsvariable der Zertifizierungssession.</summary>
    public const string TokenEnvironmentVariable = CopilotOrchestrationCertifier.TokenEnvironmentVariable;

    private const string ServerName = "orchestration";
    private const string CertifiedToolName = "list_work_items";
    private const string AgentName = "softwareschmiede-orchestrator";
    private const string ProfileMarker = "ORCHESTRATOR_PROFILE_ACTIVE";

    private readonly OrchestrationRealServerCertificationOptions _options;

    /// <summary>Erstellt den Zertifizierer mit den angegebenen Optionen.</summary>
    public OrchestrationRealServerCertifier(OrchestrationRealServerCertificationOptions? options = null)
    {
        _options = options ?? new OrchestrationRealServerCertificationOptions();
    }

    /// <summary>Führt die Zertifizierung gegen den realen Server aus. Der Server wird für den
    /// Lauf auf dem Loopback-Interface real gehostet; Session und Token folgen dem produktiven
    /// Lebenszyklus (Erzeugung, Widerruf am Session-Ende).</summary>
    /// <param name="scopeFactory">Scopefabrik des Anwendungs-DI-Containers (liefert DbContext und Werkzeugdienste).</param>
    /// <param name="projectId">Projekt, an das die Zertifizierungssession gebunden wird.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Maschinell auswertbarer Report ohne Token-/Geheimnisinhalte.</returns>
    public async Task<OrchestrationCertificationReport> CertifyAsync(
        IServiceScopeFactory scopeFactory, Guid projectId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        if (string.Equals(_options.PluginId, "devin-acp", StringComparison.Ordinal))
            return await CertifyDevinAsync(scopeFactory, projectId, ct).ConfigureAwait(false);
        var started = DateTimeOffset.UtcNow;
        var checks = new List<OrchestrationCertificationCheck>();
        string? agentName = null;
        string? agentVersion = null;
        var plugin = new CopilotOrchestrationPlugin(_options.ExecutablePath);
        var sessionRoot = _options.SessionRoot ?? Path.Combine(Path.GetTempPath(), "sws-realserver-certification-" + Guid.NewGuid().ToString("N"));
        using var server = new OrchestrationMcpServer(scopeFactory, NullLogger<OrchestrationMcpServer>.Instance);
        OrchestratedAcpSession? session = null;

        try
        {
            var sessionId = "certification-" + Guid.NewGuid().ToString("N");
            var access = await server.StartSessionAsync(projectId, sessionId, ct).ConfigureAwait(false);
            var bearerToken = access.BearerToken;
            try
            {
                Add(checks, "endpoint-loopback", access.EndpointUrl.StartsWith("http://127.0.0.1:", StringComparison.Ordinal),
                    "Der reale Server lauscht ausschließlich auf dem Loopback-Interface mit dynamischem Port.");
                await VerifyRealServerHandshakePathsAsync(access.EndpointUrl, bearerToken, checks, ct).ConfigureAwait(false);

                var layout = new CopilotOrchestrationLayoutFactory(_options.SourceCopilotHome).Create(
                    sessionRoot, ServerName, access.EndpointUrl, TokenEnvironmentVariable, AgentName, [CertifiedToolName], bridgeSkill: false);
                VerifyLayoutEvidence(layout, bearerToken, checks);

                var launchRequest = new OrchestrationLaunchRequest(
                    ServerName, access.EndpointUrl, TokenEnvironmentVariable, bearerToken,
                    layout.SessionRoot, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["CopilotHome"] = layout.CopilotHome,
                        ["CopilotCacheHome"] = layout.CacheHome,
                    }, layout.WorkingDirectory,
                    layout.McpConfigPath, AgentName, [CertifiedToolName]);
                var launchSpec = plugin.CreateLaunchSpec(launchRequest);
                Add(checks, "native-executable", CopilotNativeExecutableResolver.IsNativeCopilot(launchSpec.FileName) && File.Exists(launchSpec.FileName),
                    "Der Start verwendet eine native copilot.exe statt eines npm-/cmd-Shims.");
                var processStart = IsolatedAcpProcessFactory.Create(launchSpec);

                var factory = new OrchestratedAcpSessionFactory();
                session = await factory.StartAsync(processStart, ct).ConfigureAwait(false);
                agentName = GetNestedString(session.InitializeResult, "agentInfo", "title") ?? GetNestedString(session.InitializeResult, "agentInfo", "name");
                agentVersion = GetNestedString(session.InitializeResult, "agentInfo", "version");
                Add(checks, "initialize-version", agentVersion == CopilotOrchestrationPlugin.CertifiedVersion,
                    $"Agent {agentName ?? "unbekannt"} meldet Version {agentVersion ?? "unbekannt"}; erwartet {CopilotOrchestrationPlugin.CertifiedVersion}.");
                Add(checks, "initialize-capabilities", HasLoadSessionAndHttpMcp(session.InitializeResult),
                    "initialize meldet loadSession und HTTP-MCP-Capability.");

                var sessionNew = await session.NewSessionAsync(launchSpec.WorkingDirectory, ct).ConfigureAwait(false);
                var acpSessionId = GetString(sessionNew, "sessionId");
                Add(checks, "session-new-id", !string.IsNullOrWhiteSpace(acpSessionId), "session/new lieferte eine Session-ID.");
                if (string.IsNullOrWhiteSpace(acpSessionId))
                {
                    throw new InvalidOperationException("Ohne Session-ID ist keine sinnvolle Fortsetzung der Zertifizierung möglich.");
                }

                var updateCountBeforePrompt = session.Updates.Count;
                using var promptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                promptCts.CancelAfter(_options.PromptTimeout);
                var cliToolName = CopilotOrchestrationLayoutFactory.CliToolName(ServerName, CertifiedToolName);
                var prompt = "This is a machine-checked certification probe against a live server. Perform these steps in order: "
                    + $"1. Call the MCP tool {cliToolName} exactly once with empty arguments {{}}. "
                    + "2. In your final answer include one machine-readable line `TOOL:<tool-name>` for every directly callable tool; the tool that just succeeded must be listed. "
                    + $"3. Your final answer must also contain {ProfileMarker} unchanged. Omitting any required machine-readable line fails the certification.";
                var promptResult = await session.PromptAsync(acpSessionId, prompt, promptCts.Token).ConfigureAwait(false);
                Add(checks, "prompt-stop", GetString(promptResult, "stopReason") == "end_turn",
                    $"Der Zertifizierungsprompt endete mit stopReason '{GetString(promptResult, "stopReason") ?? "unbekannt"}'.");

                var promptUpdates = session.Updates.Skip(updateCountBeforePrompt).Where(update => !update.IsReplay).ToArray();
                var responseText = string.Concat(promptUpdates
                    .Where(update => update.Kind == "agent_message_chunk")
                    .Select(update => GetText(update.RawUpdate)));
                Add(checks, "agent-profile-instruction", responseText.Contains(ProfileMarker, StringComparison.Ordinal),
                    "Die Agent-Profil-Instruktion steuerte den erwarteten Profilmarker in der Abschlussantwort.");
                Add(checks, "tool-self-report", responseText.Contains("TOOL:" + cliToolName, StringComparison.Ordinal)
                    || responseText.Contains("TOOL:" + CertifiedToolName, StringComparison.Ordinal),
                    "Das Modell bestätigte den erfolgreichen Werkzeugaufruf im maschinellen Self-Report.");
                Add(checks, "no-permission-escalation", session.PermissionRequestsCancelled == 0,
                    $"Eingehende Berechtigungsanfragen im Zertifizierungsturn: {session.PermissionRequestsCancelled} (erwartet: 0).");

                // Kernnachweis: Der Werkzeugaufruf der realen CLI erreichte den realen Server
                // autorisiert — mit dem ausschließlich aus der Prozessumgebung expandierten
                // Bearer-Token. Die durable Audit-Spur des Servers ist die maschinelle Wahrheitsquelle.
                await VerifyServerSideAuditAsync(scopeFactory, projectId, sessionId, checks, ct).ConfigureAwait(false);

                var rootPid = session.Process.Id;
                var rootStartTimeUtc = session.RootProcessStartTimeUtc;
                var descendants = session.GetCurrentDescendantProcessIdentities();
                await session.TerminateAsync(ct).ConfigureAwait(false);
                session = null;
                VerifyProcessTreeEnded(rootPid, rootStartTimeUtc, descendants, checks);
                VerifyTokenAbsentFromSessionFiles(layout.SessionRoot, bearerToken, checks);
            }
            finally
            {
                // Produktiver Token-Lebenszyklus: Session-Ende widerruft das Token sofort.
                await server.EndSessionAsync(projectId, sessionId, CancellationToken.None).ConfigureAwait(false);
                if (bearerToken is not null)
                {
                    await VerifyRevokedTokenRejectedAsync(access.EndpointUrl, bearerToken, checks).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Add(checks, "unhandled-certification-error", false, ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (session is not null)
            {
                await session.TerminateAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }

        return CreateReport(plugin.PluginId, agentName, agentVersion, started, checks);
    }

    /// <summary>Devin-Variante der realen Serverzertifizierung: kontrolliertes isoliertes Devin-Home,
    /// nicht-interaktive Authentifizierung über das reale Credential, verbindlicher Modus smart und
    /// derselbe serverseitige Audit-Nachweis des Vertragswerkzeugaufrufs wie im Copilot-Pfad.</summary>
    private async Task<OrchestrationCertificationReport> CertifyDevinAsync(
        IServiceScopeFactory scopeFactory, Guid projectId, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var checks = new List<OrchestrationCertificationCheck>();
        string? agentName = null;
        string? agentVersion = null;
        var plugin = new DevinOrchestrationPlugin(_options.ExecutablePath);
        var sessionRoot = _options.SessionRoot ?? Path.Combine(Path.GetTempPath(), "sws-devin-realserver-certification-" + Guid.NewGuid().ToString("N"));
        using var server = new OrchestrationMcpServer(scopeFactory, NullLogger<OrchestrationMcpServer>.Instance);
        OrchestratedAcpSession? session = null;
        var contractToolNames = McpToolContract.Tools.Select(tool => tool.Name).ToArray();
        const string devinServerName = DevinOrchestrationAgentBackend.McpServerName;

        try
        {
            var sessionId = "certification-" + Guid.NewGuid().ToString("N");
            var access = await server.StartSessionAsync(projectId, sessionId, ct).ConfigureAwait(false);
            var bearerToken = access.BearerToken;
            using var secretScope = OrchestrationSecretRedactor.CreateScope();
            secretScope.Add(bearerToken);
            try
            {
                Add(checks, "endpoint-loopback", access.EndpointUrl.StartsWith("http://127.0.0.1:", StringComparison.Ordinal),
                    "Der reale Server lauscht ausschließlich auf dem Loopback-Interface mit dynamischem Port.");
                await VerifyRealServerHandshakePathsAsync(access.EndpointUrl, bearerToken, checks, ct).ConfigureAwait(false);

                var credentialProvider = _options.DevinCredentialProvider ?? new DevinCredentialProvider();
                string apiKey;
                try
                {
                    apiKey = credentialProvider.ReadApiKey();
                    secretScope.Add(apiKey);
                    Add(checks, "credential-source-present", true,
                        "Die reale Devin-Credential-Quelle liefert einen eindeutigen nicht-leeren API-Key.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Add(checks, "credential-source-present", false, "Die reale Devin-Credential-Quelle ist nicht verfügbar: " + ex.Message);
                    return CreateReport(plugin.PluginId, agentName, agentVersion, started, checks);
                }

                var layout = new DevinOrchestrationLayoutFactory().CreateOrRefresh(
                    sessionRoot, devinServerName, access.EndpointUrl, TokenEnvironmentVariable, contractToolNames, bridgeSkill: false);
                VerifyDevinLayoutEvidence(layout, bearerToken, checks);

                var inventory = (_options.DevinInventoryScanner ?? new DevinUserToolingInventoryScanner()).Scan(layout.WorkingDirectory);
                checks.Add(inventory.CreateCertificationCheck());

                var launchRequest = new OrchestrationLaunchRequest(
                    devinServerName, access.EndpointUrl, TokenEnvironmentVariable, bearerToken,
                    layout.SessionRoot, layout.CreateConfigDirectories(), layout.WorkingDirectory,
                    layout.McpConfigPath, AgentName, contractToolNames);
                var launchSpec = plugin.CreateLaunchSpec(launchRequest);
                Add(checks, "native-executable", DevinNativeExecutableResolver.IsNativeDevin(launchSpec.FileName) && File.Exists(launchSpec.FileName),
                    "Der Start verwendet eine native devin.exe statt eines npm-/cmd-Shims.");
                var processStart = IsolatedAcpProcessFactory.Create(launchSpec);

                var factory = new OrchestratedAcpSessionFactory();
                session = await factory.StartAsync(processStart, plugin.AuthSpec, apiKey, null, ct).ConfigureAwait(false);
                agentName = GetNestedString(session.InitializeResult, "agentInfo", "title") ?? GetNestedString(session.InitializeResult, "agentInfo", "name");
                agentVersion = GetNestedString(session.InitializeResult, "agentInfo", "version");
                Add(checks, "authenticate-noninteractive", true,
                    "Der nicht-interaktive authenticate-Schritt über devin-browser/_meta.api_key wurde akzeptiert.");

                var sessionNew = await session.NewSessionAsync(launchSpec.WorkingDirectory, ct, plugin.RequestedSessionModeId).ConfigureAwait(false);
                var acpSessionId = GetString(sessionNew, "sessionId") ?? GetString(sessionNew, "id");
                Add(checks, "session-new-id", !string.IsNullOrWhiteSpace(acpSessionId), "session/new lieferte eine Session-ID.");
                if (string.IsNullOrWhiteSpace(acpSessionId))
                {
                    throw new InvalidOperationException("Ohne Session-ID ist keine sinnvolle Fortsetzung der Zertifizierung möglich.");
                }
                Add(checks, "permission-mode-smart", true,
                    "Der verbindliche Modus 'smart' wurde per validiertem session/set_mode etabliert (andernfalls hätte session/new fail-closed abgebrochen).");

                using var promptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                promptCts.CancelAfter(_options.PromptTimeout);
                var cliToolName = "mcp__" + devinServerName + "__" + CertifiedToolName;
                var prompt = "This is a machine-checked certification probe against a live server. Perform these steps in order: "
                    + $"1. Call the MCP tool {cliToolName} exactly once with empty arguments {{}}. "
                    + "2. Your final answer must contain PROBE_REAL_SERVER_DONE unchanged. Omitting it fails the certification.";
                var promptResult = await session.PromptAsync(acpSessionId, prompt, promptCts.Token).ConfigureAwait(false);
                Add(checks, "prompt-stop", GetString(promptResult, "stopReason") == "end_turn",
                    $"Der Zertifizierungsprompt endete mit stopReason '{GetString(promptResult, "stopReason") ?? "unbekannt"}'.");
                Add(checks, "no-permission-escalation", session.PermissionRequestsCancelled == 0,
                    $"Nicht bedienbare Berechtigungsanfragen im Zertifizierungsturn: {session.PermissionRequestsCancelled} (erwartet: 0).");

                await VerifyServerSideAuditAsync(scopeFactory, projectId, sessionId, checks, ct).ConfigureAwait(false);

                var rootPid = session.Process.Id;
                var rootStartTimeUtc = session.RootProcessStartTimeUtc;
                var descendants = session.GetCurrentDescendantProcessIdentities();
                await session.TerminateAsync(ct).ConfigureAwait(false);
                session = null;
                VerifyProcessTreeEnded(rootPid, rootStartTimeUtc, descendants, checks);
                VerifyTokenAbsentFromSessionFiles(layout.SessionRoot, bearerToken, checks);
            }
            finally
            {
                await server.EndSessionAsync(projectId, sessionId, CancellationToken.None).ConfigureAwait(false);
                if (bearerToken is not null)
                {
                    await VerifyRevokedTokenRejectedAsync(access.EndpointUrl, bearerToken, checks).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Add(checks, "unhandled-certification-error", false, ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (session is not null)
            {
                await session.TerminateAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }

        return CreateReport(plugin.PluginId, agentName, agentVersion, started, checks);
    }

    private static void VerifyDevinLayoutEvidence(DevinOrchestrationLayout layout, string bearerToken, List<OrchestrationCertificationCheck> checks)
    {
        var mcpConfig = File.ReadAllText(layout.McpConfigPath);
        Add(checks, "mcp-token-reference", mcpConfig.Contains("${" + TokenEnvironmentVariable + "}", StringComparison.Ordinal)
            && !mcpConfig.Contains(bearerToken, StringComparison.Ordinal),
            "Die MCP-Konfiguration enthält ausschließlich die Environment-Referenz — der Bearer-Wert liegt nur in der Kindprozessumgebung und wird von der CLI selbst expandiert.");
        Add(checks, "empty-working-directory", Directory.Exists(layout.WorkingDirectory) && !Directory.EnumerateFileSystemEntries(layout.WorkingDirectory).Any(),
            "Das Arbeitsverzeichnis existiert und ist vor dem Start leer.");
    }

    private static async Task VerifyRealServerHandshakePathsAsync(
        string endpointUrl, string bearerToken, List<OrchestrationCertificationCheck> checks, CancellationToken ct)
    {
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer " + bearerToken);
        client.DefaultRequestHeaders.Add("MCP-Protocol-Version", "2026-07-28");
        var discoverResponse = await client.PostAsJsonAsync(endpointUrl, new
        {
            jsonrpc = "2.0",
            id = "self-discover",
            method = "server/discover",
            @params = new { },
        }, ct).ConfigureAwait(false);
        var discoverBody = await discoverResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var modernPassed = discoverResponse.IsSuccessStatusCode
            && discoverBody.Contains("2026-07-28", StringComparison.Ordinal)
            && discoverBody.Contains("complete", StringComparison.Ordinal);
        Add(checks, "real-server-modern-discover", modernPassed,
            "Der reale Server beantwortet den modernen server/discover-Handshake autorisiert.");

        var legacyResponse = await client.PostAsJsonAsync(endpointUrl, new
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
        Add(checks, "real-server-legacy-initialize", legacyResponse.IsSuccessStatusCode && legacyBody.Contains("2025-03-26", StringComparison.Ordinal),
            "Der reale Server beantwortet den kontrollierten Legacy-initialize-Fallback autorisiert.");
        if (!modernPassed)
        {
            throw new InvalidOperationException("Der reale MCP-Server erfüllt den modernen Handshake nicht; die Zertifizierung wird fail-closed abgebrochen.");
        }
    }

    private static async Task VerifyServerSideAuditAsync(
        IServiceScopeFactory scopeFactory, Guid projectId, string sessionId,
        List<OrchestrationCertificationCheck> checks, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var entries = await db.ProjectOrchestrationAuditEntries.AsNoTracking()
            .Where(x => x.ProjectId == projectId && x.SessionId == sessionId && x.ToolName == CertifiedToolName)
            .ToListAsync(ct).ConfigureAwait(false);
        var successful = entries.Where(x => x.Outcome == "Success").ToArray();
        Add(checks, "real-server-tool-call-audited", successful.Length > 0,
            successful.Length > 0
                ? $"Der reale Server führte den tools/call '{CertifiedToolName}' der realen CLI autorisiert aus und auditierte ihn durable (Einträge: {entries.Count}). Die Autorisierung belegt den aus der Prozessumgebung expandierten Bearer-Header: Ohne korrekte Expansion hätte der Server den Aufruf mit UNAUTHORIZED vor der Ausführung verworfen."
                : $"Kein erfolgreicher Audit-Eintrag für '{CertifiedToolName}' am realen Server (Einträge gesamt: {entries.Count}) — der Werkzeugaufruf der CLI hat den realen Server nicht autorisiert erreicht.");
        Add(checks, "audit-error-format-untouched", entries.All(x => x.Outcome == "Success"),
            "Kein einziger Werkzeugaufruf der Zertifizierungssession endete am realen Server im Fehlerzustand.");
    }

    private static async Task VerifyRevokedTokenRejectedAsync(string endpointUrl, string bearerToken, List<OrchestrationCertificationCheck> checks)
    {
        try
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("Authorization", "Bearer " + bearerToken);
            var response = await client.PostAsJsonAsync(endpointUrl, new
            {
                jsonrpc = "2.0",
                id = "post-revoke",
                method = "tools/list",
                @params = new { },
            }, CancellationToken.None).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(CancellationToken.None).ConfigureAwait(false);
            Add(checks, "token-revoked-after-session", body.Contains("TOKEN_REVOKED", StringComparison.Ordinal),
                "Das Session-Token wurde nach dem kontrollierten Session-Ende mit TOKEN_REVOKED verworfen.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Add(checks, "token-revoked-after-session", false, "Widerrufsprüfung technisch fehlgeschlagen: " + ex.Message);
        }
    }

    private static void VerifyLayoutEvidence(CopilotOrchestrationLayout layout, string bearerToken, List<OrchestrationCertificationCheck> checks)
    {
        var mcpConfig = File.ReadAllText(layout.McpConfigPath);
        Add(checks, "mcp-token-reference", mcpConfig.Contains("${" + TokenEnvironmentVariable + "}", StringComparison.Ordinal)
            && !mcpConfig.Contains(bearerToken, StringComparison.Ordinal),
            "Die MCP-Konfiguration enthält ausschließlich die Environment-Referenz — der Bearer-Wert liegt nur in der Kindprozessumgebung und wird von der CLI selbst expandiert.");
        Add(checks, "empty-working-directory", Directory.Exists(layout.WorkingDirectory) && !Directory.EnumerateFileSystemEntries(layout.WorkingDirectory).Any(),
            "Das Arbeitsverzeichnis existiert und ist vor dem Start leer.");
    }

    private static void VerifyTokenAbsentFromSessionFiles(string sessionRoot, string bearerToken, List<OrchestrationCertificationCheck> checks)
    {
        if (!Directory.Exists(sessionRoot))
        {
            Add(checks, "token-not-in-session-files", true, "Sessionroot wurde nicht materialisiert.");
            return;
        }

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(sessionRoot, "*", SearchOption.AllDirectories))
        {
            try
            {
                if (File.ReadAllText(file).Contains(bearerToken, StringComparison.Ordinal))
                {
                    offenders.Add(Path.GetFileName(file));
                }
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
                : "Tokenfund im Sessionroot: " + string.Join(',', offenders.Distinct(StringComparer.Ordinal)));
    }

    private static void VerifyProcessTreeEnded(int rootPid, DateTime? rootProcessStartTimeUtc, IReadOnlyList<(int ProcessId, DateTime? StartTimeUtc)> descendants, List<OrchestrationCertificationCheck> checks)
    {
        Thread.Sleep(250);
        // Identitätsbewusst aus derselben Snapshot-Enumeration: Dieselbe PID kann vor und
        // nach dem Kill mit verschiedenen Startzeiten auftauchen; Distinct normalisiert
        // solche Paare bewusst nicht weg — beide Identitäten werden geprüft, was nur
        // konservativ zusätzliche Existenzprüfungen erzeugt.
        var survivors = descendants
            .Concat(WindowsProcessTree.GetDescendantProcessIdentities(rootPid, rootProcessStartTimeUtc))
            .Distinct()
            .Where(identity => WindowsProcessTree.ProcessExists(identity.ProcessId, identity.StartTimeUtc))
            .ToArray();
        var rootExists = WindowsProcessTree.ProcessExists(rootPid, rootProcessStartTimeUtc);
        Add(checks, "process-tree-ended", !rootExists && survivors.Length == 0,
            !rootExists && survivors.Length == 0
                ? "Wurzelprozess und beobachtete Kindprozesse sind vollständig beendet."
                : $"Prozessreste nach kontrolliertem Beenden: root={rootExists}, descendants={survivors.Length}.");
    }

    private static bool HasLoadSessionAndHttpMcp(JsonElement initialize)
    {
        if (!initialize.TryGetProperty("agentCapabilities", out var capabilities))
        {
            return false;
        }

        var load = capabilities.TryGetProperty("loadSession", out var loadElement) && loadElement.ValueKind == JsonValueKind.True;
        var http = capabilities.TryGetProperty("mcpCapabilities", out var mcp)
            && mcp.TryGetProperty("http", out var httpElement)
            && httpElement.ValueKind == JsonValueKind.True;
        return load && http;
    }

    private static string GetText(JsonElement update)
    {
        if (update.TryGetProperty("content", out var content))
        {
            if (content.ValueKind == JsonValueKind.String)
            {
                return content.GetString() ?? string.Empty;
            }

            if (content.ValueKind == JsonValueKind.Object && content.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                return text.GetString() ?? string.Empty;
            }
        }

        return GetString(update, "text") ?? string.Empty;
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

    /// <summary>Zentrale Nachredaktion aller Prüfpunkt-Details: Solange der Redaktionsscope des
    /// Zertifizierungslaufs aktiv ist, werden alle registrierten Secrets (Bearer-Token, API-Key)
    /// aus jedem Detail entfernt — auch aus technischen Ausnahmetexten, die Secret-Echos des
    /// Kindprozesses enthalten können.</summary>
    private static OrchestrationCertificationReport CreateReport(
        string pluginId,
        string? agentName,
        string? agentVersion,
        DateTimeOffset started,
        List<OrchestrationCertificationCheck> checks)
    {
        var redacted = checks
            .Select(check => new OrchestrationCertificationCheck(check.Id, check.Passed, OrchestrationSecretRedactor.Redact(check.Detail)))
            .ToArray();
        return new OrchestrationCertificationReport(pluginId, agentName, agentVersion, started, DateTimeOffset.UtcNow, redacted);
    }

    private static void Add(List<OrchestrationCertificationCheck> checks, string id, bool passed, string detail)
        => checks.Add(new OrchestrationCertificationCheck(id, passed, OrchestrationSecretRedactor.Redact(detail)));
}
