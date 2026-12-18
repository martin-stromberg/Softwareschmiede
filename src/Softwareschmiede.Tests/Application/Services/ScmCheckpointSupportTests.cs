using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.TestSupport;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests des klassischen Wiederanlauf-Watermarks nach einem smart→klassisch-Moduswechsel.</summary>
public sealed class ScmCheckpointSupportTests
{
    /// <summary>Ohne vorhandenen Einzel-Checkpoint darf die repository-weite Enumeration nicht
    /// mit leerem since-Filter die Vollhistorie lesen; der globale Resume-Watermark ist die harte Untergrenze.</summary>
    [Fact]
    public async Task EnumerateRepository_ShouldUseResumeWatermark_WhenNoCheckpointExists()
    {
        var time = new TestTimeProvider();
        await using var fixture = new ScmDispatchFixture(time: time);
        await fixture.InitializeAsync();
        var floorMs = time.Now.ToUnixTimeMilliseconds() - 600_000;
        var expectedFloor = DateTimeOffset.FromUnixTimeMilliseconds(floorMs);
        DateTimeOffset? capturedSince = null;
        fixture.Git.As<IScmEventSource>().Setup(x => x.EnumerateReferencesAsync(
                It.IsAny<ScmEventRepository>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .Callback((ScmEventRepository repository, DateTimeOffset? sinceUtc, CancellationToken ct) => capturedSince = sinceUtc)
            .ReturnsAsync(Array.Empty<ScmEventReference>());

        var handled = false;
        var success = await ScmCheckpointSupport.EnumerateRepositoryAsync(
            fixture.Services.GetRequiredService<IServiceScopeFactory>(), time, TimeSpan.FromMinutes(5),
            fixture.Git.As<IScmEventSource>().Object, fixture.Repository, "test-enumeration", [],
            floorMs, (_, _) =>
            {
                handled = true;
                return Task.CompletedTask;
            }, TestContext.Current.CancellationToken);

        success.Should().BeTrue();
        handled.Should().BeTrue();
        capturedSince.Should().Be(expectedFloor,
            "der erste klassische Lauf nach dem Rückwechsel beginnt am Übergangs-Watermark statt in der Vollhistorie");
    }

    /// <summary>Auch ein älterer Einzel-Checkpoint darf nicht unter den Resume-Watermark zurückfallen;
    /// nach erfolgreicher Enumeration wird der Checkpoint regulär auf den aktuellen Laufzeitpunkt fortgeschrieben.</summary>
    [Fact]
    public async Task EnumerateRepository_ShouldClampOldCheckpointToResumeWatermark()
    {
        var time = new TestTimeProvider();
        await using var fixture = new ScmDispatchFixture(time: time);
        await fixture.InitializeAsync();
        var floorMs = time.Now.ToUnixTimeMilliseconds() - 600_000;
        var expectedFloor = DateTimeOffset.FromUnixTimeMilliseconds(floorMs);
        var oldWatermarkMs = floorMs - 3_600_000;
        var enumerationKey = EnumerationKey(fixture.Repository);
        using (var setupScope = fixture.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.ScmObservationCheckpoints.Add(new ScmObservationCheckpoint
            {
                SourceKey = enumerationKey,
                WatermarkUtc = oldWatermarkMs,
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        DateTimeOffset? capturedSince = null;
        fixture.Git.As<IScmEventSource>().Setup(x => x.EnumerateReferencesAsync(
                It.IsAny<ScmEventRepository>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .Callback((ScmEventRepository repository, DateTimeOffset? sinceUtc, CancellationToken ct) => capturedSince = sinceUtc)
            .ReturnsAsync(Array.Empty<ScmEventReference>());

        var success = await ScmCheckpointSupport.EnumerateRepositoryAsync(
            fixture.Services.GetRequiredService<IServiceScopeFactory>(), time, TimeSpan.FromMinutes(5),
            fixture.Git.As<IScmEventSource>().Object, fixture.Repository, "test-enumeration", [],
            floorMs, (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        success.Should().BeTrue();
        capturedSince.Should().Be(expectedFloor,
            "der zusätzliche Lookback eines alten Checkpoints darf den smarten Verarbeitungszeitraum nicht erneut klassisch lesen");
        using var verifyScope = fixture.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var checkpoint = await verifyDb.ScmObservationCheckpoints.SingleAsync(x => x.SourceKey == enumerationKey, TestContext.Current.CancellationToken);
        checkpoint.WatermarkUtc.Should().Be(time.Now.ToUnixTimeMilliseconds());
        checkpoint.ErrorCode.Should().BeNull();
    }

    private static string EnumerationKey(ScmEventRepository repository)
        => string.Join('/', new[]
        {
            "test-enumeration",
            repository.ProviderPrefix.ToLowerInvariant(),
            repository.Host.ToLowerInvariant(),
            repository.RepositoryId,
        }.Select(Uri.EscapeDataString));
}
