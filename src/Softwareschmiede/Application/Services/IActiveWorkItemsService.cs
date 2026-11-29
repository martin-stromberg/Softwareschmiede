using Softwareschmiede.Domain.Entities;

namespace Softwareschmiede.Application.Services;

/// <summary>Stellt die gemeinsame, unbegrenzte Datenquelle aktiver Aufgaben bereit.</summary>
public interface IActiveWorkItemsService
{
    /// <summary>Gibt alle aktiven Aufgaben zurueck — gemeinsame, unbegrenzte Quelle fuer die
    /// Seitenleisten-/Dashboard-Anzeige, <c>RunningAutomationsCount</c> (Auto-Shutdown, Snapshot)
    /// und <c>CliUpdateSafetyService</c>. Kein Mengenlimit, damit Anzeige- und Zaehlmenge nicht divergieren.</summary>
    /// <param name="ct">Token zum Abbrechen der Operation.</param>
    /// <returns>Alle aktiven Aufgaben.</returns>
    Task<List<WorkItem>> GetActiveWorkItemsAsync(CancellationToken ct = default);
}
