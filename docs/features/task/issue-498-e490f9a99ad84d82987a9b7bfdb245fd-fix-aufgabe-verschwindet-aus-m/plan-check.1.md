# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan lückenhaft

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Seitenleiste und Dashboard zeigen **alle** aktiven/wartenden Aufgaben ohne Mengenlimit | Schritt 1: `.Take(20)` aus `WorkItemService.GetActiveWorkItemsAsync` entfernen; XML-Doku und `IActiveWorkItemsService`-Kommentar als gemeinsame unbegrenzte Quelle schärfen | Unit `GetActiveWorkItemsAsync_ShouldReturnAllResults_WhenMoreThan20Exist`; E2E-Assertion „älteste Aufgabe sichtbar" (Menü + Dashboard) in `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` | Abgedeckt |
| Prioritätsstaffel in allen vier `WorkItemListMode`-Modi innerhalb der Gruppe: laufend → klärungsbedürftig → Rest; Tie-Breaker `SortTimestamp` desc → `Title` → `Id` | Schritte 3–5: Enum `ActiveWorkItemPriority`, `Priority`-Property auf `ActiveWorkItemPanelItem`, Rangbefüllung in `MapActiveWorkItemPanelItem`, `Priority` Ascending in `CreateSortDescriptors` (nach Gruppenkriterium bzw. führend im `Date`-Modus) | `WorkItemsListsViewTests` (Staffel flach + in Gruppe, alle Modi), `MainWindowViewModelTests` (Mapping Running/NeedsClarification/Other); E2E flach + gruppiert | Abgedeckt |
| Fußzeilen-Zähler und Auto-Shutdown zählen alle fachlich laufenden Automatisierungen (keine Unterzählung) | Automatische Wirkung der Kappungs-Entfernung; dokumentierte Kopplung (`IActiveWorkItemsService`-/ `RunningAutomationsCount`-Doku), keine zweite Abfrage | `RunningAutomationsCountTests`: `CountAsync_CountsMoreThan20Running_WhenCandidateSetIsUnbounded`; E2E-Fußzeilen-Assertion `AutoShutdownRunningCount` mit n > 20 | Abgedeckt |
| Klärungsbedürftige Aufgaben in der Liste vor dem Rest auffindbar | Schritt 2: `ScmIncomingEventStatus.NeedsManualClarification` (`VerarbeitungUngeklärt`, `ZustellungUngewiss`) + Hard-Stop-`Wartend` (`NextAttemptUtc == long.MaxValue`) im Abfrageprädikat; `ScmEventStore.GetWorkItemIdsNeedingClarificationAsync` | `ScmEventStoreTests` (alle Query-Fälle inkl. leerer Id-Menge), `ScmIncomingEventStatusTests`, `MainWindowViewModelTests`, E2E-Staffel | Abgedeckt |
| Untersuchung `VerarbeitungUngeklärt`-Korrelationsverdacht im `ScmEventOrchestrator` | Schritt 7: dokumentierter Befund der drei Falschdeklarationspfade; Schritt 8: konditionaler Fix (Timeout-Zweig bei lebender korrelierter Session unterdrücken) — entschieden: Fix in diesem Issue bei bestätigtem Befund | Umsetzungsdoku; konditional neue Integrationsfälle `ScmEventDispatchTests_Reconcile`; bestehender 31-min-Testfall (Zeile ~176) als anzupassend benannt | Abgedeckt |
| „Neu senden" liefert sichtbares Ergebnis statt stiller Nullwirkung (entschiedener Scope aus Offenem Punkt #4) | Schritt 6: `MutateAndDispatchAsync`/`ResendAsync` → `Task<bool>`; `ScmEventQueueViewModel.ResendAsync` setzt erklärende `Message` bei `false` | Nur Unit `ResendCommand_WhenAttemptNoLongerMatches_ShowsExplainingMessage` (`ScmEventQueueViewModelTests`) — **kein E2E für den über die UI ausgelösten und beobachtbaren Fehlerfall, keine Begründung im Plan** | Lücke |
| Umgang mit fehlenden Objekten (Aufgabe ohne Run/ohne SCM-Ereignisse → `Other`-Staffel; klärbares Ereignis bleibt manuell; Aufgabe jenseits Platz 20 existiert bereits) | Scope-Klärung vollständig gefüllt; Akzeptanzszenario 6 bildet den Fall explizit ab | `ScmEventStoreTests` (keine Ereignisse, leere Id-Menge), `MainWindowViewModelTests` (`Other`) | Abgedeckt |

## Fehlende oder unvollständige Testanforderungen

- [ ] **E2E-Nachweis für den sichtbaren Fehlerfall „Neu senden ohne Ausführung" (Akzeptanzszenario 4).** Die neue `Message` bei Guard-Ablehnung (`DeliveryAttemptId`/Status zwischen Queue-Snapshot und Klick verändert) ist ein über die UI auslösbarer und beobachtbarer Fehlerfall eines geänderten Benutzerflusses; der Plan sieht ausschließlich einen Unit-Test vor und begründet die fehlende E2E-Abdeckung nicht. Nachrüstung entweder als Assertion in der konsolidierten FlaUI-Methode von `E2E_ScmEvents` (Page-Object-Fixture kann den DB-Stand zwischen Auswahl und Klick mutieren, sodass der Guard greift) oder als dokumentierte, nachvollziehbare Begründung, warum der Unit-Nachweis hier ausreicht (z. B. nicht deterministisch seedbares Race-Fenster, Abdeckung des identischen `Message`-Bindungspfads durch bestehende Queue-Fehlerfälle).

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Unbegrenzte Liste: >20 aktive Aufgaben, älteste Aufgabe sichtbar in Seitenleiste **und** Dashboard | Erweiterung der konsolidierten Methode `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (Seeding via `OpenTestDbContext`, Assertion `WorkItemNavigate:{titel}`) | Abgedeckt |
| Prioritätsstaffel flach (`Date`-Modus): Running → NeedsClarification → Other in sichtbarer Baumreihenfolge | Dieselbe Methode; neue Page-Object-Hilfsmethode `MenuView.GetActiveWorkItemTitlesInOrder()` | Abgedeckt |
| Prioritätsstaffel innerhalb einer Repository-Gruppe (`WorkItemsGroup:{repo}`) | Dieselbe Methode; neue Hilfsmethode `GetWorkItemTitlesInGroupOrder(string)` | Abgedeckt |
| Fußzeilen-Zähler >20 (`AutoShutdownRunningCount`) | Dieselbe Methode | Abgedeckt |
| Staffel in den Modi `Ai` und `Kind` | Kein E2E; Unit-Abdeckung aller vier Deskriptor-Sätze in `WorkItemsListsViewTests` | Nicht erforderlich mit Begründung: Die `ListCollectionView`-Deskriptor-Logik ist modusübergreifend identisch; die gruppierte Staffel ist E2E an einer Gruppe nachgewiesen, die restlichen Modi sind Deskriptor-Varianten desselben Mechanismus. FlaUI-Konsolidierungsregel (Laufzeit ist Randbedingung) spricht gegen Vervierfachung. |
| „Neu senden" zeigt erklärende `Message` bei Guard-Ablehnung | Keiner geplant | Lücke (siehe oben) |
| Konditionaler Korrelationsfix: lebende korrelierte Session + abgelaufener `CompletionTimeout` → kein `VerarbeitungUngeklärt` | Optional in `ScmEventsE2ETests`, nur falls Fixture den Fall abbilden kann; primärer Nachweis über `ScmEventDispatchTests_Reconcile` | Abgedeckt (konditional, mit im Plan benannter Einschränkung und Ersatznachweis) |

## Fehlende oder unvollständige Planbestandteile

- Keine weiteren. Scope-Klärung ist vollständig (Verarbeitungseinheit, auslösende Ereignisse, erwartete Wirkung, Umgang mit fehlenden Objekten); alle acht Scope-Ausschlüsse tragen Begründung und Status (`bestätigt`); Akzeptanzszenarien enthalten einen vollständigen Happy Path (Szenario 1: Auslöser → Ausgangszustand → Schritte → sichtbare Wirkung → Nachweis) sowie den Fall fehlender Objekte (Szenario 6); Wartesituationen und Wiederaufnahmewege (5-s-Timer, `RunningCountChanged`/`RunDataChanged`, Wirksamkeit manueller Klärung beim nächsten Tick) sind in den Programmabläufen definiert; die Umsetzungsreihenfolge enthält ausführbare Schritte mit Voraussetzungen; Seiteneffekte und Risiken sind benannt (u. a. `CliUpdateSafetyService`-Nebenwirkung, `MainWindowViewModel`-Konstruktorsignatur, nicht-virtualisierte Liste, konditionaler Test-Eingriff `ScmEventDispatchTests_Reconcile:176`).

## Hinweise

- Kosmetische Inkonsistenz: In den Offenen Punkten #2 und #5 werden die Scope-Ausschlüsse #6/#7 noch als „offen" referenziert, während die Ausschluss-Tabelle sie korrekt als „bestätigt (2026-11-29, Anwender: „Empfehlungen ok")" führt — kein inhaltlicher Konflikt (die Entscheidungen selbst sind eindeutig), aber im Plan nachziehbar.
- `CliUpdateSafetyService.CheckAsync` profitiert automatisch von der Unbegrenztheit; die Inventory benennt den >20-Fall dort explizit als nicht abgedeckt. Kein Akzeptanzkriterium und keine Pflicht, aber ein Testfall (`CheckAsync` mit >20 aktiven Aufgaben, riskanter Lauf jenseits ehemaliger Position 20) wäre eine günstige Regressionssicherung.
- Der Resend-**Happy Path** ist bereits E2E-abgedeckt (`E2E_ScmEvents.cs:265–283`: Confirm → neue `DeliveryAttemptId` → `Verarbeitet`); die Lücke betrifft ausschließlich den neuen Ablehnungspfad mit sichtbarer `Message`.
- `MutateAndDispatchAsync` ist `private`; `ResendAsync` hat genau einen Aufrufer (`ScmEventQueueViewModel.cs:325`) — die Signaturänderung `Task` → `Task<bool>` ist damit risikoarm, wie im Plan benannt.
