using System.Text.Json;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Orchestration;

if (args.Length != 2)
    throw new ArgumentException("Aufruf: harness <AcpTestServer.exe> <Nachweisverzeichnis>");

var serverExe = Path.GetFullPath(args[0]);
var evidenceDirectory = Path.GetFullPath(args[1]);
Directory.CreateDirectory(evidenceDirectory);
if (!File.Exists(serverExe))
    throw new FileNotFoundException("ACP-Testserver nicht gefunden", serverExe);

await RunWorkerAcceptanceAsync(serverExe, evidenceDirectory);
await RunOrchestratedAcceptanceAsync(serverExe, evidenceDirectory);
Console.WriteLine("ACCEPTANCE-PASS: beide realen Prozessabnahmen bestanden");

static async Task RunWorkerAcceptanceAsync(string serverExe, string evidenceDirectory)
{
    var service = new AcpSessionService();
    var transcript = new AcpTranscriptRecorder(Guid.NewGuid(), "Permission-Auto-Response-Abnahme");
    var spec = new AcpSessionSpec
    {
        FileName = serverExe,
        Arguments = string.Empty,
        WorkingDirectory = Path.GetTempPath(),
        PluginName = "ACP-Testserver",
        EnvironmentVariables = new Dictionary<string, string?>
        {
            ["ACP_TEST_SCENARIO"] = "permission",
        },
    };
    var result = await service.StartAsync(Guid.NewGuid(), spec, transcriptSink: transcript, ct: CancellationToken.None);
    try
    {
        var submission = result.Session.SendPromptAsync("Bitte exit_plan_mode abschließen", CancellationToken.None);
        await submission.TurnCompletion.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);

        Require(result.Session.PendingInteractions.Count == 0, "Worker: PendingInteractions ist nicht leer");
        var entries = transcript.GetRecording().Entries;
        Require(entries.Any(e =>
            e.Direction == "out"
            && e.MethodOrType == "session/request_permission.response"
            && e.Payload.Contains("\"outcome\":\"selected\"", StringComparison.Ordinal)
            && e.Payload.Contains("\"optionId\":\"allow_once\"", StringComparison.Ordinal)),
            "Worker: keine selected/allow_once-Permission-Response im Transkript");
        var audit = result.Session.EventLog.SingleOrDefault(e =>
            e.Kind == AcpSessionEventKind.Notice
            && e.Text is not null
            && e.Text.Contains("automatisch erteilt", StringComparison.Ordinal)
            && e.Text.Contains("exit_plan_mode", StringComparison.Ordinal)
            && e.Text.Contains("Einmal erlauben", StringComparison.Ordinal));
        Require(audit is not null, "Worker: Auto-Permission-Audit fehlt im Eventlog");
        Require(audit!.TimestampUtc != default, "Worker: Auto-Permission-Audit ohne Zeitstempel");

        var artifact = Path.Combine(evidenceDirectory, "worker-acp-transcript.ndjson");
        await File.WriteAllLinesAsync(artifact, entries.Select(e => JsonSerializer.Serialize(new
        {
            timestampUtc = e.TimestampUtc,
            direction = e.Direction,
            methodOrType = e.MethodOrType,
            payload = e.Payload,
        })), CancellationToken.None);
        Console.WriteLine("ACCEPTANCE-PASS worker-unattended-acp: Turn abgeschlossen, selected/allow_once transportiert, Audit vorhanden; Artefakt=" + artifact);
    }
    finally
    {
        try
        {
            if (!result.Process.HasExited)
                result.Process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        finally
        {
            result.Session.Dispose();
            result.Process.Dispose();
        }
    }
}

static async Task RunOrchestratedAcceptanceAsync(string serverExe, string evidenceDirectory)
{
    var root = Path.Combine(Path.GetTempPath(), "sws-permission-acceptance-" + Guid.NewGuid().ToString("N"));
    var work = Path.Combine(root, "work");
    Directory.CreateDirectory(work);
    var requestLog = Path.Combine(evidenceDirectory, "orchestrated-acp-frames.ndjson");
    if (File.Exists(requestLog))
        File.Delete(requestLog);

    var processStart = IsolatedAcpProcessFactory.Create(new OrchestrationLaunchSpec(
        serverExe,
        [],
        work,
        new Dictionary<string, string>
        {
            ["ACP_TEST_SCENARIO"] = "permission",
            ["ACP_TEST_REQUEST_LOG"] = requestLog,
        }));
    await using var session = await new OrchestratedAcpSessionFactory().StartAsync(processStart, CancellationToken.None);
    var newResult = await session.NewSessionAsync(work, CancellationToken.None);
    var sessionId = newResult.GetProperty("sessionId").GetString() ?? throw new InvalidOperationException("session/new ohne sessionId");

    await session.PromptAsync(sessionId, "bitte eine berechtigungspflichtige Aktion ausführen", CancellationToken.None);

    var diagnostics = session.PermissionDiagnostics;
    Require(diagnostics.RequestCount == 1, "Orchestrierung: RequestCount != 1");
    Require(diagnostics.GrantedCount == 1, "Orchestrierung: GrantedCount != 1");
    Require(diagnostics.CancelledCount == 0, "Orchestrierung: CancelledCount != 0");
    Require(diagnostics.LastRequestUtc is not null, "Orchestrierung: LastRequestUtc fehlt");
    var drained = session.DrainUpdates();
    var audit = drained.SingleOrDefault(x => x.Kind == "host_permission_decision");
    Require(audit is not null, "Orchestrierung: host_permission_decision fehlt");
    Require(audit!.IsHostGenerated, "Orchestrierung: Audit nicht als hostgeneriert markiert");
    Require(audit.RawUpdate.GetProperty("decision").GetString() == "granted", "Orchestrierung: Audit decision != granted");
    Require(audit.RawUpdate.GetProperty("reason").GetString() == "unattended_session", "Orchestrierung: Audit reason falsch");
    Require(audit.RawUpdate.GetProperty("optionId").GetString() == "allow_once", "Orchestrierung: Audit optionId != allow_once");
    Require(!audit.RawUpdate.GetRawText().Contains("reject_once", StringComparison.Ordinal), "Orchestrierung: Audit enthält rohe Optionsliste");
    var auditArtifact = Path.Combine(evidenceDirectory, "orchestrated-host-permission-decision.json");
    await File.WriteAllTextAsync(auditArtifact, audit.RawUpdate.GetRawText() + Environment.NewLine, CancellationToken.None);

    var deadline = DateTime.UtcNow.AddSeconds(5);
    while ((!File.Exists(requestLog) || !File.ReadAllText(requestLog).Contains("session/request_permission", StringComparison.Ordinal)) && DateTime.UtcNow < deadline)
        await Task.Delay(100);
    Require(File.Exists(requestLog), "Orchestrierung: Frame-Log fehlt");
    var frames = File.ReadAllText(requestLog);
    Require(frames.Contains("\"outcome\":{\"outcome\":\"selected\",\"optionId\":\"allow_once\"}", StringComparison.Ordinal),
        "Orchestrierung: keine selected/allow_once-Response im Frame-Log");
    Console.WriteLine("ACCEPTANCE-PASS orchestrated-unattended-acp: Turn abgeschlossen, Diagnose 1/1/0, hostgeneriertes Audit, Frame-Log selected/allow_once; Artefakte=" + requestLog + "," + auditArtifact);

    try
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
