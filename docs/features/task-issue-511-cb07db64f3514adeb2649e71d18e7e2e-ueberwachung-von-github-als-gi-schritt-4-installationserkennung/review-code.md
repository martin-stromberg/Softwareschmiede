# Code-Review — Schritt 4: Installationserkennung

**Status: Keine Befunde**

## Geprüfte Aspekte

- **EF-Core-Persistenz:** Neue Entitäten werden über das DbSet (statt Navigationsauflistung) hinzugefügt — begründet kommentiert, da EF Core Entitäten mit explizit gesetztem Guid-Schlüssel sonst als vorhanden behandelt (im Testlauf als `DbUpdateConcurrencyException` aufgefallen und behoben).
- **Idempotenz:** Upsert- und Reconcile-Pfade sind wiederholbar ohne Nebenwirkungen (Test: zweiter unveränderter Abgleich erzeugt keine Änderungen); erneutes Hinzufügen aktualisiert Namen statt zu duplizieren; Batch-interne Duplikate werden gruppiert.
- **Fehlersemantik:** Webhook-Verarbeitung best-effort nach durabler Ablage — 202-Quittierung bleibt unberührt (Integrationstest); API-Fehler im Abgleich verändern den Bestand nicht und werden als Ergebnis statt Ausnahme gemeldet (Test).
- **Geheimnisse:** Keine neuen Secret-Pfade; Tokens werden nicht persistiert; Logs enthalten nur technische Kennungen.
- **Kaskadierung:** Löschen einer Anbindung/Installation entfernt abhängige Zeilen per FK-Cascade; Fremdanbindungen bleiben unberührt (Test).
- **Hintergrunddienst:** Konfigurierbar, fail-safe, kein Host-Abbruch, in Tests deaktiviert; kein toter Code (ungenutzter `PeriodicTimer` im Review entfernt).
- **Formatierung:** `dotnet format Softwareschmiede.slnx --verify-no-changes` fehlerfrei.

## Befunde

Keine.
