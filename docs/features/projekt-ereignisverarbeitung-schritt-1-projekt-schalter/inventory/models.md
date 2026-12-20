# Datenmodell — Bestandsaufnahme

## `Project`
Datei: `src/Softwareschmiede/Domain/Entities/Project.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Eindeutige ID |
| `Name` | `string` | Name |
| `Description` | `string?` | Optionale Beschreibung |
| `CreatedAt` | `DateTimeOffset` | Erstellungszeitpunkt |
| `Status` | `ProjectStatus` | Aktiv/Archiviert |
| `OrchestrationSessionId` | `string?` | Persistierte SessionId der Orchestrierungs-Session |
| `OrchestrationSessionPluginId` | `string?` | Plugin-Bindung der persistierten Session |
| `OrchestrationPrompt` | `string?` | Projektbezogener Orchestrierungs-Prompt |
| `OrchestrationPaused` | `bool` | Projektbezogene Pause (unterbindet neue Zustellungen, nicht die Aufnahme) |
| `OrchestrationPausedUntilUtc` | `DateTimeOffset?` | Optionaler Endzeitpunkt einer befristeten Pause |
| `OrchestrationTransitionState` | `ProjectOrchestrationTransitionState` | Übergangszustand beim Moduswechsel |
| `Repositories` | `List<GitRepository>` | Zugeordnete Git-Repositories |
| `WorkItems` | `List<WorkItem>` | Aufgaben des Projekts |

Kein Feld für eine projektbezogene Aktivierung der smarten Orchestrierung vorhanden.

## `ProjectOrchestrationAuditEntry`
Datei: `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationAuditEntry.cs` (relevante Felder)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `ProjectId` | `Guid` | Pflichtfeld, indiziert |
| `CanonicalRepositoryAddress` | `string` | Pflichtfeld — normalisierte Repository-Korrelation |
| `ToolName` | `string` | Pflichtfeld — Name des Werkzeugs/der Aktion |
| `Outcome` | `string` | Pflichtfeld — z. B. `rejected` bei der Absender-Policy |
| `ErrorCode` | `string?` | Grund/Diagnose (bei der Policy-Verwerfung auf 200 Zeichen gekürzt) |
| `CorrelationId` | `string` | Pflichtfeld — technische Korrelations-ID |

Die Audit-Einträge werden in der Projekt-Detailseite in der Liste `OrchestrationAuditList` angezeigt — ein Ablehnungseintrag ist damit ohne weitere UI-Arbeit anwendersichtbar.

## `GitRepository` (relevante Felder für die Zuordnung)
Datei: `src/Softwareschmiede/Domain/Entities/GitRepository.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `ProjectId` | `Guid` | Zugeordnetes Projekt |
| `Active` | `bool` | Nur aktive Repositories werden bei der Ingestion berücksichtigt |
| `RepositoryUrl` | `string?` | Grundlage des kanonischen Alias `Owner/Name` |
| `UniquenessConflict` | `bool` | Konfliktmarke einer unaufgelösten Mehrfachzuordnung |
| `CanonicalAddress` | `string?` | Kanonische Adresse für die Audit-Korrelation |

## Persistenz / Migrationen

- SQLite über EF Core; Konfiguration in `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs`; Migrationen unter `src/Softwareschmiede/Migrations/` (bisherige Orchestrierungsfelder z. B. in `20261213053406_AddOrchestrationDataFoundations.cs`, `20261216202100_AddOrchestrationSessionPluginId.cs`).
- Migrationsnamen folgen dem Schema `<Zeitstempel>_<Beschreibung>`, erzeugt über `dotnet ef migrations add` (Projektdatei `src/Softwareschmiede/Softwareschmiede.csproj`; Startup-Projekt-Konfiguration ist in den bisherigen Migrationen dokumentiert).
