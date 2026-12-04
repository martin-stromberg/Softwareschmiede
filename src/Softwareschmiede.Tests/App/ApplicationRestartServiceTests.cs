using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.App.Services;
using Softwareschmiede.Application.Services.Updates;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.App;

/// <summary>Tests für <see cref="WpfApplicationRestartService"/>.</summary>
public sealed class ApplicationRestartServiceTests
{
    /// <summary>Reihenfolge Prozessstart vor Shutdown; das Kind-Environment enthält die Wait-PID
    /// mit der eigenen PID.</summary>
    [Fact]
    public void Restart_ShouldStartNewProcessBeforeShutdown()
    {
        var shutdownService = new Mock<IApplicationShutdownService>(MockBehavior.Strict);
        var sequence = new List<string>();
        ProcessStartInfo? capturedStartInfo = null;

        shutdownService
            .Setup(s => s.Shutdown())
            .Callback(() => sequence.Add("shutdown"));

        var service = new WpfApplicationRestartService(
            shutdownService.Object,
            NullLogger<WpfApplicationRestartService>.Instance,
            startInfo =>
            {
                sequence.Add("start");
                capturedStartInfo = startInfo;
                return 4242;
            });

        var result = service.Restart();

        result.Should().BeTrue();
        sequence.Should().Equal(new[] { "start", "shutdown" }, "der Prozessstart muss vor dem Shutdown liegen");
        capturedStartInfo.Should().NotBeNull();
        capturedStartInfo!.UseShellExecute.Should().BeFalse();
        capturedStartInfo.FileName.Should().NotBeNullOrEmpty();
        capturedStartInfo.Environment[PendingDatabaseCopyProcessor.RestartWaitPidVariable]
            .Should().Be(Environment.ProcessId.ToString(), "die Wait-PID ist die PID der eigenen (alten) Instanz");
        shutdownService.Verify(s => s.Shutdown(), Times.Once);
    }

    /// <summary>Fehler beim Prozessstart: kein Shutdown, Fehlerergebnis.</summary>
    [Fact]
    public void Restart_ShouldNotShutdown_WhenProcessStartFails()
    {
        var shutdownService = new Mock<IApplicationShutdownService>(MockBehavior.Strict);
        var service = new WpfApplicationRestartService(
            shutdownService.Object,
            NullLogger<WpfApplicationRestartService>.Instance,
            _ => throw new InvalidOperationException("Prozessstart fehlgeschlagen"));

        var result = service.Restart();

        result.Should().BeFalse();
        shutdownService.Verify(s => s.Shutdown(), Times.Never);
    }
}
