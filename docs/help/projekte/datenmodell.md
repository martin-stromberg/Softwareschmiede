# Projekte — Datenmodell

## Entitäten

### `Project`

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | `Guid` | Primärschlüssel |
| `Name` | `string` | Anzeigename |
| `Description` | `string?` | Optionale Beschreibung |
| `CreatedAt` | `DateTimeOffset` | Anlagezeitpunkt |
| `Status` | `ProjectStatus` | `Active` oder `Archived` |
| `OrchestrationSessionId` | `string?` | Kennung der Orchestrierungssession (max. 128 Zeichen) |
| `OrchestrationPrompt` | `string?` | Projektbezogener Orchestrierungs-Prompt (max. 64 KiB UTF-8; `null` = kein zusätzlicher Prompt) |
| `OrchestrationPaused` | `bool` | Projektbezogener Pausenschalter der Orchestrierung |
| `Repositories` | `List<GitRepository>` | Zugeordnete Repositories |
| `WorkItems` | `List<WorkItem>` | Zugeordnete Aufgaben |

### `GitRepository`

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | `Guid` | Primärschlüssel |
| `ProjectId` | `Guid` | FK → Projekt |
| `PluginTyp` | `string` | Plugin-Prefix, z.B. `GitHub` |
| `RepositoryUrl` | `string` | Klonbare URL |
| `RepositoryName` | `string` | Anzeigename |
| `Active` | `bool` | Ob das Repository aktiv verwendet wird |
| `CanonicalAddress` | `string?` | Kanonischer Eindeutigkeitsschlüssel (`{pluginFamilie}|{host/pfad}`, kleingeschrieben); gefilterter eindeutiger Index, siehe [Repository-Eindeutigkeit](repository-eindeutigkeit.md) |
| `UniquenessConflict` | `bool` | Kennzeichnet eine historische Mehrfachzuordnung aus Altbeständen (sichtbar/auflösbar, vom Eindeutigkeitsindex ausgenommen) |
| `StartKonfiguration` | `RepositoryStartKonfiguration?` | Optionales Startskript |

### `RepositoryStartKonfiguration`

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | `Guid` | Primärschlüssel |
| `GitRepositoryId` | `Guid` | FK → GitRepository |
| `StartScriptRelativePath` | `string` | Relativer Pfad zum Startskript im Repository (z.B. `scripts/setup.sh`, `npm install`) |
| `WorkingDirectoryRelativePath` | `string?` | Optionaler relativer Pfad zum Arbeitsverzeichnis innerhalb des Repositories; `null` = Repository-Root |
| `Active` | `bool` | Ob die Startkonfiguration aktiv verwendet wird |

### `OrchestrationPrompt` (global)

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | `Guid` | Primärschlüssel |
| `Key` | `string` | Eindeutiger Schlüssel (Singleton) |
| `PromptText` | `string` | Globaler Orchestrierungs-Prompt (max. 64 KiB UTF-8) — eigene Entität, niemals `AppSetting.Value` |
| `TextSha256` | `string?` | SHA-256 des Textinhalts |
| `UpdatedUtc` | `DateTimeOffset` | Änderungszeitpunkt |

### `ProjectOrchestrationEvent`

Durabler projektbezogener Ereignisspeicher: `EventKey` (deduplizierend je Projekt), `LocalSequence` (je Projekt strikt monoton/lückenlos, zusammengesetzter Eindeutigkeitsindex), `ServerSequence` (Herkunfts-/Korrelationsfeld), `NormalizedPayload`/`RawPayload` mit `RawPayloadTruncated` und `RawPayloadSha256` (Hash der vollständigen Originalpayload vor der 256-KiB-Trunkierung), `Status` (Batch-Lifecycle) mit `BatchId` und Zeitstempeln. Details: [Repository-Eindeutigkeit](repository-eindeutigkeit.md).

### `ProjectOrchestrationAuditEntry`

Projektbezogener Audit-Eintrag orchestrierter Werkzeugaufrufe mit Pflichtfeldern `CanonicalRepositoryAddress` (indiziert), `ToolName`, `Outcome`, `CorrelationId`, `TimestampUtc` sowie optional `SessionId`/`CliRunId`/`BatchId`/`RequestId` (max. 128 Zeichen) und redigierten Parametern. Audit-Einträge werden 90 Tage aufbewahrt.

### `ProjectOrchestrationProcessedEventMarker`

Inhaltsfreier Wiederholungsschutz nach Ablauf der 30-tägigen Aufbewahrung abgeschlossener Orchestrierungsereignisse. Der Marker enthält ausschließlich `ProjectId`, `EventKey`, `DeliveryId`, `ServerSequence` und `IngestedUtc`; Normalized-/Rohpayload und Sessioninhalte werden physisch gelöscht. Weitere Betriebsgrenzen: [Orchestrierung — Betrieb und Aufbewahrung](orchestrierung-betrieb.md).

## Beziehungen

```mermaid
erDiagram
    Project {
        Guid Id
        string Name
        string Description
        DateTimeOffset CreatedAt
        ProjektStatus Status
    }
    GitRepository {
        Guid Id
        Guid ProjectId
        string PluginTyp
        string RepositoryUrl
        string RepositoryName
        bool Aktiv
    }
    RepositoryStartKonfiguration {
        Guid Id
        Guid GitRepositoryId
        string StartScriptRelativePath
        string WorkingDirectoryRelativePath
        bool Aktiv
    }
    Project ||--o{ GitRepository : "hat"
    GitRepository ||--o| RepositoryStartKonfiguration : "hat"
```
