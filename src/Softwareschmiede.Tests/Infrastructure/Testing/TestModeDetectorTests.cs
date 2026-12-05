using FluentAssertions;
using Softwareschmiede.Infrastructure.Terminal;
using Softwareschmiede.Infrastructure.Testing;

namespace Softwareschmiede.Tests.Infrastructure.Testing;

/// <summary>Tests für <see cref="TestModeDetector"/>.</summary>
public sealed class TestModeDetectorTests : IDisposable
{
    private readonly string? _previousTestMode = Environment.GetEnvironmentVariable(TestModeDetector.TestModeVariable);
    private readonly string? _previousTestDbPath = Environment.GetEnvironmentVariable(TerminalSessionService.TestDatabasePathVariable);

    /// <inheritdoc/>
    public void Dispose()
    {
        Environment.SetEnvironmentVariable(TestModeDetector.TestModeVariable, _previousTestMode);
        Environment.SetEnvironmentVariable(TerminalSessionService.TestDatabasePathVariable, _previousTestDbPath);
    }

    /// <summary>Testmodus aktiv bei gesetzter Testmodus-Variable (auch ohne DB-Pfad-Variable).</summary>
    [Fact]
    public void IsTestMode_ShouldBeTrue_WhenTestModeVariableSet()
    {
        Environment.SetEnvironmentVariable(TestModeDetector.TestModeVariable, "1");
        Environment.SetEnvironmentVariable(TerminalSessionService.TestDatabasePathVariable, null);

        TestModeDetector.IsTestMode().Should().BeTrue();
    }

    /// <summary>Testmodus aktiv bei gesetzter DB-Pfad-Variable (bisheriges Verhalten unverändert).</summary>
    [Fact]
    public void IsTestMode_ShouldBeTrue_WhenTestDbPathSet()
    {
        Environment.SetEnvironmentVariable(TestModeDetector.TestModeVariable, null);
        Environment.SetEnvironmentVariable(TerminalSessionService.TestDatabasePathVariable, @"C:\irgendein\test.db");

        TestModeDetector.IsTestMode().Should().BeTrue();
    }

    /// <summary>Ohne beide Variablen ist der Testmodus nicht aktiv (produktiv).</summary>
    [Fact]
    public void IsTestMode_ShouldBeFalse_WhenNeitherVariableSet()
    {
        Environment.SetEnvironmentVariable(TestModeDetector.TestModeVariable, null);
        Environment.SetEnvironmentVariable(TerminalSessionService.TestDatabasePathVariable, null);

        TestModeDetector.IsTestMode().Should().BeFalse();
    }
}
