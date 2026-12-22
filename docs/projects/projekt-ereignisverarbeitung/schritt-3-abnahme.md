# Unabhängige Abnahme — Entwicklungsschritt 3: Zuverlässiger Abruf und ehrliche Aktivierung der smarten Orchestrierung

**Prüfer:** unabhängiger Abnahme-Prüfer — weder an der Umsetzung noch an den Review-Iterationen beteiligt.
**Datum:** 2026-12-23
**Geprüfter Stand:** Branch `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`, HEAD `4e731808` (ausgecheckt, unverändert — keine Commits, keine Produktivcode-Änderungen durch diese Prüfung).
**Methode:** Am realen Code verifiziert, nicht auf Selbstauskünfte gestützt: Zentrale Behauptungen des Nachweispakets (`schritt-3-nachweis/`) stichprobenartig selbst am Code geprüft, die stabile Testlane und die Server-Testlane **selbst synchron ausgeführt und abgewartet**, das Format-Gate selbst ausgeführt, sicherheitskritische Tests auf echte Asserts gelesen, skeptische Gegenproben (a)/(b)/(c) eigenständig durchgeführt.

---

## Urteil je Akzeptanzkriterium

### AK1 — Aktivierungszertifizierung prüft End-to-End-Abholfähigkeit: **ERFÜLLT** (selbst codeverifiziert)

- `src/Softwareschmiede/Application/Services/SmartOrchestrationPullProbe.cs` — Probe-Abruf der Pending-Schnittstelle mit deklarierter Consumer-Art `SmartOrchestration` (Z. 94), vier typisierte Ausgänge. Selbst verifiziert: Fehlendes Smart-Token löst **keinen** Netzaufruf aus und meldet `NotConfigured` mit Provisionierungspfad (Z. 82-87); Pending-404 ist permanent mit URL-/Versionsanleitung (Z. 104-110); 400/401/403 permanent mit serverseitigem Detail; 5xx/Netzwerk transient; Protokollversion-Mismatch permanent mit eigener Ursache.
- **Seitenefektfreiheit selbst serverseitig verifiziert:** `server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs` (`MapGet("/pending")`) → `ScmWorkOrderStore.ListAvailableCoreAsync` (Z. 324+) ist eine reine `AsNoTracking`-Lesabfrage — kein Claim, keine Mutation. Die Probe ist echt seitenefektfrei.
- `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs:179-214` — die Probe ist fester Gate-Bestandteil; nicht auswertbare Probe-Ausnahmen werden fail-closed als `TransientFailure` behandelt (Z. 187-193), **niemals** als Erfolg. Bei Verweigerung bleibt der Modus unverändert (`ScmProcessingModeChangeResult(false, previous, previous, …)`, Z. 379-381) — ein „erfolgreich aktiviert" bei funktional totem Pull ist strukturell ausgeschlossen. Ein Warn-und-trotzdem-Pfad existiert nicht — die strengere der beiden AK1-Alternativen („fehlschlagen") ist durchgehend umgesetzt.
- Testabgesichert mit echten Asserts (selbst gelesen): `ScmProcessingModeServicePullProbeGateTests` — u. a. `ValidateSmartActivation_PermanentPullProbeFailure_DeniesWithCauseAndGuidance` (#586-Originalbefund), `TransientPullProbeFailure_DeniesWithDistinctReason`, `PullProbeSkipped_WhenCheapChecksAlreadyDeny` mit `pullProbe.CallCount`-Assertion. Keine Scheintests.

### AK2 — Laufzeitstatus unterscheidet transient/permanent mit Ursache + Handlungsanleitung: **ERFÜLLT** (selbst codeverifiziert)

- `src/Softwareschmiede/Application/Services/ScmWorkOrderPullErrorClassification.cs` — zentrale Klassifizierung: 400/401/403 permanent; Netzwerk/Timeout/5xx/sonstige transient; fail-safe-Richtung „im Zweifel transient" (keine Eskalation auf Vermutung); Pending-404/Auftrags-404-Trennung und 429-Begründung in der XML-Doku verbindlich dokumentiert.
- `ScmSmartWorkOrderPullService.ReportPermanentRejection` (Z. 434-501) — vier differenzierte Handlungsanleitungen (consumerKind-Konflikt / Token ungültig-widerrufen / Endpunkt fehlt / generisch), alle mit der Zusicherung „Ihr Relay-Token (Push und klassischer Abruf) bleibt davon unberührt" und der ehrlichen Eskalations-/Heilungsbeschreibung. Die transiente Gegenmeldung (Z. 271-274) ist textlich unverwechselbar („derzeit nicht erreichbar … wird automatisch im Minutentakt wiederholt"). Tests assertieren beidseitig — positive wie negative Textnachweise (`NotContain("derzeit nicht erreichbar")` beim permanenten Fall und umgekehrt), z. B. `RunOnceAsync_PermanentConsumerKindRejection_ReportsCauseAndGuidance` (selbst gelesen, Z. 622-632).
- Die Meldung ist stehend (Deduplikation mit erstem Sichtbarkeitszeitpunkt in `SmartOrchestrationRuntimeStatus.ReportError`) und wird erst durch einen zyklusweit fehlerfreien Lauf gelöscht (Z. 168-183) — kein vorzeitiges Verschwinden durch einen erfolgreichen Folgebatch (Re-Review-Befund W4 der Iteration, am Code verifiziert geschlossen).

### AK3 — Permanente Ablehnungen eskaliert, transiente weiter automatisch: **ERFÜLLT** (selbst codeverifiziert)

- Eskalationsarithmetik selbst nachgerechnet: `ComputeSuspension` (Z. 88-94) → 2¹=2, 4, 8, 16, 32, Kappung 60 min; während der Sperre kein Netzaufruf (Z. 140-144); höchstens eine Stufe pro Zyklus über `_escalationRaisedThisCycle` (Z. 448-456); Reset erst bei protokollkompatiblem Pending-Erfolg **und** zyklusweit ohne permanente Ablehnung (Z. 168-176) — die in Review-Runde 1 beanstandete 2-Minuten-Endlosschleife bei auftragsbezogenen Ablehnungen ist real beseitigt.
- Protokollversion-Mismatch eskaliert ebenfalls (Z. 285-299) — die ehemalige Inkonsistenz Probe/Laufzeit (Plan-Review R2) ist geschlossen.
- **Konfigurationskorrektur-Heilung (W2) selbst verifiziert:** Verbindungs-Fingerabdruck-Vergleich (Z. 121-133) setzt die Sperre bei Token-/URL-Änderung oder Modus-Reaktivierung sofort zurück — der Reset liegt **vor** dem Suspension-Frühreturn, greift also mitten in einer 60-Minuten-Sperre. Der Fingerabdruck enthält das Token und wird nachweislich nirgends protokolliert.
- Transiente Fehler: keinerlei Eskalation, unveränderter Minutentakt — testbelegt durch `RunOnceAsync_TransientFailure_ReportsUnreachableAndRetriesMinutely` (mit `FakeTimeProvider` und HTTP-Aufrufzählung, selbst gelesen — echte Zähl-Assertierung `PendingRequestCount.Should().Be(2)` etc.).
- Eskalationstests sind substanziell, keine Scheintests: `EscalatesInsteadOfMinutelyRetry` zählt reale Harness-Requests über manipulierte Zeit; `OrderLevelPermanentRejection_EscalatesAcrossCyclesDespiteSuccessfulPending` belegt das Nicht-Resetten durch Pending-Erfolg (2→4 min) und die Heilung erst nach sauberem Zyklus; `TokenCorrection_ResetsEscalationImmediately` und `ModeReactivation_ResetsEscalation` belegen die W2-Heilungspfade.

### AK4 — Entscheidungen getroffen, implementiert, dokumentiert: **ERFÜLLT** (selbst codeverifiziert)

- Die drei Anwenderentscheidungen vom 2026-12-22 sind in `schritt-3-entscheidungen.md` dokumentiert (Zwei Tokens saubere Trennung / manuelle Provisionierung / automatische Diagnose genügt) und exakt so implementiert:
  - **Zwei-Token-Modell:** `RelayTokenCredentialResolution` ist die einzige Zuordnungsstelle. Repoweiter grep durch diesen Prüfer über alle produktiven Verbraucher: Push (`RemoteStatusRelayService.cs:178`), klassischer Pull (`ScmWorkOrderPullService.cs:80`), Admin-API (`GitHubAppAdminService.cs:145`) → `ResolveMainToken`; Probe (`SmartOrchestrationPullProbe.cs:74`) und smarter Laufzeit-Pull inkl. Claim/Release/Completion (`ScmSmartWorkOrderPullService.cs:212`) → `ResolveSmartOrchestrationToken`. Kein einziger produktiver Direktzugriff auf die Credential-Ziele außerhalb der Persistenz im `SettingsViewModel`. Kein Fallback in keine Richtung — testbelegt: `ProbeAsync_MainTokenWithoutSmartToken_IsNotConfiguredWithProvisioningGuidance` assertiert `handler.RequestCount.Should().Be(0)` (gar kein Netzaufruf ohne Smart-Token); `ProbeAsync_BothTokensStored_UsesSmartTokenNotMainToken` assertiert den Bearer.
  - **Manuelle Provisionierung:** kein Client-Code ruft die serverseitige consumer-kind-Umstell-API automatisch auf; die Handlungsanleitungen beschreiben den manuellen Pfad in der Server-Administration.
  - **Bestandsinstallationen:** kein Kopier-/Migrationscode des Haupttokens in den Smart-Slot existiert (grep-verifiziert) — unvollständige Konstellationen werden ausschließlich durch die ehrliche Diagnose erfasst, exakt der Anwenderentscheidung.
  - **Einstellungs-UI:** `SettingsView.xaml` — eigenes Feld „Token für die smarte Orchestrierung" im Abschnitt Remote-Übersicht mit Haupttoken-Persistenzmuster; visueller Nachweis `screenshots/smart-orchestration-token-section.png` von diesem Prüfer gesichtet: zeigt den Bereich echt (Feld sichtbar, Erklärtexte mit Entfernen-Anleitung).

### AK5 — Koexistenz-Nachweis: **ERFÜLLT** (selbst codeverifiziert)

- Serverseitig echt (selbst gelesen): `server/Softwareschmiede.StatusServer.Tests/Relay/SmartTokenCoexistenceTests.SmartToken_ServesSnapshotPushAndSmartPull_Simultaneously` baut eine **echte SignalR-Hub-Verbindung** über den TestServer auf, durchläuft `RegisterInstance` (Accepted-Assert) und `PushSnapshot` mit dem Smart-registrierten Token und ruft anschließend mit demselben Token `GET /pending?consumerKind=SmartOrchestration` erfolgreich ab — in einem Test, also gleichzeitig nutzbar. Negativbeleg `SmartToken_ClassicPullRemainsFailClosed`: die Pull-Trennung bleibt fail-closed; die #586-Falle war eine Pull-Frage, nie eine Push-Eigenschaft.
- Clientseitig: `SmartTokenCoexistenceClientTests` — Bearer-Capture-Harness belegt Smart-Token im smarten Pfad trotz abweichendem Haupttoken; unabhängige Auflösung/Entfernung ohne Fallback in beide Richtungen; Reflexionsbeleg der Consumer-Art-Agnostik des Push-Clients. Alle drei Tests im selbst ausgeführten Lauf bestanden.
- Einordnung: Der clientseitige Teil ist Vertrags-/Harness-Ebene; die Koexistenzfrage ist aber eine Server-Semantik, die der serverseitige Test real durchläuft. Der endgültige reale Nachweis gegen den produktiven Server ist bewusst AK6 (extern).

### AK6 — extern, nicht Teil dieser Abnahme

Korrekt in `pending-verification.md` registriert (Zeile 3, inkl. Zwei-Token-Voraussetzung und Abhängigkeit vom produktiven Schritt-2-Deployment).

---

## Skeptische Gegenprobe

### (a) Kann ein Fehlfall noch lautlos oder irreführend enden?

- **Unklassifizierte Pfade weitgehend geschlossen:** Nicht parsebares Erfolgs-JSON wird seit der Korrekturiteration in eine klassifizierbare `ScmWorkOrderPullApiException` gekapselt (`ScmWorkOrderPullClient.cs:111-124`, inkl. korrekter `OperationCanceledException`-Vorfilterung) — der frühere stille Minutentakt nur im Log (Plan-Review R1) ist beseitigt, testbelegt durch `GetPendingAsync_MalformedSuccessBody_ThrowsClassifiableApiException` (assertiert zusätzlich `IsPermanentRejection == false` — keine Eskalation auf Vermutung). Nicht-objektartiges Fehler-JSON maskiert die Klassifizierung nicht mehr (Z. 159-160).
- **Falsche transient/permanent-Zuordnung:** Die einzige bewusste Grenzentscheidung ist HTTP 429 → transient ohne Retry-After-Auswertung — in der XML-Doku begründet (moderater Minutentakt liegt ohnehin unter üblichen Rate-Limits) und vom Prüfer als vertretbar bewertet. Alle vertragsrelevanten Zuordnungen (400/401/403 permanent, 5xx/Netzwerk/Timeout transient, Pending-404 permanent, Auftrags-404 Fachfall) sind code- und testverifiziert korrekt.
- **Verbleibender Restpfad (Residualrisiko, kein AK-Verstoß):** Eine wirklich unerwartete Defekt-Ausnahme (kein Kommunikationsfehler — z. B. ein Programmierfehler in der Zykluslogik) entkommt der Pull-Klassifizierung weiterhin und landet nur im generischen `PeriodicBackgroundService`-Log, ohne UI-Laufzeitstatus. Das betrifft die Defekt-Klasse, nicht die AK2-Gegenstände (Server-Erreichbarkeit/-Ablehnung), und entspricht der Bestandsarchitektur aller Hintergrunddienste. Ingestion-Fehler einzelner Aufträge sind dagegen vollständig intern behandelt (Failed-Endmeldung an den Server statt Ausnahme).
- **Irreführung:** nicht gefunden. Im Gegenteil assertieren die Tests aktiv das *Fehlen* irreführender Texte (z. B. `NotContain("derzeit nicht erreichbar")` im permanenten Fall).

### (b) Kann das Zwei-Token-Modell durchlässig werden?

- **Kein Pfad nutzt das falsche Token:** repoweiter grep durch diesen Prüfer (siehe AK4) — alle fünf Verbraucher korrekt zugeordnet, keine Ausnahme, keine Totcode-Reste des Ein-Token-Modells. Kein stiller Fallback in keine Richtung — mit `RequestCount == 0`-Assert testbelegt.
- **Token-Spiegelung:** Serverkontrollierte Fehlertexte werden an der einzigen Quelle (`SanitizeServerControlledText`) von Kontrollzeichen bereinigt, auf 300 Zeichen gekappt und geheimnisredigiert; beide Relay-Tokens sind über die zentrale Auflösung prozesslebenslang im `OrchestrationSecretRedactor` registriert — die Registrierung liegt zwingend vor jedem möglichen Spiegel, weil der Token erst nach der Auflösung in einen Request gelangt. Testbelegt: `GetPendingAsync_ServerMirrorsToken_IsRedactedAtSource` (assertiert `[redacted-secret]` und das Fehlen des Klartexts). Das Completion-`Reason`-Freitextfeld ist seit Commit `4e731808` ebenfalls gekappt (Re-Review-Befund N2, commit-verifiziert). Der Verbindungs-Fingerabdruck (enthält das Token) wird nachweislich nie protokolliert.
- **Verbleibende Kleinstunschärfen (unterhalb der Befundschwelle):** Der gespeicherte Token-Wert liegt im ViewModel sitzungslang als verwalteter Klartext-String (bewusstes, dem Haupttoken identisches Bestandsmuster für „ohne Eingabe erhalten"); ein halber Persistenzzustand bei einem Speicherausnahmefehler des Smart-Tokens ist möglich, heilt aber durch erneutes Speichern ohne inkonsistenten Endzustand (dokumentierte, dem Haupttoken-Muster entsprechende Akzeptanz).

### (c) Gibt es einen Anwenderpfad, der in einem unehrlichen Erfolgs- oder Fehlerzustand endet?

- **Erfolgsseite:** nein — Aktivierung ohne nachgewiesene Abholfähigkeit ist strukturell ausgeschlossen (fail-closed auch bei nicht auswertbarer Probe); der Verarbeitungsmodus bleibt bei jeder Verweigerung unverändert (codeverifiziert).
- **Fehlerseite:** nein — der sichtbare Fehlerzustand verschwindet nur nach einem zyklusweit fehlerfreien Lauf mit protokollkompatibellem Pending-Erfolg; er kann weder durch einen Folgebatch-Teilerfolg verdeckt werden noch hängen bleiben, weil jeder spätere saubere Zyklus löscht (vom Re-Review in allen Szenarien durchgespielt, von diesem Prüfer am Code nachvollzogen). Die Heilungsversprechen der Meldungstexte („beim nächsten Takt sofort erneut versucht" bei Konfigurationskorrektur, „heilt ohne Neustart von selbst" bei serverseitiger Korrektur) sind beide codeverifiziert wahr.
- **Verbleibende Kleinstunschärfe (Re-Review N3, zur Kenntnis):** Ein Moduswechsel aus/ein, der vollständig innerhalb eines einzelnen 60-s-Takts abläuft (kein inaktiver Takt dazwischen), setzt eine laufende Sperre nicht zurück — fachlich vernachlässigbar, weil der Hauptheilungspfad (Token-/URL-Korrektur am Fingerabdruck) davon unberührt und voll wirksam bleibt.

---

## Test-Plausibilität — selbst gemessene Zahlen

Von diesem Prüfer **selbst synchron ausgeführt und vollständig abgewartet** (niemals im Hintergrund entlassen, kein paralleler Build, voller Build implizit vor dem Testlauf erfolgreich, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` sandboxespezifisch gesetzt, kein `Softwareschmiede.App.exe`-Prozess angefasst):

| Lane | Behauptet (test-results.md) | Selbst gemessen | Urteil |
|---|---|---|---|
| Stabile Lane `Category!=OsInterface` | 3850 erfolgreich / 0 fehlgeschlagen / 3 übersprungen von 3853, 8 min 28 s | **3850 / 0 / 3 von 3853, 8 min 49 s** | exakt deckungsgleich |
| Server-Lane (Bonus, selbst ergänzt) | 609 / 0 / 4 von 613, 21 s | **609 / 0 / 4 von 613, 29 s** | exakt deckungsgleich |
| Format-Gate `dotnet format --verify-no-changes` | Exit 0 | **Exit 0, keine Verstöße** (Exit-Code dieses Prüfers korrekt am format-Prozess selbst gemessen, nicht am Pipe-Ende) | bestätigt |

Die 3 Übersprungenen der Client-Lane sind plattformbedingte Nicht-Windows-Skips (Linux/macOS-Shutdown-Auflösung, Verzeichnisöffnung), die 4 der Server-Lane die bewusst umgebungsabhängigen `GitHubDiscoveryLiveProtocolTests` (Live-GitHub-Zugang) — beides ohne Bezug zu diesem Schritt und in der Dokumentation exakt so benannt.

**Stichproben sicherheitskritischer Tests auf echte Asserts (selbst gelesen, keine Scheintests):**

- Eskalation (`ScmSmartWorkOrderPullServiceTests`, Z. 636-940): zählen reale Harness-HTTP-Aufrufe gegen `FakeTimeProvider` — u. a. `PendingRequestCount.Should().Be(1)` während der Sperre, `Be(2)` nach Ablauf, Staffel 2→4 min als `TimeSpan`-Assert; der Mehrbatch-Test assertiert exakt eine Stufe für drei permanente Fehler eines Zyklus.
- Credential-Resolution (`SmartTokenCoexistenceClientTests`): Bearer-Capture im HTTP-Harness mit identitätsunterscheidenden Token-Werten (`haupttoken-fuer-push-und-classic` vs. `smart-token-fuer-orchestrierung`), Unabhängigkeits- und Entfernen-Asserts in beide Richtungen.
- Probe-Gate (`ScmProcessingModeServicePullProbeGateTests`, `SmartOrchestrationPullProbeTests`): `CallCount`-Assert der Gate-Pflichtprobe, `RequestCount == 0` ohne Smart-Token, Textasserts mit positiven *und* negativen Nachweisen.

Die behaupteten Zahlen des Nachweispakets sind in allen selbst geprüften Dimensionen exakt reproduzierbar — die Test-Verifikation des Nachweispakets erwies sich als zutreffend, ohne dass dieser Prüfer sich darauf verlassen hätte.

---

## Mergefähigkeit und Restrisiken

**Mergefähig.** Build sauber (im Testlauf vollständig durchkompiliert), beide Testlanes grün, Format-Gate sauber, Diff-Umfang sauber auf den Schritt begrenzt (55 Dateien, ausschließlich `src/`, `server/` Tests, `README.md`, `docs/` — keine fremden Bereiche, keine neuen Abhängigkeiten). Die Review-Kette (unabhängiges Code-/Plan-/Usability-Review → Korrekturdispositionen → Re-Reviews) ist vollständig und in sich konsistent; alle vier wichtigen Erstrunden-Befunde (W1-W4) und die Iterations-Nachbefunde (N1/N2) hat dieser Prüfer am finalen Code stichprobenartig als geschlossen verifiziert — keine der Selbstauskünfte erwies sich als übertrieben.

**Anmerkung zur Nachweisführung (nicht blockierend):** Die beiden Re-Review-Dokumente (`re-review-code-plan-iteration1.md`, `re-review-usability-iteration1.md`) sowie dieses Abnahmedokument liegen zum Prüfzeitpunkt als **untracked** im Arbeitsverzeichnis — sie sollten vor/im Zuge des Merge committet werden, damit die Nachweiskette im Branch vollständig eingecheckt ist (dieser Prüfer durfte nichts committen).

**Restrisiken / Anmerkungen für spätere Schritte:**

1. **Was AK6 extern beweisen muss:** (a) Die Aktivierung in der Testinstallation gegen den produktiven Server mit korrekt Smart-registriertem Token gelingt inklusive Probe; (b) die Nachstellung des #586-Originalbefunds (Token ohne/falscher Consumer-Art) zeigt die nun korrekte, handlungsleitende Fehlermeldung — an der echten Oberfläche, nicht nur als Statustext; (c) der Pull läuft real und der Schalter aus Schritt 1 begrenzt die Verarbeitung nachweislich auf freigegebene Projekte; (d) Push und smarter Pull laufen mit den zwei produktiv hinterlegten Tokens gleichzeitig — gerade weil der produktive Server hinter einer DDNS-/Reverse-Proxy-Konstellation steht, die lokale Tests nicht abbilden (Stichwort Pending-404-Pfad: erst die reale Konstellation beweist, dass die Schnittstelle unter der produktiven Adresse tatsächlich erreichbar ist). Voraussetzung: produktives Schritt-2-Deployment (ebenfalls noch offene externe Verifikation).
2. **Defekt-Klasse ohne UI-Sichtbarkeit:** Unerwartete Nicht-Kommunikations-Ausnahmen im Pull-Zyklus erzeugen keinen Laufzeitstatus (nur Log). Für Schritt 4/5 erwägenswert: einen generischen „unvorhergesehener Fehler im smarten Abruf"-Laufzeitzustand als Safety-Net, damit auch die Defekt-Klasse der Projektregel „kein lautloser Verlust" anwendersichtbar genügt.
3. **Kleinreste zur Kenntnis (alle dokumentiert, keiner blockierend):** N3-Sub-Takt-Moduswechsel; 429 ohne Retry-After; Klartext-Token im ViewModel-Speicher (Bestandsmuster); halber Persistenzzustand bei Token-Speicherausnahme (Bestandsmuster, selbstheilend).

---

## Gesamturteil

# **Abgenommen**

**Begründung:** Alle fünf lokalen Akzeptanzkriterien (AK1-AK5) sind am realen Code durch diesen unabhängigen Prüfer verifiziert erfüllt — nicht auf Grundlage der Nachweisdokumente, sondern durch eigene Codelektüre der zentralen Mechanismen (Probe, Gate, Klassifizierung, Eskalation, Token-Auflösung, Server-Endpunkt), eigene synchrone Testausführung mit exakt reproduzierten Zahlen und eigene skeptische Gegenproben. Die skeptischen Fragen (a) lautlose/irreführende Fehlfälle, (b) Durchlässigkeit des Zwei-Token-Modells, (c) unehrliche Endzustände ergaben keinen einzigen befundwürdigen Treffer im aktuellen Stand; die verbleibenden Kleinstunschärfen sind dokumentiert, dem Anwender nicht irreführend und allesamt unterhalb der Akzeptanzschwelle. Die Anwenderentscheidungen vom 2026-12-22 sind exakt so implementiert wie beschlossen, und die ursprüngliche #586-Falle ist server- und clientseitig nachweislich geschlossen. AK6 bleibt als externe Verifikation offen und ist korrekt registriert — sie ist ausdrücklich nicht Teil dieser Abnahme, definiert aber, was die produktive Testinstallation noch beweisen muss (siehe Restrisiko 1).
