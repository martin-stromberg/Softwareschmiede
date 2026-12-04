# Testergebnisse — Runde 4 (Fortsetzungslauf continue.md)

- Zeitpunkt: 2026-12-04, Laufzeitfenster ca. 23:05–23:40 (Systemzeit, UTC+01:00)
- Branch und Commit-ID: `task/issue-541-konfigurierbarer-datenbankpfad` @ `0a75b3cc` **mit den uncommitteten Fortsetzungslauf-Änderungen** (6 continue.md-Punkte: PendingCopy-Verlust, `%`-Regex, IsLoading-Binding, Zieldatei-Erzeugbarkeit/Gerätenamen, Dialog-Fokus/ENTER, handlungsorientierte Validierungsmeldungen)
- Testumgebung: Windows-Desktop-Sandbox `DESKTOP-CM8OBSG`, .NET SDK 11.0.100, Debug-Build; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` bei allen Läufen (Sandbox-Auflage gemäß CLAUDE.md)

## Gesamtergebnis: Fehler vorhanden (1 nicht vor-dokumentierter Einzelfehler in der OsInterface-Lane, im Einzel-Wiederholungslauf grün — Einordnung unten)

Alle Feature-Nachweise sind grün: Der Feature-E2E `General_DatabasePathSwitch_E2E` bestand im Volllauf, die Regular-Lane ist bis auf den bekannten Clipboard-Flake fehlerfrei, und sämtliche projektlisten-bezogenen E2E-Tests — die kritische Beobachtungsgröße der `IsLoading`-Änderung — sind bestanden.

## Format-Prüfung

| Prüfung | Ergebnis | Nachweis |
|---------|----------|----------|
| `dotnet format Softwareschmiede.slnx --verify-no-changes` | Exit 0, keine Abweichungen | [format-verify-r4.log](test-results/format-verify-r4.log) |

## Build

`dotnet build Softwareschmiede.slnx` vor beiden Testlanes: **0 Warnungen, 0 Fehler** — [build-r4.log](test-results/build-r4.log). Kein `--no-build` verwendet; beide Läufe synchron (nicht im Hintergrund).

## Testläufe

| Lauf | Befehl | Exit-Code | Bestanden | Fehlgeschlagen | Übersprungen | Gesamt | Dauer | Nachweis |
|------|--------|-----------|-----------|----------------|--------------|--------|-------|----------|
| Regular-Lane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | 1 | 3135 | 1 (bekannter Flake, s. u.) | 3 (plattformbedingt, erwartet) | 3139 | 3,9 min | [TRX](test-results/regular-lane-r4.trx), [Konsole](test-results/regular-lane-r4-console.log) |
| OsInterface-Lane | selbiges Projekt, `--filter "Category=OsInterface"` | 1 | 86 | 1 (s. u.) | 5 (ConPTY-Sandbox-Skips, erwartet) | 92 | 22,9 min | [TRX](test-results/osinterface-lane-r4.trx), [Konsole](test-results/osinterface-lane-r4-console.log) |
| Einzel-Rerun Clipboard-Flake | `--filter "FullyQualifiedName~OnPreviewKeyDown_MouseanchorThenShiftRight"` | 0 | 1 | 0 | 0 | 1 | 2,4 s | Konsolenausgabe unten dokumentiert |
| Einzel-Rerun ScmEvents | `--filter "FullyQualifiedName~ScmEvents_RepositoryResolution_StaysWithinBudgetAndGates_OnRateLimit"` | 0 | 1 | 0 | 0 | 1 | 13,5 s | [Konsole](test-results/scmevents-rerun-r4-console.log) |

Hinweis zur Ausführungsform: Die Lanes liefen jeweils als einzelner, ununterbrochener synchroner `dotnet test`-Prozess bis zum Ende; die Harness-Archivierung des Prozesses erfolgte erst nach dessen Abschluss. Zwischen den Lanes liefen keine parallelen Testprozesse.

## Fehlgeschlagene Tests

### 1. Regular-Lane: `TerminalControlTests.OnPreviewKeyDown_MouseanchorThenShiftRight_DrawsSelectionAndCopiesText` — bekannter Umgebungsflake, keine Regression

- Fehlerbild im Volllauf: `Expected ClipboardTestHelper.GetTextWithRetry() to be "er" with a length of 2, but "" has a length of 0` — der dokumentierte Clipboard-Flake (leere Zwischenablage in der Sandbox).
- Einzel-Wiederholungslauf: **Bestanden** in 472 ms (`Der Testlauf war erfolgreich. Gesamtzahl Tests: 1, Bestanden: 1`).
- Einordnung: exakt der in der Aufgabe vor-dokumentierte Clipboard-Flake — **keine Regression**.

### 2. OsInterface-Lane: `ScmEventsE2ETests.ScmEvents_RepositoryResolution_StaysWithinBudgetAndGates_OnRateLimit` — NICHT vor-dokumentiert, im Einzel-Rerun grün

- Fehlerbild im Volllauf: `System.TimeoutException : SCM-Fixture: kein Aufruf von 'repos/scm-owner/scm-e2e/issues/'` in `ScmE2EFixture.WaitForCallsAsync` (`ScmE2EFixture.cs:231`, ausgelöst an `E2E_ScmEvents.cs:859`) — der Test armiert das REST-Rate-Limit und wartet auf den nächsten Issues-Poll-Zyklus der App; unter der Volllauf-Parallellast kam dieser nicht innerhalb des Fixture-Zeitfensters.
- Einzel-Wiederholungslauf: **Bestanden in 11 s** (Gesamtlauf 13,5 s) — [scmevents-rerun-r4-console.log](test-results/scmevents-rerun-r4-console.log).
- Bezug zur Änderung: Der Test berührt die Projektlisten-UI **nicht** (kein `CreateProject`/`ProjectList`-Bezug in `E2E_ScmEvents.cs` — er prüft SCM-Polling-Budgets und Rate-Limit-Gates gegen ein HTTP-Fixture). Ein Zusammenhang mit der `IsLoading`-/Ladeindikator-Änderung oder den Datenbankpfad-Änderungen ist nicht erkennbar; das Fehlerbild (pollzyklusabhängiger Timeout unter Volllauf-Last vs. 11-s-Einzelbestand) ist lastabhängiges Timing.
- **Ehrliche Einordnung nach dem vorgegebenen Bewertungsmaßstab:** Dieser Test steht weder auf der Flake-Liste noch in der Baseline-Fehlerliste — formal also kein freigegebener Flake. Da im Baseline-Lauf der Inventory nur 2 andere Tests fehlschlugen, ist dieser Fehler in dieser Form neu aufgetreten. Die Indizien (isolierter Bestand in 11 s, lastabhängiges Timeout ohne jeden Feature-Bezug) sprechen für Umgebungs-/Last-Flakiness statt Regression, ein vollständiger Gegenbeweis steht aber aus. **Empfehlung an den Orchestrierer: als nicht-vor-dokumentierten, vermutlich lastabhängigen Flake mit Rerun-Nachweis führen und ggf. in einer Wiederholung der OsInterface-Lane oder dem nächsten Zyklus beobachten.**

## Feature-Nachweise im Volllauf

- **`General_DatabasePathSwitch_E2E`: Bestanden (27 s) in der vollen OsInterface-Lane** — die automatisierte reale End-to-End-Abnahme des Features ist damit im Volllauf nachgewiesen (Konsole: `Bestanden Softwareschmiede.Tests.E2E.End2EndTest.General_DatabasePathSwitch_E2E [27 s]`).
- Die 5 Übersprungenen der OsInterface-Lane sind die erwarteten ConPTY-Sandbox-Skips (`ConPty_LifecycleAndReplay_E2E`, `ConPty_FurtherLifecycleScenarios_E2E`, `ConPty_SessionReattach_NoDoubleoutput_E2E`, `TerminalText_LiveMarkCopyAndKeepSelection_E2E`, `InitializationscriptExecution`) — dokumentiertes Umgebungsproblem, kein Feature-Bezug.
- Die 3 Übersprungenen der Regular-Lane sind die plattformbedingten Dauer-Skips (Linux-/macOS-/Nicht-Windows-Fälle), unverändert zur Baseline.

## Projektlisten-bezogene Tests — besondere Prüfung wegen der `IsLoading`-Änderung

Die Fortsetzungslauf-Änderung betrifft die Projektliste allgemein (`ProjectListViewModel.IsLoading` initial `true`, neuer Ladeindikator-`TextBlock` in `ProjectListView.xaml`). Ergebnis der gezielten Prüfung aller projektlisten-/ladezustandsbezogenen Tests in beiden TRX:

- `General_RepositoryAndWorkItems_E2E` (nutzt `CreateAndOpenProject` intensiv; **in der Baseline fehlgeschlagen**): **Bestanden** in diesem Lauf.
- `General_UpdateStartvarianten_E2E` (ebenfalls Baseline-Fehler): **Bestanden** in diesem Lauf.
- Kein einziger Fehlschlag in beiden Lanes hat einen Projektlisten-, Ladeindikator- oder `IsLoading`-Bezug — die beiden Fehlschläge betreffen Clipboard bzw. SCM-Fixture-Polling.
- **Befund: keine Auffälligkeiten — die `IsLoading`-Änderung zeigt keine erkennbare Regression in den projektlistenabhängigen E2E-Tests.**

Die beiden anderen vor-dokumentierten Umgebungsflakes (`ReplayText_MarkAndCopyViaMouse_E2E`, `Simulator_Pluginswitch…E2E`, `InitializationscriptConfiguration`) traten in diesem Lauf **nicht** auf.

## Reale End-to-End-Abnahme und Sichtprüfung

Die automatisierte reale Abnahme ist der Feature-E2E (s. o., bestanden). Zusätzlicher Screenshot-Nachweis einer sichtbaren Fortsetzungslauf-Änderung — die neue handlungsorientierte Validierungsmeldung bei unzulässigem Zeichen im Dateinamen:

- Durchführung: reale App aus dem Build-Verzeichnis gestartet (Test-Bootstrap, Modus „Eigener Speicherort"), per UI-Automation Pfad `C:\daten\test*datei.db` eingegeben, „Speichern" ausgelöst, Fehlerbanner capturet; nur die selbst gestartete PID beendet; Software-Rendering-Flag (`DisableHWAcceleration`) temporär gesetzt und im Anschluss entfernt — Skript [capture_validation_error_r4.py](test-results/capture_validation_error_r4.py), Lauf-Log [capture-validation-r4-console.log](test-results/capture-validation-r4-console.log).
- Screenshot: [dbpath-r4-01-validierungsfehler-dateiname-zeichen.png](test-results/dbpath-r4-01-validierungsfehler-dateiname-zeichen.png)
- Sichtprüfung (tatsächlich gesichtet): Das rote Fehlerbanner zeigt vollständig lesbar die neue konkrete Meldung **„Der Dateiname des Datenbankpfads enthält das Zeichen „\*", das in Windows-Dateinamen nicht erlaubt ist. Bitte entfernen oder ersetzen Sie es."** — das beanstandete Zeichen wird wie gefordert benannt und die Meldung ist handlungsorientiert. Das Banner liegt vollständig innerhalb der Inhaltsbreite, keine abgeschnittenen Texte oder Bedienelemente im sichtbaren Bereich; Layout der Einstellungsseite unverändert ordentlich. Am rechten Bildrand sind schmale Render-Fragmente sichtbar — Capture-Artefakt des Software-Renderings in dieser Sandbox (Fenster ragt teilweise über den sichtbaren Bildschirmbereich), kein Layout-Befund des Features. **Ergebnis: Unauffällig, sichtbare Wirkung nachgewiesen.**

Ergebnis reale Abnahme: **Bestanden** (automatisiert per Feature-E2E im Volllauf + Screenshot-Nachweis der geänderten Validierungsmeldung).

## Abdeckungslücken / Dateien ohne Tests

Unverändert zur Vor-Runde: Die Fortsetzungslauf-Änderungen sind durch die 76 fokussierten Datenbankpfad-Tests (u. a. neue `DatabasePathConfigurationServiceTests`, erweiterte `DatabasePathSwitchServiceTests`, `SettingsViewModelDatabasePathTests`, `E2E_DatabasePathSettings`) abgedeckt; neue Produktivdateien (`DatabaseFileNameValidator`, `ActiveDatabasePath`) werden über die Service-/ViewModel-Tests mitgeprüft. Keine neue Abdeckungslücke festgestellt. (Coverage-Tooling wurde nicht zusätzlich ausgeführt — unverändert zur Vor-Runde.)

## Vergleich Baseline ↔ dieser Lauf

| Lane | Baseline (inventory/tests.md) | Dieser Lauf |
|------|-------------------------------|-------------|
| Regular | 3053 bestanden, 0 Fehler, 3 Skips | 3135 bestanden, 1 Fehler (= vor-dokumentierter Clipboard-Flake, Rerun grün), 3 Skips |
| OsInterface | 84 bestanden, 2 Fehler (`General_UpdateStartvarianten_E2E`, `General_RepositoryAndWorkItems_E2E`), 5 Skips | 86 bestanden, 1 Fehler (`ScmEvents…RateLimit`, Rerun grün), 5 Skips — **beide Baseline-Fehler diesmal bestanden** |
