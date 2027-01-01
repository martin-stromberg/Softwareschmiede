# Test-Ergebnisse

## Ergebnis

**Status:** Keine Fehler

## Ausgeführte Läufe

Alle Läufe auf dem Feature-Branch `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-7-auftragsabholung-ereigniskern`, Konfiguration Debug. Wie für diese Sandbox vorgeschrieben wurde `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt.

| Kommando | Ergebnis |
|---|---|
| `dotnet build Softwareschmiede.slnx --no-restore -v:quiet` | erfolgreich, **0 Warnungen, 0 Fehler** |
| `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~ScmWorkOrder\|FullyQualifiedName~ScmEventStoreTests\|FullyQualifiedName~RemoteStatusUrlParserTests" -v:minimal` | **47 erfolgreich, 0 Fehler, 0 übersprungen**, Dauer ca. 3 s |
| `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" -v:minimal` | **3183 erfolgreich, 0 Fehler, 3 übersprungen**, Dauer 3 min 54 s |
| `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 SecretStorage__MasterKey='MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=' dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -v:minimal` | **464 erfolgreich, 0 Fehler, 0 übersprungen**, Dauer 56 s |
| `dotnet format Softwareschmiede.slnx --verify-no-changes --no-restore -v:minimal` | **sauber**, Exitcode 0 ohne Abweichung |

Der erste Integrationslauf ohne `SecretStorage__MasterKey` schlug nur in `RemoteStatusRelayIntegrationTests.ConnectRegisterAndPush_SnapshotIsVisibleOnStatusJson` mit der beabsichtigten produktiven Fail-fast-Konfigurationsanforderung des StatusServers fehl. Diese Suite startet ihren Server bewusst im Production-Modus; mit dem für Produktion erforderlichen Test-Master-Schlüssel war der vollständige Lauf anschließend fehlerfrei. Es handelt sich nicht um einen Befund dieses Schritts.

Die drei Übersprungenen der regulären Lane sind betriebssystembedingte vorhandene Skips, keine Feature-Beeinträchtigung. Die vollständige reguläre Lane wurde vor der letzten rein kommentarbezogenen Präzisierung in `ScmWorkOrderPullService.cs` ausgeführt; danach wurden Build und die gezielte Suite erneut erfolgreich ausgeführt.

## Neue gezielte Testabdeckung

### URL und HTTP-Vertrag

| Szenario | Nachweis |
|---|---|
| Pull-API-Basis erhält Host und Reverse-Proxy-Unterpfad; `ws(s)` wird auf `http(s)` abgebildet | `RemoteStatusUrlParserTests.TryCreateScmWorkOrderApiBaseUrl_PreservesReverseProxyPath` |
| Pending-Abruf nutzt `/api/scm/work-orders/v1/pending`, `maxCount` und Bearer-Relay-Token | `ScmWorkOrderPullClientTests.GetPendingAsync_ShouldUseBearerTokenAndVersionedPath` |
| 409 eines verlorenen Claims wird als Vertragsantwort statt Transportfehler gelesen | `ScmWorkOrderPullClientTests.ClaimAsync_ShouldParseConflictContract_ForLostLeaseRace` |
| Completion serialisiert Instanz, groben Status und Diagnose im Vertrag | `ScmWorkOrderPullClientTests.CompleteAsync_ShouldPostCompletionContract` |
| Release nutzt den owner-gebundenen Unterpfad | `ScmWorkOrderPullClientTests.ReleaseAsync_ShouldPostReleaseContract` |

### Generischer Ereigniskern

| Szenario | Nachweis |
|---|---|
| Push-Eingang erzeugt persistentes `ScmIncomingEvent` und keinen Pull-Checkpoint | `ScmEventStoreTests.AcceptPushedObservationAsync_ShouldCreateCoreEvent_WithoutCheckpoint` |
| Gleiche EventKeys werden dedupliziert | `ScmEventStoreTests.AcceptPushedObservationAsync_ShouldDeduplicateSameEventKey` |
| Nicht triggernde Beobachtungen erzeugen kein Ereignis und keinen Parallelweg | `ScmEventStoreTests.AcceptPushedObservationAsync_ShouldReturnNull_WhenTriggerValidationRejects` |

### Ingestion

| Szenario | Nachweis |
|---|---|
| Server-Viewer (`installation`/`github-app`, `CanWrite=false`) wird auf die lokale Repository-/Konto-Sicht rebasiert, ohne den EventKey zu ändern | `ScmWorkOrderEventIngestionServiceTests.IngestAsync_ShouldRebaseViewerAndCreateCoreEvent_ForLocalRepository` |
| Gültige Beobachtung erzeugt über den vorhandenen Resolver genau eine lokale Aufgabe und ein Kernereignis | derselbe Test |
| Triggerlose Beobachtungen erzeugen weder Aufgabe noch Ereignis und rufen die Referenzauflösung nicht auf | `IngestAsync_ShouldNotCreateTaskOrEvent_WhenTriggerIsMissing` |
| Bekannte EventKeys werden ohne erneute Provider-/Referenzauflösung dedupliziert | `IngestAsync_ShouldDeduplicateExistingCoreEvent_WithoutResolvingAgain` |
| Auslösender Auftrag ohne auflösbare Aufgabe erhält eine providerneutrale `Failed`-Diagnose statt stiller Completion | `IngestAsync_ShouldReportProcessingError_WhenTriggeredTaskCannotBeResolved` |
| Separate-Account-Trigger bleibt frei stehende Bot-Erwähnung | `IngestAsync_ShouldAcceptFreeStandingBotMention_InSeparateAccountMode` |
| Das aufgelöste lokale Account-Modell wird ins gespeicherte Ereignis übernommen | derselbe Test |
| Abweichende Repository-Node-ID trotz gleichem `owner/name` wird nicht übernommen | `IngestAsync_ShouldReturnNotApplicable_WhenRepositoryNodeIdDiffers` |
| Unbekanntes lokales Repository wird als `NotApplicable` freigegeben | `IngestAsync_ShouldReturnNotApplicable_ForUnknownLocalRepository` |

### Hintergrunddienst und Multi-Instanz-Verhalten

| Szenario | Nachweis |
|---|---|
| Gültiger Auftrag: atomarer Claim, Kernaufnahme, Lease-Verlängerung und `Completed` nach terminalem `Verarbeitet` | `ScmWorkOrderPullServiceTests.RunOnceAsync_ShouldClaimIngestRenewAndComplete_TerminalCoreEvent` |
| Triggerlose Beobachtung endet ohne Ereignis als erfolgreiche Filterung (`Completed`) | `RunOnceAsync_ShouldCompleteWithoutEvent_WhenTriggerValidationRejects` |
| Nicht lokales Repository wird sofort owner-korrekt released | `RunOnceAsync_ShouldReleaseOrder_ForRepositoryOutsideLocalInstance` |
| Verlierer eines Claims erzeugt kein Ereignis, keine Aufgabe und keine Completion | `RunOnceAsync_ShouldSkipOrder_WhenServerClaimIsWonByAnotherInstance` |
| Verlorene Lease verwirft nur den flüchtigen Claim-Zustand und meldet keinen fremden Auftrag | `RunOnceAsync_ShouldDropVolatileClaim_WhenLeaseIsLost` |
| Ausnahme vor der Kernaufnahme wird als `Failed` mit Diagnose gemeldet | `RunOnceAsync_ShouldReportFailed_WhenIngestionThrows` |
| Auslösender Auftrag ohne auflösbare Aufgabe wird als `Failed` statt `Completed` gemeldet | `RunOnceAsync_ShouldReportFailed_WhenTriggeredTaskCannotBeResolved` |

## Reale End-to-End-Abnahme

**Status:** Auf Maschinengrenze erfüllt.

Der tatsächliche externe Auslöser des Clients ist HTTP gegen die versionierte StatusServer-Pull-API. Die Hintergrunddienst-Tests verwenden echte `HttpClient`-/`HttpMessageHandler`-Kommunikation mit zustandsbehafteter owner-gebundener Lease-Simulation, während Ingestion, Resolver, Ereignisstore, Validierung und Datenbankaufzeichnung produktiv ausgeführt werden. Die serverseitig echte HTTP-Atomarität wurde bereits in Schritt 6 gegen die real gemappte Serveranwendung abgenommen; dieser Schritt ändert keine Server-Endpunkte. Zusätzlich lief die gesamte vorhandene Integrationstest-Lane (464 Tests) fehlerfrei.

Eine WPF-/UI-End-to-End-Abnahme ist nicht erforderlich, weil keine UI geändert wurde.

## Anforderung → Nachweis

| Anforderung | Nachweis |
|---|---|
| Abholung im 30–60-Sekunden-Takt | `ScmWorkOrderPullService` als `PeriodicBackgroundService` im vorhandenen 60-s-`ScmEventOptions.PollInterval` |
| Atomare Reservierung; keine doppelte Bearbeitung durch zwei Instanzen | Serverlease aus Schritt 6 plus Client-Tests für Claim-Gewinner/Verlierer und Lease-Verlust |
| Aufnahme in generischen Ereigniskern und bestehende Validierung/Zustellung | Store- und Ingestionstests; unmittelbarer `ScmEventOrchestrator.DispatchDueEventsAsync`-Aufruf |
| Keine GitHub-spezifischen Payloads | Verarbeitung ausschließlich über `ScmEventObservation`; DTO-/Ingestionstests |
| `Completed`/`Failed`-Rückmeldung | Completion-Mapping und Hintergrunddiensttests inklusive Failure-Diagnosen |
| Lease-Ablauf bei Absturz/Nichtmeldung | keine persistente Shadow-Pipeline; serverseitige Lease bleibt führend, Client hält nur flüchtige Claims |
| Keyword-/Erwähnungsmechanismen unverändert | bestehende `ScmEventValidationService` wird unverändert verwendet; Separate-Account-Test |

## Zusammenfassung

- Gesamtlösung Build: 0 Fehler, 0 Warnungen
- Reguläre Lane: 3183 bestanden, 0 fehlgeschlagen, 3 übersprungen
- Integrations-Lane: 464 bestanden, 0 fehlgeschlagen
- Gezielte neue Tests: 47 bestanden, 0 fehlgeschlagen
- Formatprüfung: ohne Abweichung
