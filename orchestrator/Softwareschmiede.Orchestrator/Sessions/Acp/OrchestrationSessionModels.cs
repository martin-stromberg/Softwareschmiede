namespace Softwareschmiede.Orchestrator.Sessions.Acp;

/// <summary>Validierte kontrollierte Systemumgebungs-Overrides innerhalb eines Sessionroots.
/// Quellübernahme aus der WPF-Welt (OrchestrationModels), verschlankt auf die Bedürfnisse
/// der kopflosen Anwendung.</summary>
public sealed record OrchestrationHomeIsolation
{
    internal OrchestrationHomeIsolation(string sessionRoot, IReadOnlyDictionary<string, string> overrides)
    {
        SessionRoot = Path.GetFullPath(sessionRoot);
        Overrides = new Dictionary<string, string>(overrides, StringComparer.OrdinalIgnoreCase);
    }

    public string SessionRoot { get; }

    public IReadOnlyDictionary<string, string> Overrides { get; }

    public static OrchestrationHomeIsolation Create(string sessionRoot, IReadOnlyDictionary<string, string> overrides)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionRoot);
        ArgumentNullException.ThrowIfNull(overrides);
        return new OrchestrationHomeIsolation(sessionRoot,
            overrides.ToDictionary(pair => pair.Key, pair => CanonicalizeOverrideValue(pair.Key, pair.Value), StringComparer.OrdinalIgnoreCase));
    }

    private static string CanonicalizeOverrideValue(string key, string value)
    {
        if (string.Equals(key, "HOMEDRIVE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "HOMEPATH", StringComparison.OrdinalIgnoreCase))
            return value.Trim();
        return Path.GetFullPath(value);
    }
}

/// <summary>Konkrete Prozessstartbeschreibung einer Orchestrierungssession.</summary>
public sealed record OrchestrationLaunchSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> EnvironmentVariables,
    OrchestrationHomeIsolation? ControlledSystemEnvironmentOverrides = null)
{
    public IReadOnlySet<string> DeclaredEnvironmentKeys { get; } =
        new HashSet<string>(EnvironmentVariables.Keys, StringComparer.OrdinalIgnoreCase);
}
