namespace Softwareschmiede.Application.Services;

/// <summary>Endanwender-verständliche deutsche Anzeigenamen der technischen Audit-Rohwerte
/// (Werkzeugschlüssel und Ergebniswerte). Die Abbildung ist die einzige verbindliche Quelle
/// sowohl für die formatierte Anzeige als auch für den Freitextfilter der Audit-Einsicht:
/// Nur so kann der Filter dieselben übersetzten Begriffe finden, die die Anwenderin in der
/// Liste tatsächlich liest. Unbekannte Rohwerte werden unverändert durchgereicht — die
/// Anzeige bleibt damit auch für zukünftige Werkzeuge ehrlich.</summary>
public static class ProjectOrchestrationAuditDisplayNames
{
    private static readonly (string RawValue, string DisplayName)[] ToolNames =
    [
        ("list_project_events", "Projektereignisse lesen"),
        ("list_work_items", "Aufgaben auflisten"),
        ("get_work_item_status", "Aufgabenstatus abrufen"),
        ("start_issue_task", "Issue-Aufgabe starten"),
        ("start_security_issue_task", "Sicherheits-Issue-Aufgabe starten"),
        ("start_pull_request_task", "Pull-Request-Aufgabe starten"),
        ("start_cli", "CLI starten"),
        ("stop_cli", "CLI stoppen"),
        ("complete_work_item", "Aufgabe abschließen"),
        ("set_project_pause", "Projektpause steuern"),
        ("send_prompt", "Prompt an die Session senden"),
        ("comment_add", "SCM-Kommentar erstellen"),
        ("reaction_add", "SCM-Reaktion setzen"),
        ("issue_body_update", "Issue-Beschreibung ersetzen"),
        ("issue_assign", "Issue-Selbstzuweisung"),
        ("list_event_ledger", "Ereignis-Ledger lesen"),
        ("upsert_event_ledger_entry", "Ereignis-Ledger-Eintrag schreiben"),
        ("delete_event_ledger_entry", "Ereignis-Ledger-Eintrag löschen"),
        ("orchestration_session", "Orchestrierungs-Session"),
        ("ingestion_sender_policy", "Ereignis-Absenderprüfung"),
        ("ingestion_project_disabled", "Ereignis bei deaktivierter Projekt-Orchestrierung"),
    ];

    private static readonly (string RawValue, string DisplayName)[] Outcomes =
    [
        ("Success", "erfolgreich"),
        ("Error", "fehlgeschlagen"),
        ("Conflict", "Konflikt — der angeforderte Zustand war nicht eindeutig möglich"),
        ("rejected", "abgelehnt"),
        // Session-Lebenszykluswerte: Produktiv stehen sie im Ergebnisfeld von Einträgen des
        // Werkzeugs "orchestration_session" (ggf. mit technischem Detail nach einem Doppelpunkt,
        // z. B. "session-error:InvalidOperationException").
        ("session-started", "Session gestartet"),
        ("session-loaded", "Session fortgesetzt"),
        ("session-rebuilt", "Session neu aufgebaut"),
        ("session-error", "Sessionfehler aufgetreten"),
        ("session-terminated-plugin-switch", "Session für Pluginwechsel beendet"),
        ("session-controlled-completion", "Session kontrolliert abgeschlossen"),
        ("sessionroot-legacy-copilot-migrated", "Frühere Copilot-Sessiondaten übernommen"),
        ("sessionroot-legacy-copilot-warning", "Warnung bei früheren Copilot-Sessiondaten"),
        ("session-plugin-mismatch", "Session-Plugin-Konflikt"),
    ];

    /// <summary>Deutscher Anzeigename eines Werkzeug-Rohwerts; unbekannte Werte werden
    /// unverändert zurückgegeben (keine erfundene Übersetzung).</summary>
    public static string FormatToolName(string toolName)
    {
        foreach (var (rawValue, displayName) in ToolNames)
        {
            if (string.Equals(rawValue, toolName, StringComparison.Ordinal))
                return displayName;
        }
        return toolName;
    }

    /// <summary>Deutscher Anzeigename eines Ergebnis-Rohwerts; unbekannte Werte werden
    /// unverändert zurückgegeben. Die produktive zusammengesetzte Form <c>schlüssel:detail</c>
    /// (z. B. Sessionfehler mit technischem Detail) wird am ersten Doppelpunkt getrennt:
    /// Der Schlüssel wird übersetzt, das Detail bleibt als nachvollziehbarer Anhang erhalten.</summary>
    public static string FormatOutcome(string outcome)
    {
        var key = outcome;
        var detail = string.Empty;
        var separatorIndex = outcome.IndexOf(':');
        if (separatorIndex > 0)
        {
            key = outcome[..separatorIndex];
            detail = outcome[(separatorIndex + 1)..];
        }
        foreach (var (rawValue, displayName) in Outcomes)
        {
            if (string.Equals(rawValue, key, StringComparison.Ordinal))
                return detail.Length == 0 ? displayName : displayName + " — " + detail;
        }
        return outcome;
    }

    /// <summary>Liefert die Werkzeug-Rohwerte, deren deutscher Anzeigename den Filtertext
    /// enthält (Groß-/Kleinschreibung unerheblich). Damit findet der Auditfilter dieselben
    /// übersetzten Begriffe, die in der Anzeige stehen — zusätzlich zum ohnehin geprüften
    /// Rohwert selbst.</summary>
    public static IReadOnlyList<string> GetToolNameRawValuesMatchingDisplayFilter(string filter)
        => GetRawValuesMatchingDisplayFilter(ToolNames, filter);

    /// <summary>Liefert die Ergebnis-Rohwerte, deren deutscher Anzeigename den Filtertext
    /// enthält (Groß-/Kleinschreibung unerheblich).</summary>
    public static IReadOnlyList<string> GetOutcomeRawValuesMatchingDisplayFilter(string filter)
        => GetRawValuesMatchingDisplayFilter(Outcomes, filter);

    private static IReadOnlyList<string> GetRawValuesMatchingDisplayFilter(
        (string RawValue, string DisplayName)[] mapping,
        string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return [];
        var matches = new List<string>();
        foreach (var (rawValue, displayName) in mapping)
        {
            if (displayName.Contains(filter, StringComparison.OrdinalIgnoreCase))
                matches.Add(rawValue);
        }
        return matches;
    }
}
