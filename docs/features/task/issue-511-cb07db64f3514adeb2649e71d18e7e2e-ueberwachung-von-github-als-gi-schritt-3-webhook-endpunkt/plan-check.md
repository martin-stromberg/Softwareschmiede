# Planprüfung – Schritt 3 Webhook-Endpunkt

## Status

**Plan vollständig**

## Prüfung gegen Anforderung

- Öffentlicher Endpunkt inkl. PathBase: abgedeckt durch Minimal-API-Mapping nach `UsePathBase` und eigenen Test.
- HMAC über rohen Payload mit `X-Hub-Signature-256`: abgedeckt inklusive zeitkonstantem Vergleich.
- Ungültige/fehlende Signatur ohne Wirkung: abgedeckt durch 401 vor jeder Speicherung und DB-Nachweis.
- Mehrfachzustellung über `X-GitHub-Delivery`: abgedeckt durch Unique-Index, Duplikatpfad und Test.
- Fehler ohne durable Speicherung mit 5xx: für serverseitige Speicherfehler durch 500/503 abgedeckt; bewusst nicht für clientseitig ungültige 400/401/404-Fälle, weil GitHub-Neuzustellung dort keine Heilung bringt.
- Mehrere Apps/unterschiedliche Secrets: eindeutig durch anbindungsspezifische Webhook-URL und Tests abgedeckt.
- Keine Cookie-Anmeldung: Endpunkt öffentlich, ausschließlich HMAC.
- Schritt-5-Anschlussfähigkeit: durable Delivery-Tabelle enthält Eventtyp, RawPayload, Hash, Anbindung und Empfangszeitpunkt; keine vorzeitige Transformation oder SCM-Auftragslogik.

## Testbedarf

Der Plan enthält ausreichende HTTP-/Integrationstests gegen echte SQLite-Migrationen. UI- oder WPF-E2E-Tests sind nicht erforderlich, weil der Schritt ausschließlich den StatusServer betrifft und keinen Endanwender-UI-Fluss ändert.

## Hinweise

Die Wahl einer anbindungsspezifischen Webhook-URL ist eine technische Umsetzungsentscheidung innerhalb der offenen Anforderung „Zuordnung zur richtigen App-Anbindung"; sie verändert die Kundenanforderung nicht.
