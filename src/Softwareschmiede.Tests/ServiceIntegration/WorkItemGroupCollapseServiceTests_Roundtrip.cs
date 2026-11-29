using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.ServiceIntegration;

/// <summary>Integrationstests für den Schreib-Lese-Roundtrip des Gruppen-Zugeklappt-Zustands (je Ansicht eigener Schlüssel).</summary>
public sealed class WorkItemGroupCollapseServiceTests_Roundtrip : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly WorkItemGroupCollapseService _sut;

    /// <summary>WorkItemGroupCollapseServiceTests_Roundtrip.</summary>
    public WorkItemGroupCollapseServiceTests_Roundtrip()
    {
        (_sut, _provider) = WorkItemsListsModeServiceTestFactory.CreateCollapseService();
    }

    /// <summary>Dispose.</summary>
    public void Dispose() => _provider.Dispose();

    /// <summary>Der gespeicherte Menü-Zustand wird über einen neuen Scope (Neustart-Semantik) wiederhergestellt — als JSON-Sammelwert Modus → Gruppenschlüssel.</summary>
    [Fact]
    public async Task SaveAndLoad_MenuState_RoundtripOverDisconnectedScopes()
    {
        var state = new WorkItemGroupCollapseState();
        state.SetCollapsed(WorkItemListMode.Repository, "repo:none", collapsed: true);
        state.SetCollapsed(WorkItemListMode.Kind, "kind:Alert", collapsed: true);

        await _sut.SaveMenuStateAsync(state, TestContext.Current.CancellationToken);

        var loaded = await _sut.LoadMenuStateAsync(TestContext.Current.CancellationToken);
        loaded.IsCollapsed(WorkItemListMode.Repository, "repo:none").Should().BeTrue();
        loaded.IsCollapsed(WorkItemListMode.Kind, "kind:Alert").Should().BeTrue();
        loaded.IsCollapsed(WorkItemListMode.Repository, "repo:andere").Should().BeFalse();

        using var scope = _provider.CreateScope();
        var raw = await scope.ServiceProvider.GetRequiredService<AppSettingService>()
            .GetSettingAsync(AppSettingService.ActiveWorkItemsGroupCollapseKey, TestContext.Current.CancellationToken);
        raw.Should().Contain("\"Repository\"", "das Serialisierungsformat dimensioniert nach Anzeigemodus");
        raw.Should().Contain("repo:none");
        raw.Should().Contain("\"Kind\"");
        raw.Should().Contain("kind:Alert");
    }

    /// <summary>Der gespeicherte Dashboard-Zustand wird über einen neuen Scope wiederhergestellt.</summary>
    [Fact]
    public async Task SaveAndLoad_DashboardState_RoundtripOverDisconnectedScopes()
    {
        var state = new WorkItemGroupCollapseState();
        state.SetCollapsed(WorkItemListMode.Repository, "repo:1234", collapsed: true);

        await _sut.SaveDashboardStateAsync(state, TestContext.Current.CancellationToken);

        var loaded = await _sut.LoadDashboardStateAsync(TestContext.Current.CancellationToken);
        loaded.IsCollapsed(WorkItemListMode.Repository, "repo:1234").Should().BeTrue();
        loaded.IsCollapsed(WorkItemListMode.Ai, "ai:x").Should().BeFalse();
    }
}
