# Nutzerklärungen – Entwicklungsschritt 1

Datum: 2026-12-05

1. **Mehrfachinstallationen:** Die konservative Interpretation genügt — Schritt 1 speichert keine explizite Installation-ID; mehrere Anbindungen derselben App werden über serverseitige GUIDs unterschieden. Installation↔Repository-Zuordnung erfolgt in Schritt 4. ✅ Bestätigt.
2. **Formale Abnahme:** Die dokumentierte reale Sandbox-End-to-End-Abnahme gilt als ausreichend; keine zusätzliche produktive Abnahme mit realer GitHub App erforderlich. ✅ Bestätigt.
3. **Master-Schlüssel-Betrieb:** Produktiv ist der Master-Schlüssel ZWINGEND über `SecretStorage:MasterKey` aus der Konfiguration außerhalb der Datenablage zu beziehen. Der lokale `master.key`-Fallback ist nur noch als Entwicklungsmodus zulässig. ⚠️ Erfordert Nachbesserung — als Korrekturanforderung an den Lifecycle übergeben.
