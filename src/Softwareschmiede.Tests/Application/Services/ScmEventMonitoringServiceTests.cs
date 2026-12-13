using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.TestSupport;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Modus-Gating der klassischen zyklischen SCM-Ereignisüberwachung.</summary>
public sealed class ScmEventMonitoringServiceTests
{
    /// <summary>Der globale Resume-Watermark ist bei fehlenden Content-Checkpoints die harte
    /// Untergrenze jeder klassischen Pull-Quelle; es entsteht kein Vollhistorien-Read.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldUseResumeWatermarkFloor_ForContentReadsWithoutCheckpoint()
    {
        var time = new TestTimeProvider();
        await using var fixture = new ScmDispatchFixture(time: time);
        await fixture.InitializeAsync();
        await fixture.AddAsync(configured: true);
        var floorMs = time.Now.ToUnixTimeMilliseconds() - 600_000;
        var expectedFloor = DateTimeOffset.FromUnixTimeMilliseconds(floorMs);
        using (var scope = fixture.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetScmProcessingModeAsync(ScmProcessingMode.ClassicMonitoring, TestContext.Current.CancellationToken);
            await settings.SetScmClassicResumeWatermarkUtcAsync(floorMs, TestContext.Current.CancellationToken);
        }
        var capturedSince = new List<DateTimeOffset?>();
        fixture.Git.As<IScmEventSource>().Setup(x => x.EnumerateReferencesAsync(
                It.IsAny<ScmEventRepository>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new ScmEventReference(fixture.Repository, ScmReferenceKind.Issue, 7) });
        fixture.Git.As<IScmEventSource>().Setup(x => x.ReadEventsAsync(It.IsAny<ScmEventReadRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ScmEventReadRequest request, CancellationToken ct) => capturedSince.Add(request.SinceUtc))
            .Returns((ScmEventReadRequest request, CancellationToken ct) => Task.FromResult(new ScmEventBatch(request, [])));

        await fixture.Services.GetRequiredService<ScmEventMonitoringService>().RunOnceAsync(TestContext.Current.CancellationToken);

        capturedSince.Should().NotBeEmpty("die verknüpfte Issue-Referenz erzeugt Content-Reads");
        capturedSince.Should().OnlyContain(x => x == expectedFloor,
            "fehlende Einzel-Checkpoints fallen nach dem smart→klassisch-Wechsel nicht auf die Vollhistorie zurück");
    }

    /// <summary>Die Notifications-Inbox des separaten Kontos verwendet denselben harten Resume-Floor;
    /// auch sie darf den smarten Verarbeitungszeitraum nicht erneut klassisch lesen.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldUseResumeWatermarkFloor_ForSeparateAccountInbox()
    {
        var time = new TestTimeProvider();
        await using var fixture = new ScmDispatchFixture(time: time);
        await fixture.InitializeAsync();
        await fixture.AddAsync(configured: true);
        var floorMs = time.Now.ToUnixTimeMilliseconds() - 600_000;
        var expectedFloor = DateTimeOffset.FromUnixTimeMilliseconds(floorMs);
        using (var scope = fixture.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetScmProcessingModeAsync(ScmProcessingMode.ClassicMonitoring, TestContext.Current.CancellationToken);
            await settings.SetScmClassicResumeWatermarkUtcAsync(floorMs, TestContext.Current.CancellationToken);
            await settings.SetScmAccountModeAsync(ScmAccountMode.SeparateAccount, TestContext.Current.CancellationToken);
        }
        DateTimeOffset? capturedSince = null;
        fixture.Git.As<IScmNotificationSource>().Setup(x => x.EnumerateNotificationsAsync(
                It.IsAny<string>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .Callback((string host, DateTimeOffset? sinceUtc, CancellationToken ct) => capturedSince = sinceUtc)
            .ReturnsAsync(Array.Empty<ScmNotification>());

        await fixture.Services.GetRequiredService<ScmEventMonitoringService>().RunOnceAsync(TestContext.Current.CancellationToken);

        capturedSince.Should().Be(expectedFloor,
            "die Inbox beginnt nach dem Rückwechsel am Umschaltzeitpunkt statt in der Vollhistorie");
    }

    /// <summary>Im smarten Verarbeitungsmodus endet der klassische Dienst vor jeder Pluginauflösung:
    /// kein Repository-Lookup, keine repository-weite Enumeration, kein Pull-/Inbox-Read und keine
    /// klassische Dispatch-Nachverarbeitung — auch nicht als Verfügbarkeits- oder Ausfall-Fallback.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldNotTouchAnyClassicPullOrInboxPath_WhenSmartModeIsActive()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await fixture.AddAsync(configured: true);
        using (var scope = fixture.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
            await settings.SetScmObservationModeAsync(ScmObservationMode.InboxPull, TestContext.Current.CancellationToken);
        }
        fixture.Git.Invocations.Clear();

        await fixture.Services.GetRequiredService<ScmEventMonitoringService>().RunOnceAsync(TestContext.Current.CancellationToken);

        fixture.Git.As<IScmEventSource>().Verify(x => x.GetEventRepositoryAsync(
            It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Git.As<IScmEventSource>().Verify(x => x.EnumerateReferencesAsync(
            It.IsAny<ScmEventRepository>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Git.As<IScmEventSource>().Verify(x => x.ReadEventsAsync(
            It.IsAny<ScmEventReadRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Git.As<IScmEventSource>().Verify(x => x.ReadIssueAsync(
            It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Git.As<IScmEventSource>().Verify(x => x.ReadPullRequestAsync(
            It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Git.As<IScmNotificationSource>().Verify(x => x.EnumerateNotificationsAsync(
            It.IsAny<string>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.StartSpecs.Should().BeEmpty("die klassische Dispatch-Nachverarbeitung darf im smarten Modus keine Aufgabe starten");
    }
}
