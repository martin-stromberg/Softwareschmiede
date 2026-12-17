using System.Text.Json;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Hilfsbaukasten der Fake-Devin-Zertifizierungstests: kopiert den deterministischen
/// ACP-Testserver als native <c>devin.exe</c> in ein testeigenes Verzeichnis, schreibt die
/// Verhaltenssteuerdatei <c>acp-testserver-behavior.json</c> daneben und stellt die kontrollierte
/// Host-Credential-/Inventory-Umgebung für die injizierbaren Zertifizierungsoptionen bereit.</summary>
internal sealed class FakeDevinCertificationHarness : IDisposable
{
    internal FakeDevinCertificationHarness()
    {
        Root = Path.Combine(Path.GetTempPath(), "sws-devin-cert-fake-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    internal string Root { get; }

    internal string ApiKey { get; } = "fake-devin-cert-api-key-" + Guid.NewGuid().ToString("N");

    /// <summary>Kopiert die ACP-Testserver-Executable als <c>devin.exe</c> in ein eigenes Verzeichnis
    /// und schreibt die Verhaltenssteuerdatei mit den angegebenen Feldern daneben.</summary>
    /// <param name="behavior">Verhaltensfelder (werden als JSON-Objektattribute geschrieben).</param>
    /// <returns>Pfad zur nativen Fake-<c>devin.exe</c>.</returns>
    internal string CreateFakeDevinExecutable(IReadOnlyDictionary<string, object> behavior)
    {
        var executableDirectory = Path.Combine(Root, "fake-devin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(executableDirectory);
        foreach (var source in Directory.EnumerateFiles(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.*"))
        {
            File.Copy(source, Path.Combine(executableDirectory, Path.GetFileName(source)), overwrite: true);
        }
        var target = Path.Combine(executableDirectory, "devin.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe"), target, overwrite: true);
        File.WriteAllText(
            Path.Combine(executableDirectory, "acp-testserver-behavior.json"),
            JsonSerializer.Serialize(behavior));
        return target;
    }

    /// <summary>Erzeugt die kontrollierte Host-Umgebung mit realer Credential-Datei; optional mit
    /// benutzerbezogenem MCP-Serverbestand in der host-seitigen Devin-Konfiguration.</summary>
    /// <param name="userMcpServers">Benutzerbezogene MCP-Servernamen, die in der Host-mcp_config.json präsent sein sollen.</param>
    /// <returns>Umgebungsaccessor für CredentialProvider und InventoryScanner.</returns>
    internal Func<string, string?> CreateControlledHostEnvironment(params string[] userMcpServers)
    {
        var appData = CreateDirectory("host-appdata-" + Guid.NewGuid().ToString("N")[..8]);
        var home = CreateDirectory("host-home-" + Guid.NewGuid().ToString("N")[..8]);
        var devin = Path.Combine(appData, "devin");
        Directory.CreateDirectory(devin);
        File.WriteAllText(Path.Combine(devin, "credentials.toml"), "windsurf_api_key = \"" + ApiKey + "\"\n");
        if (userMcpServers.Length > 0)
        {
            var servers = userMcpServers.ToDictionary(
                name => name,
                name => (object)new { url = "http://" + name + ".invalid" });
            File.WriteAllText(
                Path.Combine(devin, "mcp_config.json"),
                JsonSerializer.Serialize(new { mcpServers = servers }));
        }
        return key => key switch
        {
            "APPDATA" => appData,
            "USERPROFILE" => home,
            "HOME" => home,
            _ => null,
        };
    }

    /// <summary>Erzeugt Zertifizierungsoptionen gegen die Fake-Executable mit injizierter
    /// Credential-/Inventory-Umgebung und frischem, noch nicht existierendem Probe-Root.</summary>
    internal DevinOrchestrationCertificationOptions CreateOptions(
        string executable,
        Func<string, string?> hostEnvironment,
        TimeSpan? promptTimeout = null,
        TimeSpan? totalBudget = null,
        TimeSpan? releaseTotalBudget = null,
        IReadOnlyList<string>? serverToolNamesOverride = null)
    {
        return new DevinOrchestrationCertificationOptions
        {
            ExecutablePath = executable,
            SessionRoot = Path.Combine(Root, "probe-root-" + Guid.NewGuid().ToString("N")),
            CredentialProvider = new DevinCredentialProvider(hostEnvironment),
            InventoryScanner = new DevinUserToolingInventoryScanner(hostEnvironment),
            ServerToolNamesOverride = serverToolNamesOverride,
            PromptTimeout = promptTimeout ?? TimeSpan.FromSeconds(90),
            TotalBudget = totalBudget ?? TimeSpan.FromSeconds(180),
            ReleaseTotalBudget = releaseTotalBudget ?? TimeSpan.FromMinutes(10),
        };
    }

    internal string CreateDirectory(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
