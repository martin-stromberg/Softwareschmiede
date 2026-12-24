using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Abstractions;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.Application.Services;

/// <summary>
/// Löst die effektive Plugin-Instanz auf (explizite Auswahl → gespeicherter Default → Fallback).
/// </summary>
public sealed class PluginSelectionService
{
    private readonly IPluginManager _pluginManager;
    private readonly PluginDefaultSettingsService _defaultSettingsService;
    private readonly PluginActivationService _pluginActivationService;
    private readonly ILogger<PluginSelectionService> _logger;
    private readonly AppSettingService? _appSettingService;

    /// <inheritdoc cref="PluginSelectionService"/>
    public PluginSelectionService(
        IPluginManager pluginManager,
        PluginDefaultSettingsService defaultSettingsService,
        PluginActivationService pluginActivationService,
        ILogger<PluginSelectionService> logger,
        AppSettingService? appSettingService = null)
    {
        _pluginManager = pluginManager;
        _defaultSettingsService = defaultSettingsService;
        _pluginActivationService = pluginActivationService;
        _logger = logger;
        _appSettingService = appSettingService;
    }

    /// <summary>Liest den gespeicherten PluginPrefix für den Plugin-Typ.</summary>
    public Task<string?> GetStoredDefaultPluginPrefixAsync(PluginType pluginType, CancellationToken ct = default)
        => _defaultSettingsService.GetDefaultPluginPrefixAsync(pluginType, ct);

    /// <summary>Speichert den PluginPrefix als Standard für den Plugin-Typ.</summary>
    public Task SaveDefaultPluginPrefixAsync(PluginType pluginType, string? pluginPrefix, CancellationToken ct = default)
        => _defaultSettingsService.SaveDefaultPluginPrefixAsync(pluginType, pluginPrefix, ct);

    /// <summary>Speichert den PluginPrefix als Projekt-Standard für den Plugin-Typ.</summary>
    public Task SaveProjectDefaultPluginPrefixAsync(Guid projectId, PluginType pluginType, string? pluginPrefix, CancellationToken ct = default)
        => _defaultSettingsService.SaveProjectDefaultPluginPrefixAsync(projectId, pluginType, pluginPrefix, ct);

    /// <summary>Löst das SCM-Plugin auf.</summary>
    public async Task<IGitPlugin> ResolveSourceCodeManagementPluginAsync(string? selectedPluginPrefix, CancellationToken ct = default)
    {
        var available = _pluginManager.GetSourceCodeManagementPlugins();
        var resolved = await ResolvePluginAsync(
            PluginType.SourceCodeManagement,
            selectedPluginPrefix,
            available,
            _pluginManager.GetDefaultSourceCodeManagementPlugin,
            p => p.PluginName,
            ct);

        return resolved;
    }

    /// <summary>Gibt die Prefixe aller aktiven KI-Plugins zurück.</summary>
    public async Task<IReadOnlyList<string>> GetAvailableAiPluginPrefixesAsync(CancellationToken ct = default)
    {
        var plugins = await _pluginActivationService.GetEnabledDevelopmentAutomationPluginsAsync(ct);
        return plugins
            .Select(p => p.PluginPrefix)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Löst das KI-Plugin auf.</summary>
    public async Task<IAiPlugin> ResolveDevelopmentAutomationPluginAsync(string? selectedPluginPrefix, CancellationToken ct = default)
    {
        var available = _pluginManager.GetDevelopmentAutomationPlugins();
        var resolved = await ResolvePluginAsync(
            PluginType.DevelopmentAutomation,
            selectedPluginPrefix,
            available,
            _pluginManager.GetDefaultDevelopmentAutomationPlugin,
            GetAiFallbackSortKey,
            ct);

        return resolved;
    }

    /// <summary>Löst ausschließlich ein explizites, weiterhin aktiviertes KI-Plugin auf.
    /// Ein Versagen ist typisiert als <see cref="PluginConfigurationException"/> (eine
    /// <see cref="InvalidOperationException"/>-Spezialisierung), damit die MCP-Fehlerklassifikation
    /// es niemals mit einem bereits laufenden Zustand verwechseln kann.</summary>
    public async Task<IAiPlugin> ResolveDevelopmentAutomationPluginStrictAsync(string pluginPrefix, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginPrefix);
        var plugins = await _pluginActivationService.GetEnabledDevelopmentAutomationPluginsAsync(ct);
        return plugins.FirstOrDefault(x => string.Equals(x.PluginPrefix, pluginPrefix, StringComparison.OrdinalIgnoreCase))
            ?? throw new PluginConfigurationException(
                $"Die ausgewählte CLI '{pluginPrefix.Trim()}' ist nicht mehr installiert oder aktiviert. " +
                "Weisen Sie den Anwender darauf hin, in den Einstellungen der Softwareschmiede-App das Plugin zu aktivieren oder die Plugin-Zuordnung zu korrigieren.",
                [pluginPrefix.Trim()]);
    }

    /// <summary>
    /// Löst das KI-Plugin-Prefix mit Projekt-Kontext auf: Aufgaben-Plugin → Projekt-Default → Global-Default
    /// (<c>plugins.default.*</c>) → in den Einstellungen konfigurierte Standard-CLI
    /// (<see cref="AppSettingService.DefaultAiPluginKey"/>).
    /// Wird nichts gefunden, gibt die Methode <c>null</c> zurück; der Aufrufer muss in diesem Fall
    /// den Plugin-Auswahl-Dialog anzeigen.
    /// </summary>
    public async Task<string?> ResolveDevelopmentAutomationPluginWithProjectScopeAsync(
        string? aufgabenPluginPrefix,
        Guid projectId,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(aufgabenPluginPrefix))
        {
            return aufgabenPluginPrefix.Trim();
        }

        var projectDefault = await _defaultSettingsService.GetProjectDefaultPluginPrefixAsync(projectId, PluginType.DevelopmentAutomation, ct);
        if (!string.IsNullOrWhiteSpace(projectDefault))
        {
            return projectDefault;
        }

        var globalDefault = await _defaultSettingsService.GetDefaultPluginPrefixAsync(PluginType.DevelopmentAutomation, ct);
        if (!string.IsNullOrWhiteSpace(globalDefault))
        {
            return globalDefault;
        }

        return await ResolveConfiguredDefaultAiPluginPrefixAsync(ct);
    }

    /// <summary>
    /// Löst das KI-Plugin-Prefix für die automatische SCM-Ereignisausführung aktivierungsbewusst auf:
    /// Aufgaben-Plugin → Projekt-Default → Global-Default (<c>plugins.default.*</c>) → in den
    /// Einstellungen konfigurierte Standard-CLI (<see cref="AppSettingService.DefaultAiPluginKey"/>).
    /// Eine Stufe gilt nur, wenn das zugeordnete Plugin installiert, ladbar und aktiviert ist;
    /// konfigurierte, nicht ausführbare Zuordnungen werden ignoriert und im Ergebnis benannt.
    /// Anders als <see cref="ResolveDevelopmentAutomationPluginWithProjectScopeAsync"/> führt diese
    /// Variante nie zu einer deaktivierten oder nicht vorhandenen Zuordnung.
    /// </summary>
    public async Task<AiPluginResolution> ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync(
        string? aufgabenPluginPrefix,
        Guid projectId,
        CancellationToken ct = default)
    {
        var enabledPlugins = await _pluginActivationService.GetEnabledDevelopmentAutomationPluginsAsync(ct);
        var ignored = new List<string>();

        string? ResolveEnabledPrefix(string? configuredPrefix)
        {
            if (string.IsNullOrWhiteSpace(configuredPrefix))
            {
                return null;
            }

            var trimmed = configuredPrefix.Trim();
            var match = enabledPlugins.FirstOrDefault(plugin =>
                string.Equals(plugin.PluginPrefix, trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match.PluginPrefix;
            }

            if (!ignored.Any(x => string.Equals(x, trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                ignored.Add(trimmed);
                _logger.LogWarning(
                    "Gespeicherte KI-Plugin-Zuordnung '{PluginPrefix}' ist nicht mehr installiert oder aktiviert und wird ignoriert.",
                    trimmed);
            }

            return null;
        }

        if (ResolveEnabledPrefix(aufgabenPluginPrefix) is { } taskPlugin)
        {
            return new(taskPlugin, ignored);
        }

        var projectDefault = await _defaultSettingsService.GetProjectDefaultPluginPrefixAsync(projectId, PluginType.DevelopmentAutomation, ct);
        if (ResolveEnabledPrefix(projectDefault) is { } projectPlugin)
        {
            return new(projectPlugin, ignored);
        }

        var globalDefault = await _defaultSettingsService.GetDefaultPluginPrefixAsync(PluginType.DevelopmentAutomation, ct);
        if (ResolveEnabledPrefix(globalDefault) is { } globalPlugin)
        {
            return new(globalPlugin, ignored);
        }

        if (_appSettingService is not null)
        {
            var configured = await _appSettingService.GetSettingAsync(AppSettingService.DefaultAiPluginKey, ct);
            if (!string.IsNullOrWhiteSpace(configured))
            {
                var trimmed = configured.Trim();
                var match = FindKiPlugin(enabledPlugins, trimmed);
                if (match is not null)
                {
                    return new(match.PluginPrefix, ignored);
                }

                if (!ignored.Any(x => string.Equals(x, trimmed, StringComparison.OrdinalIgnoreCase)))
                {
                    ignored.Add(trimmed);
                    _logger.LogWarning(
                        "Konfigurierte Standard-CLI '{DefaultAiPlugin}' ist nicht installiert oder nicht aktiviert.",
                        trimmed);
                }
            }
        }

        return new(null, ignored);
    }

    /// <summary>
    /// Löst die in den Einstellungen konfigurierte Standard-CLI (<see cref="AppSettingService.DefaultAiPluginKey"/>)
    /// auf einen Plugin-Prefix auf. Die Einstellungen speichern den <see cref="IPlugin.PluginName"/>;
    /// zur Robustheit wird zusätzlich der <see cref="IPlugin.PluginPrefix"/> akzeptiert. Passt der gespeicherte
    /// Wert auf kein vorhandenes KI-Plugin, wird <c>null</c> zurückgegeben — es wird kein anderes Plugin vermutet.
    /// </summary>
    private async Task<string?> ResolveConfiguredDefaultAiPluginPrefixAsync(CancellationToken ct)
    {
        if (_appSettingService is null)
        {
            return null;
        }

        var configured = await _appSettingService.GetSettingAsync(AppSettingService.DefaultAiPluginKey, ct);
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        var trimmed = configured.Trim();
        var match = FindKiPlugin(_pluginManager.GetDevelopmentAutomationPlugins(), trimmed);
        if (match is null)
        {
            _logger.LogWarning("Konfigurierte Standard-CLI '{DefaultAiPlugin}' ist nicht installiert.", trimmed);
        }

        return match?.PluginPrefix;
    }

    /// <summary>Findet das KI-Plugin, dessen <see cref="IPlugin.PluginName"/> oder
    /// <see cref="IPlugin.PluginPrefix"/> dem konfigurierten Wert entspricht.</summary>
    private static IAiPlugin? FindKiPlugin(IReadOnlyList<IAiPlugin> plugins, string nameOrPrefix)
        => plugins.FirstOrDefault(plugin =>
            string.Equals(plugin.PluginName, nameOrPrefix, StringComparison.OrdinalIgnoreCase)
            || string.Equals(plugin.PluginPrefix, nameOrPrefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Löst das IDE-Plugin für das angegebene Repository auf: aktivierte Plugins werden in der
    /// konfigurierten Reihenfolge (<c>plugins.ide.order</c>) nach Kompatibilität geprüft. Das erste
    /// Plugin mit <see cref="IdePluginCompatibility.Explicit"/> gewinnt; andernfalls wird das erste
    /// Plugin mit <see cref="IdePluginCompatibility.Fallback"/> verwendet. Ist kein Plugin aktiv oder
    /// kompatibel, wird <see cref="IPluginManager.GetDefaultIdePlugin"/> zurückgegeben.
    /// </summary>
    public async Task<IIdePlugin> ResolveIdePluginAsync(string repositoryPath, CancellationToken ct = default)
    {
        var orderedPlugins = await GetOrderedEnabledIdePluginsAsync(repositoryPath, ct);
        if (orderedPlugins.Count == 0)
        {
            return _pluginManager.GetDefaultIdePlugin();
        }

        IIdePlugin? fallbackPlugin = null;
        foreach (var plugin in orderedPlugins)
        {
            var compatibility = await plugin.CheckCompatibilityAsync(repositoryPath, ct);
            if (compatibility == IdePluginCompatibility.Explicit)
            {
                return plugin;
            }

            if (compatibility == IdePluginCompatibility.Fallback && fallbackPlugin is null)
            {
                fallbackPlugin = plugin;
            }
        }

        return fallbackPlugin ?? _pluginManager.GetDefaultIdePlugin();
    }

    /// <summary>
    /// Löst alle kompatiblen IDE-Plugins für das angegebene Repository auf: aktivierte Plugins werden in der
    /// konfigurierten Reihenfolge (<c>plugins.ide.order</c>) nach Kompatibilität geprüft. Anders als
    /// <see cref="ResolveIdePluginAsync"/> wird nicht beim ersten <see cref="IdePluginCompatibility.Explicit"/>-Treffer
    /// abgebrochen, sondern alle kompatiblen Plugins werden gesammelt: zuerst alle mit
    /// <see cref="IdePluginCompatibility.Explicit"/>, danach alle mit <see cref="IdePluginCompatibility.Fallback"/>,
    /// jeweils in der konfigurierten Reihenfolge. Ist kein Plugin aktiv oder kompatibel, wird eine einelementige
    /// Liste mit <see cref="IPluginManager.GetDefaultIdePlugin"/> zurückgegeben (Konsistenz mit
    /// <see cref="ResolveIdePluginAsync"/>).
    /// </summary>
    public async Task<IReadOnlyList<IIdePlugin>> ResolveAllCompatibleIdePluginsAsync(string repositoryPath, CancellationToken ct = default)
    {
        var orderedPlugins = await GetOrderedEnabledIdePluginsAsync(repositoryPath, ct);
        if (orderedPlugins.Count == 0)
        {
            return [_pluginManager.GetDefaultIdePlugin()];
        }

        var explicitPlugins = new List<IIdePlugin>();
        var fallbackPlugins = new List<IIdePlugin>();
        foreach (var plugin in orderedPlugins)
        {
            var compatibility = await plugin.CheckCompatibilityAsync(repositoryPath, ct);
            if (compatibility == IdePluginCompatibility.Explicit)
            {
                explicitPlugins.Add(plugin);
            }
            else if (compatibility == IdePluginCompatibility.Fallback)
            {
                fallbackPlugins.Add(plugin);
            }
        }

        if (explicitPlugins.Count == 0 && fallbackPlugins.Count == 0)
        {
            return [_pluginManager.GetDefaultIdePlugin()];
        }

        return explicitPlugins.Concat(fallbackPlugins).ToList();
    }

    /// <summary>
    /// Lädt die aktivierten IDE-Plugins und sortiert sie gemäß der konfigurierten Reihenfolge
    /// (<c>plugins.ide.order</c>). Ist kein Plugin aktiviert, wird eine leere Liste zurückgegeben;
    /// der Aufrufer entscheidet dann selbst, ob <see cref="IPluginManager.GetDefaultIdePlugin"/> als
    /// Ersatz verwendet wird.
    /// </summary>
    private async Task<IReadOnlyList<IIdePlugin>> GetOrderedEnabledIdePluginsAsync(string repositoryPath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);

        var enabledPlugins = await _pluginActivationService.GetEnabledIdePluginsAsync(ct);
        if (enabledPlugins.Count == 0)
        {
            return [];
        }

        var orderSetting = _appSettingService is null
            ? null
            : await _appSettingService.GetSettingAsync(AppSettingService.IdePluginOrderKey, ct);

        return ApplyIdePluginOrder(enabledPlugins, orderSetting);
    }

    /// <summary>Sortiert die übergebenen IDE-Plugins nach der in <paramref name="orderSetting"/> definierten, komma-getrennten Prefix-Reihenfolge. Fehlt die Einstellung, bleibt die Entdeckungsreihenfolge erhalten.</summary>
    private static IReadOnlyList<IIdePlugin> ApplyIdePluginOrder(IReadOnlyList<IIdePlugin> plugins, string? orderSetting)
    {
        var discoveryOrder = plugins.Select(p => p.PluginPrefix).ToList();
        var orderedPrefixes = IdePluginOrderResolver.Apply(discoveryOrder, orderSetting);

        return orderedPrefixes
            .Select(prefix => plugins.First(p => string.Equals(p.PluginPrefix, prefix, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private async Task<TPlugin> ResolvePluginAsync<TPlugin>(
        PluginType pluginType,
        string? selectedPluginPrefix,
        IReadOnlyList<TPlugin> availablePlugins,
        Func<TPlugin> defaultResolver,
        Func<TPlugin, string> fallbackSortKey,
        CancellationToken ct)
        where TPlugin : IPlugin
    {
        if (availablePlugins.Count == 0)
        {
            return defaultResolver();
        }

        var explicitSelection = TryResolveByPrefix(availablePlugins, selectedPluginPrefix);
        if (explicitSelection is not null)
        {
            return explicitSelection;
        }

        var storedDefaultPrefix = await _defaultSettingsService.GetDefaultPluginPrefixAsync(pluginType, ct);
        var storedDefault = TryResolveByPrefix(availablePlugins, storedDefaultPrefix);
        if (storedDefault is not null)
        {
            return storedDefault;
        }

        if (!string.IsNullOrWhiteSpace(storedDefaultPrefix))
        {
            _logger.LogWarning(
                "Gespeichertes Standardplugin '{PluginPrefix}' für {PluginType} nicht verfügbar. Fallback wird verwendet.",
                storedDefaultPrefix,
                pluginType);
        }

        return availablePlugins
                   .OrderBy(fallbackSortKey, StringComparer.OrdinalIgnoreCase)
                   .FirstOrDefault()
               ?? defaultResolver();
    }

    private static TPlugin? TryResolveByPrefix<TPlugin>(IReadOnlyList<TPlugin> plugins, string? pluginPrefix)
        where TPlugin : IPlugin
    {
        if (string.IsNullOrWhiteSpace(pluginPrefix))
        {
            return default;
        }

        return plugins.FirstOrDefault(plugin =>
            string.Equals(plugin.PluginPrefix, pluginPrefix.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string GetAiFallbackSortKey(IAiPlugin plugin)
    {
        if (plugin is CliAiPluginBase cliPlugin
            && string.Equals(cliPlugin.ProviderFilePrefix, "copilot", StringComparison.OrdinalIgnoreCase))
        {
            return $"0-{plugin.PluginName}";
        }

        return $"1-{plugin.PluginName}";
    }
}

/// <summary>Ergebnis der aktivierungsbewussten KI-Plugin-Auflösung: der aufgelöste Prefix
/// (oder <c>null</c>, wenn keine ausführbare Zuordnung existiert) sowie die konfigurierten,
/// nicht ausführbaren Zuordnungen, die dabei ignoriert wurden.</summary>
public sealed record AiPluginResolution(string? PluginPrefix, IReadOnlyList<string> IgnoredPluginPrefixes);
