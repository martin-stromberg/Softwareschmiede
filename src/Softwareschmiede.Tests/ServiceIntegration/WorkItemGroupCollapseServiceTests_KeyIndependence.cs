using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.ServiceIntegration;

/// <summary>Integrationstests für die Schlüsseltrennung des Gruppen-Zugeklappt-Zustands (Ansichten und Modi).</summary>
public sealed class WorkItemGroupCollapseServiceTests_KeyIndependence : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly WorkItemGroupCollapseService _sut;

    /// <summary>WorkItemGroupCollapseServiceTests_KeyIndependence.</summary>
    public WorkItemGroupCollapseServiceTests_KeyIndependence()
    {
        (_sut, _provider) = WorkItemsListsModeServiceTestFactory.CreateCollapseService();
    }

    /// <summary>Dispose.</summary>
    public void Dispose() => _provider.Dispose();

    /// <summary>Menü- und Dashboard-Schlüssel sind unabhängig voneinander.</summary>
    [Fact]
    public async Task Save_MenuState_DoesNotAffectDashboardState()
    {
        var menuState = new WorkItemGroupCollapseState();
        menuState.SetCollapsed(WorkItemListMode.Repository, "repo:none", collapsed: true);
        await _sut.SaveMenuStateAsync(menuState, TestContext.Current.CancellationToken);

        (await _sut.LoadMenuStateAsync(TestContext.Current.CancellationToken))
            .IsCollapsed(WorkItemListMode.Repository, "repo:none").Should().BeTrue();
        (await _sut.LoadDashboardStateAsync(TestContext.Current.CancellationToken))
            .Snapshot().Should().BeEmpty("der Dashboard-Schlüssel darf vom Menü-Schreibzugriff nicht betroffen sein");
    }

    /// <summary>Zugeklappte Gruppen eines Modus beeinflussen die anderen Modi nicht.</summary>
    [Fact]
    public async Task Load_State_KeepsModesIndependent()
    {
        var state = new WorkItemGroupCollapseState();
        state.SetCollapsed(WorkItemListMode.Repository, "repo:1234", collapsed: true);
        await _sut.SaveMenuStateAsync(state, TestContext.Current.CancellationToken);

        var loaded = await _sut.LoadMenuStateAsync(TestContext.Current.CancellationToken);
        loaded.IsCollapsed(WorkItemListMode.Repository, "repo:1234").Should().BeTrue();
        loaded.IsCollapsed(WorkItemListMode.Ai, "repo:1234").Should().BeFalse();
        loaded.IsCollapsed(WorkItemListMode.Kind, "repo:1234").Should().BeFalse();
    }
}
