# Dokumentationsnachweis – Schritt 1

Erstellt am: 2026-12-05

## Aktualisierte Dokumentation

- `docs/help/status-webseite/api.md` — Admin-API-Endpunkte, Authentifizierung, JSON-Felder, Statuscodes und Secret-Nichtrückgabe
- `docs/help/status-webseite/architektur.md` — SecretStorage-/Admin-API-Architektur
- `docs/help/status-webseite/ablauf-technisch.md` — technische Abläufe von Admin-API, Secret-Ablage und Authentifizierung
- `docs/help/status-webseite/beschreibung.md` — fachliche Beschreibung der GitHub-App-Anbindungsverwaltung
- `docs/help/status-webseite/datenmodell.md` — reguläre Metadaten-Tabelle und getrennter SecretStorage
- `docs/help/status-webseite/installation.md` — neue Konfiguration `Data:SecretsDirectory`/`SecretStorage:MasterKey`, Backup-/Recovery-Hinweise
- `docs/help/status-webseite/troubleshooting.md` — Diagnose unvollständiger Anbindungen, verlorener/falscher Master-Schlüssel
- `server/README.md` — ausführliche Betriebsdoku der Admin-API, Schutzform der Geheimnisse, Schlüsselkonfiguration und GitHub-App-Authentifizierung
- `README.md` — kurze Projektsicht auf die neue serverseitige Admin-API und SecretStorage-Eigenschaft
- `docs/RELEASE_NOTES.md` — zweisprachiger Release-Note-Eintrag

## Dokumentierte Betriebsentscheidungen

- Produktiv zwingend `SecretStorage:MasterKey` als Base64-kodierter 32-Byte-Schlüssel aus Konfiguration/Umgebung bereitstellen (Korrektur nach Nutzerentscheidung, siehe `korrektur-master-key.md`); ohne ihn scheitert der Serverstart außerhalb der Development-Umgebung fail-fast.
- Nur im Entwicklungsmodus erzeugt der Server ohne konfigurierten Schlüssel weiterhin `master.key` im SecretStorage-Verzeichnis und schränkt Verzeichnis/Datei auf das Serverkonto ein.
- Reguläre `statusserver.db` enthält nur Metadaten; `secrets.db` enthält nur verschlüsselte Einträge.
- Für Wiederherstellung müssen `secrets.db` und der zugehörige Master-Schlüssel zusammen erhalten bleiben; bei Schlüsselverlust müssen Private Keys/Webhook Secrets neu erfasst werden.
- Die JSON-Admin-API akzeptiert Relay-Tokens nur als `Authorization: Bearer`, nicht als Query-Token.
