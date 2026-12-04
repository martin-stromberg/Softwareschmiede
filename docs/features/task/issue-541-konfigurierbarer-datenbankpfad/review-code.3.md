# Code-Review (Runde 3, final)

## Ergebnis

**Status:** Befunde vorhanden

## Verifikation der Runde-2-Befunde

1. **Unbekannte `%`-Umgebungsvariablen** — **teilweise behoben, aber unvollständig.** Es gibt jetzt eine statische, kompilierte Regex und eine spezifische Fehlermeldung nach der Expansion (`SettingsViewModel.cs:27-33`, `SettingsViewModel.cs:1044-1049`). Mehrere vollständige Variablen werden grundsätzlich erkannt (der erste Treffer genügt für die Ablehnung), `\w` erfasst auch Unicode-Buchstaben/-Ziffern, ein einzelnes `%` am Stringende oder in `100%` bleibt zulässig, und doppelte Prozentzeichen ohne eingeschlossenen Namen (`%%`) werden nicht als Variable gewertet. Die Validierung ist extrem selten, die Compiled-Regex ist daher allenfalls angemessen, kein Performanceproblem. Die Umsetzung ist jedoch zu eng und lässt realistische Variablenmuster mit Nicht-Wort-Zeichen weiterhin durch — siehe Befund 2.
2. **`*`/`?`-Catch-22** — **behoben.** Sowohl UI (`SettingsViewModel.cs:1063-1068`) als auch Service (`DatabasePathSwitchService.cs:146-154`) prüfen den Dateinamen-Anteil mit `Path.GetInvalidFileNameChars()`. Verifiziert: Es wird `Path.GetFileName(...)` verwendet, nicht der volle Pfad; der Doppelpunkt des Laufwerksbuchstabens wird daher nicht fälschlich als Dateinamen-Zeichen beanstandet. Im Service erfolgt die Prüfung vor `Directory.CreateDirectory`/`File.WriteAllBytes` der Verzeichnisprobe (`DatabasePathSwitchService.cs:156-161`), und der Test belegt zusätzlich, dass das Zielverzeichnis nicht erzeugt wird (`DatabasePathSwitchServiceTests.cs:229-247`). Für andere unerzeugbare Zielpfadformen bleibt jedoch eine Restlücke — siehe Befund 3.
3. **`inheritdoc` im Dialog-ViewModel** — **behoben.** Der Konstruktor hat jetzt eine echte `<summary>` (`DatabaseCopyDecisionDialogViewModel.cs:8-10`).
4. **Tastaturweg im Drei-Wege-Dialog** — **behoben.** „Abbrechen" ist mit `IsCancel="True"` ausgezeichnet; die Begründung gegen ein `IsDefault` ist im XAML dokumentiert und wegen der unterschiedlichen Datenkonsequenzen nachvollziehbar (`DatabaseCopyDecisionDialog.xaml:45-52`).
5. **`Thread.Sleep(1500)` im E2E** — **formal ersetzt, fachlich aber nicht ausreichend synchronisiert.** Es wird jetzt auf `ProjectTilesList` und das Verschwinden von „Wird geladen..." gewartet (`E2E_DatabasePathSettings.cs:140-146`). Das Timeout ist bounded und wirft über `Assert.Null(PollUntilGone(...))` bei anhaltendem Treffer. Der gewählte Indikator misst jedoch nicht den Projektlisten-Ladevorgang — die Negativprüfung kann daher weiterhin zu früh und falsch-grün laufen. Siehe Befund 4.

## Invariantenprüfung

Die acht Designinvarianten sind im untersuchten Stand weiterhin eingehalten: Kopierabarbeitung vor `Host.CreateDefaultBuilder` und vor jeder eigenen DbContext-/SQLite-Erzeugung (`App.xaml.cs:78-94`), zweites/finales Laden der Bootstrap-Konfiguration vor der `UseSqlite`-Bindung (`App.xaml.cs:227-254`), `Pooling=False` auf beiden Backup-Verbindungen (`PendingDatabaseCopyProcessor.cs:174-190`), GUID-eindeutige Schwesterdatei plus `File.Move(..., overwrite: false)` als Commit-Point (`DatabasePathSwitchService.cs:79-86`, `PendingDatabaseCopyProcessor.cs:202-205`), atomare Konfigurationsspeicherung (`DatabasePathConfigurationStore.cs:97-115`), exception-breiter Catch ohne austretende Ausnahme im Processor (`PendingDatabaseCopyProcessor.cs:51-94`), bounded wait nur bei gesetzter Warte-PID (`PendingDatabaseCopyProcessor.cs:97-154`), höchste Priorität des Test-DB-Overrides (`DatabasePathResolver.cs:43-61`) sowie Pfadgleichheit über `GetFullPath` + `OrdinalIgnoreCase` (`DatabasePathSwitchService.cs:105-121`).

Die Befunde verletzen diese Invarianten nicht direkt; Befund 1 betrifft jedoch die Zustandsintegrität des gespeicherten Kopierauftrags außerhalb des Startprozessors.

## Befunde

### DatabasePathSwitchService.cs (DatabasePathSwitchService)

- **Datenintegrität / ausstehende Kopie wird nach „später neu starten" durch ein unverändertes erneutes Speichern still verworfen** — `PrepareSwitchAsync` erzeugt immer eine neue `DatabasePathConfiguration` ohne `PendingCopy` (`DatabasePathSwitchService.cs:30`). Im `NoChange`-Zweig wird diese neue Konfiguration trotzdem gespeichert (`DatabasePathSwitchService.cs:36-45`); `PendingCopy` wird nur viel später im Kopie-Pfad ergänzt (`DatabasePathSwitchService.cs:94`). Reproduktionsfolge: Der Anwender wechselt von A nach B, wählt „Übernehmen" und beantwortet „Jetzt neu starten?" mit „Nein" (ausdrücklich unterstützter Fluss, `SettingsViewModel.cs:1151-1160`). Danach klickt er — ohne den Datenbankpfad zu ändern, etwa zum Speichern einer beliebigen anderen Einstellung oder versehentlich — erneut auf „Speichern". Die aktuelle und neue Zielauflösung sind jetzt beide B, daher läuft der `NoChange`-Zweig und schreibt die Konfiguration erneut, aber ohne den bisherigen `PendingCopy`. Beim nächsten Start wird keine Kopie ausgeführt; die Anwendung startet am neuen Pfad mit einer frischen/leeren Datenbank, obwohl der Anwender „Übernehmen" gewählt hatte. Das ist ein stiller Verlust der gewählten Übernahme (die Quelldatenbank bleibt zwar am alten Ort erhalten, der neue Datenbestand ist aber unerwartet leer).

  Dieselbe Ursache hat eine zweite Ausprägung: Nach „Nein" verwendet die laufende Instanz weiterhin den tatsächlichen Startpfad A, während `PrepareSwitchAsync` den „aktuell wirksamen" Pfad aus der bereits geänderten persistierten Konfiguration B ableitet (`DatabasePathSwitchService.cs:25-32`). Ein weiterer Wechsel vor dem Neustart verwendet deshalb die falsche Quelle bzw. erkennt gar keine kopierbare Quelle; auch `GetEffectiveDatabasePath` löst die Zielkonfiguration statt des prozessual tatsächlich aktiven Pfads auf (`DatabasePathConfigurationService.cs:19-23`) und kann nach erneutem Öffnen der Einstellungen einen noch nicht wirksamen Zielpfad als „wirksam" anzeigen.

  Empfehlung: Den beim Prozessstart tatsächlich gebundenen Datenbankpfad getrennt von der persistierten Zielkonfiguration führen und für Quellwahl/Anzeige verwenden. Ein vorhandener `PendingCopy` darf bei fachlich unverändertem Ziel nicht verworfen werden; entweder im No-Change-Fall keinen Rewrite vornehmen bzw. den vorhandenen Kopiereintrag bewusst erhalten, oder Pfadänderungen mit ausstehendem Kopiervorgang explizit als neuen, klar definierten Zustandsübergang behandeln (z. B. Abbruch des alten Auftrags nur nach ausdrücklicher Anwenderentscheidung). Mindestens ein Regressionstest für „A→B mit Übernahme, Neustart abgelehnt, erneutes unverändertes Speichern erhält `PendingCopy`" ist erforderlich.

### SettingsViewModel.cs (SettingsViewModel)

- **Fehlerbehandlung / unbekannte Umgebungsvariablen mit zulässigen Nicht-Wort-Zeichen werden weiterhin als literale Verzeichnisnamen akzeptiert** — Die Regex `"%\w+%"` (`SettingsViewModel.cs:31-33`) erkennt nur Variablennamen aus Buchstaben/Ziffern/Underscore. Windows-Umgebungsvariablen sind nicht auf diesen Zeichenschatz beschränkt; bereits die Standardvariable `ProgramFiles(x86)` enthält Klammern. Ein Tippfehler wie `C:\%ProgramFilez(x86)%\daten\softwareschmiede.db` bleibt nach `Environment.ExpandEnvironmentVariables` unverändert, erzeugt aber wegen der Klammern keinen Regex-Treffer. Der Pfad ist anschließend absolut und syntaktisch zulässig, sodass der Service real ein Verzeichnis mit dem literalem Namen `%ProgramFilez(x86)%` anlegen kann — exakt die Runde-2-Falle, nur mit einem anderen zulässigen Variablennamen. Entsprechendes gilt etwa für Bindestriche oder Leerzeichen in Variablennamen.

  Empfehlung: Das Variablenmuster nicht auf `\w` beschränken, sondern vollständige Prozent-Paare erkennen (z. B. `%[^%]+%`) und — der dokumentierten strikten Entscheidung entsprechend — nach der Expansion jedes solche Muster ablehnen. Tests mindestens für Klammern/Sonderzeichen im Variablennamen, mehrere Variablenmuster in einem Pfad sowie weiterhin zulässige einzelne Prozentzeichen ergänzen.

### DatabasePathSwitchService.cs (DatabasePathSwitchService)

- **Validierungslücke / die eigentliche Zieldatei wird weiterhin nicht auf Erzeugbarkeit geprüft** — Die neue Dateinamen-Zeichenprüfung (`DatabasePathSwitchService.cs:146-154`) schließt `*` und `?` korrekt aus, danach wird aber weiterhin nur eine Probe im Zielverzeichnis geschrieben (`DatabasePathSwitchService.cs:156-161`). Der Zielpfad selbst kann trotzdem keine reguläre Datei sein. Konkretes Beispiel: Existiert bereits ein **Verzeichnis** `D:\daten\ziel.db`, liefert `File.Exists(newEffectivePath)` false (`DatabasePathSwitchService.cs:61`), die Verzeichnisprobe im übergeordneten Verzeichnis gelingt, und der Anwender kann „Frisch starten" wählen. Die Konfiguration wird dann dauerhaft auf einen Pfad geschrieben, an dem SQLite keine Datenbankdatei öffnen/erzeugen kann; der nächste Start scheitert vor Erreichbarkeit der Einstellungs-UI — derselbe Catch-22-Typ wie der ursprüngliche Wildcard-Befund. `GetInvalidFileNameChars` deckt außerdem keine Windows-Gerätenamen ab (`CON.db`, `NUL.db`, `COM1.db` u. ä.), die für normale Dateien ebenfalls ungeeignet sind.

  Empfehlung: Die Zielvalidierung auf die tatsächliche Zieldatei erweitern: mindestens `Directory.Exists(targetPath)` als Konflikt ablehnen und Windows-reservierte Basisdateinamen explizit validieren; robuster ist eine Create-and-delete-Probe genau am Zielpfad für den Fall, dass dort noch keine Datei existiert (mit sorgfältiger Bereinigung und ohne vorhandene Dateien anzufassen). Regressionstests für „Zielpfad ist Verzeichnis" und einen reservierten Gerätenamen ergänzen.

### E2E_DatabasePathSettings.cs (End2EndTest)

- **Testqualität / die neue bedingte Negativprüfung wartet auf den falschen Ladezustand und kann falsch-grün werden** — Die Prüfung der leeren Projektliste wartet nach dem Navigieren auf `ProjectTilesList` und anschließend auf das Verschwinden des Texts „Wird geladen..." (`E2E_DatabasePathSettings.cs:140-146`). Dieser Text ist im produktiven XAML jedoch an `IsLoadingRepositories` für die unzugeordneten Repositories gebunden (`ProjectListView.xaml:126-130`), nicht an den Projektlisten-Ladevorgang. `LoadRepositoriesSuggestionsAsync` setzt dieses Flag bereits false, sobald die Repository-Abfrage endet (`ProjectListViewModel.cs:179-199`), während `projectTask` und das eigentliche Befüllen von `Projects` im parallelen `LoadAsync` noch laufen können (`ProjectListViewModel.cs:154-161`). `WaitUntilGone` kann daher rechtzeitig erfolgreich enden, bevor die Projektliste überhaupt final geladen ist; `Assert.Null(projectTiles.FindFirstDescendant(... projectName))` misst dann nur eine noch nicht gefüllte Liste und der Frisch-starten-Nachweis ist falsch-grün. Der Timeout selbst ist bounded, aber die Bedingung beweist nicht den benötigten Endzustand.

  Empfehlung: Einen automatisierbar sichtbaren Abschlusszustand des Projektlisten-Ladens schaffen (z. B. Automation-Status/HelpText am `ProjectTilesList`-Container, gebunden an den eigentlichen `IsLoading`- bzw. „initial load completed"-Zustand) und positiv auf diesen Endzustand warten, bevor die leere Liste assertiert wird. Alternativ ein sichtbares Empty-State-Signal der Projektliste verwenden. Erst danach ist die Negativassertion fachlich belastbar.

## Geprüfte Dateien

- `src/Softwareschmiede/Domain/Enums/DatabaseCopyDecision.cs`
- `src/Softwareschmiede/Domain/Enums/DatabasePathMode.cs`
- `src/Softwareschmiede/Application/Services/IApplicationRestartService.cs`
- `src/Softwareschmiede/Application/Services/IDatabasePathConfigurationService.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathConfigurationService.cs`
- `src/Softwareschmiede/Application/Services/IDatabasePathSwitchService.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathSwitchService.cs`
- `src/Softwareschmiede/Infrastructure/Data/DatabasePathConfiguration.cs`
- `src/Softwareschmiede/Infrastructure/Data/DatabasePathConfigurationStore.cs`
- `src/Softwareschmiede/Infrastructure/Data/DatabasePathResolver.cs`
- `src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopy.cs`
- `src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopyProcessor.cs`
- `src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopyResult.cs`
- `src/Softwareschmiede/Infrastructure/Testing/TestModeDetector.cs`
- `src/Softwareschmiede/Infrastructure/Plugins/PluginManager.cs` (Diff)
- `src/Softwareschmiede/Infrastructure/Terminal/TerminalSessionService.cs` (Diff)
- `src/Softwareschmiede.App/App.xaml.cs` (Diff)
- `src/Softwareschmiede.App/Services/IDialogService.cs` / `WpfDialogService.cs` (Diffs)
- `src/Softwareschmiede.App/Services/WpfApplicationRestartService.cs`
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (Diff, insbesondere Datenbankpfad-Abschnitte)
- `src/Softwareschmiede.App/ViewModels/DatabaseCopyDecisionDialogViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/DatabasePathModeOption.cs`
- `src/Softwareschmiede.App/Views/SettingsView.xaml` (Diff)
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml` / `.xaml.cs`
- `src/Softwareschmiede.Tests/App/ApplicationRestartServiceTests.cs`
- `src/Softwareschmiede.Tests/App/ViewModels/DatabasePathSettingsTestMocks.cs`
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelDatabasePathTests.cs`
- `src/Softwareschmiede.Tests/App/ViewModels/MainWindowViewModelUpdateTestBase.cs` (Diff)
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelTests.cs` (Diff)
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelTests_ExecutionLimit.cs` (Diff)
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelTests_IdePlugin.cs` (Diff)
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelTests_IssuePreparation.cs` (Diff)
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelTests_RemoteStatus.cs` (Diff)
- `src/Softwareschmiede.Tests/Application/Services/DatabasePathSwitchServiceTests.cs`
- `src/Softwareschmiede.Tests/E2E/E2E_DatabasePathSettings.cs`
- `src/Softwareschmiede.Tests/E2E/WpfTestBase.cs` (Diff)
- `src/Softwareschmiede.Tests/E2E/Views/SettingsView.cs` (Diff)
- `src/Softwareschmiede.Tests/E2E/MainTest.cs` (Diff)
- `src/Softwareschmiede.Tests/E2E/E2E_SettingsFeatureFlags.cs` (Diff)
- `src/Softwareschmiede.Tests/Infrastructure/Data/DatabasePathConfigurationStoreTests.cs`
- `src/Softwareschmiede.Tests/Infrastructure/Data/DatabasePathResolverTests.cs` (Diff)
- `src/Softwareschmiede.Tests/Infrastructure/Data/PendingDatabaseCopyProcessorTests.cs`
- `src/Softwareschmiede.Tests/Infrastructure/Testing/TestModeDetectorTests.cs`

Hinweis: Die Prüfung war gemäß Auftrag eine reine Lese-/Diff-Prüfung; es wurden keine Builds oder Tests ausgeführt und keine Produktiv-/Testdateien verändert.
