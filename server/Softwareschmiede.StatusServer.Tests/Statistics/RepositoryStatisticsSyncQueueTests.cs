using FluentAssertions;
using Softwareschmiede.StatusServer.Statistics;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Tests des Wake-up-Hinweis-Channels <see cref="RepositoryStatisticsSyncQueue"/>:
/// ein voller Channel ist kein Fehler (DropWrite), doppelte Wake-ups sind harmlos.</summary>
public sealed class RepositoryStatisticsSyncQueueTests
{
    /// <summary>Ein voller Channel verwirft weitere Wake-ups still, statt zu blockieren oder zu werfen.</summary>
    [Fact]
    public async Task WakeUp_VollerChannelWirdStillVerworfen()
    {
        var queue = new RepositoryStatisticsSyncQueue();

        // Deutlich mehr Schreibvorgänge als die Kapazität 1024: keiner darf blockieren oder werfen.
        var write = () =>
        {
            for (var index = 0; index < 2500; index++)
            {
                queue.WakeUp(index);
            }
        };

        write.Should().NotThrow("BoundedChannelFullMode.DropWrite verwirft volle Schreibvorgänge still");

        // Es sind höchstens Kapazitäts-Einträge lesbar; der Inhalt ist dabei irrelevant,
        // weil der Channel nur ein Hinweis ist und die Datenbank authoritative bleibt.
        var read = 0;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            while (true)
            {
                await queue.ReadAsync(cancellation.Token);
                read++;
            }
        }
        catch (OperationCanceledException)
        {
        }

        read.Should().BeLessThanOrEqualTo(1024, "der bounded Channel hat Kapazität 1024");
        read.Should().BeGreaterThan(0);
    }

    /// <summary>Doppelte Wake-ups derselben Repository-Id sind harmlos lesbare Hinweise.</summary>
    [Fact]
    public async Task WakeUp_DoppelteWakeUpsSindHarmlos()
    {
        var queue = new RepositoryStatisticsSyncQueue();

        queue.WakeUp(42);
        queue.WakeUp(42);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var first = await queue.ReadAsync(cancellation.Token);
        var second = await queue.ReadAsync(cancellation.Token);

        first.Should().Be(42);
        second.Should().Be(42,
            "doppelte Hinweise sind zulässig; die atomare Lease im Worker entscheidet genau einmal");
    }
}
