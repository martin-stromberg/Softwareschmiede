# Umsetzungsplan – HTTP-Pull-Abholschnittstelle

## Zielumfang

1. Geteilte, versionierte DTO-Verträge in `src/Softwareschmiede.StatusContracts` einführen. Die Auftragsdaten enthalten die generische `ScmEventObservation` aus `Softwareschmiede.Plugin.Contracts`; keine GitHub-spezifischen Payloads und keine Servertypen.
2. `ScmWorkOrderStore` um eine günstige, indexgestützte Abfrage fälliger unreservierter bzw. abgelaufen reservierter Aufträge sowie um eine atomare owner-gebundene Lease-Freigabe erweitern. Bestehende atomare Reservierung, Completion und Failure-Rückmeldung wiederverwenden.
3. Neue Minimal-API-Endpunkte unter dem versionierten Pfad `/api/scm/work-orders/v1` registrieren:
   - `GET /pending` listet fällige abholbare Aufträge (billiger Leerabruf, begrenztes `maxCount`).
   - `POST /{orderId}/claims` reserviert atomar bzw. erneuert die Lease des Eigentümers.
   - `POST /{orderId}/claims/release` gibt eine eigene Reservierung wieder frei.
   - `POST /{orderId}/completion` meldet `Completed` oder `Failed` inklusive Fehlerinformation zurück.
4. Authentifizierung aller Endpunkte ausschließlich über das vorhandene Relay-Token-Verfahren (Bearer oder `access_token`); ungültige/fehlende Tokens liefern `401 Unauthorized`. Identity-Cookies und Antiforgery werden nicht verwendet.
5. Tests auf Store- und HTTP-Ebene:
   - unauthentifizierte/widerrufene Tokens werden abgelehnt;
   - Pending-Auftrag wird mit generischem Modell ohne GitHub-Rohpayload ausgeliefert;
   - konkurrierende Claims liefern genau einen Gewinner und einen Verlierer ohne Auftrag;
   - Lease-Ablauf erlaubt Übernahme;
   - Renewal/Release sind owner-gebunden;
   - Completion verhindert erneute Auslieferung; Failure wird mit Diagnose angenommen;
   - Leerabruf bleibt erfolgreich und leer.
6. Dokumentation unter `docs/help/` sowie README/Release Notes nur soweit sinnvoll und ohne Endnutzer-UI-Bezug aktualisieren.

## Offene Punkte

Keine.

## Explizit ausgenommen

- Kein Softwareschmiede-Client (Schritt 7).
- Kein neues Authentifizierungsschema.
- Keine Erzwingung des empfohlenen 30–60-Sekunden-Intervalls serverseitig.
- Keine GitHub-spezifischen Payloads in der Abholschnittstelle.
