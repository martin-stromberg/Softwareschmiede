# Testergebnisse — Schritt 3: Serverseitiger Ereignisausbau II

## Build

- `dotnet build Softwareschmiede.slnx`: **0 Fehler**.
- Verbleibende Warnungen: ausschließlich bereits vorhandene NU1902/NU1903-Hinweise auf ASP.NET-Identity-Pakete in StatusServer-/IntegrationTest-Projekten. Der Schritt führt keine neuen Pakete ein.
- Die zuvor während des Usability-Fixes kurz sichtbare XML-Dokumentationswarnung zu den neuen optionalen Formularparametern wurde durch Ergänzung der `<param>`-Kommentare behoben; der finale Vollbuild meldet dafür keine Warnung mehr.

## Formatierung

- `dotnet format Softwareschmiede.slnx --verify-no-changes`: **Exitcode 0**, keine Formatierungsabweichung.

## StatusServer-Tests

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj
```

Ergebnis: **291 erfolgreich, 0 fehlgeschlagen, 0 übersprungen, gesamt 291**, Dauer ca. 8 s.

Darunter insbesondere:

- hermetische Reconciliation-Tests für Issue-/PR-Zustandsübergänge, Issue-Kommentare, Inline-Review-Kommentare, eingereichte Reviews, Dependabot-Zustände und Workflow-Runs,
- Pagination- und Rate-Limit-/Checkpoint-Tests der Reconciliation,
- direkte Dedup-Proben zwischen bereits gelieferten Webhooks und späterer API-Rekonstruktion,
- wiederholte close/reopen/close-Verläufe mit eigenständigen Zeitpunkten sowie übergangsspezifischem Issue-`state_reason` und PR-Merge-Diskriminator,
- reale Review-Payloads ohne `created_at`/`updated_at` mit `submitted_at`-Fallback,
- atomare, eindeutige, monotone und neustartfeste `ServerSequence` je Transportstrom,
- Migration und Backfill der Bestandsdaten auf klassische Consumer-Streams,
- disjunkte klassische/smarte Pull-Mengen, fehlende Deklaration als klassisch, Token-Mismatch und unbekannte Deklarationen als HTTP 400,
- Cross-Consumer-Claim/Release/Completion als informationsarme HTTP 404,
- Admin-Token-UI einschließlich Consumer-Spalte, Consumer-Auswahl und Formularvorbelegung bei Validierungsfehlern.

## Stabile App-Testlane

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis: **3243 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, gesamt 3246**, Dauer 3 min 57 s.

Die drei Überspringungen sind die bereits bekannten plattformbedingten Tests:

- `ResolveShutdownCommand_Linux_RemainsUnchanged`
- `ResolveShutdownCommand_MacOS_RemainsUnchanged`
- `Open_OnNotWindows_ThrowsPlatformNotSupportedException`

Die Lane enthält die angepassten Pullclient-Tests mit expliziter klassischer Consumer-Deklaration in Pending-Query sowie Claim-, Release- und Completion-Bodies.

## Integrationstests

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj
```

Ergebnis: **464 erfolgreich, 0 fehlgeschlagen, 0 übersprungen, gesamt 464**, Dauer 57 s.

## Usability-/Screenshot-Nachweis der serverseitigen Admin-UI

Die HTML-Token-Verwaltung wurde nicht über einen dauerhaft geänderten E2E-Test, sondern über den produktiven Composer gerendert und in Microsoft Edge headless gesichtet:

- HTML-Nachweis: `artifacts/status-server-token-ui/token-page.html`
- finaler Screenshot: `artifacts/status-server-token-ui/token-page.png`

Die Sichtprüfung des finalen Screenshots zeigt die Consumer-Spalte mit lesbaren Ausprägungen, das Auswahlfeld mit klassischer Vorauswahl, den erklärenden Hinweistext, kein Layoutproblem und keine technische Rohbezeichnung in der Benutzerführung. Der `artifacts/`-Pfad ist git-ignoriert; die Bewertung ist in `review-usability.md` dokumentiert. Zusätzlich ist die Fehlerfall-Vorbelegung von Label und Consumer-Art in `AdminTokenTests` automatisiert belegt.

## Nicht vollständig ausgeführte OS-Interface-Gesamtlane

Die vollständige `Category=OsInterface`-Lane wurde nicht erneut ausgeführt. Schritt 3 ändert keine WPF-Oberfläche und keinen OS-/ConPTY-/Clipboard-/Prozesspfad; die maßgebliche UI-Änderung ist die serverseitige HTML-Admin-Seite und wurde wie oben gerendert sowie sichtgeprüft. Die für diese Umgebung vorgeschriebene stabile Lane (`Category!=OsInterface`) ist vollständig grün.

## Abnahme gegen die Akzeptanzpunkte

| Akzeptanzpunkt | Nachweis |
|---|---|
| Reconciliation erkennt webhook-äquivalent neben Erstellungsereignissen auch die geforderten Zustandsübergänge und späten Abschlussfälle | StatusServer-Reconciliation- und Dedup-Tests grün |
| Scanfenster, Pagination, Rate-Limit- und Checkpoint-Verhalten je Ressourcenart sind definiert und geprüft | API-Design-Dokument, Hilfe, Server-README sowie Pagination-/Rate-Limit-Tests grün |
| Persistente, strikt monotone und eindeutige serverseitige Sequenz je logischem Transportstrom | SQLite-Upsert-Implementierung, Migrations-/Neustarttests grün |
| Consumer-/Token-Trennung mit disjunkten Auftragsmengen und serverseitig authoritativer Zuordnung | Contract-, Store-, Endpoint- und Admin-Tests grün |
| Fehlende Deklaration klassisch, smarte Tokens fail-closed, unbekannte Deklarationen abgelehnt | Explizite Endpointtests grün |
| Klassischer Modus und bestehender Pullclient bleiben kompatibel | Stabile App-Lane und Integrationstests grün |
| Dokumentation, Release Notes, Reviews, Lizenzprüfung und Formatierung | Artefakte im Feature-Verzeichnis; Formatprüfung Exitcode 0 |

## Ergebnis

Alle für diesen Schritt erforderlichen automatisierten Fachnachweise sowie die dokumentierte Sichtprüfung der geänderten Admin-HTML-Seite sind bestanden.
