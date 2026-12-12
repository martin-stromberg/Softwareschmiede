using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Starteingabe für eine isolierte Orchestrierungssession.</summary>
/// <param name="McpServerName">Logischer Name des internen MCP-Servers.</param>
/// <param name="McpServerUrl">Loopback-URL des MCP-Endpunkts.</param>
/// <param name="TokenEnvironmentVariable">Name der Prozessumgebungsvariable mit dem Bearer-Token.</param>
/// <param name="BearerToken">Tatsächliches Token; wird ausschließlich in die Prozessumgebung gelegt.</param>
/// <param name="SessionRoot">Geschütztes Wurzelverzeichnis dieser Session.</param>
/// <param name="CopilotHome">Kontrolliertes `COPILOT_HOME`.</param>
/// <param name="CacheHome">Kontrolliertes `COPILOT_CACHE_HOME`.</param>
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
    string CopilotHome,
    string CacheHome,
    string WorkingDirectory,
    string McpConfigPath,
    string AgentName,
    IReadOnlyList<string> AllowedTools);

/// <summary>Konkrete Prozessstartbeschreibung einer Orchestrierungssession.</summary>
/// <param name="FileName">Native Executable.</param>
/// <param name="Arguments">Argumente als bereits getrennte Tokens.</param>
/// <param name="WorkingDirectory">Arbeitsverzeichnis.</param>
/// <param name="EnvironmentVariables">Vom Plugin deklarierte Umgebungsvariablen.</param>
public sealed record OrchestrationLaunchSpec(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> EnvironmentVariables)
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

    /// <summary>Exakt zertifizierte Agentenversion. Unbekannte Versionen gelten fail-closed als nicht orchestrierungsfähig.</summary>
    string RequiredAgentVersion { get; }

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
public sealed record OrchestratedAcpUpdateObservation(
    string? SessionId,
    string Kind,
    JsonElement RawUpdate,
    bool IsReplay,
    DateTimeOffset TimestampUtc);

/// <summary>Ergebnis der idempotenten Replay-Verarbeitung eines einzelnen Updates.</summary>
/// <param name="IsReplay">Ob das Update als Replay klassifiziert wurde.</param>
/// <param name="IsDuplicate">Ob die Wirkung dieses Updates bereits einmal angewendet wurde.</param>
/// <param name="ShouldApplyEffect">Ob Verlauf/Audit oder fachliche Wirkungen angewendet werden dürfen.</param>
/// <param name="Fingerprint">Stabiler Fingerabdruck der Update-Nutzlast.</param>
public sealed record AcpReplayProcessingResult(bool IsReplay, bool IsDuplicate, bool ShouldApplyEffect, string Fingerprint);
