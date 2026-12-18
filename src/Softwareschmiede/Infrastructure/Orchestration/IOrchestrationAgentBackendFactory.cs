namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Löst je Orchestrierungs-Sessionstart das zur aktuell persistierten Plugin-Auswahl
/// passende Agenten-Backend auf. Die Factory ist singleton-tauglich: Die Auswahl wird bei jedem
/// Aufruf erneut gelesen, damit eine geänderte Plugin-Auswahl ohne Anwendungsneustart verbindlich
/// wirkt. Unbekannte oder nicht registrierte Plugin-IDs werden fail-closed abgelehnt — es gibt
/// keinen stillen Fallback auf ein anderes Plugin.</summary>
public interface IOrchestrationAgentBackendFactory
{
    /// <summary>Liefert das Backend zur aktuell persistierten Orchestrierungs-Plugin-Auswahl.
    /// Wirft eine <see cref="InvalidOperationException"/>, wenn die persistierte Auswahl keinem
    /// registrierten Backend entspricht.</summary>
    Task<IOrchestrationAgentBackend> CreateForCurrentSelectionAsync(CancellationToken ct);
}

/// <summary>Zentrale, geheimnisfreie Anzeigenamen der Orchestrierungs-Plugins. Die Namen sind
/// bewusst versionsfrei und decken sich mit dem Zertifizierungskatalog; unbekannte IDs werden
/// unverändert durchgereicht, damit Diagnosen niemals eine falsche Plugin-Zuordnung vortäuschen.</summary>
public static class OrchestrationPluginDisplayNames
{
    /// <summary>Anzeigename des Copilot-Orchestrierungs-Plugins.</summary>
    public const string Copilot = "GitHub Copilot CLI";

    /// <summary>Anzeigename des Devin-Orchestrierungs-Plugins.</summary>
    public const string Devin = "Devin ACP";

    /// <summary>Löst den Anzeigenamen einer Plugin-ID auf. <see langword="null"/> oder leer
    /// bedeutet die Legacy-/Standardbindung (Copilot).</summary>
    public static string Resolve(string? pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return Copilot;
        return pluginId.Trim() switch
        {
            "github-copilot-cli" => Copilot,
            "devin-acp" => Devin,
            var other => other,
        };
    }

    /// <summary>Normalisiert eine persistierte Plugin-Bindung: <see langword="null"/> oder leere
    /// Werte stammen aus Legacy-Sessions vor der Plugin-Bindung und gelten als Copilot.</summary>
    public static string NormalizeBinding(string? persistedPluginId, string defaultPluginId)
        => string.IsNullOrWhiteSpace(persistedPluginId) ? defaultPluginId : persistedPluginId.Trim();
}
