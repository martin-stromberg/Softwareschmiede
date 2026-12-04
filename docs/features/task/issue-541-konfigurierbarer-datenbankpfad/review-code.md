# Code-Review

## Ergebnis

**Status:** Keine Befunde

## Nachprüfung der sechs Fortsetzungs-Fixes (uncommitted Working-Tree-Änderungen auf Basis 0a75b3cc)

### 1. PendingCopy-Erhalt, Prozessrealität und Rollback-Verkettung — korrekt

- **NoChange-Zweig** (`DatabasePathSwitchService.cs:48-52`): Der ausstehende Kopierauftrag wird nur dann in die neu zu speichernde Konfiguration übernommen, wenn dessen `TargetPath` normalisiert dem unveränderten Ziel entspricht — ein veralteter Auftrag (abweichendes Ziel) entfällt korrekt. Da der Auftrag samt einmalig vergebener `TempCopyPath` unverändert übernommen wird (im Test durch Gleichheitsvergleich der TempCopyPath belegt), bleibt die Designinvariante „einmalig vergebener temporärer Kopierpfad" gewahrt.
- **Prozessrealität als Kopierquelle** (`DatabasePathSwitchService.cs:38`): `ActivePathOverride ?? ActiveDatabasePath.Current ?? currentEffectivePath` — korrekte Fallback-Kette. Verifiziert an allen Mehrfachwechsel-Szenarien:
  - A→B (Kopie), Neustart abgelehnt, dann B→C: Quelle ist A, Rollback-Snapshot wird korrekt auf Automatic/null verkettet (`PreviousMode = PendingCopy?.PreviousMode ?? Mode`, `PreviousCustomPath` bewusst ohne `??` — die null-Falle ist im Kommentar begründet und im Test `PrepareSwitch_ShouldUseActiveProcessPathAsCopySource_WhenSwitchStillPending` mit `PreviousCustomPath.Should().BeNull()` explizit belegt).
  - Zwischenwechsel mit „Frisch starten" (kein PendingCopy): Rollback-Ziel ist die Zwischenkonfiguration B — das ist semantisch konsistent, denn es entspricht exakt dem Zustand, der ohne den C-Wechsel-Versuch eingetreten wäre (die leere Datenbank ist dort Folge der expliziten Frisch-starten-Wahl des Anwenders, nicht des Rollbacks). Kein Datenverlust-Verhalten im Sinne der Invariante.
  - Rückwechsel zum Ursprungspfad (Zieldatei existiert): `pendingCopy = null` — der veraltete Auftrag entfällt korrekt, keine Kopie nötig, da die lebendige Datenbank das Ziel selbst ist.
- **`GetEffectiveDatabasePath`** (`DatabasePathConfigurationService.cs:19-23`): Prozessrealität vor Konfigurationszustand — die Anzeige und der Dialogtext (`SettingsViewModel.cs:1142`) bilden nun die tatsächliche Quelle ab.

### 2. `%`-Regex — korrekt

`%[^%]+%` (`SettingsViewModel.cs:36`) erfasst `%ProgramFiles(x86)%`-artige Namen. Die Verschärfung ist dokumentiert bewusst (`SettingsViewModel.cs:31-34`): Einzelne Prozentzeichen ohne schließendes Paar (`100%`, `C:\50% Rabatt\daten.db`) erzeugen keinen Treffer; literale Prozent-Paare bleiben als unauflösbare Variable nicht mehr von Tippfehlern unterscheidbar — die im ursprünglichen Design begründete Fehler-Präferenz. Tests für Klammernamen und Mehrfachmuster vorhanden und korrekt (inkl. Env-Var-Isolation mit Restore im finally).

### 3. IsLoading initial true (riskantester Eingriff) — sicher

- **Alle Pfade setzen zurück:** `IsLoading = false` steht im `finally` von `LoadAsync` (`ProjectListViewModel.cs:176-180`) und wird damit bei Erfolg, fachlichem Fehler (catch) und Abbruch (OperationCanceledException-Rethrow läuft durch finally) erreicht. Der einzige theoretische Ausfallpfad — Abbruch bereits beim `WaitAsync` vor dem try — ist praktisch ausgeschlossen: `AsyncRelayCommand.ExecuteAsync` erzeugt pro Ausführung ein frisches, nicht abgebrochenes CTS (`ViewModelBase.cs:145-146`) und `Cancel()` wird für den `LoadCommand` nirgends aufgerufen.
- **Ladegarantie:** `ProjectListView` wird ausschließlich über das DataTemplate in `MainWindow.xaml:17-18` instanziiert — der DataContext ist damit zwingend vor dem `Loaded`-Event gesetzt, das den `LoadCommand` auslöst (`ProjectListView.xaml.cs:13-17`). Ein dauerhaft sichtbarer Indikator ohne je gestarteten Ladevorgang ist produktiv nicht erreichbar. Selbst im Fehlerfall (Datenbank hängt) ist der dauerhafte Indikator wahrheitsgemäß.
- **Keine Test-Brüche:** Kein bestehender Test assertiert den initialen `IsLoading`-Wert der Projektliste (grep über `ProjectListViewModelTests` — nur `IsLoadingRepositories` wird geprüft).
- **Doppel-Indikator:** Während des initialen Ladens sind zeitweise zwei „Wird geladen..."-Texte sichtbar (Projektliste oben, Repository-Vorschläge im eigenen Panel) — sie beschriften unterschiedliche, räumlich getrennte Abschnitte und verschwinden gemeinsam (IsLoading umfasst per `Task.WhenAll` beide Teilladevorgänge). UI-technisch vertretbar, kein Befund.
- **E2E-Wartelogik:** `WaitUntilGone(ByName("Wird geladen..."))` ist erst dann erfüllt, wenn *kein* Element dieses Namens mehr existiert — beide Indikatoren müssen verschwinden; da `IsLoading` die Projektliste vollständig abdeckt, kann die Negativprüfung nicht mehr falsch-grün werden. Bei Binding-Fehler bliebe der Textblock standardmäßig sichtbar — ein etwaiges XAML/Bindungsproblem schlägt den Test fehl statt ihn grün zu färben (sichere Richtung).

### 4. DatabaseFileNameValidator — korrekt und konsistent

- **Edge-Cases geprüft:** Basisname-Auswertung vor der Endung (`CON.db` → `CON` — korrekt, denn Windows wertet genau so aus), OrdinalIgnoreCase-HashSet (Groß-/Kleinschreibung abgedeckt), `com10`/`conny`/`null` als korrekte Negativfälle getestet. UNC-Pfade sind unproblematisch, da der Validator nur den Dateinamen-Anteil (`Path.GetFileName`) erhält — der Laufwerks-/Server-Doppelpunkt kann nicht fälschlich beanstandet werden (explizit im Parameterkommentar dokumentiert). Leere/null Dateinamen sind durch die vorangehende `IsNullOrEmpty`-Prüfung in beiden Aufrufstellen ausgeschlossen.
- **Reihenfolge strikt vor der Verzeichnisprobe:** Im Service laufen alle reinen Namens-/Konfliktprüfungen (Zeichen, Gerätename, Verzeichnis-am-Ziel) vor `Directory.CreateDirectory`/Probe — der Test belegt sowohl das Fehlen von Probedateien als auch das Nicht-Entstehen des Zielverzeichnisses bei Ablehnung.
- **Konsistenz Service/UI:** Beide Seiten prüfen dieselben drei neuen Kriterien über dieselbe zentrale Klasse mit identischen Meldungen (`BuildInvalidCharacterMessage`, `BuildReservedDeviceNameMessage`); die Verzeichnis-am-Ziel-Prüfung ist auf beiden Seiten mit identischer Meldung vorhanden. Die UI prüft zusätzlich absoluten Pfad und `.db`-Endung — die UI ist damit wie gefordert nie laxer als der Service und nie strenger als der Domain-Vertrag (der Service erzwingt bewusst nur die Startbarkeits-Kriterien).

### 5. CancelButton-Fokus — korrekt

`Loaded += (_, _) => CancelButton.Focus()` (`DatabaseCopyDecisionDialog.xaml.cs:18-21`): Der Fokus im Loaded-Handler ist das etablierte WPF-Muster — die Fenster-Aktivierung respektiert bereits gesetzten Tastaturfokus und überschreibt ihn nicht. ENTER unmittelbar nach Öffnen löst damit die folgenloseste Option aus, konsistent zu ESC (`IsCancel`). Der XAML-Kommentar beschreibt den Mechanismus jetzt zutreffend statt widersprüchlich.

### 6. Handlungsorientierte Zeichen-Meldungen — korrekt

Sowohl Pfad- als auch Dateinamen-Zeichen werden mit dem konkreten Zeichen und Korrekturanweisung benannt (`SettingsViewModel.cs:1064`, `DatabaseFileNameValidator.cs:38-39`); die aktualisierten Testerwartungen (`nicht erlaubt`, „?" benannt) sind konsistent. Die benachbarte Umgebungsvariablen-Meldung bleibt vorbildlich unverändert.

## Statik-/Threading-Prüfung von ActiveDatabasePath

- **Produktiv:** Genau ein Schreibvorgang in `ConfigureServices` (`App.xaml.cs:242`) — zeitlich nach der Kopierabarbeitung/Rollback in `StartupAsync` und damit der finale, an `UseSqlite` gebundene Pfad. Alle Lesevorgänge (Einstellungs-UI) erfolgen erst nach Host-Start; das Write-once-before-read-Muster ist ohne `volatile` sicher.
- **Tests:** Assembly-weit `ParallelMode.None` (`AssemblyInfo.cs`) — die statische Seam kann nicht parallel kollidieren. `DatabasePathConfigurationServiceTests` setzt zusätzlich in Konstruktor und Dispose zurück; die Service-Tests verwenden bevorzugt die instanzgebundene `ActivePathOverride`-Seam statt des Statikums — sauberes Seam-Design.

## Designinvarianten

Keine Verletzung der 8 Designentscheidungen: Kopierabarbeitung vor Host-Aufbau unverändert, TempCopyPath-Einmaligkeit durch die PendingCopy-Erhaltung sogar gestärkt (kein Neuvergabe bei erneutem Speichern), atomare Zielablage und Artefakt-Familie unberührt.

## Geprüfte Dateien

- `src/Softwareschmiede/Application/Services/DatabasePathSwitchService.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathConfigurationService.cs`
- `src/Softwareschmiede/Application/Services/IDatabasePathConfigurationService.cs`
- `src/Softwareschmiede/Infrastructure/Data/ActiveDatabasePath.cs` (neu)
- `src/Softwareschmiede/Infrastructure/Data/DatabaseFileNameValidator.cs` (neu)
- `src/Softwareschmiede.App/App.xaml.cs`
- `src/Softwareschmiede.App/ViewModels/ProjectListViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/ViewModelBase.cs` (Kontextprüfung AsyncRelayCommand)
- `src/Softwareschmiede.App/Views/ProjectListView.xaml` / `ProjectListView.xaml.cs`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml` / `.xaml.cs`
- `src/Softwareschmiede.App/Views/MainWindow.xaml` (Kontextprüfung DataTemplate)
- `src/Softwareschmiede.Tests/Application/Services/DatabasePathSwitchServiceTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/DatabasePathConfigurationServiceTests.cs` (neu)
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelDatabasePathTests.cs`
- `src/Softwareschmiede.Tests/E2E/E2E_DatabasePathSettings.cs`
- `src/Softwareschmiede.Tests/AssemblyInfo.cs` (Kontextprüfung Parallelisierung)
