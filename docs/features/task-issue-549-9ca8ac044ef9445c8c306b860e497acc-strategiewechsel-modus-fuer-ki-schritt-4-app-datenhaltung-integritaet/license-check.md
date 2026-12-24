# Lizenzprüfung – Schritt 4 (App-Datenhaltung/Integrität)

## Ergebnis: Keine neuen externen Abhängigkeiten

Der gesamte Schritt wurde ausschließlich mit im Repository bereits vorhandenen Mitteln umgesetzt:

- Kein neues NuGet-Paket, keine neue externe Bibliothek, kein neuer externer Code.
- Verwendet werden ausschließlich die bestehenden Projekt-Abhängigkeiten (Entity Framework Core / SQLite, FluentAssertions, xUnit, FlaUI für E2E) sowie .NET-Bordmittel (`System.Security.Cryptography` für SHA-256, `System.Text` für UTF-8).
- Die SHA-256-/Trunkierungslogik ist eine eigene Implementierung ohne kopierte Fremdquellen.

Die Lizenzlage des Repositories ist damit unverändert.
