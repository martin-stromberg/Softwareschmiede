using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests für <see cref="DatabasePathConfigurationService.GetEffectiveDatabasePath"/> —
/// die Anzeige des wirksamen Pfads muss die Prozessrealität abbilden, nicht die Zielkonfiguration.</summary>
public sealed class DatabasePathConfigurationServiceTests : IDisposable
{
    /// <summary>Setzt die statische Prozessrealitäts-Seam vor jedem Test zurück.</summary>
    public DatabasePathConfigurationServiceTests() => ActiveDatabasePath.Reset();

    /// <inheritdoc/>
    public void Dispose() => ActiveDatabasePath.Reset();

    /// <summary>Gesetzte Prozessrealität hat Vorrang: Ein persistierter, noch nicht neu gestarteter
    /// Wechsel darf nicht als „aktuell wirksam" angezeigt werden — der laufende Prozess nutzt
    /// weiterhin den beim Start gebundenen Pfad.</summary>
    [Fact]
    public void GetEffectiveDatabasePath_ShouldReturnActiveProcessPath_WhenSet()
    {
        var activePath = Path.Combine(Path.GetTempPath(), "aktiv-prozessrealitaet.db");
        ActiveDatabasePath.Set(activePath);

        new DatabasePathConfigurationService().GetEffectiveDatabasePath().Should().Be(activePath);
    }

    /// <summary>Ohne gesetzte Prozessrealität (vor dem Host-Aufbau bzw. in Tests) bleibt die
    /// Auflösung aus der persistierten Konfiguration der Fallback.</summary>
    [Fact]
    public void GetEffectiveDatabasePath_ShouldFallBackToConfigurationResolution_WhenActivePathUnset()
    {
        ActiveDatabasePath.Current.Should().BeNull("Vorbedingung des Tests: keine Prozessrealität gesetzt");

        // Isolation von der realen Bootstrap-Konfiguration des Ausführungsrechners: auf eine
        // garantiert nicht existente Datei zeigen → Automatic-Fallback ohne Custom-Pfad.
        var previousOverride = Environment.GetEnvironmentVariable(DatabasePathConfigurationStore.BootstrapConfigPathOverrideVariable);
        Environment.SetEnvironmentVariable(
            DatabasePathConfigurationStore.BootstrapConfigPathOverrideVariable,
            Path.Combine(Path.GetTempPath(), "sws-test-isolation-" + Guid.NewGuid().ToString("N"), "config.json"));
        try
        {
            var resolved = new DatabasePathConfigurationService().GetEffectiveDatabasePath();

            resolved.Should().NotBeNullOrEmpty().And.EndWith("softwareschmiede.db");
        }
        finally
        {
            Environment.SetEnvironmentVariable(DatabasePathConfigurationStore.BootstrapConfigPathOverrideVariable, previousOverride);
        }
    }

    /// <summary>Der Setter verwehrt leere Pfade — die Prozessrealität ist niemals leer.</summary>
    [Fact]
    public void Set_ShouldRejectEmptyPath()
    {
        var act = () => ActiveDatabasePath.Set("  ");

        act.Should().Throw<ArgumentException>();
    }
}
