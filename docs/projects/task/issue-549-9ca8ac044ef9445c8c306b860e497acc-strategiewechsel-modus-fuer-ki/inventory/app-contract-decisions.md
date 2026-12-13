# App-seitige Vertrags- und Speicherentscheidungen für die Orchestrierung

Diese Datei konsolidiert die Recherche zu bestehenden manuellen Service-Pfaden, Prompt-Speicherung, Audit, Größenlimits und Nicht-Zielen. Sie ist Eingabe für die Nachplanung; Klassen-/Methodennamen sind Bestandsreferenzen, keine verbindliche Implementierungsvorgabe.

## Bestehende manuelle Service-Pfade

Zentraler Serialisierungspunkt ist `ScmTaskCoordinator.Shared` mit pro-`WorkItemId`-Sperren. MCP-Aktionen müssen dieselben Services und Sperren verwenden wie die UI.

| Aktion | Bestehender Pfad | Vertragsfolgerung |
|---|---|---|
| Aufgabe zu Issue starten/anlegen | `WorkItemService.CreateFromIssueAsync`; automatisierter Pfad `CreateFromIssueEventAsync`; Auflösung über `ScmEventTaskResolver.ResolveIssueAsync` unter Issue-Gate | Dedup über SourceKey/Unique-Index ist vorhanden; MCP muss denselben Pfad nutzen und Rennen als idempotenten Erfolg bzw. bestehende Aufgabe behandeln |
| Aufgabe zu Security-Issue starten | UI `ProjectDetailViewModel.CreateWorkItemFromAlertAsync` über `IIssueCreateProvider`, danach `WorkItemService.CreateFromAlertAsync` | MCP muss aus einem Dependabot-Ereignis zuerst dieselbe Alert-/Issue-Domänenstruktur erzeugen und dann diesen Pfad nutzen; Duplikate über `AlertReference.SourceKey` |
| Aufgabe zu Pull Request starten/anlegen | `WorkItemService.CreateFromPullRequestAsync`; Auflösung `ScmEventTaskResolver.ResolvePullRequestAsync` | Unique-Index auf Provider/Repository/PR-Nummer ist vorhanden; Fehlerbilder müssen als stabile MCP-Fehlercodes übersetzt werden |
| Vollständigen Aufgabenprozess starten | `DevelopmentProcessService.StartProcessAndCliAsync` bzw. `RestartCliAsync` | „CLI starten“ bedeutet kein Erzeugen einer Aufgabe, sondern Start/Wiederstart der CLI einer bestehenden, nicht pausierten und nicht beendeten Aufgabe |
| CLI beenden | `AiExecutionService.StopCliAsync` | Bereits weitgehend idempotent; nicht laufende CLI ist kein harter Fehler, sondern definiertes Ergebnis |
| Aufgabe beenden | `DevelopmentProcessService.CompleteAsync` | Offene To-dos blockieren; Fehler muss als stabiler Konflikt-/Fachfehler zurückgegeben werden |
| Aufgabe löschen | `WorkItemService.DeleteAsync`/`DiscardAsync`/`ArchiveAsync` | Nicht Teil der MCP-Aktionsmenge; muss manuell weiter funktionieren |
| Pause | `WorkItemService.SetPauseAsync` | Pausierte Aufgaben verzögern heute geplante Prompts; für die Orchestrierung muss ein expliziter Promptversuch an eine pausierte Aufgabe dagegen eindeutig abgelehnt werden |
| Prompt an laufende Aufgabe | `PromptScheduleDispatchService.SchedulePromptAsync`, ACP `IAcpSession.SendPromptAsync` | `WaitingForSession` darf im Orchestrierungswerkzeug nicht als stille erfolgreiche Zustellung gelten; nur echte Annahme/Zustellung bzw. eindeutiger Status |
| Status abfragen | `WorkItemService.GetByIdAsync`, `GetDetailAsync`, `GetActiveWorkItemsAsync`, `AiExecutionService.GetLiveRunStatus`, `PromptScheduleDispatchService.GetScheduledPromptStatus` | Rückgabe muss Status, Ausführungsstatus, Live-Run-Status, Pause und geplante Prompts projektbezogen abbilden |
| PR im SCM ablehnen | keine App-Funktion; erfolgt manuell im SCM | Das Issue verlangt keine neue App-Fähigkeit, sondern die unveränderte manuelle Eingriffsmöglichkeit; als Regressionstest/Invariante absichern |

## Prompt-Speicherung

`AppSetting.Value` ist mit `HasMaxLength(2000)` begrenzt und daher für Orchestrierungs-Prompts ungeeignet. Vorhandene unbegrenzte Textmuster sind u. a. `PromptTemplate.PromptText`, `ScheduledPrompt.PromptText` und `WorkItem.RequirementDescription`.

Verbindliche Entscheidung für die Planung:

- Der globale Orchestrierungs-Prompt wird **nicht** in `AppSetting.Value` gespeichert, sondern in einer eigenen persistenten Entität bzw. einem eigenen Datensatz nach dem `PromptTemplate`-Muster mit unbegrenztem Textfeld, `UpdatedUtc` und optionaler Versions-/Hash-Information.
- Der projektbezogene Orchestrierungs-Prompt wird projektbezogen in einer eigenen Spalte/1:1-Tabelle mit unbegrenztem Textfeld gespeichert.
- Die fachliche UI-/Importvalidierung begrenzt beide Prompts auf maximal 64 KiB UTF-8-Text. Leer bedeutet beim projektbezogenen Prompt „kein zusätzlicher Prompt“; der globale Prompt darf ebenfalls leer sein. Größenüberschreitung wird beim Speichern verständlich abgelehnt und nicht trunkiert.
- `AppSetting` bleibt nur für kleine skalare Einstellungen (Modus, Plugin-Auswahl, Flags) zuständig.

## Audit- und Korrelationsmodell

Vorhandene Tabellen (`NotificationDispatchLog`, `ScmIncomingEvent`, `ScmOutgoingAction`, `LogEntry`) enthalten keine explizite, indizierte Repository-Korrelation für projektbezogene Orchestrierungsaktionen. Daher ist ein eigenes projektbezogenes Audit-Entity erforderlich. Es muss mindestens enthalten:

- `ProjectId` und normalisierte Repository-Korrelation (`RepositoryId`/Node-ID bzw. kanonischer Schlüssel),
- `SessionId`/interne Orchestrierungs-Session-Kennung und `CliRunId` soweit vorhanden,
- Zustell-Batch-ID und optional Einzelereignis-ID,
- Werkzeugname, `requestId`/Idempotenzschlüssel, wesentliche Parameter in redigierter Form,
- Bestätigungs-/Konfliktkennung und ob ein Bestätigungs-Flag verwendet wurde,
- Ergebnis/Fehlercode, Zeitpunkt, technische Korrelations-ID.

Kausalität ist verbindlich batchbezogen: Eine Aktion wird dem serverseitig zum Aufrufzeitpunkt offenen Zustell-Batch zugeordnet. Vom Modell gelieferte Ereignis- oder Korrelations-IDs werden nur als ungeprüfte Hinweise gespeichert. Einzelereignis-Kausalität ist nicht erforderlich, weil die KI mehrere Ereignisse gemeinsam bewerten soll; unklare oder mehrfache Ursachen werden dadurch ehrlich als Batch-Kontext dargestellt.

## Größen- und Batch-Grenzen

Bestehende Referenzwerte: `ScmEventExchangeProtocol.MaximumMessageBytes` 1 MiB, Attachments maximal 10 MiB/16 Dateien, Pending-Work-Orders maximal 10 pro Abruf, Json-`MaxDepth` 16. Daraus abgeleitete verbindliche Planungsgrenzen:

- Einzelnes MCP-Tool-Request- oder Response-Payload: höchstens 1 MiB.
- Ereignis-Batch als ein Prompt: höchstens 32 Ereignisse und insgesamt höchstens 1 MiB normalisiertes JSON; bei Überschreitung werden mehrere Batches in serversequenzieller Reihenfolge gebildet.
- Rohpayload je Ereignis: höchstens 256 KiB durable im Normalfall; größere Payloads werden trunkiert, mit `rawPayloadTruncated=true` und dem SHA-256-Hash der vollständigen Originalpayload gespeichert. Der Hash wird vor der Trunkierung gebildet.
- Prompt-Texte und Zwischenprompts: höchstens 64 KiB.
- Idempotenz- und Korrelationskennungen: höchstens 128 Zeichen.
- JSON-Tiefe maximal 16; unbekannte JSON-Felder bei vertraglichen Requests ablehnen.

## Nicht-Ziel-Absicherung

- Der vorhandene Datei-Antwortkanal ist runId-/task-scoped und ACL-gesichert. Ein Cross-Session-Risiko entsteht nur, wenn die Orchestrierungs-Session ein Aufgaben-Arbeitsverzeichnis teilt; daher bleibt ihr leeres eigenes Arbeitsverzeichnis zwingend.
- `session/load` darf für die Orchestrierung ausschließlich mit der am eigenen Projekt persistierten SessionId verwendet werden. Es gibt kein Werkzeug und keinen Hostpfad, mit dem fremde SessionIds geladen oder angesprochen werden können.
- Der `WaitingForSession`-Mechanismus für geplante Prompts darf im smarten Orchestrierungspfad nicht dazu führen, dass Prompts später unerwartet zugestellt werden; die Orchestrierung erhält eindeutige Fehler-/Statusrückmeldungen.
- Es existiert heute keine anwendungseigene Langzeitkomprimierung. Die App darf auch im Zielbild keine eigene Historien-Komprimierung oder Zusammenfassung des Orchestrierungskontexts implementieren; zulässig ist nur die anbieter-/CLI-eigene Kontextverwaltung einer fortgesetzten Session.

## Serverseitige Work-Order-Abschluss-/Endmeldungssemantik im smarten Modus

Verbindliche Entscheidung für die Planung (schließt die Inventory-Lücke der an die klassische `ScmIncomingEvent`-Statusmaschine gekoppelten Work-Order-Abschlusssemantik): Der Server-Arbeitsauftrag ist im smarten Modus ein reiner **Transportauftrag** bis zur durablen Aufnahme in der App — er trägt keinen fachlichen KI-Verarbeitungsendstatus.

- **`Completed` bei durablem Commit:** Die Work-Order gilt als abgeschlossen (`Completed`), sobald das normalisierte Ereignis atomar und durable im projektbezogenen Ereignisspeicher der App aufgenommen wurde (inklusive lokaler Zustellsequenz und Herkunftskorrelation zur serverseitigen Sequenz). Sie wird **nicht** erst bei Batch-Zustellung an die Orchestrierung, Turn-Ende oder fachlicher Abarbeitung abgeschlossen. Pause, nicht laufende Orchestrierungs-Session oder spätere Zustellfehler verändern diese Transport-Endmeldung nicht, weil der durable projektbezogene Speicher ab dem Commit Verlustfreiheit und Recovery trägt.
- **Duplikate:** Ein bereits durable im projektbezogenen Speicher vorhandenes Duplikat desselben EventKeys ist ebenfalls `Completed` (idempotente Transportbestätigung, keine Doppelverarbeitung).
- **Policy-Verwerfungen:** Deterministische Absender-Policy-Verwerfungen (Ereignis nicht berechtigt) werden nicht an die Orchestrierung zugestellt, aber als vollständig geprüfte Filterentscheidung nachvollziehbar protokolliert und transportseitig `Completed` gemeldet; sie dürfen nicht endlos retryen.
- **`NotApplicable` + Release** bleibt ausschließlich lokaler Nichtzuständigkeit vorbehalten (Provider unbekannt, Repository lokal nicht registriert oder auflösungsseitige Identitätsinkonsistenz), damit eine andere Instanz zuständig sein kann. Pause, nicht erreichbare Orchestrierungs-Session, Repository-Konflikt/Mehrfachzuordnung oder Policy-Verwerfung sind niemals `NotApplicable`.
- **Repository-Konflikt:** Ein lokal registriertes, aber wegen unaufgelöster Mehrfachzuordnung nicht eindeutig einem Projekt zuordenbares Repository wird nicht still verworfen oder freigegeben: Die Aufnahme endet mit `Failed` samt verständlicher, redigierter Projekt-/Repository-Konfliktdiagnose. Der Server nutzt seine vorhandene Retry-/MaxAttempts-Semantik; der dauerhafte Fehler bleibt sichtbar/offen, und die Rohpayload bleibt entsprechend den Server-Retention-Regeln nachvollziehbar. Nach Konfliktauflösung darf eine erneute Zustellung/Reconciliation wieder erfolgreich durable aufgenommen werden.
- **Sonstige Fehler:** Jeder andere Fehler vor erfolgreichem durablem Commit im projektbezogenen Speicher wird als `Failed` gemeldet (Retry durch den Server). Erst der nachweislich erfolgreiche atomare Commit erlaubt `Completed` — dadurch gibt es weder vorschnelle Endmeldung noch unendlich offene Leases.
- **Abgrenzung:** Die klassische Endmeldungssemantik über `ScmIncomingEvent` bleibt unverändert. Die MCP-/Batch-Korrelation der Orchestrierung nutzt ausschließlich den projektbezogenen Ereignisspeicher; der Server verfolgt keinen fachlichen KI-Verarbeitungsendstatus.

## Serverseitige Transportsequenz und Consumer-Trennung (Schritt 3)

Verbindliche Ergänzung des Pull-Vertrags:

- Jeder serverseitige SCM-Arbeitsauftrag trägt `ConsumerKind` (`Classic` oder `SmartOrchestration`), `EventStreamKey` und die durable, je logischem Strom strikt monotone `ServerSequence`. Lücken durch Dedup, Transaktionsabbrüche oder spätere Filter sind zulässig; Reihenfolge und Eindeutigkeit innerhalb eines Streams sind verbindlich. Die Sequenz wird zusätzlich in das eingebettete normalisierte Ereignis gespiegelt, sofern der Producer sie dort noch nicht gesetzt hat.
- Der logische Stream ist `(ConsumerKind, ProviderInstallationKey, Host, RepositoryId)`. Die klassische Consumer-Art behält aus Mischstandsgründen die bisherigen Deduplikations- und EventVersionKeys unverändert; smarte Transportaufträge namespace diese Schlüssel zusätzlich, damit beide Auftragsmengen disjunkt bleiben.
- Relay-Tokens erhalten serverseitig eine authoritative Consumer-Art. Eine fehlende Consumer-Deklaration der App bedeutet aus Mischstandsgründen `Classic`. Ein smartes Token ohne eindeutig smarte Deklaration wird fail-closed abgelehnt; unbekannte oder nicht zur Token-Art passende Deklarationen werden mit HTTP 400 abgelehnt, fremde Aufträge erscheinen bei Claim/Release/Completion als nicht vorhanden.
- Die aktuelle klassische App deklariert `Classic` ausdrücklich. Eine alte App ohne Deklaration erhält weiterhin denselben klassischen Strom. Die smarte Zustellreihenfolge und ihre app-lokale durable Sequenz sind späteren Schritten vorbehalten und dürfen die serverseitige Transportsequenz nicht neu interpretieren.
