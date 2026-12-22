using System.Text.Json;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Produktives Devin-ACP-Backend der smarten Orchestrierung. Es erzeugt den
/// sessiongebundenen internen MCP-Zugang, schreibt ausschließlich das kontrollierte isolierte
/// Devin-Home und authentifiziert den Prozess nicht-interaktiv mit dem realen Devin-Credential.
/// Das Secret selbst wird weder in die Prozessumgebung noch in Dateien der Session geschrieben.</summary>
public sealed class DevinOrchestrationAgentBackend : IOrchestrationAgentBackend, IOrchestrationUserToolingInventoryDiagnostics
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
    private readonly DevinUserToolingInventoryScanner _inventoryScanner;
    private readonly IReadOnlyDictionary<string, string> _additionalEnvironmentVariables;
    private readonly Action<string>? _mcpConfigMutationBeforeStart;
    private volatile string? _userToolingInventorySummary;

    /// <summary>Erstellt das Backend.</summary>
    public DevinOrchestrationAgentBackend(
        IOrchestrationMcpServer mcpServer,
        ILogger<DevinOrchestrationAgentBackend> logger,
        string? explicitExecutablePath = null,
        ICredentialStore? credentialStore = null)
        : this(mcpServer, logger, new DevinCredentialProvider(), new DevinUserToolingInventoryScanner(), null, explicitExecutablePath, credentialStore)
    {
    }

    internal DevinOrchestrationAgentBackend(
        IOrchestrationMcpServer mcpServer,
        ILogger<DevinOrchestrationAgentBackend> logger,
        DevinCredentialProvider credentialProvider,
        DevinUserToolingInventoryScanner inventoryScanner,
        IReadOnlyDictionary<string, string>? additionalEnvironmentVariables,
        string? explicitExecutablePath = null,
        ICredentialStore? credentialStore = null,
        Action<string>? mcpConfigMutationBeforeStart = null,
        string? skillSourceDirectoryOverride = null)
    {
        _mcpServer = mcpServer;
        _logger = logger;
        // Ein verbindlich übergebener expliziter Pfad hat höhere Priorität als die persistierte
        // Plugin-Einstellung und benötigt den CredentialStore daher nicht. Nur ohne solchen Pfad
        // bleibt die Auflösung fail-closed, wenn der Store fehlt: Dann wäre nicht nachweisbar, ob
        // eine persistierte verbindliche Konfiguration existiert.
        var resolver = credentialStore is not null
            ? DevinNativeExecutableResolver.CreateProduction(credentialStore)
            : !string.IsNullOrWhiteSpace(explicitExecutablePath)
                ? new DevinNativeExecutableResolver()
                : DevinNativeExecutableResolver.CreateProduction(null);
        _plugin = new DevinOrchestrationPlugin(resolver, explicitExecutablePath);
        _layoutFactory = new DevinOrchestrationLayoutFactory(skillSourceDirectoryOverride);
        _credentialProvider = credentialProvider;
        _inventoryScanner = inventoryScanner;
        _additionalEnvironmentVariables = additionalEnvironmentVariables is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(additionalEnvironmentVariables, StringComparer.OrdinalIgnoreCase);
        _mcpConfigMutationBeforeStart = mcpConfigMutationBeforeStart;
    }

    /// <inheritdoc/>
    public string PluginId => _plugin.PluginId;

    /// <inheritdoc/>
    string? IOrchestrationUserToolingInventoryDiagnostics.UserToolingInventorySummary => _userToolingInventorySummary;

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
                toolNames,
                launch.SystemPromptMarkdown);
            _mcpConfigMutationBeforeStart?.Invoke(layout.McpConfigPath);
            var inventory = _inventoryScanner.Scan(layout.WorkingDirectory);
            _userToolingInventorySummary = inventory.CreateUserFacingSummary();
            if (inventory.HasNameCollision)
            {
                throw new InvalidOperationException("Die benutzerbezogene Devin-/MCP-Konfiguration belegt den internen Orchestrierungs-Namensraum und ist fail-closed nicht zulässig. " + inventory.CreateSecretFreeSummary());
            }

            if (inventory.UnreadableInventoryFileCount > 0)
            {
                // Eine unleserliche oder nicht parsebare Konfiguration ist keine nachweisbar leere
                // Inventarmenge: Sie könnte gerade die fail-closed Namenskollision enthalten.
                // Die Laufzeit ist daher nicht weniger streng als die Aktivierungsprobe.
                throw new InvalidOperationException("Die benutzerbezogene Devin-/MCP-Konfiguration enthält nicht lesbare oder fehlerhafte Konfigurationsdateien; die Orchestrierung wird sicherheitshalber nicht gestartet. " + inventory.CreateSecretFreeSummary());
            }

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
            ApplyAdditionalEnvironmentVariables(processStart);
            var apiKey = _credentialProvider.ReadApiKey();
            secretScope.Add(apiKey);
            var mcpServerInjection = _plugin.McpInjectionMode == OrchestrationPluginMcpInjectionMode.SessionNewMcpServers
                ? new OrchestratedAcpMcpServerInjection(McpServerName, access.EndpointUrl, TokenEnvironmentVariable)
                : null;
            var session = await new OrchestratedAcpSessionFactory()
                .StartAsync(processStart, _plugin.AuthSpec, apiKey, mcpServerInjection, ct)
                .ConfigureAwait(false);
            _logger.LogInformation("Devin-Orchestrierungsprozess für Projekt {ProjektId} gestartet (Sessionkey {SessionKey}).", launch.ProjectId, launch.SessionKey);
            return new DevinAgentSession(session, layout, _plugin.RequestedSessionModeId!, _mcpServer, launch.ProjectId, launch.SessionKey, spec.FileName, secretScope);
        }
        catch
        {
            secretScope.Dispose();
            await TryRevokeFailedStartAccessAsync(launch).ConfigureAwait(false);
            throw;
        }
    }

    private async Task TryRevokeFailedStartAccessAsync(OrchestrationAgentProcessLaunch launch)
    {
        var timeout = TimeSpan.FromSeconds(5);
        using var timeoutCts = new CancellationTokenSource(timeout);
        var revocationTask = _mcpServer.EndSessionAsync(launch.ProjectId, launch.SessionKey, timeoutCts.Token);
        var completed = await Task.WhenAny(revocationTask, Task.Delay(timeout, CancellationToken.None)).ConfigureAwait(false);
        if (completed != revocationTask)
        {
            try { timeoutCts.Cancel(); }
            catch (ObjectDisposedException) { }
            _ = revocationTask.ContinueWith(
                static (faulted, _) => { _ = faulted.Exception; },
                null,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            _logger.LogWarning("Der MCP-Sessionzugang nach einem fehlgeschlagenen Devin-Orchestrierungsstart überschritt beim Widerruf das interne Zeitlimit von {Sekunden} s.", timeout.TotalSeconds);
            return;
        }
        try
        {
            await revocationTask.ConfigureAwait(false);
        }
        catch (Exception revokeEx)
        {
            _logger.LogWarning(revokeEx, "Der MCP-Sessionzugang nach einem fehlgeschlagenen Devin-Orchestrierungsstart konnte nicht widerrufen werden.");
        }
    }

    private void ApplyAdditionalEnvironmentVariables(IsolatedAcpProcessStart processStart)
    {
        foreach (var pair in _additionalEnvironmentVariables)
        {
            if (IsolatedAcpProcessFactory.IsSystemWhitelistedKey(pair.Key))
                throw new InvalidOperationException("Die zusätzliche isolierte Test-/Infrastrukturvariable '" + pair.Key + "' darf keinen System-Whitelistschlüssel überschreiben.");
            if (string.Equals(pair.Key, TokenEnvironmentVariable, StringComparison.OrdinalIgnoreCase) || processStart.StartInfo.Environment.ContainsKey(pair.Key))
                throw new InvalidOperationException("Die zusätzliche isolierte Test-/Infrastrukturvariable '" + pair.Key + "' kollidiert mit einer kontrollierten Orchestrierungsvariable.");
            processStart.StartInfo.Environment[pair.Key] = pair.Value;
        }
    }

    private sealed class DevinAgentSession(
        OrchestratedAcpSession inner,
        DevinOrchestrationLayout layout,
        string modeId,
        IOrchestrationMcpServer mcpServer,
        Guid projectId,
        string sessionKey,
        string executablePath,
        OrchestrationSecretRedactor.SecretRegistrationScope secretScope) : IOrchestrationAgentSession, IOrchestrationAgentSessionTerminationEvidence
    {
        public string? SessionId { get; private set; }

        public bool IsAgentProcessTreeTerminated => inner.ProcessEndVerified;

        public bool IsAgentProcessTerminationProofDegraded => inner.ProcessEndProofDegraded;

        public string? AgentProcessTerminationError => inner.ProcessTerminationError;

        public async Task<string> StartNewSessionAsync(CancellationToken ct)
        {
            var result = await inner.NewSessionAsync(layout.WorkingDirectory, ct, modeId).ConfigureAwait(false);
            var sessionId = GetString(result, "sessionId") ?? GetString(result, "id");
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new InvalidOperationException("Der Devin-Agent hat bei session/new keine Session-ID geliefert.");
            SessionId = sessionId;
            DevinAgentFingerprintStore.WriteCurrent(layout.AgentFingerprintPath, executablePath);
            return sessionId;
        }

        public async Task LoadSessionAsync(string sessionId, CancellationToken ct)
        {
            var persistedFingerprint = DevinAgentFingerprintStore.TryRead(layout.AgentFingerprintPath);
            if (!DevinAgentFingerprintStore.MatchesCurrentExecutable(persistedFingerprint, executablePath))
            {
                throw new OrchestrationSessionLoadException("Der gespeicherte Devin-Agent-Fingerprint passt nicht zur aktuellen nativen Executable; session/load wird wegen CLI-Update-Verdacht fail-closed übersprungen.");
            }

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
                try
                {
                    await mcpServer.EndSessionAsync(projectId, sessionKey, CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    secretScope.Dispose();
                }
            }
        }

        private static string? GetString(JsonElement element, string name)
            => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
    }
}
