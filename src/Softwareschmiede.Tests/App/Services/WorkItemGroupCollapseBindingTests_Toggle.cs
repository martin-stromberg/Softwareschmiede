using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.Tests.App.Services;

/// <summary>Unit-Tests für das Setzen des Zugeklappt-Zustands in <see cref="WorkItemGroupCollapseBinding"/>.</summary>
public sealed class WorkItemGroupCollapseBindingTests_Toggle
{
    private static WorkItemGroupCollapseBinding CreateSut(
        Func<CancellationToken, Task<WorkItemGroupCollapseState>>? load = null,
        Func<WorkItemGroupCollapseState, CancellationToken, Task>? save = null)
        => new(load, save, NullLogger.Instance, "Test");

    /// <summary>Ohne gespeicherten Zustand gilt jede Gruppe jedes Modus als aufgeklappt.</summary>
    [Fact]
    public void IsCollapsed_ShouldDefaultToFalse_ForAnyKey()
    {
        var sut = CreateSut();

        sut.IsCollapsed(WorkItemListMode.Repository, "repo:none").Should().BeFalse();
        sut.IsCollapsed(WorkItemListMode.Ai, "ai:Prefix").Should().BeFalse();
        sut.IsCollapsed(WorkItemListMode.Kind, "kind:Alert").Should().BeFalse();
    }

    /// <summary>Eine effektive Zustandsänderung feuert Changed und persistiert den Gesamtzustand.</summary>
    [Fact]
    public void SetCollapsed_ShouldPersistAndRaiseChanged_OnEffectiveChange()
    {
        var saved = new List<IReadOnlyDictionary<WorkItemListMode, IReadOnlyCollection<string>>>();
        var sut = CreateSut(save: (state, _) =>
        {
            saved.Add(state.Snapshot());
            return Task.CompletedTask;
        });
        var raised = 0;
        sut.Changed += () => raised++;

        sut.SetCollapsed(WorkItemListMode.Repository, "repo:none", collapsed: true);

        sut.IsCollapsed(WorkItemListMode.Repository, "repo:none").Should().BeTrue();
        raised.Should().Be(1);
        saved.Should().HaveCount(1);
        saved[0][WorkItemListMode.Repository].Should().Contain("repo:none");
    }

    /// <summary>Ein Re-Apply desselben Zustands (Loaded-Pfad des Expanders) persistiert und benachrichtigt nicht erneut.</summary>
    [Fact]
    public void SetCollapsed_ShouldNotPersist_OnNoChange()
    {
        var saved = 0;
        var sut = CreateSut(save: (_, _) =>
        {
            saved++;
            return Task.CompletedTask;
        });
        var raised = 0;
        sut.Changed += () => raised++;

        // Aufgeklappt ist der Default — kein effektiver Wechsel, kein Persistenzaufruf.
        sut.SetCollapsed(WorkItemListMode.Repository, "repo:none", collapsed: false);
        saved.Should().Be(0);
        raised.Should().Be(0);

        // Effektive Änderung + idempotenter Re-Apply.
        sut.SetCollapsed(WorkItemListMode.Repository, "repo:none", collapsed: true);
        sut.SetCollapsed(WorkItemListMode.Repository, "repo:none", collapsed: true);

        saved.Should().Be(1, "nur die erste effektive Änderung darf persistieren");
        raised.Should().Be(1);
    }
}
