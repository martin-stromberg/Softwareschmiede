using System.Collections.Concurrent;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Fail-closed Registry für orchestrierungsfähige ACP-Plugins. Ein Plugin ist ohne vollständig erfolgreichen, versionsgleichen Zertifizierungsreport niemals freigegeben.</summary>
public sealed class OrchestrationPluginCertificationRegistry
{
    private readonly ConcurrentDictionary<string, OrchestrationCertificationReport> _certified = new(StringComparer.Ordinal);

    /// <summary>Übernimmt einen Zertifizierungsreport ausschließlich, wenn er erfolgreich und exakt für die vom Plugin geforderte Version ist.</summary>
    /// <param name="plugin">Zu bewertendes Plugin.</param>
    /// <param name="report">Zertifizierungsergebnis.</param>
    /// <returns><c>true</c>, wenn die Freigabe gespeichert wurde; andernfalls bleibt der fail-closed Zustand bestehen.</returns>
    public bool TryMarkCertified(IOrchestrationAcpPlugin plugin, OrchestrationCertificationReport report)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(report);
        if (!report.Succeeded
            || !string.Equals(report.PluginId, plugin.PluginId, StringComparison.Ordinal)
            || (plugin.CertificationRequirement is OrchestrationCertificationRequirement.VersionPinned pinned
                && !string.Equals(report.AgentVersion, pinned.ExpectedVersion, StringComparison.Ordinal)))
        {
            _certified.TryRemove(plugin.PluginId, out _);
            return false;
        }

        _certified[plugin.PluginId] = report;
        return true;
    }

    /// <summary>Prüft, ob ein Plugin aktuell als orchestrierungsfähig freigegeben ist.</summary>
    /// <param name="pluginId">Technische Plugin-ID.</param>
    /// <returns><c>true</c> nur bei vorhandener gültiger Zertifizierung.</returns>
    public bool IsOrchestrationCapable(string pluginId) => _certified.ContainsKey(pluginId);
}
