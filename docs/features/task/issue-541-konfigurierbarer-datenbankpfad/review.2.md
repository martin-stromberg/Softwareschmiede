# Plan-Review

## Ergebnis

**Status:** Offene Aufgaben vorhanden

Zweite Iteration. Alle drei fachlichen Lücken aus Runde 1 sind beweisbasiert im Code geschlossen: die BoundingBox-Geometrie-Assertion des Drei-Wege-Dialogs, der Automatic-Modus-E2E (Akzeptanzszenario 6) und die Unit-Tests der syntaktischen Validierung. Die zuvor als umgesetzt festgestellten Planelemente bestehen unverändert und wurden stichprobenartig erneut verifiziert; die Iteration-2-Zusatzänderungen (Ja/Nein-Neustart-Entscheidung, Umgebungsvariablenexpansion, TextWrapping, laienverständliche Labels, TechnicalDetails-Trennung, CancellationToken-Nutzung, RESTART_WAIT_PID-Isolation, werfendes WaitForWindowClose) verletzen keine Designinvariante und keinen Scope-Ausschluss — ein Ordnerbrowser wurde nicht eingebaut. Einziger offener Punkt ist erneut kein Code-Mangel, sondern der Vollzug/Nachweis des Verifikationslaufs: Für den aktuellen (Iterations-2-)Codezustand liegen in `test-results/` nur Build- und Format-Artefakte der Runde 2 vor, nicht jedoch die Lanes.

## Umgesetzte Planelemente

### Neue Klassen/Objekte (erneut stichprobenartig verifiziert, unverändert planvollständig)

- [x] `DatabasePathMode` (Enum) — `Automatic = 0` / `Custom = 1`
- [x] `DatabasePathConfiguration` — `Mode`, `CustomPath`, `PendingCopy` (nullable)
- [x] `PendingDatabaseCopy` — `SourcePath`, `TargetPath`, `TempCopyPath`, Rollback-Snapshot, ohne Abschlusskennzeichen
- [x] `DatabaseCopyDecision` — `CopyDatabase` / `StartFresh` / `Cancel`
- [x] `DatabasePathConfigurationStore` — atomare Speicherung unverändert verifiziert: `<configdatei>.tmp` + `Flush(flushToDisk: true)` + `File.Move(tmp, ziel, overwrite: true)` (`DatabasePathConfigurationStore.cs:106-114`); Installationshash, Env-Override, konservatives Fallback
- [x] `IDatabasePathConfigurationService` / `DatabasePathConfigurationService`
- [x] `IDatabasePathSwitchService` / `DatabasePathSwitchService` — normalisierter Pfadvergleich, Beschreibbarkeitsprobe, GUID-`TempCopyPath`, Save-Fehler ohne Neustart; neu: `CancellationToken`-Parameter wird tatsächlich genutzt (`ct.ThrowIfCancellationRequested()` an drei Stellen, `DatabasePathSwitchService.cs:21,70,92`) und Ergebnisobjekt trägt `TechnicalDetails` getrennt von der benutzerfreundlichen `ErrorMessage`
- [x] `PendingDatabaseCopyProcessor` — unverändert plankonform: `Pooling=false` in beiden Verbindungen (`PendingDatabaseCopyProcessor.cs:183,189`), Quelle `SqliteOpenMode.ReadWrite`, atomarer `File.Move(tempCopyPath, targetPath, overwrite: false)` (Zeile 205), `catch (Exception)` (Zeile 91), bounded wait 60 s mit Seam `WaitForProcessExitOverride` (Zeilen 21,25,114), Konstante `RestartWaitPidVariable` (Zeile 19)
- [x] `IApplicationRestartService` / `WpfApplicationRestartService` — Wait-PID ins Kind-Environment (`WpfApplicationRestartService.cs:58`), Start vor Shutdown, interner Seam, kein Recording-Adapter
- [x] `TestModeDetector` — Oder-Verknüpfung der beiden Testvariablen
- [x] `DatabasePathModeOption` — Labels jetzt laienverständlich: „Automatisch getrennt (Standard)" / „Eigener Speicherort" (`DatabasePathModeOption.cs:16-17`)
- [x] `DatabaseCopyDecisionDialog` (+ ViewModel) — drei Schaltflächen mit AutomationProperties.Name, `TextWrapping="Wrap"` am Meldungstext, feste Breite 520 mit `SizeToContent="Height"` (geometriefestes Layout)

### Änderungen an bestehenden Klassen

- [x] `DatabasePathResolver.ResolvePath` — Priorität unverändert verifiziert: Test-Override > Custom > automatische Trennung (`DatabasePathResolver.cs`, ResolvePath-Rumpf)
- [x] `App.StartupAsync` — Kopierabarbeitung vor `Host.CreateDefaultBuilder()` (`App.xaml.cs:83` vs. 89), Rollback-Fehlermeldung „Datenbankübernahme fehlgeschlagen" nach MainWindow-Anzeige (Zeile 150)
- [x] `App.ConfigureServices` — Bootstrap-Load + Resolver-Übergabe (Zeilen 230-231), `TestModeDetector.IsTestMode()` (Zeile 343), DI-Registrierung aller drei neuen Dienste (Zeilen 422-424), kein Testadapter
- [x] `PluginManager.IsTestMode` / `TerminalSessionService.SelectBackend` — Delegation an `TestModeDetector` (unverändert)
- [x] `SettingsViewModel` — alle fünf Datenbankpfad-Eigenschaften vorhanden (`SettingsViewModel.cs:135-163`); `ValidateCustomDatabasePath` prüft Pflichtfeld/rooted/ungültige Zeichen/`GetFullPath`-Probe/`.db`-Endung auf dem **expandierten** Pfad; neu: `ExpandCustomDatabasePath` (`Environment.ExpandEnvironmentVariables`, Zeile 1072) mit Rückschreiben des aufgelösten Pfads in das Eingabefeld; `ApplyDatabasePathSwitchAsync` orchestriert Drei-Wege-Dialog (mit erklärenden Aufzählungspunkten und Nennung des wirksamen Pfads), Cancel-Feld-Rücksetzung mit präzisierter Erfolgsmeldung, Ja/Nein-Neustart-Entscheidung über `ConfirmDialog` „Neustart erforderlich" (Zeile 1134) — „Nein" = gespeicherte Konfiguration wirkt beim nächsten regulären Start, Restart-Fehlschlag → manuelle Handlungsanweisung, `InvalidTarget`/`SaveFailed` → benutzerfreundliche `ErrorMessage` mit `TechnicalDetails` ins Log statt an den Anwender (Zeilen 1151-1159)
- [x] `SettingsView.xaml` — Gruppe „Datenbank" mit allen drei AutomationProperties.Name, Hinweistext zu Neustart-Wirksamkeit/Installationsbezug/Mehrinstanz-Verhalten (inkl. neuem Hinweis auf später selbst neu starten und andere geöffnete Fenster), `TextWrapping="Wrap"` an der wirksamen Pfad-Anzeige in einem zweispaltigen Grid (Zeilen 364-379), Beispieltext mit `%LocalAppData%`-Hinweis
- [x] `IDialogService.ShowDatabaseCopyDecisionDialog` / `WpfDialogService` — deklariert und implementiert
- [x] `WpfTestBase` — `UseEffectiveTestDbPath` (Zeile 435), `AttachToRestartedApp` (Zeile 451), `CloseRestartedAppAndWait` (Zeile 508); `LaunchApp` erweitert um `appExecutablePathOverride` (für die isolierte App-Kopie) und um die **RESTART_WAIT_PID-Isolation**: nicht explizit gesetzte Warte-PID wird im Kindprozess entfernt, damit parallel laufende Unit-Tests des Kopierprozessors keinen E2E-App-Start bis zu 60 s blockieren können (`WpfTestBase.cs`, LaunchApp-Kommentar + `startInfo.Environment.Remove`)

### Tests — Runde-1-Lücken geschlossen

- [x] **BoundingBox-Geometrie des Drei-Wege-Dialogs** — `AssertDialogContentWithinBounds` (`E2E_DatabasePathSettings.cs:303-324`) prüft alle sichtbaren Buttons und Texte vollständig innerhalb der Dialoggrenzen und wird in **allen drei Dialog-Phasen** aufgerufen: Übernehmen (Zeile 104), Frisch starten (Zeile 131), Abbrechen (Zeile 155). Lücke aus Runde 1 geschlossen.
- [x] **Automatic-Modus-E2E (Akzeptanzszenario 6)** — Phase 8 (`E2E_DatabasePathSettings.cs:216-231`): Die App läuft als **isolierte Kopie im Temp-Verzeichnis** (`CreateIsolatedAppCopy`, Zeilen 247-281 — ohne `version.json` und ohne Build-Verzeichnis-Datenbank), sodass der automatische Pfad real und gefahrlos prüfbar ist. Der Moduswechsel auf „Automatisch getrennt (Standard)" bei bereits gleichem wirksamem Pfad wird gespeichert, ohne dass Übernahme- oder Neustartdialog erscheinen (Fenstertitel-Enumeration als Negativnachweis), ohne Neustart (PID-/HasExited-Assertion), mit `DatabaseEffectivePath` = automatischem Pfad und persistiertem Modus `Automatic` in der Bootstrap-Datei. Die in Runde 1 geforderte sichere Ausgestaltung ohne gefährliche Build-Verzeichnis-Datenbank ist exakt so umgesetzt. Lücke geschlossen.
- [x] **Unit-Tests der syntaktischen Validierung** — `SettingsViewModelDatabasePathTests.cs` (neu, 13 Testfälle): Theory `SaveAsync_ShouldRejectSyntacticallyInvalidCustomDatabasePath` mit 6 InlineData (Pflichtfeld null/leer/whitespace, rooted, ungültige Zeichen, `.db`-Endung) inkl. Negativnachweis, dass der Wechsel-Service nie aufgerufen wird; dazu Orchestrations-Tests: Umgebungsvariablenexpansion, Neustart bei Ja, kein Neustart bei Nein (mit exakter Erfolgsmeldung), Fehler ohne Neustart bei InvalidTarget/SaveFailed, Cancel-Feld-Rücksetzung, manueller Neustart-Hinweis bei Restart-Fehlschlag. Lücke geschlossen.
- [x] Alle übrigen Test-Planelemente unverändert vorhanden: `TestModeDetectorTests` (3), `DatabasePathResolverTests` (7 bestehende + 4 neue Gruppen), `DatabasePathConfigurationStoreTests` (7), `PendingDatabaseCopyProcessorTests` (12), `DatabasePathSwitchServiceTests` (11 inkl. `PrepareSwitch_ShouldReportNoChange_WhenPathsDifferOnlyInCasingOrForm`), `ApplicationRestartServiceTests` (2), `Settings_GeneralContainsOnlyExistingSection_E2E` mit Override-Anzeige (`E2E_SettingsFeatureFlags.cs:25-29`)
- [x] `General_DatabasePathSwitch_E2E` — [Fact] in `MainTest.cs:46`, konsolidierte Methode mit `finally`-Cleanup; Startkontext `SOFTWARESCHMIEDE_TEST_MODE=1`, `SOFTWARESCHMIEDE_TEST_DB_PATH`=null, Bootstrap-Override; drei echte Selbst-Neustarts mit Attach

### Akzeptanzszenarien 1–8 mit Testnachweis

- [x] Szenario 1 (Happy Path mit Übernahme) — E2E Phase 2 inkl. Ordnungsinvarianten-Nachweis (Projektbestand sichtbar + neuer wirksamer Pfad + alte Datei erhalten)
- [x] Szenario 2 (Frisch starten) — E2E Phase 3 (leerer Bestand nach Neustart)
- [x] Szenario 3 (Zieldatei vorhanden) — E2E Phase 7 (kein Dialog, direkter Neustart-Hinweis, Bestand der Zieldatenbank sichtbar) + `ProcessPendingCopy_ShouldRetryCleanly_WhenStaleCopyingFragmentExists`
- [x] Szenario 4 (Abbruch) — E2E Phase 4 (kein Neustart, Felder zurückgesetzt, keine Datei wirksam)
- [x] Szenario 5 (Ungültiger Pfad) — E2E Phase 5 + 6 syntaktische Theory-Fälle + semantische Service-Theories
- [x] Szenario 6 (Unverändertes Verhalten / Automatic) — E2E Phase 6 (unverändertes Speichern) + Phase 8 (Automatic-Modus) + Override-Anzeige im bestehenden Bündel + Normalisierungs-Unit-Test
- [x] Szenario 7 (Rollback) — E2E Phase 1 (geseedeter Zielkonflikt, sichtbare Fehlermeldung, Konfliktdatei bytegenau unversehrt) + Rollback-Integrationstests
- [x] Szenario 8 (Testinfrastruktur-Priorität) — `ResolvePath_ShouldReturnOverride_WhenTestDbPathAndCustomConfigAreSet`; Resolver-Priorität im Code verifiziert

### Designinvarianten und Scope-Ausschlüsse — keine Verletzung durch Iteration 2

- Kein Ordnerbrowser/Verzeichnis-Auswahldialog eingebaut (kein `OpenFileDialog`/`FolderBrowser` im Datenbankpfad-Kontext auffindbar) — Scope-Ausschluss 6 gewahrt
- `SOFTWARESCHMIEDE_TEST_DB_PATH` behält höchste Priorität (Resolver unverändert) — Scope-Ausschluss 7 gewahrt
- Atomare Speicherung, `Pooling=False`, atomarer Move, Kopie vor Host-Aufbau, Selbstkopie-Schutz — alle stichprobenartig reverifiziert, unverändert intakt
- Kein Verschieben/Löschen der Quelldatenbank eingeführt — Scope-Ausschluss 2 gewahrt (E2E assertet sogar den Erhalt der alten Datei)

## Offene Aufgaben

- [ ] `Vollständiger Verifikationslauf (Planaufgabe 13 / Tasks #37)` — **teilweise umgesetzt (kein Code-Mangel, offener Vollzug/Nachweis)**: Für die Runde 2 liegen in `test-results/` lediglich `build-r2.log` (0 Warnungen/0 Fehler — allerdings nur 5,9 s, also inkrementell) und eine leere `format-verify-r2.log` vor. Die behaupteten Lane-Ergebnisse der Runde 2 (Regular-Lane 3107/3107, Feature-E2E nach der Umbauung grün) haben **keine Artefakte** im Repo; die vorhandenen Lane-Protokolle (`regular-lane-issue541.trx` 3094/3094, `osinterface-lane-issue541.trx` mit 3 fachfremden, im Rerun grünen Fehlschlägen) stammen aus Runde 1 und decken den umgebauten E2E-Test (isolierte App-Kopie, neue Phasen) nicht ab. Im Review nicht verifizierbar (reine Laufzeitaussage); die Arithmetik 3094 + 13 neue Tests = 3107 ist allerdings exakt konsistent mit der Implementierer-Angabe.

## Hinweise

- **Ja/Nein-Neustart-Entscheidung statt reinem Hinweisdialog:** Der Plan (Programmablauf Schritt 6) beschreibt einen Hinweisdialog „Die Anwendung wird jetzt neu gestartet". Iteration 2 hat daraus auf Usability-Review-Befund eine echte Ja/Nein-Entscheidung gemacht — „Nein" lässt die bereits atomar gespeicherte Konfiguration beim nächsten regulären Start wirken (inkl. Abarbeitung einer ausstehenden Kopie). Das ist eine bewusste, fachlich korrekte Verhaltenserweiterung über den Plan hinaus (kein Verstoß gegen die Happy-Path-Ordnung: Bei „Ja" gilt exakt der Planfluss), sollte aber im Plan nachgezogen werden.
- **Automatic-E2E-Assertion nicht diskriminierend an einer Stelle:** In Phase 8 ist der Custom-Pfad bewusst exakt der automatische Pfad — die Anzeige-Assertion `Assert.Equal(automaticPath, ...)` könnte einen Resolver-Fehler (CustomPath trotz Modus Automatic weiterverwendet) nicht erkennen. Das ist durch die umfangreichen Resolver-Unit-Tests (Custom/Automatic/null-Konfiguration) ausreichend abgedeckt und die einzig sichere Ausgestaltung ohne Build-Verzeichnis-Datenbank; zudem beweist die Bootstrap-Assertions des persistierten Modus den tatsächlichen Moduswechsel. Kein Mangel, dokumentierte Bewusstseinsentscheidung.
- **Umgebungsvariablenexpansion** ist eine sinnvolle Erweiterung über den Plan hinaus (Plan kannte nur syntaktische Validierung der Roheingabe); sie ist konsistent in Validierung und Persistenz verankert und durch eigenen Unit-Test abgesichert. Der Beispieltext in der UI dokumentiert sie anwendersichtbar. Der Plan sollte nachgezogen werden.
- **Phasennummerierung im E2E** ist kosmetisch inkonsistent (Kommentar „Phase 8" für die Pfadanzeige-BoundingBox steht vor „Phase 7"); die Ausführungsreihenfolge ist korrekt.
- Die Behauptungen zu Build-/Testergebnissen der Runde 2 wurden nicht verifiziert (reine Leseprüfung laut Aufgabenstellung) — vor Abschluss müssen die Runde-2-Lane-Artefakte abgelegt bzw. die Lanes synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` nachgeholt und in `test-results` dokumentiert werden.
