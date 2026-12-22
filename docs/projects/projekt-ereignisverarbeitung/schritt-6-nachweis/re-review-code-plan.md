# Re-Review (unabhängig, skeptisch) — Review-Iteration Schritt 6

Geprüfter Stand: Branch `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`, HEAD `94b41713`
(„fix: review-iteration schritt 6 — fail-closed-regelwerkschutz, vertragskontext-bindung,
skill-bruecken-haertung"). Gegenstand: Verifikation der in `review-iteration.md` behaupteten
Behebungen der Befunde aus `review-independent-code.md` / `review-independent-plan.md` am realen
Code. Methode: statische Codereview (keine eigene Testausführung in diesem Review; die Testzahlen
aus `test-results.md` wurden plausibilisiert, aber nicht reproduziert).

## Verifikation der Erstbefunde

### HOCH 1: `list_project_events` bei fehlendem Regelwerk — **verifiziert behoben**

- `OrchestrationMcpToolService.ListProjectEventsAsync` (Zeilen 170–194) prüft je Aufruf frisch
  `IsSmartOrchestrationEnabledAsync` **und** `HasEffectiveOrchestrationRulebookAsync` und liefert
  fail-closed `ORCHESTRATION_DISABLED` bzw. `ORCHESTRATION_RULEBOOK_MISSING` (wiederholbarer
  Fehler), bevor irgendeine Zeile gelesen wird. Kein Datenleak im Fehlerfall.
- Regressionstest `ListProjectEvents_WithoutRulebook_ExposesNoEventData_UntilRulebookCaptured`
  existiert und behauptet zusätzlich die Sofortwirkung der Nacherfassung ohne Neustart.
- Die mutierenden Werkzeuge bleiben offen — das ist die dokumentierte, fachlich begründete
  Zwischenprompt-Ausnahme und wurde im Erstreview nicht als Lücke bewertet, solange die
  Ereignisexposition gesperrt ist. **Aber siehe Neubefund R1.**

### HOCH 2: Untrusted-Markierung an der Ergebnisgrenze — **verifiziert behoben (mit ehrlich deklariertem Restrisiko)**

- `untrusted: true` an den JSON-Elementen, `UntrustedContentNotice`-Konstante in den Ergebnissen,
  Werkzeugbeschreibungen und Systemprompt erweitert.
- `orchestrierung-betrieb.md` deklariert korrekt, dass dies Modellcompliance-Mitigation ist, keine
  erzwingbare Grenze. Diese Einordnung ist ehrlich und wurde im Erstreview genau so gefordert.
- Restrisiko bleibt bestehen und ist akzeptiert: Die Kennzeichnung steht im selben untrusted
  Kontextstrom wie die Daten; ein kompromittiertes/überlistetes Modell kann sie ignorieren. Die
  wirksame Schutzschicht ist nach wie vor die Schnittstelle selbst (kein direkter Schreibzugriff,
  koordinierte Services, Audit).

### HOCH 3: Regelwerk-Revokation über `session/load` — **überwiegend verifiziert, mit zwei Abstrichen (R2, R3)**

Verifiziert:

- Migration `20261222062838_AddOrchestrationSessionFingerprint` ist rein additiv (nullable
  TEXT-Spalte, MaxLength 128 — `governed-sha256:` + 64 Hex = 81 Zeichen, passt) und liegt korrekt
  in `src/Softwareschmiede/Migrations/`. Altbestand ohne Fingerprint → einmaliger kontrollierter
  Neuaufbau, durable Arbeit bleibt führend (`ResetUnfinishedToPendingAsync`).
- `session/load` nur bei exaktem Fingerprint-Match; bei Abweichung Neuaufbau ohne Ladeversuch,
  Audit `session-fingerprint-mismatch`. Der Test `Session_ShouldLoadPreviousSession_AfterApplicationRestart`
  belegt mit `GEAENDERTES-REGELWERK-42`, dass das alte Regelwerk nicht fortwirkt.
- Laufzeit-Revokation in `PrepareNextDeliveryAsync`: turn-sicherer Neustart bei Regelwerksänderung
  (nur wenn `!completing` und nicht prompt-only), kontrollierte evidenzgebundene Beendigung bei
  Verlust der Steuerungsgrundlage (`RevokeGovernedSessionContractIfNeededAsync`, Audit
  `session-contract-revoked`). Der Teardown läuft über dieselbe Schritt-4-Infrastruktur
  (`TeardownSessionAsync`, PendingTeardownReferences, Reaper); `EnsureTeardownEvidenceAllowsNewSessionAsync`
  hält Ersatzstarts bei unbewiesenem Teardown zurück — kein Umgehen der Serienbedingung.
- Beim kontrollierten Abschluss wird bewusst nicht revoziert (kommentierte Abwägung:
  Abschlusslogik nicht konkurrierend unterbrechen); der Fingerprint wird bei
  `CompleteControlledCompletionAsync` mit-nullgestellt. Plausibel.
- Token-Lebenszyklus des MCP-Servers fail-closed über Prozessneustarts hinweg
  (`OrchestrationMcpServer.AuthenticateAsync`, Zeilen 282–299): persistierte, nie widerrufene
  Tokens werden nach einem Neustart nicht rehydriert — ein verwaister Agent eines abgestürzten
  Prozesses bleibt ungültig. Vorgängertokens werden bei Neuregistrierung widerrufen; verspätete
  Erstregistrierung nach Widerruf wird abgelehnt. Sauber.

Abstriche: siehe Neubefunde R2 (Revokation nicht monoton) und R3 (Audit ohne Session-Bezug).

### MITTEL 4: Copy-Paste-Amplifikation — **verifiziert behoben als Mitigation/Doku**

Warnungen in XAML/Hilfe/Release Notes, Konfliktklausel im Systemprompt, bewusster Verzicht auf
Mustererkennung mit nachvollziehbarer Begründung. Restrisiko prinzipiell verbleibend — wie im
Erstreview prognostiziert, nicht vollständig schließbar.

### MITTEL 5: Zertifizierungsproben durch Skill kontaminiert — **verifiziert behoben**

Alle Zertifizierer (`CopilotOrchestrationCertifier` an beiden Stellen,
`DevinOrchestrationCertifier`, `OrchestrationRealServerCertifier` an beiden Stellen) übergeben
`bridgeSkill: false`. Produktive Backends nutzen den Default `true` — korrekt. Quelltextfester
Regressionstest `Certifiers_DoNotBridgeUserSkillIntoProbeHomes` vorhanden.

### MITTEL 6/7/8: Skill-Brücke — **verifiziert gehärtet, Restrisiko R4**

Reparse-Prüfung aller Vaterkomponenten, Budgets (50 Dateien / 1 MiB / 8 Ebenen),
SHA-256-Manifest-Doppelerhebung mit Wiederholung, Mehrphasen-Austausch mit Backup-Rename,
Provenienzmarker mit fail-closed Fremdbestand-Schutz, feste Zielstruktur. 6 Regressionstests.
Restrisiko: siehe R4.

### Plan-Befunde F1–F4 — **verifiziert behoben**

- F1: Umbenennung des AK7-Tests korrekt und ehrlich (Transport/Verkabelung, nicht Modellgehorsam).
- F2: `PullRequestMonitoringService` wartet jetzt auf das optionale `ScmEventStartupGate`
  (nullable ctor-Param hält Testkonstruktionen kompatibel); `App.xaml.cs` öffnet das Gate nach
  `MigrateAsync()`. Der produktive Defekt (Pollen gegen unmigrierte DB bei frischen
  Installationen) war real und ist sauber behoben. Keine neue Deadlock-Reihenfolge, da alle
  Hintergrunddienste dasselbe eine Gate nutzen. Der FlaUI-Neustart-Flake ist ehrlich als
  produktfremd dokumentiert — nachvollziehbar.
- F3: `OrchestrationErrorIsConfigurationBlocker` steuert die WarningBrush-Darstellung; der Befund
  wird in `PrepareNextDeliveryAsync` bei wirksamem Regelwerk sofort aufgelöst, auch bei leerer
  Queue. Verifiziert.
- F4: Neustart-Test behauptet Regelwerk-Token im Initialprompt und Systemprompt. Verifiziert.

## Neue Befunde dieses Re-Reviews

### R1 (mittel): Prompt-only-Sessions werden bei Regelwerk-Aktivierung ohne offene Ereignisarbeit nicht umgestellt — `list_project_events` öffnet sich trotzdem

Der modus-/regelwerkgebundene Übergang prompt-only → governed findet ausschließlich in
`PrepareNextDeliveryAsync` statt, wenn tatsächlich Ereignisarbeit ansteht. Szenario: Ein Projekt
hat eine laufende prompt-only-Session (legitime Zwischenprompt-Arbeit), der Anwender aktiviert die
smarte Orchestrierung mit wirksamem Regelwerk, aber es liegt **keine** offene Ereignisarbeit vor
(nur abgeschlossene/historische Ereignisse in der Datenhaltung). Dann:

- bleibt die prompt-only-Session unbefristet erhalten — ohne je das Regelwerk verankert bekommen
  zu haben (kein governed Initialprompt, Fingerprint `prompt-only`),
- `list_project_events` öffnet sich aber sofort, weil die Sperre nur den globalen Projektzustand
  (Schalter + wirksames Regelwerk) prüft, nicht den Modus/Fingerprint der abfragenden Session.
  Die Session kann damit sämtliche historischen Ereignisdaten lesen — ohne dass das Regelwerk in
  ihrem Vertragskontext existiert.

Der einzige Schutz ist erneut Modellcompliance (der prompt-only Initialprompt untersagt
Ereignisverarbeitung) — genau die Schutzart, deren alleinige Verlasslichkeit HOCH 1/2 gerade
reduzieren sollten. Die Kerninvariante „Ereignisdaten werden nur in regelwerkverankerten Sessions
exponiert" ist in diesem Korridor verletzt; der Korridor kann bei Projekten ohne neue Ereignisse
unbegrenzt offenstehen.

Fix-Richtung: Entweder Session-Modus/Fingerprint in die Autorisierung von `list_project_events`
einbeziehen (die Session-Registration des MCP-Servers kennt die Session-Id; eine Modus-Eigenschaft
müsste durchgereicht werden) oder den Übergang bei Aktivierung/Regelwerk-Eintragung unabhängig von
offener Ereignisarbeit erzwingen (prompt-only-Session evidenzgebunden beenden, sobald das Projekt
regelwerkgesteuert wird — die Zwischenprompt-Ausnahme endet fachlich mit Eintritt der
Steuerungsgrundlage).

### R2 (mittel): Revokation ist nicht monoton — identisches Regelwerk nach Entzug/Wiederherstellung nimmt die alte Konversation wieder auf

Der Fingerprint ist ein reiner Inhaltshash des Regelwerks. Szenario: Regelwerk wird entfernt (oder
Projekt deaktiviert) → governed Session wird kontrolliert beendet, Fingerprint bleibt
`governed-sha256:<hashA>` in der Datenhaltung. Ohne dass eine Zwischenprompt-Session den
Fingerprint überschreibt, wird anschließend exakt dasselbe Regelwerk wieder eingetragen (oder das
Projekt mit unverändertem Regelwerk reaktiviert). Der Fingerprint-Match ist dann exakt —
`session/load` nimmt die **alte, revozierte Konversation** wieder auf, inklusive allen darin
akkumulierten, potenziell injizierten Kontext.

Die Iterationsbehauptung „der alte Vertragskontext wirkt nicht fort" gilt damit nur für den Pfad
mit Zwischenprompt-Überschreibung oder geändertem Regelwerk — nicht für den
Entzug-und-identische-Wiederherstellungspfad. Wenn Revokation als Kontext-Austreibung gemeint ist
(und die Iterationsdoku rahmt sie genau so), braucht es eine monotone Generationskomponente
(z. B. Revokationszähler/Nonce im Fingerprint), nicht nur den Inhaltshash. Gegenrede: Bei
identischem Regelwerk ist der verankerte Vertrag fachlich derselbe; die Aufnahme verletzt dann
keine Regelwerk-Aktualität, wohl aber die Revokations-Erwartung. Mindestens die Dokumentation
(`review-iteration.md`, Hilfe) muss diese Semantik ehrlich einordnen; sicherer ist die
Generationslösung.

### R3 (niedrig): Revokations-/Neustart-Audit ohne Session-Bezug

`session-contract-revoked` und `session-rulebook-changed-restart` werden nach dem Teardown
aufgezeichnet — zu dem Zeitpunkt ist `_sessionKey`/die ACP-Session bereits geräumt, sodass die
Audit-Einträge die beendete Session nicht mehr identifizieren. Die Nachvollziehbarkeit („welche
Session wurde revoziert?") ist eingeschränkt. Fix: Schlüssel vor dem Teardown sichern und ins
Audit übernehmen.

### R4 (niedrig, akzeptabel): TOCTOU-Restfenster in der Skill-Brücke

Die Manifest-Kohärenzprüfung erhebt die Quelle vor und nach dem Kopieren (mit einer Wiederholung).
Eine Quelle, die erst nach der zweiten Erhebung, aber während/​nach des Kopierens mutiert, kann
weiter inkohärent gespiegelt werden. Da die Skill-Quelle ohnehin anwenderhoheitlich ist
(`%USERPROFILE%`), ist das Restrisiko klein und die Härtung insgesamt dem Befund angemessen — es
ist aber kein vollständig geschlossenes Fenster und sollte als solches dokumentiert bleiben.

## Bewertung der Testaussagen

- Die finalen Zahlen in `test-results.md` (stabile Lane 3905/3908, 0 Fehler, Format sauber) wurden
  in diesem Review nicht reproduziert. Die plausibilisierten Teilnachweise (Testexistenz,
  Behauptungsinhalte der genannten Tests) stimmen mit dem Code überein.
- Der offene FlaUI-E2E-Flake `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`
  (Kachellisten-Wiederauffinden nach Neustart) ist korrekt als produktfremd eingeordnet — es gibt
  keinen erkennbaren Schritt-6-Zusammenhang, und die ehrliche Dokumentation ist dem Verstecken
  vorzuziehen.
- Testlücke zu R1/R2: Es existiert kein Test, der den Übergang prompt-only → governed **ohne**
  offene Ereignisarbeit oder die Wiederherstellung identischen Regelwerks nach Revokation
  behauptet. Beide Korridore sind derzeit unbelegt.

## Gesamturteil

**Nicht freigabefähig im jetzigen Stand** — aber nah dran. Die drei HOCH-Befunde der Erstreview
sind in ihrem Kern verifiziert behoben, und die Umsetzungsqualität (fail-closed Token-Lebenszyklus,
evidenzgebundene Teardowns, gehärtete Skill-Brücke, ehrliche Restrisiko-Dokumentation) ist hoch.
Zwei mittelschwere Lücken verbleiben jedoch genau in der Kerninvariante dieses Schritts:

- **R1** erlaubt Ereignisexposition in einer niemals regelwerkverankerten Session über einen
  potenziell unbegrenzten Korridor — das ist dieselbe Befundklasse wie HOCH 1, nur eine Ebene
  verlagert (Projektzustand statt Sessionvertrag als Autorisierungsgrundlage).
- **R2** unterläuft die behauptete Revokationswirkung auf dem
  Entzug-und-identisch-Wiederherstellen-Pfad.

Beide sind mit überschaubarem Eingriff schließbar (Modus in die MCP-Autorisierung bzw.
Generationskomponente in den Fingerprint; R3/R4 als Nachzügler). Nach deren Behebung und einem
belegenden Regressionstest je Korridor ist der Schritt aus Sicht dieses Reviews freigabefähig.
