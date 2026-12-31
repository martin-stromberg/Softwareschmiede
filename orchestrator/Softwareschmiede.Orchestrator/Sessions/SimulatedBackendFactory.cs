using System.Collections.Concurrent;
using Softwareschmiede.Orchestrator.Sessions.Acp;

namespace Softwareschmiede.Orchestrator.Sessions;

/// <summary>Baut LaunchSpecs für das simulierte Backend (B6): der ACP-Testserver wird als
/// isolierter Prozess gestartet, Szenario-Steuerung über Umgebungsvariablen. Fehlerinjektion
/// erfolgt zweckgebunden pro Absicht.</summary>
internal sealed class SimulatedBackendFactory
{
    private readonly ConcurrentDictionary<string, string> _szenarien = new(StringComparer.Ordinal);
    private readonly string _testServerExe;
    private readonly string _arbeitsverzeichnis;

    public SimulatedBackendFactory(IConfiguration configuration)
    {
        var konfiguriert = configuration["Orchestrator:AcpTestServerExe"];
        if (!string.IsNullOrWhiteSpace(konfiguriert) && File.Exists(konfiguriert))
        {
            _testServerExe = konfiguriert;
        }
        else
        {
            // Fallback: das Build-Ausgabeverzeichnis des Testservers im Repo
            // Vom Basisverzeichnis aus aufsteigend nach dem Repo-Layout suchen — die veröffentlichte
            // Instanz liegt in orchestrator/publish, die Debug-Instanz tiefer im Build-Baum.
            string? gefunden = null;
            var wurzel = new DirectoryInfo(AppContext.BaseDirectory);
            for (var tiefe = 0; tiefe < 8 && wurzel is not null && gefunden is null; tiefe++, wurzel = wurzel.Parent)
            {
                var kandidat = Path.Combine(wurzel.FullName, "src", "Softwareschmiede.AcpTestServer", "bin", "Debug", "net11.0", "Softwareschmiede.AcpTestServer.exe");
                if (File.Exists(kandidat))
                    gefunden = kandidat;
                // Im publish-Baum liegt das src-Verzeichnis neben dem orchestrator-Verzeichnis am Repo-Root.
                kandidat = Path.Combine(wurzel.FullName, "..", "src", "Softwareschmiede.AcpTestServer", "bin", "Debug", "net11.0", "Softwareschmiede.AcpTestServer.exe");
                if (gefunden is null && File.Exists(Path.GetFullPath(kandidat)))
                    gefunden = Path.GetFullPath(kandidat);
            }
            _testServerExe = gefunden ?? konfiguriert ?? throw new InvalidOperationException("ACP-Testserver nicht auffindbar — Orchestrator:AcpTestServerExe in appsettings konfigurieren.");
        }

        _arbeitsverzeichnis = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Softwareschmiede.Orchestrator", "session-workingdirs");
        Directory.CreateDirectory(_arbeitsverzeichnis);
    }

    /// <summary>Merkt das Fehlerinjektions-Szenario für eine Absicht vor (prozessflüchtig —
    /// die Injektion ist Teil der Lastkonfiguration, nicht der durable zu beweisenden Wahrheit).</summary>
    public void SetSzenarioFuer(string intentId, string szenario) => _szenarien[intentId] = szenario;

    public bool RequiresAuthentication(string intentId)
        => _szenarien.TryGetValue(intentId, out var s) && s.Contains("auth", StringComparison.OrdinalIgnoreCase);

    public string? AuthMethodId(string intentId) => RequiresAuthentication(intentId) ? "devin-browser" : null;

    public string? AuthApiKey(string intentId) => RequiresAuthentication(intentId) ? "test-schluessel-simuliert" : null;

    /// <summary>Baut die LaunchSpec: Testserver-Executable, Szenario als Argument, isolierte Umgebung.</summary>
    public OrchestrationLaunchSpec CreateLaunchSpec(string intentId)
    {
        if (!File.Exists(_testServerExe))
            throw new InvalidOperationException($"ACP-Testserver nicht gefunden: {_testServerExe}");

        var injektion = _szenarien.TryGetValue(intentId, out var s) ? s : "happy";
        // 'stall' ist kein Server-Szenario, sondern eine reine Umgebungs-Injektion auf
        // happy-Basis: der Hang entsteht ausschließlich über HANG_PROMPT_MARKER/RELEASE_FILE.
        var szenario = string.Equals(injektion, "stall", StringComparison.OrdinalIgnoreCase) ? "happy" : injektion;
        var arbeitsdir = Path.Combine(_arbeitsverzeichnis, intentId);
        Directory.CreateDirectory(arbeitsdir);

        var umgebung = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ACP_TEST_SCENARIO"] = szenario,
        };
        if (RequiresAuthentication(intentId))
            umgebung["ACP_TEST_EXPECTED_API_KEY"] = AuthApiKey(intentId)!;

        // Stall-Injektion (B5-Nachweis): der Marker trifft jeden Liveness-Ping, und die
        // Freigabedatei wird bewusst nie angelegt — der Turn haengt dauerhaft, und die
        // Stall-Erkennung des Supervisors muss greifen.
        if (string.Equals(injektion, "stall", StringComparison.OrdinalIgnoreCase))
        {
            umgebung["ACP_TEST_HANG_PROMPT_MARKER"] = "ping";
            umgebung["ACP_TEST_HANG_RELEASE_FILE"] = Path.Combine(arbeitsdir, "nie-anlegen.release");
        }

        return new OrchestrationLaunchSpec(
            FileName: _testServerExe,
            Arguments: new[] { szenario },
            WorkingDirectory: arbeitsdir,
            EnvironmentVariables: umgebung);
    }
}
