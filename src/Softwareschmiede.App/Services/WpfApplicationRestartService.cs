using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Application.Services.Updates;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.App.Services;

/// <summary>
/// Selbst-Neustart der WPF-Anwendung: Startet eine neue Instanz der eigenen exe über
/// <c>Process.Start</c> (der Kindprozess erbt das Prozess-Environment; zusätzlich wird
/// <c>SOFTWARESCHMIEDE_RESTART_WAIT_PID</c> mit der eigenen PID gesetzt) und beendet danach die
/// aktuelle Instanz geordnet. Läuft bewusst nicht über <c>IProcessStarter</c>, damit der Neustart
/// auch im Testmodus real stattfindet.
/// </summary>
public sealed class WpfApplicationRestartService : IApplicationRestartService
{
    private readonly IApplicationShutdownService _shutdownService;
    private readonly ILogger<WpfApplicationRestartService> _logger;
    private readonly Func<ProcessStartInfo, int> _processStarter;

    /// <summary>Erstellt eine neue Instanz von <see cref="WpfApplicationRestartService"/>.</summary>
    public WpfApplicationRestartService(
        IApplicationShutdownService shutdownService,
        ILogger<WpfApplicationRestartService> logger)
        : this(shutdownService, logger, StartProcessCore)
    {
    }

    internal WpfApplicationRestartService(
        IApplicationShutdownService shutdownService,
        ILogger<WpfApplicationRestartService> logger,
        Func<ProcessStartInfo, int> processStarter)
    {
        _shutdownService = shutdownService;
        _logger = logger;
        _processStarter = processStarter;
    }

    /// <summary>
    /// Startet eine neue Instanz der eigenen exe und beendet anschließend die aktuelle Instanz.
    /// </summary>
    /// <returns>true bei erfolgreichem Prozessstart (Shutdown wurde eingeleitet); false im Fehlerfall.</returns>
    public bool Restart()
    {
        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executablePath))
        {
            _logger.LogError("Selbst-Neustart fehlgeschlagen: Der Pfad der eigenen Anwendung konnte nicht ermittelt werden. Die neue Konfiguration wird beim nächsten manuellen Start wirksam.");
            return false;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false
        };
        startInfo.Environment[PendingDatabaseCopyProcessor.RestartWaitPidVariable] =
            Environment.ProcessId.ToString();

        int childPid;
        try
        {
            childPid = _processStarter(startInfo);
        }
        catch (Exception ex)
        {
            // Kein Shutdown im Fehlerfall: Die Konfiguration ist bereits geschrieben und wird beim
            // nächsten manuellen Start wirksam — der Hinweis darauf ist Teil der Fehlermeldung.
            _logger.LogError(ex, "Selbst-Neustart fehlgeschlagen: Die neue Instanz konnte nicht gestartet werden. Die neue Konfiguration wird beim nächsten manuellen Start der Anwendung wirksam.");
            return false;
        }

        // Erkennbare Logzeile für den Test-Attach (AttachToRestartedApp in den E2E-Tests).
        _logger.LogInformation("Selbst-Neustart: neue Instanz gestartet (PID {ChildPid}).", childPid);

        _shutdownService.Shutdown();
        return true;
    }

    private static int StartProcessCore(ProcessStartInfo startInfo)
    {
        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Process.Start lieferte keinen Prozess zurück.");

        using (process)
        {
            return process.Id;
        }
    }
}
