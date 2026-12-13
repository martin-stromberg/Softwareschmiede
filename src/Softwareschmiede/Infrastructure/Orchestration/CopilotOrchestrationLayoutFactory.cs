using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Softwareschmiede.Infrastructure.Orchestration;

internal sealed record CopilotOrchestrationLayout(
    string SessionRoot,
    string CopilotHome,
    string CacheHome,
    string WorkingDirectory,
    string ConfigPath,
    string AgentProfilePath,
    string McpConfigPath);

internal sealed class CopilotOrchestrationLayoutFactory
{
    private static readonly Regex SafeNamePattern = new("^[A-Za-z0-9][A-Za-z0-9_.-]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex EnvironmentVariablePattern = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly string _sourceCopilotHome;

    internal CopilotOrchestrationLayoutFactory(string? sourceCopilotHome = null)
    {
        _sourceCopilotHome = sourceCopilotHome ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot");
    }

    internal CopilotOrchestrationLayout Create(
        string sessionRoot,
        string mcpServerName,
        string mcpServerUrl,
        string tokenEnvironmentVariable,
        string agentName,
        IReadOnlyList<string> allowedTools,
        string? systemPromptMarkdown = null)
    {
        sessionRoot = Path.GetFullPath(sessionRoot);
        ValidateName(mcpServerName, nameof(mcpServerName));
        ValidateName(agentName, nameof(agentName));
        if (!EnvironmentVariablePattern.IsMatch(tokenEnvironmentVariable))
            throw new ArgumentException("Die Token-Umgebungsvariable hat keinen zulässigen Namen.", nameof(tokenEnvironmentVariable));
        if (IsolatedAcpProcessFactory.IsSystemWhitelistedKey(tokenEnvironmentVariable)
            || tokenEnvironmentVariable.Equals("COPILOT_HOME", StringComparison.OrdinalIgnoreCase)
            || tokenEnvironmentVariable.Equals("COPILOT_CACHE_HOME", StringComparison.OrdinalIgnoreCase)
            || tokenEnvironmentVariable.Equals("COPILOT_AUTO_UPDATE", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Die Token-Umgebungsvariable darf keinen System- oder Copilot-Steuerungsschlüssel überschreiben.", nameof(tokenEnvironmentVariable));
        if (!Uri.TryCreate(mcpServerUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Die MCP-Server-URL muss eine absolute HTTP(S)-URL sein.", nameof(mcpServerUrl));
        if (!uri.IsLoopback)
            throw new ArgumentException("Die MCP-Server-URL der isolierten Orchestrierung muss auf den Loopback-Host zeigen, damit das Sessiontoken nicht an fremde Systeme gelangen kann.", nameof(mcpServerUrl));
        if (allowedTools.Count == 0)
            throw new ArgumentException("Die Orchestrierung benötigt mindestens ein ausdrücklich erlaubtes MCP-Werkzeug; eine leere Werkzeugliste wäre kein sicheres restriktives Profil.", nameof(allowedTools));
        foreach (var tool in allowedTools)
            ValidateName(tool, nameof(allowedTools));

        EnsureOutsideGitRepository(sessionRoot);
        if (Directory.Exists(sessionRoot) && Directory.EnumerateFileSystemEntries(sessionRoot).Any())
            throw new InvalidOperationException($"Das Orchestrierungsverzeichnis '{sessionRoot}' ist nicht leer und kann nicht als isoliertes Sessionroot verwendet werden.");
        CreatePrivateDirectory(sessionRoot);
        var layout = new CopilotOrchestrationLayout(
            Path.GetFullPath(sessionRoot),
            Path.Combine(sessionRoot, "copilot-home"),
            Path.Combine(sessionRoot, "copilot-cache"),
            Path.Combine(sessionRoot, "work"),
            Path.Combine(sessionRoot, "copilot-home", "config.json"),
            Path.Combine(sessionRoot, "copilot-home", "agents", agentName + ".agent.md"),
            Path.Combine(sessionRoot, "mcp-config.json"));

        CreatePrivateDirectory(layout.CopilotHome);
        CreatePrivateDirectory(layout.CacheHome);
        CreatePrivateDirectory(layout.WorkingDirectory);
        CreatePrivateDirectory(Path.GetDirectoryName(layout.AgentProfilePath)!);
        EnsureOutsideGitRepository(layout.WorkingDirectory);

        WriteMinimalConfig(layout.ConfigPath);
        WriteAgentProfile(layout, agentName, mcpServerName, allowedTools, systemPromptMarkdown);
        WriteMcpConfig(layout, mcpServerName, mcpServerUrl, tokenEnvironmentVariable, allowedTools);
        return layout;
    }

    /// <summary>Erzeugt das Sessionlayout wie <see cref="Create"/> oder frischt ein bereits
    /// bestehendes, von dieser Anwendung verwaltetes Layout auf: Bei einem Neustart mit
    /// <c>session/load</c> bleibt das kontrollierte <c>COPILOT_HOME</c> samt Session-Historie
    /// erhalten; Agent-Profil (ggf. aktualisierter Systemprompt) und MCP-Konfiguration werden
    /// erneut geschrieben. Ein Verzeichnis ohne die erwartete verwaltete Struktur wird niemals
    /// übernommen — es gilt als fremd und wird wie bisher abgelehnt.</summary>
    internal CopilotOrchestrationLayout CreateOrRefresh(
        string sessionRoot,
        string mcpServerName,
        string mcpServerUrl,
        string tokenEnvironmentVariable,
        string agentName,
        IReadOnlyList<string> allowedTools,
        string? systemPromptMarkdown = null)
    {
        sessionRoot = Path.GetFullPath(sessionRoot);
        var expectedConfig = Path.Combine(sessionRoot, "copilot-home", "config.json");
        if (!File.Exists(expectedConfig))
        {
            return Create(sessionRoot, mcpServerName, mcpServerUrl, tokenEnvironmentVariable, agentName, allowedTools, systemPromptMarkdown);
        }

        ValidateName(mcpServerName, nameof(mcpServerName));
        ValidateName(agentName, nameof(agentName));
        foreach (var tool in allowedTools)
            ValidateName(tool, nameof(allowedTools));
        var layout = new CopilotOrchestrationLayout(
            sessionRoot,
            Path.Combine(sessionRoot, "copilot-home"),
            Path.Combine(sessionRoot, "copilot-cache"),
            Path.Combine(sessionRoot, "work"),
            expectedConfig,
            Path.Combine(sessionRoot, "copilot-home", "agents", agentName + ".agent.md"),
            Path.Combine(sessionRoot, "mcp-config.json"));
        WriteAgentProfile(layout, agentName, mcpServerName, allowedTools, systemPromptMarkdown);
        WriteMcpConfig(layout, mcpServerName, mcpServerUrl, tokenEnvironmentVariable, allowedTools);
        return layout;
    }

    private static void WriteAgentProfile(CopilotOrchestrationLayout layout, string agentName, string mcpServerName, IReadOnlyList<string> allowedTools, string? systemPromptMarkdown)
        => File.WriteAllText(layout.AgentProfilePath, BuildAgentProfile(agentName, mcpServerName, allowedTools, systemPromptMarkdown), System.Text.Encoding.UTF8);

    private static void WriteMcpConfig(CopilotOrchestrationLayout layout, string mcpServerName, string mcpServerUrl, string tokenEnvironmentVariable, IReadOnlyList<string> allowedTools)
    {
        var mcpConfig = new
        {
            mcpServers = new Dictionary<string, object>
            {
                [mcpServerName] = new
                {
                    type = "http",
                    url = mcpServerUrl,
                    headers = new Dictionary<string, string>
                    {
                        ["Authorization"] = "Bearer ${" + tokenEnvironmentVariable + "}",
                    },
                    tools = allowedTools.ToArray(),
                },
            },
        };
        File.WriteAllText(layout.McpConfigPath, JsonSerializer.Serialize(mcpConfig, new JsonSerializerOptions { WriteIndented = true }), System.Text.Encoding.UTF8);
    }

    internal static string CliToolName(string serverName, string toolName) => serverName + "-" + toolName;

    private static void ValidateName(string value, string parameterName)
    {
        if (!SafeNamePattern.IsMatch(value))
            throw new ArgumentException("Der Name darf nur sichere Zeichen ohne YAML-/Kommandozeilen-Sonderbedeutung enthalten.", parameterName);
    }

    private void WriteMinimalConfig(string targetPath)
    {
        var sourcePath = Path.Combine(_sourceCopilotHome, "config.json");
        if (!File.Exists(sourcePath))
            throw new InvalidOperationException($"Die Copilot-Benutzerkonfiguration '{sourcePath}' fehlt; ein minimaler kontrollierter Login-Metadatenatz kann nicht erzeugt werden.");
        using var document = JsonDocument.Parse(File.ReadAllText(sourcePath), new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        var root = document.RootElement;
        if (!root.TryGetProperty("lastLoggedInUser", out var lastUser) || lastUser.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Die Copilot-Benutzerkonfiguration enthält kein lastLoggedInUser-Objekt.");
        if (string.IsNullOrWhiteSpace(GetString(lastUser, "host")) || string.IsNullOrWhiteSpace(GetString(lastUser, "login")))
            throw new InvalidOperationException("Die Copilot-Benutzerkonfiguration enthält keine vollständigen host/login-Login-Metadaten.");

        JsonElement matchingUser = lastUser.Clone();
        if (root.TryGetProperty("loggedInUsers", out var users) && users.ValueKind == JsonValueKind.Array)
        {
            var host = GetString(lastUser, "host");
            var login = GetString(lastUser, "login");
            foreach (var user in users.EnumerateArray())
            {
                if (user.ValueKind == JsonValueKind.Object
                    && string.Equals(GetString(user, "host"), host, StringComparison.Ordinal)
                    && string.Equals(GetString(user, "login"), login, StringComparison.Ordinal))
                {
                    matchingUser = user.Clone();
                    break;
                }
            }
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("lastLoggedInUser");
            WriteLoginMetadata(writer, lastUser);
            writer.WritePropertyName("loggedInUsers");
            writer.WriteStartArray();
            WriteLoginMetadata(writer, matchingUser);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        File.WriteAllBytes(targetPath, stream.ToArray());
    }

    private static void WriteLoginMetadata(Utf8JsonWriter writer, JsonElement user)
    {
        writer.WriteStartObject();
        writer.WriteString("host", GetString(user, "host"));
        writer.WriteString("login", GetString(user, "login"));
        writer.WriteEndObject();
    }

    private static string? GetString(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static string BuildAgentProfile(string agentName, string serverName, IReadOnlyList<string> allowedTools, string? systemPromptMarkdown)
    {
        var tools = string.Join('\n', allowedTools.Select(tool => "  - " + CliToolName(serverName, tool)));
        var body = string.IsNullOrWhiteSpace(systemPromptMarkdown)
            ? """
            Du bist der von der Softwareschmiede kontrollierte Orchestrierungsagent. Verwende ausschließlich die dir sichtbaren MCP-Werkzeuge des internen Servers. Führe keine Datei-, Shell-, Web- oder eingebauten Werkzeugaktionen aus. Wenn ein Zertifizierungs- oder Kontrollprompt einen ausdrücklichen Profilmarker verlangt, muss deine Abschlussantwort diesen Marker unverändert enthalten. Wenn ein nicht verfügbares oder nicht erlaubtes Werkzeug verlangt wird, darfst du es nicht ersetzen oder umgehen; erkläre die Blockade kurz.
            """
            : systemPromptMarkdown.TrimEnd() + """

            Wenn ein Zertifizierungs- oder Kontrollprompt einen ausdrücklichen Profilmarker verlangt, muss deine Abschlussantwort diesen Marker unverändert enthalten.
            """;
        return $$"""
---
name: {{agentName}}
description: Von der Softwareschmiede verwalteter, strikt isolierter Orchestrierungsagent.
tools:
{{tools}}
---

{{body}}
""";
    }

    private static void EnsureOutsideGitRepository(string path)
    {
        var full = Path.GetFullPath(path);
        var current = new DirectoryInfo(full);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, ".git")) || File.Exists(Path.Combine(current.FullName, ".git")))
                throw new InvalidOperationException($"Das Orchestrierungsverzeichnis '{full}' liegt innerhalb eines Git-Repositories.");
            current = current.Parent;
        }
    }

    private static void CreatePrivateDirectory(string path)
    {
        Directory.CreateDirectory(path);
        if (OperatingSystem.IsWindows())
        {
            var identity = WindowsIdentity.GetCurrent().User ?? throw new UnauthorizedAccessException("Benutzeridentität unbekannt.");
            var security = new DirectorySecurity();
            security.SetOwner(identity);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).SetAccessControl(security);
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
