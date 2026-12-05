# Code-Review

## Ergebnis

**Status:** Keine Befunde

## Befunde

Keine.

## Geprüfte Dateien

Basisbranch: `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi`. Da die Implementierung uncommitted vorgefunden wurde, wurden alle zum Schritt gehörenden neuen und geänderten Dateien des Working Trees geprüft:

- `server/Softwareschmiede.StatusServer/Data/GitHubAppConnection.cs`
- `server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs`
- `server/Softwareschmiede.StatusServer/Migrations/20261205075817_GitHubAppConnections.cs`
- `server/Softwareschmiede.StatusServer/Migrations/20261205075817_GitHubAppConnections.Designer.cs`
- `server/Softwareschmiede.StatusServer/Migrations/StatusServerDbContextModelSnapshot.cs`
- `server/Softwareschmiede.StatusServer/Security/ProtectedSecretStorage.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubAppConnectionService.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubAppAuthService.cs`
- `server/Softwareschmiede.StatusServer/Endpoints/GitHubAppAdminEndpoints.cs`
- `server/Softwareschmiede.StatusServer/Program.cs`
- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubAppAdminApiTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubAppAuthServiceTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubAppConnectionServiceTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/Security/ProtectedSecretStorageTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/TestSupport/BinaryTestHelpers.cs`
- `server/Softwareschmiede.StatusServer.Tests/TestSupport/TestRsaKey.cs`
- `server/Softwareschmiede.StatusServer.Tests/StatusWebApplicationFactory.cs`

## Prüfschwerpunkte und Ergebnisnotizen

- Verantwortlichkeiten sind sauber getrennt: Endpunkte authentifizieren/validieren transportseitig, der ConnectionService kapselt Verwaltungslogik, der SecretStorage Kryptographie und Dateirechte, der AuthService GitHub-Authentifizierung.
- Die kryptographische Implementierung nutzt AEAD (AES-GCM), zufällige Nonces und Integritätsprüfung. Klartext wird nicht persistiert.
- Die API exponiert keine Secret-Werte; serverinterne Rückgabemethoden werden nicht auf Endpunkte gemappt.
- Eingabevalidierung erfolgt vor Persistenz; PEM-Private-Keys werden tatsächlich als RSA-Schlüssel importiert und auf private Schlüsselparameter geprüft.
- Fehler beim verteilten Schreiben zwischen regulärer DB und SecretStorage werden best effort kompensiert; ein verbleibender inkonsistenter Zustand wird über den Status erkennbar. Das ist wegen fehlender verteilter Transaktion eine angemessene, dokumentierte Begrenzung.
- Die Tests prüfen fachliches Verhalten und externe Wirkungen (HTTP-Status, Antwortform, Dateiinhalte, Signaturverifikation), nicht nur interne Implementierungsdetails.
- `dotnet format Softwareschmiede.slnx --verify-no-changes` meldete keine Abweichung.

## Nicht als Befund gewertete Betriebshinweise

- Standardmäßig liegen `secrets.db` und `master.key` im selben SecretStorage-Verzeichnis; produktiv kann und sollte der Schlüssel über `SecretStorage:MasterKey` außerhalb der Datenablage bereitgestellt werden. Diese Schutzform ist dokumentiert und erfüllt die im Schritt frei wählbare konkrete Schutzform.
- Jedes gültige Relay-Token berechtigt zur Admin-API. Das entspricht der verbindlichen Entscheidung, das bestehende Relay-Token-Verfahren wiederzuverwenden; ein feineres Berechtigungsmodell war nicht angefordert.
