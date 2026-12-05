# Abnahmeprüfung – Entwicklungsschritt 6

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- [ ] Keine Abweichungen festgestellt.

## Hinweise

Prüfnachweise (unabhängig verifiziert, nicht aus Sub-Agent-Berichten übernommen):

- **Build:** `dotnet build Softwareschmiede.slnx` — erfolgreich, 0 Warnungen, 0 Fehler.
- **Tests:** `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` — **252/252 bestanden, 0 Fehler, 0 übersprungen** (synchron ausgeführt, kein Hintergrundlauf).

Akzeptanzkriterien im Einzelnen:

1. **Authentifizierter Abruf / Ablehnung unauthentifizierter Abrufe:** Alle vier Endpunkte (`GET /pending`, `POST /{id}/claims`, `POST /{id}/claims/release`, `POST /{id}/completion` in `server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs:24-131`) validieren manuell über den vorhandenen `RelayTokenValidator` und liefern sonst `401`. Es gibt keinen Cookie-/Umgehungspfad — die Authentifizierung erfolgt ausschließlich tokenbasiert. Testnachweis: `ScmWorkOrderPullEndpointTests_Authentication.cs` (`Endpoints_WithoutToken_ReturnUnauthorized`, `Pending_WithRevokedToken_ReturnsUnauthorized`).
2. **Atomare Reservierung, genau ein Gewinner:** `ScmWorkOrderStore.TryReserveAsync` (`ScmWorkOrderStore.cs:153-178`) ist ein **einzelnes parametrisiertes UPDATE mit WHERE-Bedingung** — kein Read-modify-write, kein check-then-act-Rennen. Das `GetByIdAsync` im Endpunkt dient nur der 404-Unterscheidung und der DTO-Projektion, nicht der Vergabeentscheidung. Testnachweis: `Claim_ConcurrentRequests_ExactlyOneWinnerReceivesOrder` (Endpunkt-Ebene) und `ConcurrentReservationsHaveExactlyOneWinner` (Store-Ebene).
3. **Lease-Ablauf und Übernahme:** `Running`-Aufträge sind nur übernehmbar, wenn `LeaseUntilUtc` abgelaufen ist (oder der Aufrufer selbst Owner ist — Lease-Verlängerung). Testnachweise: `Claim_AfterLeaseExpiry_OtherInstanceCanTakeOver`, `Claim_ByCurrentOwner_RenewsLease`, `TryReserveIsOwnerBoundRenewableAndExpiring`, `ListAvailableReturnsOnlyDueUnclaimedOrExpiredOrders`.
4. **Statusrückmeldung mit owner-Bindung:** `MarkCompletedAsync`/`RecordFailureAsync`/`ReleaseAsync` sind jeweils einzelne atomare UPDATEs mit `WHERE Status = Running AND LeaseOwner = owner` — eine fremde Instanz kann weder abschließen noch freigeben (409). Bei übernommenem Lease schlägt die Completion des Altbesitzers fehl; bei abgelaufenem, aber noch nicht übernommenem Lease wird die Completion des ursprünglichen Owners noch akzeptiert (fachlich vertretbar, da kein anderer Owner existiert — kein Kriteriumsverstoß). Completed-Aufträge werden nicht erneut ausgeliefert (`ListAvailableAsync` filtert nur `Pending`/fällig bzw. `Running`/abgelaufen). Testnachweise: `Completion_ByOtherInstance_ReturnsConflictAndKeepsLease`, `Completion_CompletedByOwner_CompletesOrderAndStopsRedelivery`, `ConcurrentCompletionAndFailureHaveExactlyOneAcceptedFeedback`, `Release_WrongOwnerConflictsThenOwnerReleaseMakesOrderPendingAgain`.
5. **Generisches SCM-Modell:** `ScmWorkOrderDto` (`src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs:27-40`) enthält ausschließlich SCM-neutrale Felder plus `ScmEventObservation`; keine GitHub-Payloads. Testnachweis: `Pending_WithOpenOrder_ReturnsGenericScmModelWithoutProviderPayload`.
6. **Günstige Leerabrufe:** `ListAvailableAsync` ist eine einzelne begrenzte `AsNoTracking`-Abfrage über den vorhandenen zusammengesetzten Index `(Status, NextAttemptUtc)` sowie `LeaseUntilUtc`-Index (`StatusServerDbContext.cs:131-132`); `maxCount` ist auf 1–50 begrenzt. Kein nennenswerter Ressourcenverbrauch bei leerem Bestand.
7. **Versionierte, geteilte Verträge:** Verträge liegen in `src/Softwareschmiede.StatusContracts` (referenziert nur `Softwareschmiede.Plugin.Contracts`, **keine Serverabhängigkeit**); Versionierung über Routenpräfix `/api/scm/work-orders/v1`, `ScmWorkOrderPullProtocolVersion.Current = 1` und `ProtocolVersion` in der pending-Antwort.

Weitere Prüfpunkte:

- **Retry-/Failure-Semantik konsistent zu Schritt 5:** `RecordFailureAsync` verwendet dieselbe `RetryDelay`-Staffel (30 s / 2 min / 10 min / 30 min + Jitter) und `MaxAttempts = 8` aus dem in Schritt 5 geschaffenen Store; Diagnose wird auf `MaxErrorLength` begrenzt persistiert; nach MaxAttempts dauerhaft `Failed`. Testnachweis: `RecordFailureRetriesWithScheduleThenPermanentlyFailsWithDiagnosis`, `Completion_FailedByOwner_StoresDiagnosisAndSchedulesRetry`, `Completion_FailedWithoutError_ReturnsBadRequest`.
- **Kein Scope-Verstoß:** Das Diff enthält in `src/` ausschließlich `Softwareschmiede.StatusContracts` (Verträge); keinerlei Client-/Abholcode in der Softwareschmiede-App (Schritt 7). Serverseitig nur Endpunktregistrierung (`Program.cs:205`), Endpunkte, Store-Nutzung, Tests und Dokumentation.
- **DTO-Projektion:** `ToDto` projiziert nur fachlich benötigte Felder; interne Felder wie `DeduplicationKey`, `SourceDeliveryKey`, `EventKey`, `LastError` oder nutzerbezogene Serverinterna werden nicht exponiert. `EventJson` wird in die generische `ScmEventObservation` deserialisiert — keine Roh-Payload.
- **Hinweis (kein Verstoß):** `ExtractToken` (`ScmWorkOrderEndpoints.cs:139-147`) akzeptiert neben dem `Authorization: Bearer`-Header auch den Query-Parameter `access_token`. Das entspricht exakt dem bestehenden Relay-Token-Verfahren (vgl. `StatusRelayHub.cs:40`, wo der Query-Parameter websocket-bedignt das vorgesehene Verfahren ist) und führt kein neues Auth-Schema ein; für reine HTTP-Poll-Endpunkte wäre eine Beschränkung auf den Bearer-Header jedoch eine denkbare Härtung (Query-Token können in Logs/Proxys auftauchen). Als Beobachtung für Folgeschritte festgehalten, nicht als Abweichung — das bestätigte vorhandene Verfahren wurde wiederverwendet, wie vom Plan gefordert.
- **Hinweis (kein Verstoß):** Die DTO-Rückgabe nach erfolgreichem Claim erfolgt über ein erneutes `GetByIdAsync` außerhalb des atomaren UPDATEs; theoretisch kann der Datensatz zwischenzeitlich erneut verändert worden sein. Praktisch ohne Auswirkung, da nur der Gewinner des Claims als Owner eingetragen ist und die Lease-Zugehörigkeit über den 200er/409er-Status eindeutig bleibt.
