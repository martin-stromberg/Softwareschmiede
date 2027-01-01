using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Diskriminierte Zertifizierungsanforderung eines Orchestrierungs-Plugins.</summary>
public abstract record OrchestrationCertificationRequirement
{
    private OrchestrationCertificationRequirement()
    {
    }

    /// <summary>Exakt eine gepinnte Agentenversion ist zulässig.</summary>
    public sealed record VersionPinned(string ExpectedVersion) : OrchestrationCertificationRequirement;

    /// <summary>Die funktionale Kompatibilität wird versionsunabhängig geprüft.</summary>
    public sealed record CompatibilityBased() : OrchestrationCertificationRequirement;
}

/// <summary>Authentifizierungsvertrag eines Orchestrierungs-Plugins.</summary>
/// <param name="RequiresAuthentication">Ob nach initialize ein authenticate-Schritt erforderlich ist.</param>
/// <param name="MethodId">Die verbindliche ACP-Auth-Method-ID.</param>
/// <param name="MetaApiKeyParameterName">Name des API-Key-Felds unterhalb von `_meta`.</param>
/// <param name="SecretSource">Nicht-interaktive Secretquelle (geheimnisfreie Beschreibung).</param>
public sealed record OrchestrationPluginAuthSpec(
    bool RequiresAuthentication,
    string? MethodId,
    string? MetaApiKeyParameterName,
    string? SecretSource)
{
    /// <summary>Kein Authentifizierungsschritt.</summary>
    public static OrchestrationPluginAuthSpec None { get; } = new(false, null, null, null);

    /// <summary>Devin-ACP-Authentifizierung über `devin-browser` und `_meta.api_key`.</summary>
    public static OrchestrationPluginAuthSpec DevinBrowser { get; } = new(true, "devin-browser", "api_key", "reale %APPDATA%\\devin\\credentials.toml (nur lesend im Hostprozess)");
}

/// <summary>Kanal der MCP-Server-Injektion.</summary>
public enum OrchestrationPluginMcpInjectionMode
{
    /// <summary>Serverkonfiguration in einer kontrollierten persistenten MCP-Konfigurationsdatei.</summary>
    ConfigFile,

    /// <summary>Transiente Übergabe im `session/new`-/`session/load`-Payload.</summary>
    SessionNewMcpServers,
}

/// <summary>Validierte kontrollierte Systemumgebungs-Overrides innerhalb eines Sessionroots.</summary>
public sealed record OrchestrationHomeIsolation
{
    internal OrchestrationHomeIsolation(string sessionRoot, IReadOnlyDictionary<string, string> overrides)
    {
        SessionRoot = Path.GetFullPath(sessionRoot);
        Overrides = new Dictionary<string, string>(overrides, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Kanonisches geschütztes Sessionroot.</summary>
    public string SessionRoot { get; }

    /// <summary>Kontrollierte Systemschlüssel und Zielwerte.</summary>
    public IReadOnlyDictionary<string, string> Overrides { get; }

    /// <summary>Erzeugt das Value Object mit kanonischen Pfaden.</summary>
    public static OrchestrationHomeIsolation Create(string sessionRoot, IReadOnlyDictionary<string, string> overrides)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionRoot);
        ArgumentNullException.ThrowIfNull(overrides);
        return new OrchestrationHomeIsolation(sessionRoot,
            overrides.ToDictionary(pair => pair.Key, pair => CanonicalizeOverrideValue(pair.Key, pair.Value), StringComparer.OrdinalIgnoreCase));
    }

    private static string CanonicalizeOverrideValue(string key, string value)
    {
        // HOMEDRIVE/HOMEPATH sind Windows-spezifische Teilwerte desselben vollqualifizierten
        // Home-Pfads. Sie dürfen nicht einzeln durch Path.GetFullPath gegen das aktuelle
        // Host-Arbeitsverzeichnis aufgelöst werden; die IsolatedAcpProcessFactory validiert sie
        // paarweise und kanonisch gegen das Sessionroot.
        if (string.Equals(key, "HOMEDRIVE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "HOMEPATH", StringComparison.OrdinalIgnoreCase))
            return value.Trim();
        return Path.GetFullPath(value);
    }
}

/// <summary>Starteingabe für eine isolierte Orchestrierungssession.</summary>
/// <param name="McpServerName">Logischer Name des internen MCP-Servers.</param>
/// <param name="McpServerUrl">Loopback-URL des MCP-Endpunkts.</param>
/// <param name="TokenEnvironmentVariable">Name der Prozessumgebungsvariable mit dem Bearer-Token.</param>
/// <param name="BearerToken">Tatsächliches Token; wird ausschließlich in die Prozessumgebung gelegt.</param>
/// <param name="SessionRoot">Geschütztes Wurzelverzeichnis dieser Session.</param>
/// <param name="ConfigDirectories">Plugin-neutral benannte kontrollierte Konfigurationsverzeichnisse innerhalb des Sessionroots.</param>
/// <param name="WorkingDirectory">Leeres, Repo-fernes Arbeitsverzeichnis.</param>
/// <param name="McpConfigPath">Sitzungsspezifische MCP-Konfigurationsdatei.</param>
/// <param name="AgentName">Anwendungsverwalteter Agentenname.</param>
/// <param name="AllowedTools">Die ausschließlich sichtbaren MCP-Werkzeugnamen ohne Serverpräfix.</param>
public sealed record OrchestrationLaunchRequest(
    string McpServerName,
    string McpServerUrl,
    string TokenEnvironmentVariable,
    string BearerToken,
    string SessionRoot,
    IReadOnlyDictionary<string, string> ConfigDirectories,
    string WorkingDirectory,
    string McpConfigPath,
    string AgentName,
    IReadOnlyList<string> AllowedTools)
{
    /// <summary>Liefert ein benanntes kontrolliertes Konfigurationsverzeichnis oder wirft fail-closed.</summary>
    public string GetConfigDirectory(string key)
        => ConfigDirectories.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException("Die Orchestrierungs-Starteingabe enthält kein kontrolliertes Verzeichnis '" + key + "'.");
}

/// <summary>Konkrete Prozessstartbeschreibung einer Orchestrierungssession.</summary>
/// <param name="FileName">Native Executable.</param>
/// <param name="Arguments">Argumente als bereits getrennte Tokens.</param>
/// <param name="WorkingDirectory">Arbeitsverzeichnis.</param>
/// <param name="EnvironmentVariables">Vom Plugin deklarierte normale Umgebungsvariablen.</param>
/// <param name="ControlledSystemEnvironmentOverrides">Intern erzeugte validierte Systemumgebungs-Overrides.</param>
public sealed record OrchestrationLaunchSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> EnvironmentVariables,
    OrchestrationHomeIsolation? ControlledSystemEnvironmentOverrides = null)
{
    /// <summary>Namen der ausdrücklich deklarierten, nicht systemischen Umgebungsschlüssel.</summary>
    public IReadOnlySet<string> DeclaredEnvironmentKeys { get; } =
        new HashSet<string>(EnvironmentVariables.Keys, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Pluginneutraler Vertrag eines ACP-fähigen Orchestrierungskandidaten.</summary>
public interface IOrchestrationAcpPlugin
{
    /// <summary>Stabile technische Plugin-ID.</summary>
    string PluginId { get; }

    /// <summary>Plugin-spezifische Zertifizierungsanforderung.</summary>
    OrchestrationCertificationRequirement CertificationRequirement { get; }

    /// <summary>Authentifizierungsvertrag des Plugins.</summary>
    OrchestrationPluginAuthSpec AuthSpec { get; }

    /// <summary>Deklarierter MCP-Injektionskanal.</summary>
    OrchestrationPluginMcpInjectionMode McpInjectionMode { get; }

    /// <summary>Optionaler verbindlich anzufordernder ACP-Sessionmodus.</summary>
    string? RequestedSessionModeId { get; }

    /// <summary>Erzeugt die plugin-spezifische isolierte Startbeschreibung.</summary>
    /// <param name="request">Pluginneutrale Starteingabe.</param>
    /// <returns>Startbeschreibung für den nativen Agentenprozess.</returns>
    OrchestrationLaunchSpec CreateLaunchSpec(OrchestrationLaunchRequest request);
}

/// <summary>Einzelner maschinell auswertbarer Zertifizierungsprüfpunkt.</summary>
/// <param name="Id">Stabile Prüfpunkt-ID.</param>
/// <param name="Passed">Ob der Prüfpunkt bestanden wurde.</param>
/// <param name="Detail">Geheimnisfreie technische Begründung oder Beobachtung.</param>
public sealed record OrchestrationCertificationCheck(string Id, bool Passed, string Detail);

/// <summary>Gesamtergebnis einer Orchestrierungs-Plugin-Zertifizierung.</summary>
/// <param name="PluginId">Geprüftes Plugin.</param>
/// <param name="AgentName">Agentenname aus dem Handshake.</param>
/// <param name="AgentVersion">Agentenversion aus dem Handshake.</param>
/// <param name="StartedUtc">Startzeitpunkt.</param>
/// <param name="CompletedUtc">Endzeitpunkt.</param>
/// <param name="Checks">Alle ausgeführten Einzelprüfungen.</param>
public sealed record OrchestrationCertificationReport(
    string PluginId,
    string? AgentName,
    string? AgentVersion,
    DateTimeOffset StartedUtc,
    DateTimeOffset CompletedUtc,
    IReadOnlyList<OrchestrationCertificationCheck> Checks)
{
    /// <summary>Die Zertifizierung ist nur bei mindestens einem Prüfpunkt und ausschließlich bestandenen Prüfpunkten erfolgreich.</summary>
    public bool Succeeded => Checks.Count > 0 && Checks.All(check => check.Passed);

    /// <summary>Fehlgeschlagene Prüfpunkte in stabiler Reihenfolge.</summary>
    public IReadOnlyList<OrchestrationCertificationCheck> FailedChecks => Checks.Where(check => !check.Passed).ToArray();
}

/// <summary>Beobachtetes Session-Update der generischen Orchestrierungshülle.</summary>
/// <param name="SessionId">Zugehörige ACP-Session.</param>
/// <param name="Kind">ACP-`sessionUpdate`-Art.</param>
/// <param name="RawUpdate">Vollständige rohe Update-Nutzlast.</param>
/// <param name="IsReplay">Ob das Update im Antwortfenster eines `session/load` eingetroffen ist.</param>
/// <param name="TimestampUtc">Empfangszeitpunkt.</param>
/// <param name="IsHostGenerated">Ob der Eintrag hostseitig kuratiert erzeugt wurde statt als
/// agentenkontrollierte ACP-Nutzlast eingegangen zu sein. Nur solche Einträge dürfen auf
/// hosteigene Audit-Updatearten abgebildet werden; ein Agent kann denselben Kind-String sonst
/// zur Verlaufs-Täuschung senden.</param>
public sealed record OrchestratedAcpUpdateObservation(
    string? SessionId,
    string Kind,
    JsonElement RawUpdate,
    bool IsReplay,
    DateTimeOffset TimestampUtc,
    bool IsHostGenerated = false);

/// <summary>Ergebnis der idempotenten Replay-Verarbeitung eines einzelnen Updates.</summary>
/// <param name="IsReplay">Ob das Update als Replay klassifiziert wurde.</param>
/// <param name="IsDuplicate">Ob die Wirkung dieses Updates bereits einmal angewendet wurde.</param>
/// <param name="ShouldApplyEffect">Ob Verlauf/Audit oder fachliche Wirkungen angewendet werden dürfen.</param>
/// <param name="Fingerprint">Stabiler Fingerabdruck der Update-Nutzlast.</param>
public sealed record AcpReplayProcessingResult(bool IsReplay, bool IsDuplicate, bool ShouldApplyEffect, string Fingerprint);
