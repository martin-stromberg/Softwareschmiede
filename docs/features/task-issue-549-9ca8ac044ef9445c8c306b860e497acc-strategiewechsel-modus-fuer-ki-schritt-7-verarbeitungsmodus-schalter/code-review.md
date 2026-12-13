# Code-Review — Schritt 7: Verarbeitungsmodus-Schalter

## Umfang der Prüfung

Geprüft wurden die produktiven Änderungen in:

- `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs`
- `src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs`
- `src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs`
- `src/Softwareschmiede/Application/Services/AppSettingService.cs`
- `src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs`
- `src/Softwareschmiede/Application/Services/ScmEventMonitoringService.cs`
- `src/Softwareschmiede/Application/Services/ScmWorkOrderPullService.cs`
- `src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs`
- `src/Softwareschmiede/Application/Services/ScmCheckpointSupport.cs`
- `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationStreamWatermark.cs`
- `src/Softwareschmiede/Migrations/20261213114509_AddScmProcessingMode.cs`
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`
- `src/Softwareschmiede.App/Views/SettingsView.xaml`
- zugehörige Unit-/Integrations- und FlaUI-E2E-Tests

Zusätzlich wurde `git diff --check` ausgeführt: **ohne Befund**.

## Positivfeststellungen

1. **Fail-closed Gating ist zentralisiert.** `ScmProcessingModeService.ValidateSmartActivationAsync` sammelt alle relevanten Gründe (GitHub-App-Status, Migrationsdiagnose, Repository-Konflikte, Plugin-Zertifizierung) und `ChangeModeAsync` schreibt den smarten Modus erst nach erfolgreicher Prüfung. Dadurch entsteht keine halb persistierte smarte Aktivierung.
2. **Der Moduswechsel ist nicht nur ein Setting-Schreiben.** Beim smart→klassisch-Wechsel werden Resume-Watermark und Modus zuerst durable geschrieben; erst danach wird `BeginControlledCompletionAsync` gestartet. Das entspricht der Race-Schärfung aus dem Plan-Check.
3. **Drain ist persistent und neustartfest.** Der Transition-State liegt am Projekt, wird zusätzlich zur in-memory Markierung vor jeder Batchbildung gelesen und von `RestoreSessionsAsync` auch im klassischen Modus wiederhergestellt.
4. **Keine Vermischung von Recovery und Neuverarbeitung.** Im Drain werden ausschließlich Pending-Ereignisse mit durablem `RedeliveryUncertaintyMarker` erneut gebündelt; neue Pending-Ereignisse bleiben unangetastet.
5. **Harte Modusgrenzen sind früh.** Der klassische Monitoring- und Work-Order-Pull verlassen im smarten Modus vor Plugin-/Inbox-/Enumerationsarbeit; der smarte Pull ist umgekehrt nur im produktiven smarten Modus aktiv und deklariert den smarten Consumer.
6. **Neuverarbeitung ist doppelt abgesichert.** Die durable Stream-Watermark dokumentiert monotone Serversequenzen; der klassische Resume-Watermark wird zusätzlich als Floor auf Content-, Inbox- und Enumerations-Checkpoints angewendet.
7. **Zertifizierung bleibt realitätsnah und fail-closed.** Die Versionsprobe nutzt die native Executable-Auflösung und direkten Prozessstart ohne Shell/Shims; unbekannte Plugins, fehlende Executables, Timeouts und Versionsabweichungen werden abgelehnt.
8. **UI-Persistenz ist getrennt.** Die ComboBox-Auswahl ändert zunächst nur Sichtbarkeit; der persistierte Modus steuert Statusanzeigen wie „aktiviert (smart)“. Ausgeblendete klassische Werte werden nicht gelöscht.
9. **Fehlerdarstellung wurde korrigiert.** Das ErrorBanner besitzt Textumbruch; der E2E enthält Bounding-Box-Assertions gegen horizontales/vertikales Herauslaufen.
10. **Migration ist bestandsfreundlich.** Fehlende Moduswerte werden explizit klassisch geschrieben; die neue Watermark-Tabelle besitzt einen längenstabilen eindeutigen Hashindex.

## Bewusst akzeptierte Grenzen / Nichtblocker

1. **Externer Turnzustand nach hartem Prozessabbruch:** Wenn der Prozess mitten in einem externen Agenten-Turn gewaltsamt endet, kann die Anwendung den externen internen Zustand nicht beweisen. Der durable Speicher und die Redelivery-Markierung sind führend; das ist bereits im Plan-Check als technische Grenze dokumentiert.
2. **Runtime-Status ist prozessintern:** `SmartOrchestrationRuntimeStatus` ist bewusst ein singleton Status der laufenden Anwendung. Nach einem Neustart entsteht ein weiterhin bestehender Fehler beim nächsten smarten Pull erneut. Das entspricht der Anforderung und vermeidet falsche persistierte Zustände.
3. **Quickes Zurückschalten während eines Drains belebt die alte Session nicht wieder.** Diese konservative Entscheidung ist im Plan-Check ausdrücklich festgelegt und verhindert Mehrdeutigkeit zwischen alter und neuer Session.
4. **`SettingsViewModel` enthält weiterhin viele Settings-Verantwortlichkeiten.** Das ist Bestandsstruktur und wurde für diesen Schritt nicht umgebaut; die neue moduskritische Logik ist zumindest in einen eigenen Service ausgelagert.

## Befunde

Keine offenen Blocker und keine offenen Major-/Minor-Findings.

## Ergebnis

**Bestanden.** Die Implementierung entspricht Plan und Plan-Check. Die zentralen Risiken (Teilpersistenz, Modus-Race, klassischer Fallback, klassische Neuverarbeitung, Shim-/Versionsumgehung, Datenverlust beim Drain) sind durch Entwurf und Tests adressiert.
