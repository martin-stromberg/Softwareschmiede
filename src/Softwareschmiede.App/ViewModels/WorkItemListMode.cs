namespace Softwareschmiede.App.ViewModels;

/// <summary>Anzeigemodus der aktiven Aufgabenliste (Seitenleiste und Dashboard).</summary>
public enum WorkItemListMode
{
    /// <summary>Flache Liste, sortiert nach letzter fachlicher Chat-Aktivität (anwendungsvermittelte Prompt-Übergabe; direkte Konsoleneingaben zählen nicht), Fallback Erstellungszeitpunkt.</summary>
    Date,

    /// <summary>Gruppiert nach Repository-Name, innerhalb der Gruppe nach Priorität und letzter fachlicher Chat-Aktivität.</summary>
    Repository,

    /// <summary>Gruppiert nach aktiver bzw. zuletzt verwendeter KI, innerhalb der Gruppe nach Priorität und letzter fachlicher Chat-Aktivität.</summary>
    Ai,

    /// <summary>Gruppiert nach Auftragsart (<see cref="Domain.Enums.WorkItemKind"/>), innerhalb der Gruppe nach Priorität und letzter fachlicher Chat-Aktivität.</summary>
    Kind
}
