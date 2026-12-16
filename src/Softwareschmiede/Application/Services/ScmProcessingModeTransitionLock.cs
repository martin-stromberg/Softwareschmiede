namespace Softwareschmiede.Application.Services;

/// <summary>Prozessweite Serialisierung aller smarten Modus- und Pluginwechsel. Der fachliche
/// Modusdienst ist scoped; weil auch Saves aus unterschiedlichen Scopes niemals gleichzeitig
/// einen Übergang steuern dürfen (insbesondere die mehrstufige Pluginwechsel-Zustandsmaschine
/// mit Terminierung, atomarem Schreiben und Wiederaufnahme), werden alle Wechsel über dieselbe
/// singleton-gehaltene Async-Sperre geführt. Die Sperre wird über die gesamte Dauer des
/// Übergangs gehalten — inklusive der Aktivierungsprobe, die beim Pluginwechsel vor der
/// Beendigungsphase liegt.</summary>
public sealed class ScmProcessingModeTransitionLock
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Erwirbt die prozessweite Übergangssperre. Der Rückgabewert muss nach Ende des
    /// Übergangs entsorgt werden und gibt die Sperre genau einmal frei.</summary>
    public async Task<IDisposable> AcquireAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        return new Releaser(_gate);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
                gate.Release();
        }
    }
}
