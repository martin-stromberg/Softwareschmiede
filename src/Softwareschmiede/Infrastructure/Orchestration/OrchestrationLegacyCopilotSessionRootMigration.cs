namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Ergebnis der einmaligen Migration eines flachen Legacy-Copilot-Sessionroots.</summary>
internal enum OrchestrationLegacyCopilotMigrationStatus
{
    /// <summary>Es liegt kein flaches Legacy-Copilot-Layout vor.</summary>
    NoLegacyLayout,
    /// <summary>Die Legacy-Daten wurden vollständig in den plugin-eigenen Teilbaum übernommen.</summary>
    Migrated,
    /// <summary>Der plugin-eigene Zielteilbaum existiert bereits und wurde nicht überschrieben.</summary>
    TargetAlreadyExists,
    /// <summary>Das Legacy-Layout ist unvollständig/uneindeutig und wird nicht übernommen.</summary>
    RejectedAmbiguousLayout,
    /// <summary>Die Migration ist fehlgeschlagen; das Ziel wurde nicht teilweise übernommen.</summary>
    Failed,
}

/// <summary>Geheimnisfreies Ergebnis der Legacy-Migration.</summary>
internal sealed record OrchestrationLegacyCopilotMigrationResult(
    OrchestrationLegacyCopilotMigrationStatus Status,
    string? Warning)
{
    internal bool Migrated => Status == OrchestrationLegacyCopilotMigrationStatus.Migrated;
}

/// <summary>Einmalige, fail-closed Migration des ursprünglich flachen Copilot-Sessionroots
/// (<c>copilot-home</c>, <c>copilot-cache</c>, <c>work</c>, <c>mcp-config.json</c> direkt im
/// Projektcontainer) in den plugin-eigenen Copilot-Teilbaum. Die Migration kopiert zunächst in
/// ein Staging-Verzeichnis und atomisiert den Zielteilbaum erst nach vollständiger Kopie durch
/// einen Verzeichnis-Move. Ein bereits bestehender nicht-leerer Zielteilbaum wird niemals
/// überschrieben; unvollständige oder nicht eindeutig verwaltbare Legacy-Bestände bleiben
/// unverändert liegen und führen zu einer Warnung statt zu einer stillschweigenden Übernahme.</summary>
internal static class OrchestrationLegacyCopilotSessionRootMigration
{
    private static readonly string[] ManagedEntries = ["copilot-home", "copilot-cache", "work", "mcp-config.json"];

    /// <summary>Migriert ein flaches Copilot-Legacy-Layout unterhalb von
    /// <paramref name="projectSessionRoot"/> nach <paramref name="copilotPluginSessionRoot"/>,
    /// sofern das Ziel noch nicht existiert.</summary>
    internal static OrchestrationLegacyCopilotMigrationResult MigrateIfNeeded(string projectSessionRoot, string copilotPluginSessionRoot)
    {
        var projectRoot = Path.GetFullPath(projectSessionRoot);
        var targetRoot = Path.GetFullPath(copilotPluginSessionRoot);
        var projectRootWithSeparator = projectRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!targetRoot.StartsWith(projectRootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Das Copilot-Zielsessionroot liegt nicht unterhalb des Projektcontainers; die Legacy-Migration wird fail-closed abgelehnt.");

        var legacyCopilotHome = Path.Combine(projectRoot, "copilot-home");
        if (!Directory.Exists(legacyCopilotHome))
            return new OrchestrationLegacyCopilotMigrationResult(OrchestrationLegacyCopilotMigrationStatus.NoLegacyLayout, null);

        if (Directory.Exists(targetRoot) && Directory.EnumerateFileSystemEntries(targetRoot).Any())
        {
            // Das Ziel ist führend. Ob es ein bereits migriertes oder neu erzeugtes Layout ist,
            // entscheidet die normale Layout-Factory; die Migration darf hier niemals Daten
            // überschreiben oder zwei Bestände mischen.
            return new OrchestrationLegacyCopilotMigrationResult(OrchestrationLegacyCopilotMigrationStatus.TargetAlreadyExists, null);
        }

        if (!File.Exists(Path.Combine(legacyCopilotHome, "config.json")))
        {
            return new OrchestrationLegacyCopilotMigrationResult(
                OrchestrationLegacyCopilotMigrationStatus.RejectedAmbiguousLayout,
                "Das flache Legacy-Copilot-Layout ist unvollständig und wird nicht migriert; die Session wird kontrolliert neu aufgebaut.");
        }

        var pluginsDirectory = Path.GetDirectoryName(targetRoot);
        if (string.IsNullOrWhiteSpace(pluginsDirectory))
            throw new InvalidOperationException("Das Copilot-Zielsessionroot hat kein übergeordnetes plugins-Verzeichnis; die Legacy-Migration wird fail-closed abgelehnt.");
        var stagingRoot = Path.Combine(pluginsDirectory, ".copilot-legacy-migration-" + Guid.NewGuid().ToString("N"));
        var stagingMoved = false;
        try
        {
            OrchestrationLayoutSecurity.CreatePrivateDirectory(pluginsDirectory);
            OrchestrationLayoutSecurity.CreatePrivateDirectory(stagingRoot);
            foreach (var entryName in ManagedEntries)
            {
                var source = Path.Combine(projectRoot, entryName);
                var destination = Path.Combine(stagingRoot, entryName);
                if (Directory.Exists(source))
                    CopyDirectoryWithoutReparsePoints(source, destination);
                else if (File.Exists(source))
                    CopyFileWithoutReparsePoints(source, destination);
            }

            // Die von der Factory verwalteten Gerüstverzeichnisse dürfen im Altbestand fehlen
            // (z. B. nach einem früheren abgebrochenen Start); sie enthalten keine Beweiskraft über
            // die Session und werden daher als leere Struktur ergänzt. Fehlt dagegen config.json,
            // wird oben fail-closed abgelehnt, weil dann keine verwaltete Copilot-Session erkennbar ist.
            OrchestrationLayoutSecurity.CreatePrivateDirectory(Path.Combine(stagingRoot, "copilot-home", "agents"));
            OrchestrationLayoutSecurity.CreatePrivateDirectory(Path.Combine(stagingRoot, "copilot-cache"));
            OrchestrationLayoutSecurity.CreatePrivateDirectory(Path.Combine(stagingRoot, "work"));
            if (!File.Exists(Path.Combine(stagingRoot, "copilot-home", "config.json")))
            {
                return new OrchestrationLegacyCopilotMigrationResult(
                    OrchestrationLegacyCopilotMigrationStatus.Failed,
                    "Das Legacy-Copilot-Layout konnte nicht vollständig übernommen werden; das Zielsessionroot wurde nicht verändert.");
            }

            if (Directory.Exists(targetRoot) && Directory.EnumerateFileSystemEntries(targetRoot).Any())
            {
                return new OrchestrationLegacyCopilotMigrationResult(OrchestrationLegacyCopilotMigrationStatus.TargetAlreadyExists, null);
            }

            if (Directory.Exists(targetRoot))
                Directory.Delete(targetRoot, recursive: false);
            Directory.Move(stagingRoot, targetRoot);
            stagingMoved = true;

            var cleanupFailures = new List<string>();
            foreach (var entryName in ManagedEntries)
            {
                var source = Path.Combine(projectRoot, entryName);
                try
                {
                    if (Directory.Exists(source))
                        Directory.Delete(source, recursive: true);
                    else if (File.Exists(source))
                        File.Delete(source);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    cleanupFailures.Add(entryName);
                }
            }

            return new OrchestrationLegacyCopilotMigrationResult(
                OrchestrationLegacyCopilotMigrationStatus.Migrated,
                cleanupFailures.Count == 0
                    ? null
                    : "Die Legacy-Copilot-Daten wurden migriert, aber veraltete Reste konnten nicht sofort entfernt werden: " + string.Join(", ", cleanupFailures));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new OrchestrationLegacyCopilotMigrationResult(
                OrchestrationLegacyCopilotMigrationStatus.Failed,
                "Das Legacy-Copilot-Layout konnte nicht sicher migriert werden; die Session wird kontrolliert neu aufgebaut. Technischer Hinweis: " + ex.GetType().Name);
        }
        finally
        {
            if (!stagingMoved && Directory.Exists(stagingRoot))
            {
                try
                {
                    Directory.Delete(stagingRoot, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static void CopyDirectoryWithoutReparsePoints(string sourceDirectory, string destinationDirectory)
    {
        EnsureNoReparsePoint(sourceDirectory);
        OrchestrationLayoutSecurity.CreatePrivateDirectory(destinationDirectory);
        foreach (var sourceFile in Directory.EnumerateFiles(sourceDirectory))
        {
            CopyFileWithoutReparsePoints(sourceFile, Path.Combine(destinationDirectory, Path.GetFileName(sourceFile)));
        }

        foreach (var childDirectory in Directory.EnumerateDirectories(sourceDirectory))
        {
            CopyDirectoryWithoutReparsePoints(childDirectory, Path.Combine(destinationDirectory, Path.GetFileName(childDirectory)));
        }
    }

    private static void CopyFileWithoutReparsePoints(string sourceFile, string destinationFile)
    {
        EnsureNoReparsePoint(sourceFile);
        File.Copy(sourceFile, destinationFile, overwrite: false);
    }

    private static void EnsureNoReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Das Legacy-Copilot-Layout enthält einen Reparse-Point und wird nicht rekursiv übernommen.");
    }
}
