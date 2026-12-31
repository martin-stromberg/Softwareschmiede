# Entwurf Schicht (b): Orchestrierungs-Session-Start — zuerst simuliert, dann echt

> **Status: In Implementierung** · 2026-12-31 · Voraussetzung erfüllt: Schicht-(a)-Gatter bestanden (abnahme-gatter-schicht-a.md)
> Nutzerentscheidungen vom selben Tag eingearbeitet: Gatter-Kalibrierung (72h/48h-Staffelung), ACU-Flatrate (keine Kostenbegrenzung), Auflage Fehlerklassen-Provokation.

## 1. Anforderungskonkretisierung

Die kopflose Anwendung wird um den zweiten fachlichen Betriebszweck erweitert: den **nachweisbar zuverlässigen Start und Lebenszyklus projektbezogener Orchestrierungs-Sessions** (AK-20). Nachweisgegenstand ist ausdrücklich die **Idle-Haltung**: gestartete Sessions haben in dieser Schicht noch keine fachliche Aufgabe — bewiesen werden Start-Zuverlässigkeit, Liveness-Erkennung und sauberer Lebenszyklus (starten, gesund bleiben, kontrolliert beenden, wiederaufsetzen). Keine Verarbeitungslogik, keine Filterung — beides spätere Schichten.

### 1.1 Bausteine

**B1 — Session-Absicht durable.** Jede Session beginnt als durable Absicht in der eigenen SQLite (`session_intents`): Zweckbeschreibung (Vertragsbestandteil seit V9 — auch wenn Mehr-Session-Orchestrierung erst Schicht d thematisch wird, wird die Zweckdimension von Anfang an geführt), Projektbezug, Backend-Art (`simuliert`/`echt`), Zustandsmaschine `beabsichtigt → startend → lebend → beendend → beendet | fehlgeschlagen`. Jede durable Absicht hat am Ende einen nachweisbaren korrespondierenden Ausgang — keine verwaiste Absicht (Gatter-Kriterium 3).

**B2 — Baustein-Übernahme als Quelltext in den eigenen Kontext** (Muster aus Schicht a, Portabilitätsgebot V1): `IsolatedAcpProcessFactory` (Umgebungs-Whitelist, Vertraulichkeitsisolierung), `DevinOrchestrationLayoutFactory` (Session-Layout mit isolierten Home-/Config-Verzeichnissen), `DevinNativeExecutableResolver` (fail-closed, #604-Erkenntnisse: npm-/cmd-Shims abgelehnt, flüchtige Isolationskopien verworfen). **Entkopplung vom CredentialStore**: Die persistierte Plugin-Einstellung der WPF-Welt wird durch die eigene Orchestrator-Konfiguration ersetzt — der Resolver erhält eine schmale Schlüsselwert-Abfrage statt des WPF-CredentialStore. Keine Projektreferenz auf die WPF-Welt.

**B3 — Isolationsprüfung vor jedem Start.** Vor jedem Session-Start prüft die Anwendung die #604-Isolationsschrift: aufgelöste Executable ist keine Shim, liegt nicht in einem flüchtigen Session-Kontext, Fingerprint (Hash/Länge/MTime) wird beim ersten Start vermerkt und bei späteren Starts verglichen — ein gewechselter Binary-Stand ist ein belegtes Ereignis, kein stiller. Verletzung → kein Start, `fachlich`-klassifizierter Dauerzustand statt Versuchsschleife.

**B4 — Startfehler-Budgetierung.** Pro Zweck: Zähler durabler Startfehlschläge mit exponentiellem Backoff und Obergrenze; bei Erschöpfung sichtbarer dauerhafter Fehlerzustand (`start-budget-erschoepft`) mit handlungsleitender Meldung — niemals Neustart-Endlosschleife (#604-Negativbeleg). Erfolgreicher Start setzt das Budget zurück. Wiederanlauf nach Prozess/Wirt-Neustart: durable Absichten im Zustand `startend`/`lebend` werden als Waisen erkannt (Prozess weg) und gemäß Budgetlage wiederangesetzt — Wiederanlauf ist Normalfall, kein Ausnahmepfad.

**B5 — ACP-Session-Host.** Prozess-Start über die übernommenen Bausteine, NDJSON-Handshake (`initialize`), Prompt-Roundtrip-Mindestverhalten. **Turn-Liveness (#603) von Tag eins**: jeder ausgehende Request und jede eingehende Nachricht aktualisiert einen `zuletzt-aktiv`-Zeitstempel je Session; Überschreiten der Stall-Frist ohne Aktivität ist ein eigenes, klassifiziertes Ereignis (`stall-erkannt`) — nicht stille Untätigkeit. Komponenten-Herzschlag allein gilt nicht als Liveness-Beweis.

**B6 — Simulierter Devin, erweitert.** Der bestehende `AcpTestServer` (Szenarien: exit, stderr-exit, handshake-error, no-permission, permission, happy, auth-required) wird um die für diese Schicht fehlenden Szenarien erweitert: `stall` (Handshake ok, dann keine Antwort mehr — Turn-Stall), `stall-nach-turn` (ein Turn ok, dann Stall), `langsam` (verzögerte Antworten unterhalb/oberhalb der Frist — Grenzverhalten der Erkennungsheuristik). Der Testserver bleibt im Testprojekt-Kontext; der Orchestrator referenziert ihn nicht produktiv, sondern startet ihn als konfigurierte „Executable" für die Simulationsausbaustufe.

**B7 — Zweite Stall-Provokation: Fault-Injection im eigenen Layer.** Die Anwendung kann ihren eigenen ACP-Stream absichtlich abwürgen/verzögern (konfigurierbarer Schalter am Session-Host, Betriebstagebuch-belegt). Begründung laut Plan: Der Simulator kontrolliert die Gegenseite; die Fault-Injection prüft die Erkennungsheuristik unter realistischen Stream-Bedingungen — beide Wege sind komplementär und beide Gatter-Pflicht.

**B8 — Synthetischer Startgenerator (benannte Lastquelle N4).** Da die Filterebene erst in Schicht (c) entsteht, treibt ein expliziter Generator die Dauerlast: periodische Session-Starts und kontrollierte Beendigungen in definierter Kadenz (alle 2 h ein Lebenszyklus), ergänzt um die durable eingehenden realen Ereignisse aus Schicht (a) als roher, ungefilterter Startauslöser (ohne fachliche Aufgabe — sie beweisen nur, dass der Startpfad real getrieben wird). Starts, Fehlstarts und Lebenszyklen werden im Register gezählt; ein leerer 72-h-Prozess gilt nicht als nachgewiesen.

**B9 — Umschaltung simuliert→echt.** Zweite Ausbaustufe: dieselbe Zustandsmaschine, derselbe Host, gleiche Prüfpunkte — aber native `devin.exe` mit echtem Token. Die Umschaltung ist ein dokumentierter zweiter Nachweis, keine Neubauweise. Echte Sessions bekommen eine minimale Idle-Aufgabe (auf einen festen Ping-Prompt mit fester Antwort reagieren), damit Liveness/Turn-Verhalten am echten Agenten beobachtbar ist — bewusst kleinste sinnvolle Last, ACU-keine-Begrenzung laut Nutzerentscheidung.

**B10 — Auflage aus dem a-Gatter: Fehlerklassen-Provokation.** In dieser Schicht werden die Klassen `authentifizierung` und `server` gezielt provoziert: (a) Token-Verfälschung in einer kontrollierten Session-Konfiguration → `authentifizierung`-Klassifizierung mit handlungsleitender Meldung, (b) Pull-Endpunkt während eines kontrollierten Server-Wartungsfensters bzw. 5xx-Injektion → `server`-Klassifizierung. Beide Provokationen werden im Gatterregister belegt.

### 1.2 Explizit nicht Teil dieser Schicht

Ereignis-Filterung/Batching (Schicht c), fachliche Aufgaben für Sessions (Schicht e/f), MCP-Kommunikationsschnittstelle (Schicht d), Mehr-Session-Orchestrierung (Schicht d/g). Sessions tun in dieser Schicht fachlich **nichts** — und genau das ist der vereinbarte Nachweisgegenstand.

## 2. Datenmodell und Portabilität (verbindlicher Migrationsvermerk nach L6)

| Entität | Integrationsrelevant (Schicht i) | Entbehrlich | Übersetzung in die EF-Welt |
|---|---|---|---|
| session_intents | Zweck, Projektbezug, Backend-Art, Zustand, Zeitpunkte, Ausgänge | flüchtige Stream-Zwischenstände | direkt mappbar als Orchestrierungs-Session-Tabelle |
| session_liveness | Aktivitätszeitpunkte, Stall-Ereignisse, Heilungen (Betriebsnachweise!) | — | ins Metrik-/Tagebuchkonzept der Zielwelt |
| start_budgets | Fehlschläge je Zweck, Backoff-Stände | — | Schlüsselwert, trivial |
| executable_fingerprints | Hash/Version des gestarteten Agents je Stand | — | kleine Tabelle oder Schlüsselwert |
| Betriebstagebuch (Session-Ereignisse) | gesamte Historie | — | Append-only bleibt lesbar |

## 3. Gate-Vereinbarung

**Dauer (kalibriert, Nutzerentscheidung 2026-12-31):** 72 h simuliert (neue Datenfluss-Hauptkette!) **+ 48 h** echte-Devin-Ausbaustufe. Tatsächliche Betriebszeit, pausierende Uhr / ≥ 95 %-Verfügbarkeit nach V8/N1.

**Last (verbindlich):** Synthetischer Startgenerator — ein vollständiger Lebenszyklus (Start → Idle-Haltung → kontrollierte Beendigung) alle 2 h = 36 Lebenszyklen je 72 h; zusätzlich reale Schicht-(a)-Ereignisse als rohe Startauslöser. Register zählt Starts/Fehlstarts/Lebenszyklen.

**Gatter-Kriterien:**
1. Session-Start-Dauerbetrieb: Starts/Fehlstarts gezählt, Fehlstartgründe klassifiziert sichtbar; keine verwaiste durable Absicht (Vollständigkeitsabgleich auf Startebene — jede Absicht hat korrespondierenden Ausgang)
2. Liveness: jeder provozierte Stall wird innerhalb der Erkennungsfrist erkannt (`stall-erkannt` im Tagebuch) und die definierte Behandlung (Neustart gemäß Budget) belegt; Fristen: Erkennung ≤ 10 min, Neustart-Beginn ≤ 15 min nach Erkennung
3. **Provozierte Ausfälle:** (i) Turn-Stall des simulierten Devin, (ii) Stall per Fault-Injection im eigenen Layer — beide mit definierter Behandlung; (iii) provozierter Isolationsbruch mit sichtbarem Endzustand statt Schleife; (iv) Prozessabbruch der Session mit Wiederbelebung; (v) **authentifizierung/server-Provokation gemäß Auflage** (B10)
4. Kanarien der Schicht (a) laufen unverändert weiter — Regression der Eingangskette ist ein Gatter-Fehler (Stabilitätsbilanz)
5. Umschaltung echt: mind. 3 echte Session-Lebenszyklen mit beobachteter Liveness in der 48-h-Ausbaustufe

**Kalibrierung:** Erneute Messung (Betreuungsaufwand, Befundlage) am Ende; die 48h-Festlegung der echten Ausbaustufe ist vorläufig und nutzerkalibrierbar.

## 4. Schnittstellen zu bestehenden Schichten

- Nutzt Schicht (a): durable eingehende Ereignisse als rohe Startauslöser, Betriebstagebuch/Alarmweg/Status-HTTP unverändert
- Der Wächter (Prozess-Existenz) bleibt unverändert zuständig für den Orchestrator-Prozess selbst; Session-Prozesse sind **nicht** seine Domäne — sie gehören der Zustandsmaschine B1/B4
- Kanarien/Lastgenerator des a-Gatters enden nicht — Schicht-(a)-Betrieb ist Dauerbetrieb

## Präzisierung der Session-Konzeption (Nutzer, 2026-12-31 — verbindlich für alle folgenden Schichten)

Pro Repository existiert genau **eine** Orchestrierungssession. Die durable gespeicherte
letzte Session-Kennung wird bei Bedarf per `session/load` geladen; ist sie nicht mehr
verfügbar, wird transparent eine neue Session gestartet und deren Kennung ersetzend
gespeichert. Es gibt **keine Session-Auswahl und keine Benennung** — die Adresse der
Session ist das Repository selbst. Die in der Schicht-(b)-Implementierung verwendeten
Zweck-Kennungen (`generator-zyklus-N`) sind **Simulator-Lastmarken** der Gatter-Probe,
kein Konzept der Zielarchitektur: In der Produktivkonzeption hängt die Session am Repo,
nicht an einem benannten Zweck.
