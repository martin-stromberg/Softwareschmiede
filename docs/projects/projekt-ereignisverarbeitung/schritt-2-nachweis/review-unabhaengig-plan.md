# Unabhängige Plan-Review — Schritt 2: Serverseitige Ereignisbereitstellung

**Prüfer:** unabhängiger Reviewer (nicht an der Implementierung beteiligt)
**Datum:** 2026-12-21, Branch `projekt-ereignisverarbeitung-schritt-2-server-ereignisbereitstellung`
**Methode:** Reine Code-/Dokumentationsanalyse (kein Build, keine Testausführung — mandatsbedingt). Jedes AK wurde gegen den realen Code geprüft, nicht gegen die Selbstauskünfte in `test-results.md`/`review.md`. Die Aussage „Tests grün" (586/590) konnte daher **nicht** unabhängig nachvollzogen werden; wohl aber wurde stichprobenartig verifiziert, dass die behaupteten Testfälle mit substanziellen Assertions existieren.

---

## Status je Akzeptanzkriterium

### AK1 — Nachrüstung verpasster Ereignisse ab Watermark: **erfüllt**

- `GitHubWebhookBackfillService.BackfillConsumerKindAsync` (`server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookBackfillService.cs:66-189`): scannt `GitHubWebhookDeliveries` mit `ReceivedUtc >= watermark`, transformiert über den wiederverwendeten `GitHubWebhookEventTransformer` mit synthetischem Key `backfill/{deliveryId}`, legt über `TryAddPendingIfAbsentAsync` an — consumer-spezifische Dedupe macht den Lauf idempotent.
- Abholbarkeit: nachgerüstete Aufträge sind reguläre `Pending`-Aufträge im selben `ScmWorkOrderStore`, den der versionierte Pull-Endpunkt `/api/scm/work-orders/v1` bedient — die Abholbarkeit ergibt sich aus der Bestandsmechanik, kein Sonderweg.
- Hintergrunddienst real verdrahtet: `GitHubWebhookBackfillBackgroundService` als Hosted Service in `Program.cs` registriert (Startlauf 60 s, dann 15-min-Intervall), Sofortlauf-Signal `ScmBackfillRequestSignal` wird in `AdminEndpoints.PostToken` (Z. 255) und `PostTokenConsumerKind` (Z. 306) tatsächlich ausgelöst.
- Test `BackfillNeverCrossesWatermarkAndIsIdempotent` (`GitHubWebhookBackfillServiceTests.cs`) existiert mit exakten Zählassertionen (3 Belege, genau 1 Auftrag, Wiederholungslauf dedupliziert).

### AK2 — Backfill-Horizont, niemals `RepositoryLinkedUtc`, Massenanlage-Härtung: **erfüllt**

- Effektiver Horizont `max(Bereitstellung, Erstregistrierung)` in `ScmConsumerKindWatermarkService.GetEffectiveWatermarkAsync` (`Scm/ScmConsumerKindWatermarkService.cs:142-158`); ohne Bereitstellungs-Watermark wird gar nicht nachgerüstet (Verweigerung statt unbegrenztem Scan) — testbelegt (`BackfillWithoutDeploymentWatermarkIsNoOp`).
- **Der Bereitstellungs-Watermark wird beim ersten Start wirklich gesetzt:** `Program.cs` ruft nach `InitializeAsync` zwingend `EnsureDeploymentWatermarkAsync` auf (einmalig, nie überschreibend, Z. 47-51: Duplikat-Rennbedingung per `DbUpdateException`-Catch abgefangen).
- **Der harte In-Code-Filter greift:** zusätzlich zur SQL-WHERE-Klausel steht der Defense-in-Depth-Wächter in der Verarbeitungsschleife (`GitHubWebhookBackfillService.cs:116-117`) — Belege vor dem Horizont werden auch bei Aufrufer-/ORM-Fehlern nie verarbeitet.
- Reconciliation gehärtet (`GitHubWorkOrderReconciliationService.cs`): Initial-Baseline-Floor `max(RepositoryLinkedUtc, BereitstellungsWatermark)` nur bei `LastScanUtc == null` (kein Rückschritt der klassischen Aufholjagd bei vorhandenen Checkpoints) **plus** consumer-art-scharfer Kandidatenfilter `candidate.CreatedAtUtc >= effektiverWatermark(kind)` beim Fanout — damit auch die Restlücke „uralter Checkpoint nach langem Stillstand" geschlossen.
- Generationslogik korrekt in denselben `SaveChanges` wie die Token-Änderung eingebettet (`RelayTokenService.cs:69-75, 127-135`); die Zählung aktiver Vorgänger-Token geht gegen den persistierten Stand und schließt das gerade angelegte/umgehängte Token korrekt aus.
- **Nebenbefund (gering, kein Verstoß):** `ListEnabledConsumerKindsAsync` (`ScmWorkOrderStore.cs:205-217`) fällt bei **keinem** aktiven Token auf `[Classic]` zurück — die Nachrüstung läuft dann für `Classic` auch ohne je registriertes Classic-Token (Horizont: Bereitstellung). Das entspricht der Bestandssemantik des Live-Fanouts und verletzt den Horizont nicht, ist aber eine stillschweigende „Classic ist immer aktiviert"-Annahme, die in der Generationslogik-Doku nicht erwähnt wird.

### AK3 — Dokumentierte Entscheidung zu den verwaisten Erprobungsereignissen: **erfüllt (mit Formmangel)**

- Verhalten entspricht der Entscheidung: Der Test seedet explizit den Beleg `delivery-alt-erprobung` vom 2026-12-20 und assertiert, dass er nicht nachgerüstet wird; alle Ereignisse vor dem 21.12. liegen zwangsläufig vor jedem möglichen Watermark.
- Die Entscheidung ist dokumentiert — allerdings nur durch Wiederholung in `requirement.md` (Block 1) und dem Projektplan selbst. **Das im Umsetzungsplan (Punkt 21) zugesagte Artefakt `schritt-2-entscheidungen.md` existiert nicht** — ebenso wenig eine anderweitige eigenständige Entscheidungsakte mit Horizont-Definition und Generationslogik als Entscheidungsdokument. Die technische Dokumentation des Horizonts in `server/README.md` (Abschnitt „Fanout-Nachrüstung und Backfill-Horizont") ist allerdings substanziell vorhanden. In der Sache erfüllt, formal das benannte Plan-Artefakt vermisst.

### AK4 — Token-Verwaltung ohne stillen Classic-Fallback, nachträgliche Änderbarkeit: **erfüllt**

- Kein Silent-Default mehr: `AdminEndpoints.PostToken` (Z. 218-248) weist fehlende **und** ungültige `consumerKind`-Angaben als Validierungsfehler mit Kontext-Rendering zurück — der frühere zweistufige Rückfall auf `Classic` ist vollständig entfernt.
- Ausdrückliche, sichtbare Wahl: leere Platzhalteroption „— bitte ausdrücklich wählen —" ohne Vorauswahl plus Erklärtext beider Arten (`AdminPagesComposer.AppendTokenCreateForm`).
- Nachträgliche Änderbarkeit real: GET/POST `/admin/tokens/{id}/consumer-kind` mit Warnhinweis (sofortige Stream-Umhängung, HTTP-400-Ablehnung der bisherigen Art) und Pflichtbestätigungs-Checkbox; `RelayTokenService.ChangeConsumerKindAsync` verweigert widerrufene Tokens; Ändern-Aktion je gültigem Token in der Liste.
- Tests vorhanden und substanziell (`AdminTokenTests.cs`: ungültiger Wert „Quatsch", Checkbox-Pflicht, erfolgreiche Umhängung mit Redirect-Assertion, widerrufene Tokens nicht änderbar).
- Bestands-Token-Umgang entschieden und in `server/README.md` dokumentiert.

### AK5 — Failed-Sichtbarkeit + Webhook-401-Zähler in der Admin-UI: **erfüllt**

- 30-Tage-Löschung entfernt: `ScmWorkOrderStore.CleanupRetainedAsync` (Z. 507-529) löscht ausschließlich `Completed`; `Failed` bleibt persistent — codeverifiziert, nicht nur behauptet.
- 401-Zählung greift im realen Eingangspfad: `GitHubWebhookEndpoints.cs:85-104` — im Signaturfehler-Zweig, best-effort mit eigenem try/catch, Antwortverhalten (401) unverändert; Zähler `RejectedWebhookDeliveryCount`/`LastRejectedWebhookUtc` je Anbindung persistent (additive Spalten).
- **Der Zähler ist wirklich gerendert, nicht nur im Modell:** `AdminPagesComposer.RenderEventErrorStates` erzeugt die Tabelle „Abgelehnte Webhook-Zustellungen" mit Pill-Zähler und Letzte-Ablehnung-Zeitpunkt sowie die Failed-Auftrags-Tabelle (Repository, Ereignis, Versuche, Diagnose, 200er-Begrenzung mit Hinweiszeile); Endpunkt `GET /admin/events/errors` ist AdminOnly-abgesichert und in der `PageShell`-Admin-Navigation eingetragen (Z. 448).
- HTML-Assertions im Test `EventErrorStatesPageSurfacesRejectionsAndFailedOrders` vorhanden.

### AK6 — MCP-Update-Trigger + Übergangsregistrierung + Auto-Update-Kanal: **teilweise**

- Trigger existiert und ist funktionsfähig: `ModelContextProtocol.AspNetCore` 2.5.0 eingebunden, `app.MapMcp("/mcp")`, Tool `trigger_update` mit `install`/`confirmDowntime`-Semantik (`Update/StatusServerUpdateTools.cs`) — die Installation ist ohne Downtime-Bestätigung nicht auslösbar. Echte JSON-RPC/Streamable-HTTP-Protokolltests (`McpEndpointTests.cs`: initialize/tools/list/tools/call, keine Unit-Test-Abkürzung).
- Direkter Server-Zugang ist in `pending-verification.md` als zeitweilig ausstehender Verifikationsweg registriert.
- **Lücke — Auto-Update-Kanal nur implizit „geklärt":** Der Pre-Release-Kanal existiert zwar als Bestandsmechanismus und ist in `server/README.md` (Abschnitt „Automatische Updates") beschrieben — aber dieser Abschnitt ist vorbestandenes Material, dieser Schritt hat nichts daran ergänzt. Die im Umsetzungsplan (Punkt 18) zugesagte **Produktivvorgabe** („der produktive Server soll für dieses Projekt den Pre-Release-Kanal nutzen") ist nirgends als Entscheidung festgehalten; die „Klärung" besteht nur in einem Inventar-Nebensatz (`inventory.md:34`). Für das externe Deployment (AK10) ist damit nicht dokumentiert, welcher Kanal einzustellen ist. Klein, aber ein echter Planrest.

### AK7 — Absicherung des Triggers + dokumentierte Bedrohungsbetrachtung: **teilweise (mit sicherheitsrelevantem offenem Punkt)**

- Technische Absicherung vorhanden und testbelegt: `UseWhen("/mcp")`-Middleware in `Program.cs` — ausschließlich `Authorization: Bearer` über `RelayTokenValidator`, kein Query-Token (testassertiert: `/mcp?access_token=…` → 401), `WWW-Authenticate: Bearer` bei 401, Middleware vor `UseAuthentication` (kein Cookie-Weg).
- **Die dokumentierte Bedrohungsbetrachtung fehlt vollständig.** Das im Umsetzungsplan (Punkt 17) benannte Dokument `schritt-2-bedrohungsbetrachtung-update-trigger.md` existiert nicht, und auch kein anderweitiges Dokument enthält eine Bedrohungsbetrachtung des Triggers (grep über `docs/` und `server/` findet den Begriff nur in Plan-/Anforderungsdokumenten selbst). AK7 verlangt sie ausdrücklich als Beleg — sie „legt fest, wer den Trigger auslösen darf".
- **Genau diese unbeantwortete Frage ist substanziell, nicht formal:** Die Middleware akzeptiert **jedes gültige Relay-Token beliebiger Consumer-Art** — also auch das Token einer gewöhnlichen Client-Installation (`Classic`), das in den App-Einstellungen der Nutzer liegt. Jeder Inhaber eines solchen Tokens kann damit nicht nur die Update-Prüfung, sondern mit `install=true, confirmDowntime=true` den **Codeaustausch und Neustart des internetexponierten produktiven Servers** auslösen. Zwar kommen die Pakete ausschließlich aus dem eigenen Release-Kanal (SHA-256-Manifest), sodass kein Fremdcode installiert wird — aber die Kontrolle über Update-Zeitpunkt und Downtime des Produktivservers liegt bei jedem Client-Token, nicht bei einer administrativen Berechtigung. Ob das der „gleichwertig starken" Anbindung an die Admin-Auth entspricht (die maschinelle Admin-API `/api/admin/github-apps` ist der Referenzpunkt — sie verwal­tert Geheimnisse, der Update-Trigger tauscht Code aus), ist eine Abwägung, die die verlangte Bedrohungsbetrachtung hätte treffen und begründen müssen. Sie liegt nicht vor; die Frage ist förmlich unentschieden.
- Der Trigger ist damit **kein** „offener, ungeschützter" Endpunkt im Sinne des Nicht-Erfüllen-Tatbestands (Authentifizierung existiert und ist stark), aber das Dokumentationsgebot des AK ist unerfüllt und die Berechtigungsfrage fachlich offen.

### AK8 — Migrations-/Rollback-Nachweis vor produktivem Deployment: **erfüllt (mit dünnem Dokumentationsrand)**

- Migration codeverifiziert strikt additiv: `20261221065402_ScmBackfillWatermarksAndWebhookRejections.cs` enthält ausschließlich zwei `AddColumn` (nullable bzw. `defaultValue: 0`) und ein `CreateTable` — keine destruktive Operation.
- Nachweis-Test substanziell: `ScmBackfillWatermarksMigrationTests` migriert eine echte SQLite-Datei ab Pre-Feature-Stand mit Altbestand, assertiert Datenerhalt, Defaults, leere Watermark-Tabelle, DROP-freies generiertes Skript und die Wirksamkeit des Watermark-Services auf der migrierten DB.
- Die produktive klassische Nutzung wird nicht berührt: keine Änderungen an Ingestion-/Lease-/Pull-Pfaden (Diff-Prüfung), fail-closed-Verhalten der Pull-Endpunkte unverändert.
- **Randnotiz:** Der im Plan (Punkt 20) geforderte Backup/Restore-Kopietest existiert nicht — das ist durch die AK-Alternative („abwärtskompatibel **oder** Backup/Restore") gedeckt, da der Abwärtskompatibilitäts-Nachweis über die Additivität erbracht ist. Die zugehörige **Rollback-Betrachtung als Dokument** („alte Version ignoriert unbekannte Spalten/Tabelle, SQLite erzwingt keine unbekannten Objekte") steht jedoch nur im Umsetzungsplan selbst, nicht in einer Betreiberdoku (`server/README.md` enthält keinen Rollback-/Migrations-Abwärtskompatibilitäts-Abschnitt) — vor dem produktiven Deployment sollte dieser Dreizeiler dorthin nachgezogen werden.

### AK9 — Keine Regressionen der Bestandstests: **erfüllt laut Testbericht — nicht unabhängig nachvollziehbar, Stichproben plausibel**

- Mandatsbedingt kein Build/Testlauf. Der Testbericht (`test-results.md`: 586 bestanden, 0 Fehler, 4 gewollt übersprungen) ist eine Selbstauskunft.
- Unabhängig verifiziert: Die angepassten Bestandstests existieren mit den behaupteten Änderungen (`AdminTokenTests` posten nun ausdrücklich `consumerKind`; `ScmWorkOrderStoreTests` um die Failed-Erhaltung erweitert; `GitHubWorkOrderReconciliationServiceTests` an die neue Konstruktion angepasst). Die Retention-Spezifikationsänderung ist im Testbericht ausgewiesen — das ist eine beabsichtigte Verhaltensänderung, kein verdeckter Rückschritt.
- Die serverseitige Suite hat keine FlaUI-/ConPTY-Umgebungsrisiken; die behauptete Grünheit ist plausibel, bleibt aber beim nächsten CI-/Build-Lauf zu bestätigen.

---

## Gesamtstatus: **teilweise erfüllt — zwei benannte Lücken vor Abnahme schließen**

Die Kernsubstanz des Schritts — Horizont-gebundene Fanout-Nachrüstung, Massenanlage-Härtung, Token-Verwaltung ohne Silent-Default, Failed-/401-Fehlersichtbarkeit, abgesicherter MCP-Trigger — ist **real implementiert, korrekt verdrahtet und mit substanziellen Tests belegt**. Die Stichproben zeigen keine Scheinimplementierung: Der Watermark wird beim ersten Start gesetzt, der In-Code-Filter greift, der 401-Zähler wird tatsächlich gerendert, die MCP-Protokolltests fahren echte JSON-RPC-Aufrufe.

Zwei Lücken verhindern den Gesamtstatus „erfüllt":

1. **AK7 — die dokumentierte Bedrohungsbetrachtung fehlt vollständig** (zusagtes Artefakt `schritt-2-bedrohungsbetrachtung-update-trigger.md` existiert nicht, kein Ersatz vorhanden). Das ist mehr als ein Formmangel: Die zentrale Frage der Betrachtung — ob jedes beliebige Client-Relay-Token (auch `Classic`) den Codeaustausch/Neustart des Produktivservers auslösen darf oder ob eine administrativ höherwertige Berechtigung gefordert ist — ist fachlich unentschieden. **Empfehlung:** Betrachtung nachziehen und darin entweder die Gleichwertigkeit begründen oder den Trigger auf ein dediziertes/erweitertes Berechtigungsmerkmal einschränken.
2. **AK6 — die Auto-Update-Kanal-Klärung ist nicht als Ergebnis dokumentiert:** die zugesagte Produktivvorgabe (Pre-Release-Kanal für den produktiven Server) fehlt; ohne sie ist unklar, welcher Kanal beim externen Deployment (AK10) einzustellen ist. Klein, aber ein benannter Planrest.

Geringfügige Nachzügler ohne Abnahmeblockade: das Entscheidungsartefakt `schritt-2-entscheidungen.md` (AK3) fehlt formal (Substanz ist vorhanden), die Rollback-/Abwärtskompatibilitäts-Betrachtung gehört in die Betreiberdoku (AK8), und die „Classic-ist-immer-aktiviert"-Fallback-Semantik von `ListEnabledConsumerKindsAsync` sollte dokumentiert werden (AK2-Nebenbefund).

Zudem ist festzuhalten: Der Grünheits-Nachweis der Testsuite (AK9) stammt aus dem Selbstreview und konnte in dieser Analyse nicht unabhängig nachvollzogen werden — er ist beim nächsten Build-/CI-Lauf zu bestätigen, bevor das Ergebnis dem Anwender als verifiziert gemeldet wird.
