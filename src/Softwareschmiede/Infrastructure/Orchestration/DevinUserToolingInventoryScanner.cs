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

    /// <summary>Erzeugt den standardisierten geheimnisfreien Zertifizierungsprüfpunkt des Inventars.</summary>
    public OrchestrationCertificationCheck CreateCertificationCheck()
        => new("user-tooling-inventory", !HasNameCollision, CreateSecretFreeSummary());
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
        var roots = EnumerateConfigurationRoots(effectiveWorkingDirectory).ToArray();
        var actualFiles = roots
            .SelectMany(EnumerateMcpConfigFiles)
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var servers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var unreadable = 0;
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

        var collisions = servers
            .Where(IsCollision)
            .Select(x => "fremder MCP-Server belegt den internen Namensraum: " + OrchestrationSecretRedactor.Redact(x))
            .ToArray();
        return new DevinUserToolingInventory(
            actualFiles.Select(RedactPath).ToArray(),
            servers.Select(x => OrchestrationSecretRedactor.Redact(x)).ToArray(),
            CountRuleAndSkillFiles(roots),
            collisions.Length != 0,
            collisions,
            unreadable);
    }

    private IEnumerable<string> EnumerateConfigurationRoots(string? effectiveWorkingDirectory)
    {
        var roots = new List<string>();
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
                // Ein nicht auswertbarer optionaler Arbeitsverzeichniskontext darf die host-seitige
                // Inventarisierung nicht verhindern; Benutzerquellen bleiben weiterhin verbindlich.
            }
        }

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            yield return root;
    }

    private string? HomePath => _environment("USERPROFILE") ?? _environment("HOME");

    private static IEnumerable<string> EnumerateMcpConfigFiles(string root)
    {
        IEnumerable<string> files;
        try
        {
            files = Directory.Exists(root)
                ? Directory.EnumerateFiles(root, "mcp_config*.json", SearchOption.TopDirectoryOnly).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            files = [];
        }

        return files;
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

    private static int CountRuleAndSkillFiles(IEnumerable<string> configurationRoots)
    {
        var count = 0;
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
                    // Unleserliche optionale Benutzerbereiche werden nicht geheimnisvoll gelesen; sie sind
                    // kein Token-/Secretträger des Inventars und werden durch die Zertifizierungsprobe ergänzt.
                }
            }

            try
            {
                if (File.Exists(Path.Combine(configurationRoot, "AGENTS.md")))
                    count++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Wie bei den optionalen Regel-/Skill-Verzeichnissen ist eine unleserliche AGENTS-Datei
                // kein Secret im Inventar und wird nicht inhaltlich geöffnet.
            }
        }
        return count;
    }
}
