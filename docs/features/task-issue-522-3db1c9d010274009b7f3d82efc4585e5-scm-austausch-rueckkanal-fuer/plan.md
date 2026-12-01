# Umsetzungsplan: SCM-Austausch — Rückkanal für Parse-/Schemafehler an CLI-Antwortdateien

## Übersicht

Der lokale SCM-Antwortkanal (`.softwareschmiede-scm-exchange/{cliRunId}/{attemptId}/`) erhält einen Rückmeldekanal: `ScmEventExchangeProtocol.ReadAsync` klassifiziert Fehler je Antwortdatei (`accepted.json`, `actions/{actionId}.json`, `complete.json`) statt den ganzen Read in einen `Diagnostic`-String zu kippen; beide Abgleichspfade des `ScmEventOrchestrator` schreiben bei korrigierbaren Fehlern eine `error.json` ins Versuchsverzeichnis und lassen das Ereignis offen. Erst nach einer begrenzten Zahl unterschiedlicher Fehlerablagen geht das Ereignis in `VerarbeitungUngeklärt`; `BuildPrompt` dokumentiert den Rückkanal für die CLI. Betroffen: `ScmEventExchangeProtocol`, `ScmEventOrchestrator`, `ScmIncomingEvent` (EF-Migration), `ScmEventOptions`, Prompt-`instruction`, Unit- und Integrationstests.

## Scope-Klärung

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Der einzelne Zustellversuch (`ScmExchangeAttempt`, Verzeichnis `.softwareschmiede-scm-exchange/{cliRunId}/{attemptId}/`) eines `ScmIncomingEvent` — konkret jede der drei Antwortdateien `accepted.json`, `actions/{actionId}.json`, `complete.json` in ihrem stabilen Zustand (`ReadStableAsync<T>`-Zwei-Lese-Prüfung). Gilt für `ReconcileAttemptAsync` und `ReconcilePreparationAttemptAsync`. |
| Auslösende Ereignisse | Zyklischer Kanalabgleich (`ScmEventExchangeService.RunOnceAsync`, 2-s-Takt → `ScmEventOrchestrator.DispatchAsync`) sowie alle Queue-/Bedienaktionen (`OpenFromQueueAsync`, „Erneut prüfen", „Status prüfen"), sobald eine der drei Antwortdateien stabil, aber nicht verwertbar ist: Parse-Fehler (`JsonException`) und Schema-/Semantikfehler (`IOException` aus `Correlate`, `ValidateAction`, Abschluss-Mengenregeln, `ActionId` ≠ Dateiname, ungültiger Aktionsdateiname). |
| Erwartete Wirkung | `error.json` im Versuchsverzeichnis benennt betroffene Datei, Fehlerart (`parse`/`schema`) und Parser-Details (Meldung, `Path`/`LineNumber`/`BytePositionInLine`) plus Korrekturaufforderung — atomar abgelegt, je neuer Fehlerrunde überschrieben, bei fehlerfreiem Read gelöscht. Ereignis bleibt im bisherigen offenen Status; korrigierte Neuablage wird im selben Versuch ohne `Attempts`-Verbrauch verarbeitet; nach Erschöpfung der Maximalzahl `VerarbeitungUngeklärt` mit letztem Fehler als `Reason`. |
| Umgang mit fehlenden Objekten | Fehler-Rückmeldedatei (`error.json`): **erzeugen** — atomare Ablage analog `WriteResultAsync` (`.tmp` + `File.Move`, `EnsureSafePath`); bei gleichem Fehlerbild nicht erneut zählen, bei fehlender Datei erneut schreiben, bei fehlerfreiem Read löschen. Korrekturrunden-Zähler: **erzeugen** — als persistierte Eigenschaften `ExchangeCorrectionCount` + `ExchangeErrorJson` am `ScmIncomingEvent` (EF-Migration); Reset bei jeder neuen Versuchsanlage und bei `ResendAsync`. |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | Kein Rückkanal für Host-seitige Integritätsverletzungen: verändertes `request.json`, ACL-/Eigentümerverletzungen (`VerifyPrivateDirectory`), Fremdbelegung des Kanals, `MaximumMessageBytes`-Überschreitung, mehr als 128 Aktionsdateien — bleiben unmittelbar `VerarbeitungUngeklärt` | Diese Fehler sind keine durch Neuablage korrigierbaren CLI-Antwortdateien; die Sicherheitsgrenzen des Kanals bleiben hart. | bestätigt (2026-12-01) |
| 2 | Keine Remote-Rückmeldung am Issue/Pull Request (kein Fehler-Kommentar über `IScmEventResponder`) | Der Rückkanal ist bewusst rein lokal im Austauschverzeichnis; die CLI beobachtet `error.json` beim Polling selbst. | bestätigt (2026-12-01) |
| 3 | Keine automatische Reparatur der ungültigen Datei durch die Anwendung | Die Anwendung meldet den Fehler nur zurück; die Korrektur obliegt der CLI. | bestätigt (2026-12-01) |
| 4 | Keine Änderung am bestehenden `results/{actionId}.json`-Mechanismus und an der Attachments-Fehlertoleranz (`ScmExchangeAttachmentsConverter`, `CollectAttachmentsAsync.Skipped`) | `results/` ist die Bestätigung ausgeführter Aktionen, kein Parse-Fehlerkanal; Attachments sind bewusst niemals abschlusskippend. | bestätigt (2026-12-01) |
| 5 | Keine Änderung an Frist- und Korrelationsmechanismen (`AcceptanceTimeout`, `CompletionTimeout`, `FlagCorrelationLossIfSessionProblem`) | Die Fristen greifen ohnehin nur bei Sitzungs-Korrelationsverlust; die Korrektur-Wartezeit verändert diese Semantik nicht. | bestätigt (2026-12-01) |
| 6 | Keine Änderung an den Sicherheitsgrenzen des Kanals (Git-Ausschluss, Symlink-/Reparse-Point-Verbot, private ACLs, rungebundene `RestrictedWriteSids`) | `error.json` wird unter denselben Schutzmechanismen abgelegt wie `results/`; die Grenzen selbst bleiben unverändert. | bestätigt (2026-12-01) |
| 7 | Kein neuer Statuswert für den Korrektur-Wartezustand | Das Ereignis bleibt in `Zugestellt`/`InBearbeitung`; `Reason` trägt den Hinweis. Ein `Wartend`-Übergang würde Folgeereignisse derselben Aufgabe blockieren und den Ausführungsplatz freigeben, obwohl die CLI-Sitzung weiterarbeitet. | bestätigt (2026-12-01) |

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Ort und Name der Fehlerdatei | Eine dedizierte `error.json` im Versuchsverzeichnis für **alle drei** Antwortdateien; Payload enthält ein `errors`-Array mit je Datei benanntem Fehler | `results/{actionId}.json` ist zwingend ActionId-gebunden und signalisiert „Aktion ausgeführt" — ein Parse-Fehler ist keine Ausführung; würde die CLI in `complete.actionIds` führen und die Mengenprüfung scheitern lassen. Ein deterministischer Dateiname im Versuchsverzeichnis deckt `accepted.json`/`complete.json` gleichermaßen ab und ist beim Polling einfach zu beobachten. Kein `errors/`-Verzeichnis und keine nummerierten Dateien: Überschreiben je Runde hält den Kanal minimal; die Rundenzahl liegt persistiert am Ereignis, nicht in Dateinamen. |
| Korrekturrunden-Zählung | Persistierte Eigenschaften am `ScmIncomingEvent`: `ExchangeCorrectionCount` (int) + `ExchangeErrorJson` (string? — das zuletzt gemeldete, serialisierte Fehlerbild als Signatur) | Anforderung: Der Zähler muss einen Anwendungsneustart überstehen; Kanaldateien sind CLI-schreibbar — eine Ableitung aus dem Kanal wäre durch Löschen/Überschreiben manipulierbar. Persistenz am Ereignis ist manipulationsfest und übersteht Neustarts; Reset erfolgt versuchsgebunden an der Versuchsanlage (`DeliveryAttemptId`-Zuweisung) und in `ResendAsync`. |
| Rundenzählung gegen 2-s-Takt | Signaturvergleich: Nur ein **neues/verändertes** Fehlerbild erhöht den Zähler. Serialisiertes Fehlerbild == `ExchangeErrorJson` → bereits gemeldet (fehlende `error.json` wird neu geschrieben, kein Zähler-Increment). Fehlerfreier Read → `ExchangeErrorJson` = null + `error.json` löschen | Eine dauerhaft ungültige Datei erzeugt in jedem 2-s-Abgleich denselben Fehler; ohne Signaturdedup erschöpfte sich das Limit in Sekunden, bevor die CLI reagieren kann. Die Runde zählt also „unterschiedliche ungültige Ablagen", nicht „Abgleichzyklen". |
| Mischlage (valide + invalide Dateien im selben Read) | Fehler je Datei isolieren; valide Meldungen desselben Reads werden normal zurückgegeben und weiterverarbeitet | `ReadAsync` liest die drei Dateigruppen ohnehin getrennt; eine einzelne ungültige Datei darf die übrigen korrelierten Meldungen nicht blockieren. Die Orchestrator-Verarbeitung (Aktionen nur unter `Accepted`, Abschluss-Mengenprüfung) bleibt unverändert. |
| Reichweite des Rückkanals | Auch `Correlate`-Korrelationsverstöße und Dateinamens-/Kardinalitätsfehler je Aktionsdatei (`ActionId` ≠ Dateiname, nicht-GUID-Dateiname) sind korrigierbar → `FileErrors` mit Kind `schema`; Host-Integritätsfehler (`ValidateAttemptAsync`, `VerifyPrivateDirectory`, Fremdbelegung, `MaximumMessageBytes`, >128 Aktionsdateien) → weiterhin `Diagnostic` → `VerarbeitungUngeklärt` | Fachlich sind all diese Fehler durch Neuablage derselben Datei korrigierbar — genau das Falle des Rückkanals. Die Grenze verläuft zwischen „Datei-Inhalt korrigierbar" (Rückkanal) und „Kanal-Integrität verletzt" (terminal). |
| Status während des Korrekturwartens | Bisheriger Status bleibt (`Zugestellt`/`InBearbeitung`); `Reason` trägt einen kurzen Hinweis (Datei + Runde N von M) und wird beim fehlerfreien Folge-Read wieder entfernt, sofern er dem generierten Hinweis entspricht | `Wartend` ist nicht in `NonBlocking` (würde Folgeereignisse blockieren) und liegt in `StartSlotFreeing` (würde den Ausführungsplatz freigeben, obwohl die rungebundene Sitzung weiterarbeitet) — beides falsch für einen laufenden Versuch. `Reason` ist die bestehende UI-Erklärspalte ohne Status-Nebenwirkung. |
| Maximalzahl der Korrekturrunden | `ScmEventOptions.MaxResponseCorrectionRounds` (int, Default `3`), Konfigurationssektion `ScmEvents`; die ersten N unterschiedlichen Fehlerbilder erhalten je eine `error.json`-Rückmeldung, das (N+1)-te → `VerarbeitungUngeklärt` | Konsistent mit den bestehenden Optionen (`PollInterval`, `AcceptanceTimeout`, `CompletionTimeout`) und in der Test-Fixture über `IOptions<ScmEventOptions>` übersteuerbar. Fester interner Grenzwert wäre zulässig, aber weniger konsistent. „Erste N Rückmeldungen, (N+1)-te terminal" erfüllt „begrenzte Zahl von Korrekturrunden" mit N spürbaren Chancen. |
| Fristen-Anrechnung | Keine Änderung: Korrektur-Wartezeit läuft innerhalb des normalen Versuchslebens; `FlagCorrelationLossIfSessionProblem` greift nur bei Sitzungs-Korrelationsverlust | Die Fristen wirken heute nur als Hinweistext bei Korrelationsverlust; ein Korrektur-Wartezustand ändert daran nichts. Eine separate Frist für Korrekturen ist nicht gefordert. |
| Aufbereitungspfad (`Purpose = IssueAufbereitung`) | Identischer Rückkanal in `ReconcilePreparationAttemptAsync` über dieselbe private Hilfsmethode | Anforderung schließt den Pfad explizit ein; gleicher Kanal, gleiche Dateien, gleiche Korrektursemantik — kein abweichender Mechanismus. |

## Programmabläufe

### Kanalread mit je-Datei-Fehlerisolierung (`ReadAsync`)

1. `ValidateAttemptAsync(attempt, ct)` — unverändert; jede Ausnahme (inkl. verändertes `request.json`, ACL-Verletzung, Fremdbelegung) landet weiter im äußeren catch → `ScmExchangeMessages` mit `Diagnostic`.
2. `accepted.json`: `ReadStableAsync<ScmExchangeAccepted>` + `Correlate` in eigenem try/catch — `JsonException` → `FileErrors`-Eintrag `(File="accepted.json", Kind="parse", Error=ex.Message, Path=ex.Path, LineNumber=ex.LineNumber, BytePositionInLine=ex.BytePositionInLine)`; `IOException` → gleiche Struktur mit `Kind="schema"`, ohne Positionsfelder. Andere Ausnahmen propagieren in den äußeren catch.
3. `actions/`-Scan: `EnsureSafePath`, `Directory.GetFiles` und die >128-Prüfung bleiben im äußeren catch (kanalweit, nicht korrigierbar). Je Datei (Ordinal-Reihenfolge): GUID-Dateinamensprüfung, `ReadStableAsync<ScmExchangeAction>`, `Correlate`, `ActionId`-Gleichheit, `ValidateAction` — alle `IOException`/`JsonException` je Datei → `FileErrors`-Eintrag `(File="actions/{dateiname}.json", Kind=parse|schema)`; valide Aktionen werden gesammelt.
4. `complete.json`: `ReadStableAsync<ScmExchangeComplete>` + `Correlate` + Mengenregeln in eigenem try/catch → `FileErrors`-Eintrag `(File="complete.json", ...)`.
5. Rückgabe: `new ScmExchangeMessages(accepted, actions, complete, Diagnostic: null, FileErrors: fileErrors)` — `Diagnostic` nur aus dem äußeren catch (dann sind alle übrigen Felder leer/null wie heute).

Beteiligte Klassen/Komponenten: `ScmEventExchangeProtocol`, `ScmExchangeMessages`, `ScmExchangeFileError`, `ReadStableAsync<T>`, `Correlate`, `ValidateAction`.

### Fehler-Rückmeldung und Korrekturwarte (beide Reconcile-Pfade)

1. `ReconcileAttemptAsync`/`ReconcilePreparationAttemptAsync` rufen `exchange.ReadAsync` auf; anschließend (nach dem `IsCancelledAsync`-Prüfpunkt) die neue private Hilfsmethode `ReportResponseErrorsAsync(item, attempt, messages, runId, ct)`.
2. `messages.Diagnostic is not null` → unverändert `VerarbeitungUngeklärt` mit `Reason = messages.Diagnostic` (kanalweiter, nicht korrigierbarer Fehler — Vorrang vor `FileErrors`).
3. `messages.FileErrors` nicht leer → Fehlerbild deterministisch serialisieren (`ScmExchangeErrorReport`, gleiche `Json`-Optionen):
   - Serialisiertes Bild == `item.ExchangeErrorJson` → bereits gemeldete Runde: existiert `attempt.ErrorPath` nicht, `WriteResponseErrorAsync` erneut aufrufen (CLI hat die Datei evtl. gelöscht); `ExchangeCorrectionCount` bleibt unverändert.
   - Serialisiertes Bild ≠ `item.ExchangeErrorJson` → `item.ExchangeCorrectionCount++`. Ist der Zähler > `options.Value.MaxResponseCorrectionRounds` → `VerarbeitungUngeklärt` mit `Reason` aus dem letzten Fehler (Datei, Meldung, ggf. Zeile/`BytePositionInLine`); `ExchangeErrorJson` bleibt für den Reason-Kontext gesetzt. Sonst: `WriteResponseErrorAsync(attempt, report mit Round=Zähler)` (atomar, überschreibend), `item.ExchangeErrorJson` = serialisiertes Bild, `item.Reason` = kurzer Hinweis (z. B. „Antwortdatei 'complete.json' ist ungültig und wurde über error.json zurückgemeldet; Korrektur im selben Versuch erwartet (Runde 2 von 3)").
4. `messages.FileErrors` leer und `item.ExchangeErrorJson is not null` → `ClearResponseErrorAsync` (löscht `error.json` best-effort), `item.ExchangeErrorJson = null`; entspricht `item.Reason` dem aus dem gespeicherten Fehlerbild regenerierten Hinweis → `item.Reason = null`.
5. Status bleibt unverändert (`Zugestellt`/`InBearbeitung`); anschließend läuft die bisherige Verarbeitung der validen Meldungen (`Accepted`, `Actions`, `Complete`, `LinkReportedPullRequestAsync`, `FlagCorrelationLossIfSessionProblem`, `SaveChangesAsync`) unverändert weiter.

Beteiligte Klassen/Komponenten: `ScmEventOrchestrator`, `ScmEventExchangeProtocol` (`WriteResponseErrorAsync`, `ClearResponseErrorAsync`), `ScmIncomingEvent` (`ExchangeCorrectionCount`, `ExchangeErrorJson`), `ScmEventOptions` (`MaxResponseCorrectionRounds`), `ScmExchangeErrorReport`.

### Korrigierte Neuablage im selben Versuch

1. Die CLI beobachtet `error.json` beim Polling (dokumentiert via `BuildPrompt`-`instruction`), korrigiert die benannte Datei und legt sie erneut im selben Versuchsverzeichnis ab — ohne `DeliveryAttemptId`- oder `cliRunId`-Wechsel.
2. Der 2-s-Takt (`ScmEventExchangeService.RunOnceAsync` → `DispatchAsync`) liest die neue Datei nach der Zwei-Lese-Stabilitätsprüfung (inhärente Latenz von zwei Abgleichzyklen, wie heute).
3. `ReadAsync` liefert die valide Meldung und keinen `FileErrors`-Eintrag mehr für diese Datei; `ReportResponseErrorsAsync` löscht `error.json` und räumt `ExchangeErrorJson`/`Reason`.
4. Der reguläre Pfad läuft vollständig weiter: `accepted.json` → `InBearbeitung`, `actions/{id}.json` → Outbox-Aktion + `results/{actionId}.json`, `complete.json` → Mengenprüfung, `Verarbeitet`, `report`-Protokoll, `pullRequestNumber`-Verknüpfung, `CollectAttachmentsAsync`. `Attempts` und `DeliveryAttemptId` bleiben unverändert — kein Zustellversuch verbraucht.

Beteiligte Klassen/Komponenten: `ScmEventExchangeService`, `ScmEventOrchestrator`, `ScmEventExchangeProtocol`.

### Erschöpfung der Korrekturrunden

1. Die (`MaxResponseCorrectionRounds` + 1)-te **unterschiedliche** ungültige Ablage: Zähler-Increment überschreitet das Limit.
2. `item.Status = VerarbeitungUngeklärt`, `item.Reason` benennt die zuletzt gemeldete Datei und ihre Parse-Position (z. B. „Antwortdatei 'complete.json' konnte nach 3 Korrekturrunden nicht verwertet werden: <Fehlermeldung> (Zeile 3, Byte 42)"); `error.json` bleibt als letzte Rückmeldung im Versuch bestehen.
3. Klärung nur manuell (Queue): `ResendAsync` verwirft den Versuch und setzt `ExchangeCorrectionCount`/`ExchangeErrorJson` zurück; die nächste Zustellung beginnt mit neuem Versuchszählerstand.

Beteiligte Klassen/Komponenten: `ScmEventOrchestrator`, `ScmIncomingEvent`, `ScmIncomingEventStatus`.

### Prompt-Dokumentation des Rückkanals (`BuildPrompt`)

1. `BuildPrompt` ergänzt den `instruction`-Text: Die Anwendung meldet ungültige Ablagen über die in `errorPath` benannte Fehlerdatei zurück; die CLI soll sie beim Polling mitbeobachten, die benannte Datei korrigieren und im selben Versuch erneut ablegen — ohne CLI-, Lauf- oder Versuchswechsel; nach einer begrenzten Zahl fehlerhafter Ablagen gilt das Ereignis als unklar.
2. Neues Envelope-Feld `errorPath` (= `attempt.ErrorPath`) und `errorSchema` (beschreibt `{protocolVersion,eventId,attemptId,cliRunId,errors:[{file,kind,error,path?,line?,bytePositionInLine?}],round,instruction}` analog dem Stil von `actionSchema`/`completeSchema`).

Beteiligte Klassen/Komponenten: `ScmEventExchangeProtocol` (`BuildPrompt`), `ScmExchangeAttempt` (`ErrorPath`).

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `ScmExchangeFileError` | Datenmodellklasse (Record, in `ScmEventExchangeProtocol.cs`) | Strukturierte Diagnose je Antwortdatei: `File` (versuchsrelativer Name, z. B. `actions/{id}.json`), `Kind` (`"parse"`/`"schema"`), `Error` (Meldung), optional `Path`, `LineNumber`, `BytePositionInLine` (aus `JsonException`). Dient `ScmExchangeMessages.FileErrors` und dem `errors`-Array von `error.json`. |
| `ScmExchangeErrorReport` | Datenmodellklasse (Record, Wire-Typ, in `ScmEventExchangeProtocol.cs`) | Serialisierter Inhalt von `error.json`: Korrelationsfelder (`ProtocolVersion`, `EventId`, `AttemptId`, `CliRunId`), `Errors` (`IReadOnlyList<ScmExchangeFileError>`), `Round` (aktuelle Korrekturrunde), `Instruction` (Aufforderungstext zur korrigierten Neuablage). |

## Änderungen an bestehenden Klassen

### `ScmExchangeMessages` (Datenmodellklasse)

- **Neue Eigenschaften:** `FileErrors` (`IReadOnlyList<ScmExchangeFileError>`, Default leer) — je-Datei-Diagnosen; `Diagnostic` bleibt für kanalweite, nicht korrigierbare Fehler bestehen.

### `ScmExchangeAttempt` (Datenmodellklasse)

- **Neue Eigenschaften:** `ErrorPath` (`string`) — abgeleiteter Pfad `Path.Combine(DirectoryPath, "error.json")`; Verwendung in `WriteResponseErrorAsync`, `ClearResponseErrorAsync` und `BuildPrompt`.

### `ScmEventExchangeProtocol` (Klasse)

- **Geänderte Methoden:** `ReadAsync` — je-Datei-Fehlerisolierung für `accepted.json`, jede `actions/*.json` und `complete.json` (`JsonException` → `Kind="parse"` inkl. Positionsfeldern; `IOException` → `Kind="schema"`); äußerer catch bleibt für kanalweite Fehler (`Diagnostic`) bestehen.
- **Neue Methoden:** `WriteResponseErrorAsync(ScmExchangeAttempt, ScmExchangeErrorReport, CancellationToken)` — `ValidateAttemptAsync` + `Correlate`, atomare Ablage (`.tmp`-Datei + `File.Move` mit `overwrite: true`, `EnsureSafePath`), überschreibt je Runde. `ClearResponseErrorAsync(ScmExchangeAttempt, CancellationToken)` — `EnsureSafePath` + best-effort `File.Delete` von `error.json`.
- **Geänderte Methoden:** `BuildPrompt` — `instruction` um Rückkanal-Dokumentation erweitert; neue Envelope-Felder `errorPath` und `errorSchema`.

### `ScmEventOrchestrator` (Klasse)

- **Neue Methoden:** `ReportResponseErrorsAsync(ScmIncomingEvent, ScmExchangeAttempt, ScmExchangeMessages, Guid runId, CancellationToken)` — Signaturvergleich gegen `item.ExchangeErrorJson`, Zähler-Increment/Limit-Prüfung (`options.Value.MaxResponseCorrectionRounds`), `WriteResponseErrorAsync`/`ClearResponseErrorAsync`, `Reason`-Setzung/Räumung, `VerarbeitungUngeklärt` bei Erschöpfung; gemeinsam von beiden Reconcile-Pfaden genutzt.
- **Geänderte Methoden:** `ReconcileAttemptAsync` — nach `ReadAsync` und `IsCancelledAsync` Aufruf von `ReportResponseErrorsAsync`; der bestehende `Diagnostic`-Block bleibt für kanalweite Fehler (Vorrang). `ReconcilePreparationAttemptAsync` — gleicher Einbau an entsprechender Stelle. Beide Zustellungs-Blöcke (`ZustellungVorbereitet`-Zuweisung, ca. Zeile 421 und 908): `item.ExchangeCorrectionCount = 0; item.ExchangeErrorJson = null;` beim Anlegen eines neuen Versuchs.
- **Geänderte Methoden:** `ResendAsync` — zusätzlich `ExchangeCorrectionCount = 0` und `ExchangeErrorJson = null` zurücksetzen (defensiv, Versuch wird ohnehin neu angelegt).

### `ScmIncomingEvent` (Datenmodellklasse)

- **Neue Eigenschaften:** `ExchangeCorrectionCount` (`int`, Default 0) — Anzahl bereits gemeldeter Korrekturrunden des aktuellen Versuchs. `ExchangeErrorJson` (`string?`) — serialisiertes zuletzt gemeldetes Fehlerbild als Dedup-Signatur; `null` = keine offene Fehlermeldung.

### `ScmEventOptions` (Datenmodellklasse)

- **Neue Eigenschaften:** `MaxResponseCorrectionRounds` (`int`, Default `3`) — maximale Zahl gemeldeter Fehlerablagen je Versuch, bevor das Ereignis `VerarbeitungUngeklärt` wird.

## Datenbankmigrationen

| Migrationsname | Betroffene Tabellen/Spalten | Beschreibung der Änderung |
|----------------|----------------------------|---------------------------|
| `AddScmEventResponseCorrection` | `ScmIncomingEvents`: `ExchangeCorrectionCount` (`INTEGER NOT NULL DEFAULT 0`), `ExchangeErrorJson` (`TEXT NULL`) | Persistiert Korrekturrundenzähler und Fehlerbild-Signatur des laufenden Zustellversuchs (EF Core, `dotnet ef migrations add` + ModelSnapshot). |

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| `error.json`-Pfad | `EnsureSafePath` (kein Reparse-Point in Pfadbestandteilen), Ablage nur im Versuchsverzeichnis | `IOException` → propagiert in den `DispatchCoreAsync`-catch → `VerarbeitungUngeklärt` (Kanal nicht verfügbar) — analog `WriteResultAsync`. |
| `ScmExchangeErrorReport`-Korrelationsfelder | `Correlate`-Prüfung beim Schreiben (ProtocolVersion 1, eventId/attemptId/cliRunId des Versuchs) | `IOException` → kanalweiter Fehlerpfad. |
| `MaxResponseCorrectionRounds` | Werte < 1 werden als 1 behandelt (Clamp beim Lesen) | — |

## Konfigurationsänderungen

| Eintrag | Typ | Standardwert | Zweck |
|---------|-----|--------------|-------|
| `ScmEvents:MaxResponseCorrectionRounds` (`ScmEventOptions.MaxResponseCorrectionRounds`) | `int` | `3` | Maximale Zahl gemeldeter ungültiger Ablagen je Zustellversuch; Bindung besteht bereits (`App.xaml.cs:223`), kein weiterer Registrierungscode nötig. |

## Seiteneffekte und Risiken

- **Bestehende `Read_*`/`Complete_*`-Protokolltests:** Erwarten heute `Diagnostic` für Datei-Fehler (Korrelationsverstoß, Fremdfeld, Mengenregeln, ungültige `pullRequestNumber`); diese Diagnosen wandern in `FileErrors` — Assertions sind umzustellen. `Read_RejectsModifiedRequest` (Host-Integrität) bleibt `Diagnostic`.
- **`Dispatch_EmptyCompletionWithoutReportOrReason_StaysUnresolved` (`ScmEventDispatchTests_AgentActions`):** Erwartet `VerarbeitungUngeklärt` nach beleglosem Abschluss — künftig bleibt das Ereignis offen und `error.json` liegt vor; erst die 4. ungültige Ablage wird unklar. Anpassung erforderlich.
- **Queue-Darstellung:** `Reason` kann nun auch in `Zugestellt`/`InBearbeitung` gesetzt sein (Korrekturhinweis). `Reason` ist bereits die Erklärspalte der Queue; kein Status-Nebeneffekt (kein `NonBlocking`-Eintritt, kein Platzfreigabe-Effekt).
- **`FlagCorrelationLossIfSessionProblem`:** Läuft nach der Fehlerbehandlung unverändert weiter — stirbt die CLI-Sitzung während des Korrekturwartens, wird das Ereignis wie bisher `VerarbeitungUngeklärt`. Risiko: der soeben gesetzte Korrektur-`Reason` wird durch den Sitzungsproblem-Text ersetzt — erwünscht, da der definitive Grund Vorrang hat.
- **`ResendAsync`-Pfad:** Nutzer-Neuversand startet neuen Versuch; Zähler-Reset ist explizit eingeplant, damit ein neuer Versuch wieder die volle Rundenzahl hat.
- **CLI-Writable-Kanal:** Die CLI kann `error.json` lesen/verändern/löschen; der Plan kompensiert dies über die persistierte Signatur (`ExchangeErrorJson`) — ein gelöschtes `error.json` wird bei gleichem Fehlerbild erneut geschrieben, ohne erneut zu zählen.
- **`ScmEventWireCompatibilityTests`:** Neuer Wire-Typ `ScmExchangeErrorReport` — Serialisierungsvertrag (Feldnamen) sollte abgesichert werden.

## Umsetzungsreihenfolge

1. **Wire-/Diagnose-Records und Modell-Träger anlegen**
   - Voraussetzungen: Keine.
   - Beschreibung: `ScmExchangeFileError` und `ScmExchangeErrorReport` in `ScmEventExchangeProtocol.cs` definieren; `ScmExchangeMessages.FileErrors` ergänzen; `ScmExchangeAttempt.ErrorPath` ergänzen.

2. **`ReadAsync` auf je-Datei-Fehlerisolierung umbauen**
   - Voraussetzungen: Schritt 1 (Records/`FileErrors` existieren).
   - Beschreibung: Pro Datei try/catch mit `JsonException`→`parse`/`IOException`→`schema`-Klassifikation; äußerer catch für kanalweite Fehler unverändert.

3. **Fehlerdatei-Schreib-APIs implementieren**
   - Voraussetzungen: Schritt 1; Muster `WriteResultAsync` (`.tmp` + `File.Move`, `EnsureSafePath`, `ValidateAttemptAsync` + `Correlate`).
   - Beschreibung: `WriteResponseErrorAsync` und `ClearResponseErrorAsync` in `ScmEventExchangeProtocol`.

4. **`ScmIncomingEvent` erweitern + EF-Migration**
   - Voraussetzungen: Keine (parallel zu 2/3 möglich); `dotnet ef`-Toolchain wie bei bisherigen Migrationen.
   - Beschreibung: `ExchangeCorrectionCount` + `ExchangeErrorJson` hinzufügen; Migration `AddScmEventResponseCorrection` erzeugen.

5. **`ScmEventOptions.MaxResponseCorrectionRounds` ergänzen**
   - Voraussetzungen: Keine.
   - Beschreibung: Option mit Default `3`; Bindung über Sektion `ScmEvents` bereits vorhanden.

6. **Orchestrator: `ReportResponseErrorsAsync` + Einbau in beide Reconcile-Pfade + Zähler-Reset**
   - Voraussetzungen: Schritte 2–5.
   - Beschreibung: Hilfsmethode implementieren; Aufruf in `ReconcileAttemptAsync` und `ReconcilePreparationAttemptAsync` nach `ReadAsync`; Reset an beiden `ZustellungVorbereitet`-Zuweisungen und in `ResendAsync`.

7. **`BuildPrompt` um Rückkanal-Dokumentation erweitern**
   - Voraussetzungen: Schritt 1 (`ErrorPath` existiert).
   - Beschreibung: `instruction`-Text ergänzen; `errorPath`- und `errorSchema`-Felder im Prompt-Envelope.

8. **Unit-Tests anpassen und neue Protokolltests schreiben**
   - Voraussetzungen: Schritte 2, 3, 7.
   - Beschreibung: `ScmEventExchangeServiceTests` — betroffene Assertions auf `FileErrors` umstellen; neue Tests für Klassifikation, Mischlage, `error.json`-Schreiben/-Überschreiben/-Löschen, Prompt-Dokumentation; ggf. `ScmEventWireCompatibilityTests` für `ScmExchangeErrorReport`.

9. **Integrationstests `ScmEventDispatchTests_ResponseErrors` erstellen**
   - Voraussetzungen: Schritte 4, 6; `ScmDispatchFixture` mit Mehrfach-`DispatchAsync`-Muster (Stabilitätsprüfung) existiert.
   - Beschreibung: E2E-Szenarien laut Tests-Abschnitt; `Dispatch_EmptyCompletionWithoutReportOrReason_StaysUnresolved` anpassen.

10. **Vollbuild + stabile Test-Lanes ausführen**
    - Voraussetzungen: Schritte 1–9.
    - Beschreibung: `dotnet build Softwareschmiede.slnx`; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test` für `Softwareschmiede.Tests` und `Softwareschmiede.IntegrationTests` (Filter `Category!=OsInterface`), synchron im Vordergrund; `dotnet format Softwareschmiede.slnx --verify-no-changes`.

11. **Dokumentation (Folgeschritt 12)**
    - Voraussetzungen: Schritte 1–10.
    - Beschreibung: `docs/help/plugins/github-ereignisse/business-rules.md`, `ereignisablaeufe.md`, `troubleshooting.md` um den Fehler-Rückkanal ergänzen.

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `Read_InvalidAcceptedJson_ReportsParseFileError` | `ScmEventExchangeServiceTests` | Stabile ungültige `accepted.json` → `FileErrors` mit `File="accepted.json"`, `Kind="parse"`, `LineNumber`/`BytePositionInLine` gesetzt; `Diagnostic` null. |
| `Read_SchemaViolation_ReportsSchemaFileError` (Theory) | `ScmEventExchangeServiceTests` | Korrelationsverstoß / `ActionId` ≠ Dateiname / ungültige `Kind` / Abschluss-Mengenregel → `FileErrors` mit `Kind="schema"` und benannter Datei. |
| `Read_InvalidActionFile_KeepsValidMessages` | `ScmEventExchangeServiceTests` | Mischlage: valide `accepted.json` + valide Aktionsdatei + invalide Aktionsdatei → `Accepted`/`Actions` gefüllt, `FileErrors` enthält nur die invalide Datei. |
| `Read_ModifiedRequest_RemainsChannelDiagnostic` | `ScmEventExchangeServiceTests` | Host-Integrität: verändertes `request.json` → `Diagnostic` gesetzt, `FileErrors` leer. |
| `Read_TooManyActions_RemainsChannelDiagnostic` | `ScmEventExchangeServiceTests` | >128 Aktionsdateien → `Diagnostic`, kein `FileErrors`-Eintrag. |
| `Error_WritesAndOverwritesAtomically` | `ScmEventExchangeServiceTests` | `WriteResponseErrorAsync` legt `error.json` atomar an und überschreibt bei neuer Runde; Korrelationsfelder stimmen. |
| `Error_ClearedAfterCleanRead` | `ScmEventExchangeServiceTests` | `ClearResponseErrorAsync` entfernt `error.json`; fehlende Datei ist fehlertolerant. |
| `Prompt_DocumentsErrorChannel` | `ScmEventExchangeServiceTests` | `instruction` beschreibt Fehlerbeobachtung + korrigierte Neuablage; `errorPath`/`errorSchema` im Envelope vorhanden. |
| `ErrorReport_WireShape_IsStable` | `ScmEventWireCompatibilityTests` | Serialisierungsvertrag von `ScmExchangeErrorReport`/`ScmExchangeFileError` (Feldnamen). |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `Read_RejectsInvalidCorrelationAndUnknownRemoteTargets` (`ScmEventExchangeServiceTests`) | Korrelations-/Fremdfeld-Fehler je Aktionsdatei landen künftig in `FileErrors` statt `Diagnostic`. |
| `Complete_SelfExecutedRemoteActions_RequireReport`, `Complete_ReportedPullRequestNumber_IsValidated` (`ScmEventExchangeServiceTests`) | Mengenregel-Verletzungen → `FileErrors` statt `Diagnostic`-Assertion. |
| `Complete_RequiresReasonForNoAction` (`ScmEventExchangeServiceTests`) | Prüft `Complete is null` bei ungültigem Abschluss — zusätzlich `FileErrors` auf `complete.json` assertieren. |
| `Dispatch_EmptyCompletionWithoutReportOrReason_StaysUnresolved` (`ScmEventDispatchTests_AgentActions`) | Belegloser Abschluss erzeugt künftig `error.json` + offenes Ereignis statt `VerarbeitungUngeklärt`; Assertion auf neues Verhalten umstellen. |

### E2E-Tests (primärer Funktionsnachweis)

Der Benutzerfluss dieses Features ist der Kanal CLI ↔ Anwendung (Dateiablage → Abgleich → `error.json` → korrigierte Ablage → `Verarbeitet`/„Queue-Anzeige"). Der primäre Funktionsnachweis liegt in `ScmEventDispatchTests_*` (reales Dateisystem, reale Services, gemockte CLI-Grenze über `ScmDispatchFixture`). Es gibt **kein neues UI-Element** (kein Dialog, Overlay, Ribbon-Eintrag); die einzige UI-Sichtbarkeit ist die bestehende Status/`Reason`-Anzeige der Ereignis-Queue — daher sind **keine FlaUI-E2E-Tests** und keine geometrischen Assertions erforderlich.

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|-------------------|
| Pflicht | Ungültiges `complete.json` (z. B. unbekanntes Feld) → `error.json` liegt im Versuch, Ereignis bleibt offen (`InBearbeitung`/`Zugestellt`), `ExchangeCorrectionCount = 1`, `Reason` benennt Datei+Runde; korrigierte Neuablage → `Verarbeitet` inkl. `report`-Protokoll und `pullRequestNumber`-Verknüpfung; `error.json` entfernt | `ScmEventDispatchTests_ResponseErrors` (`Reconcile_InvalidComplete_WritesErrorFile_ThenCorrectedCompletes`) | Happy Path: ungültige Ablage → Fehlerdatei → Korrektur → regulärer Abschluss ohne neuen Versuch | Gesamter Nutzerfluss über Kanal, Orchestrator und Persistenz — nur E2E prüfbar. |
| Pflicht | Ungültige `accepted.json` (JSON-Syntaxfehler) → `error.json` mit `Kind="parse"` + Position; Ereignis bleibt `Zugestellt`; Korrektur → `InBearbeitung`; anschließend `complete.json` → `Verarbeitet` | `ScmEventDispatchTests_ResponseErrors` (`Reconcile_InvalidAccepted_WaitsForCorrection`) | Parse-Fehler-Rückkanal für die Annahmedatei | Zustandsfolge über mehrere Abgleiche nur E2E darstellbar. |
| Pflicht | Ungültige `actions/{id}.json` (unbekannte `kind`) → `error.json` nennt `actions/{id}.json` mit `Kind="schema"`; keine `results/{id}.json`-Fehlerbestätigung; Korrektur → Outbox-Aktion + `results/{id}.json` | `ScmEventDispatchTests_ResponseErrors` (`Reconcile_InvalidAction_ReportsError_NotAResult`) | Einheitlicher `error.json`-Mechanismus statt `results/`-Missbrauch | Unterscheidung Fehler-Rückkanal vs. Aktionsergebnis nur über echten Kanal prüfbar. |
| Pflicht | Wiederholte identische ungültige Ablage über mehrere Abgleiche → `ExchangeCorrectionCount` bleibt 1; veränderte ungültige Ablage → Zähler steigt; nach `MaxResponseCorrectionRounds+1` unterschiedlichen Fehlerbildern → `VerarbeitungUngeklärt`, `Reason` nennt Datei und Position | `ScmEventDispatchTests_ResponseErrors` (`Reconcile_RepeatedSameError_CountsOnce_ExhaustionEndsUnresolved`) | Signatur-Dedup + Limit-Erschöpfung + terminaler Reason | Zählverhalten über Zyklen/Neustarts nur E2E prüfbar. |
| Pflicht | Aufbereitungspfad (`Purpose = IssueAufbereitung`): ungültiges `complete.json` → `error.json` + offen; korrigierte Ablage (gültiges `issueBodyUpdate` + Abschluss) → `Verarbeitet` | `ScmEventDispatchTests_ResponseErrors` (`ReconcilePreparation_InvalidComplete_WaitsForCorrection`) | Gleicher Rückkanal in `ReconcilePreparationAttemptAsync` | Zweiter Abgleichspfad mit eigenem Promptbody — separater E2E-Nachweis. |
| Pflicht | Korrektur ohne Sitzungsverlust: `AcceptedUtc`/`Attempts`/`DeliveryAttemptId` unverändert; Host-Integritätsfehler (verändertes `request.json`) → weiterhin sofort `VerarbeitungUngeklärt` ohne `error.json` | `ScmEventDispatchTests_ResponseErrors` (`Reconcile_CorrectionKeepsAttempt_IntegrityStaysTerminal`) | Kein Versuchsverbrauch; Scope-Grenze korrigierbar vs. Integrität | Persistenzinvarianten über Abgleiche nur E2E. |
| Optional | Anwendungsneustart-Dauerhaftigkeit: `ExchangeCorrectionCount`/`ExchangeErrorJson` persistiert → nach Rehydration (neuer DbContext/Scope) bleibt Zählerstand erhalten | `ScmEventDispatchTests_ResponseErrors` | Neustartfestigkeit des Zählers | Persistenzverhalten. |

Keine bestehenden FlaUI-E2E-Tests betroffen. Keine bestehenden Dispatch-E2E-Tests außer `Dispatch_EmptyCompletionWithoutReportOrReason_StaysUnresolved` (siehe oben) betroffen.

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path: ungültiges `complete.json` wird zurückgemeldet und korrigiert | CLI legt syntaktisch ungültiges `complete.json` ab | Ereignis `InBearbeitung`, Versuch aktiv, `ExchangeCorrectionCount = 0`, kein `error.json` | 2-s-Abgleich liest stabile Datei → `FileErrors` → `error.json` atomar geschrieben, Zähler = 1, Status offen, `Reason` gesetzt → CLI legt korrigierte Datei ab → zwei Abgleiche (Stabilität) → `error.json` gelöscht, Signatur/`Reason` geräumt → Abschluss-Mengenprüfung → `Verarbeitet` | `error.json` mit benannter Datei/Fehlerart/Position; dann Ereignis `Verarbeitet`, `Attempts` unverändert, Attachments/`pullRequestNumber`/`report` verarbeitet | `Reconcile_InvalidComplete_WritesErrorFile_ThenCorrectedCompletes` (E2E) |
| 2 | Wartesituation: unveränderte ungültige Ablage | Kein neuer CLI-Deposit | `error.json` geschrieben, Zähler = 1, Status offen | Jeder 2-s-Abgleich erzeugt dasselbe Fehlerbild → Signatur gleich → kein Zähler-Increment; `error.json` fehlt → neu geschrieben | Ereignis wartet stabil; keine Eskalation; CLI kann jederzeit korrigieren | `Reconcile_RepeatedSameError_CountsOnce_ExhaustionEndsUnresolved` (E2E) |
| 3 | Erschöpfung der Korrekturrunden | CLI legt die (`Max`+1)-te unterschiedliche ungültige Datei ab | Zähler = `MaxResponseCorrectionRounds` | Abgleich erkennt neues Fehlerbild → Zähler > Max → `VerarbeitungUngeklärt` | `Reason` nennt letzte Datei + Fehler + Position; Klärung nur manuell (`ResendAsync` setzt Zähler zurück) | `Reconcile_RepeatedSameError_CountsOnce_ExhaustionEndsUnresolved` (E2E) |
| 4 | Mischlage: valide + invalide Dateien im selben Read | CLI legt valide `accepted.json`, eine valide und eine invalide Aktionsdatei ab | Versuch aktiv | `ReadAsync` liefert `Accepted` + eine `Action` + `FileErrors` für die invalide Aktionsdatei | `InBearbeitung`, Outbox-Aktion + `results/{id}.json` für die valide Aktion; `error.json` benennt die invalide Datei; Ereignis bleibt offen | `Read_InvalidActionFile_KeepsValidMessages` + E2E `Reconcile_InvalidAction_ReportsError_NotAResult` |
| 5 | Host-Integritätsfehler (Scope-Ausschluss) | `request.json` verändert / ACL-Verletzung | Versuch aktiv | Abgleich → `Diagnostic` (kanalweit) → sofort `VerarbeitungUngeklärt`; keine `error.json` | Ereignis unklar, kein Rückkanal | `Read_ModifiedRequest_RemainsChannelDiagnostic` + E2E `Reconcile_CorrectionKeepsAttempt_IntegrityStaysTerminal` |
| 6 | Aufbereitungspfad | Ungültiges `complete.json` im `IssueAufbereitung`-Versuch | Internes Aufbereitungsereignis `Zugestellt`/`InBearbeitung` | `ReconcilePreparationAttemptAsync` → gleicher Rückkanal; Korrektur → `issueBodyUpdate`-Abschluss | `error.json` analog; Ereignis `Verarbeitet` nach Korrektur | `ReconcilePreparation_InvalidComplete_WaitsForCorrection` (E2E) |
| 7 | Neustartfestigkeit | Anwendung startet zwischen Fehlerrunden neu | `ExchangeCorrectionCount = 1`, `error.json` geschrieben | Erster Abgleich nach Neustart: gleiches Fehlerbild → Signatur gleich (persistiert) → kein doppelter Zähler | Zählerstand bleibt; keine erneute Runde | Persistenz-Assertion im E2E-Szenario 4 |

## Offene Punkte

| # | Offener Punkt | Empfohlener Vorschlag |
|---|---------------|----------------------|
| 1 | Keine — alle in der Anforderung gelisteten Fragen (Ort/Name der Fehlerdatei, Zählort, Rückkanal-Reichweite, Mischlage, Wartestatus, Fristen-Anrechnung, Aufbereitungspfad) wurden in den Designentscheidungen festgelegt; die Scope-Ausschlüsse wurden vom Anwender bestätigt (2026-12-01). | — |
