using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Geheimnisfreies host-seitiges Inventar benutzerbezogener Devin-/MCP-Konfiguration.
/// Es enthält bewusst nur Dateipfade, Servernamen und aggregierte Regel-/Skill-Anzahlen — niemals
/// URLs, Header, Tokens oder Credential-Inhalte.</summary>
internal sealed record DevinUserToolingInventory(
    IReadOnlyList<string> InventoryFiles,
    IReadOnlyList<string> UserMcpServers,
    int RuleOrSkillFileCount,
    bool HasNameCollision,
    IReadOnlyList<string> CollisionDescriptions)
{
    /// <summary>Kompakte geheimnisfreie Darstellung für Zertifizierungsreports und Diagnose.</summary>
    public string CreateSecretFreeSummary()
    {
        var servers = UserMcpServers.Count == 0 ? "keine" : string.Join(",", UserMcpServers.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        var collision = HasNameCollision ? "; Kollision: " + string.Join(" | ", CollisionDescriptions) : string.Empty;
        return $"inventarisierte Konfigurationsdateien={InventoryFiles.Count}; benutzerbezogene MCP-Server={servers}; Regel-/Skill-Dateien={RuleOrSkillFileCount}; Namenskollision={HasNameCollision}{collision}";
    }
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

    internal DevinUserToolingInventory Scan()
    {
        var files = EnumerateMcpConfigFiles().Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        var servers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            foreach (var server in ReadServerNames(file))
                servers.Add(server);
        }

        var collisions = servers
            .Where(IsCollision)
            .Select(x => "fremder MCP-Server belegt den internen Namensraum: " + x)
            .ToArray();
        return new DevinUserToolingInventory(
            files,
            servers.ToArray(),
            CountRuleAndSkillFiles(),
            collisions.Length != 0,
            collisions);
    }

    private IEnumerable<string> EnumerateMcpConfigFiles()
    {
        var appData = _environment("APPDATA");
        if (!string.IsNullOrWhiteSpace(appData))
        {
            yield return Path.Combine(appData, "devin", "mcp_config.json");
        }

        var home = _environment("USERPROFILE") ?? _environment("HOME");
        if (string.IsNullOrWhiteSpace(home))
            yield break;
        var devinHome = Path.Combine(home, ".devin");
        yield return Path.Combine(devinHome, "mcp_config.json");
        IEnumerable<string> additional;
        try
        {
            additional = Directory.Exists(devinHome)
                ? Directory.EnumerateFiles(devinHome, "mcp_config*.json", SearchOption.TopDirectoryOnly).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            additional = [];
        }

        foreach (var file in additional)
            yield return file;
    }

    private static IReadOnlyList<string> ReadServerNames(string path)
    {
        try
        {
            if (!File.Exists(path))
                return [];
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("mcpServers", out var servers) || servers.ValueKind != JsonValueKind.Object)
                return [];
            return servers.EnumerateObject().Select(x => x.Name).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private bool IsCollision(string serverName)
        => string.Equals(serverName, _internalServerName, StringComparison.OrdinalIgnoreCase)
            || serverName.StartsWith("mcp__" + _internalServerName + "__", StringComparison.OrdinalIgnoreCase);

    private int CountRuleAndSkillFiles()
    {
        var roots = new List<string>();
        var appData = _environment("APPDATA");
        if (!string.IsNullOrWhiteSpace(appData))
        {
            roots.Add(Path.Combine(appData, "devin", "rules"));
            roots.Add(Path.Combine(appData, "devin", "skills"));
        }

        var home = _environment("USERPROFILE") ?? _environment("HOME");
        if (!string.IsNullOrWhiteSpace(home))
        {
            roots.Add(Path.Combine(home, ".devin", "rules"));
            roots.Add(Path.Combine(home, ".devin", "skills"));
        }

        var count = 0;
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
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
        return count;
    }
}
