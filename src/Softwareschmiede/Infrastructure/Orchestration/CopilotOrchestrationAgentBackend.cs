using System.Text.Json;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Produktives Backend der Orchestrierungs-Sessions auf dem zertifizierten
/// Copilot-ACP-Fundament aus Schritt 1: erzeugt den sessiongebundenen internen MCP-Zugang
/// (Token), das geschützte isolierte Sessionlayout samt Agent-Profil (primärer
/// Systemprompt-Träger) und startet den nativen Copilot-Prozess über die isolierte
/// Prozessfabrik. Beim Neustart wird dasselbe Sessionverzeichnis wiederverwendet, damit
/// das kontrollierte <c>COPILOT_HOME</c> die Session-Historie für <c>session/load</c> behält.</summary>
public sealed class CopilotOrchestrationAgentBackend : IOrchestrationAgentBackend
{
    /// <summary>Logischer Name des internen MCP-Servers in der Copilot-Konfiguration.</summary>
    public const string McpServerName = "softwareschmiede";

    /// <summary>Name des anwendungsverwalteten Agentenprofils.</summary>
    public const string AgentName = "softwareschmiede-orchestrator";

    /// <summary>Name der Token-Umgebungsvariable im isolierten Prozess.</summary>
    public const string TokenEnvironmentVariable = "SWS_ORCHESTRATION_MCP_TOKEN";

    private readonly IOrchestrationMcpServer _mcpServer;
    private readonly CopilotOrchestrationPlugin _plugin;
    private readonly ILogger<CopilotOrchestrationAgentBackend> _logger;
    private readonly CopilotOrchestrationLayoutFactory _layoutFactory;

    /// <summary>Erstellt das Backend.</summary>
    public CopilotOrchestrationAgentBackend(
        IOrchestrationMcpServer mcpServer,
        ILogger<CopilotOrchestrationAgentBackend> logger,
        string? explicitExecutablePath = null,
        string? sourceCopilotHome = null)
    {
        _mcpServer = mcpServer;
        _logger = logger;
        _plugin = new CopilotOrchestrationPlugin(explicitExecutablePath);
        _layoutFactory = new CopilotOrchestrationLayoutFactory(sourceCopilotHome);
    }

    /// <inheritdoc/>
    public string PluginId => _plugin.PluginId;

    /// <inheritdoc/>
    public async Task<IOrchestrationAgentSession> StartAsync(OrchestrationAgentProcessLaunch launch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(launch);
        var access = await _mcpServer.StartSessionAsync(launch.ProjectId, launch.SessionKey, ct, userPromptOnly: launch.UserPromptOnly).ConfigureAwait(false);
        var secretScope = OrchestrationSecretRedactor.CreateScope();
        secretScope.Add(access.BearerToken);
        try
        {
            var toolNames = McpToolContract.Tools.Select(tool => tool.Name).ToArray();
            var layout = _layoutFactory.CreateOrRefresh(
                launch.SessionRootPath,
                McpServerName,
                access.EndpointUrl,
                TokenEnvironmentVariable,
                AgentName,
                toolNames,
                launch.SystemPromptMarkdown);
            var spec = _plugin.CreateLaunchSpec(new OrchestrationLaunchRequest(
                McpServerName,
                access.EndpointUrl,
                TokenEnvironmentVariable,
                access.BearerToken,
                layout.SessionRoot,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["CopilotHome"] = layout.CopilotHome,
                    ["CopilotCacheHome"] = layout.CacheHome,
                },
                layout.WorkingDirectory,
                layout.McpConfigPath,
                AgentName,
                toolNames));
            var processStart = IsolatedAcpProcessFactory.Create(spec);
            var mcpServerInjection = _plugin.McpInjectionMode == OrchestrationPluginMcpInjectionMode.SessionNewMcpServers
                ? new OrchestratedAcpMcpServerInjection(McpServerName, access.EndpointUrl, TokenEnvironmentVariable)
                : null;
            var session = await new OrchestratedAcpSessionFactory()
                .StartAsync(processStart, OrchestrationPluginAuthSpec.None, null, mcpServerInjection, ct)
                .ConfigureAwait(false);
            _logger.LogInformation("Copilot-Orchestrierungsprozess für Projekt {ProjektId} gestartet (Sessionkey {SessionKey}).", launch.ProjectId, launch.SessionKey);
            return new CopilotAgentSession(session, layout, secretScope);
        }
        catch
        {
            secretScope.Dispose();
            // Ein nicht gestarteter Prozess darf keinen nutzlosen Token hinterlassen.
            try { await _mcpServer.EndSessionAsync(launch.ProjectId, launch.SessionKey, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogWarning("Der MCP-Sessionzugang nach einem fehlgeschlagenen Orchestrierungsstart konnte nicht widerrufen werden. Fehler: {Fehler}", OrchestrationSecretRedactor.Redact(ex.Message)); }
            throw;
        }
    }

    private sealed class CopilotAgentSession(
        OrchestratedAcpSession inner,
        CopilotOrchestrationLayout layout,
        OrchestrationSecretRedactor.SecretRegistrationScope secretScope) : IOrchestrationAgentSession, IOrchestrationAgentSessionTerminationEvidence
    {
        public string? SessionId { get; private set; }

        public bool IsAgentProcessTreeTerminated => inner.ProcessEndVerified;

        public bool IsAgentProcessTerminationProofDegraded => inner.ProcessEndProofDegraded;

        public string? AgentProcessTerminationError => inner.ProcessTerminationError;

        public async Task<string> StartNewSessionAsync(CancellationToken ct)
        {
            var result = await inner.NewSessionAsync(layout.WorkingDirectory, ct).ConfigureAwait(false);
            var sessionId = GetString(result, "sessionId");
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new InvalidOperationException("Der Copilot-Agent hat bei session/new keine Session-ID geliefert.");
            SessionId = sessionId;
            return sessionId;
        }

        public async Task LoadSessionAsync(string sessionId, CancellationToken ct)
        {
            try
            {
                await inner.LoadSessionAsync(sessionId, layout.WorkingDirectory, ct).ConfigureAwait(false);
                SessionId = sessionId;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // session/load ist ausschließlich eine Optimierung. Jeder Fehlschlag — fachliche
                // RPC-Ablehnung, beschädigte Antwort oder Transportproblem in diesem optionalen
                // Schritt — macht die alte Session unbrauchbar und folgt dem verbindlichen
                // kontrollierten Neuaufbau statt eine Wiederholungsschleife zu sperren.
                throw new OrchestrationSessionLoadException($"Die Orchestrierungs-Session ist nicht ladbar: {ex.Message}", ex);
            }
        }

        public async Task SendPromptAndWaitTurnEndAsync(string prompt, CancellationToken ct)
        {
            if (SessionId is null)
                throw new InvalidOperationException("Die Orchestrierungs-Session hat noch keine Session-ID (session/new bzw. session/load fehlt).");
            await inner.PromptAsync(SessionId, prompt, ct).ConfigureAwait(false);
        }

        public async Task CancelActiveTurnAsync(CancellationToken ct)
        {
            if (SessionId is null)
                return;
            await inner.CancelTurnAsync(SessionId, ct).ConfigureAwait(false);
        }

        public IReadOnlyList<OrchestratedAcpUpdateObservation> DrainUpdates()
            => inner.DrainUpdates();

        public async ValueTask DisposeAsync()
        {
            try
            {
                await inner.TerminateAsync().ConfigureAwait(false);
            }
            finally
            {
                secretScope.Dispose();
            }
        }

        private static string? GetString(JsonElement element, string name)
            => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
    }
}
