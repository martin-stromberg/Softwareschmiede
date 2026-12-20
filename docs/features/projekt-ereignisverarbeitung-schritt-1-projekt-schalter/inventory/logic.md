# Logik — Bestandsaufnahme

## `SmartOrchestrationIngestionService`
Datei: `src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `IngestAsync(ScmWorkOrderDto, CancellationToken)` | public | Prüft Zuständigkeit/Berechtigung und nimmt das normalisierte Ereignis durable auf. Ablauf: Vertragsprüfung (Zeilen 64–72) → Provider-/Plugin-Auflösung (74–81) → Kandidaten aktiver lokaler Repositories (83–94) → `NotApplicable` ohne Kandidat (95–100) → `Failed` bei Mehrfachzuordnung/Konflikt (105–114) → Verifikations-Fallback gegen den SCM-Provider (123–144) → `projectId`/`canonicalAddress` (146–147) → retention-feste Idempotenzmarke (155–165) → Absender-Policy (169–190) → durable Aufnahme `eventStore.IngestAsync` (200–211) inkl. Stream-Watermark. |
| `UpdateStreamWatermarkAsync(...)` | private | Monotone serverseitige Verarbeitungsmarke des Ereignisstroms. |

Ergebnis-Record `SmartIngestionResult(SmartIngestionOutcome Outcome, Guid? ProjectId, string? Error = null, bool PolicyRejected = false)` (Zeilen 36–40) mit den Outcomes `Completed`, `Failed`, `NotApplicable` (Enum `SmartIngestionOutcome`, Zeilen 19–33, in derselben Datei).

**Ablehnungs-Präzedenzfall (Zeilen 169–190):** Bei verworfener Absender-Policy wird ein Audit-Eintrag geschrieben (`ToolName = "ingestion_sender_policy"`, `Outcome = "rejected"`, `ErrorCode` = Grund, gekürzt auf 200 Zeichen, `CorrelationId` = neue GUID), `Information`-Log mit Grund, Rückgabe `Completed` mit `PolicyRejected: true` — der Transportauftrag endet ohne Endlos-Retry und ohne stille Verwerfung.

## `ScmSmartWorkOrderPullService`
Datei: `src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `RunOnceAsync` | protected override | Periodischer Abruf (60 s) im Smart-Modus; beansprucht Aufträge, ruft `IngestAsync` (Zeile 139), bildet das Ergebnis auf `Complete`/`Release` ab. |
| — (Ergebnisbehandlung) | — | Zeilen 171–194: Endmeldung `Completed`/`Failed` unmittelbar nach der synchronen Ingestion. Zeile 196: `NotifyEventIngestedAsync(projectId)` nur bei `Outcome == Completed && ProjectId != null && !result.PolicyRejected` — bei der Policy-Verwerfung wird der Session-Manager bewusst nicht benachrichtigt. |

## `ProjectOrchestrationService`
Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetSessionIdAsync` / `GetSessionBindingAsync` / `GetSessionPluginIdAsync` / `SetSessionIdAsync` | public | Persistierte Session-Fakten |
| `GetOrchestrationPromptAsync` / `SetOrchestrationPromptAsync` | public | Projektbezogener Prompt (64-KiB-Validierung) |
| `IsPausedAsync` | public | Pausezustand inkl. Befristungslogik |
| `GetTransitionStateAsync` / `SetTransitionStateAsync` | public | Übergangszustand beim Moduswechsel |
| `SetPausedAsync(projectId, paused[, pausedUntilUtc], ct)` | public | Setzt die projektbezogene Pause: `db.Projects.FindAsync` → `InvalidOperationException` wenn nicht gefunden → Felder setzen → `SaveChangesAsync` → `LogInformation` (Zeilen 121 ff.). **Dieses Muster ist die Vorlage für den neuen Schalter.** |

## `ProjectOrchestrationInsightService` / `ProjectOrchestrationInsight`
Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationInsightService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetAsync(projectId, ct)` | public | Liest projektbezogene Anzeigefakten (Session, Pause, Zähler, Plugin-Diagnose) per Projektion aus `db.Projects` (Zeilen 44–57) und liefert den Record `ProjectOrchestrationInsight` (Zeilen 12–35) — u. a. `IsPaused`, `PausedUntilUtc`, `TransitionState`, `OrchestrationPrompt`. Die Projekt-Detailseite bezieht alle Orchestrierungs-Anzeigedaten ausschließlich über diesen Dienst. |

## `ProjectOrchestrationAuditService`
Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationAuditService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `RecordAsync(entry, ct)` | public | Schreibt einen Audit-Eintrag mit Pflichtfeld-Validierung (`ProjectId`, `CanonicalRepositoryAddress`, `ToolName`, `Outcome`, `CorrelationId`). |
| `ListByProjectAsync` / `ListByBatchAsync` | public | Lesezugriffe für die Audit-Einsicht der Projekt-Detailseite. |

## `ProjectOrchestrationSessionHost` / `ProjectOrchestrationSessionManager` (Kontext)

- `ProjectOrchestrationSessionHost.PrepareNextDeliveryAsync` (Zeilen 517–525): Die projektbezogene **Pause** unterbindet neue Zustellungen — bereits durable vorgehaltene Ereignisse bleiben erhalten und werden nach Pausenende zugestellt. Die Aufnahme neuer Ereignisse wird durch eine Pause **nicht** unterbunden.
- `ProjectOrchestrationSessionManager.NotifyEventIngestedAsync(projectId)` (Zeilen 208–239): Erstellt/weckt den Ein-Host-pro-Projekt bei neu aufgenommenen Ereignissen.

## `ProjectService`
Datei: `src/Softwareschmiede/Application/Services/ProjectService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CreateAsync(name, description, ct)` | public | Erstellt ein Projekt (Zeilen 75–92) — setzt keinerlei Orchestrierungsfelder; ein `bool`-Feld mit CLR-Default `false` gilt damit automatisch für Neuanlagen. |
| `UpdateAsync` / `ArchiveAsync` / `GetDetailAsync` | public | Verwaltung ohne Orchestrierungsbezug. |

## `ProjectDetailViewModel` (UI-Logik)
Datei: `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs`

| Element | Kurzbeschreibung |
|---------|------------------|
| `IsOrchestrationSectionVisible` (Zeile 270) | Der gesamte Orchestrierungsbereich ist nur im globalen Smart-Modus und bei persistiertem Projekt sichtbar. |
| `IsOrchestrationPaused` / `OrchestrationPauseText` / `OrchestrationPauseButtonText` (Zeilen 360–378) | Anzeige- und Umschaltzustand der Pause — direktes Muster für den neuen Schalter. |
| `ToggleOrchestrationPauseCommand` → `ToggleOrchestrationPauseAsync` (Zeilen 920–949) | Umschaltfluss: Scope → `ProjectOrchestrationService.SetPausedAsync` → `NotifyExistingHost` → verständliche Erfolgsmeldung in `OrchestrationOperationMessage` → `LoadOrchestrationDataAsync`; Fehler werden als verständliche Meldung angezeigt. |
| `LoadOrchestrationDataAsync` (Zeile 708 ff.) | Lädt die `ProjectOrchestrationInsight` und bildet sie auf die Anzeigeeigenschaften ab (u. a. `IsOrchestrationPaused = insight.IsPaused`, Zeile 810). |
| `OrchestrationOperationMessage` | Unmittelbare Rückmeldung zu Prompt-/Pausenaktionen — Kanal auch für die Schalter-Rückmeldung. |

UI-Texte stehen als deutsche Literale im ViewModel/XAML; es existieren keine resx-Ressourcen in der App.
