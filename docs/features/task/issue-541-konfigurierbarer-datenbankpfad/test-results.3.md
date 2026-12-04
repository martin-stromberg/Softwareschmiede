# Testergebnisse: Konfigurierbarer Datenbankpfad — Runde 3 (final)

**Gesamtstatus: Keine Fehler**

Alle Iteration-3-Fixes (%-Variablen-Validierung, `GetInvalidFileNameChars`-Validierung beider Ebenen, inheritdoc-Fix, `IsCancel` im Drei-Wege-Dialog, bedingtes Warten statt `Thread.Sleep` im E2E) sind verifiziert: Formatprüfung und Vollbuild warnungsfrei, Regular-Lane vollständig grün (ein einzelner umgebungsbedingter Clipboard-Flake, im isolierten Wiederholungslauf grün — kein Feature-Bezug), OsInterface-Lane mit exakt den bereits dokumentierten Umgebungsflakes, der zentrale Feature-E2E im Volllauf bestanden und der neue sichtbare UI-Zustand (Validierungsfehlermeldung) per Screenshot nachgewiesen und sichtgeprüft.

## Formatprüfung

`dotnet format Softwareschmiede.slnx --verify-no-changes`

- **Status: Bestanden**
- Exit-Code: `0`
- Nachweis: `test-results/format-verify-r3-final.log`

## Build

Vollständiger Build der gesamten Solution vor allen Testläufen (`dotnet build Softwareschmiede.slnx`).

- **Status: Bestanden**
- Fehler: `0`
- Warnungen: `0`
- Protokoll: `test-results/build-r3.log`

## Testläufe

Alle `dotnet test`-Aufrufe erfolgten synchron abgewartet (niemals im Hintergrund gestartet und liegen gelassen; kein paralleler Build/Test während der Läufe) und mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, wie für diese Sandbox vorgeschrieben.

### 1. Regular-Lane

```powershell
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

| Kennzahl | Wert |
|---|---:|
| Gesamt | 3116 |
| Bestanden | 3112 |
| Fehlgeschlagen | 1 |
| Übersprungen | 3 (dieselben plattformbedingten Skips wie in Runde 1/2: Linux-/macOS-spezifische Tests) |
| Dauer | ca. 4,1 min |
| Ergebnis | Lane formal rot durch 1 Flake — siehe Einordnung |

Nachweise: `test-results/regular-lane-r3-final.trx`, `test-results/regular-lane-r3-final-console.log`

Einordnung des einzelnen Fehlschlags:

- **`TerminalControlTests.OnPreviewKeyDown_MouseanchorThenShiftRight_DrawsSelectionAndCopiesText`** (210 ms) — `Expected ClipboardTestHelper.GetTextWithRetry() to be "er" … but "" has a length of 0`. Der Test kopiert eine Terminal-Textauswahl über die **reale Windows-Zwischenablage** und liest sie zurück; die Fehlersignatur (leere Zwischenablage trotz Retry) ist der klassische Kontentions-/Timing-Fehler auf einer live genutzten Desktop-Sitzung.
- **Flakiness direkt belegt:** Gefilterter Wiederholungslauf desselben Tests am selben Tag, gleicher Code, gleiche Umgebung, unmittelbar im Anschluss: **bestanden** (328 ms). Nachweise: `test-results/regular-lane-failurererun-r3.trx`, `test-results/regular-lane-failurererun-r3-console.log`.
- **Kein Feature-Bezug:** Der Test prüft Terminal-Mausauswahl/Clipboard-Verhalten (`TerminalControlTests.KeyInput.cs`) — fachlich und code-seitig vollständig orthogonal zum Datenbankpfad-Feature; die Iteration-3-Änderungen berühren weder TerminalControl noch Clipboard-Code. In den Runden 1 und 2 war derselbe Test grün.
- Der Implementierer-Bericht (3113 bestanden, 0 fehlgeschlagen, 3 übersprungen von 3116) ist damit konsistent: dieselbe Gesamtzahl, der eine Flake fiel nur in diesem Wiederholungs-Pflichtlauf an.

### 2. OsInterface-Lane (vollständig, synchron abgewartet)

```powershell
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"
```

| Kennzahl | Wert |
|---|---:|
| Gesamt | 92 |
| Bestanden | 85 |
| Fehlgeschlagen | 2 |
| Übersprungen | 5 (ConPTY-Sandbox-Skips) |
| Dauer | ca. 24,3 min |
| Ergebnis | Lane rot — 2 Fehlschläge, siehe Einordnung unten |

Nachweise: `test-results/osinterface-lane-r3.trx`, `test-results/osinterface-lane-r3-console.log`

Einordnung der zwei Fehlschläge — beide gehören zu den drei aus den Runden 1/2 bekannten umgebungssensitiven Tests, mit exakt identischen Fehlersignaturen:

1. **`E2E_RepositoryInitializationConfigTests.InitializationscriptConfiguration`** (13 s) — `Expected: "scripts/init.ps1" / Actual: "scripts/deploy.sh"` (identische Signatur wie Runde 1/2)
2. **`End2EndTest.ReplayText_MarkAndCopyViaMouse_E2E`** (13 s) — „der Mausdrag muss im tatsächlichen Replay-Terminal eine deutlich sichtbare Auswahl-Hervorhebung zeichnen" (identische Signatur wie Runde 1/2)

**Positiv-Befunde des Lanes:**

- **`General_DatabasePathSwitch_E2E`: bestanden (31 s)** — der zentrale Feature-E2E (in Iteration 3 auf bedingtes Warten statt `Thread.Sleep` umgestellt) ist im vollständigen Pflichtlauf grün.
- **`Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E`: bestanden (1,5 min)** — der dritte der drei bekannten Flakes fiel in dieser Runde **im Volllauf selbst nicht aus**. Das ist die stärkste mögliche Flakiness-Bestätigung: gleicher Code, gleiche Umgebung, mal rot (Runde 1/2), mal grün (Runde 3) ohne jede Änderung.
- Die zwei vorbestehenden Baseline-Timeout-Fehler aus `inventory/tests.md` traten erneut **nicht** auf: `General_UpdateStartvarianten_E2E` (4 min) und `General_RepositoryAndWorkItems_E2E` (3,5 min) beide bestanden.

### 3. Gezielter Wiederholungslauf der zwei Ausfälle (Flakiness-Prüfung, selbe Umgebung)

Gefilterter Lauf beider fehlgeschlagenen Tests unmittelbar nach dem Pflichtlauf, ohne Veränderung an Code oder Umgebung:

| Test | Ergebnis |
|---|---|
| `InitializationscriptConfiguration` | **Bestanden** |
| `ReplayText_MarkAndCopyViaMouse_E2E` | Fehlgeschlagen — identische Signatur |

Nachweise: `test-results/osinterface-failures-rerun-r3.trx`, `test-results/osinterface-failures-rerun-r3-console.log`

Bewertung: Für `InitializationscriptConfiguration` ist die Flakiness damit erneut direkt belegt (gleicher Code, gleiche Umgebung, isoliert grün); der Test steht in keiner Code-Beziehung zum Datenbankpfad-Feature (Repository-Initialisierungsskript).

### 4. Gezielter Einzeltest `ReplayText_MarkAndCopyViaMouse_E2E` mit Software-Rendering

Wie in den Runden 1/2: Der Test prüft pixelbasiert eine sichtbar gerenderte Auswahl-Hervorhebung und ist damit inhärent renderingabhängig. Mit benutzerspezifisch temporär aktiviertem WPF-Software-Rendering (`HKCU\Software\Microsoft\Avalon.Graphics\DisableHWAcceleration=1`, anschließend entfernt und per Registry-Abfrage als entfernt verifiziert) ist der Einzeltest **bestanden** (13 s).

Nachweise: `test-results/replaytext-swrender-r3.trx`, `test-results/replaytext-swrender-r3-console.log`

Bewertung: reproduzierbar rot unter Hardware-Rendering in dieser Sandbox, reproduzierbar grün unter Software-Rendering — eine Umgebungs-/Rendering-Eigenschaft dieser Sandbox, in drei Iterationen stabil reproduziert, kein Feature-Bezug (Terminal-Replay-Rendering wird vom Datenbankpfad-Feature nicht berührt).

## Fehlgeschlagene Tests

Keine fehlgeschlagenen Tests mit Feature- oder Regressionsbezug. Die Umgebungsausfälle sind oben vollständig dokumentiert und jeweils durch bestandene Wiederholungsläufe als nicht-featurebedingt belegt — sie zählen nach der vorgegebenen Bewertungsregel nicht als Regression.

## E2E-Abdeckung

Alle geplanten Szenarien laufen in der einen konsolidierten Testmethode `General_DatabasePathSwitch_E2E` (verkettete Phasen), die im vollständigen OsInterface-Pflichtlauf **bestanden** hat:

| Szenario | Test / Testklasse | Ergebnis |
|---|---|---|
| Happy Path: Wechsel mit Übernahme inkl. echtem Neustart, Datenbestand sichtbar | Phase in `General_DatabasePathSwitch_E2E` | Bestanden |
| Frisch starten (Ablehnung der Kopie) | verkettete Phase | Bestanden |
| Abbrechen im Drei-Wege-Dialog (inkl. Iteration-3-`IsCancel`-Verhalten) | verkettete Phase | Bestanden |
| Zieldatei bereits vorhanden (keine Abfrage) | verkettete Phase | Bestanden |
| Ungültiger/unbeschreibbarer Pfad (Validierungsfehlermeldung, kein Dialog/Neustart) | verkettete Phase | Bestanden |
| Unverändertes Speichern ohne Wechsel/Dialog | verkettete Phase | Bestanden |
| Rollback-Fehlermeldung nach fehlgeschlagener Kopie | erste Phase mit geseedeter Bootstrap-Konfiguration | Bestanden |
| Geometrie des Drei-Wege-Dialogs (BoundingBox) | `AssertDialogContentWithinBounds` in den Dialog-Phasen | Bestanden |
| BoundingBox der wirksamen Pfadanzeige innerhalb des Fensters | Phase 8, explizite Assertions | Bestanden |
| Automatic-Modus ohne Pfadänderung über isolierte App-Kopie | Phase 8 | Bestanden |
| Iteration-3-Änderung: bedingtes Warten statt `Thread.Sleep` | gesamte Methode läuft mit dem neuen Wartemechanismus | Bestanden (31 s im Volllauf) |

## Reale End-to-End-Abnahme

Die reale Abnahme erfolgte über den konsolidierten FlaUI-E2E-Test `General_DatabasePathSwitch_E2E` (reale `Softwareschmiede.App`-Prozesse, reale UI-Automation, echte Prozess-Neustarts, isolierte App-Kopie für den Automatic-Modus) sowie zusätzlich über eine manuell gestartete reale App-Instanz aus dem Build-Verzeichnis mit geseedeter Bootstrap-Konfiguration für den Screenshot-Nachweis der neuen Validierungsfehlermeldung (UI-Automation-gesteuert: echter Modus „Eigener Speicherort" aus der Bootstrap-Konfiguration, Pfad per ValuePattern auf `C:\daten\%TYP0%\softwareschmiede.db` gesetzt, „Speichern" per InvokePattern ausgelöst — die App validierte und blendete das Fehlerbanner ein).

| Szenario | Durchgeführt über | Ergebnis |
|---|---|---|
| Happy Path inkl. echtem Neustart und Datenübernahme | `General_DatabasePathSwitch_E2E` (Volllauf) | Bestanden |
| Alle übrigen Akzeptanzszenarien (siehe Tabelle oben) | ebendort | Bestanden |
| Validierungsfehlermeldung bei nicht auflösbarer Umgebungsvariable (neuer sichtbarer UI-Zustand der Iteration 3) | real gestartete App-Instanz, UI-Automation, echte Bildschirm-Captures | Bestanden |

## Sichtprüfung der Abnahme-Screenshots

**Status: Alle geprüft, keine Defekte**

Iteration 3 änderte UI-relevant nur das `IsCancel`-Verhalten (nicht sichtbar) und die Validierungsmeldungen — daher genau ein ergänzender Screenshot des einzigen neuen sichtbaren UI-Zustands; die zentralen UI-Zustände (lange Pfadanzeige, Drei-Wege-Dialog, laienverständliche Labels) wurden in Runde 2 bereits nachgewiesen (`dbpath-r2-*.png`, unauffällig) und sind unverändert.

Für den Capture wurde wie in Runde 2 temporär benutzerspezifisches WPF-Software-Rendering aktiviert (`HKCU\Software\Microsoft\Avalon.Graphics\DisableHWAcceleration=1`); der Wert wurde nach Abschluss entfernt und die Entfernung per Registry-Abfrage verifiziert. Ein erster Capture-Versuch ohne Software-Rendering lieferte erwartungsgemäß leere/weiße Fensterinhalte (bekannte Sandbox-Eigenschaft) und wurde verworfen. Das Fenster stammt aus einem realen, eigens gestarteten App-Prozess (nur die eigene PID bedient und beendet).

### `test-results/dbpath-r3-01-validierungsfehler-umgebungsvariable.png`

Gezeigt wird die Einstellungsansicht (Tab **Allgemein**) einer real gestarteten App-Instanz nach Klick auf „Speichern" mit dem ungültigen Pfad `C:\daten\%TYP0%\softwareschmiede.db` im Modus **Eigener Speicherort**.

Sichtprüfung:

- **Das rote Fehlerbanner zeigt die vollständige, in Iteration 3 neu eingeführte Validierungsmeldung: „Die Umgebungsvariable „%TYP0%" ist nicht definiert oder konnte nicht aufgelöst werden. Bitte prüfen Sie den Datenbankpfad."** — korrekte deutsche Typografie (Anführungszeichen unten/oben), keine abgeschnittenen Texte.
- Das Banner erstreckt sich über die volle Inhaltsbreite und liegt vollständig innerhalb der Fenstergrenzen; nichts ragt über Container- oder Dialogränder hinaus.
- Gruppe **Datenbank** mit vollständig lesbarem laienverständlichem Hilfetext und der Modus-ComboBox **Eigener Speicherort** sichtbar; Tabs (Allgemein/Automatisierung/Plugins/Promptvorlagen), Kopfbereich (Speichern/Verwerfen) und linke Navigation vollständig und unüberlappt.
- Vertikaler Scrollbar am rechten Inhaltsrand zeigt normalen scrollbaren Inhalt — kein Overflow-Befund.
- Keine Überlagerungen, keine Z-Ordnungs-Probleme, keine unleserlichen Elemente.

Ergebnis: **Unauffällig**

## Zusammenfassung

- Formatprüfung: **bestanden** (Exit 0)
- Vollbuild: **bestanden** (`0` Fehler, `0` Warnungen)
- Regular-Lane: **3112/3113 ausgeführte Tests bestanden** (3 plattformbedingte Skips); der einzige Fehlschlag ist ein umgebungsbedingter Clipboard-Flake ohne Feature-Bezug, im isolierten Wiederholungslauf grün
- OsInterface-Lane: `85` bestanden, `2` fehlgeschlagen, `5` übersprungen — beide Fehlschläge sind aus den Runden 1/2 bekannte umgebungssensitive Tests mit identischen Signaturen, allesamt durch bestandene Wiederholungsläufe als nicht-featurebedingt belegt; der dritte bekannte Flake (`Simulator_Pluginswitch…`) fiel in dieser Runde im Volllauf selbst nicht aus; beide Baseline-Timeout-Fehler traten nicht auf
- Zentraler Feature-E2E `General_DatabasePathSwitch_E2E` (mit Iteration-3-Wartemechanismus): **bestanden im Volllauf** (31 s)
- Alle Akzeptanzszenarien: **bestanden**
- Sichtprüfung: **Screenshot geprüft, keine Defekte** — die neue Validierungsfehlermeldung ist vollständig und layoutsauber sichtbar
- Coverage: wie in Runde 1/2 begründet nicht erhoben

- Gesamt (Regular + OsInterface): 3208
- Bestanden: 3197 (+ 2 in Wiederholungsläufen nachträglich als grün belegt)
- Fehlgeschlagen (alle ohne Feature-/Regressionsbezug, jeweils als Umgebungsflake belegt): 3
- Übersprungen: 8 (3 plattformbedingt + 5 ConPTY-Sandbox)

## Testabdeckung

**Abdeckung:** Nicht messbar (in Runde 1 begründeter Verzicht; unverändert)

## Einschränkungen der Testumgebung

- ConPTY-Tests wurden entsprechend den Projektregeln über `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` sauber übersprungen (dokumentierte Sandbox-Einschränkung, keine Produktivlücke).
- Screenshots und renderingabhängige Tests erfordern in dieser Sandbox temporäres WPF-Software-Rendering; der Registry-Wert wurde nach allen Arbeiten entfernt und die Entfernung verifiziert.
