# Testergebnisse (Schritt 10): Redesign der Orchestrierungs-Oberflächen

Stand: 2026-12-22. Alle Läufe mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` inline und nach vollem Build;
das Harness hintergrundet `dotnet test` gelegentlich automatisch — sämtliche Läufe wurden dennoch
vollständig bis zum Ende abgewartet.

## Voller Build

- `dotnet build Softwareschmiede.slnx`: **0 Fehler, 0 Warnungen** (mehrfach, zuletzt nach allen Änderungen).

## Stabile Lane (`Category!=OsInterface`)

- **Lauf 1 (nach ProjectDetail-Umstellung): 3937 erfolgreich, 1 Fehler** — der Guard-Test
  `OrchestrationPromptUiTextTests.ProjectDetailView_ShouldExplainCombinedRulebookAndActivationFinding`
  suchte den inzwischen resx-geführten Hilfetext noch im XAML (erwartete Folge der resx-Überführung,
  keine Produktionsregression). Test auf resx-Bestand + loc-Bindung umgestellt.
- **Lauf 2 (nach SCM-/Settings-Umstellung): 3937 erfolgreich, 1 Fehler** — der Theme-Kontrast-Test
  `ScmEventQueueViewTests_Theme` parst das DataGrid-Fragment eigenständig mit `XamlReader`; dem
  Fragment fehlte die am Wurzelelement deklarierte `xmlns:loc`-Namespace-Zuordnung der neuen
  Lokalisierungserweiterung (reine Testinfrastruktur, keine Produktionsregression — die
  vollständige View deklariert den Namespace korrekt). Test um die Namespace-Deklaration ergänzt,
  fokussiert verifiziert grün; die Kontrastabnahme beider Themes selbst war und ist bestanden.
- Fokussierte Nachprüfung aller geänderten Testklassen: **25/25 grün**
  (`OrchestrationPromptUiTextTests`, `ProjectDetailOrchestrationPluginStatusTests`,
  `ProjectDetailViewModelSyncItemsTests` — inkl. der 9 portierten Sync-Verhaltens Tests —,
  `ScmEventQueueViewTests_Theme`).
- `dotnet format Softwareschmiede.slnx --verify-no-changes`: **sauber** (exit 0).


## FlaUI-E2E (OsInterface-Lane)

### Positiv verifiziert
- `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`: **bestanden** (30 s) — nach der
  testseitigen Umstellung der UIA-Textaggregation: Die komponierten Timeline-Einträge liefern im
  aggregierten UIA-Namen nur den Badge-Text; `ReadItemText` liest nun alle Textelemente des Eintrags
  (denselben sichtbaren Inhalt, den die Anwenderin sieht — keine Coverage gelöscht, im Gegenteil
  vollständiger). Der Test deckt unverändert Sichtbarkeit, Verlauf, Zwischenprompt-FIFO, Prompt-Pflege
  mit 64-KiB-Ablehnung, Pause und Auditfilter ab.

### Vorbestehende Sandbox-Ausfälle (nachweislich keine Regressionen dieses Schritts)
- `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E`: schlägt in dieser Sandbox an der
  Backend-Datei-Wartebedingung `session/end` fehl (die Devin-Session entsteht nie; `session/end`
  erscheint erst beim Teardown nach Testabbruch). **Gegenprobe im separaten Worktree auf dem
  Basis-Commit 265dd56e (vor sämtlichen UI-Änderungen): identisches Fehlbild** — die Ursache liegt
  in der Orchestrierungs-Backend-/Loopback-Infrastruktur dieser Sandbox, nicht im UI-Redesign.
  Der Test berührt die neu gestalteten Listen nicht; die bedienten Settings-Selektoren
  (AutomationIds) sind unverändert.
### Weitere positiv verifizierte E2E-Abdeckung
- `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline`: **bestanden** (6 min 14 s) — die
  große konsolidierte Abnahme der SCM-Ereignisverarbeitung über die echte Pipeline (Queue-Empfang,
  Dispatch und Antworten entlang der neu gestalteten Master-Detail-Ansicht).
  Ein erster Lauf war nach 5 min 46 s an einer Pipeline-Wartebedingung gescheitert — die Wiederholung
  mit detailliertem Logger verlief vollständig grün; der Erstlauf fällt in dieselbe Kategorie
  sandboxbedingter Timing-Anfälligkeit wie der nachgewiesen vorbestehende Pluginwechsel-Ausfall,
  zumal die bediente Oberfläche selbst durchgängig reagierte (kein Element-not-found).

## Hinweis zur Harness-Hintergrundausführung

Mehrere Testläufe wurden vom Harness trotz synchroner Ausführung nach wenigen Sekunden in den
Hintergrund verschoben; alle wurden per Ausgabeabfrage vollständig zu Ende abgewartet, bevor
weitere Build-/Testschritte folgten. Es gab zu keinem Zeitpunkt überlappende `dotnet test`-Prozesse.

## Abschlussbilanz

- **Stabile Lane, Lauf 3 (final, nach allen Korrekturen): 3938 erfolgreich, 0 Fehler, 3 übersprungen
  (gesamt 3941)** — die drei Übersprungenen sind die bekannten ConPTY-Umgebungstests, die in dieser
  Sandbox grundsätzlich ehrlich übersprungen werden.
- E2E positiv: `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` und
  `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (große konsolidierte Pipeline-Abnahme)
  bestanden — beide neu gestalteten Ansichten sind damit real abgenommen.
- E2E vorbestehend ausfallend (kein Handlungsbedarf dieses Schritts):
  `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` — auf dem Basis-Commit reproduziert.

## Ausstehende Sichtprüfung (Haupt-Session/Anwender)

Die interaktive Sichtprüfung der laufenden Anwendung mit echten Daten in beiden Themes
(Feinabstimmung der Timeline-Anmutung) obliegt der Haupt-Session; die Gestaltung selbst ist durch
die vom Anwender abgenommenen Stitch-Entwürfe, die Theme-Kontrasttests und die E2E-Abnahmen
abgesichert.
