using System.ComponentModel;
using FluentAssertions;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Tests für die Sort-/Gruppierungsdeskriptoren von AufgabenListenAnsicht.</summary>
public sealed class WorkItemsListsViewTests
{
    /// <summary>Konfiguriere im Modus Datum führt der SortierZeitpunkt absteigend (letzte fachliche Chat-Aktivität), die Prioritätsstaffel wirkt erst als zweites Kriterium bei Zeitstempel-Gleichstand, ohne Gruppierung.</summary>
    [Fact]
    public void Configure_ShouldApplyGroupingAndSorting_WhenModeIsDate()
    {
        var sort = WorkItemListLayout.CreateSortDescriptors(WorkItemListMode.Date);
        var grouping = WorkItemListLayout.CreateGroupDescriptor(WorkItemListMode.Date);

        sort[0].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.SortTimestamp), ListSortDirection.Descending));
        sort[1].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending));
        sort[2].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.Title), ListSortDirection.Ascending));
        sort[3].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.Id), ListSortDirection.Ascending));
        grouping.Should().BeNull();
    }

    /// <summary>Konfiguriere im Modus Repository gruppiert nach RepositoryGruppenName mit Fallback-Gruppe am Ende.</summary>
    [Fact]
    public void Configure_ShouldApplyGroupingAndSorting_WhenModeIsRepository()
    {
        var sort = WorkItemListLayout.CreateSortDescriptors(WorkItemListMode.Repository);
        var grouping = WorkItemListLayout.CreateGroupDescriptor(WorkItemListMode.Repository);

        grouping.Should().NotBeNull();
        grouping!.PropertyName.Should().Be(nameof(ActiveWorkItemPanelItem.RepositoryGroupName));
        sort[0].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.RepositoryGroupIsFallback), ListSortDirection.Ascending));
        sort[1].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.RepositoryGroupName), ListSortDirection.Ascending));
        sort[2].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending));
        sort[3].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.SortTimestamp), ListSortDirection.Descending));
    }

    /// <summary>Konfiguriere im Modus Ki gruppiert nach KiGruppenName mit Fallback-Gruppe am Ende.</summary>
    [Fact]
    public void Configure_ShouldApplyGroupingAndSorting_WhenModeIsAi()
    {
        var sort = WorkItemListLayout.CreateSortDescriptors(WorkItemListMode.Ai);
        var grouping = WorkItemListLayout.CreateGroupDescriptor(WorkItemListMode.Ai);

        grouping.Should().NotBeNull();
        grouping!.PropertyName.Should().Be(nameof(ActiveWorkItemPanelItem.AiGroupName));
        sort[0].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.AiGroupIsFallback), ListSortDirection.Ascending));
        sort[1].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.AiGroupName), ListSortDirection.Ascending));
        sort[2].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending));
        sort[3].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.SortTimestamp), ListSortDirection.Descending));
    }

    /// <summary>Konfiguriere im Modus Art gruppiert nach Auftragsart mit Fallback-Gruppe am Ende.</summary>
    [Fact]
    public void Configure_ShouldApplyGroupingAndSorting_WhenModeIsKind()
    {
        var sort = WorkItemListLayout.CreateSortDescriptors(WorkItemListMode.Kind);
        var grouping = WorkItemListLayout.CreateGroupDescriptor(WorkItemListMode.Kind);

        grouping.Should().NotBeNull();
        grouping!.PropertyName.Should().Be(nameof(ActiveWorkItemPanelItem.KindGroupName));
        sort[0].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.KindSortOrder), ListSortDirection.Ascending));
        sort[1].Should().Be(new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending));
    }

    /// <summary>Die Fallback-Gruppe erscheint im gruppierten Modus als letzte Gruppe.</summary>
    [Fact]
    public void Configure_ShouldPlaceFallbackGroupLast_WhenGrouped()
    {
        var items = new List<ActiveWorkItemPanelItem>
        {
            new() { Id = Guid.NewGuid(), Title = "C", RepositoryGroupName = WorkItemListLayout.WithoutRepository, RepositoryGroupIsFallback = true, SortTimestamp = DateTimeOffset.UtcNow },
            new() { Id = Guid.NewGuid(), Title = "B", RepositoryGroupName = "zeta-repo", SortTimestamp = DateTimeOffset.UtcNow.AddHours(-1) },
            new() { Id = Guid.NewGuid(), Title = "A", RepositoryGroupName = "alpha-repo", SortTimestamp = DateTimeOffset.UtcNow.AddHours(-2) }
        };
        var view = new System.Windows.Data.ListCollectionView(items);

        WorkItemListLayout.Configure(view, WorkItemListMode.Repository);

        var groups = view.Groups!.Cast<System.Windows.Data.CollectionViewGroup>().Select(g => (string)g.Name!).ToArray();
        groups.Should().Equal("alpha-repo", "zeta-repo", WorkItemListLayout.WithoutRepository);
    }

    /// <summary>Im gruppierten Modus ordnet die Prioritätsstaffel innerhalb der Gruppe weiterhin führend
    /// (laufende Ausführung, dann klärungsbedürftig, dann der Rest). Im flachen Datums-Modus dagegen führt
    /// der Aktivitätszeitstempel: Ein reiner Prioritäts-/Statuswechsel (läuft/wartet) verändert die zeitliche
    /// Position nicht — die Reihenfolge folgt allein dem SortierZeitpunkt, die Priorität wirkt nur noch
    /// bei gleichem Zeitstempel als Tie-Breaker.</summary>
    [Fact]
    public void Configure_ShouldOrderByPriorityWithinGroup_AndFlat()
    {
        var now = DateTimeOffset.UtcNow;
        ActiveWorkItemPanelItem Item(string title, ActiveWorkItemPriority priority, string group, DateTimeOffset timestamp) => new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Priority = priority,
            RepositoryGroupName = group,
            SortTimestamp = timestamp
        };
        var items = new List<ActiveWorkItemPanelItem>
        {
            Item("Rest neu", ActiveWorkItemPriority.Other, "repo", now),
            Item("Klärungsbedürftig", ActiveWorkItemPriority.NeedsClarification, "repo", now.AddHours(-2)),
            Item("Rest alt", ActiveWorkItemPriority.Other, "repo", now.AddHours(-3)),
            Item("Laufend", ActiveWorkItemPriority.Running, "repo", now.AddHours(-4))
        };

        // Flacher Datums-Modus: Der Aktivitätszeitstempel führt — trotz höherer Priorität bleibt
        // "Laufend" (ältester Zeitstempel) hinten; Statuswechsel löst keine Umsortierung aus.
        var flat = new System.Windows.Data.ListCollectionView(items);
        WorkItemListLayout.Configure(flat, WorkItemListMode.Date);
        flat.Cast<ActiveWorkItemPanelItem>().Select(i => i.Title).Should().Equal(
            "Rest neu", "Klärungsbedürftig", "Rest alt", "Laufend");

        var grouped = new System.Windows.Data.ListCollectionView(items);
        WorkItemListLayout.Configure(grouped, WorkItemListMode.Repository);
        grouped.Cast<ActiveWorkItemPanelItem>().Select(i => i.Title).Should().Equal(
            "Laufend", "Klärungsbedürftig", "Rest neu", "Rest alt");
    }

    /// <summary>Innerhalb einer Gruppe wird absteigend nach SortierZeitpunkt sortiert.</summary>
    [Fact]
    public void Configure_ShouldSortWithinGroupBySortTimestampDesc()
    {
        var oldest = DateTimeOffset.UtcNow.AddHours(-3);
        var items = new List<ActiveWorkItemPanelItem>
        {
            new() { Id = Guid.NewGuid(), Title = "Alt", AiGroupName = "KI Simulator", SortTimestamp = oldest },
            new() { Id = Guid.NewGuid(), Title = "Neu", AiGroupName = "KI Simulator", SortTimestamp = DateTimeOffset.UtcNow },
            new() { Id = Guid.NewGuid(), Title = "Mitte", AiGroupName = "KI Simulator", SortTimestamp = oldest.AddHours(1) }
        };
        var view = new System.Windows.Data.ListCollectionView(items);

        WorkItemListLayout.Configure(view, WorkItemListMode.Ai);

        var title = view.Cast<ActiveWorkItemPanelItem>().Select(i => i.Title).ToArray();
        title.Should().Equal("Neu", "Mitte", "Alt");
    }

    /// <summary>Bei gleichem Aktivitätszeitstempel ist die Reihenfolge im flachen Datums-Modus
    /// deterministisch stabil: erst Priorität aufsteigend, dann Titel aufsteigend, dann Id aufsteigend.
    /// Der Id-Tie-Breaker wird dabei bewusst entscheidend geprüft: Die beiden „Gleich"-Kacheln
    /// unterscheiden sich ausschließlich in der Id und sind entgegen der erwarteten Ordnung
    /// vorsortiert (die höhere Id liegt in der Eingabe vorne).</summary>
    [Fact]
    public void Configure_ShouldTieBreakDeterministically_WhenTimestampIsEqual_InDateMode()
    {
        var same = DateTimeOffset.UtcNow;
        var idLow = new Guid("00000000-0000-0000-0000-000000000001");
        var idHigh = new Guid("00000000-0000-0000-0000-000000000002");
        var items = new List<ActiveWorkItemPanelItem>
        {
            new() { Id = idHigh, Title = "Gleich", Priority = ActiveWorkItemPriority.Other, SortTimestamp = same },
            new() { Id = Guid.NewGuid(), Title = "B Rest", Priority = ActiveWorkItemPriority.Other, SortTimestamp = same },
            new() { Id = Guid.NewGuid(), Title = "Z Klärung", Priority = ActiveWorkItemPriority.NeedsClarification, SortTimestamp = same },
            new() { Id = idLow, Title = "Gleich", Priority = ActiveWorkItemPriority.Other, SortTimestamp = same },
            new() { Id = Guid.NewGuid(), Title = "A Rest", Priority = ActiveWorkItemPriority.Other, SortTimestamp = same },
            new() { Id = Guid.NewGuid(), Title = "Laufend", Priority = ActiveWorkItemPriority.Running, SortTimestamp = same }
        };
        var view = new System.Windows.Data.ListCollectionView(items);

        WorkItemListLayout.Configure(view, WorkItemListMode.Date);

        // Gleicher Zeitstempel für alle: Running vor NeedsClarification vor Other; innerhalb Other
        // Titel aufsteigend ("A Rest" vor "B Rest" vor "Gleich"); bei gleichem Titel entscheidet
        // zwingend die Id aufsteigend (idLow vor idHigh, obwohl idHigh in der Eingabe vorne lag).
        view.Cast<ActiveWorkItemPanelItem>().Select(i => (i.Title, i.Id)).Should().Equal(
            ("Laufend", items[5].Id),
            ("Z Klärung", items[2].Id),
            ("A Rest", items[4].Id),
            ("B Rest", items[1].Id),
            ("Gleich", idLow),
            ("Gleich", idHigh));
    }

    /// <summary>Das Symbol-Mapping liefert je sichtbarer Auftragsart den dokumentierten Glyph.</summary>
    [Theory]
    [InlineData(WorkItemKind.Manual, "✋")]
    [InlineData(WorkItemKind.Instruction, "📣")]
    [InlineData(WorkItemKind.IssuePreparation, "🔍")]
    [InlineData(WorkItemKind.PullRequest, "🔀")]
    [InlineData(WorkItemKind.Alert, "⚠")]
    public void KindSymbol_ShouldReturnExpectedGlyph_ForEachVisibleKind(WorkItemKind kind, string expected)
    {
        WorkItemListLayout.KindSymbol(kind).Should().Be(expected);
    }

    /// <summary>Nicht darstellbare bzw. unbekannte Werte liefern null — Grundlage der Badge-Ausblendung.</summary>
    [Theory]
    [InlineData(WorkItemKind.Unspecified)]
    [InlineData((WorkItemKind)999)]
    public void KindSymbol_ShouldReturnNull_ForUnspecifiedAndUndefined(WorkItemKind kind)
    {
        WorkItemListLayout.KindSymbol(kind).Should().BeNull();
    }

    /// <summary>Alle definierten Werte außer Unspecified liefern nicht-leere, paarweise verschiedene Glyphen.</summary>
    [Fact]
    public void KindSymbol_ShouldBeDefinedAndDistinct_ForAllVisibleKinds()
    {
        var symbols = Enum.GetValues<WorkItemKind>()
            .Where(k => k != WorkItemKind.Unspecified)
            .Select(WorkItemListLayout.KindSymbol)
            .ToArray();

        symbols.Should().OnlyContain(s => !string.IsNullOrEmpty(s),
            "jede sichtbare Auftragsart muss ein Symbol liefern");
        symbols.Should().OnlyHaveUniqueItems(
            "die Symbole der Auftragsarten müssen paarweise unterscheidbar sein");
    }
}
