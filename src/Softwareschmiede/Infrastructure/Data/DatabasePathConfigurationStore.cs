using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Data;

/// <summary>
/// Statischer Speicher (Gateway) der Bootstrap-Konfiguration des Datenbankpfads. Die Konfiguration
/// liegt als JSON-Datei unter <c>%LocalAppData%\Softwareschmiede\database-path-&lt;installationshash&gt;.json</c>
/// — update-überlebend und installationsbezogen (der Hash bindet sie an das Installationsverzeichnis).
/// Fehlende oder kaputte Dateien fallen konservativ auf die Default-Konfiguration zurück.
/// Jedes Speichern ist atomar: vollständige Serialisierung in eine temporäre Schwesterdatei,
/// dann atomarer Ersetzungs-Move — eine abgeschnittene/ungültige JSON am Zielpfad ist dadurch
/// konstruktionsbedingt unmöglich.
/// </summary>
public static class DatabasePathConfigurationStore
{
    /// <summary>Name der Test-Umgebungsvariablen, die den Ablageort der Bootstrap-Konfiguration
    /// überschreibt und die Installationshash-Ableitung vollständig umgeht.</summary>
    public const string BootstrapConfigPathOverrideVariable = "SOFTWARESCHMIEDE_TEST_BOOTSTRAP_CONFIG_PATH";

    private const string ConfigDirectoryName = "Softwareschmiede";
    private const string ConfigFilePrefix = "database-path-";
    private const string ConfigFileExtension = ".json";

    /// <summary>
    /// Ermittelt den Dateipfad der Bootstrap-Konfiguration: Bei gesetztem Test-Override dessen Wert,
    /// andernfalls der installationsbezogene Pfad unter <c>%LocalAppData%\Softwareschmiede</c>.
    /// </summary>
    public static string ResolveFilePath()
    {
        var overridePath = Environment.GetEnvironmentVariable(BootstrapConfigPathOverrideVariable);
        if (!string.IsNullOrEmpty(overridePath))
        {
            return overridePath;
        }

        return ResolveFilePathForBaseDirectory(AppContext.BaseDirectory);
    }

    /// <summary>
    /// Leitet den installationsbezogenen Konfigurationspfad aus einem Installationsverzeichnis ab:
    /// gleiches Verzeichnis ergibt denselben Pfad (stabil über Updates), verschiedene Verzeichnisse
    /// verschiedene Pfade.
    /// </summary>
    internal static string ResolveFilePathForBaseDirectory(string baseDirectory)
    {
        var hash = ComputeInstallationHash(baseDirectory);
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ConfigDirectoryName,
            ConfigFilePrefix + hash + ConfigFileExtension);
    }

    /// <summary>
    /// Liest die Bootstrap-Konfiguration synchron. Fehlende, kaputte oder unleserliche Dateien
    /// liefern die Default-Konfiguration (Modus <see cref="Domain.Enums.DatabasePathMode.Automatic"/>,
    /// keine ausstehende Kopie) — niemals eine Ausnahme.
    /// </summary>
    public static DatabasePathConfiguration Load()
        => Load(ResolveFilePath());

    /// <summary>Liest die Bootstrap-Konfiguration synchron vom angegebenen Pfad (Fallback wie <see cref="Load()"/>).</summary>
    public static DatabasePathConfiguration Load(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return new DatabasePathConfiguration();
            }

            var json = File.ReadAllText(filePath);
            var configuration = JsonSerializer.Deserialize<DatabasePathConfiguration>(json);
            return configuration ?? new DatabasePathConfiguration();
        }
        catch (Exception)
        {
            // Konservatives Fallback-Muster analog kaputter version.json: Eine fehlende/kaputte/
            // unleserliche Bootstrap-Konfiguration darf den Start niemals crashen lassen. Dank der
            // atomaren Speicherung ist "kaputt" nur durch externe Eingriffe erreichbar; der Fallback
            // bleibt als Schutz für genau diese Fälle bestehen.
            return new DatabasePathConfiguration();
        }
    }

    /// <summary>
    /// Speichert die Bootstrap-Konfiguration atomar: vollständige Serialisierung in eine temporäre
    /// Schwesterdatei <c>&lt;configdatei&gt;.tmp</c>, Flush + Schließen, dann atomarer Ersetzungs-Move.
    /// Schreibfehler werden als Ausnahme an den Aufrufer gemeldet — die Zieldatei bleibt dabei
    /// garantiert unverändert im bisherigen validen Zustand.
    /// </summary>
    public static void Save(DatabasePathConfiguration configuration)
        => Save(configuration, ResolveFilePath());

    /// <summary>Speichert die Bootstrap-Konfiguration atomar am angegebenen Pfad (siehe <see cref="Save(DatabasePathConfiguration)"/>).</summary>
    public static void Save(DatabasePathConfiguration configuration, string filePath)
    {
        var json = JsonSerializer.Serialize(configuration);
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = filePath + ".tmp";
        var bytes = new UTF8Encoding(false).GetBytes(json);
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }

        File.Move(tempPath, filePath, overwrite: true);
    }

    private static string ComputeInstallationHash(string baseDirectory)
    {
        var normalized = Path.GetFullPath(baseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var builder = new StringBuilder(capacity: 16);
        for (var i = 0; i < 8; i++)
        {
            builder.Append(hashBytes[i].ToString("x2"));
        }

        return builder.ToString();
    }
}
