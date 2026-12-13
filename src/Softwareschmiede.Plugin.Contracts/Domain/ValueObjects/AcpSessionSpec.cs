namespace Softwareschmiede.Domain.ValueObjects;

/// <summary>Startbeschreibung einer KI-CLI für den ACP-Pfad (Agent Client Protocol über stdio).
/// Plugins liefern die Spec über <c>IAiPlugin.GetAcpSessionSpecAsync</c>; der Host löst
/// <see cref="FileName"/> anschließend selbst auf und führt den ACP-Handshake durch.</summary>
public sealed record AcpSessionSpec
{
    /// <summary>Executable-Name oder -Pfad (darf nackter Befehlsname, <c>.cmd</c>/<c>.bat</c>-Shim oder absoluter Pfad sein).</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>Argumente für den Start (z. B. <c>acp</c> plus optionale Kommandozeilenparameter).</summary>
    public string Arguments { get; init; } = string.Empty;

    /// <summary>Arbeitsverzeichnis des CLI-Prozesses.</summary>
    public string WorkingDirectory { get; init; } = string.Empty;

    /// <summary>Zusätzliche Umgebungsvariablen des Prozesses (überschreiben die geerbte Umgebung).</summary>
    public IReadOnlyDictionary<string, string?> EnvironmentVariables { get; init; } = new Dictionary<string, string?>();

    /// <summary>Anzeigename des liefernden Plugins (für Diagnose/Protokoll).</summary>
    public string PluginName { get; init; } = string.Empty;

    /// <summary>Die beim Spec-Abruf übergebenen optionalen Parameter (für Diagnosezwecke).</summary>
    public string? OptionalParameters { get; init; }

    /// <summary>Optionaler ACP-Session-Modus, der nach dem Session-Setup über <c>session/set_mode</c> aktiviert werden soll.</summary>
    public string? RequestedSessionModeId { get; init; }
}
