# Entwurf Schicht (a) — Zuverlässiger Ereignis-Abruf über Zeit

Status: **Gate-Vereinbarung zur Bestätigung vorgelegt** · 2026-12-28 · Voraussetzung: Schritt 0 abgeschlossen (bewiesen)

## 1. Anforderungskonkretisierung

Die kopflose Orchestrator-Anwendung (Gerüst aus Schritt 0c) wird um den ersten fachlichen Betriebszweck erweitert: den **vollständigen, nachweisbar lückenlosen Abruf des V2-Work-Order-Stroms** über reale Kalenderzeit. Keine Orchestrierung, keine Verarbeitungslogik — ausschließlich Eingangskette. AK-16/AK-17.

### 1.1 Bausteine

**A1 — Pull-Hintergrunddienst.** Kontinuierlicher Abruf von `/api/scm/work-orders/v1/pending` mit `consumerKind=SmartOrchestrationV2` auf Basis des Pull-Clients (`ScmWorkOrderPullClient`, wird aus `Softwareschmiede.Application` in den Orchestrator übernommen — als Quelltext-Übernahme in den eigenen Kontext, nicht als Projektreferenz auf die WPF-Welt; der Client hat keine WPF-Abhängigkeiten). Kadenz im Normalfall ~30 s, adaptiv: sofortiger Nachzug bei voller Seite, exponentieller Backoff bei Fehlern.

**A2 — Fehlerklassifizierung von Tag eins.** Jeder Fehlschlag wird klassifiziert verbucht: `netzwerk` (DNS/TCP/TLS/Timeout), `authentifizierung` (401/403 — handlungsleitend: „Token prüfen/widerrufen?"), `server` (5xx), `fachlich` (400 — z. B. Consumer-Deklaration), `unbekannt`. Die Klasse entscheidet über Backoff-Verhalten und Meldungstext. Kein generisches „Fehler beim Abruf".

**A3 — Claim-Quittieren-Disziplin (Kopie des Endzustands).** Abgerufene Orders werden geclaimt, durable in den eigenen Speicher übernommen und erst danach als completed quittiert — in genau dieser Reihenfolge. Ein Absturz zwischen Claim und Completion ist ein beherrschtes Szenario: Die Order läuft aus dem Lease und wird erneut geliefert; die eigene Dedupe erkennt sie.

**A4 — Durable Annahme, eigener Speicher.** SQLite-Datenbank unter `%LOCALAPPDATA%\Softwareschmiede.Orchestrator\data\` (nicht die EF-Datenbank der WPF-App — Vorgehensentscheidung laut Plan, dem Nutzer zur Bestätigung bereits bekannt). Inhalte: (a) Order-Rohdatensatz (OrderId, EventKey, ServerSequence, EventStreamKey, EventJson komplett, Eingangszeitpunkt, Quell-Metadaten), (b) **Dedupe-Index** über den fachlichen Schlüssel, (c) **Sequenzwache**: je EventStreamKey die zuletzt gesehene ServerSequence — eine Lücke (erwartete+1 nicht geliefert) ist ein eigenes, sofort meldendes Ereignis, kein stiller Zustand.

**A5 — Totalebenen-Überwachung.** Zwei „zuletzt gesund"-Zeitstempel mit handlungsleitenden Schwellen im Betriebstagebuch und über die Status-HTTP-Schnittstelle abrufbar: `letzter erfolgreicher Pull` und `letztes eingegangenes Ereignis`. Ersterer: Alarm nach wenigen Minuten. Letzterer: keine stille Alarmierung — stundenlange Leere ist im produktiven Strom normal und wird erst durch die Kanarien beweiskräftig (A6).

**A6 — Kanarien-End-to-end-Sonden (verbindlich).** Die Anwendung kommentiert stündlich über die GitHub-API ein dediziertes, dauerhaft offenes Kanarien-Issue in `martin-stromberg/Sample-Calculator` (wird bei Implementierung angelegt; Muster `[kanarien-sonde] lauf=<n> utc=<timestamp>`), misst die Durchlaufzeit vom Absenden bis zum Eintreffen der eigenen Sonde im Pull und verbucht sie im Betriebstagebuch. Sonden werden an ihrem Muster erkannt, niemals orchestriert und aus fachlichen Zählungen herausgefiltert. Toleranz: keine Sondenrückkehr innerhalb von 3 Stunden oder Durchlaufzeit > 10 Minuten → konkrete, handlungsleitende Meldung am blackout-erzeugenden Glied („serverseitige Ingestion oder Zustellung unterbrochen — Pull-Endpunkt antwortet noch").

**A7 — Startfehler-Budgetierung und Wiederanlauf.** Backoff mit Obergrenze statt Neustart-Schleife (#604-Lektion); Wiederanlauf nach Wirt-Neustart ist der Normalfall, kein Ausnahmepfad: Die Anwendung nimmt ihre Sequenzwachen und Kanarien-Messungen aus dem durable Speicher exakt dort wieder auf, wo sie unterbrochen wurde, und verbucht die Unterbrechung als solche.

**A8 — Wiederholbarer Vollständigkeitsabgleich.** Täglich (Annahme) automatischer Abgleich nach der Schritt-0c-Spezifikation (`specs/wahrheitsabgleich.md`): Export-Endpunkt der Produktion gegen den eigenen durable Speicher — mit der in der 0b-Abnahme gewonnenen Erkenntnis, dass der **Auftragsursprung** (Webhook vs. Reconciliation) als Dimension geführt werden muss.

## 2. Datenmodell und Portabilität (verbindlicher Migrationsvermerk nach L6)

| Entität | Integrationsrelevant (Schicht i) | Entbehrlich | Übersetzung in die EF-Welt |
|---|---|---|---|
| Order-Rohdatensatz | OrderId, EventKey, EventJson, Zeitpunkte, Verarbeitungsstatus | lokale Lease-/Retry-Zwischenstände | direkt mappbar auf die EF-ScmWorkOrder-Welt bzw. künftige Ingestion-Tabellen |
| Sequenzwache | StreamKeys + letzte Sequenzen | — | einfache Schlüssel-Wert-Tabelle, trivial migrierbar |
| Kanarien-Messungen | Durchlaufzeiten, Ausfälle (Betriebsnachweise!) | — | ins Betriebstagebuch-/Metrik-Konzept der Zielwelt |
| Betriebstagebuch | gesamte Ereignishistorie (Nachweisartefakt) | — | Append-only JSONL bleibt lesbar; Migration = Import |

Ein Datenmodell ohne diesen Vermerk gilt laut Plan als nicht fertig — dieser Abschnitt ist deshalb Reviewkriterium.

## 3. Gate-Vereinbarung (zur Bestätigung)

**Dauer:** 72 Stunden Dauerbetrieb auf dem produktiven Strom, gestartet nach erfolgreicher Inbetriebnahme.

**Lastquellen (verbindlich, N4):** (a) produktiver Ereignisstrom, (b) gesteuerte Selbstläufe des Agenten im Sample-Calculator — konkret: mindestens **30 Ereignisse** über das Gatter-Fenster, verteilt auf mindestens drei Arten (Issue-Anlage, Kommentar, Zuweisung/Schließung), Kadenz mehrmals täglich; zusätzlich 72 stündliche Kanarien-Sonden automatisch.

**Gatter-Kriterien:**
1. Null verlorene Ereignisse — bewiesen durch den automatischen Vollständigkeitsabgleich (A8), nicht durch Stichprobe
2. Null Sequenzlücken unentdeckt — jede aufgetretene Lücke hat eine Meldung und eine Erklärung
3. Kanarien-Durchlaufzeiten dokumentiert; null unentdeckte Sondenausfälle (Ausfälle mit korrekter Alarmierung sind kein Gatter-Fehler, sondern nachgewiesene Funktion)
4. **Provozierte Ausfälle mit beobachteter Rückkehr (AK-19):** (i) Prozess-Kill mitten im Betrieb → Neustart nimmt Sequenz lückenlos wieder auf; (ii) Netzwerk-Unterbrechung des Servers (ggf. hosts-Eintrag) über ≥ 15 Minuten → klassifizierte Fehler, kein Crash, sauberer Wiederanlauf; (iii) Wirt-Neustart, falls er im Fenster natürlich fällt — sonst provoziert
5. Mindestens ein echter Störfall jeder Klasse im Tagebuch klassifiziert sichtbar (soweit provozierbar)

**Explizit nicht Teil des Gatters:** Verarbeitungsqualität, Orchestrierung, UI — alles spätere Schichten. Die Anwendung darf während des gesamten Gatters „nichts tun" außer vollständig und nachweisbar empfangen.

**Kalibrierung (verbindlich):** Nach diesem ersten Gatter wird gemessen (Dauer inkl. Unterbrechungen, Betreuungsaufwand, Befundlage) und der Nutzer entscheidet über die 72/48-h-Staffelung der Folgegatter.

## 4. Offene Punkte zur Bestätigung

1. Kanarien-Kadenz 1 h und Toleranz 3 h — so übernehmen? (Plan-Annahmen, hier konkretisiert)
2. Vollständigkeitsabgleich täglich — ausreichend, oder häufiger im Gatter?
3. Kanarien-Issue im Sample-Calculator als dauerhaft offenes Infrastruktur-Issue — einverstanden? (sichtbar öffentlich, als Sonde gekennzeichnet)
