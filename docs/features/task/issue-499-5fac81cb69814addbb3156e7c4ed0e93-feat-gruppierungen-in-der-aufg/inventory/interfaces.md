# Interfaces

## `IActiveWorkItemsService`
Datei: `src/Softwareschmiede/Application/Services/IActiveWorkItemsService.cs` (implementiert von `WorkItemService`)

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `GetActiveWorkItemsAsync` | `CancellationToken ct = default` | `Task<List<WorkItem>>` | Gemeinsame, **unbegrenzte** Quelle aktiver Aufgaben (`Gestartet`/`Wartend`) für Anzeige (Seitenleiste + Dashboard) und `RunningAutomationsCount`/`CliUpdateSafetyService`. |

## `IPluginManager`
Datei: `src/Softwareschmiede/Domain/Interfaces/IPluginManager.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `GetSourceCodeManagementPlugins` | – | `IReadOnlyList<IGitPlugin>` | Geladene SCM-Plugins (für `ResolvePlugin(PluginType.SourceCodeManagement, …)`). |
| `GetDevelopmentAutomationPlugins` | – | `IReadOnlyList<IAiPlugin>` | Geladene KI-Plugins — Auflösung des `AiPluginPrefix` zum Gruppen-Anzeigenamen. |
| `GetDefaultSourceCodeManagementPlugin` | – | `IGitPlugin` | Standard-SCM-Plugin. |
| `GetDefaultDevelopmentAutomationPlugin` | – | `IAiPlugin` | Priorisiertes KI-Plugin. |
| `GetIdePlugins` | – | `IReadOnlyList<IIdePlugin>` | Geladene IDE-Plugins. |
| `GetDefaultIdePlugin` | – | `IIdePlugin` | Standard-IDE-Plugin. |

## `IPlugin` (relevante Member; `IGitPlugin`/`IAiPlugin` erben)
Datei: `src/Softwareschmiede.Plugin.Contracts/` (`IPlugin.cs`)

| Member | Typ | Zweck |
|--------|-----|-------|
| `PluginPrefix` | `string` | Technischer Prefix — Vergleichsschlüssel in `ResolvePlugin` (`OrdinalIgnoreCase`); Kandidat für stabile Gruppenschlüssel im KI-Modus. |
| `PluginName` | `string` | Anzeigename — liefert `AiPluginName`/`AiGroupName`. |
| `PluginSymbol` | `string` (Default-Interface-Member) | Unicode-Glyph; `null`-Fallback auf `IPlugin.FallbackSymbol` in `ResolvePlugin`. |
| `FallbackSymbol` | `const string = "◻"` | Fallback-Glyph für nicht auflösbare Prefixe. |

## `IRunningAutomationStatusSource`
Datei: `src/Softwareschmiede/Domain/Interfaces/IRunningAutomationStatusSource.cs` (implementiert von `AiExecutionService`)

| Methode / Event | Parameter | Rückgabewert | Zweck |
|-----------------|-----------|--------------|-------|
| `RunningCountChanged` | – | `event Action<int,int>?` | Löst den 5-s-unabhängigen Refresh der Liste aus (`OnRunningCountChanged` → `RefreshActiveWorkItemsInBackground`). |
| `GetRunningCount` | – | `int` | Anzahl laufender Automatisierungen. |
| `IsRunning` | `Guid workItemId` | `bool` | Ob für die Aufgabe eine Automatisierung läuft. |
| `GetLiveRunStatus` | `Guid workItemId` | `WorkItemRunStatus?` | Live-Substatus — Eingang der `Priority`-Klassifikation in `MapActiveWorkItemPanelItem`. |

**Befund:** Es existiert kein Interface, das einen Gruppen-Zugeklappt-Zustand beschreibt — der Zustand ist heute schlicht nicht vorhanden.
