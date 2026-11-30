# Enums und Statusklassifizierungen — SCM-Ereignis-Warteschlange

Betroffene Enumerations und Status-Listen der Anforderung „SCM-Ereignis manuell in die Verarbeitung erzwingen" (Issue #471).

## `ScmIncomingEventStatus`
Datei: `src/Softwareschmiede/Domain/Entities/ScmIncomingEventStatus.cs` (`static class` mit `const string`-Werten — `ScmIncomingEvent.Status` ist `string`, kein CLR-Enum)

| Wert | Bedeutung |
|------|-----------|
| `Aufgenommen` | Neu registriert, noch nicht zugestellt (Default). |
| `Verzögert` | Zustellung ruht persistiert bis `NextAttemptUtc` (Verzögerungsdirektive). |
| `Wartend` | Wartet auf Bedingung/Korrektur; `Reason` erklärt den Grund. |
| `ZustellungVorbereitet` | Versuchskanal angelegt, Prompt noch nicht geschrieben. |
| `Zugestellt` | Prompt in die CLI geschrieben; Annahme steht aus. |
| `ZustellungUngewiss` | Schreibversuch begonnen, Erfolg nicht bestätigt; kein automatischer Neuversand (terminal klärbar). |
| `InBearbeitung` | Korrelierte Annahme eingetroffen; Abschluss steht aus. |
| `VerarbeitungUngeklärt` | Terminaler Diagnose-Status ohne automatischen Neuversand; Klärung nur manuell. |
| `Verarbeitet` | Final: korrelierte Annahme und bestätigter Abschluss. |
| `Abgebrochen` | Final: vom Anwender abgebrochen; keine weiteren Versuche. |

Freigabelisten (ebenfalls in `ScmIncomingEventStatus`):

| Liste | Inhalt | Zweck |
|-------|--------|-------|
| `NonBlocking` | `Verarbeitet`, `Abgebrochen`, `VerarbeitungUngeklärt`, `ZustellungUngewiss` | Stati, die die Vorgängerprüfung in `DispatchCoreAsync` (Z. 200) und die Abschlussprüfung (`ScmTaskCompletionMonitoringService`) freigeben. Alle übrigen — inkl. `Wartend` mit `NextAttemptUtc = long.MaxValue` — blockieren. |
| `StartSlotFreeing` | `Aufgenommen`, `Verzögert`, `Wartend`, `ZustellungUngewiss`, `VerarbeitungUngeklärt`, `Verarbeitet`, `Abgebrochen` | Stati, die den Startplatz einer am verifizierten Eingabeprompt wartenden Aufgabe in `ScmEventExecutionLimitService.GetOccupancyAsync` NICHT belegt halten. |
| `NeedsManualClarification` | `VerarbeitungUngeklärt`, `ZustellungUngewiss` | Terminal manuell klärbare Stati (deckungsgleich mit `CanResend` der Queue); Klärungsabfrage `ScmEventStore.GetWorkItemIdsNeedingClarificationAsync` ergänzt `Wartend` + `NextAttemptUtc == long.MaxValue` im Abfrageprädikat. |

## `ScmPromptReadyStatus`
Datei: `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (Zeilen 9–21)

| Wert | Bedeutung |
|------|-----------|
| `Unknown` | Kein verifizierter Eingabeprompt. |
| `Ready` | Bestätigter KI-Eingabeprompt für den aktuellen Lauf. |
| `Busy` | Ein Turn oder eine Benutzereingabe läuft. |
| `TrustPrompt` | CLI wartet auf Vertrauensentscheidung für das Arbeitsverzeichnis (Bereitschaftsblocke — laut Anforderung offen, ob überstimmbar). |
| `Exited` | Gebundener Lauf beendet/fehlgeschlagen. |

## `ScmExchangeAccessStatus`
Datei: `src/Softwareschmiede/Application/Services/ScmCliAccessEvaluator.cs` (Zeilen 9–16)

| Wert | Bedeutung |
|------|-----------|
| `Supported` | Startvertrag erlaubt den Arbeitsbereichskanal. |
| `Denied` | Bekannte Regel verweigert Dateizugriff. |
| `Unknown` | Effektive Rechte nicht sicher bestimmbar. |

`ScmExchangeAccess` (Record, ebenda): `Status`, `Reason`, `WorkingDirectory`, `CliRunId`, `ConfigurationFingerprint`, `RestrictedWriteSids`.

## `ScmCliRecognitionState`
Datei: `src/Softwareschmiede/Application/Services/ScmCliPromptProfile.cs` (Zeilen 14–22)

| Wert | Bedeutung |
|------|-----------|
| `Unknown` | Kein unterstütztes Banner erkannt / kein Profil. |
| `Unsupported` | CLI erkannt, Version außerhalb aller unterstützten Bereiche. |
| `Supported` | Promptformat und Version unterstützt. |

## `ScmDelayDirective.ResultKind`
Datei: `src/Softwareschmiede/Application/Services/ScmDelayDirective.cs` (Zeilen 24–31)

| Wert | Bedeutung |
|------|-----------|
| `None` | Keine Direktive im Text. |
| `Deferred` | Gültige Verzögerung mit Zielzeitpunkt (→ Status `Verzögert` + Aufgabenpause). |
| `Invalid` | Ungültige Angabe; Ereignis läuft regulär mit Hinweis-Kommentar. |

## `WorkItemStatus` / `WorkItemExecutionStatus` / `WorkItemKind`
Dateien: `src/Softwareschmiede/Domain/Enums/WorkItemStatus.cs`, `WorkItemExecutionStatus.cs`, `WorkItemKind.cs`

| Enum | Werte im Kontext |
|------|------------------|
| `WorkItemStatus` | `New` (→ `Started` im Dispatch), `Started`, `Waiting`, `Completed`/`Archived` (→ `BlockReason`/`UndeliverableReason`) |
| `WorkItemExecutionStatus` | `NotStarted`, `Active`, `Completed` (Fortsetzungs-Priorisierung) |
| `WorkItemKind` | `Unspecified`, `Manual`, `Instruction`, `PullRequest`, `Alert`, `IssuePreparation` (`Instruction` nach Aufbereitungs-Zustellung) |

## `ScmProviderFailureKind`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs` (Zeile 121)

`Authentication`, `Permission` (→ `NextAttemptUtc = long.MaxValue`-Hard-Stop), `RateLimit`, `Temporary`, `Permanent` (→ `RetryAt`-Backoff).

## `ScmContentKind` / `ScmReferenceKind` / `ScmResponseKind`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs`

| Enum | Werte | Kontext |
|------|-------|---------|
| `ScmReferenceKind` | `Issue`, `PullRequest` | Referenzart der Observation. |
| `ScmContentKind` | `Description`, `IssueComment`, `ReviewComment`, `PullRequestReview` | `Description` ohne `receipt`-Reaktion; `IsCommentKind()` für `AlreadyReactedRejection`. |
| `ScmResponseKind` | `Comment`, `Reaction`, `PullRequest`, `IssueBodyUpdate` | Outbox-Aktionsarten. |

## `LogEntryType` (relevante Werte)
Datei: `src/Softwareschmiede/Domain/Enums/LogEntryType.cs`

`SystemMessage` (Wartegründe, Aufbereitungsmeldungen — Kandidat für den Eintrag „durch Anwender erzwungen"), `GitAction` (PR-Verknüpfung, Attachments-Hinweise), `StatusTransition`.
