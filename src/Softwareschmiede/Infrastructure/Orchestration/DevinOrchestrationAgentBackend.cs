using System.Text.Json;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Produktives Devin-ACP-Backend der smarten Orchestrierung. Es erzeugt den
/// sessiongebundenen internen MCP-Zugang, schreibt ausschließlich das kontrollierte isolierte
/// Devin-Home und authentifiziert den Prozess nicht-interaktiv mit dem realen Devin-Credential.
/// Das Secret selbst wird weder in die Prozessumgebung noch in Dateien der Session geschrieben.</summary>
public sealed class DevinOrchestrationAgentBackend : IOrchestrationAgentBackend
{
    /// <summary>Logischer Name des internen MCP-Servers in der Devin-Konfiguration.</summary>
    public const string McpServerName = "softwareschmiede";

    /// <summary>Name der Token-Umgebungsvariable im isolierten Prozess.</summary>
    public const string TokenEnvironmentVariable = "SWS_ORCHESTRATION_MCP_TOKEN";

    private readonly IOrchestrationMcpServer _mcpServer;
    private readonly ILogger<DevinOrchestrationAgentBackend> _logger;
    private readonly DevinOrchestrationPlugin _plugin;
    private readonly DevinOrchestrationLayoutFactory _layoutFactory;
    private readonly DevinCredentialProvider _credentialProvider;

    /// <summary>Erstellt das Backend.</summary>
    public DevinOrchestrationAgentBackend(
        IOrchestrationMcpServer mcpServer,
        ILogger<DevinOrchestrationAgentBackend> logger,
        string? explicitExecutablePath = null)
    {
        _mcpServer = mcpServer;
        _logger = logger;
        _plugin = new DevinOrchestrationPlugin(explicitExecutablePath);
        _layoutFactory = new DevinOrchestrationLayoutFactory();
        _credentialProvider = new DevinCredentialProvider();
    }

    /// <inheritdoc/>
    public string PluginId => _plugin.PluginId;

    /// <inheritdoc/>
    public async Task<IOrchestrationAgentSession> StartAsync(OrchestrationAgentProcessLaunch launch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(launch);
        var access = await _mcpServer.StartSessionAsync(launch.ProjectId, launch.SessionKey, ct).ConfigureAwait(false);
        try
        {
            var toolNames = McpToolContract.Tools.Select(tool => tool.Name).ToArray();
            var layout = _layoutFactory.CreateOrRefresh(
                launch.SessionRootPath,
                McpServerName,
                access.EndpointUrl,
                TokenEnvironmentVariable,
                toolNames,
                launch.SystemPromptMarkdown);
            var spec = _plugin.CreateLaunchSpec(new OrchestrationLaunchRequest(
                McpServerName,
                access.EndpointUrl,
                TokenEnvironmentVariable,
                access.BearerToken,
                layout.SessionRoot,
                layout.CreateConfigDirectories(),
                layout.WorkingDirectory,
                layout.McpConfigPath,
                AgentName: "softwareschmiede-orchestrator",
                AllowedTools: toolNames));
            var processStart = IsolatedAcpProcessFactory.Create(spec);
            var apiKey = _credentialProvider.ReadApiKey();
            var mcpServerInjection = _plugin.McpInjectionMode == OrchestrationPluginMcpInjectionMode.SessionNewMcpServers
                ? new OrchestratedAcpMcpServerInjection(McpServerName, access.EndpointUrl, TokenEnvironmentVariable)
                : null;
            var session = await new OrchestratedAcpSessionFactory()
                .StartAsync(processStart, _plugin.AuthSpec, apiKey, mcpServerInjection, ct)
                .ConfigureAwait(false);
            _logger.LogInformation("Devin-Orchestrierungsprozess für Projekt {ProjektId} gestartet (Sessionkey {SessionKey}).", launch.ProjectId, launch.SessionKey);
            return new DevinAgentSession(session, layout, _plugin.RequestedSessionModeId!, _mcpServer, launch.ProjectId, launch.SessionKey);
        }
        catch
        {
            try { await _mcpServer.EndSessionAsync(launch.ProjectId, launch.SessionKey, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception revokeEx) { _logger.LogWarning(revokeEx, "Der MCP-Sessionzugang nach einem fehlgeschlagenen Devin-Orchestrierungsstart konnte nicht widerrufen werden."); }
            throw;
        }
    }

    private sealed class DevinAgentSession(
        OrchestratedAcpSession inner,
        DevinOrchestrationLayout layout,
        string modeId,
        IOrchestrationMcpServer mcpServer,
        Guid projectId,
        string sessionKey) : IOrchestrationAgentSession
    {
        public string? SessionId { get; private set; }

        public async Task<string> StartNewSessionAsync(CancellationToken ct)
        {
            var result = await inner.NewSessionAsync(layout.WorkingDirectory, ct, modeId).ConfigureAwait(false);
            var sessionId = GetString(result, "sessionId") ?? GetString(result, "id");
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new InvalidOperationException("Der Devin-Agent hat bei session/new keine Session-ID geliefert.");
            SessionId = sessionId;
            return sessionId;
        }

        public async Task LoadSessionAsync(string sessionId, CancellationToken ct)
        {
            try
            {
                await inner.LoadSessionAsync(sessionId, layout.WorkingDirectory, ct, modeId).ConfigureAwait(false);
                SessionId = sessionId;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Nach session/load ist die fachliche Fortsetzung untrennbar an den verbindlichen
                // smart-Modus gekoppelt. Jeder Load-, Validierungs- oder set_mode-Fehler ist daher
                // keine nutzbare Session und muss den kontrollierten Neuaufbau auslösen.
                throw new OrchestrationSessionLoadException("Die Devin-Orchestrierungs-Session ist nicht ladbar oder der verbindliche Modus kann nicht etabliert werden: " + ex.Message, ex);
            }
        }

        public async Task SendPromptAndWaitTurnEndAsync(string prompt, CancellationToken ct)
        {
            if (SessionId is null)
                throw new InvalidOperationException("Die Orchestrierungs-Session hat noch keine Session-ID.");
            await inner.PromptAsync(SessionId, prompt, ct).ConfigureAwait(false);
        }

        public IReadOnlyList<OrchestratedAcpUpdateObservation> DrainUpdates()
            => inner.DrainUpdates();

        public async ValueTask DisposeAsync()
        {
            await inner.TerminateAsync().ConfigureAwait(false);
            await mcpServer.EndSessionAsync(projectId, sessionKey, CancellationToken.None).ConfigureAwait(false);
        }

        private static string? GetString(JsonElement element, string name)
            => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
    }
}
