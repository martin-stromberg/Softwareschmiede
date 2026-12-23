# Umsetzungsplan: Modernisiertes Redesign der Orchestrierungs-Oberflächen (Schritt 10)

Stand: 2026-12-22, **Gate passiert — Anwenderentscheidungen vom 2026-12-22 verbindlich:** (1) Design-Richtung **B — Timeline**, keine Mischform; SCM-Ereignisse und Settings in Richtung B nachgeneriert (screen2/screen3 light, screen1c dark-timeline); (2) Scope-Ausschlüsse A1–A3 **bestätigt**; (3) resx vollumfänglich für alle berührten Views; (4) Zeitdarstellung wie empfohlen (Uhrzeit mit Sekunden klein, Datumstrenner bei Tageswechsel).

Eingaben: `requirement.md`, `inventory.md`, Stitch-Entwürfe unter `design/` (Stitch-Projekt `projects/13385768892635234457`)

---

## 1. Erzeugte Stitch-Entwürfe (Phase 1, Teilergebnis)

| Datei | Screen | Designrichtung | Designsystem |
|---|---|---|---|
| `design/screen1-projekt-orchestrierung-dark.png` | Projekt-Orchestrierung (Session-Verlauf) | **A: „Karten-Feed“, dunkel** — Beitrags-Karten mit farbigen Art-Badges (Agent indigo, Anwender amber, Fehler rot, Ereignisbatch cyan, Überlegung gedämpft kursiv, Werkzeug mono kompakt), Uhrzeit klein rechts pro Beitrag, großzügige Abstände, 2-spaltig mit rechter Spalte für Prompt/Pause/Audit | `Project Orchestration Workspace` (Indigo #6366F1, Inter/JetBrains Mono, DARK) |
| `design/screen1b-projekt-orchestrierung-light-timeline.png` | Projekt-Orchestrierung (Session-Verlauf) | **B: „Timeline“, hell** — kompakte, informationsdichte Entwicklerwerkzeug-Ästhetik (VS/JetBrains-artig), vertikale Zeitachse links mit farbigen Art-Markern, Gruppierung nach Zeitabschnitten („14:25–14:30“) mit Zwischenüberschriften, Zeitstempel klein links, flach ohne Karten | `Developer Light` (Blau #0969DA, Inter/JetBrains Mono, LIGHT) |
| `design/screen2-scm-ereignisse-dark.png` | SCM-Ereignisse (Warteschlange) | Richtung A (gleiches Designsystem, dark) — Master-Detail, Status-Badges, Fehlerbanner, Zustandszeile | `Project Orchestration Workspace` |

**Adressierte Nutzerkritik in beiden Richtungen:** vollständig umbrechender Text (kein Abschneiden), visuell unterscheidbare Eintragsarten statt monochromer Textwand, aufbereitete Beiträge statt Fragmente, Zeitstempel gliedernd statt wiederholend (A: sparsam rechts; B: gruppierte Zeitabschnitte + Uhrzeit links).

### Design-Entgleisungen (erfundene Extras, NICHT Teil des Auftrags)

Stitch hat trotz Ausschlussformulierung Elemente erfunden, die **nicht** in die Umsetzung übernommen werden dürfen:

1. Linke Navigationsleiste mit „Neue Sitzung"-Schaltfläche (Screen 1/2) und App-Rahmen „Orchestrix Studio"/„Projekt-Orchestrierung" mit Top-Tabs (Übersicht/Sitzungen/Audit-Log), Suche „Strg+K", Deploy-Button, Workspace-Version — die WPF-App hat eigene Navigation (MainWindow), der Orchestrierungsbereich ist in die ProjectDetailView eingebettet. **Umgang:** bei der WPF-Abbildung entfällt das komplette App-Chrome; nur die Inhaltsbereiche werden übernommen. „Neue Sitzung" existiert als Nutzeraktion nicht (Sessions entstehen automatisch) — kein Feature-Ausbau.
2. „Ereignisstream aktiv" / „Live-Ansicht"-Indikator — entspricht zwar der realen Aktivitätsanzeige, aber als eigenes Badge nicht vorgesehen; optional auf die vorhandene `OrchestrationActivityText`-Information mappen.
3. „Prüfen"-Schaltfläche in SCM-Ereignisse-Detail — muss gegen die tatsächlich vorhandenen Aktionen der `ScmEventQueueView` geprüft werden (Inventory nennt Öffnen/Prüfen/Abbrechen nicht gesichert; Verifikation in der Implementierungsphase, nur vorhandene Aktionen werden angeboten).
4. Screen 1b: Prompt-Text im Beispiel nennt „config/legacy.yaml" u. ä. — nur Platzhalter, irrelevant.

## 2. Scope-Klärung

**Verarbeitungseinheit:** die Orchestrierungs-Oberflächen der WPF-App. **Auslöser:** Nutzerabnahme (Gate). **Wirkung:** modernisierte, konsistente Darstellung ohne Funktionsänderung.

### Enthalten (priorisiert)

1. **ProjectDetailView — Orchestrierungsbereich** (kritischster Screen, enthält den Session-Verlauf): Umstellung der Verlaufsanzeige von flachen Strings auf **typisierte Verlaufsbeiträge** (neues UI-Item-Modell im ViewModel: EntryType, Text, Zeitstempel, ggf. Batch-Bezug) mit art-abhängiger visueller Darstellung (Badges/Farben/Kursiv/Mono), sparsamer Zeitdarstellung, garantiertem Umbruch. Gleiches Muster für Zwischenprompt-FIFO-Liste und Audit-Liste. Neugruppierung der Bereiche gemäß Entwurf (Status kompakt, Verlauf dominant, Eingabe darunter, Prompt/Pause/Audit in Nebenspalte oder klar gegliederter Reihenfolge).
2. **ScmEventQueueView** — Master-Detail gemäß Entwurf, Status-Badges.
3. **SettingsView — SCM-/Orchestrierungs-/Prompt-Bereiche** — konsistente Gliederung, Verkürzung/Strukturierung der Erklärungstextwände (z. B. ein-/ausklappbare Hilfestellung oder kompaktere Gruppierung); keine inhaltliche Änderung der Texte, nur Darstellung/Struktur.

### Scope-Ausschlüsse (Status: offen — Bestätigung erforderlich)

- **A1 (bestätigt 2026-12-22):** DashboardView-/TaskDetailView-/ActiveTasksListControl-Anteile und MainWindow-Navigation werden in diesem Schritt **nicht** umgestaltet (Projektplan nennt sie nur „ggf."). Begründung: der kritische Schmerz sitzt im Orchestrierungsbereich der ProjectDetailView und der Ereignisliste; der Rest ist nicht orchestrierungsspezifisch. Risiko: Inkonsistenz zum neuen Erscheinungsbild der Nachbaransichten.
- **A2 (bestätigt 2026-12-22):** Der Session-Verlauf der **AcpSession-/TaskDetail-Ansichten** (`AcpSessionViewModel`, ähnliches String-Listen-Muster) bleibt unverändert — er ist Worker-CLI-Ausgabe, nicht Orchestrierung. Nutzerkritik bezog sich ausschließlich auf den Orchestrierungs-Session-Verlauf.
- **A3 (bestätigt 2026-12-22):** Kein Umbau des App-Chromes (kein Seitenmenü, keine Top-Tabs) — die Stitch-Navigations-Elemente sind Entgleisungen, siehe oben.

## 3. Offene Punkte — ALLE AM 2026-12-22 VOM ANWENDER ENTSCHIEDEN (kein verbleibender offener Punkt)

1. **Design-Richtung: A (Karten-Feed, dark) vs. B (Timeline, light) vs. Mischform.** Konkrete Varianten: `design/screen1-projekt-orchestrierung-dark.png` (A) und `design/screen1b-projekt-orchestrierung-light-timeline.png` (B) ansehen. Sachliche Abwägung:
   - A: moderner, großzügiger, starke Typentrennung durch Karten+Badges; Dark-first passt zum vermutlich dominant genutzten DarkTheme; höherer vertikaler Platzverbrauch pro Beitrag.
   - B: dichter, mehr Beiträge pro Bildschirm, Zeitgruppierung adressiert die Zeitstempel-Flut am präzisesten; nüchterner Entwicklerwerkzeug-Charakter; weniger „modern" im Sinne von FA-8.
   - Mischform denkbar: Typen-Badges/Farben aus A mit Zeitgruppierung und Dichte aus B (Umsetzung in beiden Themes ohnehin Pflicht — die Richtungswahl betrifft Struktur/Typografie, nicht das Farbschema).
   - **Wichtig:** Unabhängig von der Richtung muss die App beide Themes (Dark/Light) korrekt darstellen (AK-6) — die Wahl „dark vs. light" ist also keine Entweder-oder-Frage des Erscheinungsbilds, sondern der Struktur (Karten vs. Timeline).
2. **Bestätigung der Scope-Ausschlüsse A1–A3** (siehe oben).
3. **Umfang der resx-Migration:** Die Orchestrierungs-XAML enthalten heute hartkodierte deutsche Strings (Regelverletzung im Bestand). Vollumfängliche resx-Überführung aller berührten Bereiche (empfohlen, da ohnehin jeder Text angefasst wird) — oder nur neue Texte in resx und Bestand unangetastet? Empfehlung: vollumfänglich für alle im Redesign berührten Views.
4. **Zeitdarstellung im Verlauf:** relative/ggf. gruppierte Zeit (Richtung B: Abschnittsüberschriften) oder Uhrzeit pro Beitrag (Richtung A)? Sekunden-Genauigkeit beibehalten (Korrelation mit Audit) — ja/nein? Empfehlung: Uhrzeit mit Sekunden im Beitrag klein, keine Datumswiederholung am selben Tag; Datumstrenner bei Tageswechsel.

## 4. Umsetzungskonzept (Phase 2, nach Gate — hier nur skizziert)

### 4.1 Architektur

- Neues typisiertes Anzeigemodell im ViewModel, z. B. `OrchestrationTranscriptDisplayItem` (EntryType-Art als Enum/Typ, Text, Zeitstempel, Batch-Kurzkennung) statt `ObservableCollection<string>`; `FormatTranscriptEntry` entfällt bzw. wird zur Mapping-Logik, die die vorhandenen Guard-Tests (`ProjectDetailViewModelSyncLinesTests` u. a.) entsprechend angepasst auf das neue Modell prüfen.
- XAML: `ItemsControl`/ListBox mit `DataTemplateSelector` oder typisiertem Template (Badge-Border, Farben über DynamicResource — **keine** hartkodierten Hex-Farbwerte; semantische Brushes in beiden Themes ergänzen: z. B. `TranscriptAgentBrush`, `TranscriptThoughtBrush` … jeweils in `DarkTheme.xaml`/`LightTheme.xaml`).
- Datenquelle unverändert: `ProjectOrchestrationInsightService.ListTranscriptAsync` — keine Domain-/Persistenzänderung nötig (Annahme aus Inventory 2.1; finale Prüfung in Implementierung). Gruppierung/Zeitdarstellung ist reine ViewModel-/View-Aufgabe.
- AutomationProperties der bestehenden E2E-Tests beibehalten (`OrchestrationTranscript`, `ToggleSmartOrchestrationEnabled`, `SendIntermediatePrompt`, `IntermediatePromptInput` u. a.) — wo die Struktur neue Namen erzwingt, Tests konsolidiert anpassen.
- Kein `RaiseUiActionRequested`-bezug — Orchestrierungs-UI ist WPF ohne UiAction-Muster (Prüfung im Code-Review).

### 4.2 Schrittfolge (nach Gate)

1. Theme-Brushes/Tokens für Verlaufsarten in Dark/Light definieren (Mapping der Stitch-Semantikfarben auf Projekttokens).
2. ProjectDetailViewModel: typisiertes Verlaufs-/Prompt-/Audit-Item-Modell + Mapping, Gruppierung, Zeitformatierung (resx-fähig).
3. ProjectDetailView: Orchestrierungsbereich nach Entwurf neu strukturieren; Texte in resx (de/en).
4. ScmEventQueueView nach Entwurf; resx.
5. SettingsView-Orchestrierungsbereiche: Struktur/Gliederung, Textwände kompakt; resx.
6. FlaUI-E2E anpassen (konsolidiert, minimale Methodenzahl); geometrische Assertions für die neuen Container; Guard-/Unit-Tests anpassen.
7. Sichtprüfung Dark + Light über reale Abnahme-Screenshots.

### 4.3 Akzeptanzszenarien (überprüfbar)

**Happy Path:** Nutzer öffnet Projekt mit aktiver smarter Orchestrierung → Orchestrierungsbereich zeigt Schalter, kompakten Status und den Session-Verlauf als aufbereitete Beiträge → ein eingehender Ereignisbatch erscheint als eigener, visuell markierter Beitrag mit umbrechendem Volltext → ein Zwischenprompt des Nutzers erscheint hervorgehoben im Verlauf und mit FIFO-Status in der Zwischenprompt-Liste → kein Text ist horizontal abgeschnitten, keine Zeile wiederholt identische Zeitstempel-Präfixe als dominantes Element → Umschalten Dark/Light zeigt beide Varianten lesbar. **Ausgangszustand ohne Session:** leere Zustände sind leer aufbereitet (kein rohes „nichts"), Schalter/Status ehrlich. **Wiederaufnahme:** bei laufender Async-Verarbeitung (in Zustellung) bleibt die Liste stabil scrollend (bisheriges Scroll-Behavior `OnOrchestrationTranscriptScrollChanged` funktional erhalten).

### 4.4 Verifikation

- `dotnet build` vollständig, dann stabile Lane: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` (vollständig, synchron, nie im Hintergrund).
- FlaUI-E2E für den Orchestrierungsbereich (angepasst), inkl. BoundingBox-Assertions der Verlaufsbeiträge innerhalb des Containers (kein Überlauf = direkte Prüfung des Kernschmerzes).
- Reale End-to-End-Abnahme mit Screenshots beider Themes + Sichtprüfung jedes Screenshots (Lifecycle-Regel).
- `dotnet format Softwareschmiede.slnx --verify-no-changes` vor Push.

## 5. Risiken

- **resx-Umfang** kann groß werden (SettingsView 1422 Zeilen) — deshalb Eskalation Punkt 3.
- **E2E-Fragilität**: Strukturänderung erfordert sorgfältige AutomationId-Pflege; Konsolidierungsregel beachten.
- **Theme-Mapping**: Stitch-Farbsystem (Material-3-Token) muss auf die 8 existierenden DynamicResource-Brushes plus wenige neue semantische Brushes abgebildet werden — keine 1:1-Übernahme der Stitch-Palette.


---

## Nachtrag 2026-12-22 (nach Gate): verbindliche Umsetzungsfestlegungen

1. **Design-Richtung B — Timeline**: kompakte Entwicklerwerkzeug-Ästhetik, flach, 1px-Linien, hohe Informationsdichte, vertikale Zeitachse mit farbigen Art-Markern, Gruppierung nach 5-Minuten-Zeitabschnitten mit Zwischenüberschriften, Datumstrenner bei Tageswechsel, Uhrzeit mit Sekunden klein (Format `HH:mm:ss`). Referenz-Screens: `design/screen1b-…-light-timeline.png` (hell), `design/screen1c-…-dark-timeline.png` (dunkel — beide Themes Pflicht), `design/screen2-scm-ereignisse-light.png`, `design/screen3-einstellungen-scm-orchestrierung-light.png`. Stitch-Entgleisungen (App-Chrome, Top-Tabs, Seitennavigation, „Neue Sitzung", Suche, Deploy, Platzhalter wie `{{repo.name}}` im Settings-Entwurf — das Feature existiert nicht) werden nicht umgesetzt; die „Prüfen"-Aktion aus dem frühen screen2-Entwurf existiert real nicht — die Richtung-B-Nachgenerierung enthält korrekt nur „Öffnen"/„Abbrechen"; die Implementierung bildet ausschließlich die real vorhandenen Aktionen der ScmEventQueueView ab.
2. **resx-Befund (Implementierungsrelevant):** Die WPF-App besitzt **keinerlei** bestehende Lokalisierungsinfrastruktur (0 resx-Dateien, alle Strings hartkodiert — verifiziert per `find src/Softwareschmiede.App -name "*.resx"` → leer). Die Anwenderentscheidung „vollumfängliche Überführung aller berührten Views" erfordert daher den Neuaufbau einer minimalen Lokalisierungsinfrastruktur: neutrale `UiStrings.resx` (de) + `UiStrings.en.resx` (en) + MarkupExtension `{loc:Loc Key}`; Migration sämtlicher UI-Texte der berührten Bereiche (ProjectDetailView-Orchestrierungsbereich, ScmEventQueueView, SCM-/Orchestrierungs-/Prompt-Abschnitte der SettingsView). Nicht berührte Bestands-Views bleiben unverändert hartkodiert (außerhalb des bestätigten Scopes).
3. **Typisiertes Anzeigemodell:** `OrchestrationTranscriptDisplayItem` (Art, Text, Zeit, Batch-Kurzkennung, Gruppenheader), typisierte Zwischenprompt-/Audit-Items; `FormatTranscriptEntry`-Flachstrings entfallen; Guard-Tests werden auf das neue Modell umgeschrieben.
