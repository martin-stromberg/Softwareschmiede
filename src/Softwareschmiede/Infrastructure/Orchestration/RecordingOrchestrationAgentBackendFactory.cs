using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Testmodus-Backend-Factory der Orchestrierung: Sie löst wie die produktive Factory
/// die aktuell persistierte Plugin-Auswahl je Sessionstart über eine kurzlebige Scope auf,
/// liefert aber das prozesslose Aufzeichnungs-Backend — mit der jeweils angeforderten Plugin-ID
/// als ehrlichem Kontext im Aufzeichnungsprotokoll. Dadurch sind Pluginwechsel- und
/// Diagnoseflüsse in WPF-Ende-zu-Ende-Tests ohne externe Agentenprozesse deterministisch
/// nachstellbar. Die Registrierung erfolgt ausschließlich im explizit instrumentierten
/// Orchestrierungs-Testmodus.</summary>
public sealed class RecordingOrchestrationAgentBackendFactory(
    IServiceScopeFactory scopeFactory,
    string recordingFilePath,
    string? controlFilePath = null,
    IOrchestrationMcpServer? mcpServer = null) : IOrchestrationAgentBackendFactory
{
    private readonly object _sharedSync = new();
    // Geteilte Verbrauchsverfolgung der einmaligen Fault-Controls über alle je Sessionstart
    // neu erzeugten Backend-Instanzen hinweg — ein armiertes Fault wirkt prozessweit genau einmal.
    private readonly RecordingOrchestrationAgentBackend.RecordingOrchestrationTestControlState _controlState = new();

    /// <inheritdoc/>
    public async Task<IOrchestrationAgentBackend> CreateForCurrentSelectionAsync(CancellationToken ct)
    {
        string pluginId;
        using (var scope = scopeFactory.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            pluginId = await settings.GetScmOrchestrationPluginIdAsync(ct).ConfigureAwait(false);
        }

        // Anders als die produktive Factory ist die Aufzeichnung bewusst nicht fail-closed:
        // Sie bildet die angeforderte Auswahl — auch eine unbekannte — als Kontext ab, damit
        // Tests genau diese Fälle im produktiven Pfad darüber beobachten können.
        return new RecordingOrchestrationAgentBackend(recordingFilePath, pluginId, _sharedSync, controlFilePath, _controlState, mcpServer);
    }
}
