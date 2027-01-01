# Abnahme — Entwicklungsschritt 1: Per-Projekt-Schalter für die smarte Orchestrierung

**Abnahmerunde:** 2 (unabhängige Reviewer-Abnahme nach Nachbesserung)
**Prüfgegenstand:** Branch `projekt-ereignisverarbeitung-schritt-1-projekt-schalter`, Commits `a56c1e8b` + `556022cf`
**Prüfart:** Statische Code-Prüfung aller Zustell-, Hoststart- und Wiederherstellungspfade, Test-Plausibilitätsprüfung, Konsistenzprüfung der Dokumentation. Keine eigene Testausführung (Testnachweis liegt vor, siehe unten).

## Gesamturteil

**Abgenommen** — mit dokumentierten Restrisiken, die ausdrücklich keine Abnahmeblocker sind (siehe Abschnitt „Skeptische Gegenanalyse"). Alle in Runde 1 beanstandeten Mängel sind geschlossen; die drei Akzeptanzkriterien sind erfüllt.

---

## 1. Verdikte zu den Mängeln aus Runde 1

### M1 — `PrepareNextDeliveryAsync`/`CreateDeliveryBatchAsync` lieferten durable Bestände trotz Deaktivierung aus

**Geschlossen.** `ProjectOrchestrationSessionHost.cs:585` prüft in `PrepareNextDeliveryAsync` den Schalter über `projectService.IsSmartOrchestrationEnabledAsync` **frisch je Batch-Vorbereitung** aus der Datenbank und bricht die ereignisgetriebene Batch-Bildung bei deaktiviertem Projekt ab. Da die Batch-Bildung die einzige Ereignis-Zustellquelle ist, ist damit die Zustellung vorgehaltener Ereignisse vollständig unterbunden — auch wenn der Host aus anderen Gründen (Zwischenprompt, vor Deaktivierung gestarteter Turn) läuft.

### M2 — Hoststart bei deaktiviertem Projekt

**Geschlossen.** Zwei unabhängige Barrieren:

- `ProjectOrchestrationSessionManager.NotifyEventIngestedAsync` (Zeile 231) lehnt deaktivierte Projekte fail-closed ab (`state is null or { SmartOrchestrationEnabled: false }`) — kein `EnsureHost`, kein Wake.
- `ProjectOrchestrationSessionHost.DeliverPendingEventsAsync` (Zeile 469) ruft zu Beginn `ShouldSkipSessionStartForDisabledProjectAsync` (Zeile 514-527) auf, das den Schalter erneut frisch liest und den Session-Start verhindert, wenn nur Ereignisarbeit vorliegt. Die einzige Ausnahme sind vorgehaltene/unterbrochene **Benutzer-Zwischenprompts** — eine bewusste, dokumentierte und vom Anwender in der Nachforderung ausdrücklich verlangte Ausnahme (ausdrückliche Anwenderaktion).

### M3 — `RestoreSessionsAsync`/`RunPendingWorkRescanAsync` stellten deaktivierte Projekte nach Neustart/Rescan wieder her

**Geschlossen.** `RestoreSessionsAsync` (`ProjectOrchestrationSessionManager.cs` um Zeile 998) filtert Projekte mit `SmartOrchestrationEnabled == false` aus der Wiederherstellung — mit zwei bewussten, einzeln begründeten Ausnahmen: (a) Projekte im `Completing`-Zustand (Abschluss-Teardown muss terminieren, sonst bliebe der Übergangszustand permanent klemmen) und (b) Projekte mit vorgehaltenen/unterbrochenen Benutzer-Zwischenprompts. `RunPendingWorkRescanAsync` (Zeile 806) trägt denselben Filter mit derselben Ausnahmelogik. `ResumeProjectIngestAsync` (Zeile 733) prüft den Schalter ebenfalls frisch pro Aufruf, sodass auch die Pluginwechsel-Merkliste keine deaktivierten Projekte wiederanstößt.

Die `Completing`-Ausnahme wurde im Review vertieft geprüft: Sie kann **keine** Ereignisverarbeitung auslösen, weil (a) im Abschlussmodus keine neuen Batches gebildet werden und (b) das frische Schalter-Gate in `PrepareNextDeliveryAsync` zusätzlich jede Ereigniszustellung verhindert. Sie startet allenfalls einen Host-Prozess zum kontrollierten Leer-Teardown — akzeptabel und dokumentiert.

### Nebenbefund Runde 1 — Audit-Korrelation der Ablehnung nicht am Ereignis

**Geschlossen (fachlich), mit Anzeige-Resthinweis.** `SmartOrchestrationIngestionService` (Zeilen 279-282) schreibt nun die Delivery-ID als `RequestId` und `{ eventKey, deliveryId }` in `RedactedParameters` des Ablehnungs-Audit-Eintrags. Die Korrelation ist damit datenbankseitig eindeutig. Resthinweis: Die Audit-Anzeige in der Projektdetailansicht blendet `RequestId`/`RedactedParameters` nicht ein und das Freitextfilter durchsucht sie nicht (bewusste Geheimnisvorsorge, `ProjectOrchestrationInsightService.cs` Zeilen 132-133) — die Korrelation ist also nur über Datenbank/Log, nicht über die UI nutzbar. Da der Ablehnungsgrund als solcher in der UI nachvollziehbar ausgewiesen ist (Zeitstempel, Repository, Werkzeug, Ergebnis, Fehlercode mit Handlungsanweisung), ist das kein Blocker, aber eine sinnvolle spätere Verbesserung (gekürzte EventKey-Anzeige).

### Nebenbefund Runde 1 — Reaktivierung stieß keine Fortsetzung an

**Geschlossen.** `NotifyProjectReactivatedAsync` (Zeile 297 ff.) wird vom UI-Toggle (`ProjectDetailViewModel.ToggleSmartOrchestrationEnabledAsync`) bei Aktivierung aufgerufen und prüft durable Arbeit über **alle drei relevanten Ereignisstände** (`Pending`, `Delivered`, `Processing`) plus Zwischenprompts plus persistierte Session, bevor es `ResumeProjectIngestAsync` anstößt. Damit werden auch Ereignisse korrekt fortgesetzt, die zum Deaktivierungszeitpunkt bereits zugestellt/in Verarbeitung waren. Ohne durable Arbeit wird nichts gestartet (getestet). Zusätzliche Sicherheitsnetze: der frische Schalter-Check in `ResumeProjectIngestAsync` verhindert Fehlweckungen bei erneuter Deaktivierung im Rennen.

### Nebenbefund Runde 1 — widersprüchliche Dokumentation („niemals verarbeitet" vs. Ingestion-only)

**Geschlossen.** `docs/help/projekte/orchestrierung-ui.md` beschreibt jetzt vollständig und konsistent: endgültige Ablehnung neuer Ereignisse an der Ingestion (Zeile 9, 37-38), vollständige Downstream-Wirkung inklusive aller betroffenen Komponenten (Zeile 39), prompt-only-Absicherung der Zwischenprompt-Ausnahme (Zeile 40), Aufbewahrung des Bestands und Fortsetzung bei Reaktivierung ohne Neustart (Zeilen 50-52). Eine gezielte Suche nach Altformulierungen („nur neu", „Ingestion-Filter" als Gesamtwirkung) findet den Ingestion-Filter nur noch als korrekt benannten Teilschritt; der `changes.log`-Eintrag „Nur neue Ereignisse betroffen" (Zeile 18) ist ein historischer Changelog-Eintrag, der durch den neueren Eintrag zur Downstream-Erweiterung überlagert wird — als Historiendokument akzeptabel.

---

## 2. Verdikte zu den Akzeptanzkriterien

### AK 1 — Deaktiviertes Projekt: keine Ereignis-Orchestrierung, keine Aufgabenstarts

**Erfüllt**, in der vom Anwender präzisierten Lesart: Die automatische (ereignisgetriebene) Verarbeitung ist vollständig abgeschaltet; Zwischenprompt-Arbeit als ausdrückliche Anwenderaktion bleibt möglich. Belegt durch alle Gates in Abschnitt 1 plus Ingestion-Ablehnung vor jeder durable Aufnahme. Neue Ereignisse erzeugen weder `ProjectOrchestrationEvent` noch Watermark noch Hostbenachrichtigung (`ProjectDisabled = true` unterdrückt die Benachrichtigung) — kein Endlos-Retry, da der Transport-Status abgeschlossen wird.

### AK 2 — Aktivierung als bewusster Opt-in, ohne Neustart wirksam

**Erfüllt.** Sicherer Default `false` für Bestands- (Migration) und Neuprojekte (CLR-Default, `ProjectService.CreateAsync` setzt das Flag nicht). UI-Toggle persistiert sofort, Status-/Bestätigungstexte benennen die Konsequenz (endgültiger Verlust neu eingehender Ereignisse vs. vorübergehende Pause). Alle Schalter-Lesepfade fragen frisch pro Ereignis/Batch/Wiederherstellung ab — kein Cache, kein Neustart nötig. E2E-Test belegt UI-Sichtbarkeit, Persistenz und sofortige Fortsetzung des durable Bestands nach Aktivierung (Zustellung des vor Deaktivierung vorgehaltenen `e2e-event-initial` erst nach dem Toggle).

### AK 3 — Verständliche, nachvollziehbare Ausweisung

**Erfüllt.** Ablehnungen erscheinen im Audit als „Ereignis bei deaktivierter Projekt-Orchestrierung" / „abgelehnt" mit Fehlercode `project-smart-orchestration-disabled: Smarte Orchestrierung in der Projektansicht aktivieren`. Die deutschen Anzeigenamen laufen über die zentrale `ProjectOrchestrationAuditDisplayNames`-Quelle. Das Pausieren vorgehaltener Ereignisse erzeugt korrekterweise keine Ablehnungs-Audits (Normalzustand, kein Ereignisverlust). Statustexte des Schalters erklären beide Richtungen verständlich.

---

## 3. Skeptische Gegenanalyse (Restrisiken, keine Blocker)

### R1 — Prompt-only ist nicht deterministisch durchsetzbar

Die eingeschränkte Initialprompt-Variante bei deaktiviertem Schalter entfernt die Ereignisbewertungs-Anweisung und Rekonstruktionshinweise; `list_project_events` verweigert fail-closed mit `ORCHESTRATION_DISABLED` (`OrchestrationMcpToolService.cs:164-166`). **Aber:** Globale und projektbezogene Zusatzprompts werden auch im prompt-only-Modus unverändert angehängt, und die mutierenden Werkzeuge (`start_*` etc.) bleiben voll verfügbar. Ein nicht-compliantes Modell könnte theoretisch eigeninitiativ Aufgaben starten (z. B. durch Enumeration bekannter Issue-Nummern) — ohne jedes Ereignisdatum. Das ist strukturell unvermeidbar: Zwischenprompt-Arbeit wie „starte Aufgabe zu Issue 5" erfordert genau diese Werkzeuge, und eine semantische Unterscheidung „vom Anwender beauftragt" vs. „eigeninitiativ" ist werkzeugseitig unmöglich. Die Datenzufuhr ist deterministisch abgeschnitten (kein Zugriff auf Ereignisinhalte); was verbleibt, ist Modellcompliance gegenüber einer expliziten, verstärkten Verhaltensanweisung. **Bewertung: akzeptables Restrisiko** — die Anweisungslage ist eindeutig, es existiert kein Datenkanal, und ein automatischer Auslöser fehlt. Mögliche spätere Härtung: turn-scoped Kontextflag (mutierende Werkzeuge nur innerhalb von Zwischenprompt-Turns), sollte im Orchestrierungs-Fahrplan vermerkt werden.

### R2 — Referenzauflösung liest NormalizedPayloads auch deaktivierter Projekte

`LoadRecentNormalizedPayloadsAsync` (`OrchestrationMcpToolService.cs:1187-1212`) liest die letzten 200 `NormalizedPayload`-Datensätze zur technischen Auflösung von Node-IDs/Referenznummern in den `start_*`-Werkzeugen. Das Ergebnis ist ausschließlich ein technischer Identifier (Zahl/Node-ID), der dem Agenten nicht mehr offenbart, als er ohnehin als Parameter übergeben hat; die Payload-Inhalte werden dem Modell nicht zugänglich. **Bewertung: kein Datenleck, keine eigeninitiierte Verarbeitung — akzeptabel.** Erwähnenswert nur der Vollständigkeit halber, weil es technisch eine Leseberührung durable Ereignisdaten im deaktivierten Zustand ist.

### R3 — Race-Fenster um den Deaktivierungszeitpunkt

Der Schalter wird an jeder relevanten Stelle frisch gelesen, aber keine Lesung ist atomar mit der darauffolgenden Aktion: Ein Batch, dessen Gate `true` gelesen hat, wird auch dann zugestellt, wenn die Deaktivierung eine Millisekunde später erfolgt; ein Hoststart kann im selben Fenster durchlaufen. **Bewertung: semantisch korrekt und unvermeidbar** — diese Fälle sind nicht von „die Deaktivierung wurde ignoriert" unterscheidbar zu „die Zustellung begann vor der Deaktivierung", und der Anwender hat ausdrücklich gefordert, dass begonnene Turns nicht hart abgebrochen werden. Ein linearisierbarer Grenzpunkt ist ohne globale Sperre nicht erreichbar und wäre auch nicht wünschenswert. Es gibt keinen Pfad, auf dem ein Ereignis **vollständig nach** wirksamer Deaktivierung neu in die Verarbeitung eintritt.

### R4 — Kontrollierter Abschluss (`Completing`) bei deaktiviertem Projekt

Wenn ein Projekt bereits deaktiviert ist und anschließend der globale Moduswechsel den `Completing`-Zustand setzt, kann `BeginControlledCompletionAsync` einen Host erzeugen, der keinerlei Arbeit ausführt und sich leer beendet (Zwischenprompts werden im Completing-Modus nicht zugestellt, Ereignisse sind doppelt gesperrt). Das ist ein kurzlebiger, nutzloser Host-Prozess — Verschwendung, aber keine Verarbeitung und keine Invariantenverletzung. Umgekehrt drainen zugestellte, aber unquittierte Ereignisse **nicht** mehr über die Neustart-Recovery, wenn das Projekt deaktiviert wurde — das ist die bewusste Pausen-Priorität des Projektschalters über der globalen Abschlusssemantik und konsistent zur Anwenderentscheidung. **Bewertung: akzeptabel, dokumentiert.**

### R5 — Reaktivierung startet Host bei persistierter Session ohne Arbeit

`NotifyProjectReactivatedAsync` behandelt eine persistierte Session allein bereits als Fortsetzungsgrund. Nach einem Neustart bei deaktiviertem Projekt (keine Wiederherstellung) und anschließender Reaktivierung entsteht so ein Host/Agententurn, auch wenn keinerlei durable Arbeit vorliegt. **Bewertung: geringfügige Ressourcenverschwendung im aktivierten Zustand** — der Opt-in ist erfolgt, die Session-Fortführung ist plausibel, kein Verstoß.

### R6 — Testabdeckungslücken (klein)

- Die neuen Audit-Korrelationsfelder (`RequestId` = Delivery-ID, `RedactedParameters` mit EventKey) haben **keine direkte Testassertion** — die Implementierung ist trivial, aber ungetestet.
- Der E2E-Test prüft die Deaktivierung in beide Richtungen, aber nicht die Endgültigkeit der Ingestion-Ablehnung eines **neu während der Deaktivierung** eintreffenden Ereignisses über die UI (durch Unit-Tests der Ingestion abgedeckt).
- `test-results.md` verweist in zwei Zeilen noch auf alte `docs/features/...`-Pfade und beschreibt den Implementierungsstand als „a56c1e8b + uncommittete Iterationen", obwohl inzwischen `556022cf` committet ist — Dokumentations-Kosmetik im Nachweisdokument, kein Produktmangel.

---

## 4. Test-Plausibilität

Der Nachweis in `schritt-1-nachweis/test-results.md` ist plausibel und deckt sich mit der Code-Struktur:

- Stabile Lane: 3816 Tests, 3813 bestanden, 0 fehlgeschlagen, 3 übersprungen (ConPTY-Umgebungsbedingt); ein nicht verwandter OsInterface-Flake mit zwei erfolgreichen Wiederholungen diagnostiziert.
- Alle 6 `ProjectOrchestrationSmartEnabledTests` grün — die Testfälle decken die kritischen Runde-1-Szenarien ab: kein Host bei Notify, **Neustart-Wiederherstellung mit persistierter Session + pending Events bleibt wirkungslos und Reaktivierung setzt fort** (genau der Runde-1-Hauptmangel), laufender Host mit Zwischenprompt-Zustellung im deaktivierten Zustand und Fortsetzung nach Reaktivierung, keine Aktivierung ohne durable Arbeit, Teardown-Terminierung im Completing-Zustand, prompt-only-Initialprompt bei Wiederherstellung unter Zwischenprompt-Ausnahme.
- MCP-Test `ListProjectEvents_DisabledProject_ExposesNoEventData_UntilReactivation` belegt fail-closed inklusive unbekanntem Projekt und sofortige Freigabe nach Reaktivierung.
- Prompt-Composer-Tests belegen die userPromptOnly-Inhalte; E2E belegt sicheren Default, Neustart-Wirkungslosigkeit bei deaktiviertem Schalter, UI-Toggle-Persistenz und Fortsetzung des Bestands nach Aktivierung durch den realen aufzeichnenden Agenten.

Die Tests assertieren an den richtigen Stellen (kein Aufzeichnungs-Prompt, Ereignisstatus bleibt `Pending`, Sessionstart-Inhalte) und wären bei einem Rückfall der Runde-1-Mängel rot — sie sind keine Scheintests.

---

## 5. Prüfhinweise für die Merge-Entscheidung

- Merge-fähig: Ja. Die Restrisiken R1-R6 sind bewusste Design-Abwägungen oder Kosmetik, keine Korrektheitsmängel.
- Empfohlene Nacharbeiten (außerhalb dieses Schritts, nicht abnahmerelevant): turn-scoped Härtung der mutierenden MCP-Werkzeuge (R1), gekürzte EventKey-/Delivery-ID-Anzeige im Audit-UI (Nebenbefund), Testassertionen für die Audit-Korrelationsfelder und Pfad-Korrektur in `test-results.md` (R6).
