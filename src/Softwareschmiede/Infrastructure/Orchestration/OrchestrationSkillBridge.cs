using System.Security.Cryptography;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Spiegelt den einzigen deklarierten Orchestrierungs-Skill des Anwenders als
/// reproduzierbaren Datei-Snapshot in ein isoliertes Orchestrierer-Home. Die Anwendung erzeugt
/// oder verändert den Skill niemals; sie kopiert ausschließlich den bereits vom Anwender unter
/// der dokumentierten kanonischen Ablage bereitgestellten Ordner. Symlinks/Junctions werden
/// bewusst abgelehnt — auf jeder Pfadkomponente der kanonischen Ablage (auch den Vätern
/// <c>.agents</c>/<c>skills</c>), nicht nur am Blatt: Sie wären unter Windows privilegierungs-
/// und reparse-abhängig und könnten die kontrollierte Home-Isolation durch Ziele außerhalb des
/// Snapshots unterlaufen. Der Snapshot ist budgetiert und kohärenzgeprüft; der Austausch erfolgt
/// als Mehrphasenfolge mit Backup-Rename, damit ein Kopiermangel oder Abbruch weder einen
/// Mischbestand noch einen verlorenen Altbestand hinterlässt.</summary>
internal static class OrchestrationSkillBridge
{
    internal const string CanonicalSkillName = "softwareschmiede-scm-events";
    internal const string SkillFileName = "SKILL.md";

    /// <summary>App-verwalteter Provenienzmarker im Zielspiegel. Nur Spiegel mit diesem Marker
    /// werden beim Austausch oder bei fehlender Quelle rekursiv entfernt; ein Bestand ohne
    /// Marker gilt als fremd/unklar und wird fail-closed als Konflikt abgelehnt statt gelöscht.</summary>
    internal const string MirrorMarkerFileName = ".softwareschmiede-skill-mirror";

    // Budgets des Snapshots (fail-closed, verständlich abgelehnt): Ein Skill ist ein kompaktes
    // Anweisungspaket — SKILL.md plus kleine unterstützende Dateien. Die Grenzen liegen weit
    // oberhalb jedes plausiblen fachlichen Bestands, verhindern aber, dass ein versehentlich
    // riesiger oder fehlstrukturierter Benutzerbaum Plattenplatz im Sessionroot verbraucht und
    // jeden Backendstart blockiert:
    // - 1 MiB Gesamtgröße: weit über jedem denkbaren Anweisungskorpus (selbst 100 vollseitige
    //   Markdown-Dokumente bleiben typischerweise darunter).
    // - 50 Dateien: großzügig für einen kuratierten Skill, eng genug gegen versehentlich
    //   eingeschleuste Arbeits-/Build-Verzeichnisse.
    // - 8 Verzeichnisebenen: Skills sind flach strukturiert; tiefere Bäume sind mit hoher
    //   Wahrscheinlichkeit keine Skill-Inhalte.
    internal const int MaximumFileCount = 50;
    internal const long MaximumTotalBytes = 1024 * 1024;
    internal const int MaximumDepth = 8;

    internal static string GetCanonicalSourceDirectory()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".agents",
            "skills",
            CanonicalSkillName);

    /// <summary>Erneuert den Zielspiegel des kanonischen Skills. Fehlt die Quelle oder ihre
    /// <c>SKILL.md</c>, wird ein früherer Zielspiegel entfernt, damit kein veralteter
    /// Schattenbestand weiter sichtbar bleibt. Der Austausch erfolgt als kontrollierte
    /// Mehrphasenfolge: vollständiger Aufbau und Kohärenzprüfung in einem temporären
    /// Geschwisterverzeichnis, Backup-Rename des Altbestands, Move des neuen Spiegels,
    /// Backup-Cleanup — bei jedem Fehler vor dem Move bleibt der Altbestand unverändert, bei
    /// einem Fehler im Move wird das Backup zurückgerollt. Kopiermängel, Budgetverletzungen,
    /// Reparse-Punkte und inkohärente (während des Kopiervorgangs veränderte) Quellen werden
    /// als Fehler sichtbar und lassen den Altbestand bestehen.</summary>
    internal static void RefreshSkillMirror(string targetSkillDirectory, string? sourceSkillDirectoryOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetSkillDirectory);
        var source = Path.GetFullPath(sourceSkillDirectoryOverride ?? GetCanonicalSourceDirectory());
        var target = Path.GetFullPath(targetSkillDirectory);
        ValidateTargetShape(target);
        var sourceSkillFile = Path.Combine(source, SkillFileName);
        if (!File.Exists(sourceSkillFile))
        {
            RemoveManagedMirrorIfPresent(target);
            return;
        }

        EnsureNoReparsePointsIncludingAncestors(source);
        var parent = Path.GetDirectoryName(target)
            ?? throw new InvalidOperationException("Das Ziel der Orchestrierer-Skill-Brücke besitzt kein übergeordnetes Verzeichnis.");
        OrchestrationLayoutSecurity.CreatePrivateDirectory(parent);
        var temporary = Path.Combine(parent, Path.GetFileName(target) + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectoryCoherently(source, temporary);
            File.WriteAllText(Path.Combine(temporary, MirrorMarkerFileName), "softwareschmiede-skill-mirror\n", System.Text.Encoding.UTF8);
            ExchangeTargetWithBackupRollback(target, temporary);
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

    /// <summary>Validiert die erwartete Zielstruktur fail-closed: Das Blatt muss der kanonische
    /// Skillname und das unmittelbare Elternverzeichnis <c>skills</c> sein. Damit kann ein
    /// späterer falscher interner Aufruf die rekursive Austausch-/Löschprimitive nicht auf
    /// unbeabsichtigte Pfade richten.</summary>
    private static void ValidateTargetShape(string target)
    {
        var leaf = Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var parentName = Path.GetFileName(Path.GetDirectoryName(target)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? string.Empty);
        if (!string.Equals(leaf, CanonicalSkillName, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(parentName, "skills", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Das Ziel der Orchestrierer-Skill-Brücke entspricht nicht der verwalteten Struktur 'skills/" + CanonicalSkillName + "' und wird fail-closed abgelehnt: " + target);
        }
    }

    /// <summary>Entfernt einen bestehenden Zielspiegel, sofern er eindeutig app-verwaltet ist
    /// (Provenienzmarker vorhanden, kein Reparse-Point). Fremde oder unklare Bestände werden
    /// niemals rekursiv gelöscht, sondern als Konflikt sichtbar abgelehnt.</summary>
    private static void RemoveManagedMirrorIfPresent(string target)
    {
        if (!Directory.Exists(target) && !File.Exists(target))
            return;
        EnsureRemovableManagedMirror(target);
        Directory.Delete(target, recursive: true);
    }

    private static void EnsureRemovableManagedMirror(string target)
    {
        if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException(
                "Der Zielspiegel der Orchestrierer-Skill-Brücke ist ein Reparse-Point; der unklare Zustand wird fail-closed nicht gelöscht: " + target);
        }

        if (!File.Exists(Path.Combine(target, MirrorMarkerFileName)))
        {
            throw new InvalidOperationException(
                "Der Zielspiegel der Orchestrierer-Skill-Brücke trägt keinen verwalteten Provenienzmarker; der fremde oder unklare Bestand wird fail-closed nicht gelöscht: " + target);
        }
    }

    /// <summary>Tauscht den Zielspiegel als Mehrphasenfolge mit Backup-Rename aus: Zuerst wird
    /// ein etwaiger Altbestand in einen eindeutigen Backup-Namen umbenannt (nie verloren), dann
    /// der vollständig aufgebaute neue Spiegel an das Ziel bewegt, zuletzt das Backup entfernt.
    /// Scheitert der Move, wird das Backup an das Ziel zurückgerollt. Vollständig atomar ist ein
    /// Verzeichnistausch unter Windows nicht erreichbar; diese Folge garantiert, dass nach
    /// jedem Fehler entweder der alte oder der neue vollständige Bestand am Ziel liegt und der
    /// jeweils andere als benanntes Geschwisterverzeichnis nachvollziehbar erhalten bleibt.</summary>
    private static void ExchangeTargetWithBackupRollback(string target, string temporary)
    {
        var parent = Path.GetDirectoryName(target)!;
        string? backup = null;
        if (Directory.Exists(target))
        {
            EnsureRemovableManagedMirror(target);
            backup = Path.Combine(parent, Path.GetFileName(target) + ".backup-" + Guid.NewGuid().ToString("N"));
            Directory.Move(target, backup);
        }

        try
        {
            Directory.Move(temporary, target);
        }
        catch
        {
            if (backup is not null && Directory.Exists(backup) && !Directory.Exists(target))
            {
                try
                {
                    Directory.Move(backup, target);
                }
                catch (IOException)
                {
                    // Der ursprüngliche Move-Fehler ist führend; das Backup verbleibt benannt
                    // als Geschwisterverzeichnis statt verloren zu gehen.
                }
                catch (UnauthorizedAccessException)
                {
                    // Wie oben.
                }
            }

            throw;
        }

        if (backup is not null && Directory.Exists(backup))
        {
            try
            {
                Directory.Delete(backup, recursive: true);
            }
            catch (IOException)
            {
                // Das Backup-Cleanup ist unkritisch: Der neue Spiegel liegt bereits am Ziel;
                // der verbleibende Backup-Bestand ist eindeutig benannt und stört den Betrieb nicht.
            }
            catch (UnauthorizedAccessException)
            {
                // Wie oben.
            }
        }
    }

    /// <summary>Prüft den gesamten kanonischen Quellpfad samt aller Vaterkomponenten auf
    /// Reparse-Points: Auch <c>.agents</c> oder <c>skills</c> selbst dürfen keine Junctions oder
    /// Symlinks sein — sonst läge der kopierte Baum faktisch außerhalb der dokumentierten
    /// kanonischen Ablage. Anschließend werden Blatt und alle enthaltenen Einträge geprüft.</summary>
    private static void EnsureNoReparsePointsIncludingAncestors(string root)
    {
        for (var current = root; !string.IsNullOrWhiteSpace(current); current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException(
                    "Eine Pfadkomponente der kanonischen Skill-Ablage ist ein Reparse-Point und wird aus Sicherheitsgründen nicht in das isolierte Home gespiegelt: " + current);
            }

            var parent = Path.GetDirectoryName(current);
            if (string.Equals(parent, current, StringComparison.Ordinal))
                break;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Der Orchestrierungs-Skill enthält einen Reparse-Point und wird aus Sicherheitsgründen nicht in das isolierte Home gespiegelt: " + entry);
        }
    }

    /// <summary>Kopiert die Quelle budgetiert und kohärenzgeprüft: Zuerst wird der Quellbestand
    /// als Manifest (relative Pfade, Größen, Hashes) erhoben und gegen die Budgets geprüft, dann
    /// exakt dieser Bestand kopiert und schließlich die Quelle erneut erhoben. Weicht die
    /// Nachprüfung ab, wurde die Quelle während des Kopiervorgangs verändert — der Versuch wird
    /// einmal wiederholt und danach als inkohärent abgelehnt, damit niemals eine nie so
    /// existierende Mischversion als reproduzierbarer Snapshot gilt. Ein absoluter Schutz gegen
    /// aktive Manipulation während des Kopiervorgangs (TOCTOU) ist auf diesem Weg nicht
    /// erreichbar; die Doppelerhebung macht zumindest jede nicht-konstante Quelle erkennbar
    /// statt stillschweigend einen Mischbestand zu spiegeln.</summary>
    private static void CopyDirectoryCoherently(string source, string target)
    {
        const int maxAttempts = 2;
        for (var attempt = 1; ; attempt++)
        {
            var before = CaptureManifest(source);
            EnforceBudgets(before);
            CopyManifestEntries(source, before, target);
            var after = CaptureManifest(source);
            if (ManifestEquals(before, after))
                return;

            try
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
            }
            catch (IOException)
            {
                // Der Inkohärenzfehler ist führend.
            }
            catch (UnauthorizedAccessException)
            {
                // Wie oben.
            }

            if (attempt >= maxAttempts)
            {
                throw new InvalidOperationException(
                    "Der Orchestrierungs-Skill wurde während des Kopiervorgangs verändert; es kann kein kohärenter reproduzierbarer Snapshot erzeugt werden. Der Vorgang wird fail-closed abgelehnt — bitte die Bearbeitung der Skill-Quelle abschließen und erneut versuchen: " + source);
            }
        }
    }

    private sealed class ManifestEntry
    {
        public required string RelativePath { get; init; }
        public required bool IsDirectory { get; init; }
        public long Length { get; init; }
        public string? Sha256 { get; init; }
    }

    private static List<ManifestEntry> CaptureManifest(string root)
    {
        var entries = new List<ManifestEntry>();
        foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Der Orchestrierungs-Skill enthält einen Reparse-Point und wird aus Sicherheitsgründen nicht in das isolierte Home gespiegelt: " + entry);
            var relative = Path.GetRelativePath(root, entry);
            if (Directory.Exists(entry))
            {
                entries.Add(new ManifestEntry { RelativePath = relative, IsDirectory = true });
                continue;
            }

            string hash;
            long length;
            using (var stream = new FileStream(entry, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                length = stream.Length;
                hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            }

            entries.Add(new ManifestEntry { RelativePath = relative, IsDirectory = false, Length = length, Sha256 = hash });
        }

        return entries;
    }

    private static void EnforceBudgets(List<ManifestEntry> entries)
    {
        var fileCount = entries.Count(x => !x.IsDirectory);
        var totalBytes = entries.Where(x => !x.IsDirectory).Sum(x => x.Length);
        var maxDepth = entries.Count == 0
            ? 0
            : entries.Max(x => x.RelativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length);
        if (fileCount > MaximumFileCount)
        {
            throw new InvalidOperationException(
                $"Der Orchestrierungs-Skill enthält {fileCount} Dateien und überschreitet das verbindliche Budget von {MaximumFileCount} Dateien; der Snapshot wird fail-closed abgelehnt.");
        }

        if (totalBytes > MaximumTotalBytes)
        {
            throw new InvalidOperationException(
                $"Der Orchestrierungs-Skill ist {totalBytes} Bytes groß und überschreitet das verbindliche Budget von {MaximumTotalBytes} Bytes; der Snapshot wird fail-closed abgelehnt.");
        }

        if (maxDepth > MaximumDepth)
        {
            throw new InvalidOperationException(
                $"Der Orchestrierungs-Skill verschachtelt bis in {maxDepth} Ebenen und überschreitet das verbindliche Budget von {MaximumDepth} Ebenen; der Snapshot wird fail-closed abgelehnt.");
        }
    }

    private static void CopyManifestEntries(string source, List<ManifestEntry> entries, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var entry in entries)
        {
            var destination = Path.Combine(target, entry.RelativePath);
            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            var directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
            File.Copy(Path.Combine(source, entry.RelativePath), destination, overwrite: false);
        }
    }

    private static bool ManifestEquals(List<ManifestEntry> left, List<ManifestEntry> right)
    {
        if (left.Count != right.Count)
            return false;
        for (var index = 0; index < left.Count; index++)
        {
            var a = left[index];
            var b = right[index];
            if (!string.Equals(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase)
                || a.IsDirectory != b.IsDirectory
                || a.Length != b.Length
                || !string.Equals(a.Sha256, b.Sha256, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
