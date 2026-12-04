# Testergebnisse: Konfigurierbarer Datenbankpfad

**Gesamtstatus: Fehler vorhanden**

Die fachliche Feature-Abnahme ist grundsätzlich erfolgreich: Der konsolidierte reale End-to-End-Test `General_DatabasePathSwitch_E2E` ist sowohl im vollständigen OsInterface-Lauf als auch im fokussierten Abnahmelauf bestanden. Die Regular-Lane ist vollständig grün. Der Gesamtstatus ist dennoch **„Fehler vorhanden“**, weil im vollständigen OsInterface-Lauf drei andere Tests fehlschlugen und die Sichtprüfung einen horizontal abgeschnittenen wirksamen Pfad in den Einstellungen zeigt.

## Formatprüfung

`dotnet format Softwareschmiede.slnx --verify-no-changes`

- **Status: Bestanden**
- Exit-Code: `0`
- Finale Prüfung nach Abschluss der Test- und Screenshot-Arbeiten: `test-results/format-verify-final.log`

## Build

Vor den Testläufen wurde ein vollständiger Build ausgeführt.

- **Status: Bestanden**
- Fehler: `0`
- Warnungen: `2`
- Beide Warnungen sind derselbe mehrdeutige XML-Dokumentationsverweis `Process.Start` in `src/Softwareschmiede.App/Services/WpfApplicationRestartService.cs:11` (`CS0419`). Sie stehen nicht in Verbindung mit einem Testfehler.
- Protokoll: `test-results/build.log`

## Testläufe

Alle automatisierten `dotnet test`-Aufrufe wurden mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ausgeführt, wie für diese Sandbox vorgeschrieben. Dadurch werden ConPTY-abhängige Tests sauber als übersprungen statt als sandboxespezifische Timeouts gemeldet.

### 1. Regular-Lane

Kommando:

```powershell
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis:

| Kennzahl | Wert |
|---|---:|
| Gesamt | 3097 |
| Ausgeführt | 3094 |
| Bestanden | 3094 |
| Fehlgeschlagen | 0 |
| Übersprungen | 3 |
| Dauer | ca. 4 min |
| Ergebnis | **Bestanden** |

Nachweise:

- TRX: `test-results/regular-lane-issue541.trx`
- Konsole: `test-results/regular-lane-console.log`

### 2. OsInterface-Lane

Kommando:

```powershell
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"
```

Ergebnis:

| Kennzahl | Wert |
|---|---:|
| Gesamt | 92 |
| Ausgeführt | 87 |
| Bestanden | 84 |
| Fehlgeschlagen | 3 |
| Übersprungen | 5 |
| Dauer | ca. 23 min |
| Ergebnis | **Fehlgeschlagen** |

Nachweise:

- TRX: `test-results/osinterface-lane-issue541.trx`
- Konsole: `test-results/osinterface-lane-console.log`

Wichtig für die Einordnung:

- Der zentrale Feature-Test `General_DatabasePathSwitch_E2E` ist in diesem vollständigen OsInterface-Lauf **bestanden**.
- Die zwei in `inventory/tests.md` dokumentierten vorbestehenden FlaUI-Timeout-Fehler traten in diesem Lauf nicht erneut auf. `General_UpdateStartvarianten_E2E` war ausdrücklich bestanden.
- Die drei tatsächlich fehlgeschlagenen Tests sind nicht die in der Baseline dokumentierten Timeout-Fehler und werden daher hier als Fehler des vollständigen Laufs ausgewiesen.
- Ein späterer gezielter Wiederholungslauf nur dieser drei Tests war mit temporär erzwungenem WPF-Software-Rendering grün (`3/3`, siehe `test-results/osinterface-failures-rerun-swrender.trx`). Das ändert nichts am Ergebnis des vollständigen Pflichtlaufs, zeigt aber eine deutliche Umgebungs-/Rendering-Sensitivität.

### 3. Fokussierter Feature-Abnahmelauf

Kommando: gefilterter Lauf von `General_DatabasePathSwitch_E2E`.

Ergebnis:

| Kennzahl | Wert |
|---|---:|
| Gesamt | 1 |
| Bestanden | 1 |
| Fehlgeschlagen | 0 |
| Dauer | ca. 31 s |
| Ergebnis | **Bestanden** |

Nachweise:

- TRX: `test-results/dbpath-focused-external-screenshots.trx`
- Konsole: `test-results/dbpath-focused-external-console.log`

## Fehlgeschlagene Tests im vollständigen OsInterface-Lauf

### 1. `Softwareschmiede.Tests.E2E.End2EndTest.ReplayText_MarkAndCopyViaMouse_E2E`

- Dauer: ca. 13 s
- Datei/Zeile: `src/Softwareschmiede.Tests/E2E/E2E_ConsoleTestWindow.cs:34`
- Fehlerauszug: „der Mausdrag muss im tatsächlichen Replay-Terminal eine deutlich sichtbare Auswahl-Hervorhebung zeichnen“
- Einordnung: Nicht Teil der dokumentierten Baseline-Fehler. Daher zunächst als Fehler des Pflichtlaufs zu behandeln. Der gezielte Wiederholungslauf mit Software-Rendering war bestanden, was auf eine Rendering-/Umgebungssensitivität hindeutet.

### 2. `Softwareschmiede.Tests.E2E.E2E_RepositoryInitializationConfigTests.InitializationscriptConfiguration`

- Dauer: ca. 13 s
- Datei/Zeile: `src/Softwareschmiede.Tests/E2E/E2E_RepositoryInitializationConfigTests.cs:81`
- Fehlerauszug: erwartet `"scripts/init.ps1"`, tatsächlich `"scripts/deploy.sh"`
- Einordnung: Nicht Teil der dokumentierten Baseline-Fehler. Daher zunächst als Fehler des Pflichtlaufs zu behandeln. Der gezielte Wiederholungslauf war bestanden.

### 3. `Softwareschmiede.Tests.E2E.End2EndTest.Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E`

- Dauer: ca. 43 s
- Datei/Zeile: `src/Softwareschmiede.Tests/E2E/E2E_TaskSwitchViaMenu.cs:87`
- Fehlerauszug: `Assert.NotEqual` schlug fehl; zwei WorkItem-/CLI-IDs waren gleich (`6c2418b2-e568-4cca-8b6c-df721da7944a`)
- Einordnung: Nicht Teil der dokumentierten Baseline-Fehler. Daher zunächst als Fehler des Pflichtlaufs zu behandeln. Der gezielte Wiederholungslauf war bestanden.

## Reale End-to-End-Abnahme des Features

Die reale Abnahme erfolgte nicht durch bloße Quelltextlektüre oder isolierte Mocks, sondern über den realen konsolidierten FlaUI-E2E-Test `General_DatabasePathSwitch_E2E` (`src/Softwareschmiede.Tests/E2E/MainTest.cs`, Implementierung in `src/Softwareschmiede.Tests/E2E/E2E_DatabasePathSettings.cs`). Der Test startet reale `Softwareschmiede.App`-Prozesse, bedient die Oberfläche über UI-Automation und prüft das Verhalten über mehrere tatsächliche Anwendungsneustarts hinweg.

Die Umgebung war bewusst so gewählt, dass die produktive Bootstrap-Konfiguration verwendet wird:

- `SOFTWARESCHMIEDE_TEST_MODE=1`
- kein `SOFTWARESCHMIEDE_TEST_DB_PATH`
- `SOFTWARESCHMIEDE_TEST_BOOTSTRAP_CONFIG_PATH` auf eine isolierte Test-Bootstrap-Datei

### E2E-Abdeckung der Akzeptanzszenarien

| Akzeptanzszenario | E2E-Nachweis | Ergebnis |
|---|---|---|
| Rollback-Fehlermeldung bei fehlgeschlagener Übernahme | innerhalb `General_DatabasePathSwitch_E2E` geprüft | **Bestanden** |
| Happy Path: spezifischer Pfad, Speichern, Übernahme-Dialog, Neustart, Datenübernahme | innerhalb `General_DatabasePathSwitch_E2E` geprüft | **Bestanden** |
| Frisch starten: neue leere Datenbank am Zielpfad | innerhalb `General_DatabasePathSwitch_E2E` geprüft | **Bestanden** |
| Abbrechen: Wechsel wird nicht durchgeführt | innerhalb `General_DatabasePathSwitch_E2E` geprüft | **Bestanden** |
| Ungültiger Pfad: Validierung/Fehlermeldung, kein Wechsel | innerhalb `General_DatabasePathSwitch_E2E` geprüft | **Bestanden** |
| Unverändertes Speichern: kein unnötiger Wechsel/Dialog | innerhalb `General_DatabasePathSwitch_E2E` geprüft | **Bestanden** |
| Vorhandene Zieldatei: Verhalten bei bereits vorhandener Datenbank | innerhalb `General_DatabasePathSwitch_E2E` geprüft | **Bestanden** |
| BoundingBox/Layout der Pfadanzeige bleibt innerhalb des Layouts | innerhalb `General_DatabasePathSwitch_E2E` automatisiert geprüft | **Bestanden** |
| Sichtprüfung zentraler Bildschirme an realen Screenshots | siehe nächster Abschnitt | **Fehler vorhanden** |

Damit ist die funktionale End-to-End-Kette einschließlich echter Prozess-Neustarts und Dateiübernahme grün. Die gefundene Abweichung ist ein sichtbares Layoutproblem bei der Anzeige des wirksamen Pfads.

## Screenshots und Sichtprüfung

Die finalen Screenshots wurden aus realen Fenstern des laufenden E2E-Tests aufgenommen. Da `PrintWindow`/Element-Captures in dieser Sandbox für die WPF-Fenster leere oder schwarze Bilder lieferten, erfolgte die Aufnahme extern über echte Bildschirmbereiche. Für diese Aufnahmen wurde temporär benutzerspezifisches WPF-Software-Rendering aktiviert (`HKCU\Software\Microsoft\Avalon.Graphics\DisableHWAcceleration=1`); der Wert wurde anschließend wieder entfernt. Die Produktivdateien wurden dafür nicht dauerhaft verändert.

### 1. `test-results/dbpath-01-einstellungen-modus-pfad.png`

Gezeigt wird die Gruppe **Datenbank** im Tab **Allgemein** mit:

- Hilfetext zur Datenbankablage und zum Neustartverhalten
- ausgewähltem Modus **Spezifischer Pfad**
- ausgefülltem Feld **Spezifischer Datenbankpfad**
- sichtbarem Scrollbar-Kontext des Einstellungsbereichs

Sichtprüfung:

- Die Gruppe ist klar erkennbar.
- Beschriftungen und Hilfetexte sind lesbar.
- ComboBox und Eingabefeld liegen innerhalb des Inhaltsbereichs.
- Das Eingabefeld ist am unteren sichtbaren Rand des scrollbaren Bereichs teilweise angeschnitten; das ist an dieser Stelle als Scrollposition zu interpretieren und kein eigenständiger Overflow-Befund, weil der vertikale Scrollbar sichtbar ist.
- Keine überlappenden Steuerelemente erkennbar.

Ergebnis: **unauffällig**

### 2. `test-results/dbpath-02-uebernahme-drei-wege-dialog.png`

Gezeigt wird der reale Drei-Wege-Dialog **Datenbankübernahme** mit:

- Titel und Überschrift
- Zustandstext „Am Zielpfad liegt noch keine Datenbank vor.“
- Quell- und Zielpfadinformation
- Erklärungen zu den drei Optionen
- den Schaltflächen **Übernehmen**, **Frisch starten** und **Abbrechen**

Sichtprüfung:

- Alle drei Optionen sind vollständig sichtbar und lesbar.
- Die Buttons sind nicht abgeschnitten und nicht überlappt.
- Der lange Pfad wird im Text umgebrochen. Der Umbruch mitten im Pfad ist unüblich, aber lesbar und verdeckt keine Bedienelemente.
- Fensterbreite und Inhalt wirken stimmig.

Ergebnis: **unauffällig**

### 3. `test-results/dbpath-03-einstellungen-wirksamer-pfad.png`

Gezeigt wird die Gruppe **Datenbank** mit:

- Modus **Spezifischer Pfad**
- ausgefülltem spezifischem Datenbankpfad
- Zeile **Wirksamer Pfad:** unterhalb des Eingabefelds

Sichtprüfung:

- Der wirksame Pfad beginnt lesbar, läuft dann aber horizontal über den sichtbaren Inhaltsbereich hinaus und wird am rechten Fenster-/Layoutrand abgeschnitten.
- Es ist kein Zeilenumbruch des wirksamen Pfads erkennbar.
- Ein horizontaler Scrollbereich ist nicht sichtbar.
- Dadurch ist die wirksame Pfadangabe für lange reale Pfade praktisch nicht vollständig lesbar.

Ergebnis: **Layoutfehler vorhanden** — lange wirksame Pfade werden horizontal abgeschnitten statt vollständig umgebrochen oder anderweitig vollständig zugänglich gemacht.

## Coverage

Eine numerische Coverage-Angabe wurde in diesem Abnahmelauf **nicht erhoben**. `coverlet.collector` ist im Testprojekt zwar vorhanden, die vorgegebenen vollständigen Lane-Kommandos wurden jedoch ohne Coverage-Collector ausgeführt; eine nachträgliche Coverage-Messung hätte die mehrminütigen Lanes erneut vollständig wiederholen müssen. Deshalb wird hier bewusst keine unbelastbare Prozentzahl berichtet.

## Einschränkungen der Testumgebung

- ConPTY-Tests wurden entsprechend den Projektregeln in dieser Sandbox über `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` übersprungen. Das ist keine produktive Abdeckungslücke im interaktiven Entwicklerbetrieb, sondern eine dokumentierte Sandbox-Einschränkung.
- Die drei nicht featurebezogenen OsInterface-Fehler waren im vollständigen Pflichtlauf rot, im späteren gezielten Wiederholungslauf jedoch grün. Das legt Umgebungs- oder Timing-Sensitivität nahe. Sie können aufgrund dieser Datenlage nicht als definitiv durch Issue 541 verursachte Regressionen bewiesen werden, bleiben aber als Fehler des Pflichtlaufs dokumentiert.
- Für die Screenshot-Aufnahme musste wegen der Sandbox-Grafikausgabe temporär Software-Rendering aktiviert werden. Die Fenster selbst stammten dennoch aus realen laufenden Testprozessen.

## Zusammenfassung

- Formatprüfung: **bestanden**
- Vollbuild: **bestanden** (`0` Fehler, `2` bekannte Dokumentationswarnungen)
- Regular-Lane: **bestanden** (`3094/3094` ausgeführte Tests)
- OsInterface-Lane: **fehlgeschlagen** (`84` bestanden, `3` fehlgeschlagen, `5` übersprungen)
- Zentraler Feature-E2E `General_DatabasePathSwitch_E2E`: **bestanden** im vollständigen Lane-Lauf und erneut im fokussierten Abnahmelauf
- Alle acht fachlichen Akzeptanzszenarien des Datenbankpfad-Features: **durch realen E2E-Test bestanden**
- Reale Sichtprüfung: **ein Layoutfehler** — lange wirksame Datenbankpfade werden in den Einstellungen horizontal abgeschnitten

**Maschinell lesbarer Endstatus: `Fehler vorhanden`.**
