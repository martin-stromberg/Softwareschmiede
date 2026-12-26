# Anforderungen: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-26 (fortgeschrieben um die Architektur- und Verfahrens-Neuorientierung, siehe Abschnitt 11)
Quelle: Nutzeranforderung vom 2026-12-20 (wörtlich zitiert, siehe Abschnitt 10), ergänzt um Nutzervorgaben vom 2026-12-22, 2026-12-25 und 2026-12-26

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
7. **AK-7 (aus FA-8):** Die Orchestrierungs-Oberflächen der WPF-Anwendung sind nach einem mit Google Stitch entworfenen, vom Nutzer abgenommenen modernen Redesign mit einfacher UX umgesetzt. **Ergänzungsvermerk (2026-12-25):** Die in Schritt 10 gebaute Timeline-Darstellung der Projektansicht entfällt als abzunehmende Oberfläche — sie wird durch die Chatansicht + Warteschlange ersetzt (siehe „Ergänzende Anforderung (nachträglich aufgenommen, 2026-12-25)"). Das Stitch-Redesign gilt für die verbleibenden bzw. ersetzenden Oberflächen; „vom Nutzer abgenommen" ist wörtlich zu verstehen — eine Abnahme durch Agenten ersetzt die Abnahme durch den Endanwender nicht.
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


## Ergänzende Anforderung (nachträglich aufgenommen, 2026-12-25)

**Orchestrierung als Chat: Projektchat, einheitliche Aufgabenliste und sichtbare Warteschlangen**

Quelle: Nutzeräußerungen vom 2026-12-25 (Ausgangsäußerung und Klärungsantworten, wörtlich, siehe unten). Hinweis zur Lesart wie im Hauptdokument: **Vorgabe** = unmittelbar nutzergestützt, **Annahme** = ergänzende Interpretation, bedarf der Bestätigung.

### Ausgangsbefund (Kontext, kein Scope)

Die aktuelle Anzeige „Session-Verlauf (chronologisch)" in der Projektansicht rendert Rohfragmente des Transkript-Stroms tokenweise — ein Screenshot zeigte Einträge wie „Agent 12:12:35 CHMI", „EDE_DEVIN_OR", „CHESTRATOR_PROFILE" (Zeichenfragmente des Skill-Ladevorgangs). Für den Anwender unleserlich. Die Audit-Einsicht darunter zeigt technische Einträge (z. B. „Ereignis-Absenderprüfung: abgelehnt — Fehlercode sender-not-authorized"). Dieser Befund **motiviert** die Anforderung, erweitert den Scope aber nicht.

**Prozesslearning (dokumentierter Hintergrund, kein Scope):** Die in Schritt 10 gebaute Timeline-UI wurde von Agenten statt vom tatsächlichen Anwender abgenommen; eine Usability-Abnahme ohne den Endanwender ist wertlos. Der Nutzer stellte zudem fest, dass den Agenten Erklärungen zu Ausgaben abverlangt wurden, die noch gar nicht nutzbar dargestellt waren — die Nachforderung einer neuen UI-Anforderung entstand so erst durch die fehlerhafte Darstellung. Konsequenz für das Projekt: UI-Abnahmen erfolgen durch den Endanwender an der nutzbaren Oberfläche.

### Nutzeräußerungen (wörtlich, verbindlich)

Äußerung 1 (2026-12-25):

> „im sessionverlauf werden mir die Ausgaben abgehakt ausgegeben. mir scheint schon fast tokenweise. im prinzip müsste die smarte orchestrierung so aussehen wie ein chat in einer aufgabe. manuelle zwischenprompt werden im eingabefeld unter der ausgabe abgesendet und werden dann in die verarbeitung reingereicht. falls sie irgendwie aus technischen gründen heute schon nicht direkt reingegeben werden, sondern in eine warteschlangenkommen, dann gibt es über dem eingabefeld eine sammlung der wartenden prompts mit möglichkeit der löschung. laufende aufgaben müssen wie die klassischen gelistet sein und aufrufbar sein. dort sieht man dann wie gewohnt den chat, der eben vom orchestrierer mit eingaben versehen wird. der anwender soll auch hier wie gehabt eingaben reingeben können, also ist die aufgabe an sich unverändert in ihrer funktionsweise. im projektchat gibt es dann neben denkausgaben, sprachausgaben toolausgaben eben auch ereignisausgaben. auch Ereignisse, die aufgrund von aktivität in eine warteschlange kommen sollten dann in der warteschlangenbereich gezeigt werden. so kann ich sehen was aktuell passiert, was noch reinkommt"

Äußerung 2 (Klärungsantworten, 2026-12-25):

> „der orchestrierer chat soll in der projektansicht gezeigt werden, das audit bleibt erhalten aber nicht so präsent sondern aufrufbar über das menü. was schritt 10 angeht: im prinzip war die timeline eine richtige ansicht, eventuell hätte sich hinterher herausgestellt, dass die chatlogik dann gefehlt hätte. das problem war wohl, dass du von mir erwartet hast, dir die ausgaben zu erklären, obwohl diese noch nicht durch schritt 10 vernünftig dargestellt wurden. dadurch ergab sich jetzt dass du eine neue ui Anforderung von mir wolltest, die nun etwas von der timeline abweicht. schritt 10 ist nun tatsächlich überflüssig und wird ersetzt durch die chatansicht die wir bei den aufgaben bereits haben + Warteschlange, deren einträge übrigens auch chatartig sein sollen."

### Fachliche Anforderungen

- **FA-10: Einheitliches Chat-Modell der Orchestrierung.** **Vorgabe:** Die smarte Orchestrierung wird als Gespräch dargestellt — „so aussehen wie ein chat in einer aufgabe". Nachrichten sind aggregierte, zusammenhängende Einträge (Denk-, Sprach-, Tool-Ausgaben), **nicht** tokenweise Rohfragmente des Transkript-Stroms.
- **FA-11: Orchestrierer-Chat in der Projektansicht.** **Vorgabe (Klärungsantwort):** „der orchestrierer chat soll in der projektansicht gezeigt werden" — der Ort ist die Projektansicht, nicht ein Eintrag in der Aufgabenliste.
- **FA-12: Ereignisausgaben im Projektchat.** **Vorgabe:** „im projektchat gibt es dann neben denkausgaben, sprachausgaben toolausgaben eben auch ereignisausgaben" — eingehende Ereignisse erscheinen als Einträge im Gesprächsstrom.
- **FA-13: Einheitliche Aufgabenliste, unveränderte Aufgabenfunktionsweise.** **Vorgabe:** „laufende aufgaben müssen wie die klassischen gelistet sein und aufrufbar sein. dort sieht man dann wie gewohnt den chat, der eben vom orchestrierer mit eingaben versehen wird. der anwender soll auch hier wie gehabt eingaben reingeben können, also ist die aufgabe an sich unverändert in ihrer funktionsweise." — Orchestrierte (smarte) Aufgaben werden wie klassische Aufgaben gelistet und sind aufrufbar; einziger Unterschied: der Orchestrierer steuert (statt/neben dem Menschen) Eingaben bei.
- **FA-14: Zwischenprompt-Eingabe und sichtbare Prompt-Warteschlange.** **Vorgabe:** „manuelle zwischenprompt werden im eingabefeld unter der ausgabe abgesendet und werden dann in die verarbeitung reingereicht. falls sie irgendwie aus technischen gründen heute schon nicht direkt reingegeben werden, sondern in eine warteschlangenkommen, dann gibt es über dem eingabefeld eine sammlung der wartenden prompts mit möglichkeit der löschung." — Ergänzend aus der Klärung: die Warteschlangeneinträge sind „chatartig". **Annahme:** Ob eine Warteschlange technisch nötig ist, ist implementierungsabhängig — die bedingte Formulierung des Nutzers („falls") legt die Direktzustellung als Wunschfall nahe; die Warteschlangenanzeige ist Pflicht nur, wenn vorgehalten wird.
- **FA-15: Sichtbare Ereignis-Warteschlange.** **Vorgabe:** „auch Ereignisse, die aufgrund von aktivität in eine warteschlange kommen sollten dann in der warteschlangenbereich gezeigt werden. so kann ich sehen was aktuell passiert, was noch reinkommt" — Ereignisse, die wegen laufender Aktivität vorgehalten werden, erscheinen im Warteschlangenbereich (chatartig, wie in FA-14).
- **FA-16: Audit-Ansicht ins Menü verlagert.** **Vorgabe (Klärungsantwort):** „das audit bleibt erhalten aber nicht so präsent sondern aufrufbar über das menü" — die Audit-Einsicht bleibt funktional erhalten, wird aber aus der präsenten Projektansicht entfernt und über das Menü aufrufbar.
- **FA-17: Ersetzung der Schritt-10-Timeline.** **Vorgabe (Klärungsantwort):** „schritt 10 ist nun tatsächlich überflüssig und wird ersetzt durch die chatansicht die wir bei den aufgaben bereits haben + Warteschlange, deren einträge übrigens auch chatartig sein sollen." — Die in Schritt 10 gebaute Timeline-Darstellung der Projektansicht entfällt; ersetzt wird sie durch die bei den Aufgaben bereits existierende Chatansicht plus Warteschlange.

### Akzeptanzkriterien (Fortsetzung der Nummerierung aus Abschnitt 7)

Formulierung als Kriterium ist **Annahme** in der jeweils konkreten Messbarkeit, die Zuordnung zu den Nutzeräußerungen ist **Vorgabe**:

9. **AK-9 (aus FA-10/FA-11):** Die Projektansicht zeigt den Orchestrierer-Verlauf als aggregierten Gesprächsstrom; Denk-, Sprach- und Tool-Ausgaben erscheinen als zusammenhängende Einträge. Kein Eintrag des Projektchats besteht aus tokenweisen Rohfragmenten des Transkript-Stroms (Negativnachweis anhand des Ausgangsbefunds: Fragmente wie „EDE_DEVIN_OR"/„CHESTRATOR_PROFILE" dürfen nicht mehr als Einträge erscheinen).
10. **AK-10 (aus FA-12):** Jedes eingehende Ereignis, das die Orchestrierung erreicht, erscheint als Eintrag im Projektchat-Gesprächsstrom.
11. **AK-11 (aus FA-13):** Orchestrierte Aufgaben erscheinen in derselben Aufgabenliste wie klassische Aufgaben und sind aufrufbar; die geöffnete Aufgabenansicht verhält sich funktional unverändert — der Anwender kann Zwischenprompts wie gehabt eingeben, während orchestriererseitige Eingaben im selben Chat sichtbar sind.
12. **AK-12 (aus FA-14):** Werden Zwischenprompts technisch bedingt vorgehalten statt direkt zugestellt, erscheinen sie als chatartige Einträge in einer sichtbaren Sammlung oberhalb des Eingabefelds; jeder wartende Prompt ist einzeln löschbar. Werden sie direkt zugestellt, entfällt die Sammlung.
13. **AK-13 (aus FA-15):** Ereignisse, die wegen laufender Aktivität vorgehalten werden, erscheinen als chatartige Einträge im Warteschlangenbereich; der Anwender kann an der Oberfläche ablesen, was aktuell verarbeitet wird und was noch eintreffen wird.
14. **AK-14 (aus FA-16):** Die Audit-Einsicht ist nicht mehr präsent in der Projektansicht, bleibt aber vollständig erhalten und ist über das Menü aufrufbar; ihre technischen Einträge (z. B. Absenderprüfungs-Ablehnungen) sind dort unverändert einsehbar.
15. **AK-15 (aus FA-17):** Die Schritt-10-Timeline der Projektansicht ist entfernt; an ihrer Stelle steht die bei den Aufgaben bereits existierende Chatansicht plus Warteschlangenbereich. Die Abnahme der neuen Oberfläche erfolgt durch den Endanwender (Konsequenz aus dem Prozesslearning).

### Nicht-Ziele dieser Ergänzung

- **Kein genereller UI-Umbau der übrigen Anwendung** — die Änderungen betreffen ausschließlich Projektansicht/Orchestrierungs-Oberflächen; die Aufgabenansicht bleibt ausdrücklich „unverändert in ihrer funktionsweise" (Vorgabe).
- **Die Audit-Fachlogik bleibt unverändert** — die Datenerfassung des Audits wird nicht angetastet; verlagert wird ausschließlich ihre Präsentation (deplatziert ins Menü).

### Offene Punkte

1. **Fortführung der Schritt-10-Nacharbeit (resx-Lokalisierung M1–M4, Stand „In Nacharbeit"):** Unklar ist, ob und wie viel dieser Nacharbeit für die verbleibenden UI-Teile (Menü-Audit u. a.) weiterläuft. **Vorschlag (Annahme):** Die resx-Nacharbeit nur für die überlebenden Oberflächen fortführen; Timeline-spezifische Lokalisierungsarbeit einstellen, da die Timeline entfällt.
2. **Zustellung vs. Warteschlange bei Zwischenprompts:** Ob die technischen Gründe für eine Vorhaltung tatsächlich bestehen, ist zu prüfen; die UI muss beide Fälle abbilden können (Direktzustellung ohne Sammlung, Vorhaltung mit Sammlung — siehe FA-14/AK-12).
3. **Verhältnis zur Mehr-Sessions-Anforderung vom 2026-12-22:** Wie die Zwecksessions (Umsetzung, Review) im einheitlichen Chat-Modell adressierbar/sichtbar werden (z. B. eigener Gesprächsstrang pro Zweck oder ein gemeinsamer Strom mit Kennzeichnung), ist bei der nächsten Projektplan-Fortschreibung zu klären — der Nutzer hat dazu keine Vorgabe gemacht.

Einordnung wie die Ergänzung vom 2026-12-22: Aufgenommen als verbindliche Anforderung; die konkrete Position in der Schrittfolge (Ersetzung von Schritt 10 bzw. eigener Entwicklungsschritt) bestimmt der Projektleiter bei der nächsten Projektplan-Fortschreibung.

---

## 11. Architektur- und Verfahrens-Neuorientierung (2026-12-26)

Quelle: Nutzervorgabe vom 2026-12-26 (sinngemäß verdichtet). Das Projektziel (Abschnitt 1) ist **unverändert**; geändert wird der verbindliche Architektur- und Verfahrensweg. Die fachlichen Anforderungen FA-1 bis FA-17 bleiben als Anforderungen bestehen (Mapping siehe 11.4); die bisherigen Architektur-Annahmen (Orchestrierung als Bestandteil der WPF-Anwendung) werden durch die folgenden Vorgaben ersetzt.

### 11.1 Begründende Betriebsausfälle (Belege, kein Scope)

Die Neuorientierung ist Reaktion auf wiederholte, teils tagelang unbemerkte Betriebsausfälle der bestehenden Architektur:

1. **36-Stunden-Token-Blackout, unbemerkt:** Über 36 Stunden kamen keine Ereignisse an, ohne dass die Anwendung dies als Zustand meldete — der Ausfall wurde erst durch Zufall entdeckt.
2. **#602 — klassische Kommentar-Ingestion tagelang still tot:** Die Ingestion von Issue-/PR-Kommentaren im klassischen Pfad war über Tage funktional tot, ohne Fehlermeldung an den Anwender.
3. **#603 — zwei Turn-Stalls:** Zwei aufeinanderfolgende Ausführungs-Turns blieben ohne Fortschritt hängen, ohne dass die Orchestrierung den Stillstand erkannte oder behandelte.
4. **#604 — Isolationsbruch mit fail-closed-Neustart-Endlosschleife:** Durch PATH-Verschmutzung brach die Prozessisolation; die fail-closed-Reaktion erzeugte eine Neustart-Endlosschleife statt eines kontrollierten, sichtbaren Fehlerzustands.
5. **Desktop-/Selbst-Hosting-Fragilität:** Die Orchestrierung läuft innerhalb der WPF-Desktop-App, mit der sie selbst weiterentwickelt wird. Build-Locks, Prozessabhängigkeiten und das Selbst-Hosting-Risiko (der entwickelnde Agent darf die hostende Instanz nie beenden) machen Entwicklung, Diagnose und Wiederbelebung strukturell brüchig.

Gemeinsames Muster der Ausfälle: **stiller Funktionsverlust ohne verwertbare Meldung** plus **fehlende agentseitige Kontrolle über den Lebenszyklus** der orchestrierenden Anwendung. Die Neuorientierung zielt genau auf diese zwei Muster.

### 11.2 Zielbild (Vorgabe)

**Vorgabe:** Der technische Orchestrierungsablauf wird in einer **eigenständigen kopflosen Anwendung unter Windows** implementiert — kein Bestandteil der WPF-Desktop-App. Der entwickelnde Agent (Devin) kontrolliert diese Anwendung vollständig selbst: starten, stoppen, neu bauen, Logs lesen, neue Versionen einspielen — ohne die Desktop-App und ohne Selbst-Hosting-Risiko.

**Vorgabe (Präzisierung 2026-12-26):** Kopflos ist die Anwendung **ausschließlich als Entwicklungsphase** — nur solange der Agent automatisiert entwickelt, bis der technische Ablauf nachweislich steht und funktioniert. Der Endzustand ist dagegen die **vollständige Einbettung in die Benutzeroberfläche** der Softwareschmiede: Am Ende steckt wieder alles in der UI. Die Kopflosigkeit ist ein Verfahrensmittel für beweisbare Entwicklung, keine Produkteigenschaft.

**Vorgabe:** Der Datenfluss bleibt konzeptionell wie heute: GitHub-Ereignisse → Status-Anwendung (existiert, läuft auf dem Linux-Server, **bleibt wo sie ist** — sie wird nicht neu erfunden) → abrufbare Queue → die neue Anwendung ruft regelmäßig und zuverlässig ab. Sicherzustellen ist nur, dass **alle** Ereignisse in der Status-Anwendung ankommen und abrufbar vorliegen.

**Vorgabe:** Die neue Anwendung entsteht im **selben Repository** (Monorepo); das Integrationsziel bleibt die Softwareschmiede.

**Vorgabe (Simulationsstrategie 2026-12-26):** Die produktiv auf dem Linux-Server eingegangenen GitHub-Meldungen (echte Webhook-Nutzdaten) dürfen und sollen als Grundlage für simulierte Tests verwendet werden — abgespielt über eine **lokale IIS-Instanz** der Status-Anwendung auf dem Entwicklungsrechner. Damit werden Filter-, Dedupe- und Batching-Verhalten gegen die reale Ereigniswirklichkeit geprüft statt nur gegen handgeschriebene Fixture-Daten.

**Vorgabe:** Die klassischen Automatismen fallen am Ende komplett weg, sobald die Orchestrierung steht. Der klassische Modus wird **nicht mehr geheilt oder gepflegt** — der Defekt #602 wird bewusst akzeptiert; der Nutzer startet klassische Aufgaben notfalls manuell.

### 11.3 Verbindliche Schichtfolge mit Betriebsgattern (Vorgabe)

**Vorgabe:** Strikte Schichtung — jede Schicht wird erst gebaut, wenn die darunterliegende **im realen Betrieb bewiesen** ist. Funktionstestgrün allein ist **kein** Gate-Kriterium; gefordert sind Betriebsnachweise mit Kalenderzeit (Tage/Stunden reales Laufen). Reihenfolge:

- **Schicht (a) — Ereignis-Abruf:** Die neue Anwendung ruft die Ereignisse aus der Status-Anwendung zuverlässig über Zeit ab. Nachweis: ununterbrochener, vollständiger Abruf über einen definierten realen Zeitraum (siehe AK-16/AK-17).
- **Schicht (b) — Orchestrierungs-Session-Start:** Eine projektbezogene Orchestrierungs-Session startet zuverlässig — zunächst mit **simuliertem Devin**, später mit echtem Devin.
- **Schicht (c) — Ereignis-Filterung:** Ereignisse kommen einzeln und zusammengefasst **richtig gefiltert** in der Orchestrierung an.
- **Schicht (d) — Kommunikationsschnittstelle:** Implementiert und nachgewiesen, dass sie durch Meldungen Aufgaben startet und ACP-Sessions beginnt.
- **Schicht (e) — Feste Prompts:** Feste Prompts werden an die ACP-Sessions übergeben.
- **Schicht (f) — ACP-Ausgaben:** Die Ausgaben der ACP-Sessions sind implementiert und abgesichert.
- **Schicht (g) — Orchestrierer-Anbindung:** Der Orchestrierer wird angebunden.
- **Schicht (h) — Agentseitiges eigenständiges Arbeiten:** Issues anlegen, kommentieren, zuweisen — alles durch den Agenten selbst, per Logs prüfbar.
- **Schicht (i) — Überführung in die Softwareschmiede:** Erst wenn Aufgaben **real automatisch verarbeitet** wurden, erfolgt die Überführung in die Softwareschmiede — eventuell als eigene Bibliothek.
- **Schicht (j) — UI zuletzt:** Die Oberfläche kommt erst am Ende — Nutzerwort: „weil ich dann ins Spiel komme".

**Vorgabe:** Integrationstests begleiten **alle** Schichten. Wenn der Agent nicht an die Logs einer Komponente kommt, implementiert er eine **Status-Abrufschnittstelle** — agentseitige Selbstverifikation ist Teil jeder Schicht, keine Zusatzaufgabe.

### 11.4 Mapping der bestehenden fachlichen Anforderungen (FA-1 bis FA-17)

Die FAs bleiben bestehen; ihre Geltung und Form ändert sich wie folgt:

**Unverändert gültig (Kernfachlichkeit, wird in der neuen Anwendung weiterverfolgt):**

- **FA-1** (Eingang/Zwischenspeicherung im Status-Server) — unverändert; die Status-Anwendung bleibt wo sie ist, Vollständigkeit ist nachzuweisen (AK-17).
- **FA-3** (Projektzuordnung) — unverändert.
- **FA-4/FA-9** (generische Anweisung, Skill-Verweis, Skill-Erstellung im Nutzerinterview) — unverändert; der Skill wirkt in den ACP-Sessions der neuen Anwendung.
- **FA-5** (zusammengefasste Meldung / Orchestrierer-Batching) — unverändert, konkretisiert durch Schicht (c).
- **FA-6** (End-to-End-Nachweis am Sample-Calculator) — unverändert; der Nachweis wird über die neue Anwendung geführt.
- **FA-7** (Per-Projekt-Schalter) — unverändert.
- **Designfestlegungen DF-1 bis DF-4** (generische Systemprompts, Nutzerregelwerk) — unverändert, gelten für die festen Prompts der Schicht (e).
- **Ergänzung 2026-12-22** (mehrere KI-Sessions pro Aufgabe mit Zweckbeschreibung) und die in den Schritten 1–17 entstandenen Konzepte **Zustandsmaschine, Dedupe, Batching, Transkript als Datenquelle** — fachlich unverändert gültig; die Implementierungsform in der neuen Anwendung wird bei den jeweiligen Schichten entschieden.

**Formänderung — von Sofortanforderung zu Integrationsanforderung:**

- **FA-2** (Abruf durch die WPF-Anwendung) — wird ersetzt durch: Abruf durch die neue kopflose Anwendung (Schicht a). Die WPF-Anwendung ist nicht mehr der Abnehmer des Ereignisstroms, sondern späterer Integrationsadressat.
- **FA-8** (Stitch-Redesign) und **FA-10 bis FA-17** (Chat-Modell, Projektchat, Aufgabenliste, Warteschlangen, Audit-Verlagerung) — bleiben als Anforderungen bestehen, sind aber **Integrationsanforderungen** für die Schicht (j): Sie werden erst relevant, wenn die Überführung in die Softwareschmiede (Schicht i) ansteht und die UI gebaut wird. Vor Integrationsreife wird keine UI gebaut; die in Schritt 10 und den Folgeschritten entstandenen WPF-Oberflächen der Orchestrierung sind bis dahin nicht maßgeblich. Die Abnahme durch den Endanwender („weil ich dann ins Spiel komme") bleibt ausdrücklich Bestandteil.

### 11.5 Explizite Nicht-Ziele der Neuorientierung (Vorgabe)

1. **Der klassische Modus wird nicht geheilt und nicht gepflegt.** #602 wird bewusst akzeptiert; der Nutzer startet klassische Aufgaben notfalls manuell. Sobald die Orchestrierung steht, fallen die klassischen Automatismen komplett weg.
2. **Keine UI vor Integrationsreife.** Die Oberfläche kommt zuletzt (Schicht j) — es wird keine Orchestrierungs-UI in der WPF-App gebaut oder weitergebaut, bevor die Schichten (a) bis (h) im realen Betrieb bewiesen sind und die Überführung (i) ansteht.
3. **Kein Linux-Umzug der Orchestrierung.** Die neue Anwendung läuft unter Windows; allein die Status-Anwendung bleibt auf dem Linux-Server, wo sie ist.
4. **Keine Neuerfindung der Status-Anwendung.** Es ist nur sicherzustellen, dass alle Ereignisse dort ankommen und abrufbar vorliegen — nicht mehr.

### 11.6 Neue Akzeptanzkriterien der Neuorientierung

Fortsetzung der Nummerierung aus Abschnitt 7. Zuordnung zu den Nutzervorgaben ist **Vorgabe**; die konkreten Zeitdauern und Messweisen sind **Annahme** und mit dem Nutzer festzulegen, bevor das jeweilige Gate beantragt wird:

16. **AK-16 (Schicht a, Betriebsnachweis Abruf):** Der Ereignis-Abruf der neuen Anwendung läuft **ununterbrochen über eine vereinbarte Kalenderzeitspanne** (Tage/Stunden reales Laufen, nicht Funktionstestgrün) ohne manuellen Eingriff. Vorschlag (Annahme): mindestens 72 Stunden Dauerbetrieb. **Fortschreibung (2026-12-26, Planpräzisierung — transparent nachgetragen):** „Ununterbrochen" wird im Plan (`plan-neuorientierung.md`, V8/N1) operationalisiert als: Die Gatter-Uhr misst **tatsächlich gelaufene Betriebszeit** — externe Wirt-Unterbrechungen (Neustart/Sleep der Arbeitsmaschine) pausieren die Uhr dokumentiert statt sie zurückzusetzen, sofern der Wiederanlauf selbstständig und verlustfrei beherrscht wird; zusätzlich gilt eine Verfügbarkeitsuntergrenze (Annahme: ≥ 95 % der Wandzeit im Gatter-Fenster), deren Unterschreitung das Gatter scheitern lässt bzw. verlängert. Ein selbstständig beherrschter Wirt-Neustart gilt dabei als positiver Härtungsnachweis, ersetzt aber keine Betriebszeit.
17. **AK-17 (Schicht a, Vollständigkeitsnachweis):** Die in der neuen Anwendung angekommenen Ereignisse werden gegen die **GitHub-Wahrheit** (tatsächlich eingetretene Issue-/PR-/Kommentar-Ereignisse der verarbeiteten Repositories) abgeglichen: kein Ereignis fehlt, kein Ereignis ist falsch zugeordnet. Der Abgleich ist dokumentiert und wiederholbar.
18. **AK-18 (alle Gates, agentseitige Selbstverifikation):** Für jede Schicht kann der entwickelnde Agent den Betriebszustand **selbst** verifizieren — über Logs oder, wo Logs nicht zugänglich sind, über eine implementierte Status-Abrufschnittstelle. Ein Gate gilt nicht als erreicht, wenn die Verifikation auf Aussagen des Nutzers oder manuelle Einsicht in die Desktop-App angewiesen ist.
19. **AK-19 (Wiederbelebung nach provoziertem Ausfall):** Nach **provozierten** Ausfällen (Prozessabbruch, Netzwerkunterbrechung, Status-Server-Neustart) kehrt die neue Anwendung nachweislich selbstständig in den funktionierenden Betrieb zurück oder meldet konkret und handlungsleitend — ohne Neustart-Endlosschleife (Negativbeleg #604) und ohne stillen Funktionsverlust (Negativbelege 36h-Blackout, #602, #603). Jeder provozierte Ausfall und sein Verlauf sind protokolliert.
20. **AK-20 (Schicht b):** Eine projektbezogene Orchestrierungs-Session startet nachweislich zuverlässig — zuerst mit simuliertem Devin, in einer zweiten Ausbaustufe mit echtem Devin; der Start ist per Log/Statusschnittstelle agentseitig prüfbar.
21. **AK-21 (Schicht c):** Ereignisse erreichen die Orchestrierung einzeln und zusammengefasst (Batching, FA-5) **richtig gefiltert** — projektbezogen und nach dem Per-Projekt-Schalter (FA-7).
22. **AK-22 (Schicht d–g):** Die Kommunikationsschnittstelle startet durch Meldungen Aufgaben und beginnt ACP-Sessions; feste Prompts (generisch gemäß DF-1 bis DF-4) werden übergeben; ACP-Ausgaben werden verarbeitet; der Orchestrierer ist angebunden — jeweils per Log/Statusschnittstelle nachweisbar.
23. **AK-23 (Schicht h, agentseitiges Arbeiten):** Der Agent legt Issues an, kommentiert und weist zu — vollständig eigenständig; jede dieser Aktionen ist per Log/Statusschnittstelle nachprüfbar.
24. **AK-24 (Gate zu Schicht i):** Die Überführung in die Softwareschmiede beginnt erst, wenn Aufgaben **real automatisch** über die neue Anwendung verarbeitet wurden (End-to-End wie in FA-6/AK-6, jetzt über die kopflose Anwendung). Die Form der Überführung (eigene Bibliothek o. ä.) wird dann entschieden.
25. **AK-25 (Gate zu Schicht j):** UI-Arbeit an den Integrationsanforderungen (FA-8, FA-10 bis FA-17) beginnt erst nach bestandenem AK-24; die Abnahme erfolgt durch den Endanwender.

### 11.7 Offene Fragen der Neuorientierung

Ausdrücklich **nicht** vorab entschieden (keine Agenten-Annahme, Klärung mit dem Nutzer bzw. beim jeweiligen Schichtübergang):

1. **Persistenz der neuen Anwendung:** Nutzt sie die bestehende EF-Datenbank der Softwareschmiede oder einen eigenen Speicher? — Offen, nicht selbst beantworten.
2. **Verhältnis zum laufenden Live-Test:** Der derzeit laufende Live-Test der bestehenden (WPF-integrierten) Orchestrierung — wird er beendet, weitergeführt oder als Vergleichsreferenz genutzt? — Offen.
3. **Umgang mit den Schritten 18–20 des alten Plans** (siehe `steps.md`): Die dort vorgesehenen Arbeiten sind vor dem Hintergrund der Schichtfolge neu einzuordnen — Übernahme, Verwerfung oder Verschiebung in die Integrationsschichten (i)/(j) ist einzeln zu entscheiden, nicht pauschal.
4. **Konkrete Gate-Zeitdauern:** Die Kalenderzeitspanne je Betriebsnachweis (AK-16-Vorschlag: 72 Stunden) ist mit dem Nutzer festzulegen.
5. **Simulierter Devin (Schicht b):** Ausprägung der Simulation (Protokollumfang, wann auf echten Devin umgeschaltet wird) ist bei Schicht (b) zu konkretisieren.
6. **Kosten der Echtbetriebsphasen mit realem Devin (ergänzt 2026-12-26):** Die Gatter verlangen mehrtägige Dauerbelegung durch echte Devin-Sessions (Schicht b mindestens 48 h, Schichten g/h über mehrere Tage) — echte Devin-Nutzung verbraucht nutzerseitiges Kontingent (ACUs) bzw. Geld je Aktion. Die Größenordnung dieses Verbrauchs über die Dauerbetriebsphasen ist unbekannt und nicht Gegenstand einer Agenten-Annahme: Ob und wie der Dauerbetrieb mit echtem Devin in diesen Phasen wirtschaftlich vertretbar ist (z. B. volle Durchgehend-Belegung, reduzierte Aktivitätsdichte der echten Sessions, oder stärkere Simulator-Deckung mit punktuellen Echt-Nachweisen), ist eine **Nutzerentscheidung beim jeweiligen Go** — spätestens vor dem Gatter der Schicht b zu klären, ohne dass der Plan dafür eine Vorgehensentscheidung trifft.
