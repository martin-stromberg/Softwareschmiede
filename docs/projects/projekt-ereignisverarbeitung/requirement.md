# Anforderungen: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-20
Quelle: Nutzeranforderung vom 2026-12-20 (wörtlich zitiert, siehe Abschnitt 10)

Hinweis zur Lesart: Aussagen, die sich unmittelbar auf Nutzeräußerungen stützen, sind als **Vorgabe** gekennzeichnet. Ergänzende Interpretationen sind als **Annahme** ausgewiesen und bedürfen der Bestätigung.

---

## 1. Ziel

**Vorgabe:** Die Ereignisverarbeitung der Softwareschmiede — vom Eintreffen der Ereignismeldungen im Status-Server über deren Zwischenspeicherung und Abruf durch die WPF-Anwendung bis zur automatisierten Aufgabenumsetzung durch die smarte Orchestrierung — soll zuverlässig funktionieren. Der Nachweis erfolgt End-to-End: Eine Beispielaufgabe wird auf diesem Weg automatisiert umgesetzt und endet in einem Pull Request mit Pre-Release.

**Vorgabe:** Das Projekt wird unabhängig von der Neubeginn-Vision (Issue #583, ACP-zentrischer Neubeginn) vollwertig gebaut; die ursprünglichen sechs Ziele gelten in beiden Zukünften als Kerninfrastruktur.

## 2. Fachliche Anforderungen

Die Anforderungen FA-1 bis FA-6 entsprechen eins zu eins den sechs nummerierten Zielen des Nutzers; FA-7, FA-8 und FA-9 sind spätere Nutzerergänzungen vom selben Tag.

### FA-1: Zuverlässiger Eingang und Zwischenspeicherung im Status-Server

**Vorgabe:** Die Ereignismeldungen müssen in der Status-Anwendung zuverlässig ankommen und zwischengespeichert werden.

### FA-2: Zuverlässiger Abruf durch die WPF-Anwendung

**Vorgabe:** Die Ereignismeldungen müssen zuverlässig von der WPF-Anwendung abgerufen werden.

### FA-3: Korrekte Projektzuordnung

**Vorgabe:** Die Zuordnung der Ereignismeldungen zum Projekt muss richtig funktionieren.

### FA-4: Generische Anweisung mit Skill-Verweis

**Vorgabe:** Die Anweisung (an den Worker/die Orchestrierung) muss generisch sein. Die Ergänzungen des Nutzers verweisen auf einen neuen Skill, der den Umgang mit den Events erklärt.

**Klarstellung (2026-12-20, Nutzer, wörtlich):** „Das war nur eine Erklärung, wie ich die Anwendung nutzen möchte. Ich erstelle einen Skill in meinem Benutzerverzeichnis. In den Einstellungen gebe ich dann wie bereits umgesetzt einen Ergänzungsprompt an, in welchem ich auf den Skill verweise." — Der Skill ist eine Datei **im Benutzerverzeichnis des Nutzers**; die Anwendung soll **kein** eigenes Skill-Authoring/-Management als Produktfeature bauen. **Präzisierung durch FA-9 (2026-12-20):** Die Erstellung des Skill-Inhalts erfolgt im Projektsschritt 8 durch den Projektagenten auf Basis eines Nutzerinterviews — die Ablage bleibt das Benutzerverzeichnis, die Hoheit über den Inhalt bleibt beim Nutzer. Die Anwendung muss stattdessen sicherstellen, dass (a) der konfigurierte Ergänzungsprompt (mit dem Skill-Verweis) im smarten Orchestrierungspfad tatsächlich wirksam wird und (b) die Agenten-Sessions den Skill im Benutzerverzeichnis entdecken bzw. nutzen können.

Die vom Nutzer genannten Event-Behandlungsweisen sind:

- Issue-Neuanlage => Aufbereitung
- Issue-Zuweisung => Aufgabe umsetzen mit PR
- Issue-Beendigung => Aufgabe schließen

### FA-5: Zusammengefasste Meldung aller vorliegenden Ereignisse

**Vorgabe:** Alle vorliegenden Ereignismeldungen müssen zusammengefasst gemeldet werden (statt einzeln/verstreut).

**Klarstellung (2026-12-20, Nutzer):** „Zusammengefasst gemeldet" bezieht sich ausschließlich auf das **Orchestrierer-Batching** — alle anstehenden Ereignisse erreichen den Orchestrierer gesammelt in einer Meldung statt einzeln. Eine zusätzliche Anwendersicht in der UI ist **nicht** gefordert.

### FA-6: End-to-End-Nachweis an einer Beispielaufgabe

**Vorgabe:** Eine Beispielaufgabe muss auf diese Weise automatisiert umgesetzt worden sein und in einem Pull Request mit Pre-Release geendet haben.

**Klarstellung (2026-12-20, Nutzer):** Die Beispielaufgabe wird im neu erstellten Repository **„Sample-Calculator"** (Taschenrechner) umgesetzt. Ein staging-Branch fehlt dort noch und ist einzurichten; Test-Issues dürfen nach Belieben erstellt werden.

### FA-7: Per-Projekt-Schalter für die smarte Orchestrierung

**Vorgabe (2026-12-20, Nutzer):** „Sinnvollerweise bekommen die Projekte/Repositories einen Schalter zum Aktivieren/Deaktivieren der smarten Orchestrierung, so dass bei den Tests nur dieses Repo verarbeitet wird." — Die smarte Orchestrierung muss pro Projekt/Repository einzeln aktivier- und deaktivierbar sein; deaktivierte Projekte werden nicht verarbeitet.

### FA-8: Modernisierter UI/UX-Redesign der Orchestrierungs-Oberflächen (Stitch)

**Vorgabe (2026-12-20, Nutzer):** „schau mal, dass du die entwickelten uis von stitch nochmal modern gestalten lässt und mit einfacher ux. entscheide selbst, wann dieses design entsprechend umzusetzen ist" — präzisiert: „ich dachte eher daran, dass dies ein neuer projektschritt ist". Die im Zusammenhang der smarten Orchestrierung entstandenen Oberflächen der WPF-Anwendung sollen mit Google Stitch als modernes Redesign mit einfacher UX entworfen und anschließend umgesetzt werden. Die Position in der Schrittfolge bestimmt der Projektleiter.

**Randbedingung:** Der Entwurf darf nur Features/Daten enthalten, die existieren oder im Plan vorgesehen sind — keine erfundenen Extras.

### FA-9: Erstellung des Event-Behandlungs-Skills im Nutzerinterview

**Vorgabe (2026-12-20, Nutzer, wörtlich):** „und am ende brauchen wir noch die erstellung eines skills. in dem projektschritt wirst du mit mir ein interview führen müssen, um zu ermitteln, was der skill enthalten soll." — Der in FA-4 referenzierte Skill (Umgang mit den Events: Issue-Neuanlage ⇒ Aufbereitung, Issue-Zuweisung ⇒ Umsetzung mit PR, Issue-Beendigung ⇒ Aufgabe schließen) wird in einem eigenen Projektsschritt erstellt. Die Inhaltsermittlung erfolgt zwingend durch ein **Interview mit dem Nutzer** — der Skill ist Nutzerhoheit, das Interview ist nicht durch Agenten-Ableitung ersetzbar. Ablage im Benutzerverzeichnis des Nutzers (siehe FA-4-Klarstellung).

**Positionsbegründung (Projektleiter):** Der Schritt liegt am Ende der funktionalen Kette, aber **vor** dem End-to-End-Nachweis, weil der produktive Ablauf des Nachweises den Skill über den Ergänzungsprompt referenziert — ohne ihn ist der Nachweis nicht im Zielbild führbar.

## 3. Verbindliche Designfestlegungen

**Vorgabe (wörtlich, 2026-12-20):** „Die Systemprompts sollen generisch sein. Sie sollen keine Anweisungen enthalten, wie mit den Ereignissen umzugehen ist. Nur die Interaktion mit der Hostanwendung muss beschrieben werden. In dem vom Anwender eingerichteten Prompt sollen dann die Verhaltensweisen im Umgang mit den Ereignissen erklärt werden. Ohne das Regelwerk des Anwenders wird eine Bearbeitung nicht funktionieren."

Daraus ergeben sich folgende verbindliche Festlegungen:

- **DF-1:** Systemprompts sind generisch und enthalten **keine** Anweisungen zum Umgang mit Ereignissen.
- **DF-2:** Systemprompts beschreiben ausschließlich die Interaktion mit der Hostanwendung.
- **DF-3:** Das Verhalten im Umgang mit Ereignissen wird ausschließlich im vom Anwender eingerichteten Prompt (bzw. dem in FA-4 genannten Skill) erklärt.
- **DF-4:** Ohne das Regelwerk des Anwenders ist keine funktionierende Bearbeitung vorgesehen — das System zielt nicht darauf ab, ohne anwenderseitige Regelwerke sinnvoll zu arbeiten.

## 4. Betroffene Bereiche

**Annahme** (abgeleitet aus den Anforderungen und dem diagnostischen Kontext, nicht eigenständig vom Nutzer spezifiziert):

- **Status-Server** (Annahme): Eingang, Persistenz/Zwischenspeicherung und Bereitstellung der Ereignismeldungen (FA-1); hierzu zählt der diagnostisch belegte Fanout-/Consumer-Mechanismus.
- **WPF-Anwendung** (Vorgabe, da explizit in FA-2 genannt): Abruf der Ereignismeldungen.
- **Orchestrierung** (Annahme): Verarbeitung der Ereignisse, Aufgabenstart, Plugin-Auswahl, Zuordnung zum Projekt (FA-3).
- **Prompt-System** (Vorgabe, ergibt sich aus FA-4 und Abschnitt 3): Systemprompts, anwendereigene Prompts, Prompt-Anhänge.
- **Skills** (Vorgabe, explizit in FA-4 genannt): Neuer Skill, der den Umgang mit Events erklärt.

## 5. Abläufe

**Vorgabe:** Die vom Nutzer genannten Event-Behandlungsabläufe (Bestandteil von FA-4, im neuen Skill zu erklären):

1. **Issue-Neuanlage** => das Issue wird aufbereitet.
2. **Issue-Zuweisung** => die Aufgabe wird umgesetzt, Ergebnis ist ein Pull Request.
3. **Issue-Beendigung** => die Aufgabe wird geschlossen.

**Annahme:** Der Gesamtablauf entspricht der bereits diagnostisch beobachteten Grundkette: Webhook → Status-Server → Zwischenspeicherung/Stream → Abruf durch die WPF-Anwendung → Orchestrierungs-Host → Worker-Session (ACP) → automatisierte Umsetzung → PR mit Pre-Release. Diese Kette ist aus dem Kontext abgeleitet und nicht als eigenständige Nutzervorgabe formuliert.

## 6. Konfiguration

**Vorgabe:** Das Verhalten im Umgang mit Ereignissen ist nicht fest verdrahtet, sondern wird über den vom Anwender eingerichteten Prompt (und den in FA-4 genannten Skill) gesteuert (siehe Abschnitt 3, DF-3/DF-4). Die Anweisung selbst ist generisch (FA-4).

**Vorgabe (aus Kontext):** Es existieren konfigurierbare SCM-Prompt-Anhänge (`scm.prompt.append.general/issue/issuecomment/pr/prcomment`).

**Klarstellung (2026-12-20, Nutzer):** Für die Prompt-Anhänge gilt „**nur kennzeichnen**": keine Migration der Inhalte, aber eine ehrliche Kennzeichnung in der UI, dass sie ausschließlich im klassischen Modus wirken — nie wieder stiller Wirkungsverlust im smarten Modus.

**Annahme:** Darüber hinaus wurden keine Konfigurierbarkeitsanforderungen genannt; konkrete Konfigurationsmechanismen (Ablageort, Format, Mehrfachprofile etc.) sind nicht spezifiziert.

## 7. Akzeptanzkriterien

Aus den Zielen abgeleitet (**Vorgabe** in der Zuordnung, Formulierung als Kriterium ist **Annahme** in der jeweils konkreten Messbarkeit):

1. **AK-1 (aus FA-1):** Ereignismeldungen kommen nachweislich im Status-Server an und werden dort zwischengespeichert — ohne stillen Verlust.
2. **AK-2 (aus FA-2):** Die WPF-Anwendung ruft die im Status-Server vorliegenden Ereignismeldungen zuverlässig ab.
3. **AK-3 (aus FA-3):** Ereignismeldungen werden dem richtigen Projekt zugeordnet.
4. **AK-4 (aus FA-4 + Abschnitt 3):** Die Anweisung ist generisch; der Umgang mit den drei Event-Arten (Neuanlage, Zuweisung, Beendigung) ist über den neuen Skill bzw. den anwendereigenen Prompt erklärt und wird in der Praxis befolgt; Systemprompts enthalten keine Ereignis-Behandlungsanweisungen.
5. **AK-5 (aus FA-5):** Liegen mehrere Ereignismeldungen vor, werden sie zusammengefasst gemeldet.
6. **AK-6 (aus FA-6, End-to-End-Nachweis):** Eine Beispielaufgabe wird vollständig automatisiert über die Kette Webhook → Status-Server → Abruf → Orchestrierung → Worker umgesetzt; der Nachweis gilt als erbracht, wenn die Aufgabe in einem Pull Request mit Pre-Release endet.
7. **AK-7 (aus FA-8):** Die Orchestrierungs-Oberflächen der WPF-Anwendung sind nach einem mit Google Stitch entworfenen, vom Nutzer abgenommenen modernen Redesign mit einfacher UX umgesetzt.
8. **AK-8 (aus FA-9):** Der Event-Behandlungs-Skill ist im Nutzerinterview ermittelt, erstellt und vom Nutzer abgenommen; er liegt im Benutzerverzeichnis des Nutzers und ist mit der Orchestrierer-Skill-Brücke kompatibel.

## 8. Explizite Nicht-Ziele

**Vorgabe (aus Nutzeräußerung):** UI/UX-Mängel („neue Funktionalitäten […] einfach nur eingefügt […] ohne dass die UX in Ordnung ist") sind **vorerst zweitrangig** — sie bestimmen nicht die funktionale Schrittfolge. **Präzisierung (2026-12-20):** Mit FA-8 wird der moderne Redesign der Orchestrierungs-Oberflächen dennoch als eigener, spät positionierter Projektsschritt Bestandteil des Projekts; nicht eingeschlossen bleibt ein genereller UI/UX-Umbau der übrigen Anwendung.

**Vorgabe:** Das Projekt ist kein Vorprojekt der Neubeginn-Vision (Issue #583) und hängt nicht von ihr ab; es wird unabhängig davon vollwertig gebaut.

**Annahme:** Weitere Nicht-Ziele wurden vom Nutzer nicht genannt; insbesondere ist nicht entschieden, ob die diagnostischen Einzelbefunde (z. B. SQLite-Locking, SignalR-Reconnect-Flut) als eigenständige Arbeitspakete dieses Projekts oder als separate Issues behandelt werden.

## 9. Offene Fragen

**Stand 2026-12-20: geklärt.** Die ursprünglich offenen Fragen wurden in der Klärungsrunde mit dem Nutzer beantwortet:

1. **#586/#587:** werden als Anforderungsinput der entsprechenden Entwicklungsschritte im Projekt behandelt (keine Parallelspuren) — Projektleiter-Ableitung aus den sechs Zielen; die Defekte stehen den Zielen unmittelbar im Weg.
2. **Prompt-Anhänge:** „nur kennzeichnen" (siehe Abschnitt 6) — keine Migration, ehrliche UI-Kennzeichnung „nur klassischer Modus".
3. **„Zusammengefasst gemeldet":** nur Orchestrierer-Batching (siehe FA-5).
4. **„Zuverlässig":** keine quantitativen Latenzgarantien; operationalisiert als kein lautloser Ereignisverlust + jede dauerhafte Unterbrechung heilt automatisch oder meldet konkret und handlungsleitend an den Anwender (vom Nutzer nicht widersprochen bei der Klärung).
5. **Projektzuordnung:** Kriterium bleibt die bestehende Repository-Identität; ergänzt wird die Sichtbarkeit nicht zuordenbarer Ereignisse (vom Nutzer nicht widersprochen bei der Klärung).
6. **Beispielaufgabe:** Repository „Sample-Calculator" (siehe FA-6); „Pre-Release" = der PR wird nach Merge in den staging-Branch Bestandteil eines staging-basierten Pre-Releases (Staging-Workflow).
7. **Skill:** vom Nutzer selbst im Benutzerverzeichnis erstellt (siehe FA-4-Klarstellung); die Anwendung muss Ergänzungsprompt-Wirksamkeit und Skill-Entdeckbarkeit in den Agenten-Sessions sicherstellen.

## 10. Kontext und Befundlage

Die folgenden diagnostischen Vorbefunde vom 2026-12-20 entstanden bei der ersten produktiven Erprobung der smarten Orchestrierung. Sie **motivieren** diese Anforderung, sind aber **keine eigenständigen Anforderungen** und erweitern den Scope nicht.

### 10.1 Nutzerbewertung (wörtlich)

„Ich bin unzufrieden. Mit all den Unzulänglichkeiten, die nach und nach festgestellt werden, wirkt die Anwendung komplett durcheinander und unbrauchbar. Weder werden die Anweisungen zuverlässig weitergegeben, noch kann ich Aufgaben in meinen Repositories auf klassische Weise umsetzen und Fehlerbehebungen vornehmen. Dass die neuen Funktionalitäten in der UI einfach nur eingefügt wurden, wo immer es gerade passte ohne dass die UX in Ordnung ist, ist zwar vorerst zweitrangig, unterstreicht aber den Eindruck, dass wir hier keine gute Umsetzung haben."

„Dass Devin den Start wegen eines falschen Protokolls nicht hinbekommen hat, hat von Anfang an einen Schatten auf die smarte Orchestrierung geworfen."

### 10.2 Diagnostische Einzelbefunde

1. **#586 (offen) — Pull permanent abgelehnt, Erfolg dennoch gemeldet:** Der Smart-Orchestration-Pull wurde vom Status-Server permanent abgelehnt, weil der Relay-Token als „Classic"-Consumer registriert war (serverseitiges Fail-Closed). Die Aktivierung meldete dennoch Erfolg — die Orchestrierung war funktional tot ohne verwertbare Fehlermeldung. Zusatzbefund: Ereignisse werden serverseitig per Fanout nur in die Streams der zum Ereigniszeitpunkt existierenden Token-Consumer-Arten verteilt (`ListEnabledConsumerKindsAsync`); ein Assignment vor der Token-Umstellung war im Smart-Stream unsichtbar und verwaist — Ereignisverlust ohne Fehlermeldung.
2. **#587 (offen) — Plugin-Auswahl aktivierungs- und projektblind:** Der automatische Aufgabenstart der Orchestrierung wählte das Entwicklungs-Plugin aktivierungs- und projektblind: Projekt-Default (Devin) ignoriert, Deaktivierung von Copilot ignoriert, Fallback-Sortierung im Code bevorzugt explizit Copilot (`GetAiFallbackSortKey`). Der korrekte Resolver `ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync` existiert, wird aber nur im klassischen Pfad genutzt.
3. **Prompt-Anhänge wirkungslos:** Die fünf konfigurierbaren SCM-Prompt-Anhänge (`scm.prompt.append.general/issue/issuecomment/pr/prcomment`) greifen nur im klassischen Pfad (`ScmEventOrchestrator`/`ScmPromptAppendix`). Im Orchestrierungspfad formuliert der Orchestrierer (ein LLM) die Worker-Prompts selbst; `send_prompt` reicht Text wörtlich durch — die Anhänge verlieren vollständig ihre Wirkung, ohne dass jemand davon erfährt. (Issue #588 war dafür angelegt und auf Nutzerwunsch wieder geschlossen worden — Befund bleibt dokumentiert.)
4. **Orchestrator-Crash ohne automatische Wiederbelebung:** Die Orchestrierungs-Session starb an `SQLite Error 5: database is locked`; das Log kündigte „kontrollierter Neustart" an, der nie erfolgte. Erst ein neues externes Ereignis (Reassignment) weckte den Host — die Wiederbelebung ist ereignisgetriggert, nicht automatisch. Folge: Eine bereits laufende Worker-ACP-Session erhielt über 19 Minuten keinen einzigen Prompt.
5. **SQLite-Schreibkonkurrenz endogen:** Wiederholte `database is locked`-Fehler auch ohne externe Zugriffe.
6. **Remote-Übersicht SignalR-Reconnect-Flut:** Zeitweise ca. 50 Verbindungsversuche pro Sekunde, fehlgeschlagene Snapshot-Pushes in Hot-Loops, ca. 100 MB Logvolumen pro Tag.
7. **Protokoll-Bypass (Erstbefund, in #584 kommentiert):** Ein Agent umging das Austauschprotokoll und schrieb selbst per `gh` — verursacht durch imperative Formulierung im fest verdrahteten Aufbereitungs-Prompt (`ScmIssuePreparationPrompt.Build`, deterministisch by design für bit-identische request.json-Rekonstruktion).
8. **Zertifizierungslücke:** Die Aktivierungszertifizierung prüft Prozessmodell und MCP-Vertrag, aber nicht die End-to-End-Abholfähigkeit der Ereignisse.
9. **Positivbefund:** Die Grundkette funktionierte nach dem Token-Fix erstmals End-to-End (Webhook → Status-Server → Smart-Stream → Pull → Orchestrierungs-Host → Devin-ACP-Session → automatische Aufgabenerstellung → Klon).
10. **Technischer Kontext:** Die smarte Orchestrierung nutzt Devin über ACP; der Orchestrierer-Systemprompt ist hartcodiert in `OrchestrationPromptComposer.BuildSystemPrompt` plus AGENTS.md-Profil.


## Ergänzende Anforderung (nachträglich aufgenommen, 2026-12-22)

**Mehrere KI-Sessions pro Aufgabe mit Zweckbeschreibung:** Der Orchestrator soll mehrere KI-Ausführungen pro Aufgabe starten können. Jede so gestartete Session erhält eine Zweckbeschreibung, damit sie wiedergefunden und gezielt wieder angesprochen werden kann.

Hintergrundgedanke: getrennte Rollen pro Aufgabe — z. B. eine Ausführung für die Umsetzung und eine zweite, die für den Review des erstellten Pull Requests gestartet wird. Der PR-Kommentar, der sich aus dem Review ergibt, wird dann wieder an die Umsetzungssession gegeben (Review-Schleife über getrennte Sessions).

Aufgenommen als Kandidat für einen späteren Projektabschnitt bzw. einen zusätzlichen Entwicklungsschritt nach den bestehenden Schritten 1-10. Ausprägung offen: Zuordnung Zweck→Session, Adressierbarkeit durch den Orchestrator (MCP-Werkzeug?), Lebenszyklus der Nebensessions, Zusammenhang mit der Aufgaben-Dedupe. Einordnung erfolgt bei der nächsten Projektplan-Fortschreibung oder nach Abschluss von Schritt 10.


**Klarstellung (2026-12-22):** Mit der Mehr-Sessions-Fähigkeit entfällt die Begrenzung auf eine orchestrierte Session pro Aufgabe (die heutige `ALREADY_ACTIVE`-Dedupe verliert in diesem Zusammenhang ihre Daseinsberechtigung in ihrer jetzigen Form — die Ausprägung der Zusammenarbeit mit der Zweck-Adressierbarkeit ist Teil des späteren Entwicklungsschritts). Benutzergestartete Sessions erhalten als Zweck die Kennung „Benutzersitzung" — sie sind damit von orchestrierten Zwecksessions (Umsetzung, Review etc.) unterscheidbar und werden bei der Zweck-basierten Wiederfindung/Adressierung berücksichtigt.


### Ergänzende Anforderung: Periodisches Reevaluierungs-Ereignis („Ping") für den Orchestrierer (2026-12-22)

Der Orchestrierer wird heute ausschließlich durch eingehende SCM-Ereignisse geweckt. Stirbt oder hängt eine gestartete Worker-Session still (ohne dass ein SCM-Ereignis entsteht), gibt es keinen Auslöser, der den Orchestrierer zur Lageprüfung aufweckt — die Aufgabe kann unbemerkt stehen bleiben. Zusätzlich zeigte der Projektverlauf selbst das allgemeine Problem: Bereits angestoßene Bearbeitungen können unbemerkt abreißen, wenn niemand von außen nachfragt.

**Anforderung:** Ein periodisches, systemerzeugtes Reevaluierungs-Ereignis (kein GitHub-Ereignis) erreicht den Orchestrierungs-Host in sinnvollem Abstand und gibt ihm Gelegenheit zu prüfen, ob gestartete Aufgaben/Sessions noch bearbeitet werden — und ggf. zu handeln (send_prompt als Stupser, kontrollierter Neustart der Session, Eskalation per Kommentar, oder bewusstes Nichtstun mit Dokumentation in seiner Ereignisverwaltungs-Tabelle).

**Zu klärende Ausprägungspunkte im späteren Entwicklungsschritt:**
- Abstand und Ressourcenverantwortung (kein Dauerfeuer; der Ping darf selbst keine Kosten-/Lastfalle werden)
- Wechselwirkung mit dem Batching (Pings sammeln sich nicht sinnlos; ein Ping bei leerer Lage ist ein no-op)
- Unterscheidbarkeit von SCM-Ereignissen (der Orchestrierer muss den Ping als systeminternen Anlass erkennen — er löst keine Kommentare/Reaktionen an GitHub aus)
- Verhältnis zum bestehenden Schritt-4-Watchdog: Der Watchdog garantiert die Kontinuität des Host-Turns; der Ping ist die fachliche Lageprüfung durch den Orchestrierer selbst — komplementäre Ebenen, keine Doppelung

### Ergänzende Nutzerkritik zur UI (2026-12-22, für Schritt 10) — Session-Verlauf

Der Nutzer hat den „Session-Verlauf (chronologisch)" in der Projekt-Detailansicht als „grausam" beanstandet (Screenshot `C:\Session-Verlauf-Chronologisch.png`). Konkrete Defekte: (1) Textzeilen werden horizontal geclippt statt umgebrochen — Inhalt bricht mitten im Wort ab und ist nicht erfassbar; (2) keine visuelle Struktur/Hierarchie — monochrome Textwand ohne Unterscheidung von Zeitstempel, Akteur und Inhalt; (3) Fragmente wirken wie rohe Stream-Chunks statt aufbereiteter Verlaufsbeiträge. Der Redesign-Schritt 10 muss den Session-Verlauf als erstklassiges, lesbares Element gestalten — er ist fachlich zentral, weil er die einzige direkte Sicht des Nutzers auf die Orchestrierer-Arbeit ist.
