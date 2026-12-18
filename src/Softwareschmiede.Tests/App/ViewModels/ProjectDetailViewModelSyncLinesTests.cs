using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FluentAssertions;
using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Inkrementelle Aktualisierung der chronologischen Live-Verlaufslisten der
/// Projektdetailansicht: Ein unveränderter Stand erzeugt keinerlei Collection-Änderung
/// (Scrollposition und Markierung bleiben erhalten), neue Einträge werden gezielt angehängt,
/// einzelne inhaltliche Fortschreibungen werden gezielt ersetzt, und nur eine strukturell
/// veränderte Menge (Filterwechsel, Kürzung am Anfang) führt zum vollständigen Austausch.</summary>
public sealed class ProjectDetailViewModelSyncLinesTests
{
    private static (ObservableCollection<string> Target, List<NotifyCollectionChangedEventArgs> Events) CreateObservedTarget(params string[] initial)
    {
        var target = new ObservableCollection<string>(initial);
        var events = new List<NotifyCollectionChangedEventArgs>();
        target.CollectionChanged += (_, args) => events.Add(args);
        return (target, events);
    }

    /// <summary>Der periodische Aktualisierungslauf ohne neue Einträge verändert die Collection
    /// überhaupt nicht — kein Reset, kein Ersetzen, kein Flackern und kein Scrollsprung.</summary>
    [Fact]
    public void SyncLines_UnchangedContent_ProducesNoCollectionChangesAtAll()
    {
        var (target, events) = CreateObservedTarget("zeile-1", "zeile-2", "zeile-3");

        ProjectDetailViewModel.SyncLines(target, ["zeile-1", "zeile-2", "zeile-3"]);

        events.Should().BeEmpty("ein unveränderter Stand darf keine Collection-Änderung auslösen");
        target.Should().Equal("zeile-1", "zeile-2", "zeile-3");
    }

    /// <summary>Neu hinzugekommene chronologische Einträge werden ausschließlich angehängt;
    /// die bestehenden Einträge bleiben unangetastet (kein Reset, keine Ersetzungen).</summary>
    [Fact]
    public void SyncLines_AppendedEntries_AreAppendedWithoutTouchingExistingEntries()
    {
        var (target, events) = CreateObservedTarget("zeile-1", "zeile-2");

        ProjectDetailViewModel.SyncLines(target, ["zeile-1", "zeile-2", "zeile-3", "zeile-4"]);

        target.Should().Equal("zeile-1", "zeile-2", "zeile-3", "zeile-4");
        events.Should().HaveCount(2, "genau die zwei neuen Einträge werden angehängt");
        events.Should().OnlyContain(x => x.Action == NotifyCollectionChangedAction.Add, "es gibt weder Reset noch Ersetzung");
        events.SelectMany(x => x.NewItems!.Cast<string>()).Should().Equal("zeile-3", "zeile-4");
    }

    /// <summary>Statusfortschreibungen bestehender Einträge (z. B. „vorgehalten" → „zugestellt"
    /// in der Zwischenprompt-Warteschlange) werden bei gleicher Länge einzeln ersetzt statt
    /// die gesamte Liste zurückzusetzen.</summary>
    [Fact]
    public void SyncLines_InPlaceStatusUpdate_ReplacesOnlyTheChangedLine()
    {
        var (target, events) = CreateObservedTarget("eintrag-a", "status: vorgehalten", "eintrag-c");

        ProjectDetailViewModel.SyncLines(target, ["eintrag-a", "status: zugestellt", "eintrag-c"]);

        target.Should().Equal("eintrag-a", "status: zugestellt", "eintrag-c");
        events.Should().ContainSingle(x => x.Action == NotifyCollectionChangedAction.Replace,
            "nur die geänderte Zeile wird ersetzt");
        events.Should().NotContain(x => x.Action == NotifyCollectionChangedAction.Reset,
            "ein Reset würde Scrollposition und Markierung zerstören");
    }

    /// <summary>Eine strukturell veränderte Menge — hier der gefilterte Fall, bei dem die Liste
    /// nicht mehr append-only ist — wird vollständig ausgetauscht, weil nur das die ehrliche
    /// Abbildung des neuen Stands ist.</summary>
    [Fact]
    public void SyncLines_FilteredSet_ReplacesTheWholeContent()
    {
        var (target, events) = CreateObservedTarget("alpha-1", "beta-1", "alpha-2", "beta-2");

        // Aktiver Filter „alpha": Die sichtbare Menge ist keine Obermenge des bisherigen Stands.
        ProjectDetailViewModel.SyncLines(target, ["alpha-1", "alpha-2"]);

        target.Should().Equal("alpha-1", "alpha-2");
        events.Should().Contain(x => x.Action == NotifyCollectionChangedAction.Reset || x.Action == NotifyCollectionChangedAction.Remove,
            "die gefilterte Teilmenge kann nicht durch Anhängen entstehen");
    }

    /// <summary>Filterwechsel zurück zur ungefilterten Menge: Der Austausch erfolgt erneut
    /// vollständig; danach ist die Liste wieder append-only und wird inkrementell fortgeschrieben.</summary>
    [Fact]
    public void SyncLines_FilterRemovalThenNewEntries_ReplacesOnceThenAppendsIncrementally()
    {
        var (target, events) = CreateObservedTarget("alpha-1", "alpha-2");

        ProjectDetailViewModel.SyncLines(target, ["alpha-1", "beta-1", "alpha-2", "beta-2"]);
        target.Should().Equal("alpha-1", "beta-1", "alpha-2", "beta-2");

        events.Clear();
        ProjectDetailViewModel.SyncLines(target, ["alpha-1", "beta-1", "alpha-2", "beta-2", "alpha-3"]);

        target.Should().Equal("alpha-1", "beta-1", "alpha-2", "beta-2", "alpha-3");
        events.Should().ContainSingle(x => x.Action == NotifyCollectionChangedAction.Add,
            "nach dem einmaligen Austausch ist die Liste wieder append-only");
    }

    /// <summary>Eine Kürzung am Anfang (z. B. Aufbewahrungsgrenze des Verlaufs) ist strukturell
    /// kein Append-Szenario und wird vollständig abgebildet.</summary>
    [Fact]
    public void SyncLines_PrunedHead_ReplacesTheWholeContent()
    {
        var (target, _) = CreateObservedTarget("alt-1", "alt-2", "neu-1");

        ProjectDetailViewModel.SyncLines(target, ["neu-1"]);

        target.Should().Equal("neu-1");
    }

    /// <summary>Die leere Zielmenge wird beim ersten Befüllen vollständig übernommen.</summary>
    [Fact]
    public void SyncLines_InitialFill_PopulatesTheEmptyList()
    {
        var (target, _) = CreateObservedTarget();

        ProjectDetailViewModel.SyncLines(target, ["erste", "zweite"]);

        target.Should().Equal("erste", "zweite");
    }

    /// <summary>Eine geleerte Quelle (keine Einträge mehr vorhanden) leert auch die Anzeige.</summary>
    [Fact]
    public void SyncLines_EmptySource_ClearsTheTarget()
    {
        var (target, _) = CreateObservedTarget("zeile-1");

        ProjectDetailViewModel.SyncLines(target, []);

        target.Should().BeEmpty();
    }
}
