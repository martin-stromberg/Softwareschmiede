namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Devin-spezifische Orchestrierungs-Launch-Strategie auf Grundlage der
/// abgeschlossenen Devin-ACP-Evidenz: natives `devin acp --process-model in-process`,
/// MCP-Injektion ausschließlich über die kontrollierte `%APPDATA%\devin\mcp_config.json`,
/// nicht-interaktive Authentifizierung über `devin-browser`/`_meta.api_key` und verbindlicher
/// Sessionmodus `smart`.</summary>
public sealed class DevinOrchestrationPlugin : IOrchestrationAcpPlugin
{
    private readonly DevinNativeExecutableResolver _resolver;
    private readonly string? _explicitExecutablePath;

    /// <summary>Erstellt die Devin-Orchestrierungsstrategie.</summary>
    public DevinOrchestrationPlugin(string? explicitExecutablePath = null)
    {
        _resolver = new DevinNativeExecutableResolver();
        _explicitExecutablePath = explicitExecutablePath;
    }

    internal DevinOrchestrationPlugin(DevinNativeExecutableResolver resolver, string? explicitExecutablePath = null)
    {
        _resolver = resolver;
        _explicitExecutablePath = explicitExecutablePath;
    }

    /// <inheritdoc/>
    public string PluginId => "devin-acp";

    /// <inheritdoc/>
    public OrchestrationCertificationRequirement CertificationRequirement { get; } =
        new OrchestrationCertificationRequirement.CompatibilityBased();

    /// <inheritdoc/>
    public OrchestrationPluginAuthSpec AuthSpec => OrchestrationPluginAuthSpec.DevinBrowser;

    /// <inheritdoc/>
    public OrchestrationPluginMcpInjectionMode McpInjectionMode => OrchestrationPluginMcpInjectionMode.ConfigFile;

    /// <inheritdoc/>
    public string? RequestedSessionModeId => "smart";

    /// <inheritdoc/>
    public OrchestrationLaunchSpec CreateLaunchSpec(OrchestrationLaunchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.AllowedTools.Count == 0)
            throw new ArgumentException("Die Orchestrierung benötigt mindestens ein ausdrücklich erlaubtes MCP-Werkzeug.", nameof(request));
        if (IsolatedAcpProcessFactory.IsSystemWhitelistedKey(request.TokenEnvironmentVariable))
            throw new ArgumentException("Die Token-Umgebungsvariable darf keinen System-Whitelistschlüssel überschreiben.", nameof(request));

        var executable = _resolver.Resolve(_explicitExecutablePath).NativePath;
        var home = request.GetConfigDirectory("Home");
        var appData = request.GetConfigDirectory("AppData");
        var localAppData = request.GetConfigDirectory("LocalAppData");
        var xdgConfig = request.GetConfigDirectory("XdgConfigHome");
        var xdgData = request.GetConfigDirectory("XdgDataHome");
        var xdgCache = request.GetConfigDirectory("XdgCacheHome");
        var temp = request.GetConfigDirectory("Temp");
        var controlledHome = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["HOME"] = home,
            ["USERPROFILE"] = home,
            ["APPDATA"] = appData,
            ["LOCALAPPDATA"] = localAppData,
            ["XDG_CONFIG_HOME"] = xdgConfig,
            ["XDG_DATA_HOME"] = xdgData,
            ["XDG_CACHE_HOME"] = xdgCache,
            ["TEMP"] = temp,
            ["TMP"] = temp,
        };
        if (OperatingSystem.IsWindows())
        {
            var (homeDrive, homePath) = DeriveWindowsHomeParts(home);
            controlledHome["HOMEDRIVE"] = homeDrive;
            controlledHome["HOMEPATH"] = homePath;
        }

        var isolation = OrchestrationHomeIsolation.Create(request.SessionRoot, controlledHome);
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [request.TokenEnvironmentVariable] = request.BearerToken,
        };
        return new OrchestrationLaunchSpec(
            executable,
            ["acp", "--process-model", "in-process"],
            request.WorkingDirectory,
            environment,
            isolation);
    }

    private static (string HomeDrive, string HomePath) DeriveWindowsHomeParts(string home)
    {
        var fullHome = Path.GetFullPath(home);
        var root = Path.GetPathRoot(fullHome);
        if (string.IsNullOrWhiteSpace(root) || root.Length < 3 || !char.IsAsciiLetter(root[0]) || root[1] != ':')
            throw new InvalidOperationException("Das kontrollierte Devin-Home liegt nicht auf einem lokalen Windows-Laufwerk; HOMEDRIVE/HOMEPATH können nicht sicher abgeleitet werden.");
        var relative = fullHome[root.Length..].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, '\\');
        return (root[..2], "\\" + relative);
    }
}
