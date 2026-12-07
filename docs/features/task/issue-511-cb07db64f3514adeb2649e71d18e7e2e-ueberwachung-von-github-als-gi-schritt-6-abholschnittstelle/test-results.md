# Test-Ergebnisse

## Ergebnis

**Status:** Keine Fehler

## Fehlgeschlagene Tests

Keine.

## Ausgeführte Läufe

Alle Läufe auf dem Feature-Branch `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-6-abholschnittstelle`, Konfiguration Debug. Der Testlauf wurde mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ausgeführt, wie für diese Sandbox vorgeschrieben; die StatusServer-Suite enthält keine ConPTY-Tests, daher gab es keine dadurch übersprungenen Tests.

| Kommando | Ergebnis |
|---|---|
| `dotnet build Softwareschmiede.slnx --nologo` | erfolgreich, **0 Warnungen, 0 Fehler** |
| `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj --nologo` | **252 erfolgreich, 0 Fehler, 0 übersprungen**, Dauer ca. 6 s |
| `dotnet format Softwareschmiede.slnx --verify-no-changes` | **sauber**, Exitcode 0 ohne Abweichung |

Build und Testlauf wurden nach der finalen Code-Korrektur an `RecordFailureAsync` erneut vollständig ausgeführt.

## HTTP-/SQLite-End-to-End-Abdeckung

Die primäre Abnahme erfolgte über `WebApplicationFactory<Program>` mit real gemappten Endpunkten und isolierten realen SQLite-Datenbankdateien. Tokens wurden über den produktiven `RelayTokenService` gehasht geseedet; Aufträge wurden über die produktive `ScmWorkOrderStore`-Auftragsfabrik geschrieben. HTTP-Aufrufe erfolgten mit `HttpClient` gegen die In-Process-Serverinstanz.

| Szenario | Test / Testklasse | Ergebnis |
|----------|-------------------|----------|
| Alle vier Endpunkte lehnen fehlende Tokens mit 401 ab | `ScmWorkOrderPullEndpointTests_Authentication.Endpoints_WithoutToken_ReturnUnauthorized` | Bestanden |
| Widerrufenes Relay-Token berechtigt nicht zum Pending-Abruf | `ScmWorkOrderPullEndpointTests_Authentication.Pending_WithRevokedToken_ReturnsUnauthorized` | Bestanden |
| Leerabruf liefert 200, `protocolVersion=1` und leere Liste ohne Schreibzugriff | `ScmWorkOrderPullEndpointTests_PullAndClaim.Pending_WithoutOrders_ReturnsEmptyVersionedEnvelope` | Bestanden |
| Offener Auftrag wird mit typisierter generischer `ScmEventObservation` ausgeliefert; Roh-JSON enthält weder `eventJson` noch Provider-Payload | `ScmWorkOrderPullEndpointTests_PullAndClaim.Pending_WithOpenOrder_ReturnsGenericScmModelWithoutProviderPayload` | Bestanden |
| Sechs konkurrierende HTTP-Claims aus unterschiedlichen Instanzkennungen: genau ein 200-Gewinner mit Auftrag, fünf 409-Verlierer ohne Auftrag | `ScmWorkOrderPullEndpointTests_PullAndClaim.Claim_ConcurrentRequests_ExactlyOneWinnerReceivesOrder` | Bestanden |
| Fremde Übernahme ist bei aktiver Lease 409, nach realem Lease-Ablauf erfolgreich | `ScmWorkOrderPullEndpointTests_PullAndClaim.Claim_AfterLeaseExpiry_OtherInstanceCanTakeOver` | Bestanden |
| Derselbe Besitzer kann seine Lease über denselben Claim-Endpunkt deutlich verlängern | `ScmWorkOrderPullEndpointTests_PullAndClaim.Claim_ByCurrentOwner_RenewsLease` | Bestanden |
| Release ist owner-gebunden; nach owner-korrekter Freigabe erscheint der Auftrag wieder in `pending` | `ScmWorkOrderPullEndpointTests_PullAndClaim.Release_WrongOwnerConflictsThenOwnerReleaseMakesOrderPendingAgain` | Bestanden |
| `Completed` des Besitzers wird akzeptiert, persistent abgeschlossen und nicht erneut als offen ausgeliefert | `ScmWorkOrderPullEndpointTests_Completion.Completion_CompletedByOwner_CompletesOrderAndStopsRedelivery` | Bestanden |
| `Failed` ohne Diagnose ist ein 400-Fehler | `ScmWorkOrderPullEndpointTests_Completion.Completion_FailedWithoutError_ReturnsBadRequest` | Bestanden |
| `Failed` des Besitzers speichert Diagnose, erhöht den Versuchszähler und plant Retry als `Pending` | `ScmWorkOrderPullEndpointTests_Completion.Completion_FailedByOwner_StoresDiagnosisAndSchedulesRetry` | Bestanden |
| Endmeldung einer fremden Instanz ist 409 und lässt Lease sowie Status unverändert | `ScmWorkOrderPullEndpointTests_Completion.Completion_ByOtherInstance_ReturnsConflictAndKeepsLease` | Bestanden |

## Store- und Concurrency-Abdeckung

| Szenario | Test | Ergebnis |
|----------|------|----------|
| Abholliste enthält fällige Pending-Aufträge, keine aktiv reservierten Running-Aufträge und nach Lease-Ablauf wieder denselben Auftrag | `ScmWorkOrderStoreTests.ListAvailableReturnsOnlyDueUnclaimedOrExpiredOrders` | Bestanden |
| Release ist owner-gebunden, erhöht den Versuchszähler nicht und macht den Auftrag sofort wieder verfügbar | `ScmWorkOrderStoreTests.ReleaseIsOwnerBoundAndMakesOrderAvailableAgain` | Bestanden |
| Gleichzeitige Completion- und Failure-Endmeldungen desselben Owners auf realer SQLite-Datei haben genau eine akzeptierte Zustandsumschaltung | `ScmWorkOrderStoreTests.ConcurrentCompletionAndFailureHaveExactlyOneAcceptedFeedback` | Bestanden |
| Bestehende Regressionen zu Claim-Atomarität, Lease-Ablauf, Retry-Staffel, MaxAttempts, Diagnosekürzung und Retention | `ScmWorkOrderStoreTests` | Bestanden |

## Reale End-to-End-Abnahme

**Status:** Erfüllt für diesen serverseitigen Schritt.

Der tatsächliche externe Auslöser ist ein HTTP-Aufruf einer Softwareschmiede-Instanz. Die Tests nutzen genau diesen öffentlichen HTTP-Eingang gegen die real konfigurierte Minimal-API. Die Wirkung wird anschließend unabhängig über einen neuen EF-Core-Scope aus derselben SQLite-Datenbank gelesen. Es wurde weder der Endpunkt noch die Datenbank gemockt. Ein echter WPF-Client ist nicht Teil dieses Schritts und folgt erst in Schritt 7.

## Sichtprüfung der Abnahme-Screenshots

**Status:** Nicht erforderlich

Begründung: Der Schritt enthält keine UI-Änderungen und keine UI-Szenarien; es wurden keine Screenshots erzeugt.

## Anforderung → Nachweis

| Anforderung | Nachweis |
|---|---|
| Authentifizierte Instanz kann offene Aufträge abrufen; unauthentifizierte Abrufe werden abgelehnt | Pending-Happy-Paths und Authentication-Tests |
| Atomare Reservierung mit genau einem Gewinner | HTTP-Test mit sechs parallelen Claims plus bestehender Store-Concurrency-Test |
| Reservierungen laufen ab; andere Instanz kann übernehmen | HTTP-Lease-Expiry-Test |
| `Completed`/`Failed` mit Fehlerinformation zurückmelden | Completion-Tests inklusive Diagnose, Retry und Owner-Konflikt |
| Erfolgreich abgeschlossene Aufträge werden nicht erneut ausgeliefert | Completion-Happy-Path mit anschließendem leeren Pending-Abruf |
| Nur generisches SCM-Modell, keine GitHub-spezifischen Payloads | DTO-Typisierung plus Roh-JSON-Assertion |
| Häufiger, günstiger Leerabruf | Implementierung als einzelne begrenzte `AsNoTracking`-Abfrage; Empty-Pending-Test |
| Versionierte, beiden Anwendungen gemeinsam zugängliche Verträge | `ScmWorkOrderPullContracts.cs` in `Softwareschmiede.StatusContracts` und `protocolVersion` in der Antwort |

## Zusammenfassung

- Gesamtlösung Build: 0 Fehler, 0 Warnungen
- StatusServer-Test-Suite: 252 gesamt, 252 bestanden, 0 fehlgeschlagen, 0 übersprungen
- Davon neue Testmethoden für diesen Schritt: 15 (12 HTTP-Endpunkt-, 3 Store-/Concurrency-Tests)
- Formatprüfung: ohne Abweichung
