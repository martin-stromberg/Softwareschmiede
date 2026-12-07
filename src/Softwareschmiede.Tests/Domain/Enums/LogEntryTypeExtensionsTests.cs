using FluentAssertions;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.Domain.Enums;

/// <summary>Tests für <see cref="LogEntryTypeExtensions.ToDisplayText"/>.</summary>
public sealed class LogEntryTypeExtensionsTests
{
    /// <summary>Die deutschen Anzeigetexte entsprechen den historischen Enum-Namen vor der
    /// Codesprache-Umstellung (Issue #5) — sie sind zugleich die Legacy-DB-Strings und die
    /// Erwartung der E2E-Automation-Namen („LogKind-GitAktion“ etc.) in der Info-Ansicht.</summary>
    [Theory]
    [InlineData(LogEntryType.Prompt, "Prompt")]
    [InlineData(LogEntryType.AiResponse, "KiAntwort")]
    [InlineData(LogEntryType.StatusTransition, "StatusUebergang")]
    [InlineData(LogEntryType.TestResult, "TestErgebnis")]
    [InlineData(LogEntryType.GitAction, "GitAktion")]
    [InlineData(LogEntryType.CliOutput, "CliOutput")]
    [InlineData(LogEntryType.RateLimit, "RateLimit")]
    [InlineData(LogEntryType.SystemMessage, "SystemMeldung")]
    public void ToDisplayText_ReturnsGermanLegacyNames(LogEntryType type, string expected)
    {
        type.ToDisplayText().Should().Be(expected);
    }

    /// <summary>Jeder Enum-Wert hat einen nicht-leeren Anzeigetext.</summary>
    [Fact]
    public void ToDisplayText_AllValuesNonEmpty()
    {
        foreach (var type in Enum.GetValues<LogEntryType>())
            type.ToDisplayText().Should().NotBeNullOrWhiteSpace();
    }
}
