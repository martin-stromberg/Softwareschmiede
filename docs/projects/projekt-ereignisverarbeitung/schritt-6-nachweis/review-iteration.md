# Review-Iteration — Behebung der unabhängigen Review-Befunde

Stand: Branch `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`, nach den vier Review-Dokumenten
(`review-independent-plan.md`, `review-independent-code.md`, `review-independent-usability.md`,
`test-results-independent-verification.md`).

Dieses Dokument weist je Befund nach, was behoben wurde, wie und wo — inklusive bewusst verbleibender
Restrisiken. Die echten Testzahlen stehen am Ende.

## HOCH — review-independent-code

### Befund 1 (hoch): `list_project_events` bei fehlendem Regelwerk offen — **behoben**

- `list_project_events` prüft jetzt je Aufruf frisch das wirksame Regelwerk und verweigert fail-closed
  mit dem neuen, wiederholbaren Fehlercode `ORCHESTRATION_RULEBOOK_MISSING`, wenn weder ein globaler
  noch ein projektbezogener Prompt nichtleer ist (`OrchestrationMcpToolService.cs`,
  `HasEffectiveOrchestrationRulebookAsync`). Keinerlei Ereignisdaten leaken im Fehlerfall.
- Die mutierenden Werkzeuge bleiben bewusst verfügbar: Die Zwischenprompt-Ausnahme ist genau der
  legitime Modus für diese Konstellation (ausdrückliche Anwenderaufträge); die Expositionslücke betraf
  nur die eigeninitiierte Ereignisverarbeitung.
- Regressionstest: `OrchestrationMcpToolServiceTests.ListProjectEvents_WithoutRulebook_ExposesNoEventData_UntilRulebookCaptured` —
  inklusive Sofortwirkung der Nacherfassung ohne Neustart.
- Hilfedoku aktualisiert (`orchestrierung-ui.md`, `orchestrierung-betrieb.md` Grenztabelle).

### Befund 2 (hoch): Untrusted-Markierung endet an der Werkzeugergebnis-Grenze — **behoben**

- Strukturelle Kennzeichnung: `untrusted: true` an jedem Ereignis-/Aufgaben-JSON-Element plus
  `untrustedContentNotice` in den Ergebnissen von `list_project_events`, `list_work_items` und
  `get_work_item_status` (`OrchestrationMcpToolService.cs`, Konstante `UntrustedContentNotice`).
- Die Werkzeugbeschreibungen in `McpToolContract.cs` weisen selbst auf die Unvertrauenswürdigkeit hin.
- Der Systemprompt (`OrchestrationPromptComposer.BuildSystemPrompt`) adressiert Werkzeugergebnisse
  jetzt ausdrücklich in der Injection-Schutz-Regel.
- Ehrlich deklariertes Restrisiko (in `orchestrierung-betrieb.md` dokumentiert): Der Schutz beruht
  letztlich auf Modellcompliance; er ist Mitigation und Diagnosemerkmal, keine erzwingbare Grenze.
  Die wirksame Gegenmaßnahme bleibt die kontrollierte, auditierte Schnittstelle ohne direkten
  Schreibzugriff.

### Befund 3 (hoch): Regelwerk-Revokation über `session/load` unmöglich — **behoben**

- Neue persistente Spalte `Projects.OrchestrationSessionFingerprint` (Migration
  `20261222062838_AddOrchestrationSessionFingerprint`): Modus-/regelwerkgebundener Fingerabdruck
  (`prompt-only` oder `governed-sha256:<hash>` des zusammengesetzten Regelwerks).
- `session/load` ist nur noch bei exakt übereinstimmendem Fingerabdruck zulässig; jede Abweichung —
  auch ein fehlender Fingerabdruck bei Altbestand — führt ohne Ladeversuch zum kontrollierten
  Neuaufbau (`ProjectOrchestrationSessionHost.EnsureSessionAsync`, Audit-Eintrag
  `session-fingerprint-mismatch`). Damit ist auch der prompt-only ↔ governed Übergang abgedeckt.
- Laufzeit-Revokation: Bei Regelwerksänderung im laufenden Betrieb wird die Session turn-sicher
  kontrolliert neu gestartet; bei Verlust der Steuerungsgrundlage (Deaktivierung oder Entfernen des
  Regelwerks) wird eine regelwerkverankerte Session kontrolliert und evidenzgebunden beendet
  (`RevokeGovernedSessionContractIfNeededAsync`, Audit `session-contract-revoked` /
  `session-rulebook-changed-restart`). Scheitert der Beendigungsnachweis, wird ein Ersatzstart
  zurückgehalten statt parallel zu riskieren.
- Regressionstests: `Session_ShouldNotLoad_WhenRulebookChangedSinceSessionPersisted` (kein load,
  Neuaufbau, alter Vertragskontext wirkt nicht fort), F4-Behauptungen im Neustart-Test (s. u.),
  aktualisierte Kontinuitätserwartung in `RunningHost_ShouldPauseEventDelivery_WhenDisabled_...`.
- Bestandsinstallationen: Ihre Sessions tragen keinen Fingerabdruck und werden einmalig kontrolliert
  neu aufgebaut — ein bewusster, verlustfreier Übergang (durable Arbeit bleibt führend).

## MITTEL — review-independent-code

### Befund 4 (mittel): Copy-Paste-Amplifikation — **behoben (Doku/Warnung + Vertragsklausel)**

- Prominente Warnung in beiden XAML-Erklärtexten (Einstellungen, Projektdetail), in der Hilfe
  (`einstellungen/beschreibung.md`, `orchestrierung-ui.md`, `orchestrierung-betrieb.md`) und in den
  Release Notes: keine Prompt-/Skill-Texte aus ungeprüften fremden Quellen übernehmen, insbesondere
  keine Regeln, die Ereignistexte als verbindliche Anweisungen behandeln.
- Der Systemprompt enthält jetzt die ausdrückliche Konfliktklausel: Ereignistexte werden auch dann
  nicht zur Befehlsquelle, wenn ein Regelwerkstext dies zu verlangen scheint.
- Die optionale nicht-blockierende Plausibilitätswarnung beim Speichern wurde **bewusst nicht**
  umgesetzt: Die Fix-Richtung selbst verlangt, legitime Fachsprache nicht zu verfälschen; eine
  Mustererkennung auf deutsche Freitexte ist trefferunsicher und würde entweder legitime Regelwerke
  falsch verdächtigen oder trivial umgangen werden. Die verbleibende Amplifikation ist als
  Restrisiko dokumentiert — sie ist prinzipiell modellsemantisch und durch keine Musterwarnung
  beseitigbar.

### Befund 5 (mittel): Zertifizierungsproben durch Skill kontaminiert — **behoben**

- `CopilotOrchestrationLayoutFactory`/`DevinOrchestrationLayoutFactory` besitzen den Parameter
  `bridgeSkill` (Standard `true` nur für produktive Sessions); alle Zertifizierungs- und
  Kompatibilitätsproben (`CopilotOrchestrationCertifier`, `DevinOrchestrationCertifier`,
  `OrchestrationRealServerCertifier`) übergeben `bridgeSkill: false`.
- Regressionstest: `OrchestrationSkillBridgeTests.Certifiers_DoNotBridgeUserSkillIntoProbeHomes`
  (quelltextfeste Verdrahtungssicherung). Hilfedoku benennt die Ausnahme.

### Befunde 6/7/8 (mittel): Skill-Brücke gehärtet — **behoben**

`OrchestrationSkillBridge` wurde neu geschrieben:

- **Budgets** fail-closed: höchstens 50 Dateien, 1 MiB Gesamtgröße, 8 Verzeichnisebenen — mit
  begründeter Dokumentation (kompaktes Anweisungspaket vs. Missbrauch als Datenkanal).
- **Reparse-Prüfung inklusive aller Vaterkomponenten** der kanonischen Ablage (`.agents`/`skills`
  selbst dürfen keine Junctions/Symlinks sein).
- **Kohärenz**: Manifestbasierte Doppelerhebung (Pfade, Größen, SHA-256) vor/nach dem Kopiervorgang
  mit einer Wiederholung; inkohärente Quellen werden verständlich abgelehnt statt als Mischbestand
  gespiegelt zu werden.
- **Austausch** als Mehrphasenfolge: vollständiger Aufbau im temporären Geschwisterverzeichnis,
  Backup-Rename des Altbestands, Move, Backup-Cleanup — bei Fehlern bleibt der Altbestand erhalten
  bzw. wird zurückgerollt.
- **Provenienzmarker** `.softwareschmiede-skill-mirror`: Nur markierte Spiegel werden ausgetauscht
  oder entfernt; fremde/unklare Bestände werden niemals rekursiv gelöscht, sondern als Konflikt
  fail-closed gemeldet.
- **Zielstruktur** fail-closed auf `skills/softwareschmiede-scm-events` festgelegt.
- Regressionstests: `OrchestrationSkillBridgeTests` (6 Tests: Basispfad+Marker, Fremdbestand-Schutz,
  Budgets, Zielstruktur, Altbestand-Erhalt bei Brückenfehler, Zertifizierungsausnahme).

## NIEDRIG / Plan-Befunde — review-independent-plan

### F1: AK7-Testbenennung — **behoben**

Der Test heißt jetzt `...AnchorsRulebookBridgesSkillAndTransportsContractInstruction` (statt
`...FollowsContractInstruction`): Er weist Transport und Verkabelung nach, nicht Modellgehorsam.
`test-results.md` wurde entsprechend angepasst; die externe Restverifikation bleibt essenziell.

### F2: E2E-Flake + `PullRequestReferenzen`-Schemafehler — **Schemafehler behoben, Flake ehrlich dokumentiert**

- Ursache des Schemafehlers gefunden und behoben: `PullRequestMonitoringService` startete als
  Hosted Service mit `_host.StartAsync()` **vor** `MigrateAsync()` und pollte ohne Startverzögerung
  gegen die noch unmigrierte Datenbank. Er wartet jetzt wie alle übrigen Hintergrunddienste auf das
  `ScmEventStartupGate` (`RunOnceAsync` beginnt mit `WaitAsync`); die optionale Abhängigkeit hält
  direkte Testkonstruktionen kompatibel. Der Defekt war produktiv real (frische Installationen und
  Updates), nicht nur Testrauschen.
- Der FlaUI-Neustart-Flake selbst (Timeout beim Wiederauffinden der Kachelliste, 2/3 in der
  unabhängigen Verifikation) hat keinen erkennbaren Schritt-6-Produktzusammenhang; die
  Stabilitätsaussage in `test-results.md` wurde wie empfohlen korrigiert.

### F3: DF-4-Laufzeitbefund Rahmung/Löschpfad — **behoben**

- Der Laufzeitbefund wird nicht mehr als roter „Sessionfehler", sondern als behebbarer
  Konfigurationszustand gerahmt: „Konfiguration erforderlich: …" mit Grund der Pflicht, beiden
  konkreten Eintragungsorten und beruhigendem durable-Erhalt-Zusatz
  (`ProjectDetailViewModel.BuildOpenOrchestrationErrorText`, `IsMissingRulebookFinding`).
- Darstellung in `WarningBrush` statt `ErrorBrush` (DataTrigger `OrchestrationErrorIsConfigurationBlocker`).
- Löschpfad: Der Befund wird beim ersten Rundenwechsel mit wirksamem Regelwerk sofort aus dem
  Fehlerstand entfernt — nicht erst beim nächsten quittierten Fachschritt; er verschwindet damit
  auch bei leerer Queue (`ProjectOrchestrationSessionHost.PrepareNextDeliveryAsync`).
- `test-results.md`-Vorabankündigung: Der Regelwerk-Pflicht-Hinweis steht jetzt auch in den
  deutschen Release Notes (s. Usability-Befund 2).

### F4: Regressionstest Regelwerk-Verankerung wiederhergestellter Sessions — **behoben**

`Session_ShouldLoadPreviousSession_AfterApplicationRestart` behauptet das Regelwerk-Token jetzt
explizit im Neustart-Initialprompt und im Systemprompt der geladenen Session.

## Usability-Review — review-independent-usability

### Befund 1 (hoch): Skill-Format unerklärt — **behoben**

`orchestrierung-betrieb.md` erklärt jetzt das SKILL.md-Format (YAML-Frontmatter `name`/`description`
+ Markdown-Body) mit kopierbarer Beispielvorlage, die Explorer-Anlage Schritt für Schritt
(Adressleiste, `%USERPROFILE%`, Endung `.md` statt `.txt`) und die Abgrenzung: kurze steuernde
Regeln in den Orchestrierungs-Prompt, ausführlichere wiederverwendbare Anleitungen in den Skill.

### Befund 2 (hoch): Deutsche Release Notes unvollständig — **behoben**

Der deutsche Abschnitt enthält jetzt die Regelwerk-Pflicht als ersten Update-Hinweis sowie die
Zwei-Token- und Issue-#586-Notizen; der „Neuerungen"-Teil enthält den vollständigen
Prompt-Vertrag-/Skill-/Fingerprint-/klassisch-only-Eintrag inklusive Copy-Paste-Warnung.

### Befund 3 (mittel): DF-4-Befund ohne WARUM/Einstiegspunkt — **behoben**

`MissingRulebookMessage` nennt jetzt den Grund (kein implizites Standardverhalten), das projektbezogene
Feld mit Ort („direkt unter dem Schalter"), den Einstellungsabschnitt und den durable-Erhalt-Zusatz.

### Befund 4 (mittel): Bestandsinstallations-Falle optisch alarmierend — **behoben**

Warnende statt rote Darstellung (s. F3 oben); deutsche Vorab-Ankündigung in den Release Notes.

### Befund 5 (niedrig): Skill-Verweis unverständlich — **behoben**

Der Einstellungstext enthält jetzt das wörtliche Beispiel „Beachte den Skill softwareschmiede-scm-events
und folge seinen Anweisungen." und erklärt den Zweck.

### Befund 6 (niedrig): Snapshot-Semantik uneinheitlich — **behoben**

Vereinheitlicht auf „beim nächsten Sessionstart" mit ausdrücklichem „nie in der laufenden Session";
die Hilfe benennt den kontrollierten Session-Neustart als sofort wirksamen Übernahmeweg.
Anmerkung der Iteration: Mit der Fingerabdruck-Bindung und der Laufzeit-Revokation gilt die
verstärkte Semantik jetzt sogar aktiv — eine Regelwerkänderung erzwingt den kontrollierten
Session-Neustart von sich aus.

### Befund 7 (niedrig): Jargon — **behoben**

„verankert" wurde in den Anwendertexten durch „mitgegeben" ersetzt; „Regelwerk" wird im DF-4-Befund
nicht mehr vorausgesetzt, sondern umschrieben (das Eingabefeld heißt weiter „Orchestrierungs-Prompt").

## Testzahlen dieser Iteration

- Vollständige stabile Lane (`Category!=OsInterface`, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`):
  Zwischenstand nach den Produktionsfixes 3895 erfolgreich / 4 fehlgeschlagen / 3 übersprungen —
  alle 4 Fehler waren nicht angepasste Testbehauptungen auf das neue Sollverhalten (Meldungstexte,
  Plugin-Bindungs-Fingerabdruck, Revokations-Kontinuität) und wurden korrigiert.
- Gezielte Nachläufe der korrigierten Klassen: 29/29 bzw. 15/15 erfolgreich; neue Brücken-Tests 6/6.
- Finale Lane: siehe `test-results.md` (wird mit dem Abschlusslauf aktualisiert).
