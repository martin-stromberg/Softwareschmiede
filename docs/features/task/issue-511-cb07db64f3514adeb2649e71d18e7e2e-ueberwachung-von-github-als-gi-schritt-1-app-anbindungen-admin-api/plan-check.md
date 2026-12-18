# Plan-Prüfung – Schritt 1 GitHub-App-Anbindungen

## Ergebnis

**Status:** Plan vollständig

## Prüfung gegen die verbindliche Anforderung

| Anforderung/Akzeptanzkriterium | Abdeckung im Plan | Bewertung |
|--------------------------------|-------------------|-----------|
| CRUD für App-ID, Private Key, Webhook Secret und Name über Admin-API, persistent | API-Entwurf, Implementierungsaufgaben, HTTP- und Neustarttests | vollständig |
| Maschinen-Authentifizierung über vorhandenes Relay-Token-Verfahren; unauthentifiziert abgelehnt | Architekturentscheidung 2 und dedizierte Tests | vollständig |
| Geheimnisse geschützt, nicht im Klartext in normaler DB/Backups, niemals API-Rückgabe | Architekturentscheidungen 3–5, SecretStorage-Tests, Datei-Inspektion, API-Negative-Assertions | vollständig |
| Status-Endpunkt ohne Geheimnispreisgabe | API-Entwurf, integritätsbewusster Status, Tests | vollständig |
| Gültiges App-JWT und erfolgreiche GitHub-API-Authentifizierung an abgesichertem Gegenstück | `GitHubAppAuthService`, signaturprüfender Fake-Handler | vollständig |
| Installations-Zugriffstoken beziehen | `CreateInstallationAccessTokenAsync`, Erfolgs- und Fehlerfall | vollständig |
| Mehrere Anbindungen, auch gleiche App-ID/Installationen, eindeutig unterscheidbar | nicht-eindeutige App-ID plus serverseitige GUID, Tests mit zwei gleichen App-IDs | vollständig für die in Schritt 1 geforderte Verwaltungsebene |
| Keine Server-UI, keine GitHub-Objektmutation | explizite Scope-Ausschlüsse und keine entsprechenden Codeänderungen | vollständig |

## E2E-Abdeckung

Der Plan enthält trotz fehlender Benutzeroberfläche echte End-to-End-Nachweise auf HTTP-/Persistenz-Ebene. Das ist angemessen, weil der Schritt externe Schnittstellen und Persistenz betrifft. Unit-Tests allein werden nicht als Ersatz akzeptiert.

- WebApplicationFactory-HTTP-Tests decken API-Authentifizierung, CRUD, Status, Secret-Trennung und Neustartpersistenz ab.
- Die zusätzlich durchgeführte reale Abnahme startete den StatusServer als echten Prozess, rief die API über HTTP auf und prüfte SQLite-/Secret-Dateien sowie einen Prozess-Neustart.
- Der Installations-Token-Bezug wird gemäß Akzeptanzkriterium mit einem abgesicherten Gegenstück statt echter GitHub-Credentials geprüft.

## Risiken und Hinweise

- Der Master-Schlüssel sollte produktiv bevorzugt über `SecretStorage:MasterKey` außerhalb der Datenablage bereitgestellt werden. Der dokumentierte lokale `master.key`-Fallback ist besitzerexklusiv geschützt, liegt aber im selben Datenverzeichnis-Zweig wie `secrets.db`; diese Betriebsentscheidung ist dokumentiert und entspricht der im Schritt frei wählbaren Schutzform.
- Verteilte Transaktionen zwischen regulärer SQLite-DB und SecretStorage sind technisch nicht möglich. Der Service implementiert best-effort-Kompensation; der Status-Endpunkt macht etwaige Inkonsistenzen sichtbar statt sie zu verbergen.

## Offene Punkte

Keine.
