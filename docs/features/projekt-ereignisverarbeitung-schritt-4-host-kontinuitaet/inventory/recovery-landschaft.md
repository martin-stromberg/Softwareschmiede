# Ist-Stand: Recovery-Landschaft und Watchdog-Lücke

## Vorhandene Wiederanstoß-Mechanik (ereignisgetrieben, nicht periodisch)

| Mechanismus | Auslöser | Reichweite |
|---|---|---|
| `RunPendingWorkRescanAsync` (Manager, Z. 767–849) | Anwendungsneustart (Z. 1040), Pluginwechsel-Commit (Z. 707), Quarantäne-Aufhebung | Alle Projekte mit durablem pending/Delivered/Processing-Stand oder Zwischenprompts; schalterbewusst (deaktivierte Projekte nur bei Zwischenprompt-Ausnahme; Completing ausgenommen) |
| `SchedulePendingWorkRecoveryRequeue` (RecoverySupervisor) | Transienter Fehler des Rescans | Max. 5 Versuche à 500 ms — kurzlebig, kein Dauerschutz |
| `EnsureQuarantineReaper` (RecoverySupervisor) | Quarantäne entsteht | Läuft nur solange Quarantänen existieren |
| `NotifyEventIngestedAsync` / `NotifyUserPromptEnqueuedAsync` | Externes Ereignis / Anwenderaktion | Einzelnes Projekt |

## Die Lücke

Kein Mechanismus feuert **periodisch ohne externes Ereignis**. Konkrete Verlustszenarien:

1. Host stirbt still (Catch-Block-Escape, Befund host-lebenszyklus.md): Registry-Eintrag mit
   abgeschlossenem RunTask bleibt; unquittierte Ereignisse stehen durable auf
   Delivered/Processing/Pending — der nächste Wiederanstoß erfolgt frühestens beim nächsten
   externen Ereignis oder App-Neustart.
2. Turn-blockierter Host: RunTask läuft (blockiert im Turn), ist für die Registry „aktiv" —
   selbst ein Rescan würde nur `NotifyEventsAvailable` auf einen blockierten Host wirken,
   der die Weckung nie abarbeitet. Der Watchdog muss Turn-Blockaden als eigenen Zustand
   erkennen (ergänzend zum in-band Timeout im Host).
3. `SchedulePendingWorkRecoveryRequeue` endet nach 5 Fehlversuchen mit LogError — danach
   nichts mehr (AK5-Schweigen).

## EnsureHost-Verhalten (Registry, Z. 39–66)

Bei erneutem Aufruf wird ein Eintrag mit abgeschlossenem RunTask ersetzt und der Host neu
gestartet — der Wiederbelebungsweg existiert also, er wird nur nie von selbst ausgelöst.
Ein periodischer Watchdog kann daher schlank auf `RunPendingWorkRescanAsync` aufsetzen:
Die Schalter-Gates (deaktivierte Projekte, Zwischenprompt-Ausnahme, Completing) sind dort
bereits vollständig und korrekt implementiert — der Watchdog erbt sie, statt sie zu
umgehen (kritische Randbedingung aus Schritt 1).

## Anwender-Sichtbarkeit (AK5-Vehikel)

`SmartOrchestrationRuntimeStatus` (Application/Services) ist das etablierte Vehikel:
thread-sicher, `Changed`-Event, unabhängige Slots (Pull-Fehler via `ReportError`/`Clear`,
Quarantäne via `ReportQuarantine`/`ClearQuarantine`), UI-Anzeige in
`SettingsViewModel` Z. 596–636 als verständliche Laufzeitdiagnose im Einstellungsbereich
der smarten Orchestrierung. Der Status ist als Singleton in der App registriert und dem
Manager injizierbar (bereits heute für die Quarantäne-Spiegelung verdrahtet).
