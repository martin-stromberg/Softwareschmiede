# Code-Review

## Ergebnis

**Status:** Keine offenen Befunde

## Befunde

Keine offenen Befunde.

Während der eigenen Codeprüfung wurde ein Wartbarkeitspunkt vor Abschluss der Iteration korrigiert und anschließend durch Build, Tests und Formatprüfung verifiziert: Die atomare `RecordFailureAsync`-Umschaltung nutzte zunächst eine zweite, in SQL kopierte Retry-Staffel mit SQLite-`random()`. Die vier möglichen nächsten Fälligkeiten werden jetzt vor dem UPDATE über dieselbe produktive `RetryDelay`-Staffel berechnet und als Parameter in das eine atomare Statement gegeben. Dadurch bleibt die Atomarität erhalten, ohne die Staffel doppelt zu pflegen oder die SQL-Portabilität weiter einzuschränken.

## Geprüfte Dateien

- `src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs`
- `src/Softwareschmiede.StatusContracts/Softwareschmiede.StatusContracts.csproj`
- `server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs`
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs`
- `server/Softwareschmiede.StatusServer/Program.cs`
- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderPullEndpointTests_Authentication.cs`
- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderPullEndpointTests_PullAndClaim.cs`
- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderPullEndpointTests_Completion.cs`
- `server/Softwareschmiede.StatusServer.Tests/TestSupport/ScmWorkOrderEndpointTestHelpers.cs`
- `server/Softwareschmiede.StatusServer.Tests/TestSupport/ScmWorkOrderTestData.cs`
- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderStoreTests.cs`

## Prüfschwerpunkte und Ergebnisnotizen

- **Authentifizierung zuerst:** Jede Operation prüft das Relay-Token vor Validierung, Lesen oder Schreiben von Aufträgen. Unbekannte und widerrufene Tokens enden mit 401; es wurde kein zweites Auth-Schema eingeführt.
- **Atomarität:** Claim, Release, Completion und Failure sind einzelne datenbankseitige UPDATEs mit Status-/Owner-Bedingungen. Es gibt kein fachliches Read-modify-write über verfolgte Entitäten. Die HTTP-Konkurrenztests und der Store-Feedback-Concurrency-Test bestätigen jeweils genau eine akzeptierte Operation.
- **Lease-Übernahme:** Die Reservierung erlaubt eigene Verlängerung und fremde Übernahme erst nach Lease-Ablauf. Nach einer Übernahme ändert sich `LeaseOwner`; verspätete Freigaben oder Endmeldungen des früheren Besitzers treffen die Owner-Bedingung nicht mehr und werden mit 409 abgelehnt.
- **SCM-neutrale Verträge:** Das DTO trägt die gespeicherte `EventJson` erst nach Deserialisierung als typisierte `ScmEventObservation`. Weder die Serverentität noch GitHub-Rohdaten treten im Vertrag auf. Der neue Projektverweis der StatusContracts auf Plugin.Contracts ist dafür erforderlich und erzeugt keine Serverabhängigkeit für den späteren App-Client.
- **Günstiger Leerabruf:** Der Pending-Endpunkt führt genau eine begrenzte `AsNoTracking`-Abfrage aus, schreibt nichts und startet keine Hintergrundarbeit. Die vorhandenen Status-/Fälligkeits- und Lease-Indizes begrenzen den relevanten Datenbestand; Endstatus-Zeilen werden durch die Statusbedingung und Retention nicht dauerhaft mitgelesen.
- **Eingabevalidierung:** Instanzkennungen sind whitespace- und längenbegrenzt, Lease-Dauern auf 1–86400 Sekunden begrenzt, `maxCount` wird serverseitig geclamped und `Failed` ohne Diagnose ist ein 400-Fehler. Die Serverregeln werden nicht dem Client überlassen.
- **Fehler-/Retryverhalten:** Diagnosen werden vor der Ablage auf `MaxErrorLength` gekürzt; `RecordFailureAsync` erhöht den Versuchszähler, plant die nächste Fälligkeit mit 30 s/2 min/10 min/30 min plus 0–3 s Jitter und markiert nach acht Versuchen dauerhaft `Failed` samt `FailedUtc`.
- **Vertragsversionierung:** Die Pfadversion `v1` und `ScmWorkOrderPullProtocolVersion.Current` in der Pending-Antwort folgen dem vorhandenen Versionierungsmuster; `ScmWorkOrderCompletionKind` wird explizit als JSON-String übertragen.
- **Testqualität:** Die HTTP-Tests laufen gegen die real gemappte Anwendung und reale SQLite-Dateien statt gemockter Endpunkte. Der Roh-JSON-Test prüft zusätzlich, dass kein `eventJson`/Provider-Payload-Feld ausgeliefert wird.
- **Formatierung:** `dotnet format Softwareschmiede.slnx --verify-no-changes` meldete keine Abweichung.

## Nicht als Befund gewertete Begrenzungen

- Der Softwareschmiede-Client ist bewusst nicht enthalten; er ist verbindlich Schritt 7.
- Das empfohlene spätere Poll-Intervall von 30–60 Sekunden wird nicht serverseitig erzwungen, weil es eine Client-Eigenschaft ist.
- `access_token` wird wie beim bestehenden Relay-Verfahren akzeptiert. Das ist die bestätigte bestehende Maschinensemantik; die sensiblere Admin-API bleibt davon unberührt und akzeptiert weiterhin nur Bearer.
