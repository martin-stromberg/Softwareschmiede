using System.Threading.Channels;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Prozessinterner Wake-up-Hinweis der Statistik-Synchronisation: bounded
/// <see cref="Channel{T}"/> mit Kapazität 1024. Der Channel ist ausschließlich ein
/// Hinweis — authoritative ist die persistente SQLite-Sync-Tabelle, die der Worker
/// spätestens nach <c>WorkerPollSeconds</c> erneut abfragt. Ein voller Channel ist
/// kein Fehler; doppelte Wake-ups sind harmlos, weil das atomare Lease-UPDATE nur
/// einmal gewinnt.</summary>
public sealed class RepositoryStatisticsSyncQueue
{
    private readonly Channel<long> _channel = Channel.CreateBounded<long>(new BoundedChannelOptions(1024)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.DropWrite,
    });

    /// <summary>Schreibt best-effort einen Wake-up-Hinweis. Ein voller Channel wird
    /// still verworfen, weil das periodische DB-Polling denselben persistenten Zustand findet.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    public void WakeUp(long repositoryId) => _channel.Writer.TryWrite(repositoryId);

    /// <summary>Liest den nächsten Wake-up-Hinweis oder wartet.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die geweckte Repository-Id.</returns>
    public ValueTask<long> ReadAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);

    /// <summary>Verwirft alle derzeit gepufferten Wake-up-Hinweise nichtblockierend.
    /// Fachlich harmlos, weil jeder Hinweis nur eine erneute DB-Abfrage auslöst und die
    /// persistente Sync-Tabelle authoritative bleibt; Hinweise, die während der folgenden
    /// Verarbeitung neu eintreffen, bleiben erhalten und wirken als erneute Weckung.</summary>
    public void Drain()
    {
        while (_channel.Reader.TryRead(out _))
        {
        }
    }
}
