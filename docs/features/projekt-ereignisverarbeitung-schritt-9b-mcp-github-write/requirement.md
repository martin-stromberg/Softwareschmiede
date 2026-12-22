# Übersetzte Anforderung: GitHub-Schreibwerkzeuge im Orchestrierungs-MCP-Vertrag (Schritt 9b)

## Anforderungstyp

Feature-Wunsch / Erweiterung einer internen externen Schnittstelle.

## Ausgangslage

Der erste reale End-to-End-Lauf der smarten Orchestrierung hat die Kette Webhook → Server → Fanout → Pull → Host → MCP → Aufgabe grundsätzlich belegt. Zugleich wurde eine kapazitätsblockierende Lücke festgestellt: Der Orchestrierer erkannte seine fachlichen Pflichten aus dem Skill `softwareschmiede-scm-events` (Issue-Aufbereitung, Selbstzuweisung, Reaktions-Icons, Kommentare, Eskalation), konnte sie aber nicht ausführen, weil der interne MCP-Vertrag ausschließlich host-interne Lese- und Steuerungswerkzeuge besitzt.

Zwei Nebenbefunde wurden im selben Lauf festgestellt:

1. `list_project_events` bettet trotz `includeRawPayload=false` große Rohpayloads ein, weil die Rohpayload bereits Teil des gespeicherten `normalizedEvent`-JSON ist.
2. Die Skill-Anforderung einer Tabellendatei `orchestration-events.md` kollidiert mit dem least-privilege-Host-Vertrag des Orchestrierers, der lokale Datei-, Shell-, Such-, Web- und fremde MCP-Werkzeuge verbietet.

## Bindende Nutzerentscheidung

Der MCP-Vertrag soll erweitert werden — nicht durch Shell- oder `gh`-Zugriff des Orchestrierers. Die Sandbox und das least-privilege-Profil bleiben bestehen. Neue GitHub-Schreibwerkzeuge müssen:

- projekt- und sessiongebunden über denselben internen MCP-Server laufen,
- als `softwarewerkstatt`- bzw. separatem Ereignis-/Agentenkonto wirken,
- vollständig auditiert sein,
- bestätigungsgeschützt sein,
- idempotent sein,
- serverseitig auf Repositorys des token-gebundenen Projekts begrenzt sein,
- ohne Shell-/CLI-Ausbruch auskommen.

## Fachliches Ziel

Der Orchestrierer kann die im Skill vorgesehenen sichtbaren SCM-Aktionen kontrolliert ausführen:

- Analyse-/Rückfrage-/Eskalationskommentare am Ereignisursprung erstellen,
- Reaktions-Icons als Empfangs- oder Erledigungszeichen setzen,
- die Issue-Beschreibung bei der Aufbereitung vollständig ersetzen, ohne den Titel zu verändern,
- sich selbst einer Issue-/ggf. PR-Referenz zuweisen.

Die konkrete Werkzeugmenge, ihre Zielgranularität und die jeweilige Bestätigungsschranke sind noch nicht abschließend entschieden und müssen vor Implementierung vom Anwender bestätigt werden.

## Eingeschlossene Nebenbefunde

Der Schritt soll klären bzw. behandeln:

1. ob und wie `includeRawPayload=false` vertrags- und implementierungsseitig wirksam wird,
2. ob die Ereignistabelle weiterhin als echte Datei im Session-Workspace geführt werden darf oder ob der Skill bzw. der MCP-Vertrag eine hostverwaltete Alternative erhält.

## Nichtziele / harte Grenzen

- Kein Shell-, `gh`-, Datei-, Web- oder Fremd-MCP-Zugriff für den Orchestrierer.
- Keine automatisierte Merge-Fähigkeit gegen `main`/`master`.
- Keine Änderung am Token-Transportmodell (Bearer-Token bleibt projekt-/sessiongebunden und wird nicht im Klartext persistiert).
- Keine Störung der produktiv laufenden Testinstallation oder ihrer echten Orchestrierungssession.
- Keine zerstörerische Migration.
- Keine Aufgabenlöschung und kein PR-Reject-Werkzeug.

## Akzeptanzkriterien auf Anforderungsebene

1. `tools/list` zeigt die erweiterte Vertragsfläche einschließlich Versionierung exakt und reproduzierbar.
2. Jedes neue Schreibwerkzeug ist über echte `tools/call`-Aufrufe erfolgreich, fehlerhaft und idempotent abgenommen.
3. Repositorys oder Referenzen außerhalb des token-gebundenen Projekts haben keine Wirkung.
4. Jede angeforderte, abgelehnte und ausgeführte Schreibaktion ist mit Projekt, Session, Repository-Korrelation, Tool, RequestId, Bestätigungsstatus und Ergebnis auditierbar; Tokens und Secrets erscheinen niemals in Audit oder Logs.
5. Bestätigungen sind einmalig, zeitlich begrenzt, payloadgebunden und können nicht werkzeug- oder zielübergreifend wiederverwendet werden.
6. Der Schreibzugriff nutzt denselben credential-isolierten Providerpfad wie die bestehende SCM-Ereignisbeantwortung; der Orchestrierer erhält kein GitHub-Token und keinen Shell-Zugang.
7. `includeRawPayload=false` liefert keine Rohpayload — weder als eigenes Feld noch eingebettet im normalisierten Ereignis; `includeRawPayload=true` behält die dokumentierte Trunkierungs-/Hash-Semantik.
8. Die Lösung für die Ereignistabelle ist fachlich entschieden, dokumentiert und widerspricht nicht dem Sandbox-Vertrag.
9. Der klassische SCM-Modus und die bisherigen elf MCP-Werkzeuge bleiben unverändert funktionsfähig.

## Offene Produktentscheidungen vor Umsetzung

Die folgenden Punkte dürfen nicht stillschweigend entschieden werden:

1. **Werkzeugmenge und Granularität:** exakt die vier vom Zwischenstand genannten Werkzeuge `comment_add`, `reaction_add`, `issue_body_update`, `issue_assign` — oder zusätzliche/weitere Einschränkungen? Insbesondere: Kommentare nur auf Issue/PR oder auch Review-/Inline-Kommentare? Reaktionen auf Issue/PR selbst oder zusätzlich auf Kommentare/Reviews? Assignment nur Selbstzuweisung oder frei wählbare Logins? Issues nur oder auch PRs?
2. **Bestätigungsschranke:** immer für jedes neue Schreibwerkzeug oder nur bei irreversibler/überschreibender Wirkung (`issue_body_update`, ggf. `issue_assign`)? Die Nutzerformulierung „bestätigungsgeschützt“ ist mehrdeutig.
3. **Vertragsversionierung:** additive Erweiterung innerhalb von `softwareschmiede.orchestration.mcp.v1` oder neue Vertragsversion `v2` mit parallel weiter unterstütztem v1-Verhalten?
4. **RawPayload-Behandlung:** im selben Schritt als Vertragskorrektur beheben oder separat? Falls im selben Schritt: ist das Entfernen/Verbergen der Rohpayload aus `normalizedEvent` bei `includeRawPayload=false` eine v1-Korrektur oder v2-Vertragsänderung?
5. **Ereignistabelle:** kontrolliertes, hostverwaltetes Schreiben einer einzigen Datei im leeren Session-Workspace erlauben, ein MCP-internes Ledger-Werkzeug einführen oder den Skill so anpassen, dass keine echte Datei mehr erforderlich ist?
6. **Gating der Schreibwerkzeuge:** müssen sie wie `list_project_events` bei deaktivierter smarter Orchestrierung/fehlendem Regelwerk/Zwischenprompt-Session gesperrt sein und/oder der Projektpause unterliegen?
7. **Kommentarreaktions-Adressierung:** Das normalisierte Ereignis enthält aktuell keine eigene Kommentar-Node-ID. Soll der normalisierte Ereignisvertrag additiv um eine Inhalts-/Kommentar-Node-ID erweitert werden, oder soll `reaction_add` zunächst nur Issue-/PR-Objekte adressieren?

## Bereits entschiedene Produktfragen (Anwenderentscheidungen vom 2026-12-22, verbindlich)

Die sieben oben offenen Produktfragen plus die Assignment-Granularität wurden vor Implementierungsbeginn entschieden und sind in `plan.md` unter „Verbindliche Anwenderentscheidungen" verankert: genau vier Schreibwerkzeuge mit Selbstzuweisung; Bestätigungsschranke für `comment_add`/`issue_body_update`/`issue_assign`, nicht für `reaction_add`; additive v1-Erweiterung ohne v2; RawPayload-Korrektur im selben Schritt mit ausgabeseitiger Filterung persistierter Alt-Ereignisse; persistentes MCP-internes Ledger statt Tabellendatei mit minimaler Skill-Anpassung; alle vier Gating-Sperren (deaktivierter Smart-Modus, fehlendes Regelwerk, Zwischenprompt-Session, Projektpause); additive Erweiterung des normalisierten Ereignisvertrags um Kommentar-/Inhalts-IDs; Assignment auf Issues beschränkt.

## Erweiterter Scope: Delegationsaufklärung statt impliziter Initialprompt-Quersubvention (Anwenderentscheidung, 2026-12-22)

### Vollständig diagnostizierter Produktivdefekt

`start_issue_task` startet Prozess und ACP-Handshake der Worker-Session, aber niemand komponiert je den initialen Arbeitsauftrag-Prompt. Initialprompts kamen historisch ausschließlich zufällig aus der klassischen SCM-Ingestion (Assignment/Trigger-Keyword) — eine implizite Quersubvention, die bei orchestrierten Projekten ohne klassische Trigger reißt. Live bewiesen am Sample-Calculator Issue #1: Die Worker-Session wartete stundenlang ohne Arbeitsauftrag (`LastActivityUtc=NULL`); der Orchestrierer hätte `send_prompt` aufrufen müssen, wurde aber nie darauf hingewiesen — die Werkzeugbeschreibung von `start_issue_task` versprach sogar irreführend „stößt ihre Verarbeitung an".

### Bindende Nutzerentscheidung (wörtlich)

„Letztlich muss es der Orchestrierer veranlassen. Ich würde aber erwarten, dass dies nicht zu start an die einzelnen Events gekoppelt ist. Dem Orchestrierer muss die Möglichkeit erklärt werden, dass KI-Sessions über die Schnittstelle gesteuert werden können und dass er dadurch Aufgabenausführungen delegieren kann."

### Umsetzung daraus — Vertrags-/Erklärungsarbeit, kein Host-Automatismus

1. **Kein** hostseitiger Automatismus und **keine** Kopplung der Arbeitsauftrags-Zustellung an den Sessionstart oder an einzelne Events: Die Delegation bleibt alleinige fachliche Entscheidung des Orchestrierers.
2. Die Werkzeugbeschreibungen der drei `start_*_task`-Werkzeuge werden korrigiert: Sie starten nur die Session; der Orchestrierer muss den initialen Arbeitsauftrag per `send_prompt` zustellen.
3. Die Systemprompt-Komposition (`OrchestrationPromptComposer`) erklärt dem Orchestrierer explizit die Session-Steuerung über die MCP-Schnittstelle (`send_prompt`, `start_*_task`, `start_cli`/`stop_cli`, `complete_work_item`, `get_work_item_status`) und das Delegationsmodell — inklusive der Pflicht zur Zustellung des initialen Arbeitsauftrags nach dem Sessionstart und Guidance zum Prompt-Inhalt (in sich abgeschlossener Auftrag, weil die Worker-Session weder Ereignis noch Regelwerk kennt).
4. Der Skill `softwareschmiede-scm-events` wird minimal um das Delegations-Regelwerk ergänzt; kanonischer Entwurf (`docs/features/projekt-ereignisverarbeitung-schritt-8-event-skill/skill-entwurf/SKILL.md`) und anwendereigene Ablage (`%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md`) werden synchron gehalten. Die bereits beschlossene Ledger-statt-Tabellendatei-Anpassung ist Teil derselben Skill-Überarbeitung.
5. Die `send_prompt`-Beschreibung wird entsprechend präzisiert.

### Verbindliche Abnahmeentscheidung zum Live-Nachweis

Der Live-Lauf der produktiven Orchestrierung wird **nicht** manuell angestoßen: Der authentische Vollautomatik-Nachweis (Webhook → Orchestrierer → Delegation → Worker-Bearbeitung ohne jede manuelle Intervention) erfolgt erst nach Installation des Fixes mit einem frischen, natürlich eingehenden Issue. Ein künstlich getriggerter Lauf würde die Beweiskraft des Nachweises untergraben, weil nicht mehr unterschieden werden kann, ob die Kette von selbst ansprang.

## Ergänzte Akzeptanzkriterien auf Anforderungsebene

10. Die Werkzeugbeschreibungen der `start_*_task`-Werkzeuge und von `send_prompt` in `tools/list` beschreiben die Delegationsemantik wahrheitsgemäß; kein Text verspricht mehr ein automatisches „Anstoßen" der Verarbeitung.
11. Der anwendungsverwaltete Orchestrierer-Systemprompt erklärt die Session-Steuerung, die Delegationspflicht nach dem Sessionstart und die Anforderungen an den initialen Arbeitsauftrag — ohne einen hostseitigen Automatismus anzudeuten.
12. Der Skill `softwareschmiede-scm-events` enthält das Delegations-Regelwerk und die Ledger-Verwaltung; kanonischer Entwurf und anwendereigene Ablage sind inhaltsgleich.
13. Es entsteht kein Codepfad, der beim Sessionstart oder bei Ereigniseingang automatisch Arbeitsauftrags-Prompts komponiert oder zustellt.
