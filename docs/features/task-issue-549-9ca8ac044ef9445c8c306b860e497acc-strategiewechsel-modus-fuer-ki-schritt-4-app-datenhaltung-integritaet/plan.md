# Umsetzungsplan – Schritt 4: Datenhaltungs- und Integritätsgrundlagen der App

Basisbranch: `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki`

## Scope-Klärung

**Verarbeitungseinheit:** Persistenzschema (EF Core/SQLite), Anwendungsservices der Projekt-/Repository-Verwaltung, projektbezogene Orchestrierungsdaten.
**Auslöser:** Projekt-/Repository-Anlage und -Import in der UI; App-Startup (Migration + Backfill); Service-Aufrufe der späteren Orchestrierung (Schritte 5/6, hier nur die Datenhaltungsgrundlage).
**Wirkung:** Eindeutige Repository-Zuordnung mit verständlicher Ablehnung; konfliktsichtbare Altbestände; durable projektbezogene Orchestrierungsdaten.
**Scope-Ausschlüsse (bestätigt durch Projektplan):** Kein MCP-Server (Schritt 5), keine produktive Session (Schritt 6), kein Modus-Schalter (Schritt 7), keine Orchestrierungs-Bedien-UI (Schritt 8). Die Orchestrierungs-Prompts/Pause werden in diesem Schritt als persistierte, service-seitig les-/schreibbare Daten gelegt — eine komfortable Orchestrierungs-Bedienoberfläche ist Schritt 8. Verbindlich in diesem Schritt sind nur die verständliche UI-Ablehnung doppelter Zuordnung und die Konfliktsichtbarkeit in der Projekt-UI.

## Entwurf

### 1. Schema-Änderungen (eine EF-Core-Migration `AddOrchestrationDataFoundations`)

**`GitRepository` (Tabelle unverändert, Legacy-Pinning):**
- `CanonicalAddress` TEXT NULL (max 1024) — kanonischer Schlüssel `{pluginFamily}|{kanonischer-alias}` (kleingeschrieben).
- `UniquenessConflict` bool, Default false.
- Gefilterter Unique-Index `UX_GitRepositories_CanonicalAddress` auf `CanonicalAddress` mit Filter `[CanonicalAddress] IS NOT NULL AND [UniquenessConflict] = 0`; zusätzlich nicht-eindeutiger Lookup-Index auf `CanonicalAddress` (Lookup auch über konfliktmarkierte Zeilen).

**`Project`:** `OrchestrationSessionId` TEXT NULL (max 128), `OrchestrationPrompt` TEXT NULL (unbegrenzt), `OrchestrationPaused` bool Default false.

**Neue Tabelle `OrchestrationPrompts`** (globaler Prompt nach PromptTemplate-Muster): `Id` Guid PK, `Key` TEXT(200) eindeutig (Singleton-Schlüssel `global`), `PromptText` TEXT nicht NULL unbegrenzt (leer erlaubt), `TextSha256` TEXT(64) NULL, `UpdatedUtc` Unix-Millis.

**Neue Tabelle `ProjectOrchestrationEvents`:** `Id` Guid PK; `ProjectId` Guid FK-Cascade, indexiert; `LocalSequence` long — Unique-Index `(ProjectId, LocalSequence)`; `ServerSequence` long NULL (Herkunfts-/Korrelationsfeld); `EventKey` TEXT(700) — Unique-Index `(ProjectId, EventKey)` (Dedup); `EventType` TEXT(200), `Kind` TEXT(100), `DeliveryId` TEXT(128) NULL; `NormalizedPayload` TEXT unbegrenzt; `RawPayload` TEXT NULL, `RawPayloadTruncated` bool, `RawPayloadSha256` TEXT(64) NULL; `OccurredUtc`/`IngestedUtc`/`DeliveredUtc`/`CompletedUtc` Unix-Millis (zwei letztere NULL); `Status` TEXT-Enum (`Pending`/`Delivered`/`Processing`/`Completed`); `BatchId` Guid NULL indexiert; `ProcessingError` TEXT NULL.

**Neue Tabelle `ProjectOrchestrationAuditEntries`:** `Id` Guid PK; `ProjectId` Guid NOT NULL indexiert; `CanonicalRepositoryAddress` TEXT(1024) NOT NULL indexiert (**Pflichtfeld**, normalisierte Repository-Korrelation) + `RepositoryNodeId` TEXT(200) NULL; `SessionId` TEXT(128) NULL, `CliRunId` TEXT(128) NULL; `BatchId` Guid NULL, `EventId` Guid NULL; `ToolName` TEXT(200) NOT NULL; `RequestId` TEXT(128) NULL; `RedactedParameters` TEXT NULL; `ConfirmationId` TEXT(128) NULL, `ConfirmationUsed` bool; `Outcome` TEXT(100) NOT NULL, `ErrorCode` TEXT(100) NULL; `TimestampUtc` Unix-Millis indexiert; `CorrelationId` TEXT(128) NOT NULL.

### 2. Kanonisierung und Eindeutigkeit (Application-Schicht)

- **`RepositoryCanonicalizer`**: ermittelt den kanonischen Schlüssel. Nutzt den Plugin-Normalisierer (`IScmRepositoryAliasNormalizer`) sofern das Plugin ihn implementiert; sonst generische Fallback-Normalisierung (URL: Schema/Host klein, `.git`-Suffix und trailing `/` entfernt; Pfade: vereinheitlichte Separatoren, trailing Separator entfernt, kleingeschrieben). Schlüsselformat `{pluginFamily}|{alias}`; Plugin-Familie normalisiert Legacy-`GitHub` und `Softwareschmiede.GitHub` auf dieselbe Familie.
- **`ProjectService.AddRepositoryAsync`**: berechnet `CanonicalAddress`, prüft projektübergreifend auf vorhandene Zeilen mit gleichem Schlüssel (auch archivierte Projekte, auch konfliktmarkierte) und wirft bei Treffer eine verständliche Ausnahme (`RepositoryAlreadyAssignedException`, deutsche Meldung mit Projektname und Repository). `RemoveRepositoryAsync` löst danach Konfliktflags neu aus (Restgruppe ≤ 1 → Flags der Gruppe auflösen).
- **`RepositoryUniquenessBackfillService`** (Startup nach `MigrateAsync`): füllt fehlende `CanonicalAddress`-Werte, markiert Gruppen mit > 1 Zeile als `UniquenessConflict = true`, räumt Flags bei aufgelösten Gruppen ab. Idempotent, nie zerstörerisch.
- **`ProjectService.GetUnassignedRepositoriesAsync`**: filtert bereits zugeordnete Repositories kanonisch (statt nur roh-URL), sodass der Importpfad Mischformen gar nicht erst anbietet.
- **`ScmWorkOrderEventIngestionService`**: ersetzt `candidates[0]` — bei mehreren Kandidaten oder konfliktmarkiertem Kandidaten endet die Aufnahme mit `Failed`-Diagnose (über `ProcessingError`), niemals stiller Willkür; lokale Nichtregistrierung bleibt `NotApplicable`.

### 3. Orchestrierungsdaten-Services

- **`OrchestrationPromptValidator`**: zentrale 64-KiB-UTF-8-Prüfung (Bytegrenze), verständliche deutsche Ablehnung (`PromptTooLongException`), keine Trunkierung. Leer/null erlaubt.
- **`OrchestrationPromptService`** (globaler Prompt): `GetAsync`/`SetAsync` auf der Singleton-Zeile (`Key = "global"`), setzt `TextSha256` + `UpdatedUtc`; niemals `AppSetting`.
- **`ProjectOrchestrationService`**: `Get/SetSessionIdAsync`, `Get/SetOrchestrationPromptAsync` (validiert), `SetPauseAsync`/`IsPausedAsync` am Projekt.
- **`ProjectOrchestrationEventStore`**: `IngestAsync` (Dedup per `(ProjectId, EventKey)` → idempotent; 256-KiB-Rohpayload-Trunkierung mit SHA-256 vor Trunkierung; lokale Sequenz = `MAX(LocalSequence)+1` je Projekt in derselben SQLite-Transaktion, Unique-Index als Rückhalt — SQLite-Single-Writer serialisiert), `ListAfterSequenceAsync(projectId, afterSequence)`, Batch-Lifecycle (`CreateBatchAsync`/`MarkDeliveredAsync`/`MarkProcessingAsync`/`CompleteBatchAsync` mit Status- und BatchId-Pflege), `GetProcessingStateAsync` (Zählung je Status), Retention-fähige Löschung abgeschlossener Ereignisse (`DeleteCompletedBeforeAsync`).
- **`ProjectOrchestrationAuditService`**: `RecordAsync` (pflichtvalidiert: ProjectId, CanonicalRepositoryAddress, ToolName, CorrelationId; Kürzung der Kennungen auf 128 Zeichen ist Ablehnung, keine Trunkierung — Validierung) und projektbezogene Abfrage.

### 4. UI

- Verständliche Ablehnung: die `RepositoryAlreadyAssignedException`-Meldung wird über den bestehenden `SetError`-Pfad in Projektliste und -detail sichtbar (Fehlertext mit Projektname und kanonischer Adresse).
- Konfliktsichtbarkeit: `ProjectDetailViewModel` lädt Konfliktinformationen; betroffene Repositories erhalten einen sichtbaren Warnhinweis in der Repository-Liste der Projektdetailansicht inklusive Auflösungshinweis („Zuordnung in einem der Projekte entfernen"). Das Entfernen über die vorhandene Funktion löst den Konflikt auf (Re-Evaluation im Service).

### 5. Tests

- **Unit/Service-Tests** (`Softwareschmiede.Tests`): Kanonisierer (Mischformen HTTPS/SSH/owner-name/.git/Großschreibung), Eindeutigkeitsablehnung inkl. archivierter Projekte und Konfliktgruppen, Importfilter, 64-KiB-Validierung (Grenze exakt, Überschreitung, Multibyte-UTF-8, kein AppSetting-Eintrag), EventStore (Dedup, Trunkierung+Hash, Sequenz-Monotonie/Lückenlosigkeit, Neustartfestigkeit über zwei DbContext-„Leben", Batch-Lifecycle), Audit-Service (Pflichtfelder, Ablehnung überlanger Kennungen), Ingestion-Konfliktverhalten (kein candidates[0]).
- **Migrationstests** (`Softwareschmiede.IntegrationTests`, echte SQLite-Dateien): Legacy-DB ohne Mehrfachzuordnung migriert fehlerfrei und Backfill kanonisiert; Legacy-DB mit Mehrfachzuordnung migriert fehlerfrei, Konflikte sind markiert und auflösbar; Audit-Schema inkl. Pflichtfeld und Index vorhanden; vorwärts/rückwärts.
- **FlaUI-E2E** (konsolidiert, eine Testmethode): doppelte Zuweisung desselben Repositories in abweichender Schreibweise wird verständlich abgelehnt (Screenshot) + Konfliktsichtbarkeit mit aufgelöstem Konflikt (Screenshot), inkl. Sichtprüfung.

## Akzeptanzszenarien

1. **Happy Path Eindeutigkeit:** Anwender weist Repository `https://github.com/o/r` Projekt A zu → Erfolg. Danach Projekt B dieselbe Adresse als `git@github.com:o/r.git` → verständliche Ablehnung, keine zweite Zuordnung; Importliste bietet das Repository nicht an.
2. **Altbestand:** Datenbank mit zwei Projekten, die dasselbe Repository enthalten, wird geöffnet → App startet fehlerfrei, beide Projekte zeigen den Konflikt sichtbar an; Entfernen der Zuordnung in einem Projekt löst den Konflikt; das Repository ist danach wieder eindeutig zugeordnet.
3. **Prompts:** Globaler und projektbezogener Prompt mit 64 KiB werden gespeichert und exakt zurückgelesen; 64 KiB + 1 Byte wird verständlich abgelehnt; kein Eintrag in `AppEinstellungen`.
4. **Ereignisspeicher:** Ereignisse werden durable aufgenommen; nach „Neustart" (neuer DbContext) sind sie unverändert vorhanden; Sequenzen sind 1..n lückenlos; Batch-Statusübergänge sind nachvollziehbar.
5. **Audit:** Einträge sind projektbezogen abfragbar; fehlende Repository-Korrelation wird abgelehnt.

## Offene Punkte

Keine.
