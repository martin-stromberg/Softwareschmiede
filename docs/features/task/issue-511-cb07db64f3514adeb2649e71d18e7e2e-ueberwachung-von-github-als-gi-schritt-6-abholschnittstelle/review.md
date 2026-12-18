# Plan-Review

## Ergebnis

**Status:** Vollständig umgesetzt

## Umgesetzte Planelemente

- [x] Geteilte, versionierte DTO-Verträge in `src/Softwareschmiede.StatusContracts` — `ScmWorkOrderPullContracts.cs` mit `ScmWorkOrderPullProtocolVersion.Current = 1`, Auftrags-, Pending-, Claim-, Release- und Completion-DTOs.
- [x] Generisches SCM-Modell statt GitHub-Payloads — `ScmWorkOrderDto.Event` ist typisiert als `ScmEventObservation` aus `Softwareschmiede.Plugin.Contracts`; die Vertragsassembly referenziert nur dieses ebenfalls geteilte Vertragsprojekt und keine Servertypen.
- [x] Günstige Abfrage fälliger Aufträge — `ScmWorkOrderStore.ListAvailableAsync` liefert fällige `Pending`- und abgelaufen reservierte `Running`-Aufträge als einzelne begrenzte Lesefrage.
- [x] Owner-gebundene Lease-Freigabe — `ScmWorkOrderStore.ReleaseAsync` stellt eine eigene laufende Reservierung atomar ohne Versuchszähler wieder auf `Pending`.
- [x] Bestehende atomare Reservierung und Statusrückmeldung wiederverwendet — `TryReserveAsync`, `MarkCompletedAsync` und `RecordFailureAsync` werden von den HTTP-Endpunkten genutzt; `RecordFailureAsync` wurde zusätzlich auf ein einzelnes atomares owner-gebundenes UPDATE ohne Read-modify-write-Rennen gehärtet.
- [x] `GET /api/scm/work-orders/v1/pending` — implementiert mit `maxCount`-Begrenzung 1–50, Default 10 und versionierter Antwort.
- [x] `POST /api/scm/work-orders/v1/{orderId}/claims` — implementiert für Erstreservierung, Verlängerung durch denselben Owner und Übernahme nach Lease-Ablauf; parallele Verlierer erhalten 409 ohne Auftrag.
- [x] `POST /api/scm/work-orders/v1/{orderId}/claims/release` — implementiert; fremde/fehlende Ownership erzeugt 409.
- [x] `POST /api/scm/work-orders/v1/{orderId}/completion` — implementiert für `Completed` und `Failed`; `Failed` benötigt eine Diagnose, der Server entscheidet über Retry oder endgültigen Fehlerstatus.
- [x] Authentifizierung aller Endpunkte über das vorhandene Relay-Token-Verfahren — Bearer-Header oder `access_token`, geprüft über `RelayTokenValidator`; kein neues Auth-Schema, keine Identity-Cookies, kein Antiforgery.
- [x] Tests gemäß Plan — Authentifizierung, widerrufenes Token, Leerabruf, generische Nutzlast ohne Rohpayload, konkurrierende Claims, Lease-Ablauf, Renewal/Release, Completion/Failure sowie Store- und Feedback-Concurrency sind vorhanden.
- [x] Dokumentation unter `docs/help/`, README, Server-README, Release Notes und `changes.log` aktualisiert.

## Abweichungen vom Plan ohne fachlichen Verlust

- Die konkreten HTTP-Statuscodes wurden präzisiert: unbekannte Auftrags-Ids liefern beim Claim 404; owner- oder zustandsgebundene Konflikte bei Claim/Release/Completion liefern 409. Das ist mit dem Plan vereinbar, der nur das fachliche Ergebnis „Verlierer erhält den Auftrag nicht" vorgab.
- Der Claim-Endpunkt führt vor der atomaren Reservierung eine Existenzabfrage durch, um 404 von 409 unterscheiden zu können. Die eigentliche Reservierung bleibt ausschließlich das atomare UPDATE; die Vorabfrage ist keine fachliche Entscheidungsgrundlage und erzeugt kein Read-modify-write-Rennen.

## Offene Aufgaben

Keine.
