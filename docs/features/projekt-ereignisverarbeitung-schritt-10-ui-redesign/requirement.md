# Anforderung: Modernisiertes Redesign der Orchestrierungs-Oberflächen (Google Stitch)

Stand: 2026-12-22
Anforderungstyp: Feature-Wunsch
Quelle: Projektplan Schritt 10 (`docs/projects/projekt-ereignisverarbeitung/project-plan.md`), FA-8 aus `docs/projects/projekt-ereignisverarbeitung/requirement.md`, konkrete Nutzerkritik am Session-Verlauf (Screenshot `C:\Session-Verlauf-Chronologisch.png`, Ist-Zustand 22.12.2026)

Hinweis zur Lesart: **Vorgabe** = unmittelbar aus Nutzeräußerung/Projektplan abgeleitet, **Annahme** = Interpretation, bedarf der Bestätigung.

---

## 1. Ziel

**Vorgabe (FA-8, Nutzerwortlaut):** „schau mal, dass du die entwickelten uis von stitch nochmal modern gestalten lässt und mit einfacher ux" — die im Zusammenhang der smarten Orchestrierung entstandenen Oberflächen der WPF-Anwendung erhalten ein modernes Redesign mit einfacher, klarer UX, entworfen mit Google Stitch und nach Nutzerabnahme (Gate) in WPF umgesetzt. Kein genereller UI/UX-Umbau der übrigen Anwendung.

## 2. Konkrete Nutzerkritik am Ist-Zustand (verbindliche Pain Points)

**Vorgabe (Nutzer, 22.12.2026):** „sieht grausam aus, muss bei dem UI-Schritt unbedingt richtig gemacht werden" — am konkreten Beispiel **Session-Verlauf (chronologisch)** in der Projekt-Orchestrierungsansicht (Screenshot `C:\Session-Verlauf-Chronologisch.png`):

1. **Horizontal abgeschnittene Zeilen statt Umbruch:** Eintrittstexte werden mitten im Wort abgeschnitten („bedarf.", „Die Bearbeitungss", „ession zu", „; der") — der Inhalt ist unvollständig und unleserlich. Obwohl `TextWrapping="Wrap"` im ItemTemplate gesetzt ist, bricht der Text faktisch nicht bzw. die Zeilen wirken abgeschnitten (fragmentarische Darstellung).
2. **Monochrome Textwand ohne visuelle Struktur/Hierarchie:** alle Einträge gleichförmig, keine Unterscheidung von Agent, Überlegung, Werkzeug, Plan, Anwender, Ereignisbatch, Fehler.
3. **Fragmente statt aufbereiteter Verlaufsbeiträge:** Einträge wirken wie rohe Textfetzen, nicht wie aufbereitete Beiträge eines Verlaufs.
4. **Einträge mit identischem Zeitstempel als gleichförmige Zeilen:** `[22.12.2026 16:04:45] Agent` wiederholt sich in jeder Zeile; Zeitstempel dominieren statt zu gliedern (keine Gruppierung, keine relativen/sparsamen Zeitangaben).
5. **Zuvor schon geäußert (Erprobung):** Die neuen Orchestrierungs-Funktionalitäten seien „einfach nur eingefügt worden, wo immer es gerade passte, ohne dass die UX in Ordnung ist" — die Anordnung der Orchestrierungs-Funktionen insgesamt (Schalter, Sessionstatus, Verlauf, Zwischenprompt, FIFO-Verlauf, projektbezogener Prompt, Pause, Audit) ist nicht konsistent/verständlich.

## 3. Fachliche Anforderungen

### FA-10-1: Stitch-Entwürfe der Orchestrierungs-Oberflächen

**Vorgabe (Projektplan Schritt 10, Phase 1):** Modernes Redesign per Google Stitch (MCP) für die betroffenen Ist-Oberflächen: ProjectDetailView (Orchestrierungsbereich inkl. Session-Verlauf, Schalter aus Schritt 1, Zwischenprompts, Audit), ScmEventQueueView, SettingsView (SCM-/Orchestrierungs-/Prompt-Bereiche), DashboardView-Orchestrierungsanteile, TaskDetailView/ActiveTasksListControl, ggf. MainWindow-Navigation. Verbindliche Randbedingungen:

- Nur existierende oder im Plan vorgesehene Features/Daten (per-Projekt-Schalter, Fehlersichtbarkeit, Zuordnungs-/NotApplicable-Sichtbarkeit, Prompt-Vertrag-Konfiguration) — keine erfundenen Extras.
- Designsystem-Konsistenz über alle Screens (Stitch-`designSystem`-Parameter).
- Deutsche UI-Texte.
- Prüfung der Dark-/Light-Theme-Variante (App besitzt `Themes/DarkTheme.xaml` und `LightTheme.xaml`).

### FA-10-2: Aufbereiteter Session-Verlauf (kritischster Screen)

**Vorgabe (aus Nutzerkritik abgeleitet):** Der Session-Verlauf muss Verlaufsbeiträge aufbereitet darstellen statt als rohe Textzeilen: vollständiger, umbrechender Text (niemals mitten im Wort abgeschnitten), visuelle Hierarchie und Unterscheidung der Eintragsarten (Agent/Überlegung/Werkzeug/Plan/Anwender/Ereignisbatch/Fehler/System), sparsame Zeitdarstellung (z. B. Gruppierung statt identischer Zeitstempel-Wiederholung), klare Typografie. Die darzustellenden Daten sind die vorhandenen `ProjectOrchestrationTranscriptEntry`-Einträge (EntryType, Text, TimestampUtc, BatchId) — **kein** Datenmodell-Umbau gefordert, aber zulässig, wenn die Aufbereitung es erfordert (Annahme).

### FA-10-3: Gate — Nutzerabnahme vor Umsetzung

**Vorgabe (Projektplan):** Vor jeder Umsetzung werden die Stitch-Entwürfe dem Nutzer vorgelegt und von ihm abgenommen. Ohne Abnahme beginnt die Umsetzungsphase nicht. Design-Richtungs-Entscheidungen werden mit konkreten Varianten eskaliert statt still entschieden.

### FA-10-4: Umsetzung in WPF (nach Gate)

**Vorgabe (Projektplan):** Überführung des abgenommenen Entwurfs in die WPF-Oberflächen; Stitch-HTML ist statische Referenz, kein Template — Abbildung auf WPF/XAML und Projekt-Token (Themes, Styles, Farben). Projektregeln: UI-Texte in resx-Ressourcen (de/en), keine hartkodierten Strings, vorhandene Themes/Styles nutzen, Guard-Tests beachten, FlaUI-E2E-Tests angepasst und grün, voller regulärer Testlauf grün. Kein Feature-Umbau — die Funktionen bleiben fachlich dieselben.

## 4. Scope

**Enthalten (Vorgabe):** Orchestrierungs-Oberflächen der WPF-App: ProjectDetailView-Orchestrierungsbereich (Schalter, Sessionstatus, Session-Verlauf, Zwischenprompt + FIFO-Verlauf, projektbezogener Prompt, Pause, Audit), ScmEventQueueView, SCM-/Orchestrierungs-/Prompt-Bereiche der SettingsView, orchestrierungsbezogene Anteile von DashboardView/TaskDetailView, ggf. Navigation.

**Nicht enthalten (Vorgabe/Nicht-Ziel):** Genereller UI/UX-Umbau der übrigen Anwendung; inhaltliche Funktionsänderungen an der Orchestrierung; neue Features.

## 5. Akzeptanzkriterien (aus Projektplan Schritt 10 übernommen)

1. Stitch-Entwürfe existieren, sind designsystem-konsistent, deutschsprachig und enthalten nachweislich nur existierende/geplante Features — keine erfundenen Extras. `[lokal verifizierbar]` + `[externe Verifikation — Nutzerabnahme]`
2. Gate eingehalten: Nutzer hat Entwürfe vor Umsetzungsbeginn gesehen und abgenommen; Anmerkungen eingearbeitet. `[externe Verifikation — Nutzerabnahme]`
3. Abgenommene Entwürfe in WPF umgesetzt: konsistente, verständliche Anordnung; Funktionen fachlich unverändert. `[lokal verifizierbar]` + `[externe Verifikation — Sichtprüfung Nutzer]`
4. Projektregeln eingehalten: resx (de/en), keine hartkodierten Strings, Themes/Styles genutzt, Guard-Tests grün. `[lokal verifizierbar]`
5. FlaUI-E2E-Tests an neue Oberflächenstruktur angepasst und grün; voller regulärer Testlauf grün. `[lokal verifizierbar]`
6. Dark- und Light-Theme-Darstellung geprüft. `[lokal verifizierbar]`

**Ergänzend aus der Nutzerkritik (Vorgabe):**

7. Der Session-Verlauf zeigt jeden Eintrag vollständig und umbrechend — kein horizontaler/mitten-im-Wort-Textabschnitt; Eintragsarten sind visuell unterscheidbar; Zeitstempel gliedern statt zu wiederholen. `[lokal verifizierbar]` + Sichtprüfung.

## 6. Verbindliche Randbedingungen

- Anzeigedaten sind die bestehenden Transcript-/Audit-/Prompt-Entitäten; interne Kennungen (GUIDs, Batch-Ids) bleiben Endanwendern nicht als primäre Information zugemutet (bestehende Konvention: gekürzt/abgesetzt).
- Der Entwurf ist vom Ist-Layout unabhängig zu denken (Nutzerwunsch: modernes Redesign, kein Reskin des Ist-Zustands).
- Das Repo-Skill `razor-viewmodel` betrifft Blazor/Razor (FinanceManager-Konvention) — für diese WPF-Anwendung gilt analog das etablierte WPF-MVVM-Muster (ViewModels in `src/Softwareschmiede.App/ViewModels`), das verbindlich beizubehalten ist (Annahme, aus Repo-Struktur abgeleitet).
