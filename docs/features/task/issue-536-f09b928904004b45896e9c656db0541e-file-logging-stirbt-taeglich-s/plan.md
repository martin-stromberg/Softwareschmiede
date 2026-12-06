# Umsetzungsplan: Datei-Logging bleibt bei Größenlimit stehen (Issue 536)

## Übersicht

Die zentrale Serilog-Konfiguration der WPF-Anwendung wird so erweitert, dass der File-Sink bei Erreichen eines expliziten Größenlimits in eine sequenznummerierte Folgedatei rolliert, statt still keine weiteren Einträge mehr zu schreiben. Gleichzeitig wird das Informationsrauschen der EF-Core-Kategorie `Microsoft.EntityFrameworkCore.Database.Command` standardmäßig auf `Warning` begrenzt, während übrige Anwendungsmeldungen auf `Information` sowie EF-Core-Warnungen und -Fehler erhalten bleiben. Betroffen sind ausschließlich die Logging-Konfiguration beim Anwendungsstart, loggingnahe Tests sowie die Diagnose-Dokumentation; **es gibt keine UI-Änderung**.

## Scope-Klärung

Verbindliche fachliche Abgrenzung vor der Umsetzung — übernommen bzw. konkretisiert aus dem Abschnitt `Fachlicher Scope` der `requirement.md`:

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Die Serilog-Logging-Konfiguration der Anwendung beim Anwendungsstart, konkret der File-Sink und der Minimum-Level-Override für `Microsoft.EntityFrameworkCore.Database.Command` |
| Auslösende Ereignisse | Jede von der Anwendung oder EF Core während des Anwendungslaufs erzeugte Logmeldung; zusätzlich der Anwendungsstart, bei dem die Konfiguration und der optionale Diagnoseschalter ausgewertet werden |
| Erwartete Wirkung | Bei Erreichen von `fileSizeLimitBytes` entsteht eine neue sequenznummerierte Logdatei und das Logging läuft weiter; EF-Core-`Executed DbCommand`-Meldungen auf `Information` erscheinen im Standard nicht mehr, Warnungen/Fehler bleiben sichtbar; das `logs`-Verzeichnis ist durch eine dateibasierte Retention begrenzt; EF-Command-Logs können per dokumentiertem Umgebungsvariablen-Schalter temporär aktiviert werden |
| Umgang mit fehlenden Objekten | Fehlendes `logs`-Verzeichnis: wie bisher beim Start erzeugen. Fehlende Logdatei: vom Sink beim ersten Logereignis erzeugen. Fehlende oder ungültige Diagnose-Umgebungsvariable: als deaktiviert werten. Keine sonstigen fachlichen Objekte erzeugen oder verwerfen |

### Scope-Ausschlüsse

|| # | Einschränkung / Ausschluss | Begründung | Status |
||---|----------------------------|------------|--------|
|| 1 | Keine feste Kalendertage-Garantie für die Aufbewahrung: Die bisher dokumentierte Erwartung „täglich rollierend, 14 Tage Aufbewahrung" (so in `docs/help/stabilitaet/architektur.md` und `docs/help/stabilitaet/troubleshooting.md` beschrieben) wird durch ein datei-/größenbasiertes Gesamt-Retention-Konzept ersetzt. Da `retainedFileCountLimit` einzelne Dateien statt Kalendertage zählt, können bei Lastspitzen alle 14 Dateien an ein bis zwei Tagen entstehen — der kalenderzeitliche Rückblick kann dann deutlich kürzer als 14 Tage ausfallen. | Das Issue verlangt explizit ein neues, nachvollziehbares Retention-Konzept unter Berücksichtigung mehrerer Rollierungen pro Tag und keine feste Kalendertage-Garantie. Das dateibasierte Konzept ist das einzige, das bei mehreren Größenrollierungen pro Tag eine harte, vorhersagbare Speicher-Obergrenze (ca. 1,4 GiB) garantiert; ein kalendertagbasiertes Konzept könnte bei Lastspitzen unbegrenzt wachsen. Die Konsequenz bei Lastspitzen wird transparent in `docs/help/stabilitaet/troubleshooting.md` und `docs/help/stabilitaet/architektur.md` beschrieben (Umsetzungsschritt 6). | bestätigt (verbindliche Kontextentscheidung des autonomen SCM-Auftrags; keine bestätigungspflichtige Einschränkung gegenüber der Issue-Erwartung, da das Issue selbst dieses neue Konzept fordert) |

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Struktur der Logging-Konfiguration | Neue interne statische Fabrik `AppLoggingConfiguration`, die die `LoggerConfiguration` zentral erzeugt; `App.OnStartup` ruft nur noch diese Fabrik auf | Die Konfiguration bleibt an genau einem Produktiv-Ort, wird aber ohne WPF-Start in Tests mit kleinem `fileSizeLimitBytes` und temporären Verzeichnissen reproduzierbar ausführbar. Dies ist ein einfacher Factory-Ansatz, kein neues Service Layer |
| `fileSizeLimitBytes` | Festwert `100 MiB` (`100 * 1024 * 1024`) | Liegt am unteren Ende der in der Anforderung genannten Spanne von ca. 100–200 MB, hält einzelne Dateien für Editoren/Suche handhabbar und reduziert die theoretische Maximalbelegung deutlich gegenüber dem bisherigen impliziten 1-GiB-Limit pro Datei |
| `rollOnFileSizeLimit` | Festwert `true` | Erforderlich, damit bei Erreichen des Größenlimits eine Folgedatei entsteht statt des bisherigen stillen Logstopps |
| `retainedFileCountLimit` | Bestehenden Wert `14` beibehalten; kein zusätzliches `retainedFileTimeLimit` | Konservativste, kleinste Speicher-Obergrenze: höchstens 14 Dateien à ca. 100 MiB, also ca. 1,4 GiB zuzüglich geringfügiger Überlänge des letzten jeweils vollständig geschriebenen Events. In `Serilog.Sinks.File` 7.0.0 zählt der Wert alle passenden Dateien inklusive `_NNN`-Sequenzdateien und die aktuelle Datei; ein zusätzliches Zeitlimit würde die Retention komplexer machen, ohne die geforderte harte Belegungsobergrenze zu ersetzen |
| EF-Core-Rauschreduktion | Enger `MinimumLevel.Override` nur für `Microsoft.EntityFrameworkCore.Database.Command` mit Standard-Level `Warning` | Trifft genau die bekannte Quelle der `Executed DbCommand`-Flut. Andere EF-Core-Kategorien und ihre Warnungen/Fehler bleiben unverändert; der breitere Override für ganz `Microsoft.EntityFrameworkCore` wird bewusst nicht gewählt |
| Temporäre EF-Command-Diagnose | Umgebungsvariable `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING`; nur der Wert `1` aktiviert die detaillierten Command-Logs für den gestarteten Prozess | Das App-Projekt besitzt keine `appsettings.json`; eine neue Konfigurationsdatei samt Bereitstellung wäre ein größerer Eingriff. Eine Umgebungsvariable ist ohne UI und Deployment-Änderung temporär steuerbar und wird bei jedem Start erneut ausgewertet |
| Interne Testbarkeit der Grenzwerte | `CreateLoggerConfiguration` erhält interne, optional übersteuerbare Größen- und Retentionsparameter; produktiv werden die Konstanten verwendet | Dadurch kann dieselbe Produktionskonfiguration in Tests mit wenigen Kilobyte statt 100 MiB deterministisch mehrere Rollierungen und Retention auslösen, ohne große Testdateien zu erzeugen |

## Programmabläufe

### Standardkonfiguration beim Anwendungsstart

1. `App.OnStartup` erzeugt weiterhin zuerst das Verzeichnis `AppContext.BaseDirectory\logs` per `Directory.CreateDirectory`.
2. `AppLoggingConfiguration.IsEfCoreCommandLoggingEnabled()` liest `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING`; nur exakt `1` gilt als aktiviert.
3. `AppLoggingConfiguration.CreateLoggerConfiguration` erzeugt die `LoggerConfiguration` mit:
   - globalem `MinimumLevel.Information()`,
   - `MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", Warning)` im Standardfall bzw. `Information` bei aktivierter Diagnose,
   - unverändertem `WriteTo.Console()`,
   - `WriteTo.File(...)` mit `rollingInterval: RollingInterval.Day`, `fileSizeLimitBytes: 100 MiB`, `rollOnFileSizeLimit: true` und `retainedFileCountLimit: 14`.
4. `App.OnStartup` erzeugt daraus `Log.Logger` und fährt unverändert mit Exception-Handler-Registrierung und `StartupAsync` fort.
5. `UseSerilog()` bindet wie bisher `Microsoft.Extensions.Logging` an denselben Logger; EF-Core-Kategorien laufen dadurch durch denselben Override.

Beteiligte Klassen/Komponenten: `App`, `AppLoggingConfiguration`, Serilog-`LoggerConfiguration`, `UseSerilog()`

### Größenbedingte Rollierung während des Anwendungslaufs

1. Der File-Sink schreibt Ereignisse zunächst in die aktuelle Tagesdatei, z. B. `softwareschmiede-20261206.log`.
2. Erreicht die Datei das konfigurierte Limit, liefert der Sink intern beim nächsten Ereignis einen Überlauf; wegen `rollOnFileSizeLimit: true` schließt er die aktuelle Datei und öffnet die nächste Sequenzdatei desselben Rollintervalls, z. B. `softwareschmiede-20261206_001.log`, danach `_002` usw.
3. Das auslösende und alle folgenden Ereignisse werden in die neue Datei geschrieben; es entsteht kein stiller Logstopp bis zum nächsten Tageswechsel.
4. Beim Öffnen jeder neuen Datei wendet `Serilog.Sinks.File` die Retention an. Für Version 7.0.0 wurde zur Planung anhand des Paketquelltexts verifiziert: Dateien werden nach Rollintervall-Datum und Sequenznummer absteigend sortiert, die aktuelle Datei zählt mit, und alle weiteren Dateien jenseits von `retainedFileCountLimit` werden gelöscht. Damit zählen mehrere größenbedingte Dateien desselben Tages einzeln gegen das Limit.
5. Implementierungsbegleitend wird dieses Verhalten zusätzlich durch einen automatisierten Test mit kleinem Limit und mehreren Sequenzdateien desselben Tages abgesichert.

Beteiligte Klassen/Komponenten: `AppLoggingConfiguration`, Serilog-`RollingFileSink`, Serilog-`PathRoller`

### EF-Core-Command-Filterung im Standardbetrieb

1. EF Core erzeugt `Executed DbCommand`-Meldungen auf `Information` in der Microsoft-Logging-Kategorie `Microsoft.EntityFrameworkCore.Database.Command`.
2. `UseSerilog()` überführt die Kategorie in den Serilog-`SourceContext`.
3. Der enge `MinimumLevel.Override` lässt für diese Quelle nur Ereignisse ab `Warning` passieren.
4. `Information`-Command-Texte erscheinen daher im Standard nicht in der Logdatei; `Warning`- und `Error`-Meldungen derselben Kategorie sowie `Information`-Meldungen aller anderen Anwendungskategorien bleiben sichtbar.

Beteiligte Klassen/Komponenten: `AppLoggingConfiguration`, Serilog-`MinimumLevel.Override`, `UseSerilog()`, Microsoft-`ILogger`

### Temporäre Aktivierung detaillierter EF-Command-Logs

1. Der Anwender oder Supporter setzt vor dem Start der Anwendung im selben Prozesskontext `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING=1`.
2. Beim nächsten Anwendungsstart wertet `AppLoggingConfiguration.IsEfCoreCommandLoggingEnabled()` die Variable aus und `CreateLoggerConfiguration` setzt den engen EF-Command-Override auf `Information` statt `Warning`.
3. Die detaillierten `Executed DbCommand`-Meldungen erscheinen bis zum Prozessende in der rollierenden Logdatei.
4. Zum Deaktivieren wird die Variable entfernt bzw. nicht mehr gesetzt und die Anwendung erneut gestartet. Es gibt keinen dauerhaften Konfigurationseintrag und keine UI-Einstellung.

Beteiligte Klassen/Komponenten: `App`, `AppLoggingConfiguration`, Prozess-Umgebungsvariablen

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `AppLoggingConfiguration` (`src/Softwareschmiede.App/AppLoggingConfiguration.cs`) | interne statische Klasse / Factory | Kapselt Konstanten und Erzeugung der produktiven Serilog-`LoggerConfiguration`, Auswertung des EF-Diagnoseschalters sowie interne Übergabeparameter für kleine Testlimits |

## Änderungen an bestehenden Klassen

### `App` (WPF-`Application`, `src/Softwareschmiede.App/App.xaml.cs`)

- **Neue Eigenschaften:** Keine.
- **Neue Methoden:** Keine.
- **Geänderte Methoden:** `OnStartup(StartupEventArgs)` — ersetzt die inline erzeugte `LoggerConfiguration` durch den Aufruf von `AppLoggingConfiguration.CreateLoggerConfiguration(...)`; Verzeichnis-Erzeugung, Exception-Handler, Host-Start und Fehlerbehandlung bleiben unverändert.
- **Neue Events:** Keine.
- **Neue Event-Handler:** Keine.

### `AppStartupLogInspector` (Test-Hilfsklasse, `src/Softwareschmiede.Tests/E2E/AppStartupLogInspector.cs`)

- **Neue Eigenschaften:** Keine.
- **Neue Methoden:** Keine.
- **Geänderte Methoden:** Keine Produktiv- oder Hilfslogik-Änderung geplant, weil das vorhandene Suchmuster `softwareschmiede-*.log` bereits sequenznummerierte Dateien wie `softwareschmiede-YYYYMMDD_001.log` erfasst und die Auswahl über `LastWriteTimeUtc` namensunabhängig ist. Die Kompatibilität wird durch einen neuen Test belegt.
- **Neue Events:** Keine.
- **Neue Event-Handler:** Keine.

## Datenbankmigrationen

Keine.

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING` | Nur exakt der Wert `1` aktiviert detaillierte EF-Command-Logs; nicht gesetzt, leer oder jeder andere Wert bedeutet deaktiviert | Es wird kein Startfehler ausgelöst; der sichere Standard ist deaktiviert. Die exakte Schreibweise wird in `docs/help/stabilitaet/troubleshooting.md` dokumentiert |
| Interne Testparameter `fileSizeLimitBytes` und `retainedFileCountLimit` | Müssen positiv sein; die produktiven Konstanten sind fest positiv | Serilog validiert ungültige Werte bereits mit `ArgumentException`; keine zusätzliche fachliche Validierung erforderlich |

## Konfigurationsänderungen

| Eintrag | Typ | Standardwert | Zweck |
|---------|-----|--------------|-------|
| `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING` | Prozess-Umgebungsvariable, Flag | nicht gesetzt = deaktiviert | Temporäre Diagnose detaillierter EF-Core-Command-Logs; nur `1` aktiviert |
| `fileSizeLimitBytes` im File-Sink | interne Konstante | `100 MiB` | Begrenzt einzelne Logdateien auf handhabbare Größe |
| `rollOnFileSizeLimit` im File-Sink | interne Konstante | `true` | Erzeugt am Größenlimit sequenznummerierte Folgedateien statt des stillen Logstopps |
| `retainedFileCountLimit` im File-Sink | interne Konstante | `14` | Begrenzt die Anzahl aller aufbewahrten passenden Logdateien einschließlich Sequenzdateien und aktueller Datei |

Keine `appsettings*.json` wird hinzugefügt oder geändert.

## Seiteneffekte und Risiken

- **Diagnose durch EF-Command-Details:** Bisherige Diagnosewege, die zufällig auf den dauerhaft vorhandenen `Executed DbCommand`-`Information`-Meldungen aufbauten, finden diese im Standard nicht mehr. Das ist die beabsichtigte Rauschreduktion; der dokumentierte Umgebungsvariablen-Schalter bildet den Ersatz für gezielte Untersuchungen.
- **Retention-Zeitraum bei Lastspitzen:** Da `retainedFileCountLimit` einzelne Dateien und nicht Tage zählt, kann bei mehreren Größenrollierungen pro Tag der kalenderzeitliche Rückblick kürzer als 14 Tage sein. Dies wird bewusst zugunsten der harten Speicher-Obergrenze von ca. 1,4 GiB akzeptiert und in der Dokumentation klargestellt.
- **Dateinamen:** Zusätzliche Dateien mit `_NNN`-Sequenz können auftreten. Der loggingbezogene E2E-Helfer `AppStartupLogInspector` verwendet bereits das kompatible Muster `softwareschmiede-*.log`; dennoch wird ein Regressionstest mit Sequenzdateiname ergänzt. Externe manuelle Auswertungen müssen ebenfalls nach diesem Muster suchen, was dokumentiert wird.
- **Console-Sink:** Der Console-Sink wird nicht strukturell geändert, erhält aber wegen des loggerweiten Serilog-Overrides ebenfalls keine EF-Command-`Information`-Meldungen mehr. Für die Desktop-App ist die Konsole keine primäre produktive Diagnosequelle; die Datei bleibt maßgeblich.
- **Testlaufzeit:** Die neuen Datei-Sink-Tests schreiben nur kleine temporäre Dateien und benötigen keine WPF-Instanz. Sie beeinflussen die Laufzeit der regulären Suite nicht nennenswert; wegen echter Dateisystem- und Datei-Locking-Semantik werden sie analog `AppStartupLogInspectorTests` als `OsInterface` kategorisiert.
- **Bestehender instabiler Test:** `PseudoConsoleSessionTests.RebuildBufferFromReplay_SetsBufferstateReStore` ist bereits als lastabhängig instabiler Fehler dokumentiert und darf nicht als Regression dieser Umsetzung interpretiert werden.
- **Keine neue Drittanbieter-Abhängigkeit:** Es wird kein NuGet-Paket hinzugefügt oder versionsverändert; damit besteht kein neues Lizenzrisiko.

## Umsetzungsreihenfolge

1. **Fabrik `AppLoggingConfiguration` anlegen**
   - Voraussetzungen: Vorhandene Pakete `Serilog`, `Serilog.Sinks.File` 7.0.0, `Serilog.Sinks.Console`; `InternalsVisibleTo` für `Softwareschmiede.Tests` ist in `src/Softwareschmiede.App/Softwareschmiede.App.csproj` vorhanden (bei der Planaktualisierung gegen das Repo verifiziert: `AssemblyAttribute` mit `_Parameter1` `Softwareschmiede.Tests` ist eingetragen — kein Nachrüstschritt erforderlich).
   - Beschreibung: Konstanten für Dateigröße, Retention, EF-Kategorie und Umgebungsvariable definieren; Auswertung des Umgebungsflags implementieren; `CreateLoggerConfiguration` mit den produktiven Defaults und internen Testparametern implementieren.

2. **`App.OnStartup` auf die Fabrik umstellen**
   - Voraussetzungen: `AppLoggingConfiguration` aus Schritt 1.
   - Beschreibung: Die inline `LoggerConfiguration` in `src/Softwareschmiede.App/App.xaml.cs` entfernen und durch die Fabrik ersetzen. Verzeichnisanlage, `UseSerilog()`, Exception-Handler und Host-Start nicht verändern.

3. **Automatisierte Rollierungs- und Retentionstests hinzufügen**
   - Voraussetzungen: `AppLoggingConfiguration` aus Schritt 1; vorhandene xUnit-/FluentAssertions-Infrastruktur; keine zusätzlichen Pakete.
   - Beschreibung: In einem temporären Verzeichnis mit kleinem `fileSizeLimitBytes` genügend große eindeutige Logereignisse schreiben, um mehrere größenbedingte Rollierungen am selben Tag auszulösen; Fortschreiben in der neuesten Datei und Begrenzung durch ein kleines Test-`retainedFileCountLimit` prüfen. Damit wird das zuvor quelltextseitig verifizierte Serilog-7.0.0-Verhalten implementierungsbegleitend gegen die tatsächlich eingesetzte Paketversion nachgewiesen.

4. **Automatisierte EF-Override-Tests hinzufügen**
   - Voraussetzungen: `AppLoggingConfiguration` aus Schritt 1; transitiv vorhandene `Serilog.Extensions.Logging`-Integration über die bestehenden Paketreferenzen.
   - Beschreibung: Über einen Microsoft-`ILogger` mit exakt der Kategorie `Microsoft.EntityFrameworkCore.Database.Command` eindeutige `Information`-, `Warning`- und `Error`-Meldungen schreiben; im Standardfall Abwesenheit der Information und Sichtbarkeit von Warnung **und Fehler** sowie einer parallel geschriebenen anwendungseigenen `Information` prüfen. Mit aktiviertem Diagnoseparameter prüfen, dass die EF-`Information` geschrieben wird.

4a. **Automatisierten Umgebungsvariablen-Test hinzufügen**
   - Voraussetzungen: `AppLoggingConfiguration` aus Schritt 1 mit implementierter Auswertung `IsEfCoreCommandLoggingEnabled()`.
   - Beschreibung: Test, der die Umgebungsvariable `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING` prozessweit per `Environment.SetEnvironmentVariable` setzt bzw. löscht und das Ergebnis von `AppLoggingConfiguration.IsEfCoreCommandLoggingEnabled()` prüft: exakt `1` ergibt aktiviert; nicht gesetzt, leer sowie Stichproben anderer Werte (z. B. `0`, `true`, `2`) ergeben deaktiviert. Da Umgebungsvariablen prozessweit wirken, ist der Test nicht parallelisierbar mit anderen Tests derselben Variable auszuführen (xUnit-Collection bzw. serielle Ausführung innerhalb der Testklasse sicherstellen) und muss die Variable im `finally` wiederherstellen. Zusätzlich prüft der Test die resultierende Konfiguration: Bei gesetzter Variable `1` erzeugt `CreateLoggerConfiguration` ohne expliziten Diagnoseparameter dieselbe Konfiguration wie mit aktiviertem Diagnoseparameter — damit ist die Verdrahtung Umgebungsvariable → Fabrikparameter automatisiert nachgewiesen.

5. **Regressionstest für sequenznummerierte Dateinamen ergänzen**
   - Voraussetzungen: Bestehende Klasse `AppStartupLogInspectorTests`; keine Produktivcode-Änderung an `AppStartupLogInspector` erwartet.
   - Beschreibung: Test mit `softwareschmiede-YYYYMMDD.log` und neuerer `softwareschmiede-YYYYMMDD_001.log` ergänzen, damit die E2E-Startup-Diagnose auch nach Größenrollierung die neueste Datei liest.

6. **Dokumentation aktualisieren**
   - Voraussetzungen: Festgelegte Werte aus Schritt 1 und diagnostischer Schalter.
   - Beschreibung: `docs/help/stabilitaet/troubleshooting.md` um Dateibenennung mit Sequenznummern, harte Retention von 14 Dateien, ungefähre Maximalbelegung und die Aktivierung/Deaktivierung von `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING=1` ergänzen. Die Konsequenz des dateibasierten Retention-Konzepts bei Lastspitzen (bei mehreren Größenrollierungen pro Tag kann der kalenderzeitliche Rückblick deutlich kürzer als 14 Tage ausfallen, siehe Scope-Ausschluss 1) wird transparent in der Hilfe beschrieben. Veraltete Formulierungen „täglich rollierend, 14 Tage Aufbewahrung" in `docs/help/stabilitaet/architektur.md` und `docs/help/stabilitaet/troubleshooting.md` werden entsprechend dem neuen Konzept präzisiert. Bei Bedarf die Kurzbeschreibung in `docs/help/stabilitaet/ablauf-technisch.md` an die neue Initialisierung über `AppLoggingConfiguration` anpassen.

7. **Formatierung, Build und Tests ausführen**
   - Voraussetzungen: Alle vorherigen Schritte; vollständiger Build vor jedem Testlauf; `dotnet test` niemals im Hintergrund; in dieser Sandbox `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` inline setzen.
   - Beschreibung: `dotnet format Softwareschmiede.slnx --verify-no-changes` prüfen bzw. bei Bedarf zuvor ohne `--verify-no-changes` korrigieren; `dotnet build Softwareschmiede.slnx`; reguläre Testsuite `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`; die neuen dateibasierten Tests gezielt ohne Kategorieausschluss ausführen; anschließend die übrigen regulären Suiten der CI (`Softwareschmiede.IntegrationTests`, `Softwareschmiede.StatusServer.Tests`) ausführen. Die vollständige WPF-/ConPTY-OS-Lane ist wegen fehlender UI-Änderung nicht primärer Nachweis; bei Verfügbarkeit einer interaktiven Desktop-Session kann sie ergänzend laufen.

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `FileSink_WithSmallSizeLimit_RollsMultipleTimesAndAppliesRetention` | `AppLoggingConfigurationTests` (`src/Softwareschmiede.Tests/App/AppLoggingConfigurationTests.cs`, `[OsInterface]`) | Erzeugt mit kleinem Limit mehrere sequenznummerierte Dateien am selben Tag, prüft eindeutige späte Marker in der neuesten Datei und stellt mit kleinem Test-Retentionwert sicher, dass jede größenbedingte Datei einzeln gegen `retainedFileCountLimit` zählt |
| `EfCoreCommandOverride_DefaultFiltersInformationButDiagnosticActivationAllowsIt` | `AppLoggingConfigurationTests` (`src/Softwareschmiede.Tests/App/AppLoggingConfigurationTests.cs`, `[OsInterface]`) | Prüft im Standard: EF-Kategorie `Information` wird nicht geschrieben, EF-`Warning` **und EF-`Error`** bleiben sichtbar (explizite `Error`-Assertion, da das Akzeptanzkriterium wörtlich „Warnungen und Fehler" verlangt), anwendungseigene `Information` bleibt sichtbar. Prüft mit aktiviertem Diagnoseparameter: EF-`Information` wird geschrieben |
| `IsEfCoreCommandLoggingEnabled_OnlyExactValueOneActivates` | `AppLoggingConfigurationTests` (`src/Softwareschmiede.Tests/App/AppLoggingConfigurationTests.cs`, `[OsInterface]`) | Prüft die Auswertung der Umgebungsvariable `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING` und deren Verdrahtung in die Konfiguration: exakt `1` aktiviert; nicht gesetzt, leer sowie andere Werte (z. B. `0`, `true`, `2`) sind deaktiviert; bei gesetzter Variable erzeugt `CreateLoggerConfiguration` ohne expliziten Diagnoseparameter dieselbe Konfiguration wie mit aktiviertem Diagnoseparameter. Die Variable wird prozessweit gesetzt und im `finally` wiederhergestellt; innerhalb der Testklasse ist serielle Ausführung sicherzustellen, da Umgebungsvariablen prozessweit wirken |
| `CreateTempLogDirectory` / Testverzeichnis-Cleanup | `AppLoggingConfigurationTests` | Stellt isolierte temporäre Verzeichnisse bereit und entfernt sie nach dem Test, damit parallele Tests und Retention-Löschungen keine anderen Artefakte betreffen |
| `WriteMicrosoftLoggerEvents` | `AppLoggingConfigurationTests` | Hilfsmethode, die eine lokale Serilog-Konfiguration über `AddSerilog` an einen Microsoft-`ILogger` bindet und eindeutige Testmeldungen mit exakten Kategorien schreibt |
| `ReadAllLogFiles` | `AppLoggingConfigurationTests` | Liest alle `softwareschmiede-*.log`-Dateien eines temporären Verzeichnisses nach Dispose des Loggers und ermöglicht assertions über sichtbare/unsichtbare Marker |
| `GetNewEntries_WithSizeRolledSequenceFile_SelectsNewestFile` | `AppStartupLogInspectorTests` (`src/Softwareschmiede.Tests/E2E/AppStartupLogInspectorTests.cs`, bestehend `[OsInterface]`) | Stellt sicher, dass das Suchmuster und die Auswahl der neuesten Datei auch mit `_001`-Sequenzdateien funktionieren |

### Betroffene bestehende Tests

Keine.

Begründung: Die Serilog-Konfiguration in `App.OnStartup` wird bisher von keinem Test direkt geprüft; `AppTests` ersetzen `Log.Logger` bereits selbst durch einen In-Memory-Sink und sind von der Fabrik-Umstellung unabhängig. Vorhandene Tests erwarten keine EF-Core-`Executed DbCommand`-Meldungen in Dateien.

### E2E-Tests (primärer Funktionsnachweis)

Es sind **keine neuen FlaUI-/WPF-E2E-Tests** erforderlich.

Begründung: Die Anforderung betrifft keinen über UI oder Nutzeraktion erreichbaren Benutzerfluss und es wird ausdrücklich keine UI geändert. Der relevante Systemablauf beginnt beim Prozessstart und im Serilog-File-Sink; ein sichtbares WPF-Fenster würde die Rollierung, Retention und Namespace-Filterung nicht zusätzlich beweisen, sondern nur die ohnehin unveränderte `OnStartup`-Aufrufkette wiederholen. Der primäre Funktionsnachweis erfolgt deshalb durch reale Datei-Sink-Tests gegen temporäre Dateisystemverzeichnisse mit derselben produktiven Konfigurationsfabrik. Die bestehende E2E-Hilfsfunktion zur Startup-Logdiagnose wird zusätzlich gegen sequenznummerierte Dateinamen abgesichert.

Welche bestehenden E2E-Tests müssen angepasst werden?

Keine.

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path: Logging läuft über das Größenlimit hinaus weiter | Systemereignis: Die Anwendung schreibt so viele Logereignisse, dass die aktuelle Datei `fileSizeLimitBytes` erreicht | `logs`-Verzeichnis existiert noch nicht oder enthält ältere Dateien; keine besonderen Konfigurationen oder Sitzungen erforderlich | Anwendung startet; `logs` wird erzeugt; erste Tagesdatei entsteht; Limit wird erreicht; Sink öffnet `_001`; weitere Ereignisse laufen in die neue Datei | Neben der ersten Datei existiert eine sequenznummerierte Folgedatei; neue Logeinträge erscheinen nach dem Limit weiterhin; kein stiller Logstopp | Automatisierter Test `FileSink_WithSmallSizeLimit_RollsMultipleTimesAndAppliesRetention` mit kleinem Limit; zusätzlich manuelle Sichtprüfung der produktiven Dateinamen nach einem Rollierungsfall |
| 2 | Mehrere größenbedingte Rollierungen pro Tag und Retention | Hohe Loglast erzeugt mehr als eine Sequenzdatei innerhalb desselben Tages | Es können keine, wenige oder bereits mehrere passende `softwareschmiede-*.log`-Dateien vorhanden sein | Datei erreicht wiederholt das Limit; `_001`, `_002` usw. entstehen; beim Öffnen weiterer Dateien löscht Serilog die ältesten passenden Dateien oberhalb des Retention-Limits | Das Verzeichnis bleibt auf höchstens 14 produktive Logdateien und damit ungefähr 1,4 GiB zuzüglich geringer Event-Überlänge begrenzt; die neuesten Sequenzdateien bleiben erhalten | Derselbe automatisierte Kleine-Limits-Test mit testweisem Retentionwert; implementierungsbegleitende Verifizierung gegen `Serilog.Sinks.File` 7.0.0 |
| 3 | Standardbetrieb reduziert EF-Rauschen, ohne Warnungen oder andere Informationen zu verlieren | EF Core oder die Microsoft-Logging-Infrastruktur erzeugt eine Meldung in `Microsoft.EntityFrameworkCore.Database.Command` | `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING` ist nicht gesetzt; Anwendung läuft mit Standardkonfiguration | `Information`-Command-Ereignis wird dem Override zugeführt; gleichzeitig werden EF-`Warning` und eine nicht-EF-`Information` geschrieben | EF-`Information` fehlt in der Datei; EF-`Warning` und die übrige Anwendungs-`Information` sind vorhanden | Automatisierter Test `EfCoreCommandOverride_DefaultFiltersInformationButDiagnosticActivationAllowsIt` |
| 4 | Temporäre EF-Command-Diagnose ist aktivierbar und reversibel | Menschlicher Auslöser: Supporter/Entwickler setzt die dokumentierte Umgebungsvariable vor dem Start | Variable ist zunächst nicht gesetzt; keine UI-Einstellung vorhanden oder erforderlich | `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING=1` im Prozesskontext setzen; Anwendung starten; Datenbankaktionen ausführen; Variable entfernen; Anwendung erneut starten | Während des diagnostischen Laufs erscheinen detaillierte EF-Command-`Information`-Meldungen; nach Entfernen und Neustart erscheinen sie nicht mehr | Automatisierter Test `IsEfCoreCommandLoggingEnabled_OnlyExactValueOneActivates` für die Verdrahtung Umgebungsvariable → Fabrikparameter, Positivteil des Override-Tests `EfCoreCommandOverride_DefaultFiltersInformationButDiagnosticActivationAllowsIt` für die Konfigurationswirkung plus dokumentierte manuelle Anleitung in `docs/help/stabilitaet/troubleshooting.md` |
| 5 | Startup-Logdiagnose bleibt nach Größenrollierung nutzbar | E2E-Infrastruktur liest nach einem App-Start neue Logeinträge | Es existieren eine Basis-Tagesdatei und eine neuere sequenznummerierte Datei desselben Tages | `AppStartupLogInspector.Snapshot` bzw. `GetNewEntries` bestimmt die neueste Datei über `LastWriteTimeUtc` und liest ab Dateianfang, wenn ein Rollover erkannt wird | Startup-Fehler aus der neuesten `_001`-Datei werden weiterhin gefunden | Neuer Regressionstest `GetNewEntries_WithSizeRolledSequenceFile_SelectsNewestFile` |
| 6 | Fehlendes Log-Verzeichnis | Erster Start nach Installation oder nach manuellem Löschen des Verzeichnisses | `logs` existiert nicht | `App.OnStartup` erzeugt das Verzeichnis vor der Sink-Erzeugung; erstes Logereignis öffnet die erste Datei | Logging startet ohne Benutzeraktion; keine Fehlermeldung wegen fehlendem Verzeichnis | Indirekt durch die neuen Datei-Sink-Tests, die jeweils mit einem frisch erzeugten temporären Verzeichnis starten; produktiv unveränderte bestehende Verzeichnislogik |

## Offene Punkte

Keine.

Getroffene autonome Annahmen sind als Designentscheidungen dokumentiert: `100 MiB` pro Datei, Beibehaltung von `retainedFileCountLimit: 14`, enger Override nur für `Microsoft.EntityFrameworkCore.Database.Command`, Aktivierung detaillierter EF-Command-Logs über `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING=1`. Das Datum des Beobachtungsfalls wird als nicht blockierender historischer Kontext behandelt.
