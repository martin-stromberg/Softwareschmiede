# Umsetzungs-Review

## Ergebnis

**Status:** Vollständig umgesetzt; zwei in dieser Reviewiteration gefundene kleinere Abweichungen wurden unmittelbar behoben. Danach keine offenen Befunde mit Korrekturbedarf.

Gegenstand: Review der Umsetzung gegen [requirement.md](requirement.md), [plan.md](plan.md) und [plan-check.md](plan-check.md). Prüfbasis: vollständige Lektüre des Produktionsdiffs der Prompt-, Host-, Gate- und Skill-Brückenpfade, Stichproben der UI-/Hilfetexte, Testdiff sowie die dokumentierten Läufe in [test-results.md](test-results.md).

Hinweis zur Unabhängigkeit: Dieser Lifecycle-Lauf steht in einer Subagentenumgebung ohne weiteren Subagenten-Spawn. Das Review wurde daher im Fortsetzungskontext desselben Agenten, aber nach abgeschlossener Implementierung und mit kritischer Gegenprüfung des Diffs erstellt. Eine zusätzliche unabhängige Review-Orchestrierung durch den Hauptagenten ist damit nicht ersetzt, falls sie projektseitig weiterhin gewünscht ist.

## Umgesetzte Planelemente

- [x] **Generischer Host-Vertrag** — `OrchestrationPromptComposer.BuildSystemPrompt` beschreibt Nichtinteraktivität, kontrollierte MCP-Schnittstelle, Unsicherheits-/Idempotenzregeln, Rollenmodell und Injection-Schutz ohne fachliche SCM-Verhaltenspolitik. Die frühere „Du bewertest SCM-Ereignisse“-Politik ist entfernt und durch Tests negativ abgesichert.
- [x] **Anwenderhoheitliches Regelwerk** — `BuildOrchestrationRulebook` kombiniert globalen und projektbezogenen Prompt in klar getrennten Abschnitten; `BuildSessionSystemPrompt` verankert sie im Systemprompt/Agentenprofil. Leere oder whitespace-only Anteile erzeugen keinen wirksamen Regelanteil.
- [x] **Konsistenter Session-Snapshot** — `ProjectOrchestrationSessionHost` liest globalen/projektbezogenen Prompt beim Sessionstart, hält den kombinierten Stand in `_sessionOrchestrationRulebook` und verwendet denselben Stand für Profil, Initialprompt und alle Batchprompts dieser Session.
- [x] **Batch-Verankerung und Injection-Schutz** — `BuildBatchPrompt` wiederholt das Regelwerk vor den Ereignisdaten und übergibt die Nutzlast als JSON zwischen frischem kryptografisch zufälligem Boundary-Paar. Unparsebare Payloads werden als Textdatum statt als Anweisung oder Verlust weitergegeben.
- [x] **Prompt-only-Zwischenprompt-Ausnahme** — Bei deaktiviertem Projekt oder fehlendem Regelwerk startet die Zwischenprompt-Session mit `BuildUserPromptOnlySystemPrompt` und einem eingeschränkten Initialprompt ohne Ereignisregelwerk sowie ohne Rekonstruktionsanweisungen. Die MCP-Sperre bleibt davon unabhängig führend.
- [x] **Übergang prompt-only → regelwerkverankert** — Sobald ein bestehender prompt-only-Host regelwerkgesteuerte Ereignisarbeit ausführen soll, wird er nachweisbar kontrolliert beendet und im nächsten Schleifenlauf mit frischem Profil/Snapshot neu gestartet; es gibt kein in-place-Profilupdate.
- [x] **DF-4-Aktivierungsgate** — `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync(..., true)` verweigert die Aktivierung ohne wirksames globales oder projektbezogenes Regelwerk fail-closed mit handlungsleitender deutscher Meldung und persistiert keinen Halbzustand.
- [x] **DF-4-Laufzeitbefund** — Sessionstart- und Batchvorbereitung prüfen das wirksame Regelwerk frisch. Bereits aktivierte Bestandsprojekte ohne Regelwerk verarbeiten nicht still weiter; durable Ereignisse bleiben vorgehalten, `_currentActivity`/`_lastUnhandledError` tragen denselben behebbaren Befund, Benutzer-Zwischenprompts bleiben zustellbar.
- [x] **Orchestrierer-Skill-Brücke** — `OrchestrationSkillBridge` spiegelt ausschließlich den kanonischen Ordner `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events` als Datei-Snapshot in das Devin- bzw. Copilot-Home. Fehlende Quelle entfernt alte Schattenbestände; Kopie erfolgt über ein vollständig aufgebautes temporäres Geschwisterverzeichnis; Reparse-Points werden abgelehnt.
- [x] **Keine Kollision/keine Worker-Brücke** — Die Brücke kopiert keine MCP-Konfiguration und verändert keine MCP-Namen; der Devin-Inventory-Kollisionspfad bleibt unverändert. Architekturtests belegen, dass Worker-Plugins und allgemeine Anwendungsdienste weder Brücke noch kanonischen Skillnamen kennen.
- [x] **UI-Kennzeichnung klassischer Anhänge** — Alle fünf `scm.prompt.append.*`-Felder und die Bereichsüberschrift sind ausdrücklich als „wirkt nur im klassischen Modus“ gekennzeichnet; der Einleitungstext sagt eindeutig, dass sie im smarten Modus weder ausgewertet noch migriert werden.
- [x] **Regelwerkerklärung in UI/Doku** — Einstellungen und Projektdetail erklären Kombination, Pflichtcharakter, Snapshot-Verhalten und Skill-Ablage. Hilfe, README und Release Notes beschreiben Ablagekonvention, Kopie-Semantik und Scope-Ausschlüsse.
- [x] **Praxisnachweis AK7** — Der AcpTestServer-basierte Integrationstest weist Profil-/Initialprompt-Verankerung, Skill-Snapshot und tatsächlich beobachteten MCP-`tools/call` nach; die externe Restverifikation ist ehrlich offen dokumentiert.

## In der Review gefundene und behobene Abweichungen

1. **Mehrdeutige Pflichtformulierung und Markdown-Backticks in der UI** — Die ursprüngliche Formulierung „ohne globalen oder projektbezogenen Prompt“ konnte logisch falsch als „sobald einer der beiden fehlt“ gelesen werden; zudem war der Skillname als Markdown-Code mit sichtbaren Backticks in die WPF-Oberfläche geraten. Behoben: eindeutige Weder-noch-Formulierung, deutsche Anführungszeichen und zusätzlich der konkrete Ablagepfad direkt im Hinweistext. Der UI-Texttest prüft diese Formulierung und das Fehlen der Backtick-Schreibweise.
2. **Bestehende Orchestrierungs-E2E-Fixture ohne DF-4-Fallout** — Die konsolidierte E2E-Abnahme setzt den projektbezogenen Prompt später auf leer zurück, erwartet aber weiterhin Batch-Zustellung. Ohne Gegenmaßnahme wäre das nach DF-4 korrekt blockiert worden. Behoben: Die Fixture hinterlegt ein globales Testregelwerk, sodass die DF-4-Voraussetzung auch nach dem projektbezogenen Reset wirksam bleibt und die ursprüngliche UI-Abdeckung unverändert prüfbar ist.

## Geprüfte Risiken und Bewertung

- **Prompt-Snapshot vs. sofortige Aktualisierung:** Aktualisierungen wirken bewusst erst beim nächsten Sessionstart. Das entspricht der Anforderung und wird in UI/Doku erklärt. Der kontrollierte prompt-only-Übergang bildet die einzige notwendige Ausnahme sauber ab.
- **Fail-closed bei unleserlichem Skill:** Kopiermängel brechen den Sessionstart sichtbar ab, statt einen halben oder veralteten Skill still zu ignorieren. Das ist sicherheits- und diagnoseseitig konsistent.
- **Zertifizierungslayouts:** Dieselbe Layout-Factory wird auch für Kompatibilitätsproben verwendet; ein vorhandener Nutzerskill ist damit auch dort sichtbar. Das macht die Probe näher am späteren Laufzeitprofil, kann sie aber nutzerabhängiger machen. Diese Kopplung ist im gewählten Factory-Design transparent und wurde nicht als Korrekturbefund gewertet, weil der Plan die Brücke auf `CreateOrRefresh`-Ebene vorsieht und keine getrennte Zertifizierungsausnahme verlangt.
- **Globaler Moduswechsel:** Das globale Smart-Aktivierungsgate bleibt bewusst unverändert; die Pflicht greift erst dort, wo ein Projekt tatsächlich verarbeitet wird. Diese Abgrenzung ist im Plan dokumentiert und vermeidet die Zirkularität der projektbezogenen Pflege-UI.
- **Whitespace-only-Prompts:** Sie können technisch persistiert werden, gelten aber nicht als wirksames Regelwerk. Das ist semantisch korrekt; sie erzeugen keine falsche Aktivierbarkeit.

## Hinweise

- Keine neuen persistierten Felder, keine Migration, keine Serverproduktivänderung; Backup- und EnumCoverage-Zusatzprüfungen sind nicht anwendbar.
- Kein Push, kein Merge.
