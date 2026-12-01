# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Maschinenlesbare Fehlerdatei im Versuchsverzeichnis bei stabiler, ungültiger Antwortdatei — benennt Datei, Fehlerart (`parse`/`schema`), Parser-Details (Meldung, Zeile/`BytePositionInLine`) und Korrekturaufforderung; für die CLI beim Polling beobachtbar | `error.json` mit Wire-Typ `ScmExchangeErrorReport` (`errors[]` mit `file`/`kind`/`error`/`path`/`line`/`bytePositionInLine`, `round`, `instruction`), atomar via `WriteResponseErrorAsync` (`.tmp` + `File.Move`, `EnsureSafePath`, `Correlate`); Überschreiben je Runde, Löschen bei fehlerfreiem Read | `Error_WritesAndOverwritesAtomically`, `Error_ClearedAfterCleanRead`, `Read_InvalidAcceptedJson_ReportsParseFileError`, `Read_SchemaViolation_ReportsSchemaFileError` (Unit); E2E-Szenarien 1–4 | Abgedeckt |
| Ereignis bleibt in offenem Status (nicht `VerarbeitungUngeklärt`); 2-s-Abgleich verarbeitet korrigierte Neuablage im selben Versuch ohne `Attempts`-/`DeliveryAttemptId`-Verbrauch | Signaturvergleich gegen persistiertes `ExchangeErrorJson` (Dedup pro 2-s-Zyklus), Status bleibt `Zugestellt`/`InBearbeitung`, `Reason` trägt Hinweis; kein neuer Versuch | E2E `Reconcile_CorrectionKeepsAttempt_IntegrityStaysTerminal` (`AcceptedUtc`/`Attempts`/`DeliveryAttemptId` unverändert), `Reconcile_RepeatedSameError_CountsOnce_ExhaustionEndsUnresolved` | Abgedeckt |
| Nach valider Ablage läuft regulärer Pfad vollständig weiter (`accepted.json` → `InBearbeitung`, `actions/{id}.json` → Outbox + `results/{id}.json`, `complete.json` → Mengenprüfung/`Verarbeitet`/`report`/`pullRequestNumber`/Attachments) | Programmablauf „Korrigierte Neuablage im selben Versuch": `ClearResponseErrorAsync`, Signatur/`Reason`-Räumung, danach unveränderte Verarbeitung | E2E `Reconcile_InvalidComplete_WritesErrorFile_ThenCorrectedCompletes` (inkl. `report`-Protokoll und `pullRequestNumber`-Verknüpfung) | Abgedeckt |
| Nach Erreichen der Maximalzahl: `VerarbeitungUngeklärt` mit `Reason`, der zuletzt gemeldete Datei und Parse-Position nennt | `ScmEventOptions.MaxResponseCorrectionRounds` (Default 3, Clamp <1→1); (N+1)-tes unterschiedliches Fehlerbild → `VerarbeitungUngeklärt` mit Reason (Datei, Meldung, Zeile/Byte) | E2E `Reconcile_RepeatedSameError_CountsOnce_ExhaustionEndsUnresolved`, Akzeptanzszenario 3 | Abgedeckt |
| Prompt (`BuildPrompt`/`instruction`) dokumentiert den Rückkanal (Fehlerdatei beobachten, korrigieren, erneut ablegen — kein Versuchs-/Laufwechsel) | `instruction`-Erweiterung + neue Envelope-Felder `errorPath`/`errorSchema`; gilt automatisch für beide Pfade, da `ScmExchangeAttempt.Prompt` für reguläre und Aufbereitungs-Zustellung genutzt wird | `Prompt_DocumentsErrorChannel` (Unit) | Abgedeckt |
| Gilt für beide Abgleichspfade (`ReconcileAttemptAsync` und `ReconcilePreparationAttemptAsync` / Purpose `IssueAufbereitung`) | Gemeinsame private Hilfsmethode `ReportResponseErrorsAsync`, Einbau an beiden Stellen nach `ReadAsync`/`IsCancelledAsync` | E2E `ReconcilePreparation_InvalidComplete_WaitsForCorrection`, Akzeptanzszenario 6 | Abgedeckt |
| Fehler je Datei isoliert klassifiziert (statt den ganzen Read in `Diagnostic` zu kippen); valide Meldungen desselben Reads bleiben verwertbar (Mischlage) | `ReadAsync`-Umbau: je-Datei-try/catch für `accepted.json`, jede `actions/*.json`, `complete.json` → `FileErrors`; kanalweite Fehler bleiben im äußeren catch → `Diagnostic` | `Read_InvalidActionFile_KeepsValidMessages` (Unit), Akzeptanzszenario 4 | Abgedeckt |
| Korrekturrunden-Zähler neu, neustartfest und nicht über den CLI-schreibbaren Kanal manipulierbar | Persistierte Eigenschaften `ExchangeCorrectionCount` + `ExchangeErrorJson` am `ScmIncomingEvent`, EF-Migration `AddScmEventResponseCorrection`; Reset an beiden `ZustellungVorbereitet`-Zuweisungen und in `ResendAsync` | E2E (optional) Neustart-Rehydration; Akzeptanzszenario 7 | Abgedeckt |
| Scope-Ausschluss: Host-Integritätsfehler (verändertes `request.json`, ACLs, Fremdbelegung, `MaximumMessageBytes`, >128 Aktionsdateien) bleiben unmittelbar `VerarbeitungUngeklärt` | Äußerer catch in `ReadAsync` und bestehender `Diagnostic`-Block mit Vorrang bleiben unverändert; explizit als Scope-Ausschluss 1 dokumentiert | `Read_ModifiedRequest_RemainsChannelDiagnostic`, `Read_TooManyActions_RemainsChannelDiagnostic` (Unit); E2E `Reconcile_CorrectionKeepsAttempt_IntegrityStaysTerminal`; Akzeptanzszenario 5 | Abgedeckt |
| Scope-Ausschlüsse: keine Remote-Rückmeldung, keine Auto-Reparatur, keine Änderung an `results/`-Mechanismus/Attachments-Toleranz/Fristen/Sicherheitsgrenzen | Als Scope-Ausschlüsse 2–6 mit Begründung und Status `bestätigt` dokumentiert; `Reichweite`-Entscheidung grenzt korrigierbar (Datei-Inhalt) vs. terminal (Kanal-Integrität) | Indirekt über Unit-/E2E-Tests der Scope-Grenze (s. o.) | Abgedeckt |

## Fehlende oder unvollständige Testanforderungen

Keine.

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Happy Path: ungültiges `complete.json` → `error.json` → korrigierte Ablage → `Verarbeitet` inkl. `report`/`pullRequestNumber` | `Reconcile_InvalidComplete_WritesErrorFile_ThenCorrectedCompletes` (`ScmEventDispatchTests_ResponseErrors`) | Abgedeckt |
| Parse-Fehler an `accepted.json` → Korrektur → `InBearbeitung` → `Verarbeitet` | `Reconcile_InvalidAccepted_WaitsForCorrection` | Abgedeckt |
| Schema-Fehler an `actions/{id}.json` → `error.json` statt `results/`-Missbrauch; Korrektur → Outbox + `results/{id}.json` | `Reconcile_InvalidAction_ReportsError_NotAResult` | Abgedeckt |
| Signatur-Dedup über Abgleichzyklen + Erschöpfung → `VerarbeitungUngeklärt` mit letztem Fehler als `Reason` | `Reconcile_RepeatedSameError_CountsOnce_ExhaustionEndsUnresolved` | Abgedeckt |
| Identischer Rückkanal im Aufbereitungspfad (`IssueAufbereitung`) | `ReconcilePreparation_InvalidComplete_WaitsForCorrection` | Abgedeckt |
| Kein Versuchsverbrauch bei Korrektur; Host-Integritätsfehler bleibt sofort terminal ohne `error.json` | `Reconcile_CorrectionKeepsAttempt_IntegrityStaysTerminal` | Abgedeckt |
| Neustartfestigkeit des Zählers (Rehydration über neuen DbContext/Scope) | Optionales E2E-Szenario in `ScmEventDispatchTests_ResponseErrors` | Abgedeckt (optional) |
| Queue-Bedienaktionen („Erneut prüfen", „Status prüfen", `OpenFromQueueAsync`) als Auslöser | — | Nicht erforderlich mit Begründung: Alle Bedienaktionen enden im selben `DispatchCoreAsync`/`Reconcile`-Pfad, der über `DispatchAsync`-E2E-Tests abgedeckt ist; die UI-Aktionen selbst bleiben unverändert. |
| FlaUI-/UI-E2E-Tests | — | Nicht erforderlich mit Begründung: Kein neues UI-Element (kein Dialog/Overlay/Ribbon); einzige UI-Sichtbarkeit ist die bestehende `Reason`-Spalte der Ereignis-Queue. Geometrische Assertions entfallen. |

## Fehlende oder unvollständige Planbestandteile

Keine.

## Hinweise

- **Inkonsistenz „Offene Punkte" vs. Scope-Ausschlüsse:** Die Tabelle „Offene Punkte" behauptet „Keine", bemerkt aber zugleich, die Scope-Ausschlüsse „warten auf Anwenderbestätigung" — während die Ausschluss-Tabelle bereits `bestätigt (2026-12-01)` trägt. Bei der Nachplanung klären, welcher Stand gilt (Formalismus, kein inhaltliches Loch: alle Ausschlüsse haben Begründung und Status).
- **`Reason`-Sequenzierung in der Mischlage beachten:** `ReportResponseErrorsAsync` setzt den Korrektur-`Reason`, aber der `Accepted`-Block (`ReconcileAttemptAsync` ~Zeile 631 bzw. `ReconcilePreparationAttemptAsync` ~Zeile 1019: `item.Reason = null`) läuft danach und würde den Hinweis bei gleichzeitig valider `accepted.json` + `FileErrors` wieder löschen. Bei der Umsetzung die Reihenfolge/Bedingung so wählen, dass der Korrekturhinweis nicht ungewollt verschwindet (oder bewusst als akzeptables Verhalten festlegen).
- **Private Testhelfer duplizieren/aufheben:** `SeedEventWithExchangeAsync`, `WriteAcceptedAsync`, `WriteCompleteAsync` sind `private` in `ScmEventDispatchTests_Reconcile.cs` — für die neue Datei `ScmEventDispatchTests_ResponseErrors` müssen sie dupliziert oder in einen gemeinsamen Helfer gehoben werden. Im Umsetzungsschritt 9 explizit berücksichtigen.
- **Namensverhältnis klären:** Der neue Test `Read_ModifiedRequest_RemainsChannelDiagnostic` überschneidet sich fachlich mit dem bestehenden `Read_RejectsModifiedRequest` (derselbe Fall, engerer Scope). Bei der Umsetzung entscheiden, ob umbenennen/erweitern statt Doppeltest.
- Verifiziert: Die übrigen vermeintlich betroffenen Tests bleiben unberührt — `Reconcile_FailedCompletenessCheck_StillRegistersReference` scheitert an der Orchestrator-Mengenprüfung (nicht am Datei-Read, `complete.json` parst korrekt), `Dispatch_Aufbereitung_KommentarFehlt_Ungeklärt` an der Aufbereitungs-Vollständigkeitsregel (ebenfalls kein `Diagnostic`-Pfad), und die `Prompt_*`-Tests assertieren per `Contain` auf unveränderte Teilstrings — die Liste „Betroffene bestehende Tests" ist vollständig.
