# Tasks: Aktive-Aufgaben-Liste unbegrenzt mit Priorisierung — stilles `Take(20)` blendet Aufgaben aus und unterzählt laufende Automatisierungen

|| # | Bereich | Aufgabe | Status | Testnachweis |
||---|---------|---------|--------|--------------|
|| 1 | Logik | `.Take(20)` aus `WorkItemService.GetActiveWorkItemsAsync` entfernen und XML-Doku auf „unbegrenzt, gemeinsame Quelle für Anzeige und Zählung" schärfen | Offen | — |
|| 2 | Logik | `IActiveWorkItemsService`-Interface-Doku und `RunningAutomationsCount`-Klassenkommentar auf die gemeinsame unbegrenzte Quelle schärfen | Offen | — |
|| 3 | Datenmodell | `ScmIncomingEventStatus.NeedsManualClarification`-Menge (`VerarbeitungUngeklärt`, `ZustellungUngewiss`) ergänzen | Offen | — |
|| 4 | Logik | `ScmEventStore.GetWorkItemIdsNeedingClarificationAsync(IEnumerable<Guid>, ct)` implementieren (Klärungsstati + Hard-Stop-`Wartend` mit `NextAttemptUtc == long.MaxValue`, leere Menge ohne DB-Zugriff) | Offen | — |
|| 5 | UI/ViewModel | Enum `ActiveWorkItemPriority` (`Running`/`NeedsClarification`/`Other`) in `Softwareschmiede.App/ViewModels` anlegen | Offen | — |
|| 6 | UI/ViewModel | `ActiveWorkItemPanelItem.Priority`-Property (init) ergänzen | Offen | — |
|| 7 | UI/ViewModel | `MainWindowViewModel`: `ScmEventStore`-Konstruktorparameter und Feld ergänzen | Offen | — |
|| 8 | UI/ViewModel | `RefreshActiveWorkItemsAsync`: Klärungs-Ids laden und an `MapActiveWorkItemPanelItem` weiterreichen | Offen | — |
|| 9 | UI/ViewModel | `MapActiveWorkItemPanelItem`: Rang aus `AiExecutionStatusData.FromWorkItem` + `Classify == Running` und Klärungsmenge berechnen; `Priority` setzen | Offen | — |
|| 10 | UI | `WorkItemListLayout.CreateSortDescriptors`: `Priority` Ascending nach den Gruppenkriterien (bzw. führend im `Date`-Modus) in allen vier Modi einfügen; XML-Doku ergänzen | Offen | — |
|| 11 | Logik | `ScmEventOrchestrator.MutateAndDispatchAsync` Rückgabetyp `Task` → `Task<bool>` (Mutationsergebnis weiterreichen) | Offen | — |
|| 12 | Logik | `ScmEventOrchestrator.ResendAsync` Rückgabetyp `Task` → `Task<bool>` | Offen | — |
|| 13 | UI/ViewModel | `ScmEventQueueViewModel.ResendAsync`: bei `false` verständliche `Message` setzen | Offen | — |
|| 14 | Untersuchung | `VerarbeitungUngeklärt`-Korrelationsverdacht: Befund dokumentieren (`CompletionTimeout` bei lebender Session / `session is null` / `CliRunId`-Mismatch) inkl. berichtetem „Neu senden"-/„Abbrechen"-Fehlschlag | Offen | — |
|| 15 | Logik (konditional) | Korrelationsfix in `ReconcileAttemptAsync`/`ReconcilePreparationAttemptAsync`: Timeout-Zweig bei lebender korrelierter Session unterdrücken, Reason-Texte differenzieren — nur bei bestätigtem Befund aus #14 | Offen | — |
|| 16 | Tests | `WorkItemServiceTests.GetActiveWorkItemsAsync_ShouldLimitTo20Results_WhenMoreThan20Exist` umkehren (>20 → vollständige Rückgabe) | Offen | — |
|| 17 | Tests | Neue `ScmEventStoreTests`: Klärungs-Query-Fälle (Klärungsstatus, Hard-Stop-`Wartend`, reguläres `Wartend`, fremde Aufgabe, leere Id-Menge) | Offen | — |
|| 18 | Tests | `ScmIncomingEventStatusTests`: `NeedsManualClarification`-Vollständigkeit und Ausschlussfälle | Offen | — |
|| 19 | Tests | `MainWindowViewModelTests` u. a. Erzeugungsstellen: `ScmEventStore`-Parameter ergänzen; Registrierung `ScmEventStore`/`ScmEventChangeNotifier` in `MainWindowViewModelUpdateTestBase` | Offen | — |
|| 20 | Tests | `MainWindowViewModelTests`: Klärungs-Flag-Mapping (`NeedsClarification`/`Other`) und Laufend-Vorrang (`Running` vor `NeedsClarification`) | Offen | — |
|| 21 | Tests | `WorkItemsListsViewTests`: Deskriptor-Sätze aller Modi anpassen + Staffel-Ordnungsfall (flach und innerhalb einer Gruppe) | Offen | — |
|| 22 | Tests | `RunningAutomationsCountTests`: >20-Kandidaten-Fall (Zählung unbegrenzt) | Offen | — |
|| 23 | Tests | `ScmEventQueueViewModelTests`: Resend mit veraltetem `AttemptId` → sichtbare `Message`, kein Statuswechsel | Offen | — |
|| 24 | Integrationstests (konditional) | `ScmEventDispatchTests_Reconcile`: Fall „Timeout bei lebender korrelierter Session bleibt `InBearbeitung`" + „fehlende/tote Session → `VerarbeitungUngeklärt`" — nur bei Umsetzung von #15 | Offen | — |
|| 25 | E2E-Tests | `MenuView`: Hilfsmethoden `GetActiveWorkItemTitlesInOrder` und `GetWorkItemTitlesInGroupOrder` ergänzen | Offen | — |
|| 26 | E2E-Tests | `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` erweitern: >20-Seeding (älteste Aufgabe sichtbar), `VerarbeitungUngeklärt`-Ereignis + frischer Lauf (Staffel-Ordnung flach + gruppiert), Fußzeilen-Zähler >20 | Offen | — |
|| 27 | Verifikation | `dotnet build Softwareschmiede.slnx -c Debug`; `dotnet format Softwareschmiede.slnx --verify-no-changes`; reguläre Testlane (`Category!=OsInterface`, mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, synchron) + IntegrationTests + StatusServer.Tests | Offen | — |
