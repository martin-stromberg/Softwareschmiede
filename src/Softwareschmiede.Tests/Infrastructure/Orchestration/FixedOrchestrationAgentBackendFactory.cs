using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Testfabrik mit festem Backend: Sie bildet die produktive Vertragsform der
/// auswahlauflösenden Factory nach, ohne Einstellungen lesen zu müssen, und protokolliert
/// jede Auflösung, damit Tests die Sessionstart-Factory-Nutzung nachweisen können.</summary>
internal sealed class FixedOrchestrationAgentBackendFactory(IOrchestrationAgentBackend backend) : IOrchestrationAgentBackendFactory
{
    /// <summary>Anzahl der Auflösungen (je Sessionstart genau eine).</summary>
    public int ResolutionCount => _resolutionCount;
    private int _resolutionCount;

    /// <inheritdoc/>
    public Task<IOrchestrationAgentBackend> CreateForCurrentSelectionAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _resolutionCount);
        return Task.FromResult(backend);
    }
}

/// <summary>Testfabrik mit auswahlgesteuerter Auflösung zwischen zwei Backends: Sie liest die
/// persistierte Plugin-Auswahl über denselben Scoped-Einstellungsdienst wie die produktive
/// Factory und bildet damit den produktiven Auflösungspfad inklusive Pluginwechsel ehrlich ab.
/// Unbekannte IDs werden wie produktiv fail-closed abgelehnt.</summary>
internal sealed class SelectionDrivenFakeBackendFactory : IOrchestrationAgentBackendFactory
{
    private readonly Func<IServiceScopeFactory> _scopeFactoryProvider;
    private readonly IReadOnlyDictionary<string, IOrchestrationAgentBackend> _backendsByPluginId;

    internal SelectionDrivenFakeBackendFactory(
        IServiceScopeFactory scopeFactory,
        IReadOnlyDictionary<string, IOrchestrationAgentBackend> backendsByPluginId)
        : this(() => scopeFactory, backendsByPluginId)
    {
    }

    /// <summary>Variante mit verzögert aufgelöstem Scope-Zugang für Harness-Verdrahtungen, bei denen
    /// die Factory vor dem Service-Provider erzeugt werden muss, die Auflösung aber ohnehin erst beim
    /// ersten Sessionstart stattfindet.</summary>
    internal SelectionDrivenFakeBackendFactory(
        Func<IServiceScopeFactory> scopeFactoryProvider,
        IReadOnlyDictionary<string, IOrchestrationAgentBackend> backendsByPluginId)
    {
        _scopeFactoryProvider = scopeFactoryProvider;
        _backendsByPluginId = backendsByPluginId;
    }

    /// <summary>Die aufgelösten Plugin-IDs in Reihenfolge (diagnostisch/testbar).</summary>
    public List<string> ResolvedPluginIds { get; } = [];
    private readonly object _sync = new();

    /// <inheritdoc/>
    public async Task<IOrchestrationAgentBackend> CreateForCurrentSelectionAsync(CancellationToken ct)
    {
        string pluginId;
        using (var scope = _scopeFactoryProvider().CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<Softwareschmiede.Application.Services.AppSettingService>();
            pluginId = await settings.GetScmOrchestrationPluginIdAsync(ct).ConfigureAwait(false);
        }

        lock (_sync)
        {
            ResolvedPluginIds.Add(pluginId);
        }

        return _backendsByPluginId.TryGetValue(pluginId, out var backend)
            ? backend
            : throw new InvalidOperationException($"Testfabrik: unbekannte Plugin-ID '{pluginId}'.");
    }
}
