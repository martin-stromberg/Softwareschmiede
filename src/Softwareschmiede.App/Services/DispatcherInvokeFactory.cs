namespace Softwareschmiede.App.Services;

/// <summary>Erstellt eine <see cref="Action{Action}"/> zum Marshallen auf den UI-Thread mit Fallback auf den WPF-Dispatcher.</summary>
public static class DispatcherInvokeFactory
{
    /// <summary>Gibt <paramref name="explizit"/> zurück, falls vorhanden, sonst einen auf <see cref="System.Windows.Application.Current"/> basierenden Dispatcher-Aufruf oder direkte Ausführung, falls kein Dispatcher verfügbar ist.</summary>
    /// <param name="explizit">Ein explizit übergebener Dispatcher-Aufruf, z. B. für Tests. Wenn null, wird ein Fallback ermittelt.</param>
    /// <returns>Eine <see cref="Action{Action}"/>, die Aktionen auf den UI-Thread marshallt oder direkt ausführt.</returns>
    public static Action<Action> Create(Action<Action>? explizit)
    {
        if (explizit != null)
            return explizit;

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        return dispatcher != null
            ? action => dispatcher.Invoke(action)
            : action => action();
    }

    /// <summary>Erstellt einen nicht blockierenden UI-Thread-Marshaller für hochfrequente
    /// Hintergrundereignisse. Anders als <see cref="Create"/> wartet der produktive Fallback nicht
    /// synchron auf den UI-Thread; Fehler einer einzelnen UI-Aktualisierung werden isoliert und
    /// erreichen den auslösenden Hintergrundpfad nicht.</summary>
    /// <param name="explizit">Expliziter Marshaller für Tests. Er wird bewusst unverändert verwendet,
    /// damit Tests synchron und deterministisch bleiben.</param>
    /// <returns>Eine <see cref="Action{Action}"/>, die Hintergrundarbeit per BeginInvoke einreiht.</returns>
    public static Action<Action> CreateNonBlocking(Action<Action>? explizit)
    {
        if (explizit != null)
            return explizit;

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
            return action => action();

        return action =>
        {
            if (dispatcher.CheckAccess())
            {
                action();
                return;
            }

            _ = dispatcher.InvokeAsync(() =>
            {
                try
                {
                    action();
                }
                catch (Exception)
                {
                    // Eine fehlerhafte Aktualisierung eines Darstellungsmodells darf weder die
                    // Protokollschicht noch den Dispatcher als Ganzes terminieren.
                }
            });
        };
    }
}
