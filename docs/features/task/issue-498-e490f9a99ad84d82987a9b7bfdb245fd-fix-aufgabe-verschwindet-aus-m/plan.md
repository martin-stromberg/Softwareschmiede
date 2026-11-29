# Umsetzungsplan: Aktive-Aufgaben-Liste unbegrenzt mit Priorisierung — stilles `Take(20)` blendet Aufgaben aus und unterzählt laufende Automatisierungen

## Übersicht

Die gemeinsame Datenquelle `WorkItemService.GetActiveWorkItemsAsync` wird von der harten `.Take(20)`-Kappung befreit; davon profitieren automatisch die Seitenleisten-/Dashboard-Liste, der Fußzeilen-Zähler, die Auto-Shutdown-Zählung (`RunningAutomationsCount`) und die Update-Sicherheitsprüfung (`CliUpdateSafetyService`). Zusätzlich erhält die Kachelliste eine Prioritätsstaffel — innerhalb jeder Gruppe bzw. der flachen Liste: laufende CLI-Ausführung, dann klärungsbedürftige Aufgaben (ungeklärte SCM-Ereignisse), dann der Rest. Begleitend werden der `VerarbeitungUngeklärt`-Korrelationsverdacht im `ScmEventOrchestrator` und der berichtete Fehlschlag von „Neu senden"/„Abbrechen" untersucht; die Resend-Nullwirkung wird als konkrete, bereits verifizierte Lücke behoben.

## Scope-Klärung

Verbindliche fachliche Abgrenzung vor der Umsetzung — übernommen bzw. konkretisiert aus dem Abschnitt `Fachlicher Scope` der `requirement.md`:

|| Feld | Festlegung |
||------|------------|
|| Verarbeitungseinheit | Die *Anzeige- und Zählmenge der aktiven Aufgaben* — alle `WorkItems` im Status `Gestartet`/`Wartend` (`WorkItemStatusExtensions.ActiveOrWaitingStatuses`, gemeinsame Wahrheit `IsActiveOrWaitingPredicate`, `WorkItemService.cs:21–22`). Davon abgeleitet: Kachelliste in Seitenleiste (`ActiveWorkItemsListMenu`) und Dashboard (`ActiveWorkItemsListDashboard`, geteilte `ObservableCollection`, eigene `ListCollectionView` je Ansicht), Fußzeilen-Zähler, `RunningAutomationsCount` (Auto-Shutdown, `StatusSnapshotProjector`), `CliUpdateSafetyService`. Untersuchungsscope zusätzlich: das einzelne `ScmIncomingEvents`-Ereignis im Status `VerarbeitungUngeklärt` einer weiterhin aktiv verarbeiteten Aufgabe sowie die Queue-Aktionen „Neu senden"/„Abbrechen". |
|| Auslösende Ereignisse | Systemereignis: Überschreiten des Limits 20 durch weitere aktive Aufgaben → stilles Ausblenden. Nutzeraktion: Öffnen von Seitenleiste/Dashboard; periodische Aktualisierung (`_updateTimer`, 5 s, `MainWindowViewModel.OnUpdateTimerTick`) und ereignisgesteuerte Aktualisierung (`RunningCountChanged`, `RunDataChanged`). Systemereignis: Auto-Shutdown-Prüfung (`AutoShutdownOrchestrator` → `IRunningAutomationsCount.CountAsync`) und Update-Sicherheitsprüfung. |
|| Erwartete Wirkung | Seitenleiste und Dashboard zeigen **alle** aktiven/wartenden Aufgaben ohne Mengenlimit; innerhalb jeder Gruppe (Modi `Repository`, `Ai`, `Kind`) bzw. der flachen Liste (`Date`) erscheinen zuerst Aufgaben mit laufender CLI-Ausführung, dann klärungsbedürftige, dann der Rest; Tie-Breaker bleiben `SortTimestamp` desc → `Title` → `Id`. Fußzeilen-Zähler und Auto-Shutdown zählen alle fachlich laufenden Automatisierungen. Klärungsbedürftige Aufgaben sind oben in der Liste auffindbar. „Neu senden" zeigt bei Nicht-Ausführung eine verständliche Meldung statt stiller Nullwirkung. |
|| Umgang mit fehlenden Objekten | *Aufgabe ohne laufende CLI-Ausführung:* kein Fehlerfall — fällt in die nächste Staffel; nichts zu erzeugen. *Aufgabe ohne SCM-Ereignisse:* gilt als nicht klärungsbedürftig (Rest); nichts zu erzeugen. *Klärungsbedürftiges SCM-Ereignis:* bleibt bestehen, Klärung ausschließlich manuell über die Queue-Ansicht (`ResendCommand`/`CancelCommand`/`RetryCommand`/`CheckStatusCommand`); kein automatischer Neuversand. *Aufgabe jenseits Platz 20:* existiert bereits in der DB — wird angezeigt, kein Objekt zu erzeugen. |

### Scope-Ausschlüsse

|| # | Einschränkung / Ausschluss | Begründung | Status |
||---|----------------------------|------------|--------|
|| 1 | Kein Ersatz der Limit-Entfernung durch Paginierung oder „+N weitere"-Eintrag | Anwender hat verbindlich „unbegrenzt" entschieden. | bestätigt |
|| 2 | Keine Änderung der Fachdefinition „aktiv" (`ActiveOrWaitingStatuses` = `Gestartet`/`Wartend`) und der Kandidatenmenge — nur Kappung und Sortierung | Requirement-Scope; die gemeinsame Wahrheit bleibt `IsActiveOrWaitingPredicate`. | bestätigt |
|| 3 | Kein automatischer Neuversand und keine automatische Klärung von `VerarbeitungUngeklärt`/`ZustellungUngewiss`-Ereignissen | Bestandsregel: Klärung ist bewusst manuell (Doppelbearbeitungs-Risiko). | bestätigt |
|| 4 | Keine Änderung an den Anzeigemodi (`WorkItemListMode`) und der Modus-Persistierung (`WorkItemListModeService`, `AppSettingService`-Schlüssel) — die Staffel wirkt *innerhalb* der bestehenden Gruppierung | Anwender-Vorgabe „Sortierung innerhalb der Gruppe". | bestätigt |
|| 5 | Keine Änderung an der Reihenfolge-Regel der Ereigniszustellung und am Gate der Abschlussüberwachung (`ScmIncomingEventStatus.NonBlocking`, Issue #441) | Bereits korrekt implementiert; nicht Gegenstand dieses Issues. | bestätigt |
|| 6 | Kein neuer sichtbarer Badge/Indikator auf der Kachel für Klärungsbedarf — die Priorisierung erfolgt ausschließlich über die Sortposition | Die Anwender-Vorgabe nennt nur die Sortierung; ein Badge wäre Zusatz-UI ohne explizite Anforderung. | bestätigt (2026-11-29, Anwender: „Empfehlungen ok") |
|| 7 | Keine Umstellung des Kachel-Containers auf ein virtualisierendes `ItemsPanel` (`ActiveTasksListControl.xaml` nutzt `ItemsControl`+`StackPanel`; alle Kacheln werden realisiert) | Performance-Risiko erst bei sehr großen aktiven Mengen; bei realistischen aktiven Aufgabenzahlen (Dutzende) unkritisch. Empfehlung: Follow-up, wenn sich >100 aktive Aufgaben als real erweisen. | bestätigt (2026-11-29, Anwender: „Empfehlungen ok") |
|| 8 | Korrelationsfix und etwaige Timeout-Änderung im `ScmEventOrchestrator` nur bei bestätigtem Befund | Die Untersuchung ist Analyse-Scope; ein Fix der Korrelationsbedingung folgt erst nach dokumentiertem Befund (Offene Punkte #3). | bestätigt (2026-11-29, Anwender: „Empfehlungen ok") |

## Designentscheidungen

|| Komponente / Bereich | Gewählter Ansatz | Begründung |
||----------------------|-----------------|------------|
|| Prioritätsrang auf der Kachel | Neues Enum `ActiveWorkItemPriority` (`Running = 0`, `NeedsClarification = 1`, `Other = 2`) als init-Property `Priority` auf `ActiveWorkItemPanelItem` | Ein einziges `SortDescription` (Ascending) bildet die Staffel in allen vier Modi ab; die Staffelreihenfolge ist im Enum selbst dokumentiert. Alternative (zwei Bool-Flags + zwei Deskriptoren) wäre gleichwertig, erzeugt aber mehr Sortierkriterien je Modus. |
|| Definition „laufende CLI-Ausführung" | `AiExecutionStatusData.FromWorkItem(workItem, liveRunStatus, hasScheduledPrompt)` + `AiExecutionStatusClassification.Classify(...) == AiExecutionState.Running` beim Mapping | Identisch zur gemeinsamen Wahrheit des Fußzeilen-Zählers (`MainWindowViewModel.cs:428–430`) und von `RunningAutomationsCount` — keine zweite, divergierende Definition (z. B. `GetScmPromptSession`, das nur Terminal-Sessions kennt). |
|| Definition und Quelle „klärungsbedürftig" | Neue Statusmenge `ScmIncomingEventStatus.NeedsManualClarification` (`VerarbeitungUngeklärt`, `ZustellungUngewiss` — deckungsgleich mit der `CanResend`-Menge `ScmEventQueueViewModel.cs:393`) plus im Abfrageprädikat zusätzlich `Wartend` mit `NextAttemptUtc == long.MaxValue` (Hard-Stop: Auth-/Berechtigungs-/Konfigurationsfehler, bewegt sich ohne Benutzereingriff nicht weiter); Abfrage `ScmEventStore.GetWorkItemIdsNeedingClarificationAsync(IEnumerable<Guid>, ct)` → `IReadOnlySet<Guid>` | Die Statusmenge liegt in der Domain-Konstantenklasse (gleiches Muster wie `NonBlocking`/`StartSlotFreeing`); die mengenbeschränkte Abfrage über die geladenen Aufgaben-Ids folgt dem `GetOpenTodoCountsAsync`-Vorbild und bleibt ohne `ObservationJson`-Deserialisierung SQL-übersetzbar. Die Hard-Stop-Erweiterung ist die empfohlene Klärung des offenen Punkts #1 — fachlich „klärungsbedürftig" umfasst alles, das nur durch Benutzereingriff weitergeht. |
|| Ort der Klärungs-Abfrage / Verdrahtung ins ViewModel | `ScmEventStore` erhält die Abfragemethode; `MainWindowViewModel` erhält `ScmEventStore` als neuen Konstruktorparameter (gleiches Muster wie das bereits injizierte scoped `TodoService`) | Konsistent mit dem vorhandenen Injektionsmuster, isoliert testbar. Die Alternative — `_serviceProvider.CreateScope()` + `SoftwareschmiedeDbContext` inline (Präzedenzfall `RefreshScmCountAsync`) — wurde verworfen: In den Unit-Tests ist `IServiceProvider` ein Mock ohne `IServiceScopeFactory`, ein Scope-Fehler im `try`-Block würde `ReplaceAll` überspringen und den kompletten Refresh still leeren. |
|| Zeitpunkt der Rangberechnung | Beim Mapping in `MapActiveWorkItemPanelItem` (init-Property), nicht per Konverter/Sortier-IComparer | `LiveRunStatus` und `HasScheduledPrompt` werden dort ohnehin bereits geholt; die Klassifikation erfolgt auf denselben Werten, die auf der Kachel landen — Rang und Anzeige können nie divergieren. |
|| Platzierung des Rang-Kriteriums in den Sortdeskriptoren | `Priority` Ascending *nach* dem Gruppenkriterium (Repository-/KI-/Kind-Gruppenfelder) bzw. als erstes Kriterium im flachen `Date`-Modus; `SortTimestamp`/`Title`/`Id` bleiben nachgelagerte Tie-Breaker | Wörtliche Anwender-Vorgabe „zuerst innerhalb ihrer Gruppe": Gruppenordnung bleibt führend, die Staffel sortiert innerhalb der Gruppe. |
|| Kopplung Anzeige ↔ Zählung | Keine neue Abfrage — `GetActiveWorkItemsAsync` bleibt die einzige, jetzt unbegrenzte Quelle; die Doku von `IActiveWorkItemsService` und `RunningAutomationsCount` wird auf diese gemeinsame Wahrheit geschärft | Verhindert erneutes Divergieren von Anzeige- und Zählmenge (Empfehlung der Issue-Analyse). |
|| Ergebnisrückmeldung „Neu senden" | `ScmEventOrchestrator.MutateAndDispatchAsync` liefert `Task<bool>` (Mutationsergebnis weiterreichen); `ResendAsync` gibt `Task<bool>` zurück; `ScmEventQueueViewModel.ResendAsync` setzt bei `false` eine `Message` („Der Neuversand wurde nicht ausgeführt — der Versuchszustand hat sich geändert. Bitte erneut prüfen.") | Behebt die im Code verifizierte stille Nullwirkung (Guard `DeliveryAttemptId`/Status lehnt → `Task.FromResult(false)` → kein sichtbares Ergebnis, nur Refresh). `RetryAsync`/`ConfirmReadyAsync` nutzen denselben Wrapper und ignorieren den Rückgabewert weiterhin. |
|| Korrelationsfix `VerarbeitungUngeklärt` (Richtung, entscheidet der Befund) | Empfohlener Ansatz: den Timeout-Zweig (`now - began > timeout`) nicht wirksam werden lassen, solange eine lebende, korrelierte Session existiert (`session is not null && session.IsAlive && session.CliRunId == runId`); die Zweige `session is null`/`!IsAlive`/`CliRunId`-Mismatch bleiben flag-würdig (legitime Korrelationsverluste) | Die OR-Bedingung deklariert `VerarbeitungUngeklärt` auch dann, wenn die korrelierte Verarbeitung nur länger als `CompletionTimeout` (Default 30 min, `ScmEventOptions`) dauert — genau der beobachtete Fall. Eine lebende korrelierte Session ist positiver Nachweis laufender Verarbeitung und widerspricht der Diagnose „Abschluss fehlt oder Sitzung beendet". |

## Programmabläufe

### Laden und Anzeigen der aktiven Aufgaben (unbegrenzt, mit Prioritätsstaffel)

1. `RefreshActiveWorkItemsAsync` (`MainWindowViewModel`) betritt `_refreshGate`, lädt `IActiveWorkItemsService.GetActiveWorkItemsAsync` — jetzt ohne `.Take(20)`, Sortierbasis `LastCliStartUtc ?? CreatedAt` desc → `Title` → `Id` unverändert.
2. `TodoService.GetOpenTodoCountsAsync(ids)` liefert wie bisher die To-do-Zähler (Vorbild der Mengenabfrage).
3. Neu: `_scmEventStore.GetWorkItemIdsNeedingClarificationAsync(ids, ct)` liefert die Ids aller geladenen Aufgaben mit ≥1 `ScmIncomingEvents`-Eintrag in `NeedsManualClarification` oder `Wartend` mit `NextAttemptUtc == long.MaxValue` (bei leerer Id-Menge früh `empty` — keine DB-Abfrage).
4. `ActiveWorkItemsList.ReplaceAll(...)` über `MapActiveWorkItemPanelItem`; das Mapping holt `LiveRunStatus` (`IRunningAutomationStatusSource`) und `HasScheduledPrompt` (`PromptScheduleDispatchService`), klassifiziert via `AiExecutionStatusData.FromWorkItem` + `AiExecutionStatusClassification.Classify` und setzt `Priority` = `Running` (bei `AiExecutionState.Running`) → `NeedsClarification` (Id in der Klärungsmenge) → `Other`.
5. `RunningAutomationsCount` (Fußzeile) zählt weiterhin `Classify == Running` über die Collection — jetzt über die vollständige, unbegrenzte Menge.
6. Je Ansicht wendet `ActiveTasksListControl` (`ListMode`-DP) `WorkItemListLayout.Configure` auf die instanz-eigene `ListCollectionView` an: Gruppendeskriptor wie bisher; `Priority` Ascending als Sortierkriterium nach den Gruppenfeldern (flacher Modus: führend).
7. Wiederaufnahmewege: 5-s-`DispatcherTimer` (`OnUpdateTimerTick`), `RunningCountChanged`, `RunDataChanged` rufen denselben Refresh — Klärungsflags aktualisieren sich spätestens alle 5 s; eine manuelle Klärung in der Queue (`Resend`/`Cancel`/`Retry`) wirkt beim nächsten Tick sichtbar in der Staffel.

Beteiligte Klassen/Komponenten: `MainWindowViewModel`, `ActiveWorkItemPanelItem`, `WorkItemListLayout`, `ActiveTasksListControl`, `WorkItemService`, `TodoService`, `ScmEventStore`, `AiExecutionStatusData`, `AiExecutionStatusClassification`, `IRunningAutomationStatusSource`, `PromptScheduleDispatchService`.

### Zählung laufender Automatisierungen (Auto-Shutdown, Fußzeile, Snapshot, Update-Sicherheit)

1. `RunningAutomationsCount.CountAsync` lädt über `IActiveWorkItemsService.GetActiveWorkItemsAsync` die jetzt unbegrenzte Kandidatenmenge, klassifiziert jedes Item und zählt `AiExecutionState.Running` plus `Verzögert`-Ereignisse — keine Codeänderung, nur Dokumentation der Kopplung.
2. `AutoShutdownOrchestrator` (Zeilen 266/327) und `StatusSnapshotProjector` (Zeile 90) konsumieren die korrekte Zählung; `CliUpdateSafetyService.CheckAsync` (Zeile 26) sieht jetzt alle aktiven Aufgaben bei der Update-Risikoprüfung.
3. Fußzeilen-Zähler siehe Ablauf „Laden und Anzeigen", Schritt 5.

Beteiligte Klassen/Komponenten: `RunningAutomationsCount`, `AutoShutdownOrchestrator`, `StatusSnapshotProjector`, `CliUpdateSafetyService`, `MainWindowViewModel`, `IActiveWorkItemsService`.

### Manuelle Klärung in der SCM-Ereignisse-Queue (mit sichtbarem Ergebnis)

1. Anwender wählt in der Queue ein klärbares Ereignis (`CanResend` = `AttemptId is not null && Status in {ZustellungUngewiss, VerarbeitungUngeklärt}`), bestätigt den Doppelbearbeitungs-Warndialog.
2. `ScmEventQueueViewModel.ResendAsync` ruft `ScmEventOrchestrator.ResendAsync(id, displayedAttemptId)` — neu mit `bool`-Ergebnis.
3. `MutateAndDispatchAsync` setzt bei Erfolg `Aufgenommen` + leert Versuchsfelder und startet `DispatchCoreAsync`; der Erfolg wird als `true` zurückgereicht. Bei Guard-Ablehnung (`DeliveryAttemptId` verändert oder Status nicht mehr klärbar) wird `false` zurückgereicht.
4. Das ViewModel zeigt bei `false` eine verständliche `Message`; bei Erfolg sorgt der bestehende `finally`-`RefreshAsync` für die sichtbare Statusänderung — bei tatsächlichem Nicht-Zustellen landet das Ereignis mit begründetem `Reason` erneut in `Wartend`/`VerarbeitungUngeklärt` (vgl. `BlockReason`/`UndeliverableReason`, z. B. „kein lokaler Klon") und bleibt damit erklärt statt wirkungslos.
5. `CancelAsync` bleibt unverändert (setzt bereits eine Ergebnis-`Message`).

Beteiligte Klassen/Komponenten: `ScmEventQueueViewModel`, `ScmEventOrchestrator` (`ResendAsync`, `MutateAndDispatchAsync`, `CancelAsync`), `ScmEventQueueItem`.

### Untersuchung `VerarbeitungUngeklärt`-Korrelationsverdacht

1. Reproduktion im Befund dokumentieren: In `ReconcileAttemptAsync` (`ScmEventOrchestrator.cs:646–656`) und `ReconcilePreparationAttemptAsync` (`:1085–1095`) wird bei Status `Zugestellt`/`InBearbeitung` `VerarbeitungUngeklärt` gesetzt, wenn `now - began > timeout` **oder** `session is null`/`!session.IsAlive`/`session.CliRunId != runId`.
2. Der Befund prüft drei Falschdeklarationspfade gegen den beobachteten Fall: (a) `CompletionTimeout` (Default 30 min) abgelaufen, obwohl die korrelierte Session lebt und korreliert ist — `GetScmPromptSession` liefert den Adapter der aktuellen Handle-Generation; (b) regulärer Neustart der Aufgabe mit neuer `CliRunId` (`CliProcessHandle` vergibt je Start eine neue Run-Id) → Mismatch trotz laufender Verarbeitung; (c) `StartCliAsync`-Pfad (Prozessstart ohne Terminal-Session) → `handle.ScmPromptSession` ist `null` → `session is null`.
3. Ergebnis: dokumentierter Befund in der Umsetzungsdoku; bei bestätigtem Defekt Umsetzung der in „Designentscheidungen" beschriebenen Korrektur (Timeout unterdrückt bei lebender korrelierter Session), abgesichert durch neue Integrationsfälle in `ScmEventDispatchTests_Reconcile`.

Beteiligte Klassen/Komponenten: `ScmEventOrchestrator`, `AiExecutionService` (`GetScmPromptSession`, `GetTerminalSession`), `CliProcessHandle`, `IScmPromptSessionAdapter`, `ScmEventOptions`, `WorkItemRunActivity`.

## Neue Klassen

|| Klasse | Typ | Zweck |
||--------|-----|-------|
|| `ActiveWorkItemPriority` (`src/Softwareschmiede.App/ViewModels/ActiveWorkItemPriority.cs`) | Enum | Prioritätsstaffel der Kachelsortierung: `Running = 0` (laufende CLI-Ausführung), `NeedsClarification = 1` (ungeklärte SCM-Ereignisse), `Other = 2` (Rest) — aufsteigende Sortierreihenfolge ist die fachliche Staffel. |

## Änderungen an bestehenden Klassen

### `WorkItemService` (Service, `src/Softwareschmiede/Application/Services/WorkItemService.cs`)

- **Geänderte Methoden:** `GetActiveWorkItemsAsync` (1208–1220) — `.Take(20)` (Zeile 1218) entfernen; XML-Doku „(maximal 20)" (1205–1207) auf „alle aktiven Aufgaben, unbegrenzt, gemeinsame Quelle für Anzeige und Zählung" schärfen. Sortierbasis (`LastCliStartUtc ?? CreatedAt` desc → `Title` → `Id`) bleibt unverändert.

### `IActiveWorkItemsService` (Interface, `src/Softwareschmiede/Application/Services/IActiveWorkItemsService.cs`)

- **Geänderte Dokumentation:** Interface-Kommentar (Zeile 5) präzisieren: `GetActiveWorkItemsAsync` ist die *gemeinsame, unbegrenzte* Quelle für Seitenleisten-/Dashboard-Anzeige, `RunningAutomationsCount` (Auto-Shutdown, Snapshot) und `CliUpdateSafetyService` — kein Mengenlimit, damit Anzeige- und Zählmenge nicht divergieren.

### `ScmIncomingEventStatus` (Konstantenklasse, `src/Softwareschmiede/Domain/Entities/ScmIncomingEventStatus.cs`)

- **Neue statische Menge:** `NeedsManualClarification` (`IReadOnlyCollection<string>`) = `[VerarbeitungUngeklärt, ZustellungUngewiss]` — die manuell klärbaren Klärungsstati (deckungsgleich mit `ScmEventQueueItem.CanResend`); Hard-Stop-`Wartend` ist bewusst kein Listenmitglied, weil das Merkmal an `NextAttemptUtc == long.MaxValue` hängt und im Abfrageprädikat codiert wird.

### `ScmEventStore` (Service, `src/Softwareschmiede/Application/Services/ScmEventStore.cs`)

- **Neue Methoden:** `GetWorkItemIdsNeedingClarificationAsync(IEnumerable<Guid> workItemIds, CancellationToken ct = default)` → `Task<IReadOnlySet<Guid>>` — `AsNoTracking`-Abfrage auf `db.ScmIncomingEvents`: `ids.Contains(WorkItemId) && (NeedsManualClarification.Contains(Status) || (Status == Wartend && NextAttemptUtc == long.MaxValue))`, `Distinct`-Projektion auf `WorkItemId`, als `HashSet` zurück. Leere Id-Menge → leere Menge ohne DB-Zugriff (Muster `GetOpenTodoCountsAsync`). Vorhandene Indizes `(WorkItemId, Sequence)` und `(Status, NextAttemptUtc)` decken die Abfrage.

### `ActiveWorkItemPanelItem` (ViewModel, `src/Softwareschmiede.App/ViewModels/ActiveWorkItemPanelItem.cs`)

- **Neue Eigenschaften:** `Priority` (`ActiveWorkItemPriority`, init) — sortierbarer Rang der Kachel; Default `Other` (kein gesetzter Rang sortiert nie vor laufenden/klärungsbedürftigen Aufgaben).

### `MainWindowViewModel` (ViewModel, `src/Softwareschmiede.App/ViewModels/MainWindowViewModel.cs`)

- **Neue Abhängigkeit:** Konstruktorparameter `ScmEventStore scmEventStore` + privates Feld (Muster `TodoService`); DI liefert die scoped Registrierung (`App.xaml.cs:234`) in die transient aufgelöste VM — gleiche Konstellation wie `TodoService`.
- **Geänderte Methoden:** `RefreshActiveWorkItemsAsync` — nach `GetOpenTodoCountsAsync` zusätzlich `GetWorkItemIdsNeedingClarificationAsync` aufrufen und die Menge an `MapActiveWorkItemPanelItem` weiterreichen.
- **Geänderte Methoden:** `MapActiveWorkItemPanelItem` — Signatur um `IReadOnlySet<Guid> clarificationNeededIds` erweitern; vor der Konstruktion `liveRunStatus`/`hasScheduledPrompt` einmal bestimmen, Klassifikation via `AiExecutionStatusData.FromWorkItem` + `AiExecutionStatusClassification.Classify` berechnen und `Priority` setzen (`Running` bei `AiExecutionState.Running`, sonst `NeedsClarification` bei enthaltener Id, sonst `Other`); `LiveRunStatus`/`HasScheduledPrompt` der Kachel aus denselben lokalen Werten befüllen.

### `WorkItemListLayout` (statische Layoutklasse, `src/Softwareschmiede.App/ViewModels/WorkItemListLayout.cs`)

- **Geänderte Methoden:** `CreateSortDescriptors` — in `Repository` (nach `RepositoryGroupName`), `Ai` (nach `AiGroupName`), `Kind` (nach `KindSortOrder`) und `Date` (führend) jeweils `new SortDescription(nameof(ActiveWorkItemPanelItem.Priority), ListSortDirection.Ascending)` einfügen; `SortTimestamp`/`Title`/`Id` bleiben nachgelagerte Tie-Breaker. XML-Doku um die Staffelregel ergänzen.

### `ScmEventOrchestrator` (Service, `src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs`)

- **Geänderte Methoden:** `MutateAndDispatchAsync` (504–531) — Rückgabetyp `Task` → `Task<bool>` (Mutationsergebnis nach außen geben; `false` bei Guard-Ablehnung vor `SaveChangesAsync`/`DispatchCoreAsync`).
- **Geänderte Methoden:** `ResendAsync` (450–464) — Rückgabetyp `Task` → `Task<bool>` (Ergebnis von `MutateAndDispatchAsync` durchreichen). `RetryAsync`/`ConfirmReadyAsync` bleiben `Task` und ignorieren den Rückgabewert.
- **Konditional (abhängig vom Befund, Offene Punkte #3):** `ReconcileAttemptAsync` (646–656) und `ReconcilePreparationAttemptAsync` (1085–1095) — Timeout-Zweig bei lebender, korrelierter Session unterdrücken; Reason-Texte an die differenzierten Ursachen anpassen (Timeout vs. fehlende/verwaiste Sitzung).

### `ScmEventQueueViewModel` (ViewModel, `src/Softwareschmiede.App/ViewModels/ScmEventQueueViewModel.cs`)

- **Geänderte Methoden:** `ResendAsync` (320–326) — Rückgabewert des Orchestrators auswerten; bei `false` `Message` setzen, die die veränderte Voraussetzung erklärt („Der Neuversand wurde nicht ausgeführt — der Versuchszustand hat sich geändert. Bitte erneut prüfen.").

### Test-/Page-Object- und Fixture-Anpassungen

- `MenuView` (`src/Softwareschmiede.Tests/E2E/Views/MenuView.cs`): neue Hilfsmethode `GetActiveWorkItemTitlesInOrder()` — Titel der `WorkItemNavigate:*`-Elemente in UIA-Baumreihenfolge (flache Liste); neue Hilfsmethode `GetWorkItemTitlesInGroupOrder(string groupName)` — Titel innerhalb eines `WorkItemsGroup:{name}`-GroupItems in Baumreihenfolge.
- `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (`src/Softwareschmiede.Tests/E2E/E2E_WorkItemsListModes.cs`): Erweiterung in derselben konsolidierten Methode — DB-Seeding zusätzlicher aktiver Aufgaben (>20 gesamt) inkl. einer Aufgabe mit altem `CreatedAt` (ehemals jenseits Platz 20), einer Aufgabe mit `ScmIncomingEvent` im Status `VerarbeitungUngeklärt` und einer Aufgabe mit frischem Lauf (`ActiveRunId` + `LastHeartbeatUtc` jetzt, `RunStatus`/`ExecutionStatus` aktiv); Assertions: Sichtbarkeit der ältesten Aufgabe (Unbegrenztheit), Staffel-Ordnung flach und innerhalb einer Gruppe, Fußzeilen-Zähler >20.
- `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (`src/Softwareschmiede.Tests/E2E/E2E_ScmEvents.cs`): Erweiterung in derselben konsolidierten Methode — neuer Assertion-Block im `ZustellungUngewiss`-Resend-Abschnitt (~Zeilen 265–283), direkt nach dem abgelehnten Resend (`ConfirmResend(window, false)`): per `fixture.OpenDatabase()` + `ExecuteUpdateAsync` die `DeliveryAttemptId` des Ereignisses auf eine neue GUID setzen (Status bleibt `ZustellungUngewiss`). Fixture-seitige Schreibzugriffe umgehen den App-seitigen `ScmEventChangeNotifier`, sodass der selektierte Queue-Snapshot (`ScmEventQueueItem.AttemptId`) bewusst veraltet bleibt — exakt der produktive Race „Versuchszustand hat sich zwischen Anzeige und Klick geändert". Anschließend `Click(ScmEventResend)` + `ConfirmResend(window, true)` → Guard lehnt ab. Assertions: `WaitContains(window, "ScmEventMessage", …)` zeigt die erklärende Meldung (AutomationId `ScmEventMessage` existiert bereits, `ScmEventQueueView.xaml:134`); DB-Stand unverändert (`Status == ZustellungUngewiss`, `DeliveryAttemptId` = mutierter Wert); `fixture.Prompts().Count` unverändert (kein neuer Versuch). Danach `DeliveryAttemptId` per `ExecuteUpdateAsync` auf den ursprünglichen Wert zurücksetzen und `Click(ScmEventRefresh)` ausführen — der Command-`finally`-Refresh des abgelehnten Resends hat den Snapshot auf den mutierten Wert aktualisiert; erst nach dem erzwungenen Refresh ist Snapshot und DB wieder konsistent, sodass der bestehende Happy-Path-Resend (ab `fixture.Hold("accepted", true)`) unverändert weiterläuft. Zeitfenster: Der Abschnitt ist quiescent (`ignore-next-attempt` aktiv, Completion des unsicheren Versuchs gehalten), ein App-seitiges Refresh zwischen Mutation und Klick ist nicht zu erwarten.
- `MainWindowViewModelTests`/`MainWindowViewModelUpdateTestBase`/`MainWindowViewModelTests_ScheduledPrompt`/`MainWindowViewModelAutoShutdownTests` (`src/Softwareschmiede.Tests/App/ViewModels/`): `new MainWindowViewModel(...)`-Aufrufstellen um den `ScmEventStore`-Parameter ergänzen (`new ScmEventStore(_db, new ScmEventChangeNotifier(), TimeProvider.System)` bzw. `_provider.GetRequiredService<ScmEventStore>()` mit Registrierung `services.AddScoped<ScmEventStore>()` + `services.AddSingleton<ScmEventChangeNotifier>()`).

## Datenbankmigrationen

Keine. Die Klärungs-Abfrage nutzt bestehende Indizes (`ScmIncomingEvents`: `(WorkItemId, Sequence)`, `(Status, NextAttemptUtc)`); keine Schema- oder Datenänderung.

## Validierungsregeln

Keine. Es entstehen keine neuen Benutzereingaben oder externen Schnittstellenfelder; die Rangberechnung arbeitet auf internen Datenbeständen, die Klärungs-Id-Menge kommt aus derselben geladenen Aufgabenmenge.

## Konfigurationsänderungen

Keine. „Unbegrenzt" ist die verbindliche Festlegung, kein einstellbares Limit. Bestehende, unverändert relevante Schlüssel: `AppSettingService.ActiveWorkItemsListModeKey`/`-DashboardKey` (Anzeigemodus), `ScmEventOptions.AcceptanceTimeout`/`CompletionTimeout` (nur relevant, falls der konditionelle Korrelationsfix die Fristsemantik anfasst — dann ohne neuen Schlüssel, siehe Offene Punkte #3/#6).

## Seiteneffekte und Risiken

- **`CliUpdateSafetyService`:** Profitiert automatisch von der unbegrenzten Menge — laufende Aufgaben jenseits Platz 20 blockieren jetzt korrekt Updates (gewollte, positive Nebenwirkung; im ursprünglichen Issue-Text nicht benannt, daher kein eigenes Akzeptanzkriterium — abgesichert durch den neuen Testfall `CheckAsync_ShouldTreatRiskyTaskBeyondFormerLimitAsRisky`).
- **`AutoShutdownOrchestrator`/`StatusSnapshotProjector`:** Korrekte, nicht mehr unterschätzte Zählung — behebt das Auto-Shutdown-Risiko des Issues; kein Codeeingriff nötig.
- **Refresh-Pfad `MainWindowViewModel`:** Eine zusätzliche, indexgedeckte `ScmIncomingEvents`-Abfrage pro Refresh (5-s-Timer + Events) — vernachlässigbar; bei leerer Aufgabenmenge entfällt die Abfrage ganz.
- **Sichtbare Reihenfolge:** Bestehende Sortierreihenfolge ändert sich sichtbar (gewollt); `ListCollectionView`-Sortierung wirkt identisch in Seitenleiste und Dashboard (geteilte Collection, eigene Views).
- **`MainWindowViewModel`-Konstruktorsignatur:** Vier Test-Erzeugungsstellen müssen den `ScmEventStore`-Parameter ergänzen (siehe betroffene Tests).
- **Nicht-virtualisierte Liste:** Bei unbegrenzter Menge realisiert das `ItemsControl` alle Kacheln — akzeptiertes Risiko (Scope-Ausschluss #7, bestätigt).
- **`ResendAsync`-Rückgabewert:** Signaturänderung `Task` → `Task<bool>` ist für Aufrufer (`ScmEventQueueViewModel`) abwärtskompatibel als Erweiterung; `MutateAndDispatchAsync` ist private Implementierung — kein externer Vertrag bricht.
- **Konditioneller Korrelationsfix:** Ändert bei bestätigtem Befund das Deaktivierungsverhalten von `VerarbeitungUngeklärt` — bestehender Integrationstest `ScmEventDispatchTests_Reconcile.cs:176` (31-min-Timeout → `VerarbeitungUngeklärt`) muss dann semantisch angepasst werden (Timeout bei toter/fehlender Session bleibt flag-würdig).

## Umsetzungsreihenfolge

1. **Kappung entfernen und Quellwahrheit dokumentieren**
   - Voraussetzungen: Keine.
   - Beschreibung: `.Take(20)` aus `WorkItemService.GetActiveWorkItemsAsync` löschen; XML-Doku der Methode und des `IActiveWorkItemsService`-Interface schärfen; `RunningAutomationsCount`-Klassenkommentar um die dokumentierte Kopplung ergänzen. Test `GetActiveWorkItemsAsync_ShouldLimitTo20Results_WhenMoreThan20Exist` umkehren; Regressionstest `CheckAsync_ShouldTreatRiskyTaskBeyondFormerLimitAsRisky` (`CliUpdateSafetyServiceTests`) für den >20-Fall der Update-Sicherheitsprüfung ergänzen.

2. **Klärungsstatusmenge und Abfrage anlegen**
   - Voraussetzungen: Keine (bestehende Domain-/Store-Klassen, Indizes vorhanden).
   - Beschreibung: `ScmIncomingEventStatus.NeedsManualClarification` ergänzen; `ScmEventStore.GetWorkItemIdsNeedingClarificationAsync` implementieren; neue `ScmEventStoreTests` für die Query-Fälle (Klärungsstatus, Hard-Stop-`Wartend`, reguläres `Wartend`, keine Ereignisse, leere Id-Menge) sowie `ScmIncomingEventStatusTests` für die neue Menge.

3. **Prioritätsrang-Datenmodell anlegen**
   - Voraussetzungen: Keine.
   - Beschreibung: Enum `ActiveWorkItemPriority` und init-Property `Priority` auf `ActiveWorkItemPanelItem` anlegen.

4. **Rangbefüllung im `MainWindowViewModel`**
   - Voraussetzungen: Schritte 2 und 3 (`ScmEventStore`-Methode, `Priority`-Property).
   - Beschreibung: `ScmEventStore`-Ctor-Parameter + Feld; `RefreshActiveWorkItemsAsync` lädt Klärungs-Ids; `MapActiveWorkItemPanelItem` berechnet den Rang aus `AiExecutionStatusClassification` + Klärungsmenge. Test-Erzeugungsstellen und neue Mapping-Tests anpassen.

5. **Staffel in den Sortdeskriptoren**
   - Voraussetzungen: Schritt 3 (`Priority`-Property).
   - Beschreibung: `WorkItemListLayout.CreateSortDescriptors` in allen vier Modi um `Priority` Ascending erweitern; `WorkItemsListsViewTests` anpassen und Staffel-Ordnungsfälle ergänzen.

6. **„Neu senden"-Ergebnis sichtbar machen**
   - Voraussetzungen: Keine (unabhängig von Schritten 1–5).
   - Beschreibung: `MutateAndDispatchAsync` → `Task<bool>`; `ResendAsync` → `Task<bool>`; `ScmEventQueueViewModel.ResendAsync` setzt `Message` bei `false`; `ScmEventQueueViewModelTests`-Fall für die sichtbare Ablehnung; E2E-Assertion der Guard-Ablehnung als neuer Block in `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (Details unter „Test-/Page-Object- und Fixture-Anpassungen").

7. **Korrelationsuntersuchung `ScmEventOrchestrator`**
   - Voraussetzungen: Keine.
   - Beschreibung: Befund zum `VerarbeitungUngeklärt`-Fall dokumentieren (Timeout vs. `session is null`/`CliRunId`-Mismatch vs. `CompletionTimeout`-Ablauf bei lebender Session); in der Umsetzungsdoku festhalten, ob und über welchen der drei Pfade die Falschdeklaration plausibel zustande kam.

8. **Konditionaler Korrelationsfix (nur bei bestätigtem Defekt)**
   - Voraussetzungen: Schritt 7 (Befund) und Klärung des offenen Punkts #3.
   - Beschreibung: Korrelationsbedingung in `ReconcileAttemptAsync`/`ReconcilePreparationAttemptAsync` differenzieren (Timeout unterdrückt bei lebender korrelierter Session); Integrationsfälle in `ScmEventDispatchTests_Reconcile` ergänzen/anpassen.

9. **E2E-Erweiterung der konsolidierten Listenmethode**
   - Voraussetzungen: Schritte 1–5 (Umsetzung der Sichtbarkeit und Staffel); `MenuView`-Hilfsmethoden.
   - Beschreibung: `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` um DB-Seeding und Assertions für Unbegrenztheit, Staffel-Ordnung (flach + gruppiert) und Fußzeilen-Zähler >20 erweitern — keine neue Testmethode (Projektregel: FlaUI-E2E konsolidiert).

10. **Verifikation**
    - Voraussetzungen: Schritte 1–9.
    - Beschreibung: `dotnet build Softwareschmiede.slnx -c Debug` (voller Build vor Tests); `dotnet format Softwareschmiede.slnx --verify-no-changes`; reguläre Testlane `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category!=OsInterface"` synchron (nie im Hintergrund) plus `Softwareschmiede.IntegrationTests` und `server/Softwareschmiede.StatusServer.Tests`; OS-interface-Lane nur mit interaktiver Session bzw. Hinweis an den Anwender.

## Tests

### Neue Tests

|| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
||--------------------|------------|-------------------------------------|
|| `GetActiveWorkItemsAsync_ShouldReturnAllResults_WhenMoreThan20Exist` | `WorkItemServiceTests` | >20 aktive Aufgaben → vollständige, sortierte Rückgabe (ersetzt den Limit-Test). |
|| `GetWorkItemIdsNeedingClarificationAsync_*` (Fälle: Klärungsstatus trifft; Hard-Stop-`Wartend` trifft; reguläres `Wartend` nicht; Ereignis anderer Aufgabe nicht; leere Id-Menge → leer ohne Fehler) | `ScmEventStoreTests` (neu, `src/Softwareschmiede.Tests/Application/Services/`) | Die Mengenabfrage liefert exakt die klärungsbedürftigen Aufgaben-Ids. |
|| `NeedsManualClarification_ShouldContainExactlyTheTwoClarificationStatuses` + Klassifikations-/Ausschlussfälle | `ScmIncomingEventStatusTests` | Literalwerte und Vollständigkeit der neuen Statusmenge (Muster der `NonBlocking`/`StartSlotFreeing`-Tests). |
|| `RefreshActiveWorkItemsAsync_ShouldMarkClarificationNeeded_WhenScmEventInClarificationStatus` | `MainWindowViewModelTests` | Aufgabe mit `VerarbeitungUngeklärt`-/`ZustellungUngewiss`-Ereignis → `Priority == NeedsClarification`; ohne Ereignis → `Other`. |
|| `RefreshActiveWorkItemsAsync_ShouldRankRunningBeforeClarification_WhenClassifiedRunning` | `MainWindowViewModelTests` | Aufgabe mit `AiExecutionState.Running`-Klassifikation (frischer Heartbeat/`LiveRunStatus`) und gleichzeitig klärungsbedürftig → `Priority == Running` (laufend hat Vorrang). |
|| `Configure_ShouldOrderByPriorityWithinGroup_AndFlat` | `WorkItemsListsViewTests` | `ListCollectionView` mit Items der drei Ränge → Reihenfolge Running → NeedsClarification → Other je Modus (flach und innerhalb einer Repository-Gruppe), Zeit-Tie-Breaker intakt. |
|| `CountAsync_CountsMoreThan20Running_WhenCandidateSetIsUnbounded` | `RunningAutomationsCountTests` | 25 klassifiziert laufende Kandidaten → Zählung 25 (Regressionssicherung der Zählseite). |
|| `CheckAsync_ShouldTreatRiskyTaskBeyondFormerLimitAsRisky` | `CliUpdateSafetyServiceTests` | >20 aktive Aufgaben; riskanter Lauf (frischer Heartbeat/`RunStatus`) mit altem `CreatedAt`/`LastCliStartUtc` jenseits ehemaliger Position 20 → `RequiresConfirmation`, Titel in `RiskyTasks` — Regressionssicherung der ererbten Kappung (Nebenbefund der Gegenprüfung; bewusst ohne eigenes Akzeptanzkriterium). |
|| `ResendCommand_WhenAttemptNoLongerMatches_ShowsExplainingMessage` | `ScmEventQueueViewModelTests` | `ResendAsync` mit veraltetem `AttemptId` → sichtbare `Message`, kein Statuswechsel. |
|| E2E-Block „Resend-Guard-Ablehnung" (keine neue Methode — Assertion-Block in `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline`) | `ScmEventsE2ETests` (`E2E_ScmEvents.cs`) | Fixture-seitige `DeliveryAttemptId`-Mutation zwischen Queue-Snapshot und bestätigtem Resend → Guard lehnt ab → `ScmEventMessage` sichtbar, `Status`/`DeliveryAttemptId`/`Prompts()` unverändert; danach Rücksetzung + `ScmEventRefresh` → bestehender Happy-Path-Resend unverändert. |
|| (konditional) `Reconcile_AliveCorrelatedSession_PastCompletionTimeout_StaysInBearbeitung` / `..._NoSession_MarksVerarbeitungUngeklärt` | `ScmEventDispatchTests_Reconcile` (Integration) | Timeout bei lebender korrelierter Session deklariert nicht unklar; fehlende/tote/inkorrelierte Session bleibt flag-würdig. |
|| `GetActiveWorkItemTitlesInOrder`, `GetWorkItemTitlesInGroupOrder` | `MenuView` (E2E-Page-Object-Hilfsmethode) | Liefert Kachel-Titel in sichtbarer Baumreihenfolge (flach bzw. je Gruppe) für Ordnungs-Assertions. |

### Betroffene bestehende Tests

|| Test / Testklasse | Grund der Anpassung |
||-------------------|---------------------|
|| `GetActiveWorkItemsAsync_ShouldLimitTo20Results_WhenMoreThan20Exist` (`WorkItemServiceTests`) | Die zu entfernende Kappung wird festgeschrieben — Test umkehren (25 angelegt → 25 erwartet). |
|| `Configure_ShouldApplyGroupingAndSorting_WhenModeIsDate/Repository/Ai/Kind` (`WorkItemsListsViewTests`) | Deskriptor-Sätze enthalten jetzt zusätzlich das `Priority`-Kriterium. |
|| `Configure_ShouldSortWithinGroupBySortTimestampDesc` (`WorkItemsListsViewTests`) | Testkandidaten ohne `Priority`-Setzung bleiben in `Other` — Erwartung ggf. um Staffel-Kontext ergänzen. |
|| `MainWindowViewModelTests`, `MainWindowViewModelUpdateTestBase`, `MainWindowViewModelTests_ScheduledPrompt`, `MainWindowViewModelAutoShutdownTests` | `MainWindowViewModel`-Konstruktor erhält den `ScmEventStore`-Parameter; Test-Basen registrieren `ScmEventStore`/`ScmEventChangeNotifier`. |
|| `ScmEventDispatchTests_Reconcile` (Zeile ~176, 31-min-Timeout-Fall) | Nur bei bestätigtem Korrelationsfix: Timeout bei lebender korrelierter Session ändert die Erwartung; Timeout bei toter/fehlender Session bleibt `VerarbeitungUngeklärt`. |

### E2E-Tests (primärer Funktionsnachweis)

Die Änderung ist ein direkter Benutzerfluss (sichtbare Liste, Reihenfolge, Zähler; sichtbare Rückmeldung in der SCM-Queue) und wird in den **bestehenden konsolidierten FlaUI-Methoden** `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (Liste/Staffel/Zähler) und `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (Resend-Guard-Ablehnung) abgedeckt — keine neue Methode (Projektregel: FlaUI-E2E auf minimale Methodenzahl konsolidieren, Laufzeit ist die Randbedingung; Abdeckung darf nicht sinken).

|| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
||-----------|----------|------------------------|-------------------------------|-------------------|
|| Pflicht | Unbegrenzte Liste: >20 aktive Aufgaben via `OpenTestDbContext` seeden (eine mit altem `CreatedAt` jenseits ehemaliger Position 20) → Seitenleiste zeigt die älteste Aufgabe (`WorkItemNavigate:{titel}`); Dashboard zeigt sie ebenfalls | `E2E_WorkItemsListModes.cs` (Erweiterung von `WorkItemsList_CompactTileSymbolAndModeswitch_E2E`) | Liste zeigt alle aktiven Aufgaben ohne Mengenlimit | Nur über die echte App ist nachweisbar, dass die UI tatsächlich alle Einträge rendert und die Ansicht nicht weiter kappt. |
|| Pflicht | Prioritätsstaffel flach: je eine Aufgabe mit frischem Lauf-Heartbeat (`Running`), mit `VerarbeitungUngeklärt`-Ereignis (`NeedsClarification`) und eine normale → in `Date`-Modus sichtbare Reihenfolge Running → Klärung → Rest über `GetActiveWorkItemTitlesInOrder` | `E2E_WorkItemsListModes.cs` (dieselbe Methode) | Staffel „laufend → klärungsbedürftig → Rest" in der flachen Liste | Sortierkette Deskriptor → `ListCollectionView` → gerenderte Baumreihenfolge ist nur E2E vollständig nachweisbar. |
|| Pflicht | Prioritätsstaffel gruppiert: dieselben Aufgaben in einer gemeinsamen Repository-Gruppe → im `Repository`-Modus innerhalb von `WorkItemsGroup:{repo}` dieselbe Staffel-Ordnung über `GetWorkItemTitlesInGroupOrder` | `E2E_WorkItemsListModes.cs` (dieselbe Methode) | Anwender-Vorgabe „zuerst innerhalb ihrer Gruppe" | Die Gruppen-Sortierkombination ist modusabhängig und nur an der echten View verifizierbar. |
|| Pflicht | Fußzeilen-Zähler >20: >20 Aufgaben mit frischem Lauf-Heartbeat → `AutoShutdownRunningCount` zeigt „{n} laufende Automatisierung(en)" mit n > 20 | `E2E_WorkItemsListModes.cs` (dieselbe Methode) | Fußzeilen-Zählung ohne Unterzählung | Der Zählerwert entsteht aus Collection+Klassifikation in der laufenden App; Unit-Tests decken die Teile, nicht das sichtbare Ergebnis. |
|| Pflicht | „Neu senden" bei verändertem Versuchszustand: Queue-Snapshot trägt die alte `DeliveryAttemptId`; die Fixture mutiert `DeliveryAttemptId` per `ExecuteUpdateAsync` (`fixture.OpenDatabase()`, umgeht den App-seitigen `ScmEventChangeNotifier`) → bestätigter Resend → Guard lehnt ab → `ScmEventMessage` zeigt „Der Neuversand wurde nicht ausgeführt — der Versuchszustand hat sich geändert. Bitte erneut prüfen."; `Status`/`DeliveryAttemptId` und `Prompts()`-Zahl unverändert; danach `DeliveryAttemptId`-Rücksetzung + `ScmEventRefresh` → bestehender Happy-Path-Resend läuft unverändert weiter | `E2E_ScmEvents.cs` (Erweiterung von `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline`, ~Zeilen 265–283) | „Neu senden" liefert sichtbares Ergebnis statt stiller Nullwirkung (Ablehnungspfad) | Der Ablehnungspfad entsteht nur aus der Divergenz von Anzeige-Snapshot und DB-Stand an der echten UI; der Unit-Test deckt das `Message`-Setting des ViewModels, nicht den über die UI ausgelösten Guard samt sichtbarer Meldung und fehlender Zustellwirkung. |
|| Optional (bei Korrelationsfix) | Lebende korrelierte Session + abgelaufener `CompletionTimeout` → Ereignis bleibt `InBearbeitung` statt `VerarbeitungUngeklärt` | `ScmEventsE2ETests` (`E2E_ScmEvents.cs`) — nur falls der Fix umgesetzt wird und der Fixture-Pfad den Fall abbilden kann; sonst Integrationsnachweis | Laufende Verarbeitung wird nicht fälschlich als unklar deklariert | E2E nur falls im Fixture realisierbar; primärer Nachweis über `ScmEventDispatchTests_Reconcile`. |

Bestehende E2E-Tests müssen angepasst werden:

|| Test / Testklasse | Grund der Anpassung |
||-------------------|---------------------|
|| `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (`E2E_WorkItemsListModes.cs`) | Erweiterung derselben konsolidierten Methode (Seeding + Assertions oben); bestehende Kachel-/Modus-Assertions bleiben unverändert gültig. |
|| `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (`E2E_ScmEvents.cs`) | Erweiterung derselben konsolidierten Methode um den Guard-Ablehnungs-Block im `ZustellungUngewiss`-Resend-Abschnitt (Mutation → abgelehnter Resend → `ScmEventMessage`-/DB-/Prompt-Assertions → Rücksetzung + `ScmEventRefresh`); bestehende Resend-Happy-Path-Assertions bleiben unverändert gültig. |
|| `MenuView` (`E2E/Views/MenuView.cs`) | Neue Ordnungs-Hilfsmethoden `GetActiveWorkItemTitlesInOrder`/`GetWorkItemTitlesInGroupOrder`. |

Hinweis zur Ausführung: In dieser Sandbox `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` setzen und `dotnet test` niemals im Hintergrund ausführen; die OS-interface-Lane benötigt eine interaktive Desktop-Session (Ausgangszustand unbekannt, siehe `inventory/tests.md`).

## Akzeptanzszenarien

|| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
||---|----------|----------|------------------|----------|-------------------|----------|
|| 1 | Happy Path: Unbegrenzte Liste + Staffel | Massenanlage weiterer aktiver Aufgaben (>20) durch laufende Automatisierung; Anwender öffnet Seitenleiste/Dashboard | >20 `WorkItems` in `Gestartet`/`Wartend`; eine mit `VerarbeitungUngeklärt`-Ereignis, eine mit laufender CLI (frischer Heartbeat) | `RefreshActiveWorkItemsAsync` lädt unbegrenzte Menge; Klärungs-Ids werden abgefragt; `ReplaceAll` + `ListCollectionView` sortiert | Seitenleiste und Dashboard zeigen **alle** Aufgaben; Reihenfolge je Gruppe/flach: laufend → klärungsbedürftig → Rest; kein Eintrag verschwindet | E2E in `WorkItemsList_CompactTileSymbolAndModeswitch_E2E`; Unit `WorkItemServiceTests`, `WorkItemsListsViewTests` |
|| 2 | Zählung ohne Unterzählung | 5-s-Timer/`RunningCountChanged`-Refresh; Auto-Shutdown-Auswertung | >20 aktive Aufgaben, davon >20 fachlich laufend | Fußzeilen-Zähler und `RunningAutomationsCount.CountAsync` klassifizieren die volle Menge | Fußzeile zeigt n > 20; Auto-Shutdown armiert nicht trotz laufender Verarbeitung | E2E-Fußzeilen-Assertion; Unit `RunningAutomationsCountTests` |
|| 3 | Klärungsbedürftige Aufgabe auffindbar und klärbar | Aufgabe erhält `VerarbeitungUngeklärt`/`ZustellungUngewiss`-Ereignis | Aufgabe aktiv, Ereignis im Klärungsstatus, kein laufender Run | Nächster Refresh (≤5 s Timer oder Ereignis) markiert `NeedsClarification`; Anwender öffnet Queue und wählt „Neu senden"/„Abbrechen"/„Erneut prüfen" | Aufgabe steht in der Liste vor dem Rest; nach manueller Klärung verschwindet die Staffelstellung beim nächsten Refresh (Wiederaufnahmeweg: Ereignis verlässt den Klärungsstatus) | Unit `MainWindowViewModelTests` + `ScmEventStoreTests`; Queue-Aktionen bestehen |
|| 4 | „Neu senden" zeigt Ergebnis statt Nullwirkung | Anwender klickt „Neu senden" an einem Ereignis, dessen `DeliveryAttemptId`/Status sich seit Anzeige geändert hat | Queue-Eintrag veraltet (Snapshot), Ereignis im DB-Stand nicht mehr resendbar | Confirm-Dialog → `ResendAsync` → Guard lehnt ab → `false` | Verständliche `Message` in der Queue („Versuchszustand hat sich geändert. Bitte erneut prüfen."), keine stille Aktion | Unit `ScmEventQueueViewModelTests`; E2E-Assertion in `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (`E2E_ScmEvents.cs`) |
|| 5 | `VerarbeitungUngeklärt`-Befund | Untersuchung des beobachteten Falls (Aufgabe aktiv, Ereignis unklar) | Ereignis `InBearbeitung`/`Zugestellt`, `AcceptedUtc` >30 min alt oder Session ohne korrelierbare Run-Id | Befund dokumentiert: welcher der drei Pfade (CompletionTimeout bei lebender Session / `session is null` / `CliRunId`-Mismatch) die Falschdeklaration auslöste | Dokumentierter Befund; bei Defekt: Fix verhindert `VerarbeitungUngeklärt` bei lebender korrelierter Session, Reason-Texte passen zur Ursache | Umsetzungsdoku; konditional Integrationsfälle `ScmEventDispatchTests_Reconcile` |
|| 6 | Fehlende Voraussetzung: Aufgabe ohne SCM-Ereignisse / ohne laufenden Run | Regulärer Refresh | Keine `ScmIncomingEvents`, kein `ActiveRunId` | Klärungsabfrage liefert leere Menge; Klassifikation ≠ `Running` | Aufgabe landet in `Other`-Staffel; kein Fehler, kein leeres Element | Unit `ScmEventStoreTests`, `MainWindowViewModelTests` |

## Offene Punkte

**Alle Punkte entschieden:** Der Anwender hat am 2026-11-29 per Issue-Kommentar („Empfehlungen ok") sämtliche Empfehlungen bestätigt. Umsetzung erfolgt jeweils wie in der Empfehlung beschrieben.

|| # | Offener Punkt | Entscheidung (Empfehlung übernommen) |
||---|---------------|----------------------|
|| 1 | Menge „klärungsbedürftig": nur `VerarbeitungUngeklärt`/`ZustellungUngewiss` (`CanResend`-Menge) oder zusätzlich `Wartend` mit `NextAttemptUtc == long.MaxValue` (Hard-Stop: Auth-/Berechtigungs-/Konfigurationsfehler, bewegt sich ohne Benutzereingriff nicht weiter)? | Erweiterte Menge: `CanResend`-Stati **plus** Hard-Stop-`Wartend` — fachlich ist alles „klärungsbedürftig", das nur durch Benutzereingriff weitergeht; der Plan implementiert diese Variante (`NeedsManualClarification`-Menge + `Wartend`-Hard-Stop-Prädikat). Bei abweichender Entscheidung entfällt nur der `Wartend`-Zweig der Abfrage. |
|| 2 | Sichtbarkeit des Klärungsbedarfs: genügt die Priorisierung, oder soll die Kachel ihn zusätzlich markieren (Badge/Queue-Verweis)? | Kein neuer Kachel-Indikator (Scope-Ausschluss #6, bestätigt): Die Anwender-Vorgabe nennt nur die Sortierung; die Staffelposition ist die Sichtbarmachung. |
|| 3 | Korrelationsbefund → Fixumfang: ist `VerarbeitungUngeklärt` bei laufender Aufgabe ein Defekt — und falls ja, Fix in diesem Issue oder Folge-Issue? | Fix in diesem Issue, wenn der Befund den Timeout-Pfad bei lebender korrelierter Session bestätigt (plausibelster Pfad: `CompletionTimeout` 30 min < reale Verarbeitungsdauer). Minimalansatz: Timeout-Zweig nur bei fehlender/toter/inkorrelierter Session wirksam; `CliRunId`-Mismatch und `session is null` bleiben flag-würdig (legitime Korrelationsverluste). |
|| 4 | Fehlschlag „Neu senden"/„Abbrechen": verständlichere/persistierte Fehlermeldung, und ist der Fehlschlag Teil der Korrelationsuntersuchung? | Ja, in diesem Issue (kleiner, verifizierter Fix): `ResendAsync` liefert `bool`; das ViewModel zeigt bei `false` eine `Message`. Die vom Anwender vermuteten Meldungen („keine Aufgabe"/„kein lokaler Klon") entsprechen dem heilsamen Pfad — nach dem Resend landet das Ereignis mit begründetem `Reason` in `Wartend`/`VerarbeitungUngeklärt` und ist damit erklärt; die stille Nullwirkung selbst war die Lücke. |
|| 5 | Performance unbegrenzter Liste: ab welcher Aufgabenzahl wird die Kachelliste (kein virtualisierendes `ItemsPanel`) zum UI-Problem — Teil dieses Issues oder Follow-up? | Follow-up (Scope-Ausschluss #7, bestätigt): Das E2E-Seeding >20 zeigt das Rendering bei realistischen Mengen; eine Virtualisierungs-Umstellung ist ein eigenes UI-Thema (Layout, Gruppenheader, UIA-Anker) und würde den Fixumfang unnötig aufblähen. |
|| 6 | Falls der Korrelationsfix einen längeren/anderen Timeout braucht: neuer `scm.*`-Schlüssel oder bestehende Option? | Kein neuer Schlüssel: Entweder `ScmEventOptions.CompletionTimeout`-Semantik nutzen (Timeout nur bei toter/inkorrelierter Session) oder Heartbeat-Schwelle `WorkItemRecoveryService.HeartbeatTimeoutMinutes` (5 min) als „Verarbeitung läuft"-Nachweis — Entscheidung nach Befund aus Schritt 7. |
