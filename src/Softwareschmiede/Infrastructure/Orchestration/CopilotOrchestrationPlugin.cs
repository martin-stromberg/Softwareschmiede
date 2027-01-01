namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Copilot-spezifische Orchestrierungs-Launch-Strategie. Diese Klasse verändert nicht das klassische Copilot-PTY-Plugin.</summary>
public sealed class CopilotOrchestrationPlugin : IOrchestrationAcpPlugin
{
    /// <summary>Die in Schritt 1 einzige zertifizierte Copilot-CLI-Version.</summary>
    public const string CertifiedVersion = "1.0.125";

    private readonly CopilotNativeExecutableResolver _resolver;
    private readonly string? _explicitExecutablePath;

    /// <summary>Erstellt die Copilot-Orchestrierungsstrategie.</summary>
    /// <param name="explicitExecutablePath">Optionaler Pfad zu einer nativen `copilot.exe`.</param>
    public CopilotOrchestrationPlugin(string? explicitExecutablePath = null)
    {
        _resolver = new CopilotNativeExecutableResolver();
        _explicitExecutablePath = explicitExecutablePath;
    }

    internal CopilotOrchestrationPlugin(CopilotNativeExecutableResolver resolver, string? explicitExecutablePath = null)
    {
        _resolver = resolver;
        _explicitExecutablePath = explicitExecutablePath;
    }

    /// <inheritdoc/>
    public string PluginId => "github-copilot-cli";

    /// <inheritdoc/>
    public OrchestrationCertificationRequirement CertificationRequirement { get; } =
        new OrchestrationCertificationRequirement.VersionPinned(CertifiedVersion);

    /// <inheritdoc/>
    public OrchestrationPluginAuthSpec AuthSpec => OrchestrationPluginAuthSpec.None;

    /// <inheritdoc/>
    public OrchestrationPluginMcpInjectionMode McpInjectionMode => OrchestrationPluginMcpInjectionMode.ConfigFile;

    /// <inheritdoc/>
    public string? RequestedSessionModeId => null;

    /// <inheritdoc/>
    public OrchestrationLaunchSpec CreateLaunchSpec(OrchestrationLaunchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.AllowedTools.Count == 0)
            throw new ArgumentException("Die Orchestrierung benötigt mindestens ein ausdrücklich erlaubtes MCP-Werkzeug.", nameof(request));
        if (IsolatedAcpProcessFactory.IsSystemWhitelistedKey(request.TokenEnvironmentVariable)
            || request.TokenEnvironmentVariable.Equals("COPILOT_HOME", StringComparison.OrdinalIgnoreCase)
            || request.TokenEnvironmentVariable.Equals("COPILOT_CACHE_HOME", StringComparison.OrdinalIgnoreCase)
            || request.TokenEnvironmentVariable.Equals("COPILOT_AUTO_UPDATE", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Die Token-Umgebungsvariable darf keinen System- oder Copilot-Steuerungsschlüssel überschreiben.", nameof(request));
        var executable = _resolver.Resolve(_explicitExecutablePath).NativePath;
        var cliTools = request.AllowedTools.Select(tool => CopilotOrchestrationLayoutFactory.CliToolName(request.McpServerName, tool)).ToArray();
        var arguments = new List<string>
        {
            "--acp",
            "--additional-mcp-config",
            "@" + request.McpConfigPath,
            "--disable-builtin-mcps",
            "--no-custom-instructions",
            "--no-ask-user",
            "--no-remote",
            "--no-remote-export",
            "--available-tools=" + string.Join(',', cliTools),
            "--allow-tool",
        };
        arguments.AddRange(request.AllowedTools.Select(tool => request.McpServerName + "(" + tool + ")"));
        arguments.Add("--agent");
        arguments.Add(request.AgentName);
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["COPILOT_HOME"] = request.GetConfigDirectory("CopilotHome"),
            ["COPILOT_CACHE_HOME"] = request.GetConfigDirectory("CopilotCacheHome"),
            ["COPILOT_AUTO_UPDATE"] = "false",
            [request.TokenEnvironmentVariable] = request.BearerToken,
        };
        return new OrchestrationLaunchSpec(executable, arguments, request.WorkingDirectory, environment);
    }
}
