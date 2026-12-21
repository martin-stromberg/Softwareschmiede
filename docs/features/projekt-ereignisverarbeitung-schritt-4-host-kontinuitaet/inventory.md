# Bestandsaufnahme — Schritt 4: Host-Kontinuität inkl. Turn-Überwachung

Ermittelt am: 2026-01 (Branch `projekt-ereignisverarbeitung-schritt-4-host-kontinuitaet`)
Vorarbeiten: `docs/projects/projekt-ereignisverarbeitung/inventory.md` + `inventory/client-pull-orchestrierung.md` (projektweite Ist-Stand-Analysen, hier nicht wiederholt).

## Detaildokumente

- [inventory/host-lebenszyklus.md](inventory/host-lebenszyklus.md) — RunAsync, Catch-Block-Escape, Teardown-Pfade
- [inventory/sqlite-persistenz.md](inventory/sqlite-persistenz.md) — produktive SQLite-Konfiguration, Lock-Befunde
- [inventory/recovery-landschaft.md](inventory/recovery-landschaft.md) — bestehender Rescan/Reaper/Supervisor, Watchdog-Lücke
- [inventory/test-infrastruktur.md](inventory/test-infrastruktur.md) — Harness-Muster, Fake-Backend, Laufzeitstatus-UI

## Kernbefunde (Zusammenfassung)

1. **Catch-Block-Escape (AK2) — bestätigt:** In `ProjectOrchestrationSessionHost.RunAsync`
   (Zeilen 388–414) ruft der Catch-Block `TeardownSessionAsync()` (Z. 401),
   `RecordLifecycleAuditAsync()` (Z. 402) und `RecordTranscriptAsync()` (Z. 403) ohne eigene
   Absicherung auf. `RecordLifecycleAuditAsync` ist intern abgesichert (Z. 1433 ff.),
   `TeardownSessionAsync` und `RecordTranscriptAsync` sind es nicht: Eine Ausnahme dort
   (z. B. `database is locked` beim Transcript-Schreiben oder ein Teardown-Fehler) entkommt
   dem Catch-Block, verlässt die while-Schleife und beendet `RunAsync` — der angekündigte
   kontrollierte Neustart erfolgt nie, der Host ist still tot (RunTask abgeschlossen).
   Ebenso unabgesichert: der `finally`-Block (Z. 433–461) mit
   `PerformPluginSwitchTerminationResetAsync`/`TeardownSessionAsync`/`CompleteControlledCompletionAsync`.
2. **Kein Turn-Timeout (AK3) — bestätigt:** Alle drei Zustellstellen
   (`SendPromptAndWaitTurnEndAsync` in Z. 652, 723, 988) blockieren unbegrenzt, solange der
   Agentenprozess lebt, aber kein Turn-Ende quittiert. Das Interface
   `IOrchestrationAgentSession` (Infrastructure/Orchestration/IOrchestrationAgentBackend.cs:39)
   kennt keine Frist; Cancellation ist kooperativ und im Schadensfall (hängender Turn) gerade
   nicht wirksam, weil der Agent nicht antwortet.
3. **SQLite ohne Resilienz (AK1) — bestätigt:** `App.xaml.cs:295` —
   `options.UseSqlite($"Data Source={dbPath}")` ohne Busy-Timeout/WAL. Repoweit kein
   `journal_mode`, kein `busy_timeout`, keine Retry-Strategie im Produktivcode
   (Suchmuster `journal_mode|WAL|busy_timeout|DefaultTimeout` in `src/Softwareschmiede` und
   `src/Softwareschmiede.App` ohne Produktivtreffer). Auch das Test-Harness
   (`OrchestrationSessionHarness`) und die Test-Contexts nutzen schlichte Verbindungszeichenfolgen —
   die endogenen `database is locked`-Fehler entstehen unter echter Schreibkonkurrenz
   (Host-Schleife, MCP-Server, Pull-Dienste schreiben nebenläufig auf dieselbe Datei).
4. **Kein periodischer Watchdog (AK4) — bestätigt:** Wiederanstöße existieren nur
   ereignisgetrieben: `RunPendingWorkRescanAsync` nach Anwendungsneustart (Z. 1040),
   Pluginwechsel-Commit (Z. 707) und als begrenzter Recovery-Requeue nach transienten Fehlern
   (`ProjectOrchestrationRecoverySupervisor.SchedulePendingWorkRecoveryRequeue`, max. 5 Versuche
   à 500 ms). Der Quarantäne-Reaper ist ebenfalls nur zustandsgetrieben. Kein Timer/kein
   periodischer Scan: Stirbt ein Host still (Befund 1) oder bleibt durable Arbeit ohne
   Fehlerereignis liegen, geschieht nichts bis zum nächsten externen Ereignis/App-Neustart.
   `ProjectOrchestrationHostRegistry.EnsureHost` (Z. 39–66) ersetzt zwar verwaiste Einträge
   bei erneutem Aufruf — aber nichts ruft EnsureHost ohne externes Ereignis.
5. **Schweigen bei Dauerversagen (AK5) — bestätigt teilweise:** Es existiert ein sichtbarer
   Laufzeitstatus (`SmartOrchestrationRuntimeStatus`) mit zwei unabhängigen Zustands-Slots
   (Pull-Fehler, Quarantäne), UI-eingebunden in `SettingsViewModel` (Z. 596–636). Er wird
   aber weder von der Host-Schleife noch vom Manager bei dauerhaft erfolgloser
   Wiederbelebung gespeist — Host-Dauerfehler stehen nur im projektbezogenen
   `LastUnhandledError` (flüchtig, kein eskalierender Gesamtzustand, keine Anwender-Meldung
   auf Statusebene).

## Bestehende Stärken (nicht erneut zu bauen)

- `RunPendingWorkRescanAsync` ist bereits idempotent, schalterbewusst (deaktivierte Projekte
  werden nicht geweckt; Zwischenprompt-Ausnahme; Completing-Behandlung) und aggregiert
  Einzelprojekt-Fehler — ideale Basis für den periodischen Watchdog.
- Die Recovery-Semantik bei Session-Neustart (ResetUnfinishedToPending, Recovery-Hinweis,
  Unsicherheitsmarker, prompt-only-Absicherung) ist vollständig vorhanden — ein
  Turn-Timeout kann als Session-Neustart mit Unsicherheitsmarker auf diesen Mechanismus
  aufsetzen.
- `FakeOrchestrationAgentBackend` besitzt einen scriptbaren `PromptHandler` mit
  CancellationToken — ein hängender Turn ist damit deterministisch simulierbar.
- Test-Harness `OrchestrationSessionHarness` kapselt Manager+Backend+InMemory-NA-SQLite
  und bietet `WaitForAsync`; `ProjectOrchestrationSmartEnabledTests` zeigen die
  Schalter-Gate-Muster.

## Querschnittsliste (repoweite Muster-Verwendungen)

- `UseSqlite`-Verbindungszeichenfolgen Produktiv: `src/Softwareschmiede.App/App.xaml.cs:295`;
  Design-Time: `SoftwareschmiedeDbContextDesignTimeFactory.cs:12` (kein Lock-Relevanz);
  Tests: `OrchestrationSessionHarness.cs` und zahlreiche Test-Contexts.
- `SendPromptAndWaitTurnEndAsync`-Implementierungen: `CopilotOrchestrationAgentBackend.cs:144`,
  `DevinOrchestrationAgentBackend.cs:240`, `RecordingOrchestrationAgentBackend.cs:124` —
  das Timeout wird host-seitig implementiert (Interface unverändert), daher sind die
  Backend-Implementierungen nicht zu ändern; ihre Cancellation-Semantik bleibt kooperativ.
- Neue/veränderte persistierte Felder: keine geplant (reine Laufzeit-/Konfigurationsänderung;
  Backup-Vollständigkeit daher nicht betroffen). Neue Enum-Mitglieder: keine geplant.
