# Anforderung (übersetzt) – SCM-Austausch: Rückkanal für Parse-/Schemafehler an CLI-Antwortdateien

Quelle: GitHub-Issue **#522**, Aufgaben-ID `3db1c9d0-1027-4009-b7f3-d82efc4585e5`.

## Fachliche Zusammenfassung

Der lokale SCM-Antwortkanal (`.softwareschmiede-scm-exchange/{cliRunId}/{attemptId}/`) erhält einen Rückmeldekanal für Parse- und Schemafehler: Erkennt `ScmEventExchangeProtocol.ReadAsync` eine stabil abgelegte, aber ungültige CLI-Antwortdatei (`accepted.json`, `actions/{actionId}.json` oder `complete.json`), schreibt die Anwendung eine strukturierte Fehler-Rückmeldung ins Versuchsverzeichnis, statt das Ereignis sofort in `VerarbeitungUngeklärt` zu überführen. Das Ereignis wartet dann auf eine korrigierte Ablage im selben Versuch — ohne neuen `DeliveryAttemptId` und ohne Verbrauch eines `Attempts`-Zustellversuchs. Erst nach Ausschöpfen einer begrenzten Zahl von Korrekturrunden geht das Ereignis in `VerarbeitungUngeklärt` mit dem letzten Parse-Fehler als `Reason`. Der zugestellte Prompt (`instruction` in `ScmEventExchangeProtocol.BuildPrompt`) dokumentiert den Rückkanal, damit CLIs die Fehlerdatei beim Polling mitbeobachten und selbst korrigieren können.

## Fachlicher Scope

- **Verarbeitungseinheit:** Der einzelne Zustellversuch (`ScmExchangeAttempt`, Verzeichnis `.softwareschmiede-scm-exchange/{cliRunId}/{attemptId}/`) eines `ScmIncomingEvent` — konkret jede der drei CLI-Antwortdateien `accepted.json`, `actions/{actionId}.json` und `complete.json`, jeweils in ihrem stabilen Zustand (bestehende Zwei-Lese-Stabilitätsprüfung in `ReadStableAsync<T>`). Gilt für beide Abgleichspfade des `ScmEventOrchestrator`: `ReconcileAttemptAsync` (reguläre Ereignisse) und `ReconcilePreparationAttemptAsync` (Purpose `IssueAufbereitung`).
- **Auslösende Ereignisse:** Der zyklische Kanalabgleich (`ScmEventExchangeService.RunOnceAsync`, 2-Sekunden-Takt → `ScmEventOrchestrator.DispatchAsync`) sowie alle Queue-/Bedienaktionen, die denselben Abgleichspfad durchlaufen (`OpenFromQueueAsync`, „Erneut prüfen", „Status prüfen"), sobald eine der drei Antwortdateien stabil, aber nicht verwertbar ist:
  - **Parse-Fehler:** `JsonException` beim Deserialisieren (JSON-Syntaxfehler, falsche Feldtypen, Fremdfelder bei `JsonUnmappedMemberHandling.Disallow`, fehlende Pflichtfelder wie `protocolVersion`/`eventId`/`attemptId`/`cliRunId`).
  - **Schema-/Semantikfehler:** `IOException` aus der fachlichen Validierung (`Correlate`-Korrelationsverstoß, `ValidateAction` — unbekannte/unvollständige Aktionsart, Abschluss-Mengenregeln in `ReadAsync`, `ActionId` ≠ Dateiname, ungültiger Aktionsdateiname ohne GUID).
- **Erwartete Wirkung:**
  - Im Versuchsverzeichnis liegt zeitnah eine maschinenlesbare Fehlerdatei, die die betroffene Antwortdatei benennt, die Fehlerart (`parse` vs. `schema`) und die Parser-Details (Meldung, Zeile/`BytePositionInLine` der `JsonException`) enthält sowie die Aufforderung, eine wohlgeformte Antwort erneut abzulegen — für die CLI beim Polling auf den Kanal beobachtbar, analog zum bestehenden `results/{actionId}.json`-Mechanismus für Aktionsergebnisse.
  - Das Ereignis bleibt in einem offenen Status (nicht `VerarbeitungUngeklärt`); der 2-Sekunden-Abgleich verarbeitet eine neu abgelegte, korrigierte Datei im selben Versuch ohne zusätzlichen Versuchsverbrauch.
  - Nach Ablage einer validen Datei läuft der reguläre Pfad vollständig weiter: `accepted.json` → `InBearbeitung`, `actions/{id}.json` → Outbox-Aktion + `results/{actionId}.json`, `complete.json` → Mengenprüfung, `Verarbeitet`, `report`-Protokoll, `pullRequestNumber`-Verknüpfung, Attachments-Einsammlung (`CollectAttachmentsAsync`).
  - Nach Erreichen der festgelegten Maximalzahl fehlerhafter Ablagen: `VerarbeitungUngeklärt` mit `Reason`, der die zuletzt gemeldete Datei und ihre Parse-Position nennt.
- **Umgang mit fehlenden Objekten:**
  - Fehler-Rückmeldedatei: **erzeugen** — existiert heute nicht; bei jeder neuen Fehlerrunde aktualisieren/überschreiben (atomare Ablage analog `WriteResultAsync`: `.tmp`-Datei + `File.Move`, `EnsureSafePath`).
  - Korrekturrunden-Zähler: **erzeugen** — existiert weder am `ScmIncomingEvent` noch im Kanal; Speicherort ist eine offene Entscheidung (persistierte Eigenschaft am `ScmIncomingEvent` mit EF-Migration vs. aus der Kanaldatei abgeleitet, siehe Offene Fragen).
- **Scope-Ausschlüsse:**
  - Kein Rückkanal für Host-seitige Integritätsverletzungen, die keine durch Neuablage korrigierbare CLI-Antwortdatei betreffen: verändertes `request.json`, ACL-/Eigentümerverletzungen des Kanalverzeichnisses (`VerifyPrivateDirectory`), Fremdbelegung des Kanals, Überschreitung von `MaximumMessageBytes`, mehr als 128 Aktionsdateien. Diese bleiben unmittelbar `VerarbeitungUngeklärt`.
  - Keine Remote-Rückmeldung am Issue/Pull Request (kein Fehler-Kommentar über `IScmEventResponder`); der Rückkanal ist rein lokal im Austauschverzeichnis.
  - Keine automatische Reparatur der Datei durch die Anwendung — die Anwendung meldet den Fehler nur zurück; die Korrektur obliegt der CLI.
  - Keine Änderung am bestehenden Aktionsergebnis-Mechanismus (`ScmExchangeActionResult` unter `results/{actionId}.json` für formal gültige, ausgeführte Aktionen) und an der Attachments-Fehlertoleranz (`ScmExchangeAttachmentsConverter`, `CollectAttachmentsAsync.Skipped` — bereits bewusst niemals abschlusskippend).
  - Keine Änderung an den Frist- und Korrelationsmechanismen (`AcceptanceTimeout`, `CompletionTimeout`, `FlagCorrelationLossIfSessionProblem`) — die Zurechnung der Korrektur-Wartezeit auf diese Fristen ist eine offene Frage.
  - Keine Änderung an den Sicherheitsgrenzen des Kanals (Git-Ausschluss, Symlink-/Reparse-Point-Verbot, private ACLs, rungebundene `RestrictedWriteSids`).

## Betroffene Klassen und Komponenten

- `src/Softwareschmiede/Application/Services/ScmEventExchangeProtocol.cs`
  - `ReadAsync` / `ReadStableAsync<T>`: Fehler je Antwortdatei isolieren und strukturiert klassifizieren (betroffene Datei, `parse` vs. `schema`, `JsonException.Path`/`LineNumber`/`BytePositionInLine`), statt den gesamten Read als einzelnen `Diagnostic`-String zu verwerfen.
  - `ScmExchangeMessages`: `Diagnostic` (aktuell `string?`) um strukturierte, je Datei adressierbare Fehlerinformation erweitern — ggf. neues Record/Collection statt des Einzel-Strings.
  - Neuer Wire-Typ für die Fehler-Rückmeldung (z. B. analog `ScmExchangeActionResult`) mit Korrelationsfeldern (`protocolVersion`, `eventId`, `attemptId`, `cliRunId`), betroffenem Dateinamen, `errorKind`, `error`, Positionsangaben und Aufforderungstext; neues Schreib-API analog `WriteResultAsync` (atomare Veröffentlichung, Überschreiben bei neuer Runde).
  - `BuildPrompt`: `instruction` um die Dokumentation des Rückkanals erweitern (Fehlerdatei beobachten, Datei korrigieren, erneut ablegen — kein Versuchs-/Laufwechsel); ggf. neues Schema-Feld für die Fehlerdatei neben `acceptedSchema`/`actionSchema`/`completeSchema`.
- `src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs`
  - `ReconcileAttemptAsync` (ca. Zeile 619–626) und `ReconcilePreparationAttemptAsync` (ca. Zeile 1007–1013): Bei Datei-Parse-/Schema-Diagnose statt sofortigem `VerarbeitungUngeklärt` die Fehler-Rückmeldung in den Versuch schreiben, Korrekturrunde zählen und das Ereignis offen lassen; erst bei Erschöpfung der Maximalzahl `VerarbeitungUngeklärt` mit letztem Parse-Fehler als `Reason`.
  - Die übrigen `VerarbeitungUngeklärt`-Übergänge (Aktions-ID-Kollision, Outbox-Fehlschlag, `ScmActionIdCollisionException`, Kanal nicht mehr verfügbar) bleiben unverändert.
- `src/Softwareschmiede/Domain/Entities/ScmIncomingEvent.cs` — möglicherweise neue persistierte Eigenschaft für die Korrekturrundenzahl (dann EF-Migration erforderlich); Alternativ siehe Offene Fragen.
- `src/Softwareschmiede/Application/Services/ScmEventOptions.cs` — falls die Maximalzahl der Korrekturrunden konfigurierbar sein soll (Sektion `ScmEvents`, Bindung in `App.xaml.cs`).
- Tests:
  - `src/Softwareschmiede.Tests/Application/Services/ScmEventExchangeServiceTests.cs` — Protokolltests gegen echtes Temp-Git-Repo: Fehlerklassifikation je Datei, Schreiben/Überschreiben der Fehlerdatei, Prompt-Dokumentation des Rückkanals; bestehende `Read_*`/`Complete_*`-Theorien auf das neue Fehlerverhalten abstimmen (`Diagnostic`-Semantik).
  - `src/Softwareschmiede.IntegrationTests/Services/ScmEventDispatchTests_*.cs` (neue Datei, z. B. `ScmEventDispatchTests_ResponseErrors.cs`, mit `ScmDispatchFixture`): Ende-zu-Ende — ungültiges `complete.json` → Fehlerdatei + Ereignis bleibt offen; korrigierte Ablage → `Verarbeitet` inkl. `pullRequestNumber`/Attachments; ungültige `accepted.json`/`actions/{id}.json` → `results/`- bzw. Fehlerdatei-Eintrag statt stillem Hängen; Erschöpfung der Maximalzahl → `VerarbeitungUngeklärt` mit letztem Fehler als `Reason`.
  - Ggf. `ScmEventWireCompatibilityTests`, falls neue Wire-Typen/Serialisierungsverträge entstehen.
- Dokumentation (Folgeschritt 12): `docs/help/plugins/github-ereignisse/business-rules.md`, `ereignisablaeufe.md`, `troubleshooting.md`.

## Implementierungsansatz

- `ReadAsync` so umbauen, dass Parse-/Schemafehler je Antwortdatei identifizierbar zurückkommen (betroffener Dateiname, Fehlerart, Parser-Position) — heute kippt eine einzelne Ausnahme den gesamten Read in `messages.Diagnostic`. Zu entscheiden ist, ob valide Dateien desselben Reads trotz Einzelfehler weiterverarbeitet werden (siehe Offene Fragen).
- Die Fehler-Rückmeldung folgt dem bestehenden `results/`-Mechanismus: für `actions/{id}.json`-Fehler liegt `results/{id}.json` mit `success=false` + `error` nahe; für `accepted.json`/`complete.json` fehlt eine Aktions-ID — hier ist ein deterministischer Dateiname zu wählen (z. B. `results/accepted.json`, `results/complete.json` oder eine dedizierte `error.json`), siehe Offene Fragen.
- Der Orchestrator nutzt die strukturierte Diagnose: Fehlerdatei schreiben → Korrekturrunde erhöhen → Status offen lassen; der 2-Sekunden-Takt von `ScmEventExchangeService` nimmt die korrigierte Ablage automatisch wieder auf (Stabilitätsprüfung: neue Datei wird erst nach der zweiten identischen Beobachtung gelesen — inhärente Latenz von zwei Abgleichzyklen, analog heutigem Verhalten).
- `instruction`-Text in `BuildPrompt` ergänzen: Hinweis, dass die Anwendung ungültige Ablagen über die Fehlerdatei rückmeldet und die CLI die betroffene Datei korrigiert erneut ablegen soll, ohne CLI- oder Versuchswechsel.
- Wiederanlauf-Festigkeit beachten: Die Korrekturrundenzahl muss einen Anwendungsneustart überstehen (Kanal ist CLI-schreibbar — reine Kanal-Ableitung ist manipulierbar; Konsequenz siehe Offene Fragen).

## Konfiguration

Die Anforderung verlangt eine „festgelegte Maximalzahl" fehlerhafter Ablagen ohne Konfigurierbarkeit zu fordern. Naheliegender Ansatz: fester, intern verdrahteter Grenzwert (Vorschlag: kleine Zahl wie 3); alternativ `ScmEventOptions` (Konfigurationssektion `ScmEvents`) mit diesem Default — Entscheidung in der Planungsphase. Der 2-Sekunden-Abgleichstakt (`ScmEventExchangeService`) bleibt unverändert; ein eigener Polling-Mechanismus für korrigierte Ablagen ist nicht nötig.

## Offene Fragen

1. **Ort und Name der Fehlerdatei:** Für `actions/{id}.json` ist `results/{id}.json` mit `success=false` + `error` naheliegend (die CLI beobachtet es bereits). Für `accepted.json`/`complete.json` ohne Aktions-ID: dedizierte `error.json` im Versuchsverzeichnis, `results/accepted.json` bzw. `results/complete.json`, oder eigenes `errors/`-Verzeichnis? Wird die Fehlerdatei je neuer Runde überschrieben oder entstehen nummerierte Dateien (was die Rundenzählung „mitliefert")?
2. **Korrekturrunden-Zählung:** Persistiert als neue Eigenschaft am `ScmIncomingEvent` (erfordert EF-Migration) oder aus dem Kanalverzeichnis abgeleitet (Rundenfeld/Dateizahl der Fehlerdatei)? Kanaldateien sind CLI-schreibbar — eine böswillige/fehlerhafte CLI könnte den Zähler durch Löschen zurücksetzen; zu klären ist, ob diese Toleranz akzeptabel ist (Folge wäre nur weiteres Warten, kein zusätzlicher Versuch und keine Remote-Aktion).
3. **Reichweite des Rückkanals:** Gilt er auch für Korrelationsverletzungen (`Correlate`: falsche `eventId`/`attemptId`/`cliRunId`/`protocolVersion`) und Dateinamens-/Kardinalitätsfehler (Aktionsdatei ohne GUID-Namen, `ActionId` ≠ Dateiname)? Fachlich sind auch diese durch Neuablage korrigierbar; Host-Integritätsfehler (ACLs, verändertes `request.json`, Fremdbelegung, Größenlimits) bleiben davon ausgenommen — diese Grenzziehung ist zu bestätigen.
4. **Verhalten bei Mischlage:** Werden valide Dateien eines Reads trotz einer parallel ungültigen Datei verarbeitet (heute wirft eine Einzelausnahme den ganzen Read auf `Diagnostic`)? Beispiel: ungültige `accepted.json` neben gültigem `complete.json`. Zu klären: Fehler je Datei isolieren vs. jede Kanaldiagnose blockiert den gesamten Read.
5. **Status während des Wartens:** Aktuellen Status beibehalten (`Zugestellt`/`InBearbeitung`) oder explizit `Wartend` mit Reason setzen? `Wartend` ist für Folgeereignisse derselben Aufgabe blockierend (`NonBlocking` enthält es nicht) — gewünschte Wirkung auf die Queue-Anzeige und die Vorgängerprüfung ist festzulegen.
6. **Fristen-Anrechnung:** Zählt die Korrektur-Wartezeit in `AcceptanceTimeout`/`CompletionTimeout` mit? Bei lebender, korrelierter Sitzung ohnehin unkritisch (`FlagCorrelationLossIfSessionProblem` greift nur bei Korrelationsverlust); ob ein Korrektur-Wartezustand die Fristen anhält, ist zu entscheiden.
7. **Aufbereitungspfad:** Der Rückkanal gilt mutmaßlich auch für `ReconcilePreparationAttemptAsync` (Purpose `IssueAufbereitung`, gleicher Kanal und gleiche Dateien) — zu bestätigen, dass kein abweichender Rückkanal gewünscht ist.
