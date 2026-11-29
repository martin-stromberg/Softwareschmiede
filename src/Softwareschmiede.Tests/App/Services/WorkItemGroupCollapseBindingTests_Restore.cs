using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.Tests.App.Services;

/// <summary>Unit-Tests für die Wiederherstellung des Zugeklappt-Zustands in <see cref="WorkItemGroupCollapseBinding"/>.</summary>
public sealed class WorkItemGroupCollapseBindingTests_Restore
{
    private static WorkItemGroupCollapseBinding CreateSut(
        Func<CancellationToken, Task<WorkItemGroupCollapseState>>? load = null,
        Func<WorkItemGroupCollapseState, CancellationToken, Task>? save = null,
        Action<Action>? dispatch = null)
        => new(load, save, NullLogger.Instance, "Test", dispatch);

    /// <summary>Die Wiederherstellung übernimmt den gespeicherten Zustand und feuert Changed, ohne zurückzuschreiben.</summary>
    [Fact]
    public async Task LoadSavedState_ShouldRestore_WithoutWriteBack()
    {
        var persisted = new WorkItemGroupCollapseState();
        persisted.SetCollapsed(WorkItemListMode.Repository, "repo:none", collapsed: true);
        persisted.SetCollapsed(WorkItemListMode.Kind, "kind:Alert", collapsed: true);
        var saved = 0;
        var sut = CreateSut(
            load: _ => Task.FromResult(persisted),
            save: (_, _) =>
            {
                saved++;
                return Task.CompletedTask;
            });
        var raised = 0;
        sut.Changed += () => raised++;

        await sut.LoadSavedStateAsync(TestContext.Current.CancellationToken);

        sut.IsCollapsed(WorkItemListMode.Repository, "repo:none").Should().BeTrue();
        sut.IsCollapsed(WorkItemListMode.Kind, "kind:Alert").Should().BeTrue();
        sut.IsCollapsed(WorkItemListMode.Repository, "repo:andere").Should().BeFalse();
        raised.Should().Be(1);
        saved.Should().Be(0, "die Wiederherstellung darf keinen Persistenz-Schreibzugriff auslösen");
    }

    /// <summary>Eine zwischenzeitliche Nutzer-Änderung wird von der verspäteten Wiederherstellung nicht überschrieben (Race-Guard).</summary>
    [Fact]
    public async Task LoadSavedState_ShouldNotOverwrite_UserChange()
    {
        var persisted = new WorkItemGroupCollapseState();
        persisted.SetCollapsed(WorkItemListMode.Repository, "repo:veraltet", collapsed: true);
        var loadGate = new TaskCompletionSource<WorkItemGroupCollapseState>();
        var sut = CreateSut(
            load: _ => loadGate.Task,
            save: (_, _) => Task.CompletedTask);

        var loadTask = sut.LoadSavedStateAsync(TestContext.Current.CancellationToken);
        // Nutzer-Änderung, während das Laden noch aussteht.
        sut.SetCollapsed(WorkItemListMode.Repository, "repo:none", collapsed: true);
        loadGate.SetResult(persisted);
        await loadTask;

        sut.IsCollapsed(WorkItemListMode.Repository, "repo:none").Should().BeTrue();
        sut.IsCollapsed(WorkItemListMode.Repository, "repo:veraltet").Should().BeFalse(
            "die verspätete Wiederherstellung darf die Nutzerentscheidung nicht überschreiben");
    }

    /// <summary>Bereits geänderter Zustand: das Laden wird gar nicht erst ausgeführt.</summary>
    [Fact]
    public async Task LoadSavedState_ShouldSkipLoad_WhenAlreadyChanged()
    {
        var loadCalls = 0;
        var sut = CreateSut(load: _ =>
        {
            loadCalls++;
            return Task.FromResult(new WorkItemGroupCollapseState());
        });
        sut.SetCollapsed(WorkItemListMode.Ai, "ai:x", collapsed: true);

        await sut.LoadSavedStateAsync(TestContext.Current.CancellationToken);

        loadCalls.Should().Be(0, "bei gesetztem Race-Guard muss das Laden vorab abgebrochen werden");
        sut.IsCollapsed(WorkItemListMode.Ai, "ai:x").Should().BeTrue();
    }
}
