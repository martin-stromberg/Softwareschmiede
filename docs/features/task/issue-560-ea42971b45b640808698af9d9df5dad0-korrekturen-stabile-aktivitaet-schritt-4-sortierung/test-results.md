# Testergebnisse — Schritt 4: Stabile Aktivitätssortierung der Aufgabenliste im Datums-Modus

**Status: Keine Fehler in allen anforderungsbezogenen Lanes** (ein nicht änderungsbezogener, umgebungsbedingter E2E-Teilschritt außerhalb des Anforderungsumfangs ist unten transparent dokumentiert)

Hinweis: Kein delegierbarer Unteragent verfügbar; die Läufe wurden vom ausführenden Agenten synchron ausgeführt und ausgewertet. Alle `dotnet test`-Aufrufe erfolgten mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, wie für diese Sandbox vorgeschrieben.

## Builds und statische Prüfungen

| Prüfung | Befehl | Ergebnis |
|---|---|---|
| Vollständiger Build vor den Testläufen | `dotnet build Softwareschmiede.slnx` | **Erfolgreich, 0 Warnungen, 0 Fehler** (mehrfach, zuletzt vor der vollen Lane) |
| Formatprüfung | `dotnet format Softwareschmiede.slnx --verify-no-changes` | **Exit 0, keine Abweichungen** |

## Vollständige Testlanes

| Lane | Befehl | Ergebnis |
|---|---|---|
| Stabile reguläre Lane | `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | **3520 erfolgreich, 0 Fehler, 3 plattformbedingte Skips, gesamt 3523**, Dauer 4 min 28 s |
| Integrationstests gesamt | `dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj` | **484 erfolgreich, 0 Fehler, 0 Skips**, Dauer 1 min 10 s |

Die drei Skips sind die bereits aus Schritt 3 bekannten plattformbezogenen Tests (`Open_OnNotWindows_ThrowsPlatformNotSupportedException`, zwei Linux/macOS-Shutdown-Auflösungen) und stehen nicht in Bezug zur Änderung.

## Gezielte Nachweise der Anforderung

### Unit: Sortdeskriptoren (`WorkItemsListsViewTests`)

- `Configure_ShouldApplyGroupingAndSorting_WhenModeIsDate` — Deskriptorreihenfolge exakt `SortTimestamp` desc → `Priority` asc → `Title` asc → `Id` asc, keine Gruppierung.
- `Configure_ShouldOrderByPriorityWithinGroup_AndFlat` — Prioritäts-Inversion sichtbar: im flachen Datums-Modus sortiert die laufende Aufgabe mit ältestem Zeitstempel ans Ende (Priorität führt nicht mehr); im gruppierten Modus bleibt die Prioritätsstaffel unverändert führend.
- `Configure_ShouldTieBreakDeterministically_WhenTimestampIsEqual_InDateMode` (neu) — bei gleichem Zeitstempel deterministisch `Running` vor `NeedsClarification` vor `Other`, innerhalb der Stufe Titel aufsteigend.
- Gruppenmodi-Assertions (Repository/KI/Art) unverändert bestanden — Nachweis der unveränderten Modi.

### Unit: Mapping (`MainWindowViewModelTests.RefreshActiveWorkItemsAsync_ShouldMapSortTimestamp`)

- Zweig 1: ohne fachliche Aktivität fällt `SortTimestamp` auf `CreatedAt` zurück — **obwohl `LastCliStartUtc` gesetzt ist** (belegt: CLI-Start ist keine Sortierquelle mehr).
- Zweig 2: mit gesetztem `LastActivityUtc` mappt `SortTimestamp` auf die Aktivität.

### Unit/Integration: Datenquelle (`WorkItemServiceTests`)

- `GetActiveWorkItemsAsync_ShouldSortByLastActivityDescThenByCreationDate_WhenCalled` — Aktivitätsreihenfolge mit bewusst **widersprüchlich** gesetzten CLI-Startzeitpunkten (Irrelevanz-Nachweis); Fallback `CreatedAt` mittendrin.
- `GetActiveWorkItemsAsync_ShouldIgnoreLastHeartbeatForSorting_WhenLastActivityExists` — neuere Heartbeats/CLI-Starts ziehen keine Aufgabe nach vorn.
- SQLite-Integration `GetActiveWorkItemsAsync_ShouldSortByLastActivityDescThenByCreationDate_WhenUsingSqlite` — echte SQL-Übersetzung der COALESCE-Sortierung.

Ergebnis des gezielten Batchs vorab: **170/170 erfolgreich** (Unit), **1/1** (SQLite gezielt); in den vollen Lanes oben enthalten.

## Konsolidierter E2E (`E2E_WorkItemsListModes`, keine neue Testmethode je Teilaspekt)

Der bestehende konsolidierte FlaUI-Test `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (kanonischer Ausführungspfad: `General_RepositoryAndWorkItems_E2E`) wurde um die Schritt-4-Nachweise erweitert und **zweimal vollständig erfolgreich** ausgeführt (1. Lauf innerhalb des konsolidierten Gesamttests bis zum nicht änderungsbezogenen späteren Teilschritt, 2. Lauf fokussiert mit Screenshot-Erzeugung, jeweils ~1 min 40 s, 0 Fehler):

- **Sichtbare Reihenfolge zeitstempelgeführt:** exakte erwartete Ordnung der 25 Kacheln — bereite Aufgabe ohne Aktivität (Erstellungs-Fallback T-5s) vorne, klärungsbedürftige Aufgabe mittendrin (T-15s, nicht als Klärungsfall weit oben), laufende Repo-Aufgabe mit ältester Aktivität (T-300s) **letzte** — sichtbarer Beweis „Zeitstempel vor Priorität".
- **Statuswechsel-Stabilität (AK 2+3):** nach Status-Flips Started↔Waiting zweier Aufgaben, simuliertem CLI-Prozessende der Repo-Aufgabe (Laufdaten/`LastCliStartUtc` zurückgesetzt) und brandneuem `LastCliStartUtc` eines anderen Laufs blieb die sichtbare Reihenfolge **exakt** erhalten — kein Fallback-Sprung, keine Umsortierung.
- **Prompt-Sprung (AK 4):** nach simulierter neuer fachlicher Aktivität (`LastActivityUtc`) sprang allein die zuvor letzte Repo-Aufgabe an die Spitze; alle anderen Positionen blieben unverändert.
- **Gruppierte Modi, Fallback-Gruppen, Zuklapp-Persistenz, Neustart-Wiederherstellung:** unverändert bestanden (Vorgehensentscheidung 3).

## Reale End-to-End-Abnahme

Die Anwendung wurde real per FlaUI gestartet und der Listenfluss vollständig durchgespielt: Aufgaben anlegen, Modi umschalten (Seitenleiste und Dashboard), flache Datums-Sortierung mit geseedeter Aktivitäts-Zeitlinie, DB-gesteuerte Status-/Prozessende-/Prompt-Manipulationen mit sichtbarer Reaktion nach dem 5-s-Refresh, App-Neustart mit persistierter Modus-/Zuklapp-Wiederherstellung — vom Auslöser bis zur sichtbaren Wirkung. **Bestanden.**

## Sichtprüfung der Abnahme-Screenshots

**Bestanden** — jeder Screenshot wurde einzeln geöffnet und auf Layout-Defekte geprüft (Inhalt über Container-Rand hinaus, abgeschnittene Texte/Icons, falsche Breiten, Unleserlichkeit). Finale Pfade (im Feature-Verzeichnis committed, Originale zusätzlich unter `D:\Temp\e2e-screenshots-schritt4\`):

| Screenshot | Sichtprüfung |
|---|---|
| `screenshots/01-seitenleiste-repository-gruppe-staffel.png` | Repository-Modus aktiv, Kacheln sauber dreizeilig, ⚠-Badge und „2 Todos" ungeschnitten, kein Clipping |
| `screenshots/02-seitenleiste-flach-staffel-zaehler.png` | Flache Liste, sichtbares Listenende in exakt erwarteter Aktivitätsordnung (Lauf-20 → Bereit-1 → Repo-Aufgabe), Fußzeilen-Zähler „22 laufende Automatisierung(en)" lesbar |
| `screenshots/03-dashboard-repository-gruppen.png` | Dashboard-Gruppenköpfe mit Anzahlen „modi-repo (1)"/„Ohne Repository (24)", Symbolzeile einzeilig, kein Überlauf |
| `screenshots/04-seitenleiste-gruppe-zugeklappt.png` | Zugeklappte Gruppe zeigt nur Kopf mit Anzahl, andere Gruppe aufgeklappt — korrekt |
| `screenshots/05-dashboard-gescrollt-kopfzeile-fixiert.png` | Kopfzeile bleibt beim Scrollen fixiert, unterste Kacheln vollständig im Viewport, Gruppenstaffel-Reihenfolge sichtbar korrekt |
| `screenshots/06-seitenleiste-gescrollt-opentodos-sichtbar.png` | Gescrollte flache Liste ohne Layoutdefekte (OpenTodos-Clipping selbst wurde per UIA-Bounds assertionert) |
| `screenshots/06-gruppen-nach-neustart-zugeklappt.png` | Zuklapp-Zustand nach App-Neustart wiederhergestellt, Köpfe/Anzahlen korrekt |
| `screenshots/07-seitenleiste-zugeklappt-ohne-aufgabenliste.png` | Aufgabenliste bei eingeklappter Seitenleiste korrekt ausgeblendet (die vertikal umbrechende Fußzeilen-Zeile im 48-px-Streifen ist vorhandenes, nicht änderungsbezogenes Verhalten) |
| `screenshots/08-flach-statuswechsel-stabil.png` | **Stabilitätsnachweis:** nach Statuswechseln/Prozessende unveränderte sichtbare Ordnung — Repo-Aufgabe weiterhin letzte Position |
| `screenshots/09-flach-prompt-sprung-spitze.png` | **Kernnachweis:** nach neuem fachlichem Prompt liegt die zuvor letzte Repo-Aufgabe sichtbar an der Spitze, gefolgt von der bereiten Aufgabe vor den laufenden — Texte/Icons ungeschnitten, Footer „21 laufende Automatisierung(en)" korrekt aktualisiert |

Keine Layout-Defekte festgestellt.

## Nicht änderungsbezogener Umgebungsbefund (außerhalb des Anforderungsumfangs)

Der konsolidierte Gesamttest `General_RepositoryAndWorkItems_E2E` scheiterte in dieser Sandbox im Teilschritt `TerminalFallbackDiagnostics_PipeFallbackAndRequiresPtyError_E2E` (Issue-271-Szenario) am Timeout des erwarteten Fehlerbanners nach Plugin-Wechsel auf `Softwareschmiede.Devin`. Abgrenzung:

- Der Fehler tritt **isoliert reproduzierbar** auf (fokussierter Einzellauf desselben Szenarios, identische Stelle, 53 s) — unabhängig von den Schritt-4-Seeds; das Schritt-4-Szenario selbst lief im selben konsolidierten Lauf zuvor vollständig durch.
- Der Diff dieses Branches berührt keinerlei Terminal-/Prozess-/Plugin-Infrastruktur (nur Sortierung, Mapping, Dokumentation, Listentests).
- App-Log-Analyse: das Szenario startet real `devin acp` — die `devin`-Executable ist **in dieser Umgebung tatsächlich installiert** (es ist eine Devin-Host-Umgebung), sodass der erwartete harte Startfehler des RequiresPty-/NotFound-Pfads nicht eintritt und der erwartete Fehlerbanner-Zustand ausbleibt. Die vorhergehenden Szenario-Schritte (Pipe-Fallback mit `[Terminal-Diagnose]`/`PtyVerfuegbar=False`-Marker, eingeschränkter Modus in der Statusleiste) verliefen erfolgreich.
- Zusätzlich war die erste Testausführung durch ein überlappendes „Windows-Sicherheit"-PickerHost-Fenster auf dem interaktiven Desktop blockiert (HitTest `other process`); das Fenster wurde unbeschadet minimiert/aus dem Klickbereich verschoben, danach liefen alle UI-Tests ungestört.

**Bewertung:** umgebungsbedingt und nachweislich nicht durch diese Änderung verursacht; keine Coveragelücke für Schritt 4, da das Terminal-Fallback-Szenario zur Sortierungsanforderung in keiner Beziehung steht. Verbleibendes Risiko: ob das Devin-Plugin-Wechselverhalten bei installiertem `devin` zusätzlich ein echtes (vorexistierendes) Produktproblem ist, kann in dieser Sandbox nicht entschieden werden und sollte in einer interaktiven Session ohne installierte Devin-CLI bzw. separat verifiziert werden — empfohlen als eigenständige Untersuchung außerhalb dieses Issues.

## Fehlgeschlagene Tests

Keine in den anforderungsbezogenen Lanes. (Der oben dokumentierte Terminal-Fallback-Teilschritt ist nicht Bestandteil dieser Anforderung und nachweislich umgebungsbedingt.)
