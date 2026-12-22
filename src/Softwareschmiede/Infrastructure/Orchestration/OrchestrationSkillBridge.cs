namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Spiegelt den einzigen deklarierten Orchestrierungs-Skill des Anwenders als
/// reproduzierbaren Datei-Snapshot in ein isoliertes Orchestrierer-Home. Die Anwendung erzeugt
/// oder verändert den Skill niemals; sie kopiert ausschließlich den bereits vom Anwender unter
/// der dokumentierten kanonischen Ablage bereitgestellten Ordner. Symlinks/Junctions werden
/// bewusst abgelehnt: Sie wären unter Windows privilegierungs- und reparse-abhängig und könnten
/// die kontrollierte Home-Isolation durch Ziele außerhalb des Snapshots unterlaufen.</summary>
internal static class OrchestrationSkillBridge
{
    internal const string CanonicalSkillName = "softwareschmiede-scm-events";
    internal const string SkillFileName = "SKILL.md";

    internal static string GetCanonicalSourceDirectory()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".agents",
            "skills",
            CanonicalSkillName);

    /// <summary>Erneuert den Zielspiegel des kanonischen Skills. Fehlt die Quelle oder ihre
    /// <c>SKILL.md</c>, wird ein früherer Zielspiegel entfernt, damit kein veralteter
    /// Schattenbestand weiter sichtbar bleibt. Der Austausch erfolgt über ein vollständig
    /// aufgebautes temporäres Geschwisterverzeichnis; Kopiermängel lassen den alten Bestand
    /// unverändert und werden als Fehler sichtbar.</summary>
    internal static void RefreshSkillMirror(string targetSkillDirectory, string? sourceSkillDirectoryOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetSkillDirectory);
        var source = Path.GetFullPath(sourceSkillDirectoryOverride ?? GetCanonicalSourceDirectory());
        var target = Path.GetFullPath(targetSkillDirectory);
        var sourceSkillFile = Path.Combine(source, SkillFileName);
        if (!File.Exists(sourceSkillFile))
        {
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            return;
        }

        EnsureNoReparsePoints(source);
        var parent = Path.GetDirectoryName(target)
            ?? throw new InvalidOperationException("Das Ziel der Orchestrierer-Skill-Brücke besitzt kein übergeordnetes Verzeichnis.");
        OrchestrationLayoutSecurity.CreatePrivateDirectory(parent);
        var temporary = Path.Combine(parent, Path.GetFileName(target) + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectoryWithoutReparsePoints(source, temporary);
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            Directory.Move(temporary, target);
        }
        catch
        {
            try
            {
                if (Directory.Exists(temporary))
                    Directory.Delete(temporary, recursive: true);
            }
            catch (IOException)
            {
                // Der ursprüngliche Fehler ist führend; ein verbleibendes Temp-Verzeichnis wird
                // beim nächsten Refresh durch einen neuen eindeutigen Namen nicht übernommen.
            }
            catch (UnauthorizedAccessException)
            {
                // Wie oben: Der Brückenfehler selbst bleibt fail-closed sichtbar.
            }

            throw;
        }
    }

    private static void EnsureNoReparsePoints(string root)
    {
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Der Orchestrierungs-Skill ist selbst ein Reparse-Point und wird aus Sicherheitsgründen nicht in das isolierte Home gespiegelt: " + root);
        foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Der Orchestrierungs-Skill enthält einen Reparse-Point und wird aus Sicherheitsgründen nicht in das isolierte Home gespiegelt: " + entry);
        }
    }

    private static void CopyDirectoryWithoutReparsePoints(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Der Orchestrierungs-Skill enthält einen Reparse-Point und wird aus Sicherheitsgründen nicht in das isolierte Home gespiegelt: " + directory);
            CopyDirectoryWithoutReparsePoints(directory, Path.Combine(target, Path.GetFileName(directory)));
        }

        foreach (var file in Directory.EnumerateFiles(source))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Der Orchestrierungs-Skill enthält einen Reparse-Point und wird aus Sicherheitsgründen nicht in das isolierte Home gespiegelt: " + file);
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: false);
        }
    }
}
