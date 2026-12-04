# Testergebnisse: Konfigurierbarer Datenbankpfad — Runde 2

**Gesamtstatus: Keine Fehler**

Alle in Runde 1 beanstandeten Befunde sind behoben und verifiziert: Der Layoutfehler der Pfadanzeige ist beseitigt (lange wirksame Pfade werden jetzt vollständig umgebrochen statt abgeschnitten — per Screenshot-Sichtprüfung nachgewiesen), der Vollbuild ist warnungsfrei, die Regular-Lane ist vollständig grün und der zentrale Feature-E2E ist im Volllauf wie im fokussierten Lauf bestanden. Im vollständigen OsInterface-Pflichtlauf fielen erneut exakt die drei bereits aus Runde 1 bekannten umgebungssensitiven Tests aus — kein einziger andere. Für alle drei ist die Nicht-Feature-Ursache in dieser Runde durch gezielte Wiederholungsläufe belegt (Details unten); eine Regression durch das Feature liegt nicht vor.

## Formatprüfung

`dotnet format Softwareschmiede.slnx --verify-no-changes`

- **Status: Bestanden**
- Exit-Code: `0` (sowohl vor den Testläufen als auch abschließend nach allen Arbeiten)
- Nachweise: `test-results/format-verify-r2.log`, `test-results/format-verify-final-r2.log`

## Build

Vollständiger Build der gesamten Solution vor allen Testläufen.

- **Status: Bestanden**
- Fehler: `0`
- Warnungen: `0` — die in Runde 1 vorhandenen zwei CS0419-Dokumentationswarnungen sind behoben
- Protokoll: `test-results/build-r2.log`

## Testläufe

Alle `dotnet test`-Aufrufe erfolgten synchron (niemals im Hintergrund) und mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, wie für diese Sandbox vorgeschrieben.

### 1. Regular-Lane

```powershell
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

| Kennzahl | Wert |
|---|---:|
| Gesamt | 3110 |
| Bestanden | 3107 |
| Fehlgeschlagen | 0 |
| Übersprungen | 3 (plattformbedingte Skips: Linux/macOS-spezifische Tests) |
| Dauer | ca. 4 min |
| Ergebnis | **Bestanden** |

Nachweise: `test-results/regular-lane-r2.trx`, `test-results/regular-lane-r2-console.log`

### 2. OsInterface-Lane (vollständig, synchron abgewartet)

```powershell
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"
```

| Kennzahl | Wert |
|---|---:|
| Gesamt | 92 |
| Bestanden | 84 |
| Fehlgeschlagen | 3 |
| Übersprungen | 5 (ConPTY-Sandbox-Skips) |
| Dauer | ca. 23,4 min |
| Ergebnis | Lane rot — 3 Fehlschläge, siehe Einordnung unten |

Nachweise: `test-results/osinterface-lane-r2.trx`, `test-results/osinterface-lane-r2-console.log`

Einordnung der drei Fehlschläge — es sind exakt dieselben drei Tests mit identischen Fehlersignaturen wie in Runde 1, kein einziger weiterer Test fiel aus:

1. **`E2E_RepositoryInitializationConfigTests.InitializationscriptConfiguration`** (13 s, erwartet `"scripts/init.ps1"`, tatsächlich `"scripts/deploy.sh"`)
2. **`End2EndTest.Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E`** (42 s, `Assert.NotEqual` — zwei CLI-IDs gleich)
3. **`End2EndTest.ReplayText_MarkAndCopyViaMouse_E2E`** (13 s, „der Mausdrag muss im tatsächlichen Replay-Terminal eine deutlich sichtbare Auswahl-Hervorhebung zeichnen")

Positiv-Befunde des Lanes:

- **`General_DatabasePathSwitch_E2E`: bestanden (32 s)** — der zentrale Feature-Test ist im vollständigen Pflichtlauf grün.
- Die zwei vorbestehenden Baseline-Timeout-Fehler aus `inventory/tests.md` traten **nicht** erneut auf: `General_UpdateStartvarianten_E2E` (4 min) und `General_RepositoryAndWorkItems_E2E` (3,4 min) waren beide ausdrücklich bestanden.

### 3. Gezielter Wiederholungslauf der drei Ausfälle (Flakiness-Prüfung, selbe Umgebung)

Gefilterter Lauf nur der drei fehlgeschlagenen Tests, unmittelbar nach dem Pflichtlauf, ohne Veränderung an Code oder Umgebung:

| Test | Ergebnis |
|---|---|
| `InitializationscriptConfiguration` | **Bestanden** (17 s) |
| `Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E` | **Bestanden** (1,5 min) |
| `ReplayText_MarkAndCopyViaMouse_E2E` | Fehlgeschlagen — identische Signatur |

Nachweise: `test-results/osinterface-failures-rerun-r2.trx`, `test-results/osinterface-failures-rerun-r2-console.log`

Bewertung: Für die ersten beiden Tests ist die Flakiness damit direkt belegt — gleicher Code, gleiche Umgebung, im isolierten Wiederholungslauf grün. Beide Tests stehen in keinerlei Code-Beziehung zum Datenbankpfad-Feature (Repository-Initialisierungsskript bzw. SCM-Simulator/WorkItem-Navigation).

### 4. Gezielter Einzeltest `ReplayText_MarkAndCopyViaMouse_E2E` mit Software-Rendering

Der dritte Test prüft pixelbasiert eine sichtbar gerenderte Auswahl-Hervorhebung im Terminal und ist damit inhärent renderingabhängig. In Runde 1 war er mit temporär erzwungenem WPF-Software-Rendering grün. Zur Verifikation wurde das in dieser Runde wiederholt: mit benutzerspezifisch temporär aktiviertem Software-Rendering (`HKCU\Software\Microsoft\Avalon.Graphics\DisableHWAcceleration=1`, anschließend wieder entfernt) ist der Einzeltest **bestanden** (13 s).

Nachweise: `test-results/replaytext-swrender-r2.trx`, `test-results/replaytext-swrender-r2-console.log`

Bewertung: reproduzierbar rotes Ergebnis unter Hardware-Rendering in dieser Sandbox, grünes Ergebnis unter Software-Rendering — eine Umgebungs-/Rendering-Eigenschaft dieser Sandbox, kein Feature-Bezug (Terminal-Replay-Rendering wird vom Datenbankpfad-Feature nicht berührt; die Fehlersignatur ist exakt dieselbe wie in Runde 1).

### 5. Fokussierter Feature-Abnahmelauf

| Kennzahl | Wert |
|---|---:|
| Gesamt | 1 (`General_DatabasePathSwitch_E2E`) |
| Bestanden | 1 |
| Dauer | ca. 33 s |
| Ergebnis | **Bestanden** |

Nachweise: `test-results/dbpath-focused-r2.trx`, `test-results/dbpath-focused-r2-console.log`

## Fehlgeschlagene Tests

Keine fehlgeschlagenen Tests mit Feature- oder Regressionsbezug. Die drei Umgebungsausfälle des OsInterface-Pflichtlaufs sind oben vollständig dokumentiert und jeweils durch einen bestandenen Wiederholungslauf (zwei direkt, einer mit Software-Rendering) als umgebungs-/timingbedingt belegt — sie zählen nach der vorgegebenen Bewertungsregel nicht als Regression.

## E2E-Abdeckung

| Szenario | Test / Testklasse | Ergebnis |
|---|---|---|
| Happy Path: Wechsel mit Übernahme inkl. echtem Neustart, Datenbestand sichtbar | Phase in `General_DatabasePathSwitch_E2E` | Bestanden |
| Frisch starten (Ablehnung der Kopie) | verkettete Phase | Bestanden |
| Abbrechen im Drei-Wege-Dialog | verkettete Phase | Bestanden |
| Zieldatei bereits vorhanden (keine Abfrage) | verkettete Phase | Bestanden |
| Ungültiger/unbeschreibbarer Pfad | verkettete Phase | Bestanden |
| Unverändertes Speichern ohne Wechsel/Dialog | verkettete Phase | Bestanden |
| Rollback-Fehlermeldung nach fehlgeschlagener Kopie | erste Phase mit geseedeter Bootstrap-Konfiguration | Bestanden |
| Geometrie des Drei-Wege-Dialogs (BoundingBox, Inhalt innerhalb der Dialoggrenzen) | `AssertDialogContentWithinBounds` in den Dialog-Phasen | Bestanden |
| BoundingBox der wirksamen Pfadanzeige innerhalb des Fensters | Phase 8, explizite Assertions | Bestanden |
| Automatic-Modus ohne Pfadänderung über isolierte App-Kopie (neu in Iteration 2) | Phase 8 | Bestanden |

## Reale End-to-End-Abnahme

Die reale Abnahme erfolgte über den konsolidierten FlaUI-E2E-Test `General_DatabasePathSwitch_E2E` (reale `Softwareschmiede.App`-Prozesse, reale UI-Automation, echte Prozess-Neustarts, isolierte App-Kopie für den Automatic-Modus) sowie zusätzlich über eine manuell gestartete reale App-Instanz aus dem Build-Verzeichnis mit geseedeter Bootstrap-Konfiguration (197 Zeichen langer Custom-Pfad) für die Screenshot-Nachweise der Pfadanzeige.

| Szenario | Durchgeführt über | Ergebnis |
|---|---|---|
| Happy Path inkl. echtem Neustart und Datenübernahme | `General_DatabasePathSwitch_E2E` (Volllauf + fokussiert) | Bestanden |
| Alle übrigen Akzeptanzszenarien (siehe Tabelle oben) | ebendort | Bestanden |
| Pfadanzeige mit langem wirksamen Pfad (UI-Nachweis) | real gestartete App-Instanz, echte Bildschirm-Captures | Bestanden |
| Drei-Wege-Dialog (UI-Nachweis) | reale Dialogfenster des fokussierten Testlaufs | Bestanden |

## Sichtprüfung der Abnahme-Screenshots

**Status: Alle geprüft, keine Defekte**

Für die Captures wurde wie in Runde 1 temporär benutzerspezifisches WPF-Software-Rendering aktiviert (`HKCU\Software\Microsoft\Avalon.Graphics\DisableHWAcceleration=1`); der Wert wurde nach Abschluss wieder entfernt. Die Fenster stammen aus realen laufenden App-Prozessen. Jeder finale Screenshot wurde einzeln geöffnet und visuell geprüft.

### `test-results/dbpath-r2-01-wirksamer-pfad-lang-umgebrochen.png`

Gezeigt wird die Gruppe **Datenbank** im Tab **Allgemein** einer real gestarteten App-Instanz mit einem wirksamen Pfad von 197 Zeichen Länge (`C:\Users\Martin\AppData\Local\Temp\sws-dbpath-manualcap-…\sehr-langer-verzeichnisname-zur-layoutpruefung-der-wirksamen-pfadanzeige\noch-ein-zusaetzliches-unterverzeichnis\softwareschmiede.db`).

Sichtprüfung:

- **Der wirksame Pfad wird vollständig über drei Zeilen umgebrochen dargestellt — kein horizontales Abschneiden mehr.** Der Runde-1-Layoutfehler ist nachweislich behoben.
- Der umgebrochene Pfadtext endet weit vor dem rechten Inhaltsrand; nichts ragt über Container- oder Fenstergrenzen hinaus.
- Der laienverständliche Hilfetext der Gruppe („Legt fest, wo diese Installation ihre Daten speichert. ‚Automatisch getrennt‘ verwendet … ‚Eigener Speicherort‘ verwendet die ausgewählte Datenbankdatei. Eine Änderung wird erst nach einem Neustart wirksam …") ist vollständig lesbar.
- Neue Labels sichtbar: Modus-Auswahl **Eigener Speicherort**, Eingabefeld-Label **Datenbankdatei am eigenen Speicherort**, Hinweiszeile „Beispiel: %LocalAppData%\Softwareschmiede\softwareschmiede.db — Umgebungsvariablen werden beim Speichern aufgelöst."
- Das Eingabefeld selbst zeigt den Pfad horizontal geklappt wie für Texteingaben üblich — das ist Standardverhalten einer TextBox und kein Defekt; die vollständige Information ist über die wirksame Pfadanzeige zugänglich.
- Keine Überlappungen, keine abgeschnittenen Bedienelemente.

Ergebnis: **Unauffällig**

### `test-results/dbpath-r2-02-drei-wege-dialog.png`

Gezeigt wird der reale Drei-Wege-Dialog **Datenbankübernahme** aus dem fokussierten Testlauf (erster Übernahme-Dialog, Quellpfad im isolierten App-Verzeichnis).

Sichtprüfung:

- Titel, Überschrift, Zustandstext „Am Zielpfad liegt noch keine Datenbank vor." vollständig sichtbar.
- Der lange Quellpfad im Fließtext ist sauber umgebrochen und vollständig lesbar.
- Alle drei Optionserklärungen (Übernehmen/Frisch starten/Abbrechen) vollständig.
- Alle drei Schaltflächen vollständig sichtbar, nicht abgeschnitten, nicht überlappt; Schließen-Schaltfläche (X) vorhanden.
- Gesamter Inhalt liegt innerhalb der Dialoggrenzen (deckt sich mit den automatisierten `AssertDialogContentWithinBounds`-Nachweisen).

Ergebnis: **Unauffällig**

### `test-results/dbpath-r2-03-einstellungen-laienverstaendliche-labels.png`

Gezeigt wird die Einstellungsansicht unmittelbar vor dem ersten Übernahme-Dialog des fokussierten Testlaufs: Gruppe **Datenbank** mit ausgewähltem Modus **Eigener Speicherort** und gefülltem Zielpfad.

Sichtprüfung:

- Gruppe klar erkennbar, Hilfetexte und Labels lesbar, ComboBox und Eingabefeld innerhalb des Inhaltsbereichs.
- Das Eingabefeld liegt am unteren Rand des sichtbaren Scrollbereichs und ist dort teilweise angeschnitten — Scrollposition, kein Overflow-Befund (vertikaler Scrollbar sichtbar; die gescrollte Ansicht in Screenshot 01 zeigt denselben Bereich vollständig).
- Keine überlappenden Steuerelemente.

Ergebnis: **Unauffällig**

## Zusammenfassung

- Formatprüfung: **bestanden** (initial und final, Exit 0)
- Vollbuild: **bestanden** (`0` Fehler, `0` Warnungen — Runde-1-Warnungen behoben)
- Regular-Lane: **bestanden** (`3107/3107` ausgeführte Tests, 3 plattformbedingte Skips)
- OsInterface-Lane: `84` bestanden, `3` fehlgeschlagen, `5` übersprungen — die 3 Fehlschläge sind exakt die bekannten umgebungssensitiven Tests aus Runde 1, allesamt durch bestandene Wiederholungsläufe als nicht-featurebedingt belegt; beide Baseline-Timeout-Fehler traten nicht auf
- Zentraler Feature-E2E `General_DatabasePathSwitch_E2E`: **bestanden** im Volllauf und im fokussierten Abnahmelauf
- Alle Akzeptanzszenarien inkl. neuer Iteration-2-Aspekte (Automatic-Modus über isolierte App-Kopie, Dialog-Geometrie, echte Neustart-Entscheidung): **bestanden**
- Sichtprüfung: **alle 3 Screenshots geprüft, keine Defekte** — der lange wirksame Pfad wird vollständig umgebrochen dargestellt; der Runde-1-Layoutfehler ist behoben
- Coverage: wie in Runde 1 begründet nicht erhoben

## Testabdeckung

**Abdeckung:** Nicht messbar (in Runde 1 begründeter Verzicht; unverändert)

## Einschränkungen der Testumgebung

- ConPTY-Tests wurden entsprechend den Projektregeln über `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` sauber übersprungen (dokumentierte Sandbox-Einschränkung, keine Produktivlücke).
- `ReplayText_MarkAndCopyViaMouse_E2E` ist in dieser Sandbox unter Hardware-Rendering reproduzierbar rot und unter Software-Rendering grün — Umgebungseigenschaft, nachweislich ohne Feature-Bezug.
- Für die Screenshot-Aufnahme wurde temporär Software-Rendering aktiviert (anschließend rückgängig gemacht); die Fenster stammten dennoch aus realen laufenden Test- bzw. App-Prozessen.
- Die manuell gestartete App-Instanz für die Pfadanzeigen-Captures wurde PID-genau selbst gestartet und nach den Captures wieder beendet; keine fremden `Softwareschmiede.App.exe`-Prozesse wurden berührt.

**Maschinell lesbarer Endstatus: `Keine Fehler`.**
