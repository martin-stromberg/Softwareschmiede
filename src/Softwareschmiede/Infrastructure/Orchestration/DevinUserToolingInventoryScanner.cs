using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Geheimnisfreies host-seitiges Inventar benutzerbezogener Devin-/MCP-Konfiguration.
/// Es enthält bewusst nur redigierte Dateipfade, Servernamen und aggregierte Regel-/Skill-Anzahlen — niemals
/// URLs, Header, Tokens oder Credential-Inhalte.</summary>
internal sealed record DevinUserToolingInventory(
    IReadOnlyList<string> InventoryFiles,
    IReadOnlyList<string> UserMcpServers,
    int RuleOrSkillFileCount,
    bool HasNameCollision,
    IReadOnlyList<string> CollisionDescriptions,
    int UnreadableInventoryFileCount = 0)
{
    /// <summary>Kompakte geheimnisfreie Darstellung für Zertifizierungsreports und Diagnose.</summary>
    public string CreateSecretFreeSummary()
    {
        var servers = UserMcpServers.Count == 0 ? "keine" : string.Join(",", UserMcpServers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        var collision = HasNameCollision ? "; Kollision: " + string.Join(" | ", CollisionDescriptions) : string.Empty;
        var unreadable = UnreadableInventoryFileCount == 0 ? string.Empty : "; nicht lesbare/parsebare Konfigurationsdateien=" + UnreadableInventoryFileCount;
        return OrchestrationSecretRedactor.Redact(
            $"inventarisierte Konfigurationsdateien={InventoryFiles.Count}; benutzerbezogene MCP-Server={servers}; Regel-/Skill-Dateien={RuleOrSkillFileCount}; Namenskollision={HasNameCollision}{collision}{unreadable}");
    }

    /// <summary>Geheimnisfreie, endanwenderverständliche deutsche Darstellung für die
    /// Projektdetail-Ansicht. Der kritische Kollisions-/Lesefehlerfall wird als deutlicher
    /// eigener Hinweis mit Handlungsempfehlung formuliert; geheime Inhalte bleiben ausgeschlossen.</summary>
    public string CreateUserFacingSummary()
    {
        var sentences = new List<string>
        {
            InventoryFiles.Count == 0
                ? "Es wurden keine eigenen Devin-Konfigurationsdateien gefunden."
                : $"Es wurden {InventoryFiles.Count} eigene Devin-Konfigurationsdateien erkannt.",
        };
        sentences.Add(UserMcpServers.Count == 0
            ? "Eigene MCP-Server sind nicht eingerichtet."
            : "Eigene MCP-Server: " + string.Join(", ", UserMcpServers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) + ".");
        if (RuleOrSkillFileCount > 0)
            sentences.Add($"Dazu gehören {RuleOrSkillFileCount} Regel- oder Skill-Dateien.");
        if (HasNameCollision)
        {
            sentences.Add("Achtung: Ein eigener MCP-Server verwendet einen Namen, den die Softwareschmiede für die Orchestrierung selbst benötigt. "
                + "Benennen Sie diesen Server in Ihrer Devin-Konfiguration um — solange der Konflikt besteht, kann die Orchestrierung mit Devin nicht aktiviert werden.");
        }
        else if (UnreadableInventoryFileCount == 0)
        {
            sentences.Add("Es wurden keine Konflikte erkannt.");
        }

        if (UnreadableInventoryFileCount > 0)
            sentences.Add($"{UnreadableInventoryFileCount} Konfigurationsdateien konnten nicht gelesen werden. Prüfen Sie diese Dateien auf Schreibfehler.");
        return OrchestrationSecretRedactor.Redact(string.Join(" ", sentences));
    }

    /// <summary>Erzeugt den standardisierten geheimnisfreien Zertifizierungsprüfpunkt des Inventars.</summary>
    public OrchestrationCertificationCheck CreateCertificationCheck()
        => new("user-tooling-inventory", !HasNameCollision && UnreadableInventoryFileCount == 0, CreateSecretFreeSummary());
}

/// <summary>Optionale Diagnoseschnittstelle eines Orchestrierungs-Backends mit geheimnisfreiem
/// benutzerbezogenem Devin-/MCP-Inventar des zuletzt geprüften Prozessstarts.</summary>
internal interface IOrchestrationUserToolingInventoryDiagnostics
{
    /// <summary>Geheimnisfreie Inventarübersicht oder <see langword="null"/>, wenn das Backend keine solche Inventarisierung besitzt.</summary>
    string? UserToolingInventorySummary { get; }
}

/// <summary>Deterministischer Scanner der benutzerbezogenen Devin-Konfiguration auf dem Host.
/// Die Umgebung ist injizierbar, damit Tests den Scan vollständig in temporären Roots ausführen.</summary>
internal sealed class DevinUserToolingInventoryScanner
{
    private readonly Func<string, string?> _environment;
    private readonly string _internalServerName;

    internal DevinUserToolingInventoryScanner(Func<string, string?>? environment = null, string internalServerName = DevinOrchestrationAgentBackend.McpServerName)
    {
        _environment = environment ?? Environment.GetEnvironmentVariable;
        _internalServerName = internalServerName;
    }

    /// <summary>Liest die effektiven Konfigurationsquellen. <paramref name="effectiveWorkingDirectory"/>
    /// kontextualisiert projekt-/arbeitsverzeichnisbasierte `.devin`-Ablagen einschließlich ihrer
    /// dokumentierten Vaterverzeichnis-Suche; benutzerbezogene Home-/APPDATA-Quellen werden immer geprüft.</summary>
    internal DevinUserToolingInventory Scan(string? effectiveWorkingDirectory = null)
    {
        var rootScan = EnumerateConfigurationRoots(effectiveWorkingDirectory);
        var roots = rootScan.Roots;
        var unreadable = rootScan.EnumerationFailures;
        var mcpFiles = new List<string>();
        foreach (var root in roots)
        {
            var enumeration = EnumerateMcpConfigFiles(root);
            if (enumeration.EnumerationFailed)
                unreadable++;
            mcpFiles.AddRange(enumeration.Files);
        }

        var actualFiles = mcpFiles
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var servers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in actualFiles)
        {
            var (success, names) = ReadServerNames(file);
            if (!success)
            {
                unreadable++;
                continue;
            }
            foreach (var server in names)
                servers.Add(server);
        }

        var ruleOrSkillCount = CountRuleAndSkillFiles(roots, out var ruleEnumerationFailures);
        unreadable += ruleEnumerationFailures;
        var collisions = servers
            .Where(IsCollision)
            .Select(x => "fremder MCP-Server belegt den internen Namensraum: " + OrchestrationSecretRedactor.Redact(x))
            .ToArray();
        return new DevinUserToolingInventory(
            actualFiles.Select(RedactPath).ToArray(),
            servers.Select(x => OrchestrationSecretRedactor.Redact(x)).ToArray(),
            ruleOrSkillCount,
            collisions.Length != 0,
            collisions,
            unreadable);
    }

    private (IReadOnlyList<string> Roots, int EnumerationFailures) EnumerateConfigurationRoots(string? effectiveWorkingDirectory)
    {
        var roots = new List<string>();
        var failures = 0;
        var appData = _environment("APPDATA");
        if (!string.IsNullOrWhiteSpace(appData))
            roots.Add(Path.Combine(appData, "devin"));

        var home = HomePath;
        if (!string.IsNullOrWhiteSpace(home))
        {
            roots.Add(Path.Combine(home, ".devin"));
            roots.Add(Path.Combine(home, ".config", "devin"));
        }

        var xdgConfig = _environment("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdgConfig))
            roots.Add(Path.Combine(xdgConfig, "devin"));

        if (!string.IsNullOrWhiteSpace(effectiveWorkingDirectory) && Path.IsPathFullyQualified(effectiveWorkingDirectory))
        {
            try
            {
                var current = new DirectoryInfo(Path.GetFullPath(effectiveWorkingDirectory));
                var homeBoundary = string.IsNullOrWhiteSpace(home) ? null : Path.GetFullPath(home).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                while (current is not null)
                {
                    var candidate = Path.Combine(current.FullName, ".devin");
                    if (Directory.Exists(candidate))
                        roots.Add(candidate);
                    if (homeBoundary is not null && string.Equals(current.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), homeBoundary, StringComparison.OrdinalIgnoreCase))
                        break;
                    current = current.Parent;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ein nicht enumerierbarer Konfigurationskontext ist keine leere Inventarmenge:
                // Er könnte gerade die Namenskollision enthalten und wird daher fail-closed gezählt.
                failures++;
            }
        }

        return (roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), failures);
    }

    private string? HomePath => _environment("USERPROFILE") ?? _environment("HOME");

    private static (IReadOnlyList<string> Files, bool EnumerationFailed) EnumerateMcpConfigFiles(string root)
    {
        try
        {
            var files = Directory.Exists(root)
                ? Directory.EnumerateFiles(root, "mcp_config*.json", SearchOption.TopDirectoryOnly).ToArray()
                : [];
            return (files, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ([], true);
        }
    }

    private static (bool Success, IReadOnlyList<string> Names) ReadServerNames(string path)
    {
        try
        {
            if (!File.Exists(path))
                return (false, []);
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("mcpServers", out var servers) || servers.ValueKind != JsonValueKind.Object)
                return (true, []);
            return (true, servers.EnumerateObject().Select(x => x.Name).ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return (false, []);
        }
    }

    private bool IsCollision(string serverName)
        => string.Equals(serverName, _internalServerName, StringComparison.OrdinalIgnoreCase)
            || serverName.StartsWith("mcp__" + _internalServerName + "__", StringComparison.OrdinalIgnoreCase);

    private string RedactPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var home = HomePath;
        if (!string.IsNullOrWhiteSpace(home))
        {
            var fullHome = Path.GetFullPath(home);
            var prefix = fullHome.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return "~" + Path.DirectorySeparatorChar + fullPath[prefix.Length..];
        }
        return fullPath;
    }

    private static int CountRuleAndSkillFiles(IEnumerable<string> configurationRoots, out int enumerationFailures)
    {
        var count = 0;
        enumerationFailures = 0;
        foreach (var configurationRoot in configurationRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var subdirectory in new[] { "rules", "skills" })
            {
                var root = Path.Combine(configurationRoot, subdirectory);
                try
                {
                    if (Directory.Exists(root))
                        count += Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Count();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    enumerationFailures++;
                }
            }

            try
            {
                if (File.Exists(Path.Combine(configurationRoot, "AGENTS.md")))
                    count++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                enumerationFailures++;
            }
        }
        return count;
    }
}
