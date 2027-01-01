# Code-Review — Schritt 9

## Geprüfte Änderungen

- `Domain/Enums/ScmObservationMode.cs` (neu): int-basierter Enum, dokumentiert.
- `Application/Services/AppSettingService.cs`: Getter/Setter nach bestehendem int-enum-Pattern (wie `ScmAccountMode`).
- `Application/Services/ScmObservationModeService.cs` (neu): scoped, `IsInboxPullReplacedAsync(pluginPrefix, ct)` — prüft Modus und `IsComplete` je Zyklus frisch; Fehler/Nicht-erreichbar → konservativ false.
- `Application/Services/ScmEventMonitoringService.cs`: `continue` je Plugin bei ersetztem Pull — greift nicht in BitBucket/other Plugins ein.
- `Application/Services/ScmEventStore.cs`: Rennfall-Behandlung in `AcceptPushedObservationAsync` — fängt `DbUpdateException` mit SQLite-Fehler 19, `ChangeTracker.Clear()`, Auflösung des bestehenden Ereignisses, Rethrow wenn das Ereignis wider Erwarten fehlt.
- `App.xaml.cs`: DI-Registrierung scoped.
- `ViewModels/ScmObservationModeOptions.cs`, `SettingsViewModel`, `SettingsView.xaml`: Auswahl-UI nach dem Muster von `ScmAccountModeOptions` inkl. Zustands-Hinweistext.

## Prüfpunkte

1. **Korrektheit Dedup**: EventKey identisch auf beiden Wegen (Webhook-Transformer setzt `LastEditedAt: null` → Revision == CreatedAt wie im Pull-Weg). Unique-Index ist die einzige Wahrheit; der Rennfall ist ausdrücklich getestet. Korrekt.
2. **Konservative Entscheidung**: Jede negative oder unsichere Statusauskunft führt zu „Pull bleibt aktiv" — niemals umgekehrt. Erfüllt die Nichtverlieren-Anforderung.
3. **Zeilenenden-Entscheidung**: Beide Wege hashen `Body` per SHA256 über identische UTF-8-Bytes; eine Normalisierung ist nicht erforderlich, weil beide Produzenten denselben Rohtext derselben GitHub-Quelle abbilden. Als konservative Annahme dokumentiert (hier und in der technischen Doku).
4. **DI-Lebenszeit**: scoped-Service passt zum zyklischen Monitoring-Aufruf; kein captive dependency.
5. **Formatierung**: `dotnet format --verify-no-changes` sauber.
6. **Konventionen**: int-enum-Persistenz, Bestehende Muster (Settings-Auswahl, Hinweistexte) wiederverwendet statt neu erfunden.

## Ergebnis: bestanden ohne verbleibende Mängel
