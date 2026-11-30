# Umsetzungsplan: SCM-Ereignis manuell in die Verarbeitung erzwingen (Issue #471)

## Übersicht

Die SCM-Ereignis-Warteschlange erhält eine neue Einmal-Aktion „Jetzt verarbeiten…", die ein nicht finales `ScmIncomingEvent` ohne begonnenen Zustellversuch sofort in die Zustellung gibt. Umgesetzt wird eine persistierte Einmal-Freischaltung (`ForceRequestedUtc`) am Ereignisdatensatz, die der reguläre Dispatch-Pfad (`ScmEventOrchestrator.DispatchCoreAsync`/`DispatchPreparationAsync`) atomar konsumiert und dabei ausschließlich die Zulassungs- und Verzögerungs-Gates überstimmt — nicht die Zustell-Validierungen, Bereitschafts- und Schutzprüfungen oder Konsistenzmechanismen. Betroffen sind `ScmIncomingEvent` (neue Spalte + EF-Migration), `ScmEventOrchestrator`, `ScmEventQueueViewModel`/`ScmEventQueueItem` sowie `ScmEventQueueView.xaml`.

## Scope-Klärung

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Ein einzelnes persistiertes `ScmIncomingEvent` in nicht finalem Status **ohne** begonnenen Versuch (`DeliveryAttemptId is null`): `Aufgenommen`, `Verzögert`, `Wartend` (inkl. `NextAttemptUtc = long.MaxValue`-Hard-Stop) sowie `ZustellungUngewiss`/`VerarbeitungUngeklärt` ohne Versuch. Ereignisse mit `DeliveryAttemptId` (`ZustellungVorbereitet`, `Zugestellt`, `InBearbeitung`, Klärungsstati mit Versuch) sind ausgeschlossen — dort gelten `CheckStatusCommand`/`ResendAsync`. Gilt auch für `Purpose = IssueAufbereitung`. |
| Auslösende Ereignisse | Explizite Nutzeraktion „Jetzt verarbeiten…" (`ForceCommand`) am selektierten Ereignis in `ScmEventQueueView`/`ScmEventQueueViewModel`, nach `ConfirmDialog`, der den überstimmten Wartegrund benennt. Kein automatisierter Auslöser. |
| Erwartete Wirkung | Das Ereignis durchläuft genau einen Dispatch-Durchlauf unter den bestehenden Konsistenzmechanismen (`ScmTaskCoordinator.Shared`, `ClaimTaskAsync`/`RenewTaskAsync`/`ReleaseTaskAsync`, `IsCancelledAsync`-Prüfpunkte), bei dem die markierten Zulassungs-Gates einmalig überstimmt sind. Ergebnis: Zustellung (`ZustellungVorbereitet` → `Zugestellt` → weiter über Exchange-Abgleich) oder ein ehrlicher Wartegrund an einer nicht überstimmbaren Prüfung. Aufgabenprotokoll-Eintrag `LogEntryType.SystemMessage` „durch Anwender erzwungen" inkl. überstimmtem `Reason`. |
| Umgang mit fehlenden Objekten | **Keine ausführbare CLI zugeordnet:** Wiederverwendung des bestehenden Auswahldialogs (`PluginSelectionService.GetAvailableAiPluginPrefixesAsync` + `IDialogService.ShowPluginSelectionDialogAsync` + `SaveProjectDefaultPluginPrefixAsync`) — der `select`-Callback folgt exakt dem Muster von `OpenFromQueueAsync`. **Keine lebende CLI-Sitzung:** regulärer Startpfad (`StartProcessAndCliAsync`/`RestartCliAsync`), jedoch ohne `CheckAndReserveStartSlotAsync`-Reservierung. **Lebende Sitzung mit abweichendem Plugin:** Klärungsbedingung bleibt („Inzwischen läuft eine andere CLI"), keine stille Übernahme. **`WorkItem` gelöscht/ohne `GitRepositoryId` bzw. beendet/archiviert:** `UndeliverableReason`/`MarkUndeliverableAsync` greift unverändert — UI bietet `CanForce` in diesen Fällen gar nicht erst an. |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | Kein Erzwingen bei begonnenem Versuch (`DeliveryAttemptId != null`): `Zugestellt`, `InBearbeitung`, `ZustellungVorbereitet` sowie `ZustellungUngewiss`/`VerarbeitungUngeklärt` mit Versuch bleiben „Status erneut prüfen" bzw. `ResendAsync` vorbehalten. Der Resend-Pfad erhält keine Gate-Umgehung. | Bei einem bereits zugestellten Prompt wäre eine erneute Zustellung eine potentielle Doppelbearbeitung — hier sind Zulassungs- und Reihenfolgeprüfungen gerade der Schutz, nicht das Hindernis. `ResendAsync` existiert für genau diesen Fall (offene Frage 1/Abgrenzung). | bestätigt (2026-11-30) |
| 2 | Kein Force-Einstieg außerhalb der Ereignis-Warteschlange; es wird keine aufgabenbezogene Ereignisliste im `TaskDetailViewModel` geschaffen. | Eine solche Liste existiert heute nicht; ihr Neuaufbau wäre ein eigenes Feature. Die Queue zeigt alle nicht finalen Ereignisse aufgabenübergreifend und ist der dokumentierte Einstiegspunkt (offene Frage 11). | bestätigt (2026-11-30) |
| 3 | Eine anwendergesetzte Aufgabenpause wird nicht aufgehoben — sie wird nur für dieses eine Ereignis überstimmt; nachfolgende Ereignisse bleiben gesperrt. Lediglich die von der Verzögerungsdirektive des erzwungenen `Verzögert`-Ereignisses selbst abgeleitete Pause wird wie bei `CancelAsync` zurückgestuft. | Der Anwender bestätigt die Überstimmung ausdrücklich pro Ereignis; ein implizites Pausen-Ende für alle anderen Ereignisse wäre eine unerwartete Seitwirkung (offene Fragen 2/3). | bestätigt (2026-11-30) |
| 4 | CLI-Bereitschaftsblocken (`TrustPrompt`, `IsBusy`, fehlgeschlagene `CheckExchangeAccessAsync`-Kanalprobe, Sitzung ohne geprüften Startvertrag) werden nicht überstimmt — das Erzwingen endet dort mit dem regulären, ehrlichen Wartegrund. | Physikalische/Schutzprüfungen der Zustellung; Überstimmen würde unzustellbare Schreibversuche erzeugen statt ehrlicher Stati (offene Frage 5, aus der Anforderung als Scope-Ausschluss vorgegeben). | bestätigt (2026-11-30) |
| 5 | Die Aufbereitungs-Schalter `scm.issueaufbereitung.enabled` und `GitRepository.IssuePreparationEnabled` bleiben beim Erzwingen wirksam. | Funktionsschalter sind Schutzprüfungen, keine Zulassungs-/Zustellblockaden (offene Frage 6, Anforderungsempfehlung). | bestätigt (2026-11-30) |

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Umsetzungsform der Freischaltung | **Persistierte Einmal-Freischaltung** `ForceRequestedUtc` (`long?`, Unix-ms) auf `ScmIncomingEvent` statt eines `force`-Parameters an `DispatchAsync`/`DispatchCoreAsync`. Der Dispatch-Pfad konsumiert das Flag beim Laden des getrackten Datensatzes (setzt es auf `null`); die Persistenz erfolgt mit dem nächsten `SaveChangesAsync` desselben Kontexts — spätestens durch das `SaveChangesAsync` innerhalb des `LogService.AddEntryAsync`-Aufrufs, der denselben scoped `SoftwareschmiedeDbContext` nutzt. | Empfehlung der Anforderung (offene Frage 8): Das Flag ist an genau dieses Ereignis gebunden — es kann weder auf ein anderes Ereignis übergehen noch von einem fremden Versuch parametrisch „besetzt" werden. Übersteht der Setz-Konsum-Abstand einen Absturz, bleibt die Freischaltung erhalten und wird vom nächsten Dispatch (Poll oder manuell) honoriert statt verloren zu gehen. UI und Dispatch bleiben entkoppelt; `DispatchDueEventsAsync` braucht keine Abfrageänderung, da die Mutation `NextAttemptUtc` auf `null` setzt und das Ereignis damit ohnehin fällig ist. |
| Einstiegspunkt des Erzwingens | Neue öffentliche Methode `ForceFromQueueAsync(eventId, select, ct)` auf `ScmEventOrchestrator`, strukturell gespiegelt nach `OpenFromQueueAsync` (Aufgabensperre → Lease → Vorprüfungen → `select`-Callback → Mutation → `DispatchCoreAsync` mit `existingOwner`). `MutateAndDispatchAsync` wird nicht erweitert. | `MutateAndDispatchAsync` kennt keinen CLI-Auswahl-Callback und kein explizites Plugin-Prefix — beides wird für „keine CLI zugeordnet" benötigt. `OpenFromQueueAsync` ist das dokumentierte Vorbild für Queue-Aktionen mit Auswahldialog unter derselben Lease wie die Zustellung. |
| `forced`-Weitergabe intern | `DispatchCoreAsync` liest das Flag selbst vom geladenen Datensatz (`var forced = item.ForceRequestedUtc is not null`), konsumiert es direkt nach dem `Abgebrochen`-Check und vor dem `Purpose`-Routing und gibt `forced` als Parameter an `DispatchPreparationAsync` weiter. Keine Signaturänderung an `DispatchAsync`/`DispatchCoreAsync`. | Der Konsum gehört zum getrackten Datensatz und wird mit dessen nächstem Persistieren atomar wirksam; frühe Returns (z. B. `Abgebrochen`) lassen das Flag unangetastet. Ein Parameter ab `DispatchAsync` würde Poll- und Exchange-Aufrufer unnötig berühren. |
| Überstimmbare Gates | In `DispatchCoreAsync`: Vorgänger-`Sequence`-Prüfung (Z. 200–204), `BlockReason` an beiden Stellen (Z. 208–209, 294–295 — faktisch nur „pausiert", da beendet/archiviert bereits `UndeliverableReason` abdeckt), `CheckAndReserveStartSlotAsync` (Z. 268 — erzwungener Start läuft ohne Reservierung), `TryGetPendingStabilityDeadlineUtc` (Z. 318–324). In `DispatchPreparationAsync` spiegelbildlich: `NextAttemptUtc` (Z. 691), `BlockReason` (Z. 696/783), Startplatz (Z. 758), Stabilisierung (Z. 802). Das `NextAttemptUtc`-Fälligkeitsgate (Z. 199) entfällt durch die `NextAttemptUtc = null`-Mutation, erhält zusätzlich eine `forced`-Absicherung. | Exakt die von der Anforderung als „Zulassungs- und Verzögerungsentscheidungen" benannte Liste; alle übrigen Prüfungen bleiben unverändert im Pfad. |
| Pausen-Rückstufung bei `Verzögert` | Die in `CancelAsync` enthaltene Rückstufung der Direktiven-Pause (`PausedUntilUtc` auf das nächste verbleibende Direktiven-Ziel bzw. `null`) wird in eine private Hilfsmethode extrahiert und von `CancelAsync` und `ForceFromQueueAsync` gemeinsam genutzt. | Die Direktive ist mit dem Erzwingen fachlich konsumiert; identische Semantik wie beim Abbruch vermeidet doppelte, auseinanderlaufende Logik. Anwendergesetzte Pausen bleiben unberührt (siehe Scope-Ausschluss 3). |
| Protokollierung | Ein `LogEntryType.SystemMessage`-Eintrag über `log.AddEntryAsync` zum Konsumzeitpunkt: „Zustellung einmalig vom Anwender erzwungen" + überstimmter `item.Reason` (bzw. „kein Wartegrund"). Kein eigenes Kennzeichnungsfeld am Ereignis, kein Umbau von `Reason`. | `Reason` wird an mehreren Stellen für Dedup-Vergleiche (`!string.Equals(item.Reason, reason, ...)`) genutzt und muss den ehrlichen Wartegrund tragen; die Audit-Spur liegt im Aufgabenprotokoll — dem etablierten Ort für Wartegrund-/Systemmeldungen (offene Frage 9). |
| Status-Rücksetzung in der Force-Mutation | `Verzögert`, `ZustellungUngewiss` (ohne Versuch) und `VerarbeitungUngeklärt` (ohne Versuch) werden in der Mutation auf `Aufgenommen` zurückgesetzt, analog `RetryAsync`/`ResendAsync`; `NextAttemptUtc` wird auf `null` gesetzt. | Der Early-Return „terminal klärbare Stati ohne Versuch" (Z. 178–179) und das Fälligkeitsgate (Z. 199) würden den Durchlauf sonst vor dem Konsum abbrechen. `Wartend`/`Aufgenommen` bleiben unverändert. |
| UI-Freigabe `CanForce` | Neuer Ctor-Parameter `bool CanForce` auf `ScmEventQueueItem`, in `From` berechnet als `!IsFinal && DeliveryAttemptId is null && !(task is null || task.Status is Completed or Archived)`. Pausierte Aufgaben bleiben erzwingbar (Pause ist überstimmbar); entfernte/beendete/archivierte nicht (`UndeliverableReason` würde ohnehin greifen — kein wirkungsloser Button). | Folgt dem `HasOpenActions`-Muster (aus `From` übergebener, nicht aus dem Snapshot ableitbarer Zustand). Verhindert eine scheinbar aktive, aber garantiert unwirksame Aktion; für unzustellbare Fälle bleibt „Erneut prüfen" der dokumentierte Weg zur terminalen Markierung. |
| Wording | Schaltfläche „Jetzt verarbeiten…" mit Auslassungspunkten (signalisiert Bestätigungsdialog wie „Neu senden…"/„Abbrechen…"), `AutomationProperties.AutomationId="ScmEventForce"`, Tooltip grenzt gegen „Erneut prüfen" (Bedingungen bleiben wirksam) und „Neu senden" (Neuversand bei ungewisser Zustellung) ab. | Klare fachliche Abgrenzung der Aktionsvielfalt (offene Frage 12); konsistentes Dialog-Ellipsis-Muster der Queue. |

## Programmabläufe

### Erzwingen aus der Ereignis-Warteschlange

1. Anwender selektiert ein nicht finales Ereignis ohne begonnenen Versuch in der Ereignisliste (`ScmEventList`); `CanForce` steuert die Sichtbarkeit der Schaltfläche „Jetzt verarbeiten…".
2. `ForceCommand` → `ForceAsync`: `_dialogs.ConfirmDialog` zeigt den überstimmten Wartegrund (`SelectedEvent.Reason` — enthält für blockierte Aufgaben bereits den überschriebenen Grundtext aus `ScmEventQueueItem.From`) und die Tragweite (Reihenfolge, Zeitfristen, Pause, Limits gelten für diesen einen Versuch nicht; Validierung und Schutzprüfungen bleiben). Abbruch → Rückkehr ohne Wirkung.
3. `ScmEventOrchestrator.ForceFromQueueAsync(eventId, select, ct)`: `WorkItemId` laden, `ScmTaskCoordinator.Shared.RunAsync` (Aufgabenserialisierung), `ClaimTaskAsync` + `RenewLeaseAsync` wie in `OpenFromQueueAsync`.
4. `db.ChangeTracker.Clear()`, Ereignis laden; finaler Status → Return. Defensiv: `DeliveryAttemptId != null` → `DispatchCoreAsync` ohne Force-Semantik (UI-Freigabe schließt das aus; parallele Statusänderung wird abgefangen).
5. Aufgabe laden; fehlt → `MarkUndeliverableAsync`; `UndeliverableReason` → `MarkUndeliverableAsync`. `BlockReason` wird hier **nicht** vorgeprüft (Pausen sind überstimmbar; die Entscheidung liegt im konsumierenden Dispatch).
6. `select`-Callback (ViewModel): lebende `IScmPromptSessionAdapter` → Bestätigungsdialog „An laufende CLI übergeben" wie in `OpenAsync`, Rückgabe `session.PluginPrefix`; keine Sitzung → `GetAvailableAiPluginPrefixesAsync` + `ShowPluginSelectionDialogAsync` + ggf. `SaveProjectDefaultPluginPrefixAsync`. Rückgabe `null` → Abbruch ohne Zustandsänderung.
7. Mutation am getrackten Datensatz: `Status == Verzögert` → Direktiven-Pause über gemeinsame Hilfsmethode zurückstufen (liest `item.NextAttemptUtc` vor der Rücksetzung); `Status` in `Verzögert`/`ZustellungUngewiss`/`VerarbeitungUngeklärt` → `Aufgenommen`; `ForceRequestedUtc = now`; `NextAttemptUtc = null`; `SaveChangesAsync`.
8. `DispatchCoreAsync(eventId, taskId, explicitPluginPrefix, ct, owner)` — konsumiert die Freischaltung (siehe nächster Ablauf).
9. `finally`: Renewal-Abbruch, `ReleaseTaskAsync`, `notifier.Notify()` — danach `RefreshAsync` im ViewModel; `WithEventAsync`-analoge Ergebnisrückmeldung über `Message`.

Beteiligte Klassen/Komponenten: `ScmEventQueueViewModel`, `ScmEventQueueItem`, `IDialogService`, `PluginSelectionService`, `ScmEventOrchestrator`, `ScmEventStore`, `ScmTaskCoordinator`, `ScmEventChangeNotifier`.

### Konsum und Gate-Umgehung im Dispatch-Pfad

1. `DispatchCoreAsync` lädt den Datensatz; `Abgebrochen` → Return (Flag bleibt — final ohnehin ohne Wirkung).
2. `forced = item.ForceRequestedUtc is not null`; bei `forced`: `item.ForceRequestedUtc = null` und `log.AddEntryAsync(workItemId, LogEntryType.SystemMessage, „Zustellung einmalig vom Anwender erzwungen" + überstimmter `item.Reason`, ct)` — das `SaveChangesAsync` in `AddEntryAsync` persistiert Konsum und Eintrag in derselben scoped Kontextinstanz atomar.
3. `Purpose == IssueAufbereitung` → `DispatchPreparationAsync(item, explicitPluginPrefix, forced, ct)`.
4. Generischer Pfad: Plugin-/Hostaktionen, frühe Returns (final, terminal ohne Versuch, `DeliveryAttemptId`-Reconcile) unverändert.
5. `NextAttemptUtc`-Fälligkeit: durch Mutation ohnehin `null`; Guard zusätzlich `!forced`.
6. Vorgängerprüfung: `if (!forced && AnyAsync(...))` → sonst `WaitWithCommentAsync` wie bisher.
7. `UndeliverableReason`/`MarkUndeliverableAsync`: unverändert. `BlockReason`: `if (!forced && blocked is not null)`.
8. Zustell-Validierungen (`GetEventRepositoryAsync`/`RepositoryId`/`CanWrite`, `GetRejection` inkl. `AlreadyReactedRejection`, Owner-/Zuweisender-Prüfung): unverändert — Fehlschlag → ehrlicher `WaitAsync`/`WaitWithCommentAsync`-Grund, Freischaltung verbraucht.
9. Sitzungsprüfungen: „Inzwischen läuft eine andere CLI" und „Sitzung ohne geprüften Startvertrag" bleiben wirksam (Klärungsbedingung).
10. Kein lebender Adapter: Plugin-Auflösung wie bisher; bei `forced` wird `CheckAndReserveStartSlotAsync` **übersprungen** — der CLI-Start (`ResolveDevelopmentAutomationPluginStrictAsync` → `CheckHealthAsync` → `StartProcessAndCliAsync`/`RestartCliAsync`) läuft ohne Reservierung in einem Parameterweg, der das `using (admission.Reservation)` umgeht.
11. Bereitschaftsblocken `WaitForInputReadyAsync`/`IsBusy`/Erkennung, `CheckExchangeAccessAsync`: unverändert wirksam. `TryGetPendingStabilityDeadlineUtc`: `if (!forced && ...)`.
12. Zustellung (`PrepareAsync`, Lebendprüfung, `IsCancelledAsync`-Prüfpunkte, `WritePromptAsync`, `Zugestellt`/`ZustellungUngewiss`) und Fehlerbehandlung (`ScmProviderException`-Backoff, Hard-Stops): unverändert.
13. `finally`: Lease-Freigabe, `RequestStartCheck` bei End-/Klärungsstati, `Notify()` — unverändert.
14. `DispatchPreparationAsync`: spiegelbildige `forced`-Guards auf `NextAttemptUtc` (defensiv), `BlockReason` (Z. 696, 783), `CheckAndReserveStartSlotAsync` (Z. 758), `TryGetPendingStabilityDeadlineUtc` (Z. 802); Schalter `GetScmIssuePreparationEnabledAsync`/`IssuePreparationEnabled`, `CanWrite`, `ReadIssueAsync`-Lebendprüfungen und geschlossenes Issue bleiben wirksam.

Beteiligte Klassen/Komponenten: `ScmEventOrchestrator`, `ScmIncomingEvent`, `ScmEventExecutionLimitService`, `ScmEventValidationService`, `IScmPromptSessionAdapter`, `ScmEventExchangeProtocol`, `LogService`, `ScmStartCheckTrigger`, `ScmEventChangeNotifier`.

## Neue Klassen

Keine — alle Erweiterungen folgen vorhandenen Strukturen (Entity-Eigenschaft, Orchestrator-Methode, ViewModel-Command, XAML-Button). Eine private Hilfsmethode für die Direktiven-Pausen-Rückstufung wird in `ScmEventOrchestrator` aus `CancelAsync` extrahiert (keine neue Klasse).

## Änderungen an bestehenden Klassen

### `ScmIncomingEvent` (Datenmodellklasse)

- **Neue Eigenschaften:** `ForceRequestedUtc` (`long?`) — persistierte Einmal-Freischaltung: gesetzt durch `ForceFromQueueAsync`, vom Dispatch-Pfad einmalig konsumiert (genullt). `null` = keine ausstehende Erzwingung.

### `ScmEventOrchestrator` (Service Layer)

- **Neue Methoden:**
  - `ForceFromQueueAsync(eventId, select, ct)` — öffentlicher Einstieg des Erzwingens; spiegelt `OpenFromQueueAsync` (Sperre, Lease, Vorprüfung ohne `BlockReason`, `select`-Callback, Mutation: `ForceRequestedUtc` setzen, `NextAttemptUtc = null`, Status-Rücksetzung `Verzögert`/Klärungsstati ohne Versuch → `Aufgenommen`, Direktiven-Pausen-Rückstufung, `DispatchCoreAsync` mit `existingOwner`).
  - Private Pausen-Rückstufungs-Hilfsmethode (aus `CancelAsync` extrahiert) — stuft `WorkItem.PausedUntilUtc` auf das nächste verbleibende Direktiven-Ziel zurück bzw. hebt sie auf; Aufruf aus `CancelAsync` und `ForceFromQueueAsync`.
- **Geänderte Methoden:**
  - `DispatchCoreAsync` — liest/konsumiert `ForceRequestedUtc` (genullt + Protokolleintrag), `forced`-Guards an: `NextAttemptUtc`-Fälligkeit (defensiv), Vorgängerprüfung, `BlockReason` (beide Stellen), `CheckAndReserveStartSlotAsync` (Start ohne Reservierung), `TryGetPendingStabilityDeadlineUtc`. Übergibt `forced` an `DispatchPreparationAsync`.
  - `DispatchPreparationAsync` — neuer Parameter `forced`; Guards auf `NextAttemptUtc`, `BlockReason` (beide Stellen), Startplatz-Reservierung, Stabilisierungsfrist. Schalter und Lebendprüfungen unverändert.
  - `CancelAsync` — nutzt die extrahierte Pausen-Rückstufungs-Hilfsmethode (Verhalten unverändert).

### `ScmEventQueueItem` (Anzeigesnapshot, in `ScmEventQueueViewModel.cs`)

- **Neue Ctor-Parameter:** `CanForce` (`bool`) — in `From` berechnet: `!IsFinal && DeliveryAttemptId is null && !(task is null || task.Status is Completed or Archived)`.
- **Geänderte Methoden:** `From` — berechnet den neuen Parameter; bestehende Grund-Überschreibungen (`IsBlocked`, Reason-Texte) unverändert.

### `ScmEventQueueViewModel` (ViewModel)

- **Neue Eigenschaften:** `ForceCommand` (`AsyncRelayCommand`) — `allowed`: `SelectedEvent is { CanForce: true }`.
- **Neue Methoden:** `ForceAsync(ct)` — `ConfirmDialog` mit dem überstimmten `Reason`; Aufruf `ForceFromQueueAsync` mit `select`-Callback.
- **Geänderte Methoden:** `OpenAsync` — der inline definierte `select`-Callback wird in eine private Methode extrahiert und mit `ForceAsync` geteilt (lebende Sitzung → Bestätigungsdialog; sonst Plugin-Auswahldialog + Projekt-Standard).

### `ScmEventQueueView` (XAML)

- **Neue Elemente:** Button „Jetzt verarbeiten…" in der Aktions-`WrapPanel` (nach „Erneut prüfen"), `Command="{Binding ForceCommand}"`, `Visibility="{Binding SelectedEvent.CanForce, Converter={StaticResource BoolToVisibilityConverter}}"`, `AutomationProperties.AutomationId="ScmEventForce"`, Tooltip mit Abgrenzungstext.

## Datenbankmigrationen

| Migrationsname | Betroffene Tabellen/Spalten | Beschreibung der Änderung |
|----------------|----------------------------|---------------------------|
| `AddScmEventForceRequested` | `ScmIncomingEvents.ForceRequestedUtc` (`INTEGER`, nullable) | Neue Spalte für die persistierte Einmal-Freischaltung; `SoftwareschmiedeDbContextModelSnapshot` wird aktualisiert. Migration via `dotnet ef migrations add` über die vorhandene `SoftwareschmiedeDbContextDesignTimeFactory`. |

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| `ScmIncomingEvent` (Force-Einstieg) | Status final (`Verarbeitet`/`Abgebrochen`) oder `DeliveryAttemptId != null` → kein Erzwingen | UI: `CanForce` verhindert die Aktion; `ForceFromQueueAsync` returnt bzw. läuft ohne Force-Semantik regulär weiter |
| `WorkItem` (Force-Einstieg) | Aufgabe entfernt/beendet/archiviert oder ohne `GitRepositoryId` → strukturell unzustellbar | `CanForce` = `false` in der UI; orchestratorseitig greift `UndeliverableReason` → `MarkUndeliverableAsync` (`VerarbeitungUngeklärt` mit Begründung) |
| `select`-Callback | Abbruch der CLI-Auswahl (Rückgabe `null`) | Keine Zustandsänderung; Ereignis bleibt in seinem Wartegrund |
| `ForceRequestedUtc` | Einmal-Semantik: nur der erste Datensatz-Ladevorgang mit gesetztem Flag konsumiert es | Verbrauchtes Flag: Folge-Dispatches laufen mit regulären Gates; kein zweites Überstimmen ohne neue Anwenderaktion |

## Konfigurationsänderungen

Keine.

## Seiteneffekte und Risiken

- **Reihenfolgeumkehr:** Die umgangene Vorgängerprüfung kann ein späteres Ereignis vor einem blockierten früheren zustellen; beide teilen sich `ExchangePath`/CLI-Lauf. Die Serialisierung über `ScmTaskCoordinator.Shared` und die Aufgabenlease bleibt wirksam (keine echte Parallelität am selben WorkItem), die fachliche Reihenfolge ist jedoch bewusst anwendererzwungen — der Dialog benennt den Wartegrund, das Protokoll den Eingriff.
- **Erzwungene Parallelität:** Umgehung von `CheckAndReserveStartSlotAsync` kann über das konfigurierte Limit hinaus CLIs starten (Ressourcen/Rate-Limits) — bewusste Anwenderentscheidung, im Protokoll nachweisbar.
- **`CancelAsync`-Refactoring:** Extraktion der Pausen-Rückstufung ist verhaltensneutral; bestehende `ScmEventCancelTests`/`ScmEventDispatchTests_Cancel`/`_Delay` müssen unverändert grün bleiben und sichern das Refactoring ab.
- **`MutateAndDispatchAsync`-Aufrufer:** unberührt — `RetryAsync`/`ConfirmReadyAsync`/`ResendAsync` behalten ihre bisherige Gate-Behandlung; der Resend-Pfad erhält keine Umgehung.
- **Verbrauchte Freischaltung bei nicht überstimmbarem Gate:** Endet das Erzwingen an einer Schutzprüfung wartend (z. B. `TrustPrompt`, `CanWrite`), ist die Freischaltung verbraucht — `NextAttemptUtc = null` belässt das Ereignis allerdings poll-fällig, sodass der reguläre Pfad es anschließend unter normalen Regeln weiter versucht (konsistent mit „Erneut prüfen").
- **Absturz zwischen Konsum-Persistenz und Zustellung:** Die Freischaltung gilt als verbraucht (atomar mit dem Protokolleintrag persistiert); das Ereignis bleibt poll-fällig und erreicht ohne erneute Anwenderaktion den regulären Zustellversuch — kein verwaister Zustand.
- **Existierende Datenbanken:** Migration mit nullable Spalte, `null`-Default — keine Altbestand-Wirkung.
- **`ScmDispatchPriority`/`ScmEventMonitoringService`/`ScmStartCheckService`/`ScmEventExchangeService`:** unverändert; erzwungene Ereignisse sind über `NextAttemptUtc = null` normale Fälligkeitskandidaten.

## Umsetzungsreihenfolge

1. **`ForceRequestedUtc` am Datenmodell + EF-Migration**
   - Voraussetzungen: `dotnet-ef`-Tooling wie bei bisherigen Migrationen (`SoftwareschmiedeDbContextDesignTimeFactory` vorhanden).
   - Beschreibung: Eigenschaft `ForceRequestedUtc` (`long?`) auf `ScmIncomingEvent`; Migration `AddScmEventForceRequested` erzeugen; Snapshot prüfen.
2. **Orchestrator: Konsum, Gate-Guards, Protokolleintrag**
   - Voraussetzungen: Schritt 1 (Property vorhanden).
   - Beschreibung: Konsum-Block nach `Abgebrochen`-Check; `forced`-Guards in `DispatchCoreAsync` und `DispatchPreparationAsync` (Signatur um `forced` erweitern); reservierungsloser Startweg beim erzwungenen CLI-Start; `LogEntryType.SystemMessage`-Eintrag mit überstimmtem `Reason`.
3. **Orchestrator: `ForceFromQueueAsync` + Pausen-Rückstufungs-Extraktion**
   - Voraussetzungen: Schritt 2.
   - Beschreibung: Hilfsmethode aus `CancelAsync` extrahieren; `ForceFromQueueAsync` nach `OpenFromQueueAsync`-Vorbild mit Mutation und `select`-Callback.
4. **ViewModel/Anzeigesnapshot: `CanForce`, `ForceCommand`, `ForceAsync`, Callback-Extraktion**
   - Voraussetzungen: Schritt 3.
   - Beschreibung: Ctor-Parameter `CanForce` + Berechnung in `From`; `ForceAsync` mit `ConfirmDialog`; `select`-Callback aus `OpenAsync` in geteilte private Methode heben.
5. **XAML: Schaltfläche**
   - Voraussetzungen: Schritt 4.
   - Beschreibung: Button „Jetzt verarbeiten…" (`ScmEventForce`) in die Aktions-`WrapPanel` einfügen.
6. **Unit-Tests (Orchestrator-/ViewModel-Ebene)**
   - Voraussetzungen: Schritte 1–5; `ScmDispatchFixture`-Infrastruktur vorhanden.
   - Beschreibung: siehe Abschnitt „Neue Tests".
7. **Integrationstests**
   - Voraussetzungen: Schritte 1–5.
   - Beschreibung: neue Datei `ScmEventDispatchTests_Force.cs` im Muster der bestehenden `ScmEventDispatchTests_*`-Gruppe.
8. **E2E-Erweiterung der konsolidierten Queue-Strecke**
   - Voraussetzungen: Schritte 1–5; bestehender FlaUI-Test `ScmEventsE2ETests`.
   - Beschreibung: Force-Schritt in `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` integrieren (gleiche App-Instanz, kein neuer Testmethoden-Start).
9. **Voller Build + reguläre Test-Lanes**
   - Voraussetzungen: Schritte 1–8.
   - Beschreibung: `dotnet build Softwareschmiede.slnx`; anschließend `dotnet test` für `Softwareschmiede.Tests` (`Category!=OsInterface`), `Softwareschmiede.IntegrationTests`, `Softwareschmiede.StatusServer.Tests` — synchron, mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` in dieser Sandbox.

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `Force_DeliversPastHardStop` | `ScmEventOrchestratorTests` (oder neue `ScmEventForceTests`) | `Wartend` + `NextAttemptUtc = long.MaxValue` wird erzwungen zugestellt; `ForceRequestedUtc` verbraucht (`null`) |
| `Force_BypassesPredecessor_Delivers` | gleiche Klasse | Erzwungenes Ereignis zieht an blockiertem früheren Ereignis vorbei |
| `Force_PausedTask_DeliversButKeepsPause` | gleiche Klasse | Anwenderpause wird überstimmt, `PausedUntilUtc` bleibt unverändert |
| `Force_DeferredEvent_BackstepsDelayPause` | gleiche Klasse | `Verzögert`-Erzwingen stuft die Direktiven-Pause wie `CancelAsync` zurück; fremde Pause bleibt |
| `Force_LimitReached_StartsWithoutReservation` | gleiche Klasse | Globales Limit erreicht → erzwungener CLI-Start trotzdem |
| `Force_BypassesStabilityPeriod` | gleiche Klasse | `ReadySinceUtc` jünger als `DeliveryStabilityPeriod` → Zustellung ohne Verschiebung |
| `Force_Undeliverable_MarksUndeliverable` (defensiv) | gleiche Klasse | Entfernte/beendete/archivierte Aufgabe → `VerarbeitungUngeklärt`, kein Start |
| `Force_ValidationGatesRemainEffective` | gleiche Klasse | `AlreadyReactedRejection`/`CanWrite`-Verstoß bleibt Wartegrund trotz Freischaltung |
| `Force_ReadinessBlocksRemainEffective` | gleiche Klasse | `TrustPrompt`/`IsBusy`/Kanalprobe → ehrlicher Wartegrund; Freischaltung verbraucht |
| `Force_ConsumedOnce_SecondDispatchRespectsGates` | gleiche Klasse | Nach verbrauchter Freischaltung greifen Limits/Fälligkeit wieder regulär |
| `Force_LogsOverriddenReason` | gleiche Klasse | `SystemMessage`-Eintrag mit überstimmtem `Reason` |
| `Force_Preparation_KeepsSwitchesEffective` | gleiche Klasse | `Purpose = IssueAufbereitung`: deaktivierter Schalter bleibt Wartegrund; Limits/Stabilisierung werden überstimmt |
| `ForceCommand_*` (Freigabe-Matrix, Dialog-Abbruch, Aufruf) | `ScmEventQueueViewModelTests` | `CanForce`-Matrix (final/Versuch/unzustellbar/pausiert); `ConfirmDialog` = `false` → kein Orchestrator-Aufruf; bestätigt → `ForceFromQueueAsync` aufgerufen |
| `Force_DeliversDespiteLimit` / `Force_DeliversDespitePausedPredecessor` | `ScmEventDispatchTests_Force` (IntegrationTests) | Ende-zu-Ende über `ScmDispatchFixture`: Limit-/Vorgänger-Umgehung auf echtem SQLite |
| `Force_SurvivesUntilConsumed` | `ScmEventDispatchTests_Force` | Gesetztes Flag + `NextAttemptUtc = null` → regulärer Poll/`DispatchDueEventsAsync` konsumiert und liefert |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `ScmEventCancelTests`, `ScmEventDispatchTests_Cancel`, `ScmEventDispatchTests_Delay` | Pausen-Rückstufung wird extrahiert — Verhalten muss unverändert bleiben (Regressionsschutz, keine fachliche Anpassung nötig) |
| `ScmEventQueueViewModelTests` (bestehende Methoden) | `ScmEventQueueItem` erhält einen Ctor-Parameter; falls Assertions alle Ctor-Felder vergleichen, sind die Erwartungsobjekte zu ergänzen |
| `ScmIncomingEventStatusTests` | Keine — keine Statusänderung; dient als Fixpunkt |

### E2E-Tests (primärer Funktionsnachweis)

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|-------------------|
| Pflicht | Erzwingen aus der Queue: wartendes Ereignis (z. B. Limit-Wartegrund) selektieren → „Jetzt verarbeiten…" → `ConfirmDialog` bestätigen → Zustellung (Status „Zugestellt"/„In Bearbeitung"), Protokoll-/Reason-Sichtbarkeit | `E2E_ScmEvents.cs` / `ScmEventsE2ETests.ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (Erweiterung derselben App-Instanz, FlaUI-Konsolidierungsregel) | Happy Path der neuen Benutzeraktion inkl. Button-Sichtbarkeit (`ScmEventForce`), Dialog und Statuswechsel | Nutzerfluss mit UI-Selektion, Command-Freigabe, Dialogbestätigung und echter Dispatch-Kette — nur FlaUI deckt die gesamte Strecke ab |
| Pflicht | Dialog-Abbruch: „Jetzt verarbeiten…" → Abbrechen im `ConfirmDialog` → kein Statuswechsel, kein Flag gesetzt | gleiche Testmethode (verketteter Schritt) | Fehler-/Abbruchfall der Interaktion | Abbruchverhalten ist nur über die echte Dialogschicht nachweisbar |
| Optional | `CanForce`-Sichtbarkeit: Ereignis mit begonnenem Versuch bzw. finalem Status zeigt die Schaltfläche nicht | gleiche Testmethode (verketteter Schritt an einem bereits zugestellten/abgebrochenen Ereignis derselben Instanz) | Sichtbarkeitsregel `CanForce` | UI-Sichtbarkeit ist eine UI-Eigenschaft |

Geometrische Assertions: Der neue Button liegt im vorhandenen `WrapPanel` der Detailansicht — die bestehende Strecke prüft die Panel-Anordnung bereits mit; ein dedizierter BoundingBox-Check ist nicht erforderlich, da kein neuer Dialog/Overlay-Container entsteht (Wiederverwendung des Standard-`ConfirmDialog`).

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `ScmEventsE2ETests.ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` | Force-Schritte werden in die bestehende konsolidierte Methode eingegliedert (kein neuer App-Start) |

Hinweis: Die FlaUI-Suite ist in dieser Sandbox per `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1` übersprungen (bekannte Umgebungslimitation); die E2E-Nachweise laufen in interaktiven Sessions/CI.

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path: Ereignis mit Limit-Wartegrund erzwingen | Klick „Jetzt verarbeiten…" + Dialog bestätigt | `Wartend` mit Limit-`Reason`, keine lebende Sitzung; CLI über Auswahldialog gewählt | `ForceCommand` → ConfirmDialog (Reason benannt) → Plugin-Auswahl → `ForceFromQueueAsync` → Flag+Mutation → `DispatchCoreAsync` konsumiert Flag, Limit-Gate übersprungen → CLI-Start → Bereitschaft → `WritePromptAsync` | Status „Zugestellt" → „In Bearbeitung"; Aufgabenprotokoll-Eintrag „vom Anwender erzwungen" inkl. überstimmtem Limit-Grund; `ForceRequestedUtc` wieder `null` | Integrationstest + E2E-Strecke |
| 2 | Schutzprüfung hält trotz Erzwingen | Erzwingen bei `TrustPrompt`-/beschäftigter CLI | Lebende Sitzung, `WaitForInputReadyAsync` ≠ `Ready` | Ablauf wie #1 bis Bereitschaftsprüfung | Status `Wartend` mit regulärem Bereitschaftsgrund; Flag verbraucht; kein halber Versand | Unit-Test |
| 3 | Unzustellbar bleibt unzustellbar | Erzwingen an Ereignis entfernter Aufgabe | `WorkItem` gelöscht bzw. `GitRepositoryId == null` | `CanForce` verhindert UI-Aktion; orchestratorseitig `MarkUndeliverableAsync` | Kein Button / Status `VerarbeitungUngeklärt` mit Grund | Unit-/VM-Test |
| 4 | `Verzögert` erzwingen + Pause zurückstufen | Erzwingen eines `Verzögert`-Ereignisses | Direktivenpause `PausedUntilUtc` am `NextAttemptUtc`-Ziel | Mutation stuft Pause zurück/hebt auf, Status `Aufgenommen`, Dispatch überstimmt Gates | Ereignis zugestellt; Pause auf nächstes Direktiven-Ziel zurückgestuft bzw. entfernt | Unit-Test |
| 5 | Anwenderpausierte Aufgabe | Erzwingen bei anwendergesetzter Pause | `PausedUntilUtc` aktiv (nicht direktivenbedingt), Dialog nennt „Aufgabe pausiert; Start gesperrt." | `BlockReason` überstimmt; `PausedUntilUtc` bleibt | Zustellung erfolgt; nachfolgende Ereignisse bleiben pausiert gesperrt | Unit-Test |
| 6 | Erzwingen bei deaktivierter Überwachung | `scm.monitoring.enabled = false`, Klick auf „Jetzt verarbeiten…" | Überwachung aus, Ereignis wartend | Wie #1 — manuelle Einzelaktion unabhängig vom Schalter | Zustellung wie #1 | VM-/Orchestrator-Test |
| 7 | Wiederaufnahme nach Unterbrechung | App-Neustart zwischen Flag-Setzung und Dispatch | Flag persistiert, `NextAttemptUtc = null` | Nächster Poll/`DispatchDueEventsAsync` oder manuelle Aktion konsumiert Flag einmalig | Ereignis wird (ggf. verzögert) erzwungen zugestellt; Flag danach verbraucht | Integrationstest |

## Offene Punkte

Alle Punkte wurden dem Anwender vorgelegt und am 2026-11-30 mit den empfohlenen Vorentscheidungen bestätigt (Wording: „Jetzt verarbeiten…"). Keine offenen Punkte mehr.

| # | Offener Punkt | Empfohlener Vorschlag |
|---|---------------|----------------------|
| 1 | Umsetzungsform (Issue-Frage 8): Parameter vs. persistierte Einmal-Freischaltung | Wie geplant: `ForceRequestedUtc`-Flag, atomar konsumiert (vom Anwender bestätigt 2026-11-30) |
| 2 | Statusabdeckung (Frage 1): `Verzögert`, Klärungsstati, `long.MaxValue`-Hard-Stop; Überschneidung mit `ResendAsync` | Wie geplant: alle nicht finalen Stati ohne `DeliveryAttemptId`; mit Versuch bleibt `ResendAsync`/`CheckStatusCommand` ohne Gate-Umgehung zuständig |
| 3 | `Verzögert`-Ereignisse + abgeleitete Aufgabenpause (Frage 2) | Wie geplant: Direktiven-Pause wie `CancelAsync` zurückstufen (eigene Hilfsmethode); Fremd-/Anwenderpausen unberührt |
| 4 | Pausierte Aufgabe (Frage 3) | Wie geplant: Pause nur für dieses Ereignis überstimmen, nicht aufheben; Dialog benennt den Pausen-Grund als überstimmt |
| 5 | Beendete/archivierte Aufgabe (Frage 4) | Wie geplant: nicht überstimmbar (`UndeliverableReason` greift); `CanForce` = `false` in der UI |
| 6 | Beschäftigte CLI / fehlende Eingabebereitschaft (Frage 5) | Wie geplant: ehrlicher regulärer Wartegrund; keine eigene Klärungsfolge, kein Fehlerabbruch — Freischaltung dabei verbraucht |
| 7 | Aufbereitungs-Schalter (Frage 6) | Wie geplant: `scm.issueaufbereitung.enabled`/`IssuePreparationEnabled` bleiben wirksame Schutzprüfungen |
| 8 | `scm.monitoring.enabled = false` (Frage 7) | Wie geplant: Erzwingen funktioniert als manuelle Einzelaktion (konsistent mit Bestandsaktionen) |
| 9 | Protokollierung/Sichtbarkeit (Frage 9) | Wie geplant: `SystemMessage`-Protokolleintrag inkl. überstimmtem `Reason`; `Reason`-Feld selbst unverändert |
| 10 | Aufbereitungsaufträge `Purpose = IssueAufbereitung` (Frage 10) | Wie geplant: Erzwingen gilt auch hier; gleiche Gate-Liste, Schalter bleiben |
| 11 | UI-Standort (Frage 11) | Wie geplant: nur `ScmEventQueueView`; keine neue aufgabenbezogene Ereignisliste (Scope-Ausschluss 2) |
| 12 | Wording/Abgrenzung zu Bestandsaktionen (Frage 12) | Wie geplant: „Jetzt verarbeiten…" + Tooltip-Abgrenzung; Alternativ „Erzwingen…" falls bevorzugt |
