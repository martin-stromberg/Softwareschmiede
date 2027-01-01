using System.Threading.Channels;

namespace Softwareschmiede.StatusServer.Scm;

/// <summary>Prozessweiter Trigger für einen vorzeitigen Fanout-Nachrüstungslauf.
/// Token-Anlage und Consumer-Art-Umhängung signalisieren hier den Sofortlauf, damit
/// nachgerüstete Aufträge nicht erst zum nächsten periodischen Intervall entstehen.
/// Der Kanal ist unbegrenzt, aber die Signale sind zustandslos und gleichwertig —
/// der Hintergrunddienst entleert sie aggregiert.</summary>
public sealed class ScmBackfillRequestSignal
{
    private readonly Channel<bool> _channel = Channel.CreateUnbounded<bool>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    /// <summary>Fordert einen vorzeitigen Nachrüstungslauf an (blockiert nie).</summary>
    public void Request() => _channel.Writer.TryWrite(true);

    /// <summary>Wartet auf das nächste Nachrüstungs-Signal.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Ob ein Signal vorlag (<see langword="false"/> bei Abbruch).</returns>
    public async Task<bool> WaitAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Entleert alle aufgelaufenen Signale (aggregiert zu einem Lauf).</summary>
    public void Drain()
    {
        while (_channel.Reader.TryRead(out _))
        {
        }
    }
}
