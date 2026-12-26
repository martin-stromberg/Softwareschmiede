# Planprüfung – Neuorientierung

Geprüft: `plan-neuorientierung.md` (Stand 2026-12-26) gegen `requirement.md` Abschnitt 11 und `inventory/neuorientierung.md`. Prüfer unabhängig, read-only; wo Fragen im Repo beantwortbar waren, wurden sie recherchiert beantwortet (Fundstellen unten).

## Ergebnis

**Status:** Plan lückenhaft — Nachplanung erforderlich

Der Plan ist in Aufbau, Übernahme-Ehrlichkeit und Verifikationsregister-Konzept deutlich überdurchschnittlich. Er hat aber zwei technische Fehler ersten Ranges (Fanout-/Consumer-Sharing im Produktiv-Lesebetrieb; falsch eingeordnete Mehr-Sessions-Anforderung), einen ehrlichkeitsrelevanten Rechenfehler per Auslassung (Gesamtdauer wird nirgends benannt und liegt realistisch bei einem Vielfachen der impliziten Monatsgrößenordnung) und mehrere nicht operationalisierte Gatter-Begriffe, die genau die Streitfragen erzeugen werden, die die Gatter eigentlich vermeiden sollen.

## Festgestellte Lücken (je mit Schwere und konkreter Nachplanungsanweisung)

### L1 — KRITISCH: Produktiv-Lesebetrieb ist technisch so nicht möglich — Fanout ist pro Consumer-**Art**, nicht pro Token

**Befund (recherchiert):** Die Bestandsaufnahme (Abschnitt 1) belegt: Der Server erzeugt **eine `ScmWorkOrders`-Zeile je (Ereignis × aktive Consumer-Art `Classic`/`SmartOrchestration`)** (`ScmWorkOrderStore.cs:47-105`). Claims/Completions wirken auf diese eine Zeile. Der Plan verlangt in Schicht a Gatter 1: Dauerbetrieb „gegen den produktiven Server (**nur lesend**, Sample-Calculator-Scope)" — parallel zur weiterlaufenden alten WPF-Orchestrierung (Abschnitt 8: Live-Test wird nicht abgebrochen). Das ist widersprüchlich:

- Die alte Orchestrierung **completed** Smart-Stream-Zeilen. Eine completed Zeile verschwindet aus `GET /pending` — die neue Anwendung sieht sie dann **nie**, egal wie „lesend" sie ist. Der Vollständigkeitsabgleich gegen GitHub-Wahrheit im Produktiv-Lesebetrieb ist damit von vornherein unerfüllbar, solange die alte Orchestrierung aktiv ist.
- Umgekehrt: Nimmt die neue Anwendung Claims vor (Lease ohne Completion), **blockiert** sie die alte Orchestrierung bis zum Lease-Ablauf — eine verdeckte Doppelverarbeitungs-/Verhungerungsfalle, genau das Muster, das der Plan in Abschnitt 8 glaubt ausgeschlossen zu haben.
- Der Ausweg (eigene Consumer-Art für die neue Instanz — in der Bestandsaufnahme als Klärungsbedarf (c) genannt) ist eine **serverseitige Änderung an der Status-Anwendung** — im direkten Konflikt mit Nicht-Ziel 11.5.4 („keine Neuerfindung der Status-Anwendung") und mit der Plan-Prämisse „unverändert weiterbetrieben". Eine neue Consumer-Art ist keine Neuerfindung, aber definitiv eine Änderung — der Plan verschweigt diesen Konflikt.

**Nachplanungsanweisung:** Vor Schicht a verbindlich entscheiden und dokumentieren: (a) neue Consumer-Art `SmartOrchestrationV2` serverseitig ergänzen (minimalinvasive Serveränderung, mit Nutzer abstimmen, Nicht-Ziel 11.5.4 präzisieren), oder (b) alte WPF-Orchestrierung bereits **vor Schicht a** am Sample-Calculator-Scope deaktivieren und den Produktiv-Lesebetrieb auf den Bestand des bisherigen Smart-Tokens aufsetzen. Die Abschnitt-8-Formulierung „Doppelverarbeitungsgefahr besteht nicht, solange nur lesend" ist zu streichen und durch die korrekte, claim/consumer-art-scharfe Analyse zu ersetzen.

### L2 — KRITISCH: Mehr-Sessions-Anforderung (Ergänzung 2026-12-22) ist in Schicht j fehlplatziert

**Befund:** Der Plan ordnet „Mehrere KI-Sessions pro Aufgabe mit Zweckbeschreibung" vollständig der UI-Schicht j zu. Das ist ein Kategorienfehler: Die Anforderung ist **Kern-Domänenlogik** — die requirement-Klarstellung sagt ausdrücklich, die `ALREADY_ACTIVE`-Dedupe „verliert ihre Daseinsberechtigung in ihrer jetzigen Form", Zweck-Adressierbarkeit und Session-Lebenszyklus sind offen. Dedupe, Session-Zuordnung und Wiederanlauf-Rekonstruktion werden aber in den Schichten c/d/g **gebaut und zementiert**. Eine Orchestrierung, die in d–h strikt Ein-Session-pro-Aufgabe entwirft, in j aber Mehr-Sessions mit Zweckadressierung nachrüsten muss, wiederholt exakt den Fehler der alten Welt (Kernannahmen nachträglich brechen).

**Nachplanungsanweisung:** Mehr-Sessions als **Design-Constraint** in die Schichten d (Werkzeugvertrag: Session-Adressierung per Zweck von Anfang an), g (Zustandsmaschine/Rekonstruktion mehr-session-fähig) und h modellieren — Implementierung der Orchestrierer-seitigen Nutzung darf später erfolgen, aber Datenmodell, Dedupe-Vertrag und Rekonstruktion müssen die Zweckdimension von Anfang an tragen. In j verbleibt nur die UI-Sichtbarkeit.

### L3 — HOCH: Gesamtdauer wird nirgends benannt — ehrliche Rechnung ergibt 2,5–4 Monate, nicht „Monatsdauer"

**Nachrechnung (nur Gatter-Kalenderzeit, null Resets, null Implementierungszeit):** a 72h + b 72h + c 72h + d 48h + e 48h + f 48h + g 48h + h 72h + i 72h = **456 h ≈ 19 Tage reine Torwartezeit**. Realistische Zuschläge: Implementierung je Schicht (Tage bis Wochen für d/g/i), Schritt 0 (mehrere Teilwerke), Gate-Verhandlungen mit Nutzer-Verfügbarkeit auf dem kritischen Pfad, mindestens 1–2 Reset-/Diagnosezyklen (statistisch sicher bei neun nachweisstehenden Komponenten), echte-Devin-Kalenderzeit in h, Endanwender-Abnahme-Schleifen in j. Ehrliche Projektion: **2,5–4 Monate**. Der Plan nennt das Kalenderzeit-Risiko im Risikoregister, vermeidet aber die Summenrechnung — das ist die zentrale Erwartungsmanagement-Falle.

**Nachplanungsanweisung:** Dem Nutzer die Summenrechnung offenlegen (Mindestzeit 19 Tage Gatter + Implementierung, Zielkorridor benennen) und die Gatter-Dauern ggf. staffeln/parallelisierbar machen, soweit fachlich vertretbar (z. B. läuft der Produktiv-Lesebetrieb der Schicht a ohne Unterbrechung weiter, während b implementiert wird — die a-Uhr muss dann nicht pro Schicht neu starten, siehe L4).

### L4 — HOCH: Kalenderzeit-Reset-Regel ohne Grenzdefinition — Endlosschleifen-Risiko per Definition

**Befund:** Die Reset-Regel („jede Änderung an einer unter Nachweis stehenden Komponente startet deren Kalenderzeit neu", Abschnitt 5) definiert weder, was eine „Komponente" ist (Prozess? Ebene? Assembly? Konfiguration?), noch welche Änderungen zählen (Bugfix in der Pull-Komponente während Schicht-d-Nachweis: resettet die längst abgeschlossene Schicht a rückwirkend? Resetter nur die d-Uhr? Gar nichts?). Zwei ungelöste Szenarien: (1) Fehler in Schicht-a-Code, entdeckt in Schicht e — Schicht a ist formal „bewiesen", aber der Beweisgegenstand hat sich geändert; der Plan sagt nicht, ob a erneut nachgewiesen werden muss (72 h Strafzeit mitten im Projekt). (2) Die Gatter höherer Schichten verlangen selbst Dauerbetrieb der **unteren** Ebenen (c-Gatter: „Session bleibt lebendig bzw. heilt") — jeder Fix unten resettet damit implizit oben. Ohne Änderungsklassifikation macht das jeden höheren Nachweis extrem fragil: ein trivialer Logging-Fix kann 48 h Beweiszeit vernichten.

**Nachplanungsanweisung:** Änderungsklassifikation festlegen, bevor Schicht a beginnt: (i) Komponenten-Grenzen je Ebene benennen; (ii) Klassen definieren — z. B. „verhaltenswirksame Änderung der nachweisstehenden Komponente" (Reset) vs. „beobachtungsneutrale Änderung" (kein Reset, mit Begründungspflicht im Register) vs. „Änderung an bereits abgeschlossener Schicht" (kein Rückwärts-Reset, aber erneuter Nachweis der betroffenen Eigenschaft innerhalb des aktuell laufenden höheren Gatters); (iii) Patch-Disziplin: Fixes an unteren Ebenen werden gebündelt statt einzeln eingespielt.

### L5 — HOCH: „Vollständigkeitsabgleich gegen die GitHub-Wahrheit" ist methodisch nicht operationalisiert — und teilweise prinzipiell unmöglich

**Befund:** AK-17 und die Gatter a/h verlangen den Abgleich, aber der Plan sagt nicht wie. Recherche-Ergebnis zur Machbarkeit: GitHub bietet **keine** API, die Webhook-Ereignisse vollständig rekonstruiert — weder Delivery-IDs noch alle Ereignisarten (z. B. sind Issue-/Kommentar-Edits, zeitweise gelöschte und nachträglich editierte Kommentare über die REST-/GraphQL-APIs nicht oder nur verändert sichtbar; ein gelöschter Kommentar, dessen Webhook zugestellt wurde, ist in der „GitHub-Wahrheit" danach unsichtbar — der Abgleich würde ein korrekt verarbeitetes Ereignis als falsch-positiv melden). Zeitversatz (Webhook-Zustellung vs. API-Sichtbarkeit, Reconciliation-Takt 6 h serverseitig) ist unadressiert. Es existiert bereits ein serverseitiges Korrektiv (`GitHubWorkOrderReconciliationService`) — das Verhältnis des clientseitigen Abgleichs zu diesem Korrektiv ist undefiniert (doppelt? komplementär? widersprechend?).

**Nachplanungsanweisung:** In Schicht a als ersten Lifecycle-Gegenstand die Abgleichspezifikation erstellen: welche API-Facette (Issues/Comments/Timeline/Events-Endpunkte) als Wahrheit je Ereignisart, Toleranzfenster (z. B. Abgleich erst X Stunden nach Ereigniszeit), Behandlung editierter/gelöschter Kommentare (Tombstone-Toleranz: nachträglich unsichtbare Ereignisse sind begründete Abweichungen, keine Fehler), Verhältnis zur serverseitigen Reconciliation. Ohne diese Spezifikation ist das a-Gatter nicht entscheidbar.

### L6 — MITTEL: Persistenz-Aufschub ohne Integrations-Design-Constraint — und ungekennzeichnete Vorentscheidung gegen 11.7.1

**Befund zweifach:** (1) V1 verlagert die Speicher-Zusammenführung nach Schicht i, legt aber **keinerlei** Portabilitäts-Constraint fest. Die übernommenen Bausteine (EventStore/Watermarks/Dedupe) sind EF-Core-gebunden (`SoftwareschmiedeDbContext`); wählt die Kopflos-Phase eine andere Speichertechnik oder freie Schema-Varianten, ist die i-Migration teuer bis unmöglich. Der Aufschub ist vertretbar, aber nur mit frühem Constraint. (2) requirement 11.7.1 sagt ausdrücklich „Offen, **nicht selbst beantworten**" — der Plan beantwortet mit V1 die Kopflos-Phase aber faktisch selbst (eigener Speicher). Das ist inhaltlich gut begründet, hätte aber als nutzerbestätigte Entscheidung gekennzeichnet werden müssen; so steht eine Agenten-Entscheidung über einer expliziten Nutzer-Offenfrage.

**Nachplanungsanweisung:** (a) Integrations-Constraint jetzt festlegen: „Der eigene Speicher nutzt EF-Core-SQLite mit den übernommenen Entity-Modellen; jedes neue Datenmodell dokumentiert seine Integrations-/Migrationsfähigkeit als Reviewkriterium je Schicht." (b) V1 dem Nutzer als Teilantwort auf 11.7.1 zur Bestätigung vorlegen und die Bestätigung dokumentieren.

### L7 — MITTEL: Dauerlauf-Ausführungsumgebung nicht spezifiziert — die 72-h-Nachweise laufen auf derselben fragilen Maschine wie die Entwicklung

**Befund:** „Ununterbrochener Dauerbetrieb über 72 h" verlangt eine Maschine, die 72 h nicht schläft, nicht rebootet (Windows-Update!), nicht durch Builds/E2E-Tests/Desktop-Testkonkurrenz gestört wird. Der Entwicklungsrechner, auf dem der Agent baut und testet (mit der bekannten Desktop-Testkonkurrenz, die V5 motivierte), ist genau das nicht. Der Plan spezifiziert weder Betriebsumgebung noch die Definition von „ununterbrochen" bei externen Unterbrechungen (Strom/Netz/Sleep des Hosts — der provozierte-Ausfall-Katalog deckt nur Prozess-/Server-/Netzwerk-Ebene der Anwendung ab, nicht den Wirt).

**Nachplanungsanweisung:** Betriebsumgebung der Nachweisläufe festlegen (dediziertes Benutzerkosten/VM/immer laufende Box, Sleep/Update-Policy), „Unterbrechung" definieren (geplante Wirt-Wartung ≠ Nachweisbruch vs. Anwendungsfehler = Nachweisbruch), Wirt-Neustart als eigenen provozierten Ausfall in den Katalog aufnehmen.

### L8 — MITTEL: Stall-Nachweise beweisen Heillogik, aber nicht Erkennungsrealität — Residualrisiko unbenannt

**Befund:** Entgegen dem Zweifel in der Auftragsfrage sind simulierte Stalls im **eigenen** AcpTestServer technisch gut machbar (szenario-gesteuerter Server, der einen Turn einfach nie quittiert — der Beobachtungskanal existiert bereits). Die Heilungslogik sitzt hostseitig, also ist der Nachweis „Heilung bei Stall" im Simulator grundsätzlich valide. Das echte Loch liegt woanders: Die **Erkennungsheuristik** (was ist ein Stall? Fortschrittsbeobachtung je Turn) wird gegen ein kinstlich erzeugtes, wohlbekanntes Stall-Signaturbild getestet — die reale Devin-CLI erzeugt möglicherweise Stall-Signaturen, die die Heuristik nicht erkennt (z. B. minimaler Token-Fortschritt ohne inhaltlichen Fortschritt, der den Fortschrittsbeobachter fälschlich ruhigstellt). Schicht h verlangt zwar 72 h Realbetrieb, aber wenn in diesen 72 h zufällig kein echter Stall auftritt, ist die reale Erkennung nie bewiesen worden — und der Plan benennt dieses Residualrisiko nicht.

**Nachplanungsanweisung:** Explizit deklarieren: Simulator-Nachweise beweisen die Heilungsmaschinerie; die Erkennungsgüte gegen reale Signaturen ist ein offenes Restrisiko, das im Register als solches geführt wird (inkl. Fortschritts-Signatur-Definition und dem gezielten provozierten Stall während des h-Realbetriebs, z. B. durch bewusst hängen gelassene echte Session, nicht nur Prozessabbruch).

### L9 — MITTEL: Schritt 0 ist fünf verschiedene Schritte — und der Nutzdatenweg birgt unadressierte Schutzfragen

**Befund:** Schritt 0 bündelt Skill-Versionierung, Nutzdaten-Exportweg, IIS-Instanz, Langzeit-Nachweisinfrastruktur und Projektgerüst — fünf heterogene Werke mit eigenen Risiken, davon mindestens zwei (Nutzdatenweg, Nachweisinfrastruktur) jeweils mehrtägig. Das verletzt nicht den Buchstaben von V5 (Vorlauf ohne Implementierungsgatter), aber dessen Geist der Zersplitterungsvermeidung. Zum Nutzdatenweg selbst: Webhook-Rohbelege enthalten zwar keine Tokens/Secrets der Anwendung, wohl aber **vollständige private Repo-Inhalte in Issue-/Kommentar-Texten, ggf. versehentlich gepostete Secrets der Nutzer** — der Transport vom produktiven Linux-Server auf den Dev-Rechner und die lokale Speicherung ist schutzbedürftig und der Zugriffsweg (SSH? Agentenzugang „existierte zeitweise" laut Bestandsaufnahme!) ungeklärt. Technisch klärbar mit vertretbarem Aufwand (SQLite-Rohbelege-Export ist der naheliegende Weg, da der Server sie durable in einer Transaktion speichert), aber die Klärung ist organisatorisch (Zugriff, wiederholbar, ohne Produktivbetrieb zu gefährden), nicht nur technisch.

**Nachplanungsanweisung:** Schritt 0 in 0a (Skill-Versionierung + Gerüst), 0b (Nutzdatenweg inkl. Zugriffs-/Schutzklärung mit Nutzer) und 0c (Nachweisinfrastruktur + IIS) gliedern, mit eigenen Mini-Abnahmen; Nutzdaten-Schutz (wo liegen die Belege lokal, ACL, Löschkonzept) explizit in 0b adressieren.

### L10 — NIEDRIG: Kleinere unterspezifizierte Gatter- und Konsistenzpunkte

- **Live-Test-Deaktivierung:** Grundsätzlich konsistent (Deaktivierung vor h geplant), aber wegen L1 muss sie vermutlich **viel früher** (vor a) erfolgen — zumindest für den Sample-Calculator-Scope. „Zeitpunkt als Gate-Vorbereitung von h festlegen" ist zu spät als Entscheidungszeitpunkt.
- **Mehrere Gatter-Formulierungen nicht messbar:** „heilt nachweislich" (c-1), „definiertes Spiegelungs-/Aktualisierungsverhalten" (e-3), „die echte-Devin-Ausbaustufe mindestens über eine kürzere, mit dem Nutzer vereinbarte Spanne" (b-1) — letztere ist eine Hintertür, die den echten-Devin-Nachweis beliebig dünn machen kann.
- **Fehlende Eskalations-/Abbruchlogik:** Kein Kriterium, wann ein wiederholt scheiterndes Gatter zur Planrevision statt zum n-ten Diagnosezyklus führt.
- **FA-6-Nebenbedingung vergessen:** staging-Branch im Sample-Calculator fehlt und ist einzurichten (requirement FA-6-Klarstellung) — taucht im Plan nirgends auf; trivial, aber ohne Eintrag geht es unter.
- **Skill-Abgleichrichtung:** V4 erklärt Repo-Fassung zur „Referenz" und das Benutzerverzeichnis zur „operativen Hoheit" — bei Divergenz (Nutzer editiert lokal, Repo ändert sich im Projekt) ist die Konfliktauflösung unbestimmt; Schritt 0 muss die Richtungsregel explizit machen.
- **„Nicht-implementierende Parallelarbeit" zu weich:** „Entwurfsvorarbeit des nächsten Schritts ohne Code" ist nicht scharf gegen z. B. Prototyping-in-Branches, Testinfrastruktur-Code der nächsten Schicht oder Refactoring vorbereitender Art — die Ausrede ist eingebaut. Empfehlung: Positivliste (Doku, Nutzdaten, Skill-Pflege, Entwurfsmarkdown) statt Negativabgrenzung.

## Geprüfte und für solide befundene Punkte

1. **Tag-eins-Überwachung ist echt verankert, nicht nur erwähnt:** Totalebenen-Herzschlag und „zuletzt gesund"-Zeitstempel sind ausdrücklicher Inhalt der Schicht a (nicht nur Risikoregister-Prosa), Restart-Budgetierung in a (Prozessebene) und b (Session-Ebene), Turn-Liveness spätestens f — mit dem vertretbaren Zwischenschritt, dass b bereits Stall-Szenarien im Simulator verlangt. Ab Schicht-a-Gatter ist ein stiller Totalausfall des Pull-Pfads erkennbar; ab b der des Session-Starts. Das ist so früh wie schichtlogisch möglich.
2. **Schichtfolge deckt die Nutzervorgabe a–j vollständig ab**, inklusive korrekter Behandlung der offenen Fragen 11.7.2/11.7.3 (Live-Test als Evidenzquelle, Schritte 18–20 einzeln eingeordnet — nicht pauschal, wie gefordert).
3. **Agentseitige Selbstverifikation / Status-Abrufschnittstelle (AK-18)** ist in Schritt 0 (Grundform), jedem Schicht-Gatter („der Agent kann alle Nachweise selbst führen") und im Verifikationsregister (unabhängige Prüfbarkeit, benannte Nachprüfwege) konsistent durchgezogen — besser als gefordert.
4. **UI-Einbettung ist nicht auf „Integration" reduziert:** Schicht j benennt die Schritte-13-17-Übernahme explizit als Integrationsgut mit Ausrichtungsvorbehalt, FA-8/FA-10–17 einzeln, Endanwender-Abnahme nicht ersetzbar — die Sorge der Prüffrage 2 trifft hier **nicht** zu (wohl aber L2 für Mehr-Sessions).
5. **„Am Ende steckt wieder alles in der UI"** (Vorgabe 11.2) ist korrekt in i (Prozessform-Entscheidung inkl. Bibliothek-in-App/Hybrid, UI-Lesepfad-Architektur) und j verankert.
6. **Verifikationsregister-Konzept** (maschinelle Belege, append-only Betriebstagebuch, „Nachweis ohne Tagebuchbeleg gilt nicht", negative Heilungsfälle als wertvollste Einträge) ist substanziell und adressiert die agentenbehauptete-Nachweis-Falle präzise.
7. **Übernahmetabelle ist ehrlich** und deckt sich mit der Bestandsaufnahme (inkl. der korrekten Einordnung der ACP-Client-Seite als sauberster Baustein und des MCP-Werkzeugapparats als Neubau mit Wissenstransfer).
8. **#602-Behandlung** (bewusst akzeptiert, endgültige Entfernung in i/j mit Obsolet-Formulierung) folgt der Nutzervorgabe exakt.

## Hinweise

- L1 ist der Punkt, der das Projekt zuerst beißen wird: Er aktiviert sich bereits im **ersten** Gatter der Schicht a und sollte vor jeder anderen Nachplanung mit dem Nutzer geklärt werden (er erzwingt entweder eine Serveränderung oder eine frühe Deaktivierung der alten Orchestrierung).
- Die Gatter-Dauern sind im Plan korrekt als Annahmen gekennzeichnet; die eigentliche Nutzer-Abhängigkeit (Gate-Verhandlung + Endanwender-Abnahme auf dem kritischen Pfad) sollte in der Gesamtdauer-Kommunikation (L3) mitadressiert werden.
- Die Prüffrage zu „simulierten Stalls nicht provozierbar" (Frage 6 des Auftrags) ist per Recherche **widerlegt** für den eigenen Simulator — Fault-Injection im eigenen Testserver ist der richtige und machbare Weg; das verbleibende Problem ist die Erkennungsheuristik gegen reale Signaturen (L8), nicht die Provozierbarkeit.
- Keine inhaltlichen Widersprüche zwischen Plan und DF-1–DF-4 gefunden; die DF-1-Korrektur des Prompt-Composers ist in Schicht e korrekt verortet.

---

# Zweite Prüfrunde (2026-12-26, nach Nachplanung)

Geprüft: vollständig neu gelesener `plan-neuorientierung.md` (nachgeplant, mit V7–V10, Schritt-0-Gliederung, K1–K4-Reset-Klassifikation) plus Verifikation der V7-Annahmen gegen den tatsächlichen Server-Code (`server/Softwareschmiede.StatusServer/`).

## Ergebnis

**Status:** weiterhin lückenhaft — aber nur noch punktuell: alle zehn Erstrunden-Befunde sind inhaltlich (nicht nur formal) adressiert, die zentrale neue Architekturentscheidung V7 ist im Server-Code verifiziert tragfähig, und kein neuer kritischer Defekt ist entstanden. Verblieben sind zwei mittelschwere neue Lücken (K4-Verfügbarkeits-Schlupfloch; Ingestions-Blindheit der Totalebenen-Überwachung) und mehrere kleinere Schärfungen. Keine der Nachplanungen muss verworfen werden — es fehlen Präzisierungen, keine Neukonzepte.

## Vollständigkeitsabgleich der Erstrunden-Befunde L1–L10

| Befund | Adressiert? | Bewertung |
|---|---|---|
| L1 Consumer-Kollision | **Ja, inhaltlich und im Code verifiziert** | V7 ist tragfähig — Details unten im Abschnitt „Code-Verifikation V7". Die frühere Fehlannahme ist im Plan ausdrücklich als falsch markiert und ersetzt. |
| L2 Mehr-Sessions fehlplatziert | **Ja** | V9 verlagert Zweckdimension/Dedupe/Rekonstruktion verbindlich in d/g/h; j behält nur Darstellung. Gatter d-2 enthält sogar eine Zweck-Adressierbarkeits-Vertragsprobe. |
| L3 Gesamtdauer unehrlich | **Ja** | 2,5–4-Monats-Projektion mit Summenrechnung in Abschnitt 1, Nutzerwortlaut zitiert, verbindlicher Kalibrierungspunkt nach erstem a-Gatter mit definierten Messgrößen (Registerpunkt 6). |
| L4 Reset-Regel ohne Grenzen | **Ja, mit neuen Teildefekten** | V8 klassifiziert sauber (Komponenten=Ebenen, K1–K4, Patch-Bündelung, K3-Eigenschafts-Nachweis statt Rückwärts-Reset). Zwei neue Schlupflöcher siehe N1/N2 unten. |
| L5 Wahrheitsabgleich nicht operationalisiert | **Ja, weitgehend** | 0c-Speicher die vier geforderten Punkte: ereignisidentitätsbasiert statt inhaltstreu, Toleranzfenster, ehrliche Tombstone-Toleranz, Komplementarität zur serverseitigen Reconciliation. Residuen in N6. |
| L6 Persistenz-Aufschub | **Ja** | Portabilitäts-Gebot V1 (EF-Core-SQLite, übernommene Entity-Modelle, Migrationsvermerk je Datenmodell als Reviewkriterium) plus transparente Kennzeichnung der Vorgehensentscheidung als nutzerbestätigungspflichtige Teilantwort auf 11.7.1 — genau die geforderte Ehrlichkeit. |
| L7 Dauerlauf-Umgebung | **Ja, als Nutzerentscheidung** | V10 benennt die Risiken ehrlich und macht Wirt-Neustart zum Härtungstest (K4); Autostart ab 0c; eigenes Installationsverzeichnis. Das Verfügbarkeits-Schlupfloch N1 ist allerdings direkte Folge dieser Entscheidung und ungeschlossen. |
| L8 Stall-Erkennungsgüte | **Ja** | Fortschritts-Signatur-Definition in f, Ehrlichkeitsvorbehalt im Register, provozierter echter Stall in h inklusive statistischer-Unschärfe-Regel; Fault-Injection im eigenen Layer als zweiter Provokationsweg ist eine echte Verbesserung über die Erstrunden-Empfehlung hinaus. |
| L9 Schritt 0 gebündelt/Nutzdaten-Schutz | **Ja** | Drei Teilwerke mit Mini-Abnahmen; Schutzregeln (nur lokal, eingeschränkte Ablage, Redaktion, Löschkonzept) konkret. Residuum N3. |
| L10 Kleinere Punkte | **Ja, vollständig** | Positivliste statt Negativabgrenzung (V5), Eskalationslogik 3×-Scheitern→Planrevision, b-Gatter mit fester 48-h-echt-Untergrenze, e-3 messbar operationalisiert, staging-Branch in Schicht g verankert, Skill-Richtungsregel V4 eindeutig. Live-Test-Deaktivierung vor h ist nun durch die verifizierte V7-Trennung tatsächlich konsistent — der Erstrunden-Einwand „viel früher nötig" entfällt, weil die Kollision technisch nicht mehr existiert. |

## Code-Verifikation V7 (gegen den realen Server-Stand)

Die zentrale technische Annahme der Nachplanung — „kleine additive Erweiterung um eine Consumer-Art" — wurde gegen den Server-Code geprüft und **bestätigt**:

- `ScmWorkOrderConsumerKind` ist ein Enum in den geteilten `Softwareschmiede.StatusContracts` (`ScmWorkOrderPullContracts.cs:21-28`) mit den Werten `Classic`/`SmartOrchestration`; ein dritter Wert ist für Alt-Clients neutral (sie deklarieren ihre eigene Art, die serverseitig fail-closed am Token geprüft wird).
- Der Ingestion-Fanout (`GitHubWebhookIngestionService.cs:106-112`) iteriert generisch über `ListEnabledConsumerKindsAsync`, die ihrerseits **token-getrieben** ist (`ScmWorkOrderStore.cs:205-217`: distinct Consumer-Arten aktiver Tokens) — V2-Zeilen entstehen automatisch ab dem ersten aktiven V2-Token, ohne weiteren Eingriff.
- Die Reconciliation (`GitHubWorkOrderReconciliationService.cs:73-135`) und der Backfill-Horizont (`ScmConsumerKindWatermarkService`, Generationen-Logik mit selbstheilendem atomarem Upsert) sind ebenfalls vollständig generisch je Consumer-Art implementiert — die im Plan beschriebene Horizont-Regel „nur Ereignisse ab Registrierung" ist exakt das vorhandene serverseitige Verhalten. Die Plan-Behauptung „derselbe Mechanismus, den der Server bereits beherrscht" ist zutreffend, nicht rhetorisch.
- **Nebenbefund (kein Defekt, aber unerwähnt):** Sobald das V2-Token aktiv ist, erzeugt jedes Ereignis **drei** statt zwei Auftragszeilen (Fanout-Multiplikation) — Produktiv-Speicherwachstum steigt entsprechend; harmlos bei 30-Tage-Terminal-Retention, aber im Plan unerwähnt.

## Neue Defekte der Nachplanung

### N1 — MITTEL: K4-Verfügbarkeits-Schlupfloch — „ununterbrochener Dauerbetrieb" ist ausgehöhlt

V8/K4 sagt: sauber beherrschter Wirt-Neustart setzt die Uhr nicht zurück — positiv gemeint, aber der Plan definiert nirgends, **ob die Ausfallzeit zur 72-h-Spanne zählt oder die Uhr anhält**. Konsequenz: Eine Maschine mit täglichem Windows-Update-Reboot (oder mehrstündigem Sleep) durchläuft die 72 h in reiner Wandzeit, während die Anwendung kumulativ viele Stunden down war — der Nachweis „ununterbrochener Abruf ohne manuellen Eingriff" (AK-16) wäre formal erfüllt und faktisch hohl. Der 36h-Blackout war genau ein langer unsichtbarer Stillstand; ein Gatter, das kumuliert 20 % Stillstand durchwinkt, beweist nicht das, wofür es erfunden wurde.

**Nachplanungsanweisung:** Zwei Regeln ergänzen: (a) Die Gatter-Uhr **pausiert** während K4-Unterbrechungen (bzw. die Endzeit verschiebt sich um die Ausfalldauer — Betriebstagebuch-Zeitmarken machen das maschinell auswertbar); (b) zusätzlich eine kumulative Verfügbarkeits-Untergrenze je Gatter (Vorschlag Annahme: ≥ 95 % der Wandzeit im funktionierenden Betrieb), deren Unterschreitung das Gatter unabhängig von der sauberen Wiederanlauf-Behandlung scheitern lässt. Die saubere Wiederanlauf-Behandlung bleibt positiver Härtungsnachweis — aber sie ersetzt keine Betriebszeit.

### N2 — MITTEL: Ingestions-Blindheit bleibt — die Totalebenen-Überwachung hat am blackout-erzeugenden Glied keine Quelle

Der begründende Ausfall 11.1.1/11.1.2 war: **serverseitige Ingestion tot bei funktionierendem Pull-Endpunkt**. Die neue Totalebenen-Überwachung (Pull-Herzschlag, „zuletzt Ereignis eingegangen") kann diesen Fall strukturell nicht von „es ist einfach nichts passiert" unterscheiden: Der Pull-Herzschlag beweist nur, dass der Pull-Endpunkt antwortet — nicht, dass Webhooks eingehen. Der einzige im Plan vorhandene Detektor ist der Wahrheitsabgleich, dessen Toleranzfenster 6–24 h beträgt — die Entdeckungslatenz eines erneuten serverseitigen Ingestion-Blackouts liegt damit bei **bis zu einem Tag und mehr**, also in derselben Größenordnung wie der 36h-Blackout, den das Projekt abschaffen will. Der Plan behauptet implizit (Risikoregister Zeile 1: „Gatter weist nach, dass kein Glied unbeobachtet ist"), die Kette sei lückenlos beobachtet — am Ingestion-Glied stimmt das nicht. Zusätzlich versperrt die (sonst löbliche) Selbstbeschränkung „einziger serverseitiger Eingriff" den naheliegenden Ausweg eines serverseitigen Ingestion-Herzschlags.

**Nachplanungsanweisung:** Einen der beiden Wege mit dem Nutzer festlegen: (a) **Kanarien-Ereignisse** — synthetische End-to-end-Sonden (z. B. automatisiert erzeugter Kommentar an einem Test-Issue im Sample-Calculator in definierter Kadenz), deren Eingang in der eigenen V2-Verarbeitung die gesamte Kette inklusive Ingestion beprobt; liegt vollständig im vorhandenen Instrumentarium und erfordert keinen Server-Eingriff — oder (b) den Server-Eingriffskatalog ehrlich um einen minimalen Ingestion-Status-Endpunkt erweitern (zweite additive Kleinigkeit, gleiche Deployment-Disziplin). Variante (a) ist vorzugsfähig, weil sie das tatsächliche Nutzerszenario (Ende-zu-Ende) misst statt einer Komponentenbehauptung. Ohne eine der beiden Maßnahmen muss das Risikoregister die Ingestions-Blindheit als offenes Restrisiko führen statt „kein Glied unbeobachtet" zu behaupten.

### N3 — NIEDRIG: Nutzdaten-Exportartefakt unspezifiziert — serverseitige Rohbelege sind trunkiert

Code-Befund: Die durable gespeicherten Webhook-Rohpayloads werden serverseitig auf **256 KiB trunkiert** (`GitHubWebhookPayloadLimits.TruncateForStorage`, `MaximumRawPayloadBytes = 256 KiB`); die vollständige Transformation ins generische Ereignismodell erfolgt dagegen **vor** der Trunkierung — das vollinhaltliche durable Artefakt ist das `EventJson` der Work-Order-Zeilen, nicht der Rohbeleg. Schritt 0b sagt „SQLite-Rohbelege-Export ist der naheliegende Weg", ohne das Artefakt festzulegen. Bei Replay trunkierter Payloads in die lokale IIS-Instanz divergieren für übergroße Ereignisse zusätzlich inhaltsabhängige Schlüssel (EventKeys sind inhalts-/versionsbewusst) zwischen Simulations- und Produktivwelt — selten, aber genau die Art stiller Divergenz, die Dedupe-Nachweise verfälscht.

**Nachplanungsanweisung:** In 0b das Exportartefakt festlegen: primär Work-Order-`EventJson` (vollinhaltlich, bereits das verarbeitete Vertragsformat) oder Rohpayload mit dokumentierter Trunkierungsmarkierung; die Trunkierungsgrenze ist im Simulationshandbuch zu benennen, übergroße Nutzdatensätze sind als solche kenntlich zu exportieren.

### N4 — NIEDRIG: Schicht-b-Dauerbetrieb ohne definierte Lastquelle

Das b-Gatter verlangt „72 h Session-Start-Dauerbetrieb" — aber in Schicht b existiert noch keine Ereignis-Filterung/Zustellung (die kommt erst in c). Was treibt 72 Stunden lang kontinuierlich Session-Starts an? Ohne definierte Lastquelle (synthetischer Start-Takt? rohe Ereignisflut ungefiltert? periodischer Probeauftrag?) ist der Dauerbetrieb formal messbar und faktisch inhaltsleer oder vom Implementierer frei interpretierbar.

**Nachplanungsanweisung:** Im b-Gatter die Lastquelle benennen (naheliegend: die seit Schicht a durable eingehenden Ereignisse als roher, ungefilterter Startauslöser in definierter Kadenz, oder ein expliziter synthetischer Startgenerator mit dokumentierter Frequenz) — samt dem, was in diesem Stadium eine gestartete Session ohne Filterebene tun soll (Idle-Haltung als Nachweisgegenstand ist legitim, muss aber benannt sein).

### N5 — NIEDRIG: Der „mildernde Faktor" der erbenden Uhren ist durch die K1-Kaskade teilweise illusorisch

Abschnitt 1 stellt die weiterlaufenden Uhren abgeschlossener Schichten als Milderung der Gesamtdauer dar. Gleichzeitig definiert V8/K1 den Reset einer Ebene **„und aller höheren, deren laufender Nachweis auf dieser Ebene aufbaut"** — und da jede höhere Ebene auf allen unteren aufbaut, resettet ein einziger K1-Fix in einer unteren Ebene während eines hohen Gatters faktisch die ganze laufende Kette. Die Strenge ist methodisch vertretbar, aber die Einordnung in Abschnitt 1 verkauft die Milderung optimistischer, als sie unter Kaskadenbedingungen real ist; die Patch-Bündelung mildert nur die Häufigkeit, nicht die Schlagweite.

**Nachplanungsanweisung:** Keine Regeländerung nötig, aber die Abschnitt-1-Formulierung um den Kaskadenhinweis ergänzen (Milderung gilt nur für K3-Pfade/unveränderte Ebenen — bei K1 in unteren Ebenen während hoher Gatter ist der Reset total), damit die Dauer-Erwartung nicht erneut geschönt wird.

### N6 — NIEDRIG: Restpunkte Wahrheitsabgleich und Betriebsrealität

- Die 0c-Spezifikation benennt Endpunkt-Familien, aber nicht das **Enumerationsverfahren** (Issue-Events-/Timeline-APIs sind pro-Issue — der Abgleich muss erst die im Fenster berührten Issues/PRs enumerieren; für den Sample-Calculator-Scope billig, für den vollen produktiven Installationsstrom rate-limit-relevant) und nicht den **fachlichen Scope** des Abgleichs (nur Sample-Calculator oder alle Installationen?). Da die Spezifikation selbst 0c-Liefergegenstand mit Mini-Abnahme ist, ist das akzeptabel — sofern diese zwei Punkte in der 0c-Abnahme ausdrücklich verlangt werden.
- **Kostenblindheit echte-Devin-Stufen:** b verlangt mindestens 48 h durchgehend echte Devin-Sessions, h 72 h Realbetrieb — Devin verbraucht nutzerseitiges Kontingent/Geld je Aktion. Der Plan adressiert die Kostenfrage der mehrtägigen Dauerbelegung einer echten Devin-Session nirgends; das ist eine Nutzerfrage und sollte vor dem b-Gatter eine sein.
- K2 verbleibt agentenselbstklassifiziert (Begründungspflicht mildert); zusätzlich unklassifiziert sind **Änderungen an der Nachweisinfrastruktur selbst** (Betriebstagebuch, Herzschlaglogik, Abgleichswerkzeug) — sie fallen formal unter K2, sind aber das Messinstrument: Ein Format-/Logikwechsel mitten im Gatter entwertet die Vergleichbarkeit des Belegstrangs. Empfehlung: eigenständige Einordnungsregel (Messinstrumenten-Änderung = K1 der beobachteten Ebene oder zumindest versionsmarkierter Belegstrang-Bruch im Register).

## Für solide befundene Nachplanungen (über die Erstrunden-Forderungen hinaus verifiziert)

1. **V7 ist keine Papierlösung** — die Generizität des Server-Fanouts/Reconciliation/Watermark-Apparats ist im Code verifiziert (s. o.); die Erweiterung ist tatsächlich klein und additiv, und die horizontbasierte „keine Historie"-Regel existiert bereits als Mechanismus.
2. **Die K1–K4-Tabelle selbst** ist in ihrer Grundstruktur die beste Stelle des nachgeplanten Plans: Komponenten als Ebenen statt Dateien, Verhaltenswirksamkeit statt Berührung, K3-Eigenschafts-Nachweis statt Strafzeit, Begründungspflicht und Register-Prüfbarkeit der Klassifikation selbst (Registerpunkt 5).
3. **Ehrlichkeitskultur konsistent fortgeschrieben:** Falsche Erstfassungen werden im Plan ausdrücklich als falsch markiert statt still ersetzt („war falsch und ist hiermit ersetzt"), statistische Unschärfe in h wird als solche benannt statt als Mangel oder als Erfolg.
4. **Live-Test-Deaktivierung vor h** ist nach der V7-Verifikation tatsächlich konsistent — der Erstrunden-Einwand entfällt ersatzlos.
5. **0c-Mini-Abnahme enthält eine Wirt-Neustart-Probe bereits am Gerüst** — die Wiederanlauf-Dauerhaftigkeit wird erprobt, bevor irgendetwas davon abhängt.

## Hinweise zur Einordnung

- Die beiden mittleren Befunde N1/N2 sind keine Architekturfehler, sondern Mess- und Nachweispräzisierungen — sie lassen sich ohne Umbau in einer einzigen kleinen Nachplanungsrunde schließen. N2 berührt allerdings den Kern des Projektversprechens (36h-Blackout nie wieder) und sollte nicht als Kosmetik abgetan werden.
- Erst nach Schließung von N1–N4 (N5/N6 als Dokumentations- bzw. Klärungspunkte) ist der Plan aus Prüfersicht vollständig.

---

# Dritte Prüfrunde (2026-12-26, fokussiert auf N1–N6-Nacharbeit)

Geprüft: ausschließlich die neuen/geänderten Passagen in `plan-neuorientierung.md` (pausierende Uhr/Verfügbarkeitsuntergrenze in V8, Kanarien-Sonden in Schicht a, Trunkierungsfestlegung in 0b, Lastquellen-Regel in Abschnitt 3 und Schicht b, K1-Kaskaden-Einordnung in Abschnitt 1) sowie die `requirement.md`-Fortschreibungen (AK-16, neue offene Frage 11.7.6).

## Ergebnis

**Status: Plan vollständig**

Alle sechs Punkte der zweiten Runde sind inhaltlich geschlossen; die Nacharbeit hat keine neuen nennenswerten Schlupflöcher erzeugt. Die verbliebenen Anmerkungen unten sind betriebliche Feinheiten, die in der Lifecycle-Phase geklärt werden können — sie begründen keine weitere Prüfrunde.

## Einzelprüfung der Nacharbeit

1. **Pausierende Uhr + 95-%-Untergrenze (N1) — geschlossen, konsistent.** Die Zwei-Regel-Architektur ist logisch sauber komplementär: Die pausierende Uhr garantiert 72 h *tatsächliche* Betriebszeit (Wirt-Ausfallzeiten zählen nicht, maschinell aus Betriebstagebuch-Lücken auswertbar), die Verfügbarkeitsuntergrenze verhindert den verbleibenden Missbrauchsfall (pathologisch instabile Maschine, die die 72 h zwar irgendwann ansammelt, aber dauernd ausfällt). Wichtig korrekt: Die Pause gilt nur für *externe* Wirt-Unterbrechungen — Anwendungsabstürze sind Nachweisgegenstand und pausieren nicht, zählen aber in die Verfügbarkeit. Einzige verbliebene Weichheit: „gilt als nicht bestanden **bzw.** verlängert sich" lässt offen, welche der beiden Konsequenzen wann gilt — als Gate-Vereinbarungsdetail akzeptabel, kein Schlupfloch, weil beide Richtungen die Verwässerung verhindern.
2. **Kanarien-Sonden (N2) — geschlossen, technisch durchdacht.** Die Selbstauslösungs-Begründung (ein externer Auslöser verschiebt die Überwachungsfrage nur) ist schlüssig; die Sonde misst das echte Nutzerszenario statt einer Komponentenbehauptung; kein Server-Eingriff nötig. Filterbarkeit ist korrekt positioniert: maschinell eindeutiges Kennzeichen, Verbuchen als Sonde, niemals orchestriert, herausgefiltert *nach* dem Pull — die Messstrecke Ingestion→Pull bleibt vollständig beprobt, die Verarbeitungspipeline darüber wird ohnehin durch die orchestrierten Selbstlauf-Ereignisse der Lastquellen-Regel getestet. Besonders stark: Der Gatter-Nachweis verlangt die *provozierte* Auslösung des Ausbleib-Alarms — die Alarmierung selbst wird bewiesen statt behauptet. Ehrliche Restanmerkung (kein Mangel, inhärent): Stirbt die Anwendung total, feuert weder Sonde noch Alarm — die Erkennung ruht dann auf den „zuletzt gesund"-Zeitstempeln und deren forensischer Auswertung; ein perfekter Dead-Man-Schalter ist ohne externe Watchdog-Instanz prinzipiell unmöglich, und der Plan behauptet das auch nicht mehr.
3. **Trunkierungsfestlegung (N3) — geschlossen.** Primärartefakt `EventJson` ist die richtige Wahl (vollinhaltlich, ohnehin Vertragsformat); Trunkierungsflag-Mitführung, dokumentierte 256-KiB-Simulationsgrenze und die ehrliche Einordnung betroffener Ereignistypen (große Pushes) sind genau die geforderte Transparenz; die Verträglichkeitsbegründung über den ereignisidentitätsbasierten Abgleich ist stichhaltig.
4. **Lastquellen-Regel (N4) — geschlossen.** Generisch für alle Gatter verbindlich (produktiver Strom *plus* gesteuerte Selbstläufe mit Mindestereigniszahl/-vielfalt), und der kritische Schicht-b-Sonderfall ist sauber gelöst: benannter synthetischer Startgenerator, rohe reale Ereignisse als Startauslöser, und — entscheidend — ausdrücklich benannte *Idle-Haltung* als Nachweisgegenstand statt vorgeblicher Verarbeitungskorrektheit. „Leerer Dauerbetrieb gilt nicht als nachgewiesen" ist jetzt operational scharf.
5. **requirement.md-Fortschreibungen — sauber.** AK-16 ist transparent als Planpräzisierung nachgetragen gekennzeichnet und widerspricht der ursprünglichen Formulierung nicht, sondern operationalisiert sie (pausieren statt zurücksetzen bei beherrschtem Wiederanlauf ist die konsistente Verschärfung); die neue offene Frage 11.7.6 (Devin-Kosten) ist korrekt als Nutzerentscheidung ohne Agenten-Annahme eingeordnet, terminlich scharf verortet (vor dem b-Gatter) und konfliktfrei zu den übrigen 11.7-Punkten.
6. **N5/N6-Nebenpunkte — geschlossen bzw. korrekt offen gehalten.** Die K1-Kaskaden-Grenze steht jetzt ausdrücklich in Abschnitt 1 neben der Milderungsbehauptung — die Dauerprojektion ist nicht mehr geschönt. Enumerationsverfahren/Scope des Wahrheitsabgleichs sind als 0c-Abnahmegegenstand ausreichend verortet; die Messinstrumenten-Einordnung ist implizit über die K1-Verhaltenswirksamkeit abgedeckt (eine änderung am Belegstrang, die Zeitmarken/Formate verändert, ist verhaltenswirksam an der Nachweisbildung — akzeptable Lesart, im Register nachprüfbar).

## Verbliebene Anmerkungen (nicht sperrend, Lifecycle-gegenstände)

- Kanarien-Kommentare sind reale GitHub-Ereignisse und werden daher auch vom *alten* Smart-Stream gesehen, solange die alte Orchestrierung parallel läuft — ob sie dort Verarbeitungslärm erzeugen, hängt vom Per-Projekt-Schalter des Test-Repositorys ab; die Gate-Vorbereitung von Schicht a sollte den Schalter-Zustand des Test-Repositorys in der alten Welt festhalten (eine Zeile Konfigurationsvermerk, kein Architekturpunkt).
- Die stündliche Kanarien-Kadenz erzeugt ~24 Kommentare/Tag am Dauer-Test-Issue — über ein 2,5–4-monatiges Projekt ein vierstelliger Kommentarbestand in einem Issue; Lösch-/Archivierkonzept oder Rotations-Issues sind eine Kleinigkeit der 0b/0c-Lifecycle-Planung.
- Die „Nutzerinteraktion am Arbeitsplatz" in der K4-Beispielliste ist keine Wirt-Ausfallzeit im Sinne der Pausenregel (Reboot/Sleep/Netz) — im Zweifel in der ersten Gate-Vereinbarung präzisieren, welche Unterbrechungsarten pausieren dürfen; die Begründungspflicht im Register deckt das bereits weitgehend ab.

## Schlussbemerkung der Prüfung

Nach drei Runden liegt ein Plan vor, der seine eigenen Nachweise ernst nimmt: Er misst sich an Betriebszeit statt Testgrün, deklariert seine Blindstellen ehrlich (Erkennungsgüte, Tombstones, Trunkierung, Kaskade), macht seine Messinstrumente selbst zum Nachweisgegenstand (provozierter Kanarien-Alarm) und hat jede der drei Prüfrunden ohne Abwehrhaltung in Substanz umgesetzt. Aus Prüfersicht gibt es keine begründete weitere Sperre: Der Plan kann in Schritt 0 gehen.
