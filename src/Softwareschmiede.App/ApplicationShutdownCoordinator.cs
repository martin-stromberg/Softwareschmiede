namespace Softwareschmiede.App;

/// <summary>Synchrone, hart begrenzte Ausführung kontrollierter Shutdown-Schritte.
/// WPF-Exit-Handler dürfen nicht als async-void-Fortsetzung vom noch lebenden Dispatcher abhängen:
/// Die asynchrone Einzeloperation läuft deshalb auf dem Threadpool, während der Exit-Pfad selbst
/// synchron und begrenzt auf ihren Abschluss wartet. Ein Timeout gibt den Shutdown-Pfad wieder frei;
/// die Einzelschritte behalten zusätzlich ihre eigenen internen Fristen.</summary>
internal static class ApplicationShutdownCoordinator
{
    /// <summary>Führt einen asynchronen Shutdown-Schritt auf dem Threadpool aus und wartet synchron,
    /// aber hart begrenzt auf seinen Abschluss. Ein verwaister Fehler nach Timeout wird beobachtet,
    /// damit keine unbeobachtete Task-Ausnahme entsteht.</summary>
    public static void RunStepSynchronously(Func<Task> step, TimeSpan timeout)
    {
        var task = Task.Run(step, CancellationToken.None);
        _ = task.ContinueWith(
            completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        if (!task.Wait(timeout))
            throw new TimeoutException("Der kontrollierte Shutdown-Schritt überschritt seine harte Wartefrist.");

        task.GetAwaiter().GetResult();
    }
}
