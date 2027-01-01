using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Kompatibilitäts- und Persistenztests des globalen SCM-Verarbeitungsmodus.</summary>
public sealed class AppSettingServiceProcessingModeTests
{
    /// <summary>Der fehlende produktive Moduswert ist klassisch; der interne Schritt-6-Schalter
    /// wirkt nur als einmalige Legacy-Interpretation, solange noch kein expliziter Modus existiert.</summary>
    [Fact]
    public async Task ProcessingMode_ShouldDefaultClassic_AndUseInternalSwitchOnlyAsLegacyFallback()
    {
        using var db = TestDbContextFactory.Create();
        var sut = new AppSettingService(db, NullLogger<AppSettingService>.Instance);

        (await sut.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring);

        await sut.SetSmartOrchestrationInternalEnabledAsync(true, TestContext.Current.CancellationToken);
        (await sut.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.SmartOrchestration,
                "interne Alt-/Teststände ohne produktiven Moduswert bleiben einmalig kompatibel");

        await sut.SetScmProcessingModeAsync(ScmProcessingMode.ClassicMonitoring, TestContext.Current.CancellationToken);
        (await sut.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring,
                "nach dem ersten expliziten Speichern ist der produktive Schlüssel allein führend");
    }

    /// <summary>Explizit persistierte Werte werden exakt gelesen; unbekannte oder korrupte Werte
    /// fallen fail-closed auf klassisch zurück.</summary>
    [Fact]
    public async Task ProcessingMode_ShouldRoundtripExplicitValues_AndTreatUnknownAsClassic()
    {
        using var db = TestDbContextFactory.Create();
        var sut = new AppSettingService(db, NullLogger<AppSettingService>.Instance);

        await sut.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        (await sut.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.SmartOrchestration);

        await sut.SetScmProcessingModeAsync(ScmProcessingMode.ClassicMonitoring, TestContext.Current.CancellationToken);
        (await sut.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring);

        await sut.SetSettingAsync(AppSettingService.ScmProcessingModeKey, "99", TestContext.Current.CancellationToken);
        (await sut.GetScmProcessingModeAsync(TestContext.Current.CancellationToken))
            .Should().Be(ScmProcessingMode.ClassicMonitoring);
    }
}
