namespace Softwareschmiede.Domain.Enums;

/// <summary>Beobachtungsweg für SCM-Ereignisse aus GitHub-Repositories. Der Modus wirkt
/// ausschließlich auf die Beobachtungsquelle des bisherigen Inbox-/Pull-Abrufs; die
/// Keyword-basierte Auslösung im Ereigniskern bleibt in beiden Modi unverändert.</summary>
public enum ScmObservationMode
{
    /// <summary>Bisheriger Abruf: Die App beobachtet die registrierten Repositories selbst
    /// regelmäßig (verknüpfte Referenzen, repository-weite Enumeration, Notifications-Inbox).
    /// Standard und rückwärtskompatibles Verhalten.</summary>
    InboxPull = 0,

    /// <summary>GitHub-App-Weg: GitHub meldet Ereignisse über die GitHub-App an den
    /// Status-Server; die App holt sie dort ab. Der Inbox-/Pull-Abruf für GitHub wird
    /// erst abgeschaltet, wenn die App-Einrichtung über den Status-Endpunkt bestätigt
    /// vollständig ist — andernfalls bleibt er als Absicherung aktiv.</summary>
    GitHubApp = 1,
}
