# Technische Dokumentation — Schritt 9: Koexistenz, Deduplizierung und Modusauswahl

## Architekturüberblick

Zwei Eingangswege liefern GitHub-Beobachtungen in denselben SCM-Ereigniskern:

1. **Inbox-/Pull-Weg**: `ScmEventMonitoringService` pollt pro Plugin (GitHub: verknüpfte Referenzen, repository-weite Enumeration, Notifications-Inbox).
2. **GitHub-App-Weg**: GitHub-Webhooks → StatusServer (Pufferung als SCM-Arbeitsaufträge) → `ScmWorkOrderPullService` holt sie ab und gibt sie über `ScmEventStore.AcceptPushedObservationAsync` in denselben Kern.

## Schlüsselkomponenten

- **`ScmObservationMode`** (`src/Softwareschmiede/Domain/Enums/`): int-Enum `InboxPull` (0, Standard) / `GitHubApp` (1); persistiert über `AppSettingService` (`scm.observation.mode`) nach dem int-enum-Muster.
- **`ScmObservationModeService`** (scoped, `IsInboxPullReplacedAsync`): entscheidet pro Überwachungszyklus live, ob der Pull für GitHub ruht — nur bei Modus `GitHubApp` UND bestätigt vollständiger Einrichtung (`IGitHubAppAdminService.GetStatusAsync` → `IsComplete`). Jeder negative/unsichere Fall (unvollständig, Server nicht erreichbar, Fehler) ist konservativ: Pull bleibt aktiv.
- **`ScmEventMonitoringService`**: Plugin-Schleife überspringt GitHub (`continue`), wenn `IsInboxPullReplacedAsync` true liefert; andere Provider unberührt.
- **Dedup im Kern**: `EventKey` (ContentKey/Revision/BodyHash) ist wegübergreifend identisch, weil der serverseitige Webhook-Transformer dieselben schlüsseltragenden Felder befüllt (`LastEditedAt: null` → Revision == CreatedAt). Eindeutiger Index auf `ScmIncomingEvent.EventKey` ist die authoritative Grenze; `AcceptPushedObservationAsync` fängt den Rennfall (SQLite-Fehler 19 in `DbUpdateException`) ab, leert den ChangeTracker und löst das bestehende Ereignis auf — „zuerst gewinnt", kein Führungsweg.
- **UI**: `ScmObservationModeOptions` (Muster wie `ScmAccountModeOptions`), Auswahl in Einstellungen → Automatisierung → Remote-Übersicht mit zustandsabhängigem Hinweistext (`ScmObservationModeHint`): neutral im InboxPull-Modus, Warnung bei GitHubApp ohne bestätigte Einrichtung.

## Dokumentierte Entscheidungen

- **Keine Zeilenenden-Normalisierung** im BodyHash: beide Wege hashen denselben bei GitHub gespeicherten Text (SHA-256 UTF-8); Restrisiko bewusst akzeptiert, im Test `BodyHash_DifferingLineEndings_ShouldDiffer_DocumentedDecision` festgehalten.
- **Lebenszyklus der Entscheidung**: bewusst zyklisch statt einmalig beim Start — ein Serverausfall oder eine nachträglich entfernte Einrichtung reaktiviert den Abruf von selbst (kein Ereignisverlust).

## Testinfrastruktur-Robustheit

`ProcessWindowEnumeration.MakeTopmost` (verdrahtet in `WpfTestBase.WaitOnRealMainwindow`) hebt Test-Hauptfenster in die Topmost-Band: Auf Entwickler-Desktops mit maximierten Fremdfenstern landeten echte FlaUI-Mausklicks sonst auf dem verdeckenden Fenster, weil `SetForegroundWindow` der Foreground-Sperre unterliegt und der Invoke-Fallback für fensterlose WPF-Controls (`NativeWindowHandle == 0`) nicht greift. Endet mit dem Schließen der Testanwendung.
