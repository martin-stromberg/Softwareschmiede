namespace Softwareschmiede.App.ViewModels;

/// <summary>Prioritätsstaffel der Kachelsortierung der aktiven Aufgabenliste:
/// die aufsteigende Sortierreihenfolge der Werte ist die fachliche Staffel.</summary>
public enum ActiveWorkItemPriority
{
    /// <summary>Aufgabe mit aktuell laufender CLI-Ausführung.</summary>
    Running = 0,

    /// <summary>Aufgabe mit ungeklärten SCM-Ereignissen (manuell zu klären).</summary>
    NeedsClarification = 1,

    /// <summary>Übrige aktive Aufgaben.</summary>
    Other = 2
}
