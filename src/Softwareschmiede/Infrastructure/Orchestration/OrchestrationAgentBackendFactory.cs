using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Produktive Backend-Factory der smarten Orchestrierung. Sie liest je Sessionstart
/// über eine kurzlebige Scope die persistierte Plugin-Auswahl und liefert das benannt
/// registrierte Backend (Copilot oder Devin). Die Scope-Umgehung ist notwendig, weil der
/// Session-Manager singleton-lebzeitig und der <see cref="AppSettingService"/> scoped ist.
/// Unbekannte oder nicht registrierte Plugin-IDs werden fail-closed abgelehnt; es gibt keinen
/// stillen Fallback auf Copilot oder den klassischen Modus.</summary>
public sealed class OrchestrationAgentBackendFactory(
    IServiceScopeFactory scopeFactory,
    IEnumerable<IOrchestrationAgentBackend> backends,
    ILogger<OrchestrationAgentBackendFactory> logger) : IOrchestrationAgentBackendFactory
{
    private readonly IReadOnlyList<IOrchestrationAgentBackend> _backends = backends?.ToArray()
        ?? throw new ArgumentNullException(nameof(backends));

    /// <inheritdoc/>
    public async Task<IOrchestrationAgentBackend> CreateForCurrentSelectionAsync(CancellationToken ct)
    {
        string pluginId;
        using (var scope = scopeFactory.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            pluginId = await settings.GetScmOrchestrationPluginIdAsync(ct).ConfigureAwait(false);
        }

        var backend = _backends.FirstOrDefault(x => string.Equals(x.PluginId, pluginId, StringComparison.Ordinal));
        if (backend is null)
        {
            // Fail-closed: eine unbekannte Auswahl darf niemals still auf ein anderes Plugin
            // abgebildet werden, weil sonst Sessions unter falscher Plugin-Bindung entstünden.
            logger.LogError("Die persistierte Orchestrierungs-Plugin-Auswahl '{PluginId}' ist keinem registrierten Backend zugeordnet; der Sessionstart wird fail-closed abgelehnt.", pluginId);
            throw new InvalidOperationException($"Die ausgewählte Orchestrierungs-Plugin-ID '{pluginId}' ist unbekannt oder nicht registriert. Die smarte Orchestrierung startet keine Session unter einer unbekannten Plugin-Bindung.");
        }

        return backend;
    }
}
