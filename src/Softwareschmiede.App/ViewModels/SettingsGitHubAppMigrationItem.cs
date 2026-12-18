namespace Softwareschmiede.App.ViewModels;

/// <summary>Flache Darstellung einer Zielereignisart in der GitHub-App-Migrationsdiagnose.</summary>
public sealed class SettingsGitHubAppMigrationItem
{
    /// <summary>Erstellt die Darstellung.</summary>
    /// <param name="connectionName">Name der GitHub-App-Anbindung.</param>
    /// <param name="eventType">GitHub-Webhookereignisname.</param>
    /// <param name="canDeliver">Ob die Ereignisart nachweisbar zustellfähig ist.</param>
    /// <param name="missingRequirements">Fehlende Berechtigungen und Webhook-Abonnements.</param>
    public SettingsGitHubAppMigrationItem(
        string connectionName,
        string eventType,
        bool canDeliver,
        IReadOnlyList<string> missingRequirements)
    {
        ConnectionName = connectionName;
        EventType = eventType;
        CanDeliver = canDeliver;
        MissingText = missingRequirements.Count == 0
            ? "Alle erforderlichen Berechtigungen und Webhook-Abonnements sind vorhanden."
            : string.Join("; ", missingRequirements);
        StatusText = canDeliver
            ? $"{connectionName}: {eventType} — zustellfähig"
            : $"{connectionName}: {eventType} — nicht vollständig konfiguriert";
    }

    /// <summary>Name der GitHub-App-Anbindung.</summary>
    public string ConnectionName { get; }

    /// <summary>GitHub-Webhookereignisname.</summary>
    public string EventType { get; }

    /// <summary>Ob die Ereignisart nachweisbar zustellfähig ist.</summary>
    public bool CanDeliver { get; }

    /// <summary>Verständliche Statuszeile der Ereignisart.</summary>
    public string StatusText { get; }

    /// <summary>Konkret benannte fehlende Anforderungen oder Bestätigungstext.</summary>
    public string MissingText { get; }
}
