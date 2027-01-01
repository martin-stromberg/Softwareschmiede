# Offene nutzervorbehaltene Fragen – Schritt 1

Erstellt am: 2026-12-05

Diese Punkte wurden bewusst **nicht** vom Agenten selbst beantwortet. Die Implementierung verwendet die jeweils genannte konservative Annahme.

## 1. Scope-Bestätigung: Mehrfachinstallationen in Schritt 1

**Konservative Annahme:** Schritt 1 führt keine Installations-ID als Eingabefeld ein, weil die verbindlich geforderten Anbindungsdaten nur Name, App-ID, Private Key und Webhook Secret sind. Mehrere Anbindungen derselben App sind durch getrennte serverseitige GUIDs unterscheidbar; die echte Erkennung und Speicherung der Installation↔Repository-Zuordnung ist Schritt 4.

**Zu bestätigen:** Ist diese Interpretation für Schritt 1 ausreichend, oder soll bereits die Admin-API eine explizite Installation-ID/Installationszuordnung aufnehmen?

## 2. Formale reale End-to-End-Abnahme

**Technischer Stand:** Eine reale HTTP-End-to-End-Abnahme wurde in der Sandbox mit einem tatsächlich gestarteten StatusServer erfolgreich durchgeführt (CRUD, AuthZ, Dateipersistenz, Klartextprüfung und Neustart; siehe `test-results.md`). Der GitHub-Installations-Token-Bezug wurde zusätzlich gegen ein signaturprüfendes abgesichertes HTTP-Gegenstück automatisiert nachgewiesen. Es wurden keine echten GitHub-App-Credentials verwendet.

**Zu bestätigen:** Gilt diese technisch reale Sandbox-Abnahme als ausreichende Abnahme für Schritt 1, oder wünscht der Anwender eine zusätzliche manuelle/produktive Abnahme mit einer real registrierten GitHub App und echten GitHub-Credentials?

## 3. Betriebsentscheidung Master-Schlüssel (optional, nicht blockierend)

**Konservative Implementierung:** Ohne Konfiguration erzeugt der Server eine besitzerexklusiv geschützte `master.key` im SecretStorage-Verzeichnis. Produktiv dokumentiert ist die stärkere Variante `SecretStorage:MasterKey` außerhalb der Datenablage.

**Zu bestätigen:** Soll diese dokumentierte Wahlfreiheit so bleiben, oder soll der Server später obligatorisch ohne lokalen Schlüsseldatei-Fallback betrieben werden?
