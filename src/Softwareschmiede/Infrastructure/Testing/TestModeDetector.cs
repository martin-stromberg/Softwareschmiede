using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Infrastructure.Testing;

/// <summary>
/// Zentrale Erkennung des Testmodus. Der Testmodus ist aktiv, wenn entweder die entkoppelte
/// Testmodus-Variable <c>SOFTWARESCHMIEDE_TEST_MODE</c> oder die Test-Datenbankpfad-Variable
/// <c>SOFTWARESCHMIEDE_TEST_DB_PATH</c> gesetzt ist. Er aktiviert die seiteneffekt-abschirmenden
/// Produktivverdrahtungen (Recording-IProcessStarter/ISystemShutdownService,
/// Plugin-Ladebeschränkung, Pipe-Terminal-Backend) — ohne zwingend den Datenbankpfad zu beeinflussen.
/// </summary>
public static class TestModeDetector
{
    /// <summary>Name der entkoppelten Testmodus-Umgebungsvariable.</summary>
    public const string TestModeVariable = "SOFTWARESCHMIEDE_TEST_MODE";

    /// <summary>
    /// Ermittelt, ob der Testmodus aktiv ist: true bei gesetzter
    /// <c>SOFTWARESCHMIEDE_TEST_MODE</c> oder <c>SOFTWARESCHMIEDE_TEST_DB_PATH</c>.
    /// </summary>
    public static bool IsTestMode()
        => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TestModeVariable))
           || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TerminalSessionService.TestDatabasePathVariable));
}
