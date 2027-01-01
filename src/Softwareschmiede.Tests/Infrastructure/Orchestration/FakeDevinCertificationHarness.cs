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
    /// <param name="mcpHandshake">Optionaler MCP-Handshake-Modus der CLI-Simulation
    /// (<c>legacy</c> [Default] / <c>discover-only</c> / <c>lazy</c>); <see langword="null"/>
    /// schreibt kein Feld und erhält damit das bisherige Legacy-Verhalten aller Bestandstests.
    /// Dieser Parameter ist der einzige zulässige Steuerweg: Ein bereits im Behavior-Dictionary
    /// gesetzter Schlüssel <c>mcpHandshake</c> ist eine verbotene Doppelsteuerung und führt zu
    /// einer eindeutigen Ausnahme statt stillschweigender Vorrangregeln.</param>
    /// <returns>Pfad zur nativen Fake-<c>devin.exe</c>.</returns>
    internal string CreateFakeDevinExecutable(IReadOnlyDictionary<string, object> behavior, string? mcpHandshake = null)
    {
        if (behavior.ContainsKey("mcpHandshake"))
        {
            throw new InvalidOperationException(
                "Der MCP-Handshake-Modus darf nicht im Behavior-Dictionary gesetzt werden; "
                + "einzig zulässiger Steuerweg ist der Parameter mcpHandshake von CreateFakeDevinExecutable.");
        }
        var executableDirectory = Path.Combine(Root, "fake-devin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(executableDirectory);
        foreach (var source in Directory.EnumerateFiles(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.*"))
        {
            File.Copy(source, Path.Combine(executableDirectory, Path.GetFileName(source)), overwrite: true);
        }
        var target = Path.Combine(executableDirectory, "devin.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe"), target, overwrite: true);
        var effectiveBehavior = behavior;
        if (mcpHandshake is not null)
        {
            var copy = new Dictionary<string, object>(behavior, StringComparer.Ordinal)
            {
                ["mcpHandshake"] = mcpHandshake,
            };
            effectiveBehavior = copy;
        }
        File.WriteAllText(
            Path.Combine(executableDirectory, "acp-testserver-behavior.json"),
            JsonSerializer.Serialize(effectiveBehavior));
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
        IReadOnlyList<string>? serverToolNamesOverride = null,
        Action<DevinOrchestrationCertifierObservationEvidence>? observationEvidenceObserver = null,
        IReadOnlyList<string>? toolListWireResponseToolNamesOverride = null)
    {
        return new DevinOrchestrationCertificationOptions
        {
            ExecutablePath = executable,
            SessionRoot = Path.Combine(Root, "probe-root-" + Guid.NewGuid().ToString("N")),
            CredentialProvider = new DevinCredentialProvider(hostEnvironment),
            InventoryScanner = new DevinUserToolingInventoryScanner(hostEnvironment),
            ServerToolNamesOverride = serverToolNamesOverride,
            ObservationEvidenceObserver = observationEvidenceObserver,
            ToolListWireResponseToolNamesOverride = toolListWireResponseToolNamesOverride,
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
