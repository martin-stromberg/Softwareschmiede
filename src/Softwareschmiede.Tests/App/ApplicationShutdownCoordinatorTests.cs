using FluentAssertions;
using Softwareschmiede.App;

namespace Softwareschmiede.Tests.App;

/// <summary>Tests der extrahierten synchronen, hart begrenzten Shutdown-Ausführung des WPF-Exit-Pfads.</summary>
public sealed class ApplicationShutdownCoordinatorTests
{
    /// <summary>Ein asynchroner Shutdown-Schritt ist bei Rückkehr wirklich abgeschlossen — der Exit-Pfad
    /// wartet nicht nur bis zum ersten await, sondern bis zur vollständigen Fortsetzung.</summary>
    [Fact]
    public void RunStepSynchronously_CompletedStep_WaitsForRealCompletion()
    {
        var completed = false;

        ApplicationShutdownCoordinator.RunStepSynchronously(async () =>
        {
            await Task.Delay(100);
            completed = true;
        }, TimeSpan.FromSeconds(5));

        completed.Should().BeTrue("die synchrone Shutdown-Ausführung kehrt erst nach dem vollständigen Schrittabschluss zurück");
    }

    /// <summary>Ein niemals endender Schritt blockiert das Herunterfahren nicht unbegrenzt: Das synchrone
    /// Warten endet mit einer kontrollierten Timeout-Ausnahme, die der Aufrufer protokollieren und überspringen kann.</summary>
    [Fact]
    public void RunStepSynchronously_NeverEndingStep_IsStrictlyBounded()
    {
        var neverEnding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = DateTimeOffset.UtcNow;

        var act = () => ApplicationShutdownCoordinator.RunStepSynchronously(
            () => neverEnding.Task,
            TimeSpan.FromMilliseconds(100));

        act.Should().Throw<TimeoutException>();
        (DateTimeOffset.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(5),
            "die harte Wartefrist gibt den Shutdown-Pfad auch bei einem hängenden Schritt wieder frei");
        neverEnding.TrySetResult();
    }
}
