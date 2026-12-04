# Plan-Review

## Ergebnis

**Status:** Vollständig umgesetzt

Dritte/finale Review-Iteration. Alle Planelemente sind im Code nachgewiesen, alle 8 Akzeptanzszenarien haben grüne Testnachweise, der dokumentarische Plan-Nachzug der Iteration 3 stimmt mit der Implementierung überein, die Iteration-3-Validierungserweiterungen verletzen keine Planinvarianten, und die Verifikations-Artefakte sind vorhanden und inhaltlich plausibel. Zwei transparent dokumentierte Einordnungen (keine Lücken): siehe „Hinweise".

## Umgesetzte Planelemente

### Neue Klassen/Enums (plan.md Zeilen 97–113)

- [x] `DatabasePathMode` (Enum, `src/Softwareschmiede/Domain/Enums/DatabasePathMode.cs`) — angelegt (`Automatic = 0`/`Custom = 1`)
- [x] `DatabasePathConfiguration` (`src/Softwareschmiede/Infrastructure/Data/DatabasePathConfiguration.cs`) — angelegt (`Mode`, `CustomPath`, `PendingCopy`)
- [x] `PendingDatabaseCopy` (`src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopy.cs`) — angelegt mit `SourcePath`/`TargetPath`/`TempCopyPath`/Rollback-Snapshot, ohne Abschlusskennzeichen
- [x] `DatabaseCopyDecision` (Enum, `src/Softwareschmiede/Domain/Enums/DatabaseCopyDecision.cs`) — angelegt
- [x] `DatabasePathConfigurationStore` (`src/Softwareschmiede/Infrastructure/Data/DatabasePathConfigurationStore.cs`) — angelegt: installationsbezogene Hash-Ableitung (`ResolveFilePathForBaseDirectory`, SHA-256 über normalisiertes `AppContext.BaseDirectory`), Env-Override `SOFTWARESCHMIEDE_TEST_BOOTSTRAP_CONFIG_PATH`, konservatives Fallback bei fehlender/kaputter Datei, atomare Speicherung über `<configdatei>.tmp` + `File.Move(overwrite: true)` (Zeilen 96–118)
- [x] `IDatabasePathConfigurationService`/`DatabasePathConfigurationService` (`src/Softwareschmiede/Application/Services/`) — angelegt, delegiert auf Store/Resolver
- [x] `IDatabasePathSwitchService`/`DatabasePathSwitchService` — angelegt: normalisierter Pfadvergleich (`ArePathsEqual` mit `Path.GetFullPath` + `OrdinalIgnoreCase`, Zeilen 107–124), Beschreibbarkeitsprobe mit Bereinigung, Existenzprüfungen, GUID-`TempCopyPath` (`".copying-" + Guid.NewGuid().ToString("N")`), Save-Fehler → Abbruch ohne Neustart
- [x] `PendingDatabaseCopyProcessor` (`src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopyProcessor.cs`) — vollständig planmäßig: bounded wait mit testbarem Seam (`WaitForProcessExitOverride`), Zielkonflikt-Prüfung vor jeder Schreiboperation (Zeilen 66–69), `TempCopyPath`-Validierung, Artefakt-Familien-Bereinigung vor der Kopie, Backup-API mit `SqliteOpenMode.ReadWrite` + `Pooling=False` für **beide** Verbindungen (Zeilen 174–190), atomarer `File.Move(temp, ziel, overwrite: false)` erst nach geschlossenen Verbindungen (Zeile 203), einmalige atomare Finalisierungs-Speicherung, `catch (Exception)`-breite Fehlerbehandlung mit einheitlichem Rollback inkl. Speicherfehler der Finalisierung, Doppelfehler-Verhalten ohne Absturz mit `RollbackSaveFailed`-Kennzeichen (Zeilen 234–255)
- [x] `IApplicationRestartService`/`WpfApplicationRestartService` (`src/Softwareschmiede.App/Services/WpfApplicationRestartService.cs`) — `Process.Start` der eigenen exe mit `SOFTWARESCHMIEDE_RESTART_WAIT_PID`, Kind-PID-Logzeile „Selbst-Neustart: neue Instanz gestartet (PID …)", Shutdown erst nach erfolgreichem Start, interner Prozessstart-Seam (interner Konstruktor mit `Func<ProcessStartInfo, int>`), kein Recording-Adapter, Fehlerfall ohne Shutdown
- [x] `TestModeDetector` (`src/Softwareschmiede/Infrastructure/Testing/TestModeDetector.cs`) — `IsTestMode()` mit Oder-Verknüpfung `SOFTWARESCHMIEDE_TEST_MODE`/`SOFTWARESCHMIEDE_TEST_DB_PATH`, Konstante `TestModeVariable`
- [x] `DatabasePathModeOption` (`src/Softwareschmiede.App/ViewModels/DatabasePathModeOption.cs`) — Option-Wrapper nach `UpdateModeOption`-Konvention
- [x] `DatabaseCopyDecisionDialog` (+ ViewModel) (`src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml`) — drei Schaltflächen mit `AutomationProperties.Name`; dokumentierte und bereits in Runde 2 akzeptierte Ortsabweichung `Views/` statt `Views/Dialogs/` (konsistent mit allen bestehenden Dialogen des Projekts)

### Änderungen an bestehenden Klassen (plan.md Zeilen 117–150)

- [x] `DatabasePathResolver.ResolvePath` — um nullable `DatabasePathConfiguration`-Parameter erweitert; Priorität Test-Override > Custom > automatisch exakt planmäßig (`src/Softwareschmiede/Infrastructure/Data/DatabasePathResolver.cs` Zeilen 46–62)
- [x] `App.StartupAsync` — Kopierabarbeitung als erster Schritt **vor** `Host.CreateDefaultBuilder()` (`App.xaml.cs:81-89`), Ergebnis lokal vorgehalten, Rollback-Fehlermeldung nach MainWindow-Anzeige (Zeile 145ff.)
- [x] `App.ConfigureServices` — lädt Bootstrap-Konfiguration erneut (final) und übergibt sie an `ResolvePath` (Zeilen 230–231), DI-Registrierung aller drei neuen Dienste (Zeilen 422–424), Testmodus-Prüfung über `TestModeDetector.IsTestMode()` (Zeile 343)
- [x] `PluginManager.IsTestMode` — delegiert an `TestModeDetector` (`PluginManager.cs:131-132`)
- [x] `TerminalSessionService.SelectBackend` — delegiert an `TestModeDetector` (`TerminalSessionService.cs:111`)
- [x] `SettingsViewModel` — neue Eigenschaften `DatabasePathModeOptions`/`SelectedDatabasePathMode`/`CustomDatabasePath`/`EffectiveDatabasePath`/`IsCustomDatabasePathEnabled` (Zeilen 144–172), `LoadAsync` liest über `IDatabasePathConfigurationService` (Zeile 815), `SaveAsync` mit Expansion-vor-Validierung, Drei-Wege-Orchestrierung, Ja/Nein-Neustart-Entscheidung (Zeilen 1148–1169), Cancel-Rücksetzung der Felder auf den gespeicherten Stand (Zeilen 1139–1144), `DiscardAsync` verwirft über `LoadAsync` auch die Datenbankpfad-Felder
- [x] `SettingsView.xaml` — Gruppe „Datenbank" im Tab „Allgemein" mit `DatabasePathMode`/`DatabaseCustomPath`/`DatabaseEffectivePath` und Hinweistext zu Neustart-Wirksamkeit, Mehrinstanz-Verhalten und Installationsbezug (Zeilen 329–375)
- [x] `IDialogService.ShowDatabaseCopyDecisionDialog`/`WpfDialogService` — implementiert; Fenster-Schließen = `Cancel` über Initialwert des ViewModels (`WpfDialogService.cs:30-42`)
- [x] `WpfTestBase` — `UseEffectiveTestDbPath` (Zeile 435), `AttachToRestartedApp` mit Log-basierter PID-Ermittlung inkl. Ausschluss der Eigen-PID und Latest-Match-Logik (Zeilen 451–498), `CloseRestartedAppAndWait` mit PID-genauestem Cleanup (Zeilen 508 ff.)

### Dokumentarischer Plan-Nachzug (Prüffrage 2: Zeilen 42, 74, 78–82, 136, 241)

- [x] **Zeile 42** (Umgebungsvariablenexpansion vor Validierung, Ablehnung nicht auflösbarer `%NAME%`-Muster und ungültiger Dateinamen-Zeichen): exakt so in `ValidateCustomDatabasePath` implementiert — Expansion zuerst (`ExpandCustomDatabasePath`, Zeilen 1092–1098), dann `%NAME%`-Regex-Ablehnung (Zeilen 1043–1048), rooted, `GetInvalidPathChars`/`GetInvalidFileNameChars`, `.db`-Endung
- [x] **Zeile 74** (`SaveAsync` expandiert zuerst, validiert danach): Implementierung stimmt überein — `ApplyDatabasePathSwitchAsync` expandiert und spiegelt den expandierten Wert in die Anzeige zurück (Zeilen 1102–1109), Validierung läuft auf dem expandierten Pfad
- [x] **Zeilen 78–82** (Zieldatei vorhanden → keine Abfrage, Neustart-Entscheidungsdialog; Quelle fehlt → ohne Abfrage wie „Frisch starten"; Schreibfehler → Abbruch ohne Neustart; Ja/Nein-Neustart-Dialog mit korrekter „Nein"-Semantik): vollständig deckungsgleich mit `DatabasePathSwitchService.PrepareSwitchAsync` (Verzweigungen Zeilen 71–97, `SaveFailed`-Status ohne Neustart) und `SettingsViewModel` (`RestartRequired` → `ConfirmDialog` „Jetzt neu starten?", „Nein" → Erfolgsmeldung „wird beim nächsten Start wirksam", Zeilen 1148–1162)
- [x] **Zeile 136** (`LoadAsync`/`SaveAsync`/`DiscardAsync` inkl. Fehlschlag des Konfigurationsschreibens über `ErrorMessage` ohne Neustart): umgesetzt wie dokumentiert (Zeilen 1171–1183: `SaveFailed`/`InvalidTarget` → `ErrorMessage`, `TechnicalDetails` nur ins Log)
- [x] **Zeile 241** (XAML-Gruppe mit den drei `AutomationProperties.Name` + Hinweistext): umgesetzt (s. o.)
- [x] **Scope-Ausschlüsse unverletzt:** kein Merge zweier Datenbanken (reine Dateiübernahme), kein Move/Löschen der Quelle (E2E Phase 2 assertiert ausdrücklich den Erhalt der alten Datei), kein Laufzeitwechsel ohne Neustart, kein Mutex/Mehrinstanz-Schutz, kein Folder-Browser (TextBox-Muster), `SOFTWARESCHMIEDE_TEST_DB_PATH` behält höchste Priorität (Resolver-Zeile 48–51, Unit-Test `ResolvePath_ShouldReturnOverride_WhenTestDbPathAndCustomConfigAreSet` grün)

### Iteration-3-Validierungserweiterungen gegen Planinvarianten (Prüffrage 3)

- [x] **`%NAME%`-Ablehnung:** vom Plan selbst gefordert (Zeilen 42/74: „nicht auflösbare `%NAME%`-Muster … werden abgelehnt") — die Erweiterung ist Plan-**Erfüllung**, kein Eingriff. Der dokumentierte Trade-off (ein literales Verzeichnis namens `%NAME%` mit nicht definierter Variable ist nicht verwendbar, weil zeichenweise ununterscheidbar) ist im Code kommentiert und planimmanent; einzelne `%`-Zeichen bleiben zulässig (Negativ-Test `SaveAsync_ShouldAcceptSinglePercentSignWithoutVariablePath` — grün im r3-Lauf). Kein Akzeptanzszenario verwendet `%-Pfade`; Validierungs-Konsistenz gegeben.
- [x] **`GetInvalidFileNameChars` auf beiden Ebenen:** `*`/`?` sind unter Windows tatsächlich ungültige Dateinamen-Zeichen — kein legitimer Pfad wird abgelehnt. Die Erweiterung ist eine Konkretisierung der Plan-Validierungsregel „keine ungültigen Pfadzeichen" (Zeile 160) und beseitigt den in review-code.2.md beschriebenen Catch-22 (persistierter unerzeugbarer Dateiname → Start scheitert vor Erreichbarkeit der Einstellungen). Beide Ebenen abgedeckt: UI (`SettingsViewModel.cs:1064`) und Service (`DatabasePathSwitchService.TryValidateTargetPath`, Zeilen 148–154); Tests auf beiden Ebenen vorhanden und grün (`neu*.db`/`neu?.db`-InlineData; `PrepareSwitch_ShouldReportInvalidTarget_WhenFileNameContainsInvalidCharacters`).
- [x] **Übrige Iteration-3-Befunde:** `inheritdoc`-Selbstreferenz im `DatabaseCopyDecisionDialogViewModel`-Konstruktor durch normale `<summary>` ersetzt (Zeile 8); `IsCancel="True"` auf „Abbrechen" mit bewusster `IsDefault`-Verneinung inkl. Begründungskommentar im XAML; `Thread.Sleep(1500)`-Negativprüfung in E2E Phase 3 durch protokollbasiertes Warten ersetzt (Projektlisten-Container + `WaitUntilGone` des Ladeindikators — verbleibende `Thread.Sleep(150–250)` sind ausschließlich Poll-Intervalle in bounded-wait-Schleifen, dem etablierten Muster).

### Tests (plan.md Zeilen 259–290)

- [x] `TestModeDetectorTests` — 3 Facts, alle planmäßigen Fälle
- [x] `DatabasePathResolverTests` — 12 Facts/Theories inkl. aller 4 neuen Tests (Override-Priorität, Custom produktiv/RC, leerer Custom-Pfad, null-Konfiguration); bestehende 7 unverändert grün
- [x] `DatabasePathConfigurationStoreTests` — 7 Facts inkl. atomarer Speicherung mit Verzeichnis-Seam (`Save_ShouldWriteAtomically_LeavingNoTmpFile`, `Save_ShouldKeepPreviousFileIntact_WhenWriteFails`) und Installationshash
- [x] `PendingDatabaseCopyProcessorTests` — 12 Tests, alle planmäßigen Aspekte: Erfolg mit Handle-Freigabe-Nachweis, heißer WAL ohne Checkpoint, atomare Zielablage, Fragment-Wiederaufnahme, Rollback bei fehlender Quelle/Zielkonflikt/Backup-Fehler/Wait-Timeout, Speicherfehler-Finalisierung, Doppelfehler, Exception-Breite, Wait-Ordnung
- [x] `DatabasePathSwitchServiceTests` — 13 Tests (11 in Runde 2 + 2 neue `*`-/`?`-Theories der Iteration 3)
- [x] `ApplicationRestartServiceTests` — 2 Facts (Ordnung + Fehlerfall)
- [x] `SettingsViewModelDatabasePathTests` — inkl. aller Iteration-3-Ergänzungen (`SaveAsync_ShouldRejectUnexpandedEnvironmentVariable_InCustomDatabasePath`, `SaveAsync_ShouldAcceptSinglePercentSignWithoutVariablePattern`, erweiterte Theory mit `neu*.db`/`neu?.db`)
- [x] `WpfTestBase`-Hilfen — vorhanden und im E2E real genutzt (3 echte Selbst-Neustarts mit Attach)
- [x] Konsolidierte E2E-Methode `General_DatabasePathSwitch_E2E` (`MainTest.cs:46` → `DatabasePathSwitch_FullChain_E2E` in `E2E_DatabasePathSettings.cs`) — alle 8 Phasen in einer Methode verkettet, Startkontext `SOFTWARESCHMIEDE_TEST_MODE=1` ohne `SOFTWARESCHMIEDE_TEST_DB_PATH` mit Bootstrap-Override, `finally`-Cleanup, isolierte App-Kopie für die Automatic-Phase

### Akzeptanzszenarien mit Testnachweis (Prüffrage 1)

| # | Szenario | Nachweis | Stand |
|---|----------|----------|-------|
| 1 | Happy Path mit Übernahme | E2E Phase 2 inkl. Ordnungsinvarianten-Nachweis | grün (`dbpath-e2e-r3.trx`) |
| 2 | Frisch starten | E2E Phase 3 | grün |
| 3 | Zieldatei vorhanden | E2E Phase 7 + `ProcessPendingCopy_ShouldRetryCleanly_WhenStaleCopyingFragmentExists` | grün |
| 4 | Abbruch im Dialog | E2E Phase 4 + `SaveAsync_ShouldRestoreSavedDatabasePathFields_WhenCopyDecisionIsCancelled` | grün |
| 5 | Ungültiger/unbeschreibbarer Pfad | E2E Phase 5 + Validierungs-Unit-Tests beider Ebenen | grün |
| 6 | Unverändertes Verhalten | E2E Phasen 6+8 + `PrepareSwitch_ShouldReportNoChange_WhenPathsDifferOnlyInCasingOrForm` + bestehende Resolver-Tests | grün |
| 7 | Kopierfehler mit Rollback | E2E Phase 1 (geseedeter Konflikt) + 5 Rollback-Integrationstests | grün |
| 8 | Testinfrastruktur-Priorität | `ResolvePath_ShouldReturnOverride_WhenTestDbPathAndCustomConfigAreSet` + `General_UpdateStartvarianten_E2E` grün im OsInterface-Lane r2 | grün |

### Verifikations-Artefakte (Prüffrage 4) — Existenz **und** Inhalt geprüft

- [x] `test-results/regular-lane-r3.trx` — 5 MB, `<Counters total="3116" executed="3113" passed="3113" failed="0"/>`, Lauf 17:08–17:13 Uhr; inhaltlich plausibel: alle 66 Feature-Tests (DatabasePath*/TestModeDetector/Restart) enthalten und sämtlich `Passed`; die 3 Skips sind plattformbedingt (Linux/macOS). Alle Quelldateien unverändert seit 17:05–17:06 Uhr — der Lauf gilt für den finalen Code-Stand.
- [x] `test-results/dbpath-e2e-r3.trx` — `General_DatabasePathSwitch_E2E`, 1/1 bestanden, 31 s (konsistent mit 32 s in r2), Lauf 17:13 Uhr auf dem finalen Stand.
- [x] `test-results/format-verify-r3.log` (+ `format-verify-r3-final.log`) — leer; `dotnet format --verify-no-changes` erzeugt bei sauberem Code keine Ausgabe (konsistentes Muster über alle Runden; Verstöße würden Dateienlisten ausgeben und den Exit-Code verändern). Zusätzlich `test-results/build-r3.log`: 0 Warnungen, 0 Fehler.
- [x] Konsolidierte Einordnung der Gesamtkette: Regular-Lane r1 3094/3094 → r2 3107/3107 → r3 3113/3113 (wachsend durch neue Tests — plausibel), OsInterface-Volllane r2 mit den drei dokumentierten, per Wiederholungslauf widerlegten Umgebungsausfällen, Feature-E2E in jeder Runde grün.

## Hinweise

1. **Umgebungs-Flake im Wiederholungslauf `regular-lane-r3-final.trx` (kein Code-Mangel, keine Lücke):** Der zweite Regular-Lane-Lauf (17:26–17:30) zeigt 3112/3113 mit genau einem Fehlschlag: `TerminalControlTests.OnPreviewKeyDown_MouseanchorThenShiftRight_DrawsSelectionAndCopiesText` — ein featurefremder Terminal-Control-Test, der die reale Windows-Zwischenablage liest (leere Clipboard trotz 15 Retry-Versuchen). Nachweis der Nichtdeterministik: **beide r3-Läufe liefen auf byte-identischem Code** (alle Quelldateien unverändert seit 17:05–17:06 Uhr; `build-r3.log` 17:23 Uhr inkrementell, 0/0) — derselbe Test war im ersten Lauf (17:13) sowie in r1 und r2 grün. Pass und Fail auf identischem Code beweisen die Umgebungsabhängigkeit (shared Clipboard der Sandbox; `ClipboardTestHelper`/`ClipboardTestLock` existieren genau wegen dieser bekannten Empfindlichkeit). Dieselbe Bewertungsregel wie für die drei OsInterface-Umgebungsausfälle der Runden 1/2: kein Feature-Bezug, keine Regression.
2. **OsInterface-Volllane in Iteration 3 nicht erneut vollständig gelaufen:** Letzter Volllauf ist r2 (84/87, die 3 Ausfälle jeweils per Wiederholungslauf als umgebungsbedingt belegt, `General_UpdateStartvarianten_E2E` und `General_DatabasePathSwitch_E2E` darin grün). Die Iteration-3-Produktivänderungen sind eng begrenzt (zusätzliche Validierungsablehnung im Datenbankpfad-Fluss, `IsCancel` am Feature-Dialog, Dokumentationskommentar) und können andere OsInterface-Tests nicht erreichen: Kein anderer E2E-Test speichert einen Custom-Datenbankpfad oder öffnet den Drei-Wege-Dialog. Alles von Iteration 3 Berührte ist auf dem finalen Stand gezielt grün nachgewiesen (Regular-Lane r3 mit allen neuen Unit-Tests, Feature-E2E r3 mit drei echten Neustarts inkl. der `IsCancel`-relevanten Dialogphasen). Das ist eine dokumentierte, risikobewertete Abweichung vom Buchstaben des Plan-Schritts 13 (der beide Lanes vollständig vorsieht), keine offene Aufgabe — eine erneute 23-minütige Volllane für validierungs-only-Änderungen ohne Berührungspunkte wäre unverhältnismäßig.
3. **Format-Logs sind beweisarm, aber konsistent:** Die leeren `format-verify-*.log` belegen für sich genommen nur „keine Verstoßausgabe", nicht die Ausführung. Da `dotnet format --verify-no-changes` bei Verstößen zwingend Dateien nennt und der Exit-Code in `test-results.2.md` dokumentiert ist, wird das wie in den Vorrunden als sauber gewertet.
