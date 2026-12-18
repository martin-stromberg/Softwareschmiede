using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>
/// Zentrale Mock-Fabrik für die Datenbankpfad-Abhängigkeiten des <c>SettingsViewModel</c>:
/// Ein unconfigurierter <c>Mock.Of&lt;IDatabasePathSwitchService&gt;()</c> liefert eine null-Task
/// und liese jede Speicherung mit einer NullReferenceException fehlschlagen. Die hier erzeugten
/// Mocks beschreiben das neutrale Standardverhalten „kein Wechsel, wirksamer Pfad unverändert",
/// das für die fachlichen Settings-Tests ohne Datenbankpfad-Bezug gilt.
/// </summary>
internal static class DatabasePathSettingsTestMocks
{
    /// <summary>Konfigurationsservice-Mock: Default-Konfiguration (Automatic) und ein beliebiger wirksamer Pfad.</summary>
    internal static IDatabasePathConfigurationService CreateConfigurationService()
    {
        var mock = new Mock<IDatabasePathConfigurationService>();
        mock.Setup(s => s.Load()).Returns(() => new DatabasePathConfiguration());
        mock.Setup(s => s.GetEffectiveDatabasePath()).Returns(@"C:\test\softwareschmiede.db");
        return mock.Object;
    }

    /// <summary>Wechsel-Service-Mock: meldet stets <see cref="DatabasePathSwitchStatus.NoChange"/> — kein Dialog, kein Neustart.</summary>
    internal static IDatabasePathSwitchService CreateSwitchService()
    {
        var mock = new Mock<IDatabasePathSwitchService>();
        mock.Setup(s => s.PrepareSwitchAsync(
                It.IsAny<DatabasePathMode>(),
                It.IsAny<string?>(),
                It.IsAny<Func<Task<DatabaseCopyDecision>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange });
        return mock.Object;
    }
}
