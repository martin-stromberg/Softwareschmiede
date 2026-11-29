using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.ServiceIntegration;

/// <summary>Integrationstests für das Tolerant-Parsing des Gruppen-Zugeklappt-Zustands (Default: alles aufgeklappt).</summary>
public sealed class WorkItemGroupCollapseServiceTests_TolerantParsing : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly WorkItemGroupCollapseService _sut;

    /// <summary>WorkItemGroupCollapseServiceTests_TolerantParsing.</summary>
    public WorkItemGroupCollapseServiceTests_TolerantParsing()
    {
        (_sut, _provider) = WorkItemsListsModeServiceTestFactory.CreateCollapseService();
    }

    /// <summary>Dispose.</summary>
    public void Dispose() => _provider.Dispose();

    /// <summary>Ohne gespeicherten Wert liefert das Laden einen leeren Zustand (alle Gruppen aufgeklappt).</summary>
    [Fact]
    public async Task Load_MenuState_ReturnsEmpty_WhenMissing()
    {
        var loaded = await _sut.LoadMenuStateAsync(TestContext.Current.CancellationToken);

        loaded.Snapshot().Should().BeEmpty();
    }

    /// <summary>Ein ungültiger gespeicherter Wert (Nicht-JSON) fällt auf den leeren Zustand zurück.</summary>
    [Fact]
    public async Task Load_MenuState_ReturnsEmpty_WhenInvalidJson()
    {
        using (var scope = _provider.CreateScope())
        {
            var settingService = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settingService.SetSettingAsync(AppSettingService.ActiveWorkItemsGroupCollapseKey, "{ kaputt", TestContext.Current.CancellationToken);
        }

        var loaded = await _sut.LoadMenuStateAsync(TestContext.Current.CancellationToken);
        loaded.Snapshot().Should().BeEmpty();
    }

    /// <summary>Ein leerer gespeicherter Wert fällt auf den leeren Zustand zurück.</summary>
    [Fact]
    public async Task Load_DashboardState_ReturnsEmpty_WhenEmpty()
    {
        using (var scope = _provider.CreateScope())
        {
            var settingService = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settingService.SetSettingAsync(AppSettingService.ActiveWorkItemsGroupCollapseDashboardKey, string.Empty, TestContext.Current.CancellationToken);
        }

        var loaded = await _sut.LoadDashboardStateAsync(TestContext.Current.CancellationToken);
        loaded.Snapshot().Should().BeEmpty();
    }

    /// <summary>Unbekannte Modus-Namen und Nicht-String-Array-Elemente werden beim Laden ignoriert; gültige Einträge bleiben erhalten.</summary>
    [Fact]
    public async Task Load_MenuState_IgnoresUnknownModesAndNonStringEntries()
    {
        using (var scope = _provider.CreateScope())
        {
            var settingService = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settingService.SetSettingAsync(
                AppSettingService.ActiveWorkItemsGroupCollapseKey,
                "{\"Repository\":[\"repo:none\",42],\"UnbekannterModus\":[\"x\"],\"Ai\":\"kein-array\"}",
                TestContext.Current.CancellationToken);
        }

        var loaded = await _sut.LoadMenuStateAsync(TestContext.Current.CancellationToken);
        loaded.IsCollapsed(WorkItemListMode.Repository, "repo:none").Should().BeTrue();
        loaded.IsCollapsed(WorkItemListMode.Ai, "x").Should().BeFalse();
        loaded.Snapshot().Should().HaveCount(1, "unbekannte Modi und ungültige Einträge werden ignoriert");
    }
}
