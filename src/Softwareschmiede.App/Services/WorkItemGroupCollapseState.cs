using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.App.Services;

/// <summary>
/// In-memory-Halter des Zugeklappt-Zustands der Aufgabenlisten-Gruppen einer Ansicht:
/// je <see cref="WorkItemListMode"/> die Menge der stabilen Gruppenschlüssel
/// (z. B. <c>repo:{GitRepositoryId}</c>, <c>ai:{Prefix}</c>, <c>kind:{EnumName}</c>).
/// Gruppen ohne gespeicherten Zustand gelten als aufgeklappt; Schlüssel nicht mehr
/// existierender Gruppen werden mitgeführt, damit eine wiederkehrende Gruppe ihre
/// Nutzerentscheidung zurückerhält (kein Cleanup).
/// </summary>
public sealed class WorkItemGroupCollapseState
{
    private readonly Dictionary<WorkItemListMode, HashSet<string>> _collapsedKeys = new();

    /// <summary>Gibt an, ob die Gruppe <paramref name="key"/> im Modus <paramref name="mode"/> zugeklappt ist (Default: aufgeklappt).</summary>
    /// <param name="mode">Der Gruppierungsmodus.</param>
    /// <param name="key">Der stabile Gruppenschlüssel.</param>
    /// <returns><see langword="true"/>, wenn die Gruppe zugeklappt ist.</returns>
    public bool IsCollapsed(WorkItemListMode mode, string key)
        => _collapsedKeys.TryGetValue(mode, out var keys) && keys.Contains(key);

    /// <summary>Setzt den Zugeklappt-Zustand einer Gruppe.</summary>
    /// <param name="mode">Der Gruppierungsmodus.</param>
    /// <param name="key">Der stabile Gruppenschlüssel.</param>
    /// <param name="collapsed"><see langword="true"/> für zugeklappt, <see langword="false"/> für aufgeklappt.</param>
    /// <returns><see langword="true"/>, wenn sich der Zustand effektiv geändert hat.</returns>
    public bool SetCollapsed(WorkItemListMode mode, string key, bool collapsed)
    {
        if (collapsed)
        {
            if (!_collapsedKeys.TryGetValue(mode, out var keys))
            {
                keys = new HashSet<string>(StringComparer.Ordinal);
                _collapsedKeys[mode] = keys;
            }

            return keys.Add(key);
        }

        return _collapsedKeys.TryGetValue(mode, out var existing) && existing.Remove(key);
    }

    /// <summary>Liefert eine schreibgeschützte Momentaufnahme des Zustands für die Serialisierung.</summary>
    /// <returns>Die zugeklappten Schlüssel je Modus.</returns>
    public IReadOnlyDictionary<WorkItemListMode, IReadOnlyCollection<string>> Snapshot()
        => _collapsedKeys.ToDictionary(
            p => p.Key,
            p => (IReadOnlyCollection<string>)p.Value.OrderBy(k => k, StringComparer.Ordinal).ToArray());
}
