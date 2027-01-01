# Abnahme — Entwicklungsschritt 6: Generischer Prompt-Vertrag — verankerter Ergänzungsprompt, Orchestrierer-Skill-Brücke, ehrliche Kennzeichnung der Anhänge

**Abnahmerunde:** 1 (unabhängige Abnahme über die Umsetzungsgeschichte `45c65edc` → `94b41713` → `9a4e068b`)
**Prüfgegenstand:** Branch `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`, HEAD `9a4e068baf28ddd7e4fa3044433b691101661d25` (verifiziert per `git rev-parse HEAD`, Arbeitsbaum sauber)
**Prüfart:** Statische Code-Prüfung aller abnahmerelevanten Pfade am finalen Stand, inhaltliche Lektüre der vier neuen Tests der Mikro-Iteration (keine Schein-Assert-Stichprobe — vollständige Lektüre), Konsistenzprüfung von Hilfe/XAML/Release-Notes-Aussagen gegen das finale Verhalten, Verifikation der Revokationskette und der Startup-Gate-Reihenfolge am Produktivcode. Keine eigene vollständige Testausführung — die Lane-Zahlen wurden mehrfach unabhängig verifiziert (`test-results-re-verification.md` reproduziert 3905/3908 exakt auf `94b41713`; die Mikro-Iteration meldet 3909/3912 auf `9a4e068b`).

## Gesamturteil

**Abgenommen** — mit dokumentierten Residualrisiken, die ausdrücklich keine Abnahmeblocker sind (Abschnitt 4), und einer nicht-blockierenden Dokumentationsnotiz (Abschnitt 5). Alle sieben Akzeptanzkriterien sind am realen finalen Code erfüllt; die drei Re-Review-Befunde R1/R2/R3 und der F2-Testabdeckungsmangel sind in der Mikro-Iteration `9a4e068b` nachweislich behoben — am Code verifiziert, nicht nur behauptet; die beiden Usability-Nachschärfungen R1/R2 (ehrliche Neustart-Texte, Hilfe-Verweis) sind in den finalen XAML-Texten vorhanden.

---

## 1. Verdikte zu den Akzeptanzkriterien

### AK1 — generischer Systemprompt frei von Verhaltenspolitik — **erfüllt**

- `OrchestrationPromptComposer.BuildSystemPrompt` (`src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs:32-86`) enthält am finalen Stand vollständig gelesen ausschließlich: Nichtinteraktivität, Aufzählung der MCP-Werkzeuge als kontrollierte Schnittstelle, Verbot von Datei-/Shell-/Web-/Netzwerkzugriff, Idempotenz-/Unsicherheitsregeln, Rollen- und Konfliktmodell (Host-Vertrag geht vor Regelwerk) und Injection-Schutz. Keinerlei SCM-Ereignis-Verhaltenspolitik (keine Bewertungs-, Triage- oder Bearbeitungsanweisungen für Issues/PRs). Die Werkzeugaufzählung ist Host-Mechanismus, keine Verhaltenspolitik — zulässig und explizit so gefordert.
- Das anwenderhoheitliche Regelwerk ist strikt getrennt: `BuildOrchestrationRulebook` (Z. 92-117) erzeugt den eigenen Abschnitt „Anwenderhoheitliches Orchestrierungsregelwerk", `BuildSessionSystemPrompt` (Z. 121-128) konkateniert ihn erst danach — mit ausdrücklicher Konfliktklausel.
- Der Prompt-only-Systemprompt (`BuildUserPromptOnlySystemPrompt`, Z. 133-169) ist separat gelesen: Er enthält die ausdrückliche Untersagung eigeninitiierter Ereignisrekonstruktion — keine Hintertür.

### AK2 — Verankerung sessions- und wiederaufnahmenübergreifend — **erfüllt**

- Drei Verankerungsebenen am finalen Code verifiziert: (a) Session-Systemprompt inkl. Regelwerk im Agentenprofil (`BuildSessionSystemPrompt`, verankert über die AGENTS.md-/Profil-Mechanik der Layout-Factories), (b) Wiederholung des identischen Regelwerks **vor den Ereignisdaten in jedem Batchprompt** (`BuildBatchPrompt`, Z. 277-345: Abschnitt „Erneut verankertes Steuerungsregelwerk dieser Session" mit dem ausdrücklichen Hinweis „identisch mit dem beim Sessionstart im Agentenprofil verankerten Stand"), (c) Initialprompt. Der Batch-Anker ist genau der geforderte Lösungshebel gegen die abnehmende Steuerungswirkung über langlebige Sessions — er ist nicht mehr nur eine einmalige User-Turn-Nachricht.
- Wiederaufnahmen: Bei `session/load` bleibt der Profil-Snapshot im Plugin-Sessionroot bestehen, und jeder Folgebatch trägt den Anker erneut; bei Neuaufbau wird frisch verankert. Die Regelwerksaktualität ist zusätzlich fingerprint-gebunden (siehe AK4).
- Testbelege laut `test-results.md` (in der stabilen Lane grün): `BatchPrompt_ShouldReanchorOrchestrationRulebookBeforeEventData`, `SessionSystemPrompt_ShouldAnchorRulebook_OnlyWhenPresent`, Initialprompt-Varianten, Layout-Profilnachweise.

### AK3 — Skill-Brücke beide Layouts, ohne Kollision, Konvention dokumentiert — **erfüllt** (externe Restverifikation registriert)

- Beide Layouts final verdrahtet: `DevinOrchestrationLayoutFactory.cs:142/172-174` und `CopilotOrchestrationLayoutFactory.cs:33/65,88/109/117` rufen `OrchestrationSkillBridge.RefreshSkillMirror` hinter der expliziten Option `bridgeSkill` auf; alle Zertifizierer übergeben `false` (Kontaminations-Schutz der Proben, Regressionstest `Certifiers_DoNotBridgeUserSkillIntoProbeHomes`).
- Keine Namenskollisions-Auslösung: Die Brücke kopiert reine Skilldateien und verändert keine MCP-Serverdefinitionen; der fail-closed `DevinUserToolingInventoryScanner` betrifft MCP-Servernamen — vom Erstreview verifiziert und testbelegt (`DevinUserToolingInventoryScanner_SkillFilesAlone_DoNotFailClosed`).
- Gehärtete Spiegelung am finalen Code: Reparse-Prüfung aller Vaterkomponenten, Budgets (50 Dateien/1 MiB/8 Ebenen), SHA-256-Manifest-Doppelerhebung, Mehrphasen-Austausch mit Backup-Rename, Provenienzmarke `.softwareschmiede-skill-mirror` mit fail-closed Fremdbestand-Schutz.
- Ablagekonvention anwendernah dokumentiert (`docs/help/projekte/orchestrierung-betrieb.md:39-67`): kanonischer Pfad `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md`, Format-Erklärung mit Beispiel, Explorer-Anleitung, Copy-Paste-Warnung, Skill/Prompt-Abgrenzung, Hinweis-Textbaustein für den globalen Prompt.
- Externe Restverifikation (echte CLI, echter Nutzer-Skill) ist in `docs/projects/projekt-ereignisverarbeitung/pending-verification.md` als Schritt-6-Zeile registriert — korrekt, da die reale CLI-Entdeckbarkeit ein externes bewegliches Ziel ist.

### AK4 — DF-4 fail-closed inklusive beider Nachschärfungen — **erfüllt**

Drei deterministische Sperren in `ListProjectEventsAsync` (`OrchestrationMcpToolService.cs:158-214`), je Aufruf frisch aus der Datenbank, vollständig gelesen:

1. `ORCHESTRATION_DISABLED` bei deaktiviertem Projektschalter,
2. `ORCHESTRATION_RULEBOOK_MISSING` bei fehlendem wirksamem Regelwerk (MCP-Werkzeug-Blockade — die erste Nachschärfung),
3. `ORCHESTRATION_SESSION_NOT_GOVERNED` bei prompt-only-registrierter Session (Session-Modus-Bindung — die zweite Nachschärfung, Re-Review-Befund R1). Der Modus ist ein unveränderlicher Snapshot der Token-Registrierung (`McpSessionContext.IsUserPromptOnly`, `OrchestrationMcpServer.cs:99/279`), serverseitig geführt, über Prozessneustarts hinweg fail-closed, weil persistierte Tokens niemals rehydriert werden.

- Aktivierungspunkt: `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` verweigert ohne nichtleeren globalen/projektbezogenen Prompt (Whitespace zählt nicht); Laufzeitbefund als strukturierter Konfigurationsblocker (`OrchestrationErrorIsConfigurationBlocker`) statt generischem Sessionfehler.
- Zwischenprompt-Ausnahme unbeschädigt: Die Modus-Sperre betrifft ausschließlich `list_project_events`; `list_work_items` und die mutierenden Werkzeuge bleiben verfügbar — im neuen Test `ListProjectEvents_UserPromptOnlySession_ExposesNoEventData_EvenInGovernedProject` positiv mitbehalten (`list_work_items` liefert den Aufgabenbestand für dieselbe prompt-only-Session).
- Datenleak-Probe Aufgabenstand-Werkzeuge: **verifiziert kein Leak.** Die `start_*`-Werkzeuge geben keine Ereignislisten oder -nutzlasten zurück; `LoadRecentNormalizedPayloadsAsync` (Z. 1318-1345) dient ausschließlich der internen serverseitigen Referenzauflösung (NodeId → Nummer) — die Auflösungsergebnisse enthalten keinen Ereignisinhalt. Hinweisniveau-Restbeobachtung: theoretisch ist die Auflösung ein 1-bit-Orakel darüber, ob eine geratene Knotenkennung in Ereignisnutzlasten vorkommt; das ist keine Ereignisexposition, erfordert aktives Raten des Agenten und steht in keinem Verhältnis zur geschlossenen Befundklasse.

### AK5 — klassisch-only-Kennzeichnung — **erfüllt**

`SettingsView.xaml:655-707` final gelesen: Der Block-Titel „Prompt-Anhänge (wirken nur im klassischen Modus)", ein erklärender Einleitungstext („wirken ausschließlich im klassischen Modus und werden im smarten Orchestrierungsmodus weder ausgewertet noch migriert; dort gilt ausschließlich der Orchestrierungs-Prompt") und **jede der fünf** Feldbezeichnungen einzeln mit „(wirkt nur im klassischen Modus)" — unmissverständlich, mehrfach redundant im guten Sinn. Texttest `OrchestrationPromptUiTextTests.SettingsView_ShouldMarkAllClassicAppendicesAndExplainSmartRulebook` quellnah abgesichert.

### AK6 — klassischer Modus unverändert, kein Skill-Authoring — **erfüllt**

- Negativscope-Architekturtests existieren und sind in der Lane: `SmartOrchestrationProductionCode_DoesNotReadClassicPromptAppendices` und `OrchestrationSkillBridge_IsNotWiredIntoWorkersOrGeneralApplicationServices` (`OrchestrationNonGoalArchitectureTests.cs:99/121`).
- Die klassische Anhangsverarbeitung wurde im Diff der Umsetzungsgeschichte nicht angefasst; die klassischen Verarbeitungstests laufen in der stabilen Lane unverändert mit.
- Kein appseitiges Skill-Authoring: Die Hilfe sagt ausdrücklich „Die Anwendung erzeugt oder verwaltet diesen Skill niemals" — code-seitig schreibt die Brücke ausschließlich in das isolierte Sessionroot, niemals in das Benutzerverzeichnis.

### AK7 — Praxistest mit ehrlicher Aussagekraft-Grenze — **erfüllt**

- `DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndTransportsContractInstruction`: realer produktiver Devin-Backend-Pfad gegen die deterministische ACP-Testserver-CLI; weist nach: Regelwerk-Token in AGENTS.md und transportiertem Initialprompt, Skill-Snapshot im isolierten Home, beobachteten `tools/call` für `list_project_events` im MCP-Log des Testservers.
- Die ehrliche Umbenennung („Transports" statt „Follows") und die dokumentierte Grenze sind genau die geforderte Ehrlichkeit: Der Test belegt Transport+Verkabelung der Vertragsanweisung, **keinen** Modellgehorsam — letzterer ist per Definition externe Verifikation und in `pending-verification.md` registriert. Die Einordnung in `test-results.md` („Ehrliche Grenze: …Sie ersetzt nicht die externe Restverifikation…") ist wortwörtlich korrekt.

---

## 2. Skeptische Gegenproben

### G1 — Revokationskette komplett; Nonce-Invalidierung nicht umgehbar — **bestanden**

- **Fingerprint-Mismatch → kein session/load:** `ProjectOrchestrationSessionHost.cs:1775-1787` — `loadable` erfordert exakten Ordinal-Match des persistierten Fingerprint mit dem aktuell berechneten; bei Mismatch Audit `session-fingerprint-mismatch` und Neuaufbau ohne Ladeversuch. Fehlender Fingerprint (Altbestand) gilt als nicht fortsetzbar.
- **Entzug + identische Wiederherstellung → Tombstone:** `RevokePersistedSessionFingerprintAsync` (Z. 1090-1105) schreibt `revoked-nonce:<guid>` durable in die Fingerprint-Spalte — ein Wertebereich, der mit berechneten Fingerabdrücken (`governed-sha256:`/`prompt-only`) niemals kollidiert. Identisch wiederhergestelltes Regelwerk ergäbe zwar denselben Inhaltshash, der Match scheitert aber am Tombstone. Der Test `Session_ShouldNotResumeRevokedConversation_WhenIdenticalRulebookRestoredAfterRevocation` ist vollständig gelesen und **substanziell**: Er treibt den echten Endzustand über die Live-Schleife (Entzug im laufenden Betrieb → Revokations-Audit → Tombstone-Behauptung `StartWith("revoked-nonce:")` → Reaktivierung mit unverändertem Harness-Regelwerk → `LoadSessionCount == 0` **und** `NewSessionCount == 2` **und** neue persistierte SessionId **und** `session-fingerprint-mismatch` im Audit). Kein Schein-Assert — die `LoadSessionCount == 0`-Assertion ist genau die entscheidende Negativprobe, und sie würde ohne die Tombstone-Lösung falsch positiv durchlaufen, weil dann der Inhaltshash matche.
- **Absturzsicherheit der Reihenfolge — verifiziert:** In beiden Pfaden (`session-rulebook-changed-restart` Z. 1002-1004 und `session-contract-revoked` Z. 1058-1060) wird die Invalidierung **vor** `TeardownSessionAsync` durable geschrieben. Ein Absturz in diesem Fenster kann die Wiederaufnahme der alten Konversation daher niemals freigeben — der Tombstone ist bereits persistent; beim nächsten Start greift der Mismatch-Pfad. Die umgekehrte (gefährliche) Reihenfolge existiert nicht. Ein Schreibfehler der Invalidierung wird nicht verschluckt, sondern tritt als Schleifenfehler mit erneutem Revokationsversuch auf — fail-closed auch im Fehlerfall.
- **Kein Umgehungspfad gefunden:** Die einzigen Schreibstellen der Spalte sind die Revokation, der Bindungs-Schreibvorgang einer **neuen** Session (`SetSessionIdAsync` Z. 1824 — neue SessionId, neue Konversation, kein Wiederbeleben der alten) und das konsistente Mit-Nullstellen beim kontrollierten Abschluss (`CompleteControlledCompletionAsync` Z. 1911-1926 — sichere Richtung: ohne Fingerprint gibt es nie einen Load). Eine prompt-only-Zwischenbindung überschreibt den Tombstone mit `prompt-only`, was ebenfalls nie mit `governed-sha256:*` matcht — monotone Wirkung bleibt in allen Zwischenpfaden erhalten.
- **Schritt-4-Kontinuität unverletzt:** Der Revokations-Teardown läuft über denselben serialisierten `TeardownSessionAsync`-Pfad mit Evidence-Prüfung; bei unbewiesenem Teardown wird der Ersatzstart zurückgehalten (geworfener, auditierter Fehler statt Parallelstart). Der kontrollierte Neustart bei Regelwerksänderung ist turn-sicher (`!completing`, nicht prompt-only) und greift in die bewährte Schritt-4-Infrastruktur ein, ohne sie zu umgehen.

### G2 — Zwischenprompt-Ausnahme unbeschädigt, kein Leak — **bestanden** (Details unter AK4)

Die mutierenden Werkzeuge sind für legitime Zwischenprompt-Arbeit vollständig verfügbar; die Modus-Sperre ist chirurgisch auf die Ereignisexposition begrenzt. Der Aufgabenstand (`list_work_items`) bleibt derselben Session positiv testbelegt verfügbar.

### G3 — Regelwerksänderung im laufenden Betrieb — **bestanden**

Kontrollierter turn-sicherer Neustart mit Tombstone + Teardown-Evidence + Audit mit vor dem Teardown gesichertem Sessionkey (R3 behoben: `session-rulebook-changed-restart`, `session-contract-revoked`, `session-rulebook-transition-restart` tragen `endedSessionKey`). Die Anwendertexte beschreiben das Verhalten ehrlich (siehe Abschnitt 3, Doku-Ehrlichkeit).

### G4 — Startup-Gate: kein Deadlock — **bestanden**

- `ScmEventStartupGate` (`ScmEventOptions.cs`) ist eine schlichte `TaskCompletionSource` mit `RunContinuationsAsynchronously`; `Ready()` ist idempotent (`TrySetResult`).
- Startreihenfolge `App.xaml.cs:102-130` verifiziert: `MigrateAsync()` und alle migrationsabhängigen Initialschritte laufen im Startup-Pfad selbst; `Ready()` wird auf demselben Pfad danach aufgerufen — **keine** Abhängigkeit der Migration von einem gewarteten Dienst. Alle Gate-Konsumenten (`PullRequestMonitoringService`, `RemoteStatusRelayService`, `ScmEventMonitoringService`, `ScmSmartWorkOrderPullService`, `ScmStartCheckService` u. a.) sind gehostete Hintergrunddienste, die in ihrer eigenen `ExecuteAsync` abbrechbar warten — sie blockieren den Startup-Pfad nicht, und der Startup-Pfad wartet nie auf sie. Zyklische Wartebeziehung strukturell ausgeschlossen.
- Der F2-Regressionstest `RunOnceAsync_ShouldNotPoll_BeforeStartupGateIsReady` ist substanziell: negativ (`run.IsCompleted == false`, `Times.Never` Provider-Aufruf vor dem Öffnen) **und** positiv (Polling nach `Ready()`), mit produktionsgleich um das Gate erweitertem Test-Serviceprovider — der frühere Abdeckungsmangel aus der Re-Verifikation ist geschlossen.

### G5 — Migration 20261222062838 rein additiv — **bestanden**

Selbst gelesen: `Up` enthält genau ein `AddColumn<string>` (`OrchestrationSessionFingerprint`, Tabelle `Projekte`, TEXT, maxLength 128, nullable) — kein `Drop*`, kein `Alter*`, kein `Sql(...)`, keine Datenmigration. `Down` ist das inverse `DropColumn` (Rollback-Richtung, kein Upgrade-Risiko). MaxLength 128 fasst `governed-sha256:` + 64 Hex (81 Zeichen) und `revoked-nonce:` + 32 Hex (46 Zeichen). Konsistent zur Re-Verifikation. Die Mikro-Iteration benötigte keine neue Migration — die Tombstone nutzt die bestehende nullable Spalte.

---

## 3. Prüfung der vier neuen Tests der Mikro-Iteration (inhaltlich, keine Stichprobe)

| Test | Inhaltliche Bewertung |
|---|---|
| `ListProjectEvents_UserPromptOnlySession_ExposesNoEventData_EvenInGovernedProject` (Werkzeugebene) | **Substanziell.** Beide R1-Korridore: prompt-only-Session im inzwischen regelwerkgesteuerten Projekt wird mit `ORCHESTRATION_SESSION_NOT_GOVERNED` abgelehnt, inklusive Negativ-Assertion auf den geheimen Event-Key **und** den geheimen Nutzlast-Marker im serialisierten Gesamtergebnis (kein Teilleak); Positivkontrolle der governed Session desselben Projekts; Unbeschädigtheits-Probe der Zwischenprompt-Arbeit über `list_work_items`. |
| `ListProjectEvents_UserPromptOnlyRegistration_IsDenied_OverRealHttpStack` (HTTP-Stack) | **Substanziell.** Echter HTTP-Stack mit Bearer-Token aus der realen Serverregistrierung: Der Modus-Snapshot wirkt also über den vollständigen Registrierungs- und Authentifizierungspfad, nicht nur in der direkten Service-Ausführung. Positivkorridor (governed-registriertes Token liest denselben Bestand) einbezogen; der kommentierte Widerruf des Vorgängertokens bei Neuregistrierung ist korrekt eingeordnet und beeinträchtigt die Beweisführung nicht, weil die Ablehnung vor der Neuregistrierung belegt wird. |
| `Session_ShouldNotResumeRevokedConversation_WhenIdenticalRulebookRestoredAfterRevocation` (Host) | **Substanziell**, siehe G1 — einschließlich R3-Nachweis (Revokations-Audit identifiziert die Session) und Fingerprint-Mismatch-Audit als Beleg des exakt richtigen Neuaufbau-Pfads. |
| `RunOnceAsync_ShouldNotPoll_BeforeStartupGateIsReady` (Startup-Gate) | **Substanziell**, siehe G4. |

Keine Schein-Asserts gefunden. Alle vier Tests behaupten das verhaltensrelevante Soll und mindestens eine wirksame Negativprobe.

---

## 4. Dokumentierte Residuen — ehrlich und vertretbar

1. **Modellcompliance-Boundary:** Die `untrusted`-Kennzeichnung/Batch-Boundary ist in Hilfe und Review-Dokumenten wortwörtlich als Mitigation deklariert, nicht als erzwingbare Grenze; die wirksame Schutzschicht (kontrollierte, auditierte Schnittstelle ohne direkten Schreibzugriff) ist korrekt benannt. Vertretbar — die deterministichen Sperren (AK4) tragen die eigentliche Schutzwirkung.
2. **TOCTOU-Restfenster der Skill-Brücke (R4):** Mutation der Quelle nach der zweiten Manifest-Erhebung ist nicht ausgeschlossen; anwenderhoheitliche Quelle, kleines Fenster, angemessene Härtung — im Re-Review selbst als akzeptabel eingestuft. Vertretbar.
3. **E2E-Flake-Restbeobachtung** (`ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`, Kachellisten-Wiederauffinden nach Neustart): 2-von-3-Fehlschläge in der unabhängigen Verifikation ehrlich dokumentiert statt versteckt, als produktfremd eingeordnet (Fehlstelle vor jeder smarten Aktivierung, kein Schritt-6-Codezusammenhang erkennbar). Die Einordnung ist plausibel; die offene Beobachtung bleibt ein projektweites Flake-Thema, kein Schritt-6-Blocker. Hinweis zur Projektsteuerung: Der Flake sollte im Projekt als eigenständige Beobachtung nachgezogen werden, damit er nicht in Vergessenheit gerät.
4. **AK7-Aussagegrenze:** Transport/Verkabelung statt Modellnachweis — ehrlich in Testbenennung, `test-results.md` und Hilfe; externe Restverifikation in `pending-verification.md` (Schritt-6-Zeile) korrekt registriert. Vertretbar.
5. **1-bit-Auflösungsorakel** in den `start_*`-Referenzauflösungen (siehe AK4): Hinweisniveau, keine Ereignisexposition; hier dokumentiert, damit es nicht unbemerkt bleibt.

---

## 5. Doku-Ehrlichkeit final — **bestanden**

- **Revokations-Verhaltensänderung anwenderseitig ehrlich:** `SettingsView.xaml:562` und `ProjectDetailView.xaml:408` final gelesen — beide Texte sagen jetzt ausdrücklich: „Änderungen wirken nie in der laufenden Session: Sobald Sie einen geänderten Text speichern, beendet die Anwendung die laufende Session kontrolliert und startet sie mit dem neuen Stand neu — die bisherige Konversation geht dabei verloren, vorgehaltene Ereignisse und Zwischenprompts dagegen nicht. Wenn die laufende Konversation erst zu Ende arbeiten soll, speichern Sie die Änderung daher erst danach." Das ist exakt das implementierte Verhalten (Re-Review-Usability-Befund R1 behoben); der Hilfe-Verweis auf die Skill-Anleitung ist am Kontrollpunkt ergänzt (R2 behoben).
- **Betriebsdoku** (`orchestrierung-betrieb.md:25` Recovery-Punkt) beschreibt die monotone Revokation mit Nonce-Tombstone korrekt und in verständlicher Sprache; die Modus-Bindung der Ereignisexposition ist im Prompt-Vertrag-Abschnitt einschließlich der Begründung dokumentiert.
- **Harte Update-Wirkung** (Bestandsprojekte deaktiviert, projektweise Reaktivierung mit Regelwerk nötig) ist in den Release Notes prominent — im Erstreview als sicherheitsseitig korrekte, bewusste Produktentscheidung anerkannt.

### Nicht-blockierende Dokumentationsnotiz

`test-results.md` nennt als finalen Stand die Lane 3905/3908 der zweiten Reviewiteration; die Mikro-Iteration `9a4e068b` mit ihren vier neuen Tests (3909/3912 laut Commit-Message) ist dort nicht nachgetragen — die Zahl steht derzeit ausschließlich in der Commit-Message. Die Testinhalte selbst sind in dieser Abnahme am Code verifiziert, und die Aufgabenstellung bestätigt die mehrfache Verifikation der Zahlen — daher kein Blocker. Empfehlung an den merge-ausführenden Agenten: die finale Zeile in `test-results.md` beim oder vor dem Merge ergänzen, damit das Feature-Verzeichnis den finalen Stand selbst trägt.

---

## 6. Verifikationsumfang dieser Abnahme

- HEAD und Arbeitsbaumzustand selbst geprüft (`git rev-parse HEAD`, `git status --short` — sauber).
- Kein `dotnet test`/vollständiger Lane-Nachlauf gemäß Aufgabenstellung; keine Prozesse angefasst, insbesondere kein `Softwareschmiede.App.exe`.
- Alle zitierten Zeilenangaben beziehen sich auf den finalen Stand `9a4e068b`.

**Abnahmeentscheidung: Abgenommen.**
