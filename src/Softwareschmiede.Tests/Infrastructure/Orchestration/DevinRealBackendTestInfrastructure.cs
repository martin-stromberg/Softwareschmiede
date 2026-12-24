using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Gemeinsame Infrastruktur der Integrationsnachweise mit dem produktiven Devin-Backend:
/// Kopie des ACP-Testservers als fake-devin.exe, kontrollierte Credential-Umgebung, token-erfassender
/// Loopback-MCP-Wrapper, eine auswahlunabhängige Real-Backend-Factory für den Session-Harness sowie
/// der prozesspfadscharfe Nachweis, dass keine Devin-Restprozesse überleben.</summary>
internal static class DevinRealBackendTestInfrastructure
{
    internal const string ApiKey = "devin-backend-integration-api-key-9f27";

    /// <summary>Kopiert den ACP-Testserver samt Laufzeitdateien als devin.exe in das Zielverzeichnis.</summary>
    internal static string CopyAcpTestServerAsDevinExecutable(string targetDirectory)
    {
        foreach (var source in Directory.EnumerateFiles(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.*"))
        {
            File.Copy(source, Path.Combine(targetDirectory, Path.GetFileName(source)), overwrite: true);
        }
        var target = Path.Combine(targetDirectory, "devin.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe"), target, overwrite: true);
        return target;
    }

    /// <summary>Erzeugt die kontrollierte Credential-Umgebung: Das Devin-Api-Key-Secret liegt
    /// ausschließlich in der host-benutzerbezogenen credentials.toml des temporären APPDATA.</summary>
    internal static Func<string, string?> CreateControlledDevinCredential(DevinTestDirectories directories, string apiKey)
    {
        var appData = directories.CreateDirectory("host-appdata");
        var home = directories.CreateDirectory("host-home");
        var devin = Path.Combine(appData, "devin");
        Directory.CreateDirectory(devin);
        File.WriteAllText(Path.Combine(devin, "credentials.toml"), "windsurf_api_key = \"" + apiKey + "\"\n");
        return key => key switch
        {
            "APPDATA" => appData,
            "USERPROFILE" => home,
            "HOME" => home,
            _ => null,
        };
    }

    /// <summary>Erzeugt das produktive Backend gegen den deterministischen Testserver.</summary>
    internal static DevinOrchestrationAgentBackend CreateBackend(
        IOrchestrationMcpServer mcpServer,
        string executable,
        Func<string, string?> controlledEnvironment,
        string requestLog,
        IReadOnlyDictionary<string, string>? environmentOverrides = null)
    {
        var additionalEnvironment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ACP_TEST_SCENARIO"] = "auth-required",
            ["ACP_TEST_EXPECTED_API_KEY"] = ApiKey,
            ["ACP_TEST_AUTH_METHOD_ID"] = "devin-browser",
            ["ACP_TEST_REQUEST_LOG"] = requestLog,
            ["ACP_TEST_MODES"] = "1",
            ["ACP_TEST_AVAILABLE_MODES"] = "accept-edits,smart,ask",
        };
        if (environmentOverrides is not null)
        {
            foreach (var pair in environmentOverrides)
                additionalEnvironment[pair.Key] = pair.Value;
        }
        return new DevinOrchestrationAgentBackend(
            mcpServer,
            NullLogger<DevinOrchestrationAgentBackend>.Instance,
            new DevinCredentialProvider(controlledEnvironment),
            new DevinUserToolingInventoryScanner(controlledEnvironment),
            additionalEnvironment,
            executable);
    }

    /// <summary>Stellt eine server/discover-Anfrage mit dem erfassten Bearer-Token.</summary>
    internal static async Task<HttpResponseMessage> PostDiscoverAsync(HttpClient http, string endpointUrl, string bearerToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpointUrl)
        {
            Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"server/discover\",\"params\":{}}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return await http.SendAsync(request, ct);
    }

    /// <summary>Zählt die laufenden Prozesse, deren Executable-Pfad exakt dem übergebenen
    /// fake-devin.exe entspricht. Der pfadscharfe Vergleich macht die Assertion parallelfest:
    /// andere Tests oder gar echte Devin-Installationen werden nicht mitgezählt.</summary>
    internal static int CountProcessesForExecutable(string executablePath)
    {
        var count = 0;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executablePath)))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, executablePath, StringComparison.OrdinalIgnoreCase))
                        count++;
                }
                catch (Exception)
                {
                    // Prozesse fremder Benutzer oder im bevorstehenden Exit sind nicht lesbar;
                    // sie gehören nicht zum kontrollierten Testverzeichnis.
                }
            }
        }
        return count;
    }

    /// <summary>Token-erfassender Wrapper des echten Loopback-MCP-Servers: Alle erzeugten
    /// Sessionzugänge werden für die abschließende 401-Widerrufsassertion vorgehalten.</summary>
    internal sealed class CapturingMcpServer(IOrchestrationMcpServer inner) : IOrchestrationMcpServer
    {
        private readonly List<OrchestrationMcpSessionAccess> _accesses = [];
        private readonly object _sync = new();

        public string EndpointUrl => inner.EndpointUrl;

        public IReadOnlyList<OrchestrationMcpSessionAccess> Accesses
        {
            get { lock (_sync) return _accesses.ToArray(); }
        }

        public OrchestrationMcpSessionAccess? LastAccess
        {
            get { lock (_sync) return _accesses.Count == 0 ? null : _accesses[^1]; }
        }

        public async Task<OrchestrationMcpSessionAccess> StartSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default, bool userPromptOnly = false)
        {
            var access = await inner.StartSessionAsync(projectId, sessionId, ct, userPromptOnly);
            lock (_sync) _accesses.Add(access);
            return access;
        }

        public Task EndSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default)
            => inner.EndSessionAsync(projectId, sessionId, ct);
        public void OpenDeliveryBatch(string sessionId, Guid batchId) => inner.OpenDeliveryBatch(sessionId, batchId);
        public void CloseDeliveryBatch(string sessionId, Guid batchId) => inner.CloseDeliveryBatch(sessionId, batchId);
        public Guid? GetCurrentDeliveryBatch(string sessionId) => inner.GetCurrentDeliveryBatch(sessionId);
    }

    /// <summary>Backend-Factory für den Session-Harness, die auswahlunabhängig das eine reale
    /// Devin-Backend liefert: Die Tests dieser Infrastruktur steuern die Auswahlsituation selbst;
    /// die produktive auswahlgetriebene Auflösung ist separat testbelegt.</summary>
    internal sealed class RealDevinBackendFactory(IOrchestrationAgentBackend backend) : IOrchestrationAgentBackendFactory
    {
        public Task<IOrchestrationAgentBackend> CreateForCurrentSelectionAsync(CancellationToken ct)
            => Task.FromResult(backend);
    }

    /// <summary>Temporäre Verzeichnisstruktur eines Tests mit best-effort-Aufräumen.</summary>
    internal sealed class DevinTestDirectories : IDisposable
    {
        internal DevinTestDirectories()
        {
            Root = Path.Combine(Path.GetTempPath(), "sws-devin-lifecycle-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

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
}
