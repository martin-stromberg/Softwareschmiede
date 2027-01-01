using System.Text.RegularExpressions;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Plugin-spezifische Isolation der projektbezogenen Orchestrierungs-Sessionroots.
/// Das Projektroot selbst ist nur noch der gemeinsame Container; jede Plugin-ID erhält einen
/// eigenen geschützten Teilbaum, damit ein kontrolliert erhaltener Alt-Plugin-Bestand beim
/// Pluginwechsel niemals als fremdes nicht-leeres Layout des Ziel-Plugins interpretiert wird.</summary>
public static partial class OrchestrationSessionRootLayout
{
    /// <summary>Liefert den plugin-eigenen Sessionroot unterhalb des projektbezogenen Containers.</summary>
    /// <param name="projectSessionRoot">Projektbezogener gemeinsamer Container.</param>
    /// <param name="pluginId">Stabile Plugin-ID; nur Pfad-sichere Zeichen sind zulässig.</param>
    public static string GetPluginSessionRoot(string projectSessionRoot, string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId) || !SafePluginIdRegex().IsMatch(pluginId))
            throw new InvalidOperationException("Die Orchestrierungs-Plugin-ID ist nicht pfadsicher; es wird kein gemeinsames Sessionroot verwendet.");
        return Path.Combine(Path.GetFullPath(projectSessionRoot), "plugins", pluginId.Trim());
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex SafePluginIdRegex();
}
