using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.App.Services;

/// <summary>
/// Persistiert den Zugeklappt-Zustand der Aufgabenlisten-Gruppen je Ansicht (Seitenleiste,
/// Dashboard) über <see cref="AppSettingService"/> in eigenen DI-Scopes (Muster
/// <see cref="WorkItemListModeService"/>/<see cref="DarkModeService"/>). Der Wert ist ein
/// JSON-Sammelobjekt <c>{ "&lt;WorkItemListMode-Name&gt;": [ "&lt;Gruppenschlüssel&gt;", … ] }</c>
/// je Ansicht — neue Schlüssel ohne Altbestand, daher Enum-Namen direkt (<c>Ai</c>, nicht <c>Ki</c>).
/// </summary>
public sealed class WorkItemGroupCollapseService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<WorkItemGroupCollapseService> _logger;

    /// <inheritdoc cref="WorkItemGroupCollapseService"/>
    public WorkItemGroupCollapseService(IServiceScopeFactory scopeFactory, ILogger<WorkItemGroupCollapseService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <summary>Lädt den gespeicherten Zugeklappt-Zustand der Seitenleisten-Aufgabenliste.</summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Den gespeicherten Zustand oder einen leeren Zustand (alles aufgeklappt) bei fehlendem/ungültigem Wert.</returns>
    public Task<WorkItemGroupCollapseState> LoadMenuStateAsync(CancellationToken ct = default)
        => LoadStateAsync(AppSettingService.ActiveWorkItemsGroupCollapseKey, ct);

    /// <summary>Lädt den gespeicherten Zugeklappt-Zustand der Dashboard-Aufgabenliste.</summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Den gespeicherten Zustand oder einen leeren Zustand (alles aufgeklappt) bei fehlendem/ungültigem Wert.</returns>
    public Task<WorkItemGroupCollapseState> LoadDashboardStateAsync(CancellationToken ct = default)
        => LoadStateAsync(AppSettingService.ActiveWorkItemsGroupCollapseDashboardKey, ct);

    /// <summary>Speichert den Zugeklappt-Zustand der Seitenleisten-Aufgabenliste.</summary>
    /// <param name="state">Der zu speichernde Zustand.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SaveMenuStateAsync(WorkItemGroupCollapseState state, CancellationToken ct = default)
        => SaveStateAsync(AppSettingService.ActiveWorkItemsGroupCollapseKey, state, ct);

    /// <summary>Speichert den Zugeklappt-Zustand der Dashboard-Aufgabenliste.</summary>
    /// <param name="state">Der zu speichernde Zustand.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task SaveDashboardStateAsync(WorkItemGroupCollapseState state, CancellationToken ct = default)
        => SaveStateAsync(AppSettingService.ActiveWorkItemsGroupCollapseDashboardKey, state, ct);

    private async Task<WorkItemGroupCollapseState> LoadStateAsync(string key, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var settingService = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        var value = await settingService.GetSettingAsync(key, ct);
        return ParseState(value);
    }

    private async Task SaveStateAsync(string key, WorkItemGroupCollapseState state, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var settingService = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        await settingService.SetSettingAsync(key, SerializeState(state), ct);
        _logger.LogDebug("Zugeklappte Aufgabengruppen unter '{Schluessel}' gespeichert.", key);
    }

    private static string SerializeState(WorkItemGroupCollapseState state)
        => JsonSerializer.Serialize(state.Snapshot().ToDictionary(p => p.Key.ToString(), p => p.Value));

    // Tolerant-Parsing: fehlender Wert, leerer String, ungültiges JSON, unbekannte
    // Modus-Namen und Nicht-String-Elemente führen zu einem leeren Zustand bzw. werden
    // als Eintrag ignoriert — Default ist immer „alle Gruppen aufgeklappt".
    private static WorkItemGroupCollapseState ParseState(string? value)
    {
        var state = new WorkItemGroupCollapseState();
        if (string.IsNullOrWhiteSpace(value))
            return state;

        try
        {
            var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(value);
            if (data is null)
                return state;

            foreach (var (modeName, element) in data)
            {
                if (!Enum.TryParse<WorkItemListMode>(modeName, ignoreCase: true, out var mode)
                    || !Enum.IsDefined(mode)
                    || element.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var keyElement in element.EnumerateArray())
                {
                    if (keyElement.ValueKind == JsonValueKind.String
                        && keyElement.GetString() is { Length: > 0 } key)
                    {
                        state.SetCollapsed(mode, key, collapsed: true);
                    }
                }
            }
        }
        catch (JsonException)
        {
            return new WorkItemGroupCollapseState();
        }

        return state;
    }
}
