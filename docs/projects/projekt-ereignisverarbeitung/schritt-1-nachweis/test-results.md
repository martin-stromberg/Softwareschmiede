# Test-Ergebnisse

## Ergebnis

**Status:** Keine Fehler

Runde 3 (final). Einzige Produktivcode-Änderung seit der vollständig grünen Runde 2 (`test-results.2.md`): ErrorCode-String in `SmartOrchestrationIngestionService.cs` (reine String-Änderung), ein ergänzter Mapping-Eintrag in `ProjectOrchestrationAuditDisplayNames.cs` sowie angepasste Assertions in `SmartOrchestrationIngestionServiceTests.cs` — keine Verhaltens-/Strukturänderung. Beide Lanes wurden vollständig ausgeführt. Von den drei in Runde 2 als umgebungsbedingt eingestuften Flakes fiel diesmal nur **einer** im Gesamtlauf aus (`General_UpdateStartvarianten_E2E`, identisches Fehlerbild wie in Runde 2) und bestand im isolierten Retry ohne jede Codeänderung; die beiden anderen (`ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline`, `General_DatabasePathSwitch_E2E`) bestanden bereits im Gesamtlauf. Beide featurekritischen Pflicht-E2Es bestanden im Gesamtlauf.

## Fehlgeschlagene Tests

Keine verbleibenden. Im OsInterface-Gesamtlauf trat ein nicht-featurebezogener Ausfall auf, der im Wiederholungslauf bestand:

### Softwareschmiede.Tests (E2E, Category=OsInterface) — im Gesamtlauf ausgefallen, im Retry bestanden

- **End2EndTest.General_UpdateStartvarianten_E2E** — Gesamtlauf: `System.TimeoutException : Element verschwand nicht innerhalb von 20s.` (Schließvorgang des Update-Fortschrittsdialogs, `UpdateProgressDialogView.Close()`, nach 1 m 22 s) — **exakt dasselbe Fehlerbild an derselben Stelle wie in Runde 2**. **Isolierter Retry ohne Codeänderung: Bestanden (3 m 36 s), Exit-Code 0.** Einordnung: umgebungsbedingt flaky — ein Test, der ohne jede Codeänderung im selben Working Tree besteht, kann keinen deterministischen Produktivdefekt zeigen; der Fehler tritt in der UIA-/Fenster-Timing-Ebene dieser Sandbox auf. Kein Featurebezug: Die Feature-Diff berührt ausschließlich smarte Orchestrierung/Projekt-Detailansicht (`SmartOrchestrationIngestionService`, `ScmSmartWorkOrderPullService`, `ProjectOrchestrationService`, Projekt-Detail-View) — keinerlei Überschneidung mit der Update-Machinerie. Zusatzbeleg: Die zwei weiteren Runde-2-Flakes (`ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` [6 m 42 s], `General_DatabasePathSwitch_E2E` [25 s]) bestanden diesmal bereits im Gesamtlauf — das bestätigt deren Umgebungs-Flakiness-Einordnung aus Runde 2 unabhängig.

## E2E-Abdeckung

| Szenario | Test / Testklasse | Ergebnis |
|----------|-------------------|----------|
| Klassischer Modus: Orchestrierungsbereich verborgen + sicherer Default `SmartOrchestrationEnabled == false` bei UI-Neuanlage (DB-Nachweis) | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` (Anfangsbereich, Screenshot `orch-01-hidden-classic.png`) | Bestanden |
| Schalter-Block sichtbar im Smart-Modus, Statustext „Deaktiviert", `AssertWithinWindow`-Geometrie | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Bestanden |
| Klick auf `ToggleSmartOrchestrationEnabled` → „Aktiviert", Erfolgsmeldung, DB-Nachweis `true` ohne Neustart (Screenshot `orch-02b-smart-toggle-active.png`) | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Bestanden |
| Session-Verlauf/Status, Zwischenprompt, Projektprompt, Pause/Bündelung, Audit-Filter (Screenshots `orch-02`…`orch-07`) | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Bestanden |
| Endzustand: erneutes Umschalten → „Deaktiviert" inkl. DB-Nachweis (Screenshot `orch-08-smart-toggle-disabled.png`) | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Bestanden |
| Ingestion-Filter bei deaktiviertem Projekt: keine durable Aufnahme, Audit `ingestion_project_disabled`/`rejected`, `Completed` mit `ProjectDisabled` — inkl. des in Iteration 2 geänderten ErrorCode-Strings `project-smart-orchestration-disabled: Smarte Orchestrierung in der Projektansicht aktivieren` | `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled` | Bestanden (stabile Lane, 305 ms — Assertions der Iteration-2-String-Änderung grün) |
| Neustart-Unabhängigkeit des Schalters (Akzeptanzkriterium 2) | `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldFollowFlagChanges_WithoutRestart` | Bestanden (stabile Lane) |
| Transportseitiges Ende ohne Endlosschleife, keine Host-Benachrichtigung bei deaktiviertem Projekt (Akzeptanzszenario 3) | `SmartWorkOrderPullServiceTests.RunOnceAsync_ShouldCompleteWithoutOrchestration_WhenProjectSmartOrchestrationDisabled` | Bestanden (stabile Lane) |
| Persistenz-Roundtrip + sicherer Default + `InvalidOperationException` bei unbekannter Id | `OrchestrationPromptTests.SetSmartOrchestrationEnabledAsync_PersistsSecureDefaultAndRoundtrips` | Bestanden (stabile Lane) |
| Aktiviertes Projekt verhält sich unverändert (Fixture-Opt-in) | Bestandstests `SmartOrchestrationIngestionServiceTests`/`SmartWorkOrderPullServiceTests` (33 Testergebniszeilen der drei Feature-Suiten im Lauf-Log) | Bestanden (stabile Lane) |
| Pluginwechsel-Paralleltest mit sichtbarem Schalter-Block (Screenshots `orch-switch-*`) | `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` | Bestanden (1 m 6 s, im selben OsInterface-Gesamtlauf) |

## Reale End-to-End-Abnahme

| Szenario | Durchgeführt über | Ergebnis |
|----------|-------------------|----------|
| AS 1 (Happy Path: Schalter im Smart-Modus im Zustand „Deaktiviert" sehen → „Aktivieren" klicken → verständliche Erfolgsmeldung + Zustand „Aktiviert" → Ereignisse werden orchestriert → „Deaktivieren" → Ablehnung nachvollziehbar; alles ohne App-Neustart) | Real gestartete App via FlaUI (`ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`, bestanden [27 s] im Gesamtlauf): Schalter-Block im UI sichtbar mit Zustand „Deaktiviert" (sicherer Default), Klick → Statustext „Aktiviert — neue Ereignisse dieses Projekts werden orchestriert." + Erfolgsmeldung im UI + DB-Nachweis `true` ohne Neustart, danach reale Session-Orchestrierung im selben Fenster (Sessionstatus „Aktiv", Verlaufseinträge des Test-Agenten), Endzustand erneuter Klick → „Deaktiviert" + DB-Nachweis `false`. Backend-Wirkung der Ablehnung (kein Eintrag, Audit mit Grund inkl. neuem ErrorCode-String, Transport-`Completed` ohne Retry, kein Agentenstart) real über Integrations-Tests mit echter SQLite-DB. | Bestanden |
| AS 2 (Ausgangszustand Bestandsdaten: Migration mit `defaultValue: false`, Bestandsprojekte deaktiviert) | Migration `20261220190810_AddProjectSmartOrchestrationEnabled` (`defaultValue: false` in Migrationsdatei, im Testlauf real gegen frische Datenbanken angewendet — belegt durch über hundert erfolgreiche App-Starts inkl. Migration im OsInterface-Lauf) + CLR-Default-Nachweis in `IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled` (Projekt ohne Opt-in wird abgelehnt) + E2E-DB-Nachweis an per UI neu angelegtem Projekt (`SmartOrchestrationEnabled == false` direkt nach `CreateAndOpenProject`) | Bestanden |
| AS 3 (Unabhängigkeit vom globalen Modus: global Smart-Modus aktiv + Projekt deaktiviert → Auftrag trotzdem abgelehnt) | `RunOnceAsync_ShouldCompleteWithoutOrchestration_WhenProjectSmartOrchestrationDisabled` — Pull-Dienst läuft im Smart-Modus; Serverdouble verifiziert `Completed`-Endmeldung, kein Agentenstart im `FakeOrchestrationAgentBackend` | Bestanden |
| AS 4 (Unbekanntes Projekt: über UI nicht erreichbar; Service-Ebene `InvalidOperationException`) | `SetSmartOrchestrationEnabledAsync_PersistsSecureDefaultAndRoundtrips` (inkl. `InvalidOperationException`-Assert) | Bestanden |

## Sichtprüfung der Abnahme-Screenshots

**Status:** Alle geprüft, keine Defekte

Alle 12 Feature-Screenshots dieses Laufs (`C:\Users\Martin\AppData\Local\Temp\orch-screenshots-run3\orch-*.png`, erzeugt 20.12.2026 22:14–22:18) wurden einzeln mit dem Bild-Lesewerkzeug geöffnet und gesichtet; anschließend nach `docs/features/projekt-ereignisverarbeitung-schritt-1-projekt-schalter/screenshots/` kopiert (aktualisiert).

| Screenshot | Szenario | Ergebnis |
|------------|----------|----------|
| `orch-01-hidden-classic.png` | Klassischer Modus, Orchestrierung verborgen | Unauffällig — Projektansicht ohne Orchestrierungsblock, alle Ribbon- und Listeninhalte innerhalb der Fenstergrenzen |
| `orch-02-session-history.png` | Smart-Modus, Schalter aktiviert, Session-Verlauf | Unauffällig — Schalter-Block vollständig im Container, Statustext „Aktiviert — neue Ereignisse dieses Projekts werden orchestriert." vollständig lesbar, „Deaktivieren"-Button sauber rechts, blaue Erfolgsmeldung lesbar |
| `orch-02b-smart-toggle-active.png` | **Pflicht:** Schalter aktiviert nach Klick | Unauffällig — wie `orch-02`; Titel, Statustext, Button und Erfolgsmeldung vollständig lesbar, keine Überläufe, keine abgeschnittenen Texte |
| `orch-03-intermediate-prompt.png` | Zwischenprompt-Eingabe | Unauffällig — alle Blöcke innerhalb der Fensterbreite, Byte-Zähler `0 / 65536 Bytes` und „Zwischenprompt senden"-Button lesbar |
| `orch-04-project-prompt.png` | Projektbezogener Prompt | Unauffällig — Zwischenprompt-Verlauf mit FIFO-Eintrag lesbar, „Prompt speichern"/„Zurücksetzen" sauber, nichts ragt über Ränder |
| `orch-05-paused.png` | Pausierter Zustand | Unauffällig — Status „Pausiert", Zähler „vorgehaltene Ereignisse: 2" lesbar, keine Überlagerungen |
| `orch-06-resumed-batch.png` | Wiederaufnahme/Bündelung | Unauffällig — Status „Aktiv", horizontale Scrollleiste des Verlaufs innerhalb des Containers |
| `orch-07-audit-filter.png` | Audit-Einsicht mit Filter | Unauffällig — gescrollte Ansicht, Filterfeld „audit-tool-alpha" und alle Blöcke (Zwischenprompt, Projektprompt, Projektbezogene Pause, Audit-Einsicht) vollständig lesbar, nichts ragt über Ränder |
| `orch-08-smart-toggle-disabled.png` | **Pflicht:** Schalter deaktiviert (Endzustand) | Unauffällig — Statustext „Deaktiviert — neue Ereignisse dieses Projekts werden nicht verarbeitet und nachvollziehbar in der Audit-Einsicht ausgewiesen." vollständig lesbar und innerhalb des Containers, „Aktivieren"-Button sauber, Deaktivierungs-Erfolgsmeldung (blau) lesbar; oberer Anschnitt des Blocks ist Scrollposition, kein Defekt |
| `orch-switch-devin-active.png` | Pluginwechsel-Test, Schalter im Deaktiviert-Default | Unauffällig — Schalter-Block sauber gerendert, alle Texte vollständig, „Aktivieren"-Button im Container |
| `orch-switch-fault-visible.png` | Pluginwechsel, Fehlerzustand | Unauffällig — rote Fehlertexte vollständig lesbar und innerhalb der Breite, keine Überlagerungen |
| `orch-switch-recovered.png` | Pluginwechsel, Recovery | Unauffällig — keine Layout-Defekte |

Randnotiz (nicht featurebezogen, in allen Bildern identisch, bereits in Runde 1/2 festgestellt): Ribbon-Beschriftungen wirken bei 1280 px leicht gequetscht (z. B. „Aktualisieren"/„Neue Aufgabe"-Label am Icon) — Bestandsverhalten des Ribbon-Layouts, nicht Teil dieses Features.

## Ausführungsnachweise

| Behauptung / Nachweis | Selbst ausgeführter Befehl oder geprüftes Artefakt | Ergebnis / Beleg |
|------------------------|----------------------------------------------------|------------------|
| Voller Build der Solution | `dotnet build Softwareschmiede.slnx` (Repo-Wurzel) | Erfolgreich: `Der Buildvorgang wurde erfolgreich ausgeführt. 0 Warnung(en), 0 Fehler` — alle Projekte inkl. Tests, StatusServer, IntegrationTests und Plugins gebaut; Exit-Code 0 |
| Stabile Lane vollständig | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --logger "console;verbosity=normal"` (synchron/foreground abgewartet) | **Gesamt 3807, Bestanden 3804, Fehlgeschlagen 0, Übersprungen 3**; Exit-Code 0; Gesamtzeit 7,09 min. Die 3 Skips plattformbedingt, nicht featurebezogen (Linux/macOS/Plattform-Tests). Die 4 im Roh-Log vorkommenden „fehlgeschlagen"-Strings sind Testnamen der `EnumLegacyConverterTests` (Legacy-Enum-Mapping), keine Fehlschläge — verifiziert per grep |
| OsInterface-Gesamtlane vollständig | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR="C:\Users\Martin\AppData\Local\Temp\orch-screenshots-run3" dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface" --logger "console;verbosity=normal"` (synchron abgewartet) | **Gesamt 128, Bestanden 115, Fehlgeschlagen 1, Übersprungen 12**; Gesamtzeit 26,02 min. Pflicht-Feature-E2E `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` darin **Bestanden [27 s]**, ebenso `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` **Bestanden [1 m 6 s]**. Der 1 Fehlschlag (`General_UpdateStartvarianten_E2E`) siehe oben — im Retry bestanden. Die 12 Skips: 5 ConPTY-Tests (dokumentierte Sandbox-Limitation, bewusst per Env-Var übersprungen) + 7 Real-CLI-Zertifizierungstests (`RealCopilotCli_*`/`RealDevinCli_*`/`DevinAcpEvidenceProbe_*`), die echte externe CLI-Installationen/Lizenzen erfordern — beide Gruppen nicht featurebezogen |
| Wiederholungslauf des Ausfalls (ohne jede Codeänderung) | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~General_UpdateStartvarianten_E2E" --logger "console;verbosity=normal"` | **Bestanden [3 m 36 s]**, Gesamt 1/1, Exit-Code 0 — Flakiness/Umgebung belegt, keine Feature-Regression |
| Keine weiteren Flakes in diesem Lauf | Lauf-Log der OsInterface-Lane | `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` **Bestanden [6 m 42 s]** und `General_DatabasePathSwitch_E2E` **Bestanden [25 s]** bereits im Gesamtlauf — beide Runde-2-Flakes diesmal direkt grün |
| App-Log-Prüfung (Projektregel) | `src/Softwareschmiede.App/bin/Debug/net11.0-windows10.0.17763.0/logs/softwareschmiede-20261220.log` | Kein `MainWindow konnte nicht angezeigt werden`, keine `XamlParseException` — alle Testinstanzen starteten sauber. Die vorhandenen `[ERR]`-Einträge sind erwartete Fehlerinjektionen der Tests selbst (überwiegend „SCM-Startprüfung fehlgeschlagen" aus absichtlich fehlerhaften Test-Setups sowie simulierte Kommunikationsfehler der Orchestrations-Fehlerzustands-Tests) |
| Feature-Tests grün (stabile Lane) | Lauf-Log der stabilen Lane (grep-Verifiziert) | `SetSmartOrchestrationEnabledAsync_PersistsSecureDefaultAndRoundtrips` ✓, `IngestAsync_ShouldFollowFlagChanges_WithoutRestart` ✓ [278 ms], `IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled` ✓ [305 ms], `IngestAsync_ShouldRejectAndAudit_UnauthorizedSender` ✓, `RunOnceAsync_ShouldCompleteWithoutOrchestration_WhenProjectSmartOrchestrationDisabled` ✓ [289 ms] |
| Screenshots erzeugt und kopiert | Verzeichnislisting Temp-Dir → `screenshots/` | Alle 12 orch-Screenshots vorhanden (Zeitstempel 22:14–22:18 des OsInterface-Laufs), inkl. der Pflicht-Shots `orch-02b-smart-toggle-active.png` und `orch-08-smart-toggle-disabled.png`; nach `docs/features/projekt-ereignisverarbeitung-schritt-1-projekt-schalter/screenshots/` kopiert |
| Sichtprüfung durchgeführt | Jede der 12 PNGs einzeln mit dem Bild-Lesewerkzeug geöffnet und gesichtet | Ergebnisse in der Tabelle oben — keine Defekte |

## Zusammenfassung

Stabile Lane (`Category!=OsInterface`):
- Gesamt: 3807
- Bestanden: 3804
- Fehlgeschlagen: 0
- Übersprungen: 3 (plattformbedingt, nicht featurebezogen)

OsInterface-Gesamtlane (`Category=OsInterface`):
- Gesamt: 128
- Bestanden: 115 (plus der 1 initial fehlgeschlagene im Retry bestanden → faktisch 116/116 ausführbare grün)
- Fehlgeschlagen: 1 im Erstlauf, **0 verbleibend** nach Retry ohne Codeänderung (umgebungsbedingte Flakiness, nicht featurebezogen, identisch zu Runde 2)
- Übersprungen: 12 (5 ConPTY-Sandbox-Limitation + 7 Real-CLI-Zertifizierung, beides nicht featurebezogen)

## Testabdeckung

**Abdeckung:** Nicht messbar — die projekteigenen Lanes definieren keinen Coverage-Schritt; die Läufe wurden ohne Coverage-Collector ausgeführt (Priorität auf realer E2E-Ausführung über beide vollständige Lanes).

## Fehlende Tests

Keine ermittelbar — alle neuen Produktivcode-Elemente des Features besitzen korrespondierende, in beiden Lanes grün gelaufene Tests (Ingestion-Filter inkl. des in Iteration 2 geänderten ErrorCode-Strings, Pull-Dienst-Ende, Service-Persistenz, E2E-UI inkl. Pflicht-Screenshots). Das neue Mapping in `ProjectOrchestrationAuditDisplayNames.cs` ist durch den grünen `IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled` (Assertion des Audit-Anzeigestrings) mit abgedeckt.
