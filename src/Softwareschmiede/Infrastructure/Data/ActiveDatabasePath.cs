namespace Softwareschmiede.Infrastructure.Data;

/// <summary>
/// Prozessrealität des Datenbankpfads: der beim Start dieses Prozesses tatsächlich an den
/// <c>SoftwareschmiedeDbContext</c> gebundene Pfad. Er unterscheidet sich von der persistierten
/// Zielkonfiguration, solange ein gespeicherter Wechsel noch nicht durch einen Neustart wirksam
/// geworden ist — die laufende Instanz arbeitet dann weiterhin mit dem bisherigen Datenbestand.
/// Wird genau einmal beim Host-Aufbau in <c>App.xaml.cs</c>/<c>ConfigureServices</c> gesetzt.
/// </summary>
public static class ActiveDatabasePath
{
    private static string? _current;

    /// <summary>Der im laufenden Prozess tatsächlich gebundene Datenbankpfad, falls bereits gesetzt.</summary>
    public static string? Current => _current;

    /// <summary>Setzt den prozessual gebundenen Datenbankpfad. Ausschließlich beim Start aus
    /// <c>ConfigureServices</c> aufzurufen — der Pfad ist prozessweit fixiert.</summary>
    /// <param name="path">Der an <c>UseSqlite</c> gebundene Datenbankpfad.</param>
    public static void Set(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Der aktive Datenbankpfad darf nicht leer sein.", nameof(path));
        }

        _current = path;
    }

    /// <summary>Test-Seam: setzt den Zustand zurück, damit Tests keinen statischen Zustand vererben.</summary>
    internal static void Reset() => _current = null;
}
