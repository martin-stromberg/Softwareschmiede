using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Tests.Infrastructure.Testing;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Reale Prozesstests des gehärteten Prozessbaum-Endenachweises (F3): OS-verwaltete
/// Job-Gruppierung mit spät erzeugtem Nachkommen, kill-on-close-Rückhalt sowie PID-/Startzeit-
/// Identität gegen PID-Reuse. Die Tests starten ausschließlich harmlose cmd-/timeout-Prozesse
/// in temporären Verzeichnissen und räumen jeden erzeugten Prozess in jedem Fall wieder ab.</summary>
public sealed class WindowsJobObjectProcessProofTests
{
    private static bool IsWindows => OperatingSystem.IsWindows();

    /// <summary>Spät erzeugte Nachkommen gehören dem Job OS-seitig an und werden mit der Gruppe
    /// beendet — auch wenn sie zum Zeitpunkt der ursprünglichen PID-Erfassung noch gar nicht
    /// existierten. Genau diese Lücke ließ den bisherigen eingefrorenen PID-Nachweis falsch
    /// positiv werden.</summary>
    [OsInterfaceFact]
    public async Task JobObject_TracksAndTerminatesLateSpawnedDescendant()
    {
        if (!IsWindows)
            return;
        var batchDir = CreateTempDirectory();
        var trackedPids = new List<int>();
        Process? root = null;
        WindowsJobObject? job = null;
        try
        {
            // Deterministische Spätstart-Synchronisation statt eines Zeitgeber-Tricks:
            // Der Test friert die Anfangs-Mitgliedermenge ein, bevor das Startsignal existiert.
            // Erst danach erzeugt die Batch den eindeutig identifizierbaren langlaufenden
            // Nachkommen. Ein grüner Lauf ist daher unmöglich, ohne dass ein nach dem Snapshot
            // erzeugter Prozess OS-seitig dem Job beigetreten und mit der Gruppe beendet wurde.
            var systemPing = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ping.exe");
            File.Exists(systemPing).Should().BeTrue("der Prozessnachweis verwendet die harmlose Windows-ping.exe als kopierbare langlaufende Fixture");
            var lateExecutable = Path.Combine(batchDir, "swslateproof.exe");
            File.Copy(systemPing, lateExecutable);
            var signalPath = Path.Combine(batchDir, "start-late.txt");
            var batchPath = Path.Combine(batchDir, "tree.bat");
            File.WriteAllText(batchPath,
                "@echo off\r\n"
                + "set \"SIGNAL=" + signalPath + "\"\r\n"
                + "set \"LATE=" + lateExecutable + "\"\r\n"
                + "start \"\" /b cmd.exe /c \"timeout /t 300 /nobreak >nul\"\r\n"
                + ":wait_for_signal\r\n"
                + "if not exist \"%SIGNAL%\" (\r\n"
                + "  timeout /t 1 /nobreak >nul\r\n"
                + "  goto wait_for_signal\r\n"
                + ")\r\n"
                + "\"%LATE%\" -n 300 127.0.0.1 >nul\r\n");
            root = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + batchPath + "\"",
                CreateNoWindow = true,
                UseShellExecute = false,
            })!;
            trackedPids.Add(root.Id);

            job = WindowsJobObject.TryCreate();
            job.Should().NotBeNull("auf Windows muss das Job Object erzeugbar sein");
            job!.TryAssign(root).Should().BeTrue("der Wurzelprozess muss dem Job zuzuweisen sein");

            // Feste kurze Anlaufzeit: Frühe Batch-/Warteprozesse können hier bereits existieren;
            // maßgeblich ist allein, dass das Startsignal und damit der eindeutige Spätprozess
            // nachweislich noch nicht erzeugt wurden.
            await Task.Delay(800);
            var earlyMembers = job.GetProcessIds();
            earlyMembers.Should().NotBeNull("die Anfangs-Mitgliedermenge muss vor dem Startsignal abfragbar sein");
            foreach (var pid in earlyMembers!)
                trackedPids.Add(pid);
            GetLateProofProcessIds(batchDir).Should().BeEmpty(
                "der eindeutige Spätprozess darf vor dem Startsignal noch nicht existieren");

            File.WriteAllText(signalPath, "start");

            var trackedLate = await PollUntilAsync(
                () =>
                {
                    var lateIds = GetLateProofProcessIds(batchDir);
                    var jobIds = job.GetProcessIds() ?? [];
                    return (LateIds: lateIds, JobIds: jobIds);
                },
                state => state.LateIds.Length == 1 && state.JobIds.Contains(state.LateIds[0]),
                TimeSpan.FromSeconds(15));
            trackedLate.LateIds.Should().ContainSingle(
                "die eindeutig benannte Spätprozess-Fixture muss nach dem Startsignal genau einmal existieren");
            var latePid = trackedLate.LateIds[0];
            trackedPids.Add(latePid);
            earlyMembers.Should().NotContain(latePid,
                "der nachgewiesene Prozess muss nach dem eingefrorenen initialen Mitglieds-Snapshot entstanden sein");
            trackedLate.JobIds.Should().Contain(latePid,
                "der spät erzeugte Nachkomme muss OS-seitig Mitglied des Jobs sein");

            job.Terminate();
            var empty = await PollUntilAsync(
                () => job.GetProcessIds(),
                ids => ids is { Length: 0 },
                TimeSpan.FromSeconds(10));
            empty.Should().NotBeNull().And.BeEmpty("nach der Gruppenbeendigung darf kein Mitglied mehr leben");

            var gone = await PollUntilAsync(
                () => WindowsProcessTree.ProcessExists(latePid),
                exists => !exists,
                TimeSpan.FromSeconds(10));
            gone.Should().BeFalse("der nach dem Snapshot erzeugte Nachkomme {0} muss mit der Gruppe beendet sein", latePid);
        }
        finally
        {
            job?.Terminate();
            job?.Dispose();
            KillAllTracked(trackedPids);
            root?.Dispose();
            TryDeleteDirectory(batchDir);
        }
    }

    /// <summary>Der kill-on-close-Rückhalt: Wird das Handle ohne vorherige Gruppenbeendigung
    /// geschlossen (das unfreiwillige Anwendungsende eingeschlossen), beendet das Betriebssystem
    /// alle verbleibenden Mitglieder hart. Eine Agenten-Waise kann die Anwendung so nicht
    /// überleben.</summary>
    [OsInterfaceFact]
    public async Task JobObject_KillOnCloseTerminatesMembersWithoutExplicitTerminate()
    {
        if (!IsWindows)
            return;
        var batchDir = CreateTempDirectory();
        var trackedPids = new List<int>();
        Process? root = null;
        try
        {
            var batchPath = Path.Combine(batchDir, "tree.bat");
            File.WriteAllText(batchPath,
                "@echo off\r\n"
                + "start \"\" /b timeout /t 300 /nobreak >nul\r\n"
                + "timeout /t 300 /nobreak >nul\r\n");
            root = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + batchPath + "\"",
                CreateNoWindow = true,
                UseShellExecute = false,
            })!;
            trackedPids.Add(root.Id);

            var job = WindowsJobObject.TryCreate();
            job.Should().NotBeNull();
            job!.TryAssign(root).Should().BeTrue();
            // Kurze Anlaufzeit, damit zumindest der Wurzelprozess lebend im Job ist.
            await Task.Delay(300);

            job.Dispose();

            var rootGone = await PollUntilAsync(
                () => WindowsProcessTree.ProcessExists(root.Id),
                exists => !exists,
                TimeSpan.FromSeconds(10));
            rootGone.Should().BeFalse("kill-on-close muss den Wurzelprozess ohne explizites Terminate beenden");
        }
        finally
        {
            KillAllTracked(trackedPids);
            root?.Dispose();
            TryDeleteDirectory(batchDir);
        }
    }

    /// <summary>PID-/Startzeit-Identität: Ein Prozess mit abweichender Startzeit ist nachweislich
    /// ein anderer Prozess (PID-Reuse-Schutz); die korrekte Identität wird als existent erkannt
    /// und das reale Ende als beendet.</summary>
    [OsInterfaceFact]
    public void ProcessExists_WithStartTimeIdentity_DistinguishesProcesses()
    {
        if (!IsWindows)
            return;
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c \"timeout /t 300 /nobreak >nul\"",
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
        try
        {
            var startTime = WindowsProcessTree.TryGetProcessStartTime(process.Id);
            startTime.Should().NotBeNull("die Startzeit eines selbst gestarteten Prozesses muss lesbar sein");
            var startTimeUtc = startTime!.Value.ToUniversalTime();

            WindowsProcessTree.ProcessExists(process.Id, startTimeUtc).Should().BeTrue(
                "derselbe Prozess mit identischer Startzeit muss als existent erkannt werden");
            WindowsProcessTree.ProcessExists(process.Id, startTimeUtc.AddHours(1)).Should().BeFalse(
                "eine PID mit abweichender Startzeit gehört nachweislich einem anderen Prozess (PID-Reuse)");
            WindowsProcessTree.ProcessExists(process.Id, startTimeUtc.AddHours(-1)).Should().BeFalse(
                "die Abweichungsrichtung darf keine Rolle spielen");

            process.Kill();
            process.WaitForExit(10000).Should().BeTrue();
            WindowsProcessTree.ProcessExists(process.Id, startTimeUtc).Should().BeFalse(
                "nach dem realen Ende darf die Identitätsprüfung nichts mehr finden");
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>Ende-zu-Ende-Verdrahtung in der Session-Hülle: Die Factory weist den gestarteten
    /// Agentenprozess dem Job zu; nach dem Dispose ist das Ende nachweisbar verifiziert und der
    /// reale Serverprozess existiert nicht mehr.</summary>
    [OsInterfaceFact]
    public async Task SessionDispose_RealServerProcess_EndVerifiedAndProcessGone()
    {
        if (!IsWindows)
            return;
        var serverExe = Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe");
        if (!File.Exists(serverExe))
            return;
        var workDir = CreateTempDirectory();
        int rootPid;
        OrchestratedAcpSession? session = null;
        try
        {
            session = await new OrchestratedAcpSessionFactory().StartAsync(
                IsolatedAcpProcessFactory.Create(new OrchestrationLaunchSpec(
                    serverExe,
                    [],
                    workDir,
                    new Dictionary<string, string> { ["ACP_TEST_SCENARIO"] = "no-permission" })),
                OrchestrationPluginAuthSpec.None,
                null,
                CancellationToken.None);
            rootPid = session.Process.Id;

            await session.DisposeAsync();

            session.ProcessEndVerified.Should().BeTrue(
                "mit der OS-verwalteten Gruppierung muss das Ende des realen Prozesses nachweisbar sein");
            WindowsProcessTree.ProcessExists(rootPid).Should().BeFalse(
                "der reale Serverprozess darf nach dem Dispose nicht mehr existieren");
        }
        finally
        {
            if (session is not null)
            {
                try { await session.DisposeAsync(); }
                catch (Exception) { }
            }
            TryDeleteDirectory(workDir);
        }
    }

    private static async Task<T> PollUntilAsync<T>(Func<T> probe, Func<T, bool> predicate, TimeSpan budget)
    {
        var deadline = DateTime.UtcNow + budget;
        var value = probe();
        while (!predicate(value))
        {
            if (DateTime.UtcNow > deadline)
                return value;
            await Task.Delay(100);
            value = probe();
        }
        return value;
    }

    private static int[] GetLateProofProcessIds(string batchDir)
    {
        var result = new List<int>();
        foreach (var process in Process.GetProcessesByName("swslateproof"))
        {
            try
            {
                // Der Prozessname ist bewusst kurz und konstant (Windows-Prozessnamen sind
                // effektiv begrenzt); die Pfadprüfung verhindert zusätzlich jede Verwechslung
                // mit einer gleichnamigen fremden Fixture. Stirbt der Prozess während der
                // Abfrage, zählt er nicht als lebender Nachweis.
                if (!process.HasExited
                    && string.Equals(process.MainModule?.FileName, Path.Combine(batchDir, "swslateproof.exe"), StringComparison.OrdinalIgnoreCase))
                    result.Add(process.Id);
            }
            catch (Exception)
            {
            }
            finally
            {
                process.Dispose();
            }
        }
        return [.. result];
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "sws-job-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void KillAllTracked(IEnumerable<int> pids)
    {
        foreach (var pid in pids.Distinct())
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
            }
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception)
        {
        }
    }
}
