# Umsetzungsplan – Schritt 8 Projekt-UI Orchestrierung

## Zielbild

Die WPF-Projektdetailansicht erhält im smarten Verarbeitungsmodus einen eigenen Orchestrierungsbereich mit vier eng verbundenen Teilen: Sitzungsstatus und Chat-ähnlichem Verlauf, asynchroner Zwischenprompt-Eingabe, projektbezogenem Prompt inklusive Pause-Steuerung sowie filterbarer Audit-Liste. Der klassische Modus bleibt sichtbar unverändert.

## Akzeptanzszenarien (verbindlich überprüfbar)

### S1 – Modusabhängige Session-Einsicht

Ausgangszustand: frische Testdatenbank, Projekt vorhanden, keine Orchestrierungsdaten.

1. Klassischer Modus: Projekt öffnen → kein Orchestrierungsbereich ist auffindbar.
2. Smarter Modus: Projekt öffnen → Orchestrierungsbereich erscheint mit Status und erklärter leerer/anfänglicher Historie.
3. Nach Start/Test-Agent und mindestens einem Ereignis enthält der Verlauf Batch-, Agenten- und Statusbeiträge in chronologischer Reihenfolge.
4. Layout-Nachweis: relevante Bereiche liegen innerhalb des Fensters; Screenshot `01-...png`.

### S2 – Zwischendurch-Prompt asynchron und sequenziert

Ausgangszustand: smarter Modus, Projekt mit Test-Agent; der erste Turn wird bewusst blockiert.

1. Anwender gibt einen Zwischenprompt ein und sendet ihn.
2. Die UI zeigt den Prompt sofort als angenommenen Verlaufseintrag; sie blockiert nicht auf das Turn-Ende.
3. Erst nach Abschluss des vorherigen Turns wird der Zwischenprompt vom Projekt-Host an denselben Test-Agenten zugestellt; die Prompt-Reihenfolge im Aufzeichnungslog beweist die Sequenzierung.
4. Der Zwischenprompt erscheint weiterhin im Verlauf; die Agentenmeldung des Test-Agenten ergänzt den Verlauf.
5. Eingabe >64 KiB UTF-8 wird mit verständlicher Meldung abgelehnt, nicht trunkiert und nicht an den Agenten gesendet.
6. Screenshots: `02-...png` für Verlauf/Zustellung und `03-...png` für Validierung.

### S3 – Projektprompt und Pause

Ausgangszustand: smarter Modus, Projekt mit Test-Agent und mindestens einem durable vorgehaltenen Ereignis.

1. Anwender speichert einen projektbezogenen Prompt. Er bleibt nach erneutem Laden erhalten und wird beim nächsten Sessionstart im Initialprompt wirksam einbezogen.
2. Leeren/Zurücksetzen entfernt den Zusatzprompt dauerhaft.
3. Eingabe >64 KiB wird verständlich abgelehnt und nicht trunkiert.
4. Anwender aktiviert die Pause: neue Ereignis- und Zwischenprompt-Zustellungen stoppen; bereits laufende Aufgaben werden nicht beendet.
5. Anwender hebt die Pause auf: vorgehaltene Ereignisse werden als gemeinsamer Batch zugestellt.
6. Screenshot: `04-...png`.

### S4 – Audit-Einsicht

Ausgangszustand: smarter Modus, Projekt mit mehreren Audit-Einträgen unterschiedlicher Ergebnisse/Werkzeuge und Batch-/Repository-Korrelation.

1. Die Audit-Liste zeigt Einträge chronologisch/neueste zuerst mit Zeit, Werkzeug, Ergebnis, Repository, Batch-Kontext, ggf. Fehler/Bestätigung.
2. Ein Filter (Ergebnis/Freitext) engt die Liste verständlich ein.
3. Die Anzeige enthält keine Bearer-Tokens, Authorization-Header oder technische Zugangsdaten.
4. Screenshot: `05-...png`.

## Technische Umsetzung

### 1. Persistenz

Neue Entities:

- `ProjectOrchestrationTranscriptEntry`: Projekt, Zeitpunkt, Art (`lifecycle`, `event-batch`, `user`, `agent`, `thought`, `tool`, `plan`, `notice`, `error`), geheimnisfreier Text, optionale SessionId/BatchId. Index `(ProjectId, TimestampUtc)`; Cascade zum Projekt.
- `ProjectOrchestrationUserPrompt`: Projekt, PromptText, CreatedUtc, Status (`Pending`, `Processing`, `Completed`, `Failed`), Start-/Endzeitpunkt, Fehlerdiagnose, SessionId. Index `(ProjectId, Status, CreatedUtc)`; Cascade.

EF-Core-Konfiguration und eine SQLite-Migration ergänzen. PromptText bleibt unbegrenzt im Schema; die fachliche 64-KiB-Validierung erfolgt zentral vor dem Speichern.

### 2. Anwendungsdienste

Neuer scoped `ProjectOrchestrationOverviewService` als UI-Fachfassade:

- Modus-/Statusübersicht aus `AppSettingService`, `ProjectOrchestrationService`, `ProjectOrchestrationSessionManager` und durablem Speicher.
- `QueueUserPromptAsync`: nicht-leer-Prüfung, zentrale 64-KiB-Validierung, durable Annahme als Pending, Verlaufseintrag und Aufwecken/Erzeugen genau des einen Projekt-Hosts über den Manager. Nur im smarten Modus.
- Prompt lesen/speichern/zurücksetzen über den vorhandenen `ProjectOrchestrationService` (keine Parallelvalidierung).
- Pause setzen/aufheben über denselben Service; UI nutzt unbefristete Pause.
- Transkript chronologisch lesen.
- Audit chronologisch/neueste zuerst lesen und über Ergebnis/Freitext filtern; ausschließlich redigierte Felder.

### 3. Host-Sequenzierung und Verlauf

`IOrchestrationAgentSession` erhält eine drainbare Update-Schnittstelle (`DrainUpdates`) auf Basis der bereits beobachteten ACP-Updates. Die Copilot-Hülle liefert echte Updates; Test-Backends synthetische. Replay-Updates werden nicht in den durablem Verlauf übernommen.

`ProjectOrchestrationSessionHost`:

- verarbeitet nach jedem abgeschlossenen Ereignis-Turn zuerst den ältesten Pending-Zwischenprompt, bevor weitere neue Batches beginnen;
- sendet einen klaren anwendungsverwalteten Zwischenprompt-Rahmen, der erneut betont, dass keine unmittelbare interaktive Antwort möglich ist;
- markiert Pending → Processing → Completed; bei unquittierter Zustellung wird der Prompt wieder vorgehalten bzw. bei nicht sinnvoll wiederholbarer ungeklärter Wirkung als fehlerhaft sichtbar gemacht (konkrete Implementierung testbelegt);
- hält Zwischenprompts während Pause oder kontrolliertem Abschluss zurück;
- drainiert Agentenupdates nach jedem Turn und persistiert kuratierte Verlaufseinträge;
- protokolliert Batch-Zustellung und Lebenszyklus/Fehler als Verlauf;
- führt einen thread-sicheren aktuellen Aktivitäts-/Fehlerzustand.

`ProjectOrchestrationSessionManager` erhält eine nicht blockierende Benutzerprompt-Benachrichtigung und eine Snapshot-Abfrage für UI-Status. `RestoreSessionsAsync` berücksichtigt Projekte mit Pending-Zwischenprompts.

### 4. WPF-Projekt-UI

`ProjectDetailViewModel` lädt bei smartem Modus Orchestrierungsdaten im vorhandenen Ladezyklus und stellt bereit:

- `IsOrchestrationVisible`, Status-/Fehlertext;
- `OrchestrationTranscriptEntries` als lesbare, zusammengeführte Chat-Karten;
- `OrchestrationPromptInput` + Sende-Command mit Validierungs-/Fehlertext;
- `ProjectOrchestrationPromptText` + Speichern/Zurücksetzen;
- `IsOrchestrationPaused` + Toggle-Command;
- `OrchestrationAuditEntries`, Ergebnisfilter und Freitextfilter, Aktualisieren.

`ProjectDetailView.xaml` erhält eine eigene Kachel vor der Aufgabenliste. Alle interaktiven Elemente erhalten stabile AutomationNames/AutomationIds. Lange Listen sind höhenbegrenzt und scrollen innerhalb ihrer Bereiche, damit die Seite geometrisch stabil bleibt.

### 5. Test-Agent für FlaUI

Ausschließlich bei `TestModeDetector.IsTestMode()` und gesetzter expliziter Testvariable wird ein aufzeichnender Orchestrierungs-Agent registriert. Er startet keinen externen Prozess, verwaltet SessionIds, schreibt jeden empfangenen Prompt append-only in eine testseitige Datei und erzeugt eine kurze synthetische Agentenmeldung als Update. Produktiv bleibt das Copilot-Backend unverändert.

### 6. Tests

- Unit: Validierung/Queue-Service, Host-Sequenzierung mit blockiertem erstem Turn, Pause-Vorhaltung/Bündelung, Update-zu-Verlauf-Mapping, Manager-Snapshot.
- Migration/Integration: neue Tabelle und Indizes in SQLite-Migration; bestehende Migrationstests aktualisieren.
- ViewModel: modusabhängige Sichtbarkeit, Validierung, Pause/Prompt-Bindungen, Auditfilter.
- Konsolidierter FlaUI-Test `E2E_ProjectOrchestration`: ein App-Lifecycle, alle S1–S4-Aspekte nacheinander mit Screenshots und geometrischen Assertions. Keine Verringerung der fachlichen Abdeckung.
- Stabile Lane synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`; vollständiger Build vorher. OS-Interface-Lane mindestens für den neuen E2E-Test, dokumentiert.

## Dokumentation

Help-Dokumentation, README, `docs/RELEASE_NOTES.md` und `docs/help/changes.log` werden nach erfolgreicher Review-/Testschleife aktualisiert.

## Scope-Ausschlüsse

Keine.

## Offene Punkte

Keine.

## Ausführungsabweichung der Lifecycle-Orchestrierung

Diese Ausführungsumgebung stellt dem bereits selbst als Subagent laufenden Lifecycle-Agenten keinen Mechanismus zum Starten weiterer frischer Subagenten bereit. Die inhaltlichen Schritte werden daher im selben Agenten nacheinander ausgeführt und jeweils als eigenständige Artefakte dokumentiert; Reviews werden mit explizit frischer Prüfperspektive und ohne Vertrauen in vorherige Eigenmeldungen durchgeführt.
