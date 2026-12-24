using System.Globalization;
using System.Runtime.CompilerServices;

namespace Softwareschmiede.Tests;

/// <summary>Assembly-weite Kulturfestlegung der Testausführung. Die produktiven UI-Texte
/// sind seit der resx-Lokalisierung (UiStrings) kulturabhängig: Die neutralen Ressourcen
/// sind deutsch, die en-Satelliten greifen auf englischsprachigen Laufzeitumgebungen —
/// insbesondere auf den en-US-CI-Runnern. Die bestehende Suite ist durchgehend mit
/// deutschsprachigen Erwartungen formuliert und auf deutschsprachigen Entwicklungsmaschinen
/// grün; sie wird daher hier deterministisch auf die deutsche Kultur festgelegt, statt
/// implizit der Maschinenkultur des jeweiligen Runners zu folgen.
///
/// Die Festlegung über <see cref="CultureInfo.DefaultThreadCurrentCulture"/> und
/// <see cref="CultureInfo.DefaultThreadCurrentUICulture"/> wirkt auf alle nach der
/// Initialisierung gestarteten Threads (Test- und Dispatcher-Threads); weil die Suite
/// ohnehin nicht parallelisiert läuft, greift sie für jede Testausführung vollständig.
///
/// Diagnose-Schalter: Die Umgebungsvariable <c>SOFTWARESCHMIEDE_TEST_CULTURE</c> erlaubt
/// eine abweichende Kultur (z. B. <c>en-US</c>), um die Bedingungen eines
/// englischsprachigen CI-Runners lokal zu simulieren und die Kulturabhängigkeit
/// einzelner Tests nachzuweisen. Ohne gesetzte Variable gilt immer <c>de-DE</c>.</summary>
internal static class TestCultureInitializer
{
    /// <summary>Name der Umgebungsvariablen, mit der die Testkultur für
    /// Diagnosezwecke überschrieben werden kann.</summary>
    public const string OverrideEnvironmentVariable = "SOFTWARESCHMIEDE_TEST_CULTURE";

    [ModuleInitializer]
    internal static void Initialize()
    {
        var cultureName = Environment.GetEnvironmentVariable(OverrideEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(cultureName))
            cultureName = "de-DE";

        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
