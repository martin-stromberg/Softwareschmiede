using FluentAssertions;
using Softwareschmiede.StatusServer.Tests.TestSupport;
using Softwareschmiede.StatusServer.Update;

namespace Softwareschmiede.StatusServer.Tests.Update;

/// <summary>Tests des persistenten Installations-Rate-Limits des Update-Triggers (W3):
/// rollierendes Stundenfenster, Begrenzung auf <see cref="UpdateTriggerRateLimiter.MaxInstallStartsPerHour"/>
/// und persistente Verzeichnung (überlebt den durch die Installation ausgelösten Neustart).</summary>
public sealed class UpdateTriggerRateLimiterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Bis zur Höchstzahl sind Installationsauslösungen zulässig; die
    /// (<see cref="UpdateTriggerRateLimiter.MaxInstallStartsPerHour"/>+1)-te innerhalb
    /// derselben Stunde wird verweigert.</summary>
    [Fact]
    public async Task RateLimitAllowsUpToMaxInstallsPerHourThenRejects()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var sut = new UpdateTriggerRateLimiter(testDb.Context, time);

        for (var i = 0; i < UpdateTriggerRateLimiter.MaxInstallStartsPerHour; i++)
        {
            (await sut.IsInstallStartAllowedAsync(ct)).Should().BeTrue($"Auslösung {i + 1} muss zulässig sein");
            await sut.RecordInstallStartAsync(ct);
        }

        (await sut.CountRecentInstallStartsAsync(ct)).Should().Be(UpdateTriggerRateLimiter.MaxInstallStartsPerHour);
        (await sut.IsInstallStartAllowedAsync(ct)).Should().BeFalse("die Höchstzahl der Stunde ist erreicht");
    }

    /// <summary>Auslösungen außerhalb des rollierenden Fensters zählen nicht mehr —
    /// nach einer Stunde ist die Begrenzung wieder frei; abgelaufene Zeitstempel
    /// werden bei der nächsten Verzeichnung abgeschnitten.</summary>
    [Fact]
    public async Task RateLimitWindowSlidesAndPrunesExpiredEntries()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);
        var sut = new UpdateTriggerRateLimiter(testDb.Context, time);

        for (var i = 0; i < UpdateTriggerRateLimiter.MaxInstallStartsPerHour; i++)
            await sut.RecordInstallStartAsync(ct);
        (await sut.IsInstallStartAllowedAsync(ct)).Should().BeFalse();

        time.Advance(TimeSpan.FromMinutes(59));
        (await sut.IsInstallStartAllowedAsync(ct)).Should().BeFalse("innerhalb der Stunde bleibt die Sperre bestehen");

        time.Advance(TimeSpan.FromMinutes(2));
        (await sut.IsInstallStartAllowedAsync(ct)).Should().BeTrue("nach Ablauf des Fensters ist die Begrenzung wieder frei");
    }

    /// <summary>Die Verzeichnung liegt in der Datenbank, nicht im Prozessgedächtnis:
    /// Eine neue Instanz des Begrenzers (prozessualer „Neustart") sieht dieselben
    /// Auslösungen — genau der Neustart-Fall, den das Rate-Limit absichern soll.</summary>
    [Fact]
    public async Task RateLimitStateSurvivesReconstruction()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var time = new MutableTimeProvider(Now);

        for (var i = 0; i < UpdateTriggerRateLimiter.MaxInstallStartsPerHour; i++)
            await new UpdateTriggerRateLimiter(testDb.Context, time).RecordInstallStartAsync(ct);

        // Frische Instanz wie nach einem Prozessneustart.
        var restarted = new UpdateTriggerRateLimiter(testDb.Context, time);
        (await restarted.CountRecentInstallStartsAsync(ct)).Should().Be(UpdateTriggerRateLimiter.MaxInstallStartsPerHour);
        (await restarted.IsInstallStartAllowedAsync(ct)).Should().BeFalse(
            "der installationsbedingte Neustart darf den Zähler nicht zurücksetzen");
    }
}
