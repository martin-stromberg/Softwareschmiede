namespace Softwareschmiede.Infrastructure.Data;

/// <summary>
/// Gemeinsame, laienverständlich begründete Validierung des Dateinamen-Anteils eines
/// Datenbank-Zielpfads — von UI (frühe syntaktische Rückmeldung) und Wechsel-Service
/// (verbindliche Prüfung vor jeder Persistierung) konsistent verwendet.
/// </summary>
public static class DatabaseFileNameValidator
{
    // Windows-reservierte Gerätenamen: Windows prüft den Basisnamen vor der Endung,
    // daher sind sowohl „CON" als auch „CON.db" als reguläre Dateien unerzeugbar.
    private static readonly HashSet<string> ReservedDeviceBaseNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>Ermittelt das erste im Dateinamen unzulässige Zeichen.</summary>
    /// <param name="fileName">Der Dateiname (nicht der volle Pfad — sonst würde der Laufwerks-Doppelpunkt beanstandet).</param>
    /// <returns>Das erste ungültige Zeichen oder <c>null</c>, wenn der Name zulässige Zeichen enthält.</returns>
    public static char? FindInvalidFileNameCharacter(string fileName)
    {
        var index = fileName.IndexOfAny(Path.GetInvalidFileNameChars());
        return index >= 0 ? fileName[index] : null;
    }

    /// <summary>Prüft, ob der Dateiname auf einen Windows-reservierten Gerätenamen zielt
    /// (z. B. <c>CON.db</c> — Windows wertet den Basisnamen vor der Endung aus).</summary>
    /// <param name="fileName">Der Dateiname inklusive Endung.</param>
    public static bool IsReservedDeviceFileName(string fileName)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        return !string.IsNullOrEmpty(baseName) && ReservedDeviceBaseNames.Contains(baseName);
    }

    /// <summary>Handlungsorientierte Meldung für ein unzulässiges Zeichen im Dateinamen.</summary>
    public static string BuildInvalidCharacterMessage(char invalidCharacter)
        => $"Der Dateiname des Datenbankpfads enthält das Zeichen „{invalidCharacter}“, das in Windows-Dateinamen nicht erlaubt ist. Bitte entfernen oder ersetzen Sie es.";

    /// <summary>Handlungsorientierte Meldung für einen reservierten Gerätenamen als Dateiname.</summary>
    public static string BuildReservedDeviceNameMessage(string fileName)
        => $"Der Dateiname „{fileName}“ ist in Windows nicht als Datei verwendbar, weil „{Path.GetFileNameWithoutExtension(fileName)}“ ein reservierter Gerätename ist. Bitte wählen Sie einen anderen Dateinamen.";
}
