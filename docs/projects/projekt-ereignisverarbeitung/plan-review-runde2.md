# Plan-Review Runde 2 (Advocatus Diaboli): Verifikation der Behandlung der Runde-1-Befunde

Geprüfter Plan: `project-plan.md` (Stand 2026-12-21, überarbeitet, 8 Schritte, Kette 1 → 2 → 3 → {4,5} → 6 → 7 → 8)
Vorgänger: `plan-review.md` (Befunde K1/K2, M1–M6, Nebenpunkte)
Review-Datum: 2026-12-21. Methode unverändert: Jede Behandlungsbehauptung wird am Plantext selbst geprüft — Akzeptanzkriterium vorhanden? Verifikationsangabe vorhanden? Substanz oder Ausweichmanöver?

---

## 1. Behandlungsverifikation je Befund

### K1 (Schalter zu spät) — **behandelt, mit einem benennbaren Restrisiko**

Der Schalter ist Schritt 1 ohne Abhängigkeiten; die falsche Tatsachenbehauptung ist in Vorgehensentscheidung 1 ausdrücklich korrigiert. Die externen Verifikationen mit Verarbeitungswirkung verweisen auf den Schalter: Schritt 3 AK6 („Dabei greift der Schalter aus Schritt 1: Es werden ausschließlich freigegebene Projekte verarbeitet"), Schritt 2 AK9 nennt ihn im Verifikationsvermerk. Die Ausgangslage (Smart-Modus derzeit deaktiviert, `scm.processing.mode = 0`) ist dokumentiert. Kein Ausweichmanöver: Schritt 1 hat drei Kriterien, alle mit `[lokal verifizierbar]`, inklusive der zentralen Schutzzusage AK3 (Schalter greift auch bei aktiviertem Smart-Modus).

**Restrisiko (klein, aber real):** Die Schutzwirkung hängt am Ausgangszustand für Bestandsprojekte — und der ist weiterhin offen („Vorschlag: deaktiviert als sicherer Default … — Entscheidung im Lifecycle", Schritt 1 AK2 verlangt nur „entschieden und dokumentiert"). Fällt die Entscheidung auf „aktiviert", sind in der Testinstallation alle Bestandsrepos (FinanceManager u. a.) ab dem ersten Pull verarbeitungsoffen, bis der Nutzer manuell deaktiviert — die K1-Schutzlogik wäre zur Hälfte kompromittiert, ohne dass ein Kriterium es verhindert. Angesichts des im selben Satz genannten Vorschlags und der Nutzerintention aus FA-7 ist das eher Formalismus als reale Gefahr — aber der Plan hätte den sicheren Default bei der Schutzfunktion, die ihn an Position 1 trägt, festlegen statt offenlassen sollen.

### K2 (kein Backfill-Horizont) — **behandelt; textliche Inkohärenz in einem Nebensatz**

AK2 von Schritt 2 ist ein prüfbares Kriterium, keine Absicht: „Kein Ereignis vor dem Start-Watermark wird nachgerüstet — insbesondere startet weder Fanout-Nachrüstung noch Reconciliation bei `RepositoryLinkedUtc`; ein Nachrüstungslauf über eine Historie mit vielen Altdaten erzeugt nachweislich keine Massenanlage" — mit Verifikation `[lokal verifizierbar]` (Server-Tests **mit historischem Datenbestand**). AK3 verankert die dokumentierte Entscheidung zu den verwaisten Erprobungsereignissen. Vorgehensentscheidung 2 macht den Cutoff zur Nutzerentscheidung. Das ist substanziell.

**Inkohärenz (klein):** Schritt 2, Ergebnisblock „Erstens" behauptet weiterhin: „Ereignisse werden für später registrierte Consumer-Arten nachgerüstet — **aber ausschließlich ab einem Start-Watermark** (Registrierungszeitpunkt des ersten Tokens dieser Consumer-Art …)". Das ist logisch leer: Ein Ereignis, das *vor* der Registrierung einging, liegt per Definition *vor* dem Watermark=Registrierungszeitpunkt und wird gerade **nicht** nachgerüstet. Der Registrierungs-Nachrüstungspfad (das ursprüngliche Heilungsversprechen gegen das Fanout-Verwaising aus #586) ist durch den Cutoff faktisch tot — was nach der Nutzerentscheidung so gewollt sein mag („historische Ereignisse werden nicht orchestriert"), dann muss der Plan aber ehrlich formulieren: Die Nachrüstung heilt nur noch *nach* Registrierung verpasste Ereignisse (Webhook-Ausfälle, Reconciliation-Lücken), und das Verwaising vor Erstregistrierung ist ein **akzeptierter, dokumentierter Verlust**, kein geheilter. Der aktuelle Text verkauft eine Heilung, die er selbst abgeschafft hat. Fachlich vertretbar, textlich unehrlich.

### M1 (Deployment/Migrations-Rollback) — **substanziell behandelt, aber AK6 enthält eine dauerhafte Hintertür**

AK7 ist stark: Abwärtskompatibilität oder getestetes Backup/Restore **vor** dem ersten produktiven Deployment, klassische Nutzung nachweislich ungestört (AK9), `[lokal verifizierbar]` + externe Verifikation. Das ist genau das geforderte Niveau.

**Aber AK6:** „Der bedarfsausgelöste Update-Trigger existiert (Zielbild: MCP-Endpunkt in der Server-App) **bzw.** der dokumentierte Übergangsweg über direkten Server-Zugang ist eingerichtet" — das „bzw." macht den Übergangsweg zum ausreichenden Endzustand. Der Nutzerwortlaut war eindeutig anders: „falls nicht vorhanden, **richte** einen kleinen mcp-server in der app ein […], **bis dahin** hast du zugriff" — der MCP-Endpunkt ist das Ziel, der Direktzugang die Überbrückung. Mit dem „bzw." kann der Schritt abgeschlossen werden, ohne den Trigger je zu bauen, und der Projektagent behält dauerhaft manuellen Server-Zugang als einzigen Deployment-Weg — genau die nicht reproduzierbare Schwarze Box, die M1 kritisierte. Entweder AK6 muss den Trigger verbindlich machen (und der Übergangsweg wird als befristet dokumentiert), oder die Nutzerentscheidung wird verwässert. **Unzureichend.**

**Zusätzlich neu aufgetreten (siehe Abschnitt 3):** Kein Wort zur Absicherung des Update-Trigger-Endpunkts.

### M2 (falsche Ergänzungsprompt-Diagnose) — **behandelt**

Vorgehensentscheidung 5 und Schritt 6 „Zweitens" korrigieren die Diagnose mit korrekter Fundstelle (`ProjectOrchestrationSessionHost.cs:913-918`), benennen den echten Gap (Verankerung statt Zustellhäufigkeit) und AK2 verlangt die Verankerung in Systemprompt/AGENTS.md-Profil **und** Batch-Prompts mit `[lokal verifizierbar]` (Prompt-Zusammensetzungstests). Der Vermerk „Die Inventory bleibt als historisches Dokument unkorrigiert" (Behandlungstabelle) ist redlich. Kein Einwand.

### M3 (Turn-Hänger) — **behandelt**

Schritt 4 AK3: Turn-Überwachung mit Timeout, definierter Behandlung, der 19-Minuten-Schaden als reproduzierter Testfall — `[lokal verifizierbar]`. AK4 erweitert den Watchdog ausdrücklich auf turn-blockierte Hosts. Genau die geforderte Substanz.

### M4 (Endverluste/NotApplicable-Loop) — **behandelt, mit Weichmacher-Rest**

Endverluste: Schritt 2 AK5 — „bleiben über die 30-Tage-Löschung hinaus sichtbar/signaliert statt spurlos zu verschwinden", `[lokal verifizierbar]`. Prüfbarer Kern vorhanden. NotApplicable: Schritt 5 AK4 — definiertes, endliches Endverhalten mit anwendersichtbarem Vermerk, `[lokal verifizierbar]`, Lifecycle-Freiheit nur in der Ausprägung. Substanziell.

**Weichmacher:** Der 4xx-Nebenpunkt innerhalb desselben AK5 hängt an der Klausel „soweit ohne Eingriff in den anonymen Eingangspfad vertretbar" — das ist eine selbstreferenzielle Ausstiegsklausel: Wer entscheidet, was vertretbar ist? Ohne Mindestanforderung (z. B. „mindestens eine Zählung/Protokollierung abgelehnter Zustellungen in der Administration") kann der Punkt mit „nicht vertretbar" beerdigt werden, ohne dass das Kriterium verletzt wäre. Klein, aber typisches Ausweichmuster.

### M5 (Worker-Skill-Brücke) — **behandelt (entfallen per Nutzerentscheidung)**

Nicht-Ziel ergänzt, Schritt 6 verschlankt auf die Orchestrierer-Brücke, AK6 verlangt ausdrücklich das Nichtvorhandensein der Worker-Brücke. Sauber.

### M6 (Devin-ACP-Kontingenz) — **behandelt im vereinbarten Rahmen**

Vorgehensentscheidung 8 dokumentiert den #585-Fix, die Kontingenzfestlegung (Plugin-Wechsel als Nutzerentscheidung, kein Code-Fallback) und den Bypass-Beobachtungspunkt. Das entspricht exakt dem, was vertretbar war — mehr war nicht gefordert. Kein Einwand.

### Nebenpunkte

- **Koexistenz klassisch/smart:** Schritt 3 AK5 als eigenes Kriterium mit lokaler **und** externer Verifikation — behandelt, genau die geforderte Lückenschließung.
- **4xx-Verlust:** siehe M4-Weichmacher — teilweise.
- **SignalR:** als benanntes Nebenrisiko in Schritt 8 mit Kompensationsrichtung (Signalfilterung) — behandelt im zugesagten Rahmen (Nicht-Ziel bleibt).
- **Batching-Kleinheit:** Verschlankung auf 3 Kriterien, Ursachenanalyse als vorliegend deklariert, Zusammenlegung mit Schritt 6 erwogen und begründet verworfen (Vorgehensentscheidung 9). Behandelt.

---

## 2. Zwingende Zusatzprüfungen

### 2.1 Umnummerierung — eine echte interne Widersprüchlichkeit, sonst sauber

Abhängigkeiten geprüft: 1:— / 2:1 / 3:2 / 4:3 / 5:3 / 6:3,4,5 / 7:6 / 8:6,7. **Keine Zyklen, keine Verweise auf nicht-existente Schritte**, Übersichtstabelle und Schritttexte konsistent, Querverweise auf Schritt-Nummern (Schritt 1→5 in Schritt 1, Schalter in Schritt 3/8, „Schritte 6 und 8" in Entscheidung 8) stimmen alle.

**Aber:** Vorgehensentscheidung 9 sagt zu 4/5: „ein toter oder turn-blockierter Host macht jede Korrektheit der Ausführung wirkungslos, **daher 4 vor 5**" — während dieselbe Übersicht und die Tabelle 4 und 5 als **parallel** deklarieren („{4, 5} parallel zueinander, beide nach 3"). Der Satz ist ein Relikt der alten strikten Reihenfolge. Klein, aber in einem Dokument, das nach einem Review wegen falscher Tatsachenbehauptungen überarbeitet wurde, ist ein unbewiesener Ordnungssatz, der dem eigenen Abhängigkeitsgraph widerspricht, kein Zierat. Entweder 4 vor 5 begründen und Abhängigkeit 5:4 eintragen — oder den Satz streichen.

### 2.2 Schritt 1 ohne Abhängigkeiten — **hält der Prüfung stand**

Versteckte Abhängigkeiten gesucht und nicht gefunden: Der Filter sitzt in der clientseitigen Ingestion; die transportseitige endgültige Behandlung abgelehnter Ereignisse kann über den bestehenden Completion-Endpunkt erfolgen (Präzedenzfall: `PolicyRejected`-Verwerfung wird bereits heute als `Completed` gemeldet, inventory `client-pull-orchestrierung.md` Z. 58) — keine Serveränderung nötig. Lokale Tests können Work Orders direkt injizieren, ohne produktiven Server. Persistenz/UI sind clientseitig. Die einzige Wechselwirkung mit Schritt 5 (konsistentes Endverhalten) ist im Schritt-1-Text selbst registriert („für diesen Schritt genügt eine erkennbare, nicht endlosschleifende Behandlung") und keine Blockade. „Abhängigkeiten: keine" ist ehrlich.

Ein residualer fachlicher Preis sei notiert, nicht als Mangel: Endgültig abgeschlossene Ereignisse deaktivierter Projekte sind weg — ein späteres Aktivieren des Schalters holt sie nicht zurück. Das ist die bewusste Konsequenz von „nicht endlosschleifend" und muss in der Schalter-UX kommuniziert werden; der Plan sagt dazu nichts, das Kriterium AK1 („nachvollziehbar ausgewiesen") deckt es aber implizit.

### 2.3 Update-Trigger per MCP-Endpunkt — scope-konform, aber unterabgesichert spezifiziert

Scope-Einordnung: Der Trigger ist Verifikations-/Betriebsinfrastruktur, vom Nutzer ausdrücklich beauftragt (Wortlaut in „Offene Punkte" Nr. 9 zitiert) — seine Unterbringung im Server-Schritt 2 ist korrekt, denn ohne kontrollierbaren Deployment-Weg ist AK9 (frühe externe Verifikation) nicht terminfähig. Er bläht den Schritt allerdings spürbar auf: Schritt 2 trägt jetzt fünf heterogene Blöcke (Fanout/Watermark, Token-Verwaltung, Fehlersichtbarkeit, Update-Trigger-Infrastruktur, Migrations-/Deployment-Nachweise) mit 9 Akzeptanzkriterien — der größte Schritt des Plans. Der Trigger ist dabei der fachlich fremdeste Block (nicht Ereignisverarbeitung, sondern Betrieb); er ist nur wegen der Verifikationsreihenfolge hier und nicht wegen fachlicher Kohärenz. Vertretbar, aber der Schritt ist an der Grenze dessen, was ein Lifecycle-Schritt tragen kann.

**Der substanzielle Mangel — neue Schwäche N1:** Ein Endpunkt, der auf einem produktiven, internetexponierten Server (`mstromberg.ddns.net`) **Software-Updates auslöst** — also den Codeaustausch der laufenden Anwendung veranlasst —, ist ein hochwertiges Angriffsziel. Der Plan spezifiziert für diesen Endpunkt **keinerlei** Sicherheitsanforderung: keine Authentifizierung, keine Autorisierung, keine Bindung an die bestehende Admin-Authentifizierung, keine Netzbeschränkung. Die bestehende Token-/Admin-Infrastruktur des Servers böte den Anschluss, aber der Plan sagt nichts. Bei einem Projekt, dessen Kernregel „kein lautloser Verlust" lautet und das gerade die fail-closed-Falle der Token-Verwaltung kritisiert, ist ein ungeschützter Update-Trigger das Einfallstor schlechthin. Das muss ins Kriterium (AK6), nicht in die Lifecycle-Freiheit.

### 2.4 Neue kritische Probleme durch die Überarbeitung — **keine**

Geprüft insbesondere: Schritt-2-Aufblähung (groß, aber kohärent genug), Reihenfolge-Inkohärenz 4/5 (kosmetisch), Watermark-Logik (inkohärent formuliert, operational konsistent), Verifikationslücke Schritt 3 vor dem DF-4-Gate aus Schritt 6 (chronologisch unschädlich, da ohnehin nur freigegebene Projekte verarbeitet werden und keines freigegeben ist). Kein neuer Blocker. Die beiden gefundenen substanziellen Punkte (N1 Update-Trigger-Sicherheit, M1-Hintertür in AK6) sind wesentliche Schwächen, keine Blocker — sie betreffen einen einzelnen, gut lokalisierten Schritt und sind ohne Neuordnung behebbar.

---

## 3. Gesamturteil

**Keine verbleibenden kritischen Probleme.** Begründung: Beide Blocker der Runde 1 sind substanziell aufgelöst — K1 durch echte Vorverlagerung mit Schutzzusage AK3 und verbindenden Verweisen in allen externen Verifikationen (nicht nur in der Behandlungstabelle), K2 durch ein prüfbares Akzeptanzkriterium samt Testrichtung (historischer Datenbestand) statt Absichtserklärung. Die Auflösungen stehen in den Akzeptanzkriterien selbst, fast ausnahmslos mit Verifikationsangaben — das war der Prüfmaßstab, und er ist erfüllt.

**Verbleibende wesentliche Schwächen: 4**

1. **AK6-Hintertür (M1 unzureichend behandelt):** Das „bzw." erlaubt den Schritt-2-Abschluss ohne je den Update-Trigger zu bauen — gegen den Nutzerwortlaut („bis dahin").
2. **N1 (neu):** Keine Sicherheitsanforderung für den update-auslösenden Endpunkt auf dem internetexponierten produktiven Server.
3. **Ausgangszustand des Schalters weiter offen**, obwohl die gesamte K1-Schutzarchitektur am sicheren Default hängt — die Position-1-Begründung und die Offenheit passen nicht zusammen.
4. **Zwei Textunehrlichkeiten:** die logisch leere Nachrüstungsbehauptung in Schritt 2 „Erstens" (Heilungsversprechen, das der eigene Cutoff abschafft — statt das akzeptierte Verwaising vor Erstregistrierung ehrlich zu deklarieren) und der Relikt-Satz „daher 4 vor 5" gegen den eigenen Parallelitätsgraphen. Beides keine Blocker, aber genau die Kategorie „ungeprüft übernommene Behauptung", die das erste Review beanstandet hat — im selben Dokument.

**Unzureichend behandelte Runde-1-Befunde: 1** (M1 — wegen der AK6-Hintertür; der Rest von M1 ist stark).
**Teilweise behandelt:** der 4xx-Nebenpunkt (Ausstiegsklausel ohne Mindestanforderung).
**Neue kritische Probleme: 0. Neue wesentliche Schwäche: 1** (N1, Update-Trigger-Sicherheit).

Keiner der verbleibenden Punkte erfordert eine Neuordnung des Plans; alle vier sind durch präzise Kriterien-Schärfungen in Schritt 1 (Ausgangszustand festlegen), Schritt 2 (AK6 verbindlich, Sicherheitsanforderung, ehrliche Nachrüstungsformulierung) und Vorgehensentscheidung 9 (Relikt-Satz) behebbar — Kleinarbeit, kein Umbau.
