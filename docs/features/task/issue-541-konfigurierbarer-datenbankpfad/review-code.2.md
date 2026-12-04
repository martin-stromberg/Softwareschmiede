# Code-Review (Runde 2)

## Ergebnis

**Status:** Befunde vorhanden (keine Blocker; zwei mittelschwere Robustheitslücken, restliche Befunde gering)

## Verifikation der Runde-1-Befunde

Alle sechs Befunde aus Runde 1 sind nachvollziehbar behoben:

1. **Neustart-Dialog „Nein" ignoriert** — behoben. `SettingsViewModel.ApplyDatabasePathSwitchAsync` (SettingsViewModel.cs:1128–1146) wertet das `ConfirmDialog`-Ergebnis jetzt echt aus: „Nein" → kein Neustart, präzisierte Erfolgsmeldung („wird beim nächsten Start der Anwendung wirksam"); „Ja" → `Restart()`, bei Fehlschlag manuelle Handlungsanweisung. Durch `SaveAsync_ShouldNotRestart_WhenUserChoosesLaterRestart` und `SaveAsync_ShouldShowManualRestartHint_WhenRestartFails` testseitig abgesichert.
2. **Fehlende Unit-Tests** — behoben. `SettingsViewModelDatabasePathTests.cs` enthält 13 Tests (6 Validierungs-Theory-Fälle, Expansion, Restart Ja/Nein, InvalidTarget/SaveFailed × 2, Cancel-Rücksetzung, Neustart-Fehlschlag). Die Tests prüfen fachliches Verhalten (Fehlermeldungen, Service-Nichtaufruf, Restart-Verifikation), keine Implementierungsdetails.
3. **WaitForWindowClose still** — behoben. Wirft nach der Deadline eine `TimeoutException` (E2E_DatabasePathSettings.cs:502–525).
4. **Ungenutzter CancellationToken** — behoben. `ct.ThrowIfCancellationRequested()` an drei Punkten in `PrepareSwitchAsync` (DatabasePathSwitchService.cs:23, 70, 93) — sinnvoll platziert: vor Eintritt, nach dem Dialog-Callback (damit ein abgebrochener Vorgang keine Konfiguration speichert) und vor dem Speichern.
5. **CS0419 inheritdoc** — behoben in `WpfApplicationRestartService` (Z. 22: normale `<summary>`). Siehe aber Befund 4 unten: dasselbe Muster existiert weiterhin anderswo.
6. **RESTART_WAIT_PID-Testisolation** — behoben. `WpfTestBase.LaunchApp` entfernt die Variable aus der Kind-Umgebung, sofern nicht explizit gesetzt (WpfTestBase.cs:295–301).

Die acht Designinvarianten bleiben eingehalten (gegen Runde 1 unverändert verifiziert): Kopierabarbeitung als erster Schritt vor `Host.CreateDefaultBuilder` (App.xaml.cs:83–92) mit finaler Konfiguration vor DbContext-Registrierung (App.xaml.cs:227–231), `Pooling=False` in beiden Backup-Verbindungen, GUID-eindeutige Schwesterdatei + `File.Move(overwrite: false)` als Commit-Point, atomare Konfigurationsspeicherung (tmp + Flush-to-disk + Move), exception-breiter Catch im Processor ohne verlassende Ausnahme, bounded Wait (60 s) ausschließlich bei gesetzter Warte-PID, `SOFTWARESCHMIEDE_TEST_DB_PATH` mit höchster Priorität im Resolver, Pfadgleichheit über `GetFullPath` + `OrdinalIgnoreCase`.

## Kritische Nachfrage: Neustart-„Nein"-Semantik und WAL-Sicherheit ohne Warte-PID

Durchdacht und für **korrekt** befunden, mit einem verbleibenden Restrisiko:

- **Regulärer Start ohne laufende Altinstanz:** Die Quell-DB ist geschlossen, das Backup trivial sicher. Korrekt.
- **Regulärer Start bei parallel laufender Altinstanz** (Anwender sagte „Nein", arbeitet weiter und startet später eine zweite Instanz, während die erste noch läuft): Es wird nicht gewartet (kein `RESTART_WAIT_PID`), die Kopie läuft sofort — gegen eine **live** geöffnete Quelldatenbank. Das ist dennoch **nicht korruptionsgefährdet**: Die SQLite-Backup-API ist ein dokumentiertes Online-Backup-Verfahren, das transaktional konsistente Snapshots auch bei gleichzeitigen Schreibern liefert (seitenweises Kopieren in einer Read-Transaktion mit Wiederholung geänderter Seiten; WAL-Mehrprozess-Zugriff ist unterstützt, die beim Öffnen ablaufende Recovery ist der Grund für den `ReadWrite`-Modus der Quelle). Korruption ist damit in beiden Fällen ausgeschlossen.
- **Verbleibendes Restrisiko (fachlich, kein Codefehler):** Schreibt die Altinstanz nach dem Snapshot-Zeitpunkt weiter, entsteht Daten-Divergenz zwischen altem und neuem Datenbestand — beide Instanzen arbeiten ab dann auf verschiedenen Datenbanken. Die Anwendung hat generell keinen Single-Instance-Schutz (präexistent), und der neue Erklärtext in den Einstellungen warnt explizit („Andere bereits geöffnete Softwareschmiede-Fenster … arbeiten bis zu ihrem Neustart mit ihrem bisherigen Datenbestand — schließen Sie sie daher am besten vor dem Wechsel"). Das Design ist damit vertretbar; eine robustere Variante wäre, die erzeugende PID im `PendingDatabaseCopy`-Eintrag zu speichern und beim nächsten Start auch ohne `RESTART_WAIT_PID` auf deren Ende zu warten bzw. zu warnen. Als Hinweis, nicht als Befund gewertet.

## Befunde

### SettingsViewModel.cs (SettingsViewModel)

- **Fehlerbehandlung / Validierungslücke bei unbekannten Umgebungsvariablen** — `Environment.ExpandEnvironmentVariables` (SettingsViewModel.cs:1066–1073) lässt **unbekannte** Variablen unverändert als `%NAME%` im Pfad stehen. `%` ist unter Windows ein zulässiges Pfadzeichen: Steht die unbekannte Variable nicht am Pfadanfang (z. B. `C:\%TYP0%\daten.db`), passiert der Pfad die komplette Validierung — die Schreibprobe des `DatabasePathSwitchService` legt dabei real ein Verzeichnis mit dem literalem Namen `%TYP0%` an, und die Datenbank landet stillschweigend an einem vom Anwender nie intendierten Ort (Tippfehler im Variablennamen wird nicht als Fehler erkennbar). Steht die Variable am Anfang, ist die resultierende Fehlermeldung („muss ein absoluter Pfad sein") technisch korrekt, aber irreführend.

  Empfehlung: Nach der Expansion prüfen, ob der expandierte Pfad noch `%`-Segmente im Variablenmuster enthält (z. B. Regex `%[^%]+%`), und in dem Fall mit einer spezifischen Fehlermeldung („Die Umgebungsvariable … ist nicht definiert") ablehnen.

- **Fehlerbehandlung / Validierungslücke bei ungültigen Dateinamen-Zeichen** — `ValidateCustomDatabasePath` prüft `Path.GetInvalidPathChars()` (SettingsViewModel.cs:1042–1046); diese Menge enthält in .NET (Core) auf Windows **nicht** die Wildcard-Zeichen `*` und `?` und keine weiteren dateinamen-spezifischen Zeichen. `Path.GetFullPath` wirft dafür ebenfalls keine Ausnahme. Auch die semantische Zielvalidierung im Service (`TryValidateTargetPath`) probt nur die Erzeug- und Beschreibbarkeit des **Verzeichnisses**, niemals die der Zieldatei selbst. Ein Pfad wie `C:\daten\neu*.db` passiert daher beide Validierungsebenen, wird persistiert — und der nächste Start scheitert in `StartupAsync` beim SQLite-Öffnen/Migrieren. Das ist ein besonders ungünstiger Fehlerfall: Die Anwendung startet nicht mehr bis zur UI, die Konfiguration kann nur noch manuell unter `%LocalAppData%\Softwareschmiede` gelöscht/korrigiert werden (Catch-22 für den Anwender).

  Empfehlung: Den Dateinamen-Anteil zusätzlich gegen `Path.GetInvalidFileNameChars()` prüfen oder — robuster — in `TryValidateTargetPath` die Probe auf die eigentliche Zieldatei ausdehnen (anlegen und wieder löschen, wenn nicht vorhanden), sodass kein unerzeugbarer Dateiname persistiert werden kann.

### DatabaseCopyDecisionDialogViewModel.cs

- **Konsistenz / Runde-1-Befund-5 nicht durchgezogen** — Der Konstruktor trägt weiterhin `<inheritdoc cref="DatabaseCopyDecisionDialogViewModel"/>` — exakt das in Runde 1 für `WpfApplicationRestartService` beanstandete Selbstreferenz-Muster, das dort mit einer normalen `<summary>` korrigiert wurde. Dass der Build dennoch warnungsfrei ist, zeigt, dass der `cref` hier eindeutig auflöst; semantisch ist ein `inheritdoc` auf einem Konstruktor mit Verweis auf den eigenen Typ dennoch inhaltsleer (es gibt nichts zu erben), und die uneinheitliche Behandlung desselben Musters an zwei Stellen ist inkonsistent.

  Empfehlung: Wie in `WpfApplicationRestartService` durch eine normale `<summary>` ersetzen.

### DatabaseCopyDecisionDialog.xaml

- **Bedienbarkeit / fehlende Tastatur-Standardwege** — Kein Button ist als `IsCancel`/`IsDefault` ausgezeichnet: ESC schließt den Dialog nicht (obwohl die Spezifikation „Fenster-Schließen entspricht Abbrechen" den Abbruch als sicheren Default vorsieht — ESC ist genau diese Geste), ENTER löst keine Schaltfläche aus. Funktional unbenutzbar ist der Dialog nicht, aber die Tastaturbedienung weicht vom Windows-Dialogstandard ab.

  Empfehlung: `IsCancel="True"` auf „Abbrechen" (ruft dann ohne Click-Handler das Schließen auf — dank Initialwert `Cancel` bereits semantisch korrekt) und erwägen, „Übernehmen" als `IsDefault` zu markieren.

### E2E_DatabasePathSettings.cs (End2EndTest)

- **Nebenläufigkeit / festes Warten statt Bedingung** — Phase 3 verwendet `Thread.Sleep(1500)` (E2E_DatabasePathSettings.cs, Kontext Z. 232), um das Nichtvorhandensein des Projektnamens zu prüfen. Ein fester Sleep ist für eine Negativprüfung hier zwar vergleichsweise harmlos (es gibt kein Ereignis, auf das gewartet werden könnte — die Liste ist entweder aktualisiert oder nicht), er verlängert aber die Laufzeit garantiert und schützt nicht vor dem Fall, dass die Aktualisierung auf langsamen Maschinen länger braucht.

  Empfehlung: Hinnehmbar, aber als bewusster Kompromiss im Kommentar festhalten — oder positiv formulieren (Warten, bis die Projektliste geladen/gerendert ist, dann prüfen).

### Gesamtschau Iteration-2-Anteile (verifiziert, ohne Befund)

- **Isolierte App-Kopie (CreateIsolatedAppCopy, Z. 339–373):** Korrekt konzipiert. Kopiert alle Root-Dateien des Build-Outputs außer `version.json` und `softwareschmiede.db*` (der Präfix-Filter erfasst auch `-wal`/`-shm`/`-journal`), plus `plugins` und `runtimes/win-x64` rekursiv — damit sind managed DLLs, runtimeconfig, native SQLite-Assets und Plugin-Verzeichnis abgedeckt; die `logs`-Ablage liegt in einem Unterverzeichnis und wird nicht mitkopiert, die Kopie schreibt eigene Logs ins Temp-Verzeichnis. Vollständigkeit wird durch den Existenznachweis der exe abgesichert, ein unvollständiger Kopiervorgang schlägt als Testfehler fehl statt still fehlzulaufen. Cleanup läuft im `finally` über `CloseRestartedAppAndWait` + best-effort `TryDeleteDirectory` — ein liegengebliebenes Temp-Verzeichnis nach einem abgebrochenen Lauf ist inert und risikofrei. Kein Risiko für andere Instanzen: Die Kopie startet aus dem Temp-Verzeichnis, ihr Selbst-Neustart spannt über `Environment.ProcessPath` wiederum nur die Kopie auf; der dokumentierte Kill in `CloseRestartedAppAndWait` trifft ausschließlich die dem Test eindeutig zugeordnete PID der Kopie (niemals die hostende Desktop-Installation — weder bin noch Temp ist deren Pfad). Einziger kleiner Schönheitsfehler: `CopyDirectoryIfExists` bildet Zielpfade über uneingeschränktes `string.Replace` (ersetzt alle Vorkommen statt nur das Präfix) — im Kontext von GUID-frischen Temp-Pfaden praktisch harmlos.
- **Umgebungsvariablenexpansion (SettingsViewModel.cs:1066–1085):** Expansion vor Validierung und Persistenz ist konsistent — der persistierte Wert entspricht immer dem wirksamen, die Pfadgleichheits-Normalisierung im Service arbeitet damit auf finalen Werten; die UI spiegelt den expandierten Pfad sofort zurück (`CustomDatabasePath = customPath`, Z. 1084). Verbleibende Lücke siehe Befund zu unbekannten Variablen oben.
- **TechnicalDetails-Trennung:** Verifiziert über alle Pfade — `TechnicalDetails` wird ausschließlich im `default`-Zweig per `LogWarning` ins Protokoll geschrieben (SettingsViewModel.cs:1151–1157); die UI erhält nur `ErrorMessage`. Auch im Startpfad (`BuildDatabaseCopyFailureUserMessage`, App.xaml.cs:164–187) werden technische Details (`Reason` mit PID/Pfaden) nicht ungefiltert angezeigt, sondern in verständliche Handlungsanweisungen übersetzt — die `Contains`-Heuristik auf „vorherige Instanz"/„Zieldatei" ist zwar string-abhängig, aber intern kontrolliert (die Vergleichsstrings stammen aus den eigenen Processor-Meldungen) und auf Deutsch wie die Erzeugerseite.
- **AssertDialogContentWithinBounds (Z. 395–416):** BoundingBox-Logik korrekt — alle vier Seiten strikt gegen die Dialoggrenzen geprüft, unsichtbare (Offscreen) und Null-Größen-Elemente bewusst ausgenommen, Verletzungen mit Koordinaten in der Assert-Meldung. Dass UIA-`BoundingRectangle` des Fensters inkl. Chrom (Titelleiste/Rahmen) misst, macht die Prüfung eher konservativ-tolerant als falsch-negativ; DPI-Rundungsartefakte von 1 px sind theoretisch möglich, in der Praxis nicht beobachtet.
- **13 ViewModel-Tests:** Prüfen reales Verhalten — u. a. dass der Wechsel-Service bei Validierungsfehlern nie aufgerufen wird (`Times.Never`), die Expansion mit echter (eindeutig benannter, im `finally` restaurierter) Umgebungsvariable, Cancel-Rücksetzung gegen den gespeicherten Stand und die Nein-Semantik. Dass der expansionsbezogene Test eine prozessweite Umgebungsvariable setzt, ist wegen des eindeutigen Namens und der xUnit-Collection-Sequentialität innerhalb der Klasse unproblematisch.
- **TestModeDetector-Entkopplung** (TerminalSessionService.cs, PluginManager.cs): `SOFTWARESCHMIEDE_TEST_MODE` aktiviert jetzt unabhängig vom DB-Pfad-Override die Seiteneffekt-Abschirmung — in Produktion ist keine der beiden Variablen gesetzt, das Produktivverhalten ist unverändert; die Änderung ist die notwendige Voraussetzung für den E2E-Startkontext ohne `TEST_DB_PATH` und sauber zentralisiert statt verstreut.

## Geprüfte Dateien

- `src/Softwareschmiede/Infrastructure/Data/DatabasePathConfigurationStore.cs`
- `src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopyProcessor.cs`
- `src/Softwareschmiede/Infrastructure/Data/DatabasePathResolver.cs` (Diff)
- `src/Softwareschmiede/Infrastructure/Testing/TestModeDetector.cs`
- `src/Softwareschmiede/Infrastructure/Plugins/PluginManager.cs` (Diff)
- `src/Softwareschmiede/Infrastructure/Terminal/TerminalSessionService.cs` (Diff)
- `src/Softwareschmiede/Application/Services/DatabasePathSwitchService.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathConfigurationService.cs`
- `src/Softwareschmiede/Application/Services/IDatabasePathSwitchService.cs`
- `src/Softwareschmiede.App/App.xaml.cs` (Diff)
- `src/Softwareschmiede.App/Services/WpfApplicationRestartService.cs`
- `src/Softwareschmiede.App/Services/IDialogService.cs` / `WpfDialogService.cs` (Diffs)
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (Diff, Fokus Z. 1000–1160)
- `src/Softwareschmiede.App/ViewModels/DatabaseCopyDecisionDialogViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/DatabasePathModeOption.cs`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml` / `.xaml.cs`
- `src/Softwareschmiede.App/Views/SettingsView.xaml` (Diff)
- `src/Softwareschmiede.Tests/E2E/E2E_DatabasePathSettings.cs` (vollständig)
- `src/Softwareschmiede.Tests/E2E/WpfTestBase.cs` (Diff, inkl. `AttachToRestartedApp`/`CloseRestartedAppAndWait`)
- `src/Softwareschmiede.Tests/E2E/MainTest.cs` (Diff)
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelDatabasePathTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/DatabasePathSwitchServiceTests.cs`
- `src/Softwareschmiede.Tests/App/ApplicationRestartServiceTests.cs`
