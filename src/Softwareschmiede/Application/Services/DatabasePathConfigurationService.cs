using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Application.Services;

/// <summary>Implementierung von <see cref="IDatabasePathConfigurationService"/> — delegiert auf
/// <see cref="DatabasePathConfigurationStore"/> und <see cref="DatabasePathResolver"/>.</summary>
public sealed class DatabasePathConfigurationService : IDatabasePathConfigurationService
{
    /// <inheritdoc/>
    public DatabasePathConfiguration Load()
        => DatabasePathConfigurationStore.Load();

    /// <inheritdoc/>
    public void Save(DatabasePathConfiguration configuration)
        => DatabasePathConfigurationStore.Save(configuration);

    /// <inheritdoc/>
    public string GetEffectiveDatabasePath()
        // Prozessrealität vor Konfigurationszustand: Solange ein gespeicherter Wechsel noch nicht
        // durch einen Neustart wirksam ist, nutzt die laufende Instanz weiterhin den bisherigen
        // Pfad — die Anzeige des „wirksamen Pfads" muss diese Realität abbilden, nicht das Ziel.
        => ActiveDatabasePath.Current ?? DatabasePathResolver.ResolvePath(
            AppContext.BaseDirectory,
            Environment.GetEnvironmentVariable(TerminalSessionService.TestDatabasePathVariable),
            DatabasePathConfigurationStore.Load());
}
