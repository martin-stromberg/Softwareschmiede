using System.ComponentModel;
using System.Windows.Data;

namespace Softwareschmiede.App.ViewModels;

/// <summary>
/// Liefert die Sort- und Gruppierungsdeskriptoren der aktiven Aufgabenliste je
/// <see cref="WorkItemListMode"/> und wendet sie auf eine <see cref="ListCollectionView"/> an.
/// </summary>
public static class WorkItemListLayout
{
    /// <summary>Gruppenname für Aufgaben ohne bekannte KI-Zuordnung im KI-Modus.</summary>
    public const string NotExecuted = "Nicht ausgeführt";

    /// <summary>Gruppenname für Aufgaben ohne Repository-Verknüpfung im Repository-Modus.</summary>
    public const string WithoutRepository = "Ohne Repository";

    /// <summary>Gruppenname für Aufgaben ohne bestimmbare Auftragsart im Auftragsart-Modus.</summary>
    public const string WithoutKind = "Ohne Auftragsart";

    /// <summary>Stabiler Persistenzschlüssel der Fallback-Gruppe ohne Repository-Verknüpfung (Repository-Modus).</summary>
    public const string WithoutRepositoryKey = "repo:none";

    /// <summary>Stabiler Persistenzschlüssel der Fallback-Gruppe ohne KI-Zuordnung (KI-Modus).</summary>
    public const string NotExecutedKey = "ai:none";

    /// <summary>Deutscher Anzeigename einer <see cref="Domain.Enums.WorkItemKind"/> — dient als
    /// Gruppenname im Auftragsart-Modus und als sichtbare Typ-Markierung auf der Kachel.</summary>
    public static string KindGroupName(Domain.Enums.WorkItemKind kind)
        => kind switch
        {
            Domain.Enums.WorkItemKind.Manual => "Manuell",
            Domain.Enums.WorkItemKind.Instruction => "Anweisung",
            Domain.Enums.WorkItemKind.IssuePreparation => "Issue-Aufbereitung",
            Domain.Enums.WorkItemKind.PullRequest => "Pull Request",
            Domain.Enums.WorkItemKind.Alert => "Alert",
            _ => WithoutKind
        };

    /// <summary>Stabiler Persistenzschlüssel einer Repository-Gruppe — gebildet aus der
    /// <c>GitRepositoryId</c>, damit der Zugeklappt-Zustand Repository-Umbenennungen überlebt;
    /// <see cref="WithoutRepositoryKey"/> für die Fallback-Gruppe.</summary>
    public static string RepositoryGroupKey(Guid? gitRepositoryId)
        => gitRepositoryId.HasValue ? $"repo:{gitRepositoryId.Value:D}" : WithoutRepositoryKey;

    /// <summary>Stabiler Persistenzschlüssel einer KI-Gruppe — gebildet aus dem gespeicherten
    /// <c>AiPluginPrefix</c> (roher DB-Prefix, nicht dem aufgelösten Plugin-Anzeigenamen);
    /// <see cref="NotExecutedKey"/> für die Fallback-Gruppe.</summary>
    public static string AiGroupKey(string? aiPluginPrefix)
        => string.IsNullOrWhiteSpace(aiPluginPrefix) ? NotExecutedKey : $"ai:{aiPluginPrefix}";

    /// <summary>Stabiler Persistenzschlüssel einer Auftragsart-Gruppe — gebildet aus dem
    /// <see cref="Domain.Enums.WorkItemKind"/>-Enum-Namen (<c>Unspecified</c> deckt dabei die
    /// Fallback-Gruppe <see cref="WithoutKind"/> bereits ab).</summary>
    public static string KindGroupKey(Domain.Enums.WorkItemKind kind)
        => $"kind:{kind}";

    /// <summary>
    /// Löst den Persistenzschlüssel einer Anzeigegruppe aus den Element-Schlüsseln
    /// (<see cref="ActiveWorkItemPanelItem.RepositoryGroupKey"/>/<see cref="ActiveWorkItemPanelItem.AiGroupKey"/>/
    /// <see cref="ActiveWorkItemPanelItem.KindGroupKey"/>) auf. Die Gruppierung erfolgt über den
    /// *Anzeigenamen* (<see cref="CreateGroupDescriptor"/>), der Schlüssel über die *Identität* —
    /// darum liefert die Methode nur bei einem für <b>alle</b> Elemente einheitlichen Schlüssel
    /// diesen zurück. Bei uneinheitlichen Element-Schlüsseln (z. B. namensgleiche Repositorys aus
    /// verschiedenen Projekten, mehrere unbekannte Auftragsarten in der Fallback-Gruppe oder zwei
    /// KI-Plugins mit gleichem Anzeigenamen), bei leeren Gruppen und im un-gruppierten Modus
    /// wird <c>null</c> geliefert: die Gruppe bleibt visuell klappbar, ihr Zustand wird aber
    /// weder persistiert noch wiederhergestellt — so kann der gespeicherte Schlüssel nicht
    /// sortierabhängig flippen und keine verwaisten Einträge im Zustands-JSON akkumulieren.
    /// </summary>
    /// <param name="mode">Der anzuzeigende Modus.</param>
    /// <param name="items">Die in der Gruppe enthaltenen Elemente.</param>
    /// <returns>Der gemeinsame Persistenzschlüssel oder <c>null</c> (kein persistierbarer Schlüssel).</returns>
    public static string? ResolveGroupKey(WorkItemListMode mode, IEnumerable<ActiveWorkItemPanelItem> items)
    {
        string? key = null;
        var seenAny = false;
        foreach (var item in items)
        {
            var itemKey = mode switch
            {
                WorkItemListMode.Repository => item.RepositoryGroupKey,
                WorkItemListMode.Ai => item.AiGroupKey,
                WorkItemListMode.Kind => item.KindGroupKey,
                _ => null
            };

            if (!seenAny)
            {
                key = itemKey;
                seenAny = true;
            }
            else if (key != itemKey)
            {
                return null;
            }
        }

        return seenAny ? key : null;
    }

    /// <summary>Unicode-Glyph einer <see cref="Domain.Enums.WorkItemKind"/> für das Auftragsart-Badge
    /// auf der Kachel — <c>null</c> bedeutet „kein Symbol/kein Badge" (<c>Unspecified</c> und
    /// unbekannte Werte).</summary>
    public static string? KindSymbol(Domain.Enums.WorkItemKind kind)
        => kind switch
        {
            Domain.Enums.WorkItemKind.Manual => "✋",
            Domain.Enums.WorkItemKind.Instruction => "📣",
            Domain.Enums.WorkItemKind.IssuePreparation => "🔍",
            Domain.Enums.WorkItemKind.PullRequest => "🔀",
            Domain.Enums.WorkItemKind.Alert => "⚠",
            _ => null
        };

    /// <summary>
    /// Erzeugt die Sortierdeskriptoren für den gegebenen Modus. Die Gruppen-Fallback-Flags werden
    /// aufsteigend sortiert, damit die Fallback-Gruppe ("Nicht ausgeführt"/"Ohne Repository") am
    /// Ende erscheint. In den gruppierten Modi (Repository/KI/Auftragsart) wirkt danach die
    /// Prioritätsstaffel <c>Priority</c> aufsteigend innerhalb der Gruppe, gefolgt vom
    /// <see cref="ActiveWorkItemPanelItem.SortTimestamp"/> absteigend.
    /// Im flachen Datums-Modus (<see cref="WorkItemListMode.Date"/>) ist dagegen der
    /// <see cref="ActiveWorkItemPanelItem.SortTimestamp"/> absteigend das <b>führende</b>
    /// Sortierkriterium: „Datum" bedeutet hier die <b>letzte fachliche Chat-Aktivität</b> der
    /// Aufgabe — also der Zeitpunkt der letzten bestätigten, anwendungsvermittelten
    /// Prompt-Übergabe an die Agentensitzung (Fallback für Aufgaben ohne jede bisherige
    /// Aktivität: Erstellungszeitpunkt). Als Aktivität zählen ausschließlich
    /// anwendungsvermittelte Prompt-Übergaben; <b>direkte Tastatur-/Paste-Eingaben im
    /// Konsolen-Terminal zählen nicht</b> als Aktivität, ebenso wenig Antwortausgaben,
    /// Heartbeats oder reine Statuswechsel (läuft/wartet). Die Prioritätsstaffel wirkt im
    /// Datums-Modus erst als zweites Kriterium innerhalb gleicher bzw. auf
    /// Persistenzgenauigkeit (1 ms) gleicher Zeitstempel; <c>Title</c> und <c>Id</c> dienen als
    /// stabile, deterministische Tie-Breaker bei Zeitstempel-Gleichstand.
    /// </summary>
    /// <param name="mode">Der anzuzeigende Modus.</param>
    /// <returns>Die anzuwendenden Sortierdeskriptoren.</returns>
    public static IReadOnlyList<SortDescription> CreateSortDescriptors(WorkItemListMode mode)
        => mode switch
        {
            WorkItemListMode.Repository =>
            [
                new SortDescription(nameof(ActiveWorkItemPanelItem.RepositoryGroupIsFallback), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.RepositoryGroupName), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.SortTimestamp), ListSortDirection.Descending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Title), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Id), ListSortDirection.Ascending),
            ],
            WorkItemListMode.Ai =>
            [
                new SortDescription(nameof(ActiveWorkItemPanelItem.AiGroupIsFallback), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.AiGroupName), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.SortTimestamp), ListSortDirection.Descending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Title), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Id), ListSortDirection.Ascending),
            ],
            WorkItemListMode.Kind =>
            [
                new SortDescription(nameof(ActiveWorkItemPanelItem.KindSortOrder), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.SortTimestamp), ListSortDirection.Descending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Title), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Id), ListSortDirection.Ascending),
            ],
            _ =>
            [
                new SortDescription(nameof(ActiveWorkItemPanelItem.SortTimestamp), ListSortDirection.Descending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Title), ListSortDirection.Ascending),
                new SortDescription(nameof(ActiveWorkItemPanelItem.Id), ListSortDirection.Ascending),
            ]
        };

    /// <summary>
    /// Erzeugt den Gruppierungsdeskriptor für den gegebenen Modus oder <c>null</c> im Modus
    /// <see cref="WorkItemListMode.Date"/> (flache Liste ohne Gruppierung).
    /// </summary>
    /// <param name="mode">Der anzuzeigende Modus.</param>
    /// <returns>Der Gruppierungsdeskriptor oder <c>null</c>.</returns>
    public static PropertyGroupDescription? CreateGroupDescriptor(WorkItemListMode mode)
        => mode switch
        {
            WorkItemListMode.Repository => new PropertyGroupDescription(nameof(ActiveWorkItemPanelItem.RepositoryGroupName)),
            WorkItemListMode.Ai => new PropertyGroupDescription(nameof(ActiveWorkItemPanelItem.AiGroupName)),
            WorkItemListMode.Kind => new PropertyGroupDescription(nameof(ActiveWorkItemPanelItem.KindGroupName)),
            _ => null
        };

    /// <summary>Wendet die zum Modus gehörigen Sort- und Gruppierungsdeskriptoren auf die View an.</summary>
    /// <param name="view">Die zu konfigurierende Collection-View.</param>
    /// <param name="mode">Der anzuzeigende Modus.</param>
    public static void Configure(ListCollectionView view, WorkItemListMode mode)
    {
        view.GroupDescriptions.Clear();
        view.SortDescriptions.Clear();

        var groupDescriptor = CreateGroupDescriptor(mode);
        if (groupDescriptor is not null)
        {
            view.GroupDescriptions.Add(groupDescriptor);
        }

        foreach (var sortOrder in CreateSortDescriptors(mode))
        {
            view.SortDescriptions.Add(sortOrder);
        }
    }
}
