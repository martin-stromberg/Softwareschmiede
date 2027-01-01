using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests für <see cref="PeriodicBackgroundService"/>.</summary>
public sealed class PeriodicBackgroundServiceTests
{
    private sealed class TestPeriodicBackgroundService : PeriodicBackgroundService
    {
        private readonly Func<CancellationToken, Task> _runOnce;

        public TestPeriodicBackgroundService(TimeSpan pollingInterval, TimeProvider timeProvider, Func<CancellationToken, Task> runOnce)
            : base(pollingInterval, timeProvider, NullLogger.Instance, "Fehler im Testdurchlauf")
        {
            _runOnce = runOnce;
        }

        public override Task RunOnceAsync(CancellationToken ct = default) => _runOnce(ct);

        public Task InvokeExecuteAsync(CancellationToken ct) => ExecuteAsync(ct);
    }

    /// <summary>Der Startabgleich erfolgt unmittelbar vor dem ersten Intervall-Delay;
    /// erst danach taktet das konfigurierte Pollintervall die weiteren Abgleiche.</summary>
    [Fact]
    public async Task ExecuteAsync_ShouldRunImmediatelyAtStartup_ThenAfterPollingInterval()
    {
        var timeProvider = new FakeTimeProvider();
        using var cts = new CancellationTokenSource();
        var runs = 0;
        var firstRun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sut = new TestPeriodicBackgroundService(TimeSpan.FromMinutes(5), timeProvider, _ =>
        {
            var run = Interlocked.Increment(ref runs);
            if (run == 1)
                firstRun.TrySetResult();
            if (run == 2)
                secondRun.TrySetResult();
            return Task.CompletedTask;
        });

        var executeTask = sut.InvokeExecuteAsync(cts.Token);
        await firstRun.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        runs.Should().Be(1, "der erste Abgleich wartet nicht auf das fünfminütige Testintervall");

        timeProvider.Advance(TimeSpan.FromMinutes(5));
        await secondRun.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        runs.Should().Be(2, "der zweite Abgleich folgt dem Pollintervall");

        cts.Cancel();
        await executeTask;
    }

    /// <summary>
    /// Wird das Token während des Polling-Delays (nicht während RunOnceAsync) abgebrochen, darf keine unbehandelte
    /// TaskCanceledException aus ExecuteAsync propagieren (regulärer Shutdown, kein Fehler).
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ShouldNotThrow_WhenTokenIsCanceledDuringDelay()
    {
        var timeProvider = new FakeTimeProvider();
        using var cts = new CancellationTokenSource();
        var sut = new TestPeriodicBackgroundService(TimeSpan.FromMinutes(5), timeProvider, _ => Task.CompletedTask);

        var executeTask = sut.InvokeExecuteAsync(cts.Token);
        cts.Cancel();

        var act = () => executeTask;

        await act.Should().NotThrowAsync();
    }
}
