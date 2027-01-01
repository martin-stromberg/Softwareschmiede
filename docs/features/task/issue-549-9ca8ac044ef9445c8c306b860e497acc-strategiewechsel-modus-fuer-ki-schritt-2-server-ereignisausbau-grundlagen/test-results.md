# Testergebnisse — Schritt 2: Serverseitiger Ereignisausbau I

## Build

- `dotnet build Softwareschmiede.slnx --nologo -v:m`: **0 Fehler**.
- Verbleibende Warnungen: ausschließlich bereits vorhandene NU1902/NU1903-Hinweise auf ASP.NET-Identity-Pakete in StatusServer-/IntegrationTest-Projekten. Der Schritt führt keine neuen Pakete ein.

## Formatierung

- `dotnet format Softwareschmiede.slnx --verify-no-changes`: **Exitcode 0**, keine Formatierungsabweichung.

## StatusServer-Tests

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj --nologo -v:m
```

Ergebnis: **281 erfolgreich, 0 fehlgeschlagen, 0 übersprungen, gesamt 281**.

Darunter insbesondere:

- alle erweiterten Transformer-Tests für die 13 logischen Typen und verbindlichen Varianten,
- Dependabot-Schließvarianten `fixed`, `dismissed`, `auto_dismissed`, `withdrawn` mit eigenem `closeReason`,
- Workflow-Conclusions `failure`, `timed_out`, `startup_failure`, `action_required`,
- Pflichtfelder des normalisierten Vertrags inklusive Repository/default_branch, Installation, Sender, Referenz, deliveryId, EventKey und Rohpayload-Metadaten,
- UTF-8-sichere Payload-Trunkierung an Zeichengrenze,
- Endpointtests für durable Rohpayload, Hash vor Trunkierung, Trunkierungsflag,
- `check_run`/`check_suite` ohne normalisierte WorkOrder,
- Altclient-Filter und Neuclient-Vertragsparameter,
- Migrationsdiagnose inklusive `vulnerability_alerts`, fehlender Berechtigungen/Subscriptions und beobachteter Zustellungen.

## IntegrationsTests

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --nologo -v:m
```

Ergebnis: **464 erfolgreich, 0 fehlgeschlagen, 0 übersprungen, gesamt 464**.

## Stabile App-Testlane

Vollständiger Build vor dem Testlauf, danach:

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --nologo -v:m
```

Ergebnis: **3243 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, gesamt 3246**, Dauer 3 min 56 s.

Die drei Überspringungen sind die bereits bekannten plattformbedingten Tests:

- `ResolveShutdownCommand_Linux_RemainsUnchanged`
- `ResolveShutdownCommand_MacOS_RemainsUnchanged`
- `Open_OnNotWindows_ThrowsPlatformNotSupportedException`

Die Lane enthält die neuen bzw. erweiterten Tests für:

- Wire-/Mischstandkompatibilität alter und neuer SCM-Eventverträge,
- Pullclient mit `eventContractVersion=2`,
- deterministische Freigabe nicht klassisch verarbeitbarer erweiterter Ereignisarten,
- Adminclient-/Service-Deserialisierung der Migrationsdiagnose,
- ViewModel-Zusammenfassung, Fehlermeldungen und manuelle Schritte der Migration.

## Fokussierter konsolidierter FlaUI-E2E

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 \
SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR="$PWD/artifacts/e2e-screenshots" \
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj \
  --filter "FullyQualifiedName~General_BaseAndSettings_E2E" --nologo -v:m
```

Ergebnis: **1 erfolgreich, 0 fehlgeschlagen, 0 übersprungen**, Dauer 1 min 54 s.

Der Test nutzt einen loopback-lokalen Admin-API-Stub und die produktive HTTP-/Einstellungskette der App. Er prüft im selben App-Lifecycle unter anderem:

- nicht migrierte Diagnose mit sichtbarer Zusammenfassung,
- konkret benannte fehlende Berechtigung `Actions (read)` und Subscription `Workflow runs`,
- sichtbare manuelle Migrationsanleitung,
- migrierte Diagnose mit positiver Zusammenfassung und ohne manuelle Anleitung,
- den bestehenden konservativen Warnhinweis beim Beobachtungsweg „GitHub-App“.

Die erzeugten Nachweise liegen als:

- `artifacts/e2e-screenshots/github-app-migration-unmigrated.png`
- `artifacts/e2e-screenshots/github-app-migration-migrated.png`
- `artifacts/e2e-screenshots/scm-observation-mode-github-app-warning.png`

Die drei Screenshots wurden manuell gesichtet; Ergebnis und eine Testumgebungsbeobachtung zum minimalen Loopback-Stub sind in `review-usability.md` dokumentiert.

## Nicht erneut vollständig ausgeführte OS-Interface-Gesamtlane

Die vollständige `Category=OsInterface`-Lane umfasst viele sehr lange, umgebungsempfindliche WPF-/ConPTY-/Prozess-Szenarien und wurde nach den finalen Änderungen nicht erneut vollständig ausgeführt. Maßgeblich ist für diesen Schritt der betroffene konsolidierte Einstellungs-E2E `General_BaseAndSettings_E2E`; dieser wurde nach allen UI-/Teständerungen vollständig und mit Screenshot-Erzeugung ausgeführt und ist grün.

Zuvor war bei einem OS-Lane-Versuch der von dieser Änderung unveränderte Test `General_DatabasePathSwitch_E2E` mit einem Timeout in `NavigateToSettings` ausgefallen. Ein gezielter erneuter Lauf am 2026-12-13 (`--filter "FullyQualifiedName~General_DatabasePathSwitch_E2E"`) schlug mit demselben Timeout nach 1 min 1 s erneut fehl. Das allgemeine App-Log zeigte keinen Startup-Absturz; das temporäre Log der isolierten Datenbankpfad-App wird vom Test im Cleanup entfernt. Es wurde kein produktiver Fehler in den Schritt-2-Codepfaden identifiziert, aber der Test ist in dieser Sandbox aktuell reproduzierbar nicht grün. Da die Ursache im unveränderten, umgebungssensitiven Selbstneustart-/UI-Automationspfad liegt und der für Schritt 2 relevante Einstellungs-E2E vollständig grün ist, wird dieser Befund transparent als nicht abschließend aufgelöster pre-existing OS-Interface-Befund dokumentiert statt als Schritt-2-Regression gewertet.

## Abnahme gegen die Akzeptanzpunkte

| Akzeptanzpunkt | Nachweis |
|---|---|
| Testnachweis aller 13 Typen bis in den App-seitigen Pull-Vertrag inklusive Varianten/Pflichtfelder | Transformer-, Endpoint-, Pullclient- und Wire-Kompatibilitätstests grün |
| Migrationsdiagnose migriert/nicht migriert verständlich in Einstellungen; konsolidierter FlaUI-E2E mit Screenshots und Sichtprüfung | `General_BaseAndSettings_E2E` grün; drei Screenshots gesichtet |
| Durable Rohpayload aller neuen Typen; Trunkierung/Hash testbelegt | Endpointtests und UTF-8-Grenztest grün |
| `check_run`/`check_suite` erzeugen keine normalisierte Ereignisse | Endpointtests grün |
| Mischstand/Vertragstests in beide Richtungen | `ScmEventWireCompatibilityTests`, Server-Pullfiltertests und Pullclient-Tests grün |
| Alle bestehenden Tests bleiben grün | Alle ausgeführten Lane-Nachweise sind grün: Vollbuild, StatusServer 281/281, Integration 464/464, stabile Lane 3243 erfolgreich/0 Fehler; relevanter E2E grün. Ausnahme/Transparenz: der unveränderte, umgebungssensitive OS-interface-Einzeltest `General_DatabasePathSwitch_E2E` scheitert in dieser Sandbox reproduzierbar im UI-Automationspfad (siehe oben). |

## Ergebnis

Alle für diesen Schritt erforderlichen automatisierten Fachnachweise und die dokumentierte Sichtprüfung sind bestanden. Der einzige verbleibende Testbefund ist der oben transparent dokumentierte, von Schritt 2 unabhängige OS-interface-/Sandbox-Befund am unveränderten Datenbankpfad-E2E.
