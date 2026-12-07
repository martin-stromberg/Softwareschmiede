namespace Softwareschmiede.Domain.Enums;

/// <summary>Erweiterungsmethoden für <see cref="LogEntryType"/>.</summary>
public static class LogEntryTypeExtensions
{
    /// <summary>Deutscher Anzeigetext für benutzerseitig sichtbare Protokolltyp-Bezeichnungen.
    /// Entspricht den historischen deutschen Enum-Namen (vor der Codesprache-Umstellung, Issue #5),
    /// die auch als Legacy-Strings in der Datenbank persistiert bleiben.</summary>
    public static string ToDisplayText(this LogEntryType type) => type switch
    {
        LogEntryType.Prompt => "Prompt",
        LogEntryType.AiResponse => "KiAntwort",
        LogEntryType.StatusTransition => "StatusUebergang",
        LogEntryType.TestResult => "TestErgebnis",
        LogEntryType.GitAction => "GitAktion",
        LogEntryType.CliOutput => "CliOutput",
        LogEntryType.RateLimit => "RateLimit",
        LogEntryType.SystemMessage => "SystemMeldung",
        _ => type.ToString()
    };
}
