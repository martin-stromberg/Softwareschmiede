# Code-Review — Schritt 9: End-to-End-Härtung

Stand: 2026-12-13

## Prüfumfang

Manuell gelesen und gegen die Vertragsanforderungen geprüft wurden insbesondere:

- `src/Softwareschmiede/Application/Services/OrchestrationRetentionService.cs`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationEventStore.cs`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs`
- `src/Softwareschmiede/Application/Services/ScmWorkOrderEventIngestionService.cs`
- `src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs`
- `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationProcessedEventMarker.cs`
- `src/Softwareschmiede/Migrations/20261213154732_AddOrchestrationRetentionMarkers.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookDeliveryRetentionService.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookDeliveryRetentionBackgroundService.cs`
- `server/Softwareschmiede.StatusServer/Program.cs`
- die zugehörigen Retentions-, Migrations-, Dedup-, Architektur- und manuellen Regressionstests.

## Positivbefunde

1. **Atomarer Neuverarbeitungsschutz:** Die inhaltsfreie Marke wird in derselben SQLite-Transaktion wie die durable Ereignisaufnahme geschrieben (`ProjectOrchestrationEventStore.cs`, Aufnahmebereich um Zeilen 66–121). Dadurch existiert kein Zustand „Payload durable, Dedup-Schutz fehlt" im normalen Verarbeitungspfad.
2. **Inhaltsfreie Marker sind minimal:** `ProjectOrchestrationProcessedEventMarker` enthält nur Projektbezug, EventKey, DeliveryId, ServerSequence und Aufnahmezeitpunkt — keine Titel, Logins, Normalized-/Rohpayloads oder Sessioninhalte.
3. **Migration ist bestandsdatenfest:** Die Migration bringt eine echte Altbestandsdatenbank zunächst auf die Vormigration, füllt dort eine durable Ereigniszeile und migriert danach weiter; `OrchestrationRetentionMigrationTests` prüft Backfill und Feldgleichheit statt nur das leere Schema.
4. **Klassischer und smarter Pfad sind beide retentionfest:** `ScmWorkOrderEventIngestionService` prüft EventKey und DeliveryId gegen die Marker, bevor klassisch erneut verarbeitet wird; `SmartOrchestrationIngestionService` bestätigt eine bereits markierte Zustellung idempotent transportseitig, ohne Payload erneut aufzunehmen.
5. **Retention löscht nur terminale Daten:** Die App-Retention filtert strikt auf `Completed` und `CompletedUtc < cutoff`; Pending/Delivered/Processing und genau am Stichtag liegende Datensätze bleiben erhalten. Die Löschung erfolgt mengenbasiert per `ExecuteDeleteAsync`.
6. **Sessiondatenbesitz ist eng begrenzt:** Die Verzeichnis-Retention akzeptiert nur GUID-Namen im erwarteten `N`-Format unter dem bekannten Sessionwurzelverzeichnis und schützt aktive Hosts sowie Projekte mit persistierter `OrchestrationSessionId`.
7. **Server-Retention ist datensparsam ohne Dedup-Verlust:** Der Server scrubbt nur den Payload-Bytespeicher und behält Delivery-ID, technische Metadaten, Integritäts-Hash und Trunkierungsflag. Die Testprüfung deckt exklusiven Stichtag, Idempotenz und Erhalt der Nachweisdaten ab.
8. **Providergrenze ist wieder sauber:** `GitHubWebhookDeliveryRetentionBackgroundService` liegt im GitHub-Namespace; `server/Softwareschmiede.StatusServer/Scm` enthält keine GitHub-Referenz mehr. Der bestehende Architekturtest läuft wieder grün.
9. **Fehler werden nicht als Erfolg verdeckt:** App- und Server-Retention protokollieren Fehler und wiederholen sie im nächsten Intervall; offene Ereignisse oder aktive Sessions werden im Zweifel nicht gelöscht.

## Befunde und Behebung während des Reviews

### Befund 1 — Providerwissen in SCM-neutraler Retention (behoben)

**Ausgangslage:** Der erste Entwurf ließ `ScmWorkOrderRetentionBackgroundService` zusätzlich die GitHub-Rohpayload-Retention aufrufen. Das verletzte die verbindliche SCM-Neutralität (`ScmWorkOrderArchitectureTests.CentralScmWorkOrderManagementHasNoGitHubDependency`, zunächst rot).

**Behebung:** Neuer providerbezogener `GitHubWebhookDeliveryRetentionBackgroundService`; registriert in `server/Softwareschmiede.StatusServer/Program.cs` neben dem weiterhin SCM-neutralen `ScmWorkOrderRetentionBackgroundService`. Servertests danach: 292/292 grün.

### Befund 2 — `COPILOT_HOME` durfte erst nach durablem Übergangsende gelöscht werden (behoben)

**Ausgangslage:** Der Host löschte das Sessionverzeichnis nach `TeardownSessionAsync` auch dann, wenn das persistente Abschließen des kontrollierten Übergangs fehlgeschlagen war. Damit hätte ein Wiederherstellungslauf eine noch persistierte SessionId auf bereits gelöschte Sessiondaten zeigen können.

**Behebung:** `CompleteControlledCompletionAsync` gibt jetzt zurück, ob kein durabler Session-Verweis mehr besteht. `DeleteSessionRootAfterControlledCompletion` wird nur in diesem Fall ausgeführt (`ProjectOrchestrationSessionHost.cs`, kontrollierter Abschluss um Zeilen 176–184 und 577–628). Der fokussierte Drain-/Löschtest ist danach grün.

### Befund 3 — Speicherbeladung bei großen Retention-Läufen reduziert (behoben)

**Ausgangslage:** `DeleteCompletedBeforeAsync` las zunächst alle zu löschenden Ereigniszeilen samt Payloads in den Arbeitsspeicher.

**Behebung:** Die Löschung erfolgt jetzt als mengenbasiertes `ExecuteDeleteAsync` (`ProjectOrchestrationEventStore.cs`, Zeilen 336–343). Das ist für SQLite geeignet und vermeidet unnötige Payload-Materialisierung bei großen Altbeständen.

### Befund 4 — Sessiondaten-Retention nicht ausreichend fehlerisoliert (behoben)

**Ausgangslage:** Eine Persistenz- oder unerwartete Verzeichnisstörung im synchronen Sessiondatenpfad konnte den `RunOnceAsync`-Gesamtlauf verlassen, obwohl der Vertrag fehlerisolierte Kategorien zusagt.

**Behebung:** Die Kategorie wird in `RunOnceAsync` jetzt eigenständig abgesichert; im Fehlerfall wird nichts gelöscht, der Fehler wird protokolliert und die übrigen bzw. nächsten Retention-Pfade bleiben unbeeinflusst (`OrchestrationRetentionService.cs`, Zeilen 96–113).

### Befund 5 — zwischenzeitlicher Watermark-Testfehler war eine unzulässige Testdaten-Kombination (behoben)

**Ausgangslage:** Eine frühere stabile Lane endete 3444/1/3 mit `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldKeepStreamWatermarkMonotonic` (`Expected ... 7L, but found 5L`).

**Ursachenprüfung:** Der Test erzeugte drei unterschiedliche fachliche Ereignisse mit derselben `DeliveryId` (`delivery-1`). Im realen GitHub-Vertrag identifiziert eine Delivery-ID genau eine Zustellung; diese Kombination ist kein zulässiger Wire-Stand. Der neue retentionfeste Markerabgleich behandelte die späteren Aufträge daher korrekt als bereits verarbeitete Transportzustellung, sodass die Watermark-Erwartung des unrealistischen Testdatensatzes nicht eintreten konnte.

**Behebung:** Der Test verwendet nun je Ereignis eindeutige Delivery-IDs. Die vollständige stabile Lane ist danach 3446/0/3 grün; der konkrete Test wurde zusätzlich dreimal fokussiert wiederholt und blieb grün. Der Befund ist damit kein ungeprüfter Flake und kein Produktivcode-Defekt.

## Verbleibende Beobachtungen (keine Schritt-9-Defekte)

- Der vollständige Build zeigt bestehende Compilerwarnungen in Orchestrierungs-/SCM-Code aus früheren Schritten sowie bekannte NuGet-Sicherheitswarnungen der Identity-Pakete. Es wurden in Schritt 9 keine neuen Pakete oder Projektdateien geändert; diese Warnungen sind transparent in `test-results.md` und `license-check.md` zu dokumentieren, aber keine neue Implementierungsabweichung dieses Schritts.
- Die bekannten pre-existing flaky Tests außerhalb der Orchestrierung wurden gemäß Scope-Ausschluss nicht verändert.

## Ergebnis

Nach den oben genannten Korrekturen wurden keine ungelösten Code-Defekte im Schritt-9-Umfang gefunden. `git diff --check` ist sauber.

**Status:** Code-Review bestanden. Die finalen Ausführungsnachweise sind inzwischen vollständig in `test-results.md` dokumentiert; die unabhängige Gesamtabnahme bleibt ausdrücklich dem Prüfer vorbehalten.
