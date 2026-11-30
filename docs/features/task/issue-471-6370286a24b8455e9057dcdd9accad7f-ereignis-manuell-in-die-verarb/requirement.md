# Übersetzte Anforderung — Issue #471: SCM-Ereignis manuell in die Verarbeitung erzwingen

## Fachliche Zusammenfassung

Die SCM-Ereignis-Warteschlange erhält eine neue, explizite Anwenderaktion „Erzwingen" (Arbeitstitel: „Jetzt verarbeiten"), die ein einzelnes, nicht finales `ScmIncomingEvent` sofort in die Zustellung gibt. Dabei werden ausschließlich die Zulassungs- und Verzögerungsentscheidungen des Dispatchers (`ScmEventOrchestrator.DispatchCoreAsync`) umgangen — Ausführungsbegrenzung, Aufgabenblockade, Vorgänger-Reihenfolge und Zeitfristen — nicht jedoch die Zustell-Validierungen, die technischen Vorbedingungen der Zustellung und die Konsistenz-Schutzmechanismen (Aufgabenlease über `ScmTaskCoordinator.Shared`/`ScmEventStore.ClaimTaskAsync`, Abbruchprüfung über `IsCancelledAsync`). Die Wirkung ist einmalig und auf das eine Ereignis begrenzt; sie ersetzt die bestehenden Aktionen („Erneut prüfen"/`RetryAsync`, „Erneut senden"/`ResendAsync`, „Öffnen"/`OpenFromQueueAsync`) nicht, sondern ergänzt sie.

## Fachlicher Scope

- **Verarbeitungseinheit:** Ein einzelnes persistiertes `ScmIncomingEvent` (Eingangsereignis der SCM-Ereignis-Inbox) in einem nicht finalen Status — primär `Wartend` mit beliebigem `Reason` sowie `Aufgenommen`; die Ausdehnung auf `Verzögert`, `ZustellungUngewiss`, `VerarbeitungUngeklärt` und `Wartend` mit `NextAttemptUtc = long.MaxValue` ist Teil der offenen Punkte.
- **Auslösende Ereignisse:** Explizite Nutzeraktion (Schaltfläche „Erzwingen"/„Jetzt verarbeiten") am selektierten Ereignis in der Ereignis-Warteschlange (`ScmEventQueueView`/`ScmEventQueueViewModel`); optional auch in einer Ereignisliste auf Aufgabenebene (eine solche Liste existiert im `TaskDetailViewModel` derzeit nicht — siehe offene Punkte).
- **Erwartete Wirkung:** Das Ereignis durchläuft den regulären Zustellpfad und wird — sofern technisch zustellbar — als Prompt in die CLI-Sitzung der Aufgabe geschrieben (Status `Zugestellt` → `InBearbeitung` → `Verarbeitet` über den bestehenden Exchange-Abgleich). Der erzwungene Versuch ist im Aufgabenprotokoll als anwendererzwungen erkennbar, inklusive des überstimmten `Reason`. Bei fehlender CLI-Zuordnung bietet der Ablauf die bekannte CLI-Auswahl (Dialog wie bei `OpenFromQueueAsync` über `PluginSelectionService`/`ShowPluginSelectionDialogAsync`). Scheitert die Zustellung an einer physikalischen Grenze oder Schutzprüfung, landet das Ereignis in einem ehrlichen, verständlich begründeten Status (`Wartend` mit `Reason` bzw. `ZustellungUngewiss`) statt halb zugestellt.
- **Umgang mit fehlenden Objekten:**
  - **Keine ausführbare CLI zugeordnet/verfügbar:** Der Anwender wählt beim Erzwingen eine CLI aus — Wiederverwendung des bestehenden Auswahldialogs (`PluginSelectionService.GetAvailableAiPluginPrefixesAsync`, `ShowPluginSelectionDialogAsync`, Projekt-Standard-Speicherung wie in `OpenAsync`).
  - **Keine lebende CLI-Sitzung (`adapter is null`):** Regulärer CLI-Start im Dispatchpfad (`development.StartProcessAndCliAsync`/`RestartCliAsync`) — jedoch ohne Startplatz-Reservierung gegen das Limit (dieser Gate wird überstimmt, s. u.).
  - **Laufende Sitzung mit abweichendem Plugin am selben WorkItem:** Keine stille Übernahme — bestehender Wartegrund „Inzwischen läuft eine andere CLI" bleibt eine Klärungsbedingung.
  - **Zugehörige `WorkItem` gelöscht oder ohne `GitRepositoryId`:** Unzustellbar — `UndeliverableReason`/`MarkUndeliverableAsync` greift auch beim Erzwingen.
- **Scope-Ausschlüsse (bewusst NICHT überstimmbar):**
  - Die Zustell-Validierungen: `ScmEventValidationService.GetRejection`-Gegenprüfung inkl. `AlreadyReactedRejection`, Owner-/Zuweisender-Prüfung sowie `CanWrite` (Schreibberechtigung am Ereignisursprung), remote geschlossenes Issue/PR.
  - `UndeliverableReason` (Aufgabe entfernt/ohne Repository).
  - Faktische Bereitschaftsblocken der CLI: unbeantworteter Trust-Prompt (`ScmPromptReadyStatus.TrustPrompt`), fehlgeschlagene Antwortkanal-Zugriffsprobe (`CheckExchangeAccessAsync`), Sitzung ohne geprüften Startvertrag, `adapter.IsBusy` — ihr Umgang beim Erzwingen ist in den offenen Punkten zu klären.
  - Die Konsistenzsicherung: Aufgabenlease, Abbruch-Prüfpunkte (`IsCancelledAsync`), Outbox-Kollisionsschutz.
  - Finale Stati: `Verarbeitet` und `Abgebrochen` bieten die Aktion nicht an.
  - Keine Änderung an Einstellungen, Limits oder anderen Ereignissen; keine automatische Wiederholung.

## Betroffene Klassen und Komponenten

- `ScmEventOrchestrator` (`src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs`): neue öffentliche Force-Aktion (z. B. `ForceDispatchAsync`) bzw. Force-Parameterisierung von `DispatchCoreAsync`/`MutateAndDispatchAsync`; betroffene Gates sind die `NextAttemptUtc`-Fälligkeitsprüfung (Zeile ~199), die Vorgängerprüfung über `ScmIncomingEventStatus.NonBlocking` (Zeile ~200), `BlockReason`/`UndeliverableReason`-Aufrufe (Zeilen ~208, ~294), `CheckAndReserveStartSlotAsync` (Zeile ~268), `TryGetPendingStabilityDeadlineUtc` (Zeile ~318) sowie ggf. `DispatchPreparationAsync` für `Purpose = IssueAufbereitung`.
- `ScmIncomingEvent` (`src/Softwareschmiede/Domain/Entities/ScmIncomingEvent.cs`): ggf. neue persistierte Einmal-Freischaltung (Flag/Zeitstempel) inkl. EF-Migration und `SoftwareschmiedeDbContext`-Snapshot — abhängig von der gewählten Umsetzungsform.
- `ScmIncomingEventStatus`: vermutlich kein neuer Status nötig; Dokumentationsabgleich der Freigabelisten (`NonBlocking`, `StartSlotFreeing`, `NeedsManualClarification`) bei geänderter Semantik.
- `ScmEventExecutionLimitService` (`CheckAndReserveStartSlotAsync`, `GlobalLimitKey = "scm.execution.maxparallel"`, `PluginLimitKeyPrefix = "plugins.maxparallel."`): Umgehungspfad für erzwungene Starts bzw. Reservierungsfreier Modus.
- `ScmEventQueueViewModel` + `ScmEventQueueItem` (`src/Softwareschmiede.App/ViewModels/ScmEventQueueViewModel.cs`): neues `ForceCommand`, neues Flag `CanForce` auf dem Anzeigesnapshot, Bestätigungsdialog über `_dialogs.ConfirmDialog`, der den konkret überstimmten `Reason` benennt.
- `ScmEventQueueView.xaml` (`src/Softwareschmiede.App/Views/ScmEventQueueView.xaml`): neue Schaltfläche mit `AutomationProperties.AutomationId` analog den Bestandsbuttons.
- Protokollierung: `log.AddEntryAsync` (`LogEntryType.SystemMessage`) für den Eintrag „durch Anwender erzwungen" inkl. überstimmtem Wartegrund; ggf. Kennzeichnung am Ereignis (`Reason`-Text oder eigenes Feld).
- Ggf. `ResendAsync`/`MutateAndDispatchAsync`: bei Statusabdeckung der Klärungsstati ist die Überschneidung mit „Erneut senden" zu entscheiden (Umgehung der Zulassungsregeln auch dort statt zweiter Aktion).
- Tests: Unit-Tests im `Softwareschmiede.Tests`-Projekt für den Force-Pfad (umgangene vs. bestehen bleibende Gates, Einmaligkeit der Freischaltung, Fehlschlag-Konsistenz); UI-/E2E-Abdeckung der neuen Schaltfläche nach den FlaUI-Konsolidierungsregeln.

## Implementierungsansatz

- Erweiterung des bestehenden Dispatch-Pfads statt eines Parallel-Pfads: Das Erzwingen soll dieselben Konsistenz-Mechanismen nutzen — `ScmTaskCoordinator.Shared.RunAsync` als Aufgabenserialisierung, `store.ClaimTaskAsync`/`ReleaseTaskAsync` als Lease, `RenewLeaseAsync`, `IsCancelledAsync`-Prüfpunkte und `notifier.Notify()`/`startCheckTrigger.RequestStartCheck()` im Finally.
- Zwei denkbare Umsetzungsformen (Entscheidung offen): (a) `force`-Parameter, der von der UI-Aktion über `DispatchAsync`/`DispatchCoreAsync` bis zu den Gates durchgereicht wird; (b) persistierte Einmal-Freischaltung am `ScmIncomingEvent`, die der reguläre Dispatch-Pfad atomar konsumiert. Die Anforderung empfiehlt Variante (b): Sie entkoppelt UI und Dispatch und verhindert, dass ein nebenläufiger Poll (`DispatchDueEventsAsync`) die Freischaltung „verbraucht" oder ein anderer Versuch sie nutzt; bei Fehlschlag darf sie weder verloren gehen noch auf ein anderes Ereignis übergehen (Annahme, zu bestätigen).
- Zu überstimmende Gates im generischen Pfad (`DispatchCoreAsync`): `NextAttemptUtc`-Fälligkeit inkl. `long.MaxValue`-Hard-Stop, Vorgänger-`Sequence`-Regel, `BlockReason` (Aufgabe pausiert — Beendet/Archiviert separat zu entscheiden), `CheckAndReserveStartSlotAsync` (globale/Plugin-Limits inkl. Startplatz-Reservierung aus #410), `TryGetPendingStabilityDeadlineUtc` (10-s-Stabilisierungsfrist, `DeliveryStabilityPeriod`).
- Der Aufbereitungspfad (`DispatchPreparationAsync`) kennt keine Vorgängerprüfung, wohl aber Limits, `BlockReason`, Aufbereitungs-Schalter, Backoff und Stabilisierungsfrist — die Statusabdeckung dort ist eine offene Entscheidung.
- UI: `CanForce` auf `ScmEventQueueItem` analog `CanResend`/`CanCancel` (`!IsFinal`, vermutlich ohne `IsBlocked`-Einschränkung, da Blockieren ja gerade überstimmt werden kann — Details gemäß den offenen Punkten); Bestätigungsdialog benennt den aktuellen `Reason` als überstimmten Wartegrund.
- Abhängigkeiten: `ScmEventStore`, `ScmEventExchangeService`/`ScmEventExchangeProtocol` (unverändert), `PluginSelectionService` (CLI-Auswahl), `IDialogService` (Bestätigung/Dialog), `AppSettingService` (Trigger-Keyword-Revalidation bleibt wirksam), `IScmPromptSessionAdapter`-Bereitschaftsprüfungen.

## Konfiguration

Keine neue Konfiguration erforderlich: Die Aktion ist eine explizite, pro Ereignis einmalige Anwenderentscheidung und verändert keine Einstellungen oder Limits. Ob das Erzwingen bei deaktivierter globaler SCM-Ereignisüberwachung (`scm.monitoring.enabled`) funktionieren soll, ist eine offene Entscheidung — bestehende manuelle Queue-Aktionen bleiben laut Business Rules bereits bei deaktivierter Überwachung funktionsfähig, was für „ja" spricht (Annahme).

## Offene Fragen

1. **Statusabdeckung:** Gilt das Erzwingen auch für `Verzögert`, `ZustellungUngewiss`, `VerarbeitungUngeklärt` und `Wartend` mit `NextAttemptUtc = long.MaxValue`? Bei vorhandenem `DeliveryAttemptId` überschneidet sich „Erzwingen" mit `ResendAsync` — eigene Aktion oder Umgehung der Zulassungsregeln auch im Resend-Pfad?
2. **`Verzögert`-Ereignisse:** Darf „Erzwingen" die agentenangeforderte Verzögerungsdirektive (gekoppelt an `WorkItem.PausedUntilUtc`) überstimmen, und was geschieht mit der daraus abgeleiteten Aufgabenpause (aufheben, zurückstufen wie bei `CancelAsync`, unverändert lassen)?
3. **Pausierte Aufgabe:** Soll das Erzwingen die bewusste Anwenderpause nur für dieses eine Ereignis überstimmen, die Pause aufheben oder eine gesonderte Warnung/Bestätigung verlangen?
4. **Beendete/archivierte Aufgabe:** Ist `BlockReason` „Aufgabe beendet/archiviert; Start gesperrt." überstimmbar oder logische Grenze — dann gehört der Fall zu den bewusst nicht erzwungenen Fällen (die Implementation markiert diesen Fall ohnehin über `UndeliverableReason` terminal als `VerarbeitungUngeklärt`).
5. **Beschäftigte CLI / fehlende Eingabebereitschaft:** Führt „Erzwingen" bei Trust-Prompt/`IsBusy`/fehlgeschlagener Access-Probe zu einer erneuten Klärungsaufforderung (z. B. `ConfirmReadyAsync`-Fluss), bleibt es ehrlicher Wartegrund oder endet es mit verständlicher Fehlermeldung?
6. **Aufbereitungs-Schalter:** Zählen `scm.issueaufbereitung.enabled` und `GitRepository.IssuePreparationEnabled` zu den überstimmbaren Regeln oder zu den Schutzprüfungen (Empfehlung der Anforderung: nur Zustell-/Zulassungsblockaden umgehen, nicht die Validierung)?
7. **Überwachung deaktiviert:** Funktioniert das Erzwingen auch bei `scm.monitoring.enabled = false` (als manuelle Einzelaktion)?
8. **Umsetzungsform:** Direkter Force-Parameter am Dispatcher oder persistierte Einmal-Freischaltung am Ereignis, die der Dispatch-Pfad atomar konsumiert (Empfehlung: letzteres)?
9. **Protokollierung/Sichtbarkeit:** Wie wird die Aktion protokolliert und am Ereignis kenntlich gemacht (Protokolleintrag „durch Anwender erzwungen" inkl. überstimmtem `Reason`)?
10. **Aufbereitungsaufträge:** Gilt das Erzwingen auch für `Purpose = IssueAufbereitung` (`DispatchPreparationAsync`) oder nur für den generischen Zustellpfad?
11. **UI-Standort:** Schaltfläche nur in der Ereignis-Warteschlange (`ScmEventQueueView`) oder auch in einer Ereignisliste auf Aufgabenebene — eine solche Liste existiert aktuell nicht und wäre ggf. neu zu schaffen oder bewusst auszuschließen?
12. **Abgrenzung zu Bestandsaktionen:** Wie wird „Erzwingen" gegenüber „Öffnen", „Erneut prüfen", „Status prüfen", „Eingabebereitschaft bestätigen" und „Erneut senden" in Wording und Tooltip eindeutig abgegrenzt, damit die Aktionsvielfalt nicht verwirrt?

## Zu beachtende Risiken (aus der Anforderung)

- Erzwungene Parallelität kann lokale Ressourcen (CLIs, Terminals) und Provider-Rate-Limits überlasten — bewusste Anwenderentscheidung, aber protokollieren.
- Umgehen der Reihenfolge-Regel kann zu konkurrierenden Zustellungen am selben WorkItem/Antwortkanal führen (zwei Ereignisse teilen sich `ExchangePath`/CLI-Run).
- Fehlschlag-Sicherheit: Schlägt die erzwungene Zustellung fehl, muss ein klarer Status entstehen (`Wartend` mit Begründung bzw. `ZustellungUngewiss`); eine evtl. persistierte Einmal-Freischaltung darf dabei weder verloren gehen noch auf ein anderes Ereignis übergehen.
