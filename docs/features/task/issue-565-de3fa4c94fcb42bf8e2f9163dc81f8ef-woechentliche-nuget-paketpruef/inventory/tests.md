# Inventar: Tests und Ausgangszustand

## Zweck

Dieses Dokument sichert den Test-Ausgangszustand vor den wöchentlichen NuGet-Aktualisierungen. Es beschreibt die ausgeführten Testlanes, die tatsächlichen Ergebnisse, bereits vorhandene Fehlschläge sowie die Testabdeckung rund um die beiden Update-Subsysteme.

## Ausführungsumgebung

- Rechner: `DESKTOP-CM8OBSG`
- Betriebssystem laut `dotnet --info`: Windows `10.0.26300`, `win-x64`
- .NET SDK: `11.0.101`
- .NET Runtime/Host: `11.0.1`
- Relevanter Runtime-Eintrag: `Microsoft.WindowsDesktop.App 11.0.1` (für die WPF-Tests erforderlich)
- Git-HEAD: `fee62510d6cbc0bdc1ee217d9585d1370943cf7f`
- Branch: `task/issue-565-de3fa4c94fcb42bf8e2f9163dc81f8ef-woechentliche-nuget-paketpruef`
- Die vollständige Ausgabe liegt in [test-results/dotnet-info.txt](test-results/dotnet-info.txt); der HEAD in [test-results/git-head.txt](test-results/git-head.txt).

Die Testläufe erfolgten auf dem unveränderten Ausgangsstand. Es wurden keine Produktivdateien, Projektdateien oder Paketversionen geändert.

## Build-Ausgangszustand

Vor den Tests wurde die Solution in `Debug` vollständig gebaut. Ergebnis:

- Build erfolgreich
- `0` Warnungen
- `0` Fehler
- Dauer laut Log: `00:00:20.33`
- Exitcode: `0`

Nachweise:

- [test-results/build-debug.log](test-results/build-debug.log)
- [test-results/build-debug.exitcode](test-results/build-debug.exitcode)

Das ist wichtig, weil die drei unten genannten Fehlschläge der regulären Desktop-Tests nicht durch einen fehlgeschlagenen oder unvollständigen Build erklärt werden.

## Ausgeführte Testlanes

Die Ausführung folgte der projekteigenen Trennung:

1. reguläre Desktop-Tests ohne OS-interface-markierte Tests (`Category!=OsInterface`),
2. reguläre Integrationstests ebenfalls ohne OS-interface-markierte Tests (`Category!=OsInterface`),
3. StatusServer-Tests,
4. separate OS-interface-Lanes (`Category=OsInterface`) für `Softwareschmiede.Tests` und `Softwareschmiede.IntegrationTests` mit echten Prozessen, Fensterautomation und anderen Betriebssystem-Berührungen.

Für die automatisierte Ausführung in dieser Sandbox war `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt. Dadurch werden die bekanntermaßen sandbox-inkompatiblen ConPTY-Tests kontrolliert als übersprungen gemeldet, statt mit Timeout zu fehlschlagen. Alle `dotnet test`-Aufrufe bauten bzw. nutzten den zuvor vollständig gebauten Debug-Stand; es wurde bewusst nicht mit `--no-build` gearbeitet.

Reproduktionsform der verwendeten Lanes (Ergebnisverzeichnisse relativ zur Projektwurzel):

```bash
dotnet build Softwareschmiede.slnx -c Debug

SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj \
  --filter "Category!=OsInterface" \
  --logger "trx;LogFileName=test-results-regular-tests.trx" \
  --logger "console;verbosity=normal" \
  --results-directory "docs/features/task/issue-565-de3fa4c94fcb42bf8e2f9163dc81f8ef-woechentliche-nuget-paketpruef/inventory/test-results/trx/softwareschmiede-tests"

SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj \
  --filter "Category!=OsInterface" \
  --logger "trx;LogFileName=test-results-regular-integration.trx" \
  --logger "console;verbosity=normal" \
  --results-directory "docs/features/task/issue-565-de3fa4c94fcb42bf8e2f9163dc81f8ef-woechentliche-nuget-paketpruef/inventory/test-results/trx/integration-tests"

SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj \
  --logger "trx;LogFileName=test-results-regular-statusserver.trx" \
  --logger "console;verbosity=normal" \
  --results-directory "docs/features/task/issue-565-de3fa4c94fcb42bf8e2f9163dc81f8ef-woechentliche-nuget-paketpruef/inventory/test-results/trx/statusserver-tests"

SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj \
  --filter "Category=OsInterface" \
  --logger "trx;LogFileName=test-results-os-interface-tests.trx" \
  --logger "console;verbosity=normal" \
  --results-directory "docs/features/task/issue-565-de3fa4c94fcb42bf8e2f9163dc81f8ef-woechentliche-nuget-paketpruef/inventory/test-results/trx/softwareschmiede-os"

SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj \
  --filter "Category=OsInterface" \
  --logger "trx;LogFileName=test-results-os-interface-integration.trx" \
  --logger "console;verbosity=normal" \
  --results-directory "docs/features/task/issue-565-de3fa4c94fcb42bf8e2f9163dc81f8ef-woechentliche-nuget-paketpruef/inventory/test-results/trx/integration-os"
```

## Ergebnisübersicht

| Lane | Projekt | Filter | Ergebnis | Exitcode | Nachweis |
|---|---|---|---|---:|---|
| Reguläre Desktop-Tests | `src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj` | `Category!=OsInterface` | 3493 gesamt, 3487 bestanden, **3 fehlgeschlagen**, 3 übersprungen | 1 | [Log](test-results/test-regular-softwareschmiede.log), [TRX](test-results/trx/softwareschmiede-tests/test-results-regular-tests.trx) |
| Reguläre Integrationstests | `src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj` | `Category!=OsInterface` | 458 gesamt, 458 bestanden, 0 fehlgeschlagen | 0 | [Log](test-results/test-regular-integration.log), [TRX](test-results/trx/integration-tests/test-results-regular-integration.trx) |
| StatusServer-Tests | `server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` | ohne OS-Filter | 580 gesamt, 576 bestanden, 0 fehlgeschlagen, 4 übersprungen | 0 | [Log](test-results/test-regular-statusserver.log), [TRX](test-results/trx/statusserver-tests/test-results-regular-statusserver.trx) |
| OS-interface-Lane Desktop | `src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj` | `Category=OsInterface` | 117 gesamt, 107 bestanden, **2 fehlgeschlagen**, 8 übersprungen | 1 | [Log](test-results/test-os-softwareschmiede.log), [TRX](test-results/trx/softwareschmiede-os/test-results-os-interface-tests.trx) |
| OS-interface-Lane Integration | `src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj` | `Category=OsInterface` | 19 gesamt, 19 bestanden, 0 fehlgeschlagen | 0 | [Log](test-results/test-os-integration.log), [TRX](test-results/trx/integration-os/test-results-os-interface-integration.trx) |

## Reguläre Desktop-Tests: drei bereits vorhandene Fehlschläge

Der reguläre Desktop-Lauf endete mit Exitcode `1` wegen drei Fehlschlägen. Die TRX-Auswertung ergibt exakt:

1. `Softwareschmiede.Tests.Application.Services.ScmAcpPromptSessionAdapterTests.WritePromptAsync_HeldPromptResponse_ReturnsBeforeTurnEndAndKeepsBusy`
   - Fehlertext: `Expected condition() to be True because der erwartete Adapterzustand muss innerhalb des Zeitlimits erreicht werden, but found False.`
2. `Softwareschmiede.Tests.Application.Services.ScmProcessingModeServiceTests.ChangeMode_SmartToClassic_PersistsResumeWatermarkAndStartsControlledCompletion`
   - Fehlertext: `Expected transition to be ProjectOrchestrationTransitionState.Completing {value: 1} because der kontrollierte Abschluss wird persistent sichtbar eingeleitet, but found ProjectOrchestrationTransitionState.None {value: 0}.`
3. `Softwareschmiede.Tests.Infrastructure.Acp.AcpSessionTests.InteractionRequested_ThrowingSubscriber_IsIsolated`
   - Fehlertext: `Expected received to contain 1 item(s) because der zweite Subscriber muss trotz des werfenden ersten die Anfrage erhalten, but found 0: {"1"}.`

Einordnung:

- Alle drei Fehlschläge liegen im ACP-/Orchestrationsbereich, nicht im Update-Subsystem.
- Es handelt sich um den Ausgangszustand vor jeder Paketänderung. Sie dürfen später nicht automatisch einem NuGet-Update zugeschrieben werden.
- Sie sind trotzdem relevante Baseline-Rauschen: Nach Paketupdates muss zwischen diesen drei bekannten Fehlern und neuen, zusätzlichen Fehlern unterschieden werden.
- Da der Build vorher sauber war und die Integrationstests sowie StatusServer-Tests ohne Fehlschlag liefen, ist ein globaler Build- oder Laufzeitbruch als Ursache unwahrscheinlich. Eine endgültige Ursachenanalyse ist nicht Bestandteil dieses Inventars.

Die drei übersprungenen regulären Desktop-Tests sind plattformbedingte Gegenläufer unter Windows:

- `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException`
- `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`
- `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged`

## Integrationstests

Die reguläre Integrationslane ohne OS-interface-markierte Tests war vollständig erfolgreich:

- 458 gesamt
- 458 bestanden
- 0 fehlgeschlagen
- 0 übersprungen
- Laufzeit im TRX etwa 05:17:19 bis 05:18:42 (`+01:00`)

Diese Lane ist besonders relevant für Entity-Framework-/SQLite-, SCM-Event- und StatusServer-Integrationsverhalten. Sie enthält keine Hinweise auf einen Ausgangsfehler.

Zusätzlich wurde die OS-interface-Teilmenge desselben Projekts separat ausgeführt. Auch sie war erfolgreich:

- 19 gesamt
- 19 bestanden
- 0 fehlgeschlagen
- 0 übersprungen
- Laufzeit im TRX etwa 06:01:29 bis 06:01:34 (`+01:00`)
- Nachweise: [test-results/test-os-integration.log](test-results/test-os-integration.log), [test-results/test-os-integration.exitcode](test-results/test-os-integration.exitcode), [TRX](test-results/trx/integration-os/test-results-os-interface-integration.trx)

Diese 19 Tests umfassen die realen `start.ps1`-Integrationstests sowie die eingeschränkten Windows-Prozess-/Kanalzugriffstests. Damit liegt für die Integrationstestprojekte sowohl die reguläre als auch die OS-interface-Baseline vollständig grün vor.

## StatusServer-Tests

Die StatusServer-Tests waren erfolgreich:

- 580 gesamt
- 576 bestanden
- 0 fehlgeschlagen
- 4 übersprungen
- Laufzeit im TRX etwa 05:19:07 bis 05:19:25 (`+01:00`)

Die vier übersprungenen Tests sind bewusst token- bzw. live-abhängige GitHub-Protokolltests:

- `GitHubDiscoveryLiveProtocolTests.LiveProtocol_PublicOwnerRepos_ResponseShapeAndPagination`
- `GitHubDiscoveryLiveProtocolTests.LiveProtocol_UserRepos_ResponseShapeContainsRequiredFields`
- `GitHubDiscoveryLiveProtocolTests.LiveProtocol_UserRepos_InvalidToken_Returns401Or403`
- `GitHubDiscoveryLiveProtocolTests.LiveProtocol_UserRepos_EtagRevalidation_Returns304`

Der Skip-Grund ist im Log sichtbar: `STATUSSERVER_GITHUB_LIVE_TEST_TOKEN` ist nicht gesetzt. Das ist kein Paket- oder Produktivcodefehler.

## OS-interface-Lane der Desktop-Tests

Die OS-interface-Lane von `Softwareschmiede.Tests` wurde separat mit dem Filter `Category=OsInterface` und TRX-Ziel `test-results-os-interface-tests.trx` ausgeführt. Der tatsächliche vstest-Aufruf ist im Prozesskommando nachweisbar und enthielt unter anderem:

- `--testCaseFilter:Category=OsInterface`
- `--logger:"trx;LogFileName=test-results-os-interface-tests.trx"`
- `--logger:"console;verbosity=normal"`
- Ergebnisverzeichnis `inventory/test-results/trx/softwareschmiede-os`

Ergebnis:

- 117 Tests gesamt
- 109 ausgeführt
- 107 bestanden
- **2 fehlgeschlagen**
- 8 übersprungen
- Exitcode `1`
- TRX-Zeitraum etwa 05:20:19 bis 05:50:17 (`+01:00`), Gesamtzeit laut Log 30,0161 Minuten

Nachweise:

- [test-results/test-os-softwareschmiede.log](test-results/test-os-softwareschmiede.log)
- [test-results/test-os-softwareschmiede.exitcode](test-results/test-os-softwareschmiede.exitcode)
- [TRX](test-results/trx/softwareschmiede-os/test-results-os-interface-tests.trx)

Die zwei Fehlschläge sind:

1. `Softwareschmiede.Tests.E2E.ScmEventsE2ETests.ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` nach 06:12 Minuten
   - Fehlertext: `System.TimeoutException : SCM Aufgabe 2: erwartet Verarbeitet, tatsächlich Wartend: Eingabebereitschaft unbekannt. Für die angezeigte CLI-Sitzung bestätigen.`
   - Der Test erreichte vor dem Timeout zahlreiche Teilnachweise der realen SCM-Pipeline; das Log enthält eine lange Standardausgabe mit erfolgreichen E1/E2/E3/E4/E5/E6-Teilschritten. Der konkrete Timeout betrifft eine Bereitschafts-/Bestätigungsinteraktion einer echten UI-/CLI-Sitzung.
2. `Softwareschmiede.Tests.E2E.End2EndTest.General_RepositoryAndWorkItems_E2E` nach 03:07 Minuten
   - Fehlertext: `Der OpenTodos-Button ({X=0,Y=0,Width=0,Height=0}) darf nicht IsOffscreen sein.`
   - Stack: `E2E_WorkItemsListModes.cs` Zeile 472 über Zeile 264, aufgerufen aus `MainTest.cs` Zeile 38.

Beide Fehlschläge sind Bestandteil des Ausgangszustands. Sie liegen nicht im Update-Subsystem. Sie sind wegen echter Fenster, echter CLI-Prozesse und sichtbarer Timing-/Zustandsinteraktionen als umgebungssensible OS-interface-Baseline zu behandeln, dürfen aber nicht ohne weitere Analyse als harmlos oder garantiert flaky deklariert werden.

Die acht übersprungenen Tests sind:

- drei reale Copilot-Orchestrierungsläufe, die wegen Modell-/CLI-Abhängigkeit explizit aktivierbar sind,
- vier ConPTY-/Terminal-E2E-Tests sowie der Initialisierungsskript-Execution-Test, die wegen `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` kontrolliert übersprungen wurden.

Besonders wichtig für dieses Issue: Die beiden update-spezifischen FlaUI-E2E-Bündel waren in dieser Lane erfolgreich:

- `General_UpdateFixtureSmoke_E2E`: bestanden nach etwa 22 Sekunden
- `General_UpdateStartvarianten_E2E`: bestanden nach etwa 4 Minuten 28 Sekunden

Damit ist die zentrale Desktop-Update-E2E-Pipeline im Ausgangszustand erfolgreich nachgewiesen, obwohl die Gesamt-Lane wegen der zwei nicht updatebezogenen Szenarien rot endete.

Im Log erscheinen mehrfach die Zeilen `timeout: invalid time interval '/t'`. Sie stammen aus dem umgebenden Prozess-/Shell-Kontext der automatisierten Ausführung und sind ein weiterer Hinweis darauf, dass diese Lane reale Betriebssystemprozesse nutzt und nicht mit einer rein inproc ausgeführten Unit-Testlane gleichzusetzen ist. Die betroffenen umgebenden Tests wurden dennoch als bestanden gemeldet; die Zeilen sind daher zunächst als Kontext-/Interpretationshinweis und nicht als eigenständiger Testfehlschlag dokumentiert.

## Update-spezifische Testabdeckung

### Desktop-Updater

Für den eigenen Desktop-Updater existieren mindestens 85 nicht-E2E-Testmethoden mit direktem Update-Bezug plus zwei gebündelte FlaUI-E2E-`[Fact]`-Methoden. Die Zählung ist bewusst konservativ: Sie basiert auf `[Fact]`/`[Theory]` in update-spezifischen Testdateien und zählt mehrere Szenarien innerhalb gebündelter E2E-Methoden nicht doppelt.

Zentrale Testdateien:

- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdateServiceTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdateServiceTests_Options.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdateServiceTests_PrereleaseChain.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdatePackageServiceTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdateScriptServiceTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdateVersionComparerTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdateVersionComparerTests_SemVer.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdatePathChannelResolverTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/ApplicationVersionProviderTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/CliUpdateSafetyServiceTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/Updates/UpdateProgressViewModelTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/AppSettingServiceTests_UpdateSettings.cs`
- `src/Softwareschmiede.Tests/App/ViewModels/MainWindowViewModelTests_UpdateStartup.cs`
- `src/Softwareschmiede.Tests/App/ViewModels/MainWindowViewModelTests_UpdateSettingsReadFailure.cs`
- `src/Softwareschmiede.Tests/App/Services/Testing/UpdateFixtureHttpMessageHandlerTests.cs`
- `src/Softwareschmiede.Tests/App/Views/UpdateProgressDialogTests.cs`

Die beiden gebündelten E2E-Einstiegspunkte stehen in `src/Softwareschmiede.Tests/E2E/MainTest.cs`:

- `General_UpdateFixtureSmoke_E2E`
  - echte JSON-/ZIP-Pipeline über einen isolierten Fixture-HTTP-Handler,
  - Manifestabruf und SHA-256-Verifikation,
  - Stable-/RC-Auswahl,
  - kontrollierte Launcher-/Shutdown-Grenze,
  - DB-erhaltender Neustart,
  - Nachweis, dass unbekannte Requests nicht ins echte Netzwerk fallen.
- `General_UpdateStartvarianten_E2E`
  - Persistenz aller Update-Modi und Update-Pfade,
  - startmodusgesteuerte Update-Pipeline,
  - exklusive Kanal-/Asset-Auswahl,
  - Invalidierung früherer Angebote nach Speicherung,
  - Verhalten bei „kein Update“, „nicht prüfbar“, Safety-Abbruch und Fehlern,
  - genau einmaliger Startup-Lauf und blockierte Commands.

Die E2E-Szenarien sind mit `[OsInterface]` markiert und laufen daher nicht in der regulären Desktop-Lane, sondern nur in der separaten OS-interface-Lane.

### StatusServer-Updater / msTools.Updater

Für den StatusServer-Updater existieren mindestens 46 update-spezifische Testmethoden. Davon sind 40 direkt in Update-/Admin-Update-Testdateien benannt; weitere drei stehen in `AdminPagesComposerTests` und drei in `ServerSettingsServiceTests`.

Zentrale Testdateien:

- `server/Softwareschmiede.StatusServer.Tests/Update/StatusServerUpdateServiceTests.cs` (11 Tests)
- `server/Softwareschmiede.StatusServer.Tests/Auth/AdminUpdateSettingsTests.cs` (8 HTTP-Flow-Tests)
- `server/Softwareschmiede.StatusServer.Tests/E2E/StatusServerUpdateFlowTests.cs` (3 Ende-zu-Ende-Tests)
- `server/Softwareschmiede.StatusServer.Tests/Update/StatusServerUpdateSourceFactoryTests.cs` (5 Tests)
- `server/Softwareschmiede.StatusServer.Tests/Update/StatusServerUpdateSettingsCodecTests.cs` (5 Tests)
- `server/Softwareschmiede.StatusServer.Tests/Update/StatusServerAutoUpdateOptionsMapperTests.cs` (4 Tests)
- `server/Softwareschmiede.StatusServer.Tests/Update/AutoUpdateApplicationExtensionsTests.cs` (4 Tests)
- `server/Softwareschmiede.StatusServer.Tests/Pages/AdminPagesComposerTests.cs` (Update-Sektion, Stale-Lock-/Fehlerdarstellung, statische Installationsseite)
- `server/Softwareschmiede.StatusServer.Tests/Security/ServerSettingsServiceTests.cs` (Defaults, korrupte Werte, Persistenz/Roundtrip der Update-Einstellungen)

Besonders wichtig sind die drei `StatusServerUpdateFlowTests`: Sie laufen über die echte `msTools.Updater`-Pipeline, aber mit lokaler Update-Quelle. Dadurch werden Download, Hashprüfung, Paketannahme und Installationszustand ohne GitHub-Netzwerkzugriff getestet. Die Testinfrastruktur liegt in:

- `server/Softwareschmiede.StatusServer.Tests/TestSupport/UpdateTestFactory.cs`
- `server/Softwareschmiede.StatusServer.Tests/TestSupport/TempUpdateSource.cs`

Diese Tests nutzen das lokale `packages`/`fileName`-Manifestformat der Testquelle. Sie ersetzen daher keinen vollständigen Vertrags-Test gegen das produktive GitHub-`assets`/`assetUrl`-Manifestformat; dieser Unterschied ist in [logic.md](logic.md) und [ci-security.md](ci-security.md) beschrieben.

## Relevanz einzelner Testpakete

Bei späteren NuGet-Aktualisierungen sind folgende Testabhängigkeiten besonders empfindlich:

- `Microsoft.NET.Test.Sdk`, `xunit.v3`, `xunit.runner.visualstudio`, `coverlet.collector`: beeinflussen Discovery, Ausführung, TRX-Ausgabe und das bewusst erzwungene VSTest-Verhalten (`IsTestingPlatformApplication=false`). Änderungen können selbst ohne Produktivcode-Bruch alle Testlanes verändern.
- `FluentAssertions`: viele Assertions und Fehlertexte hängen von der Bibliothek ab. Major-/Minor-Updates können Kompilierfehler oder geänderte Fehlermeldungen erzeugen.
- `Moq`: betrifft zahlreiche Unit-Tests; bekannte Risiken sind Verhaltensänderungen bei Verifikation, Async-Setups und strictem Verhalten.
- `Microsoft.EntityFrameworkCore.InMemory` und `Microsoft.EntityFrameworkCore.Sqlite`: betreffen Persistenztests, Migrations-/Datenbankverhalten und Integrationstests. Sie müssen Versionskonsistenz mit den produktiven EF-Core-Paketen behalten.
- `Microsoft.AspNetCore.Mvc.Testing` und `Microsoft.AspNetCore.SignalR.Client`: betreffen die StatusServer-HTTP- und E2E-Tests, einschließlich Admin-Update-Flows.
- `FlaUI.Core` und `FlaUI.UIA3`: betreffen ausschließlich die OS-interface-/E2E-Lane, aber dort sehr stark. Schon geringe UI-Automation- oder Timingänderungen können die gebündelten E2E-Szenarien beeinflussen.
- `Microsoft.Extensions.TimeProvider.Testing`: betrifft zeitabhängige Tests, unter anderem Orchestrierung und Update-/Scheduling-nahe Logik.
- `msTools.Updater` in den StatusServer-Tests ist nicht nur Produktivabhängigkeit, sondern auch Vertragsgegenstand der lokalen Update-Flow-Tests. Eine Versionsänderung kann Quellformate, Optionen, Locking oder Ereignisse verändern.

## Bewertung des Ausgangszustands für die Paketprüfung

Der Ausgangszustand ist nicht vollständig grün:

- Die reguläre Desktop-Lane hat drei bekannte Fehlschläge im ACP-/Orchestrationsbereich.
- Die OS-interface-Lane hat zwei bekannte Fehlschläge in SCM-/WorkItems-E2E-Szenarien, ebenfalls außerhalb des Update-Subsystems.
- Reguläre Integrationstests, OS-interface-Integrationstests und StatusServer-Tests sind grün.
- Die update-spezifischen Desktop-E2E-Bündel und die update-spezifischen StatusServer-Tests liefen im Ausgangszustand erfolgreich.

Für die spätere Update-Entscheidung gilt daher:

1. Ein erneutes Auftreten genau dieser drei regulären bzw. zwei OS-interface-Fehlschläge ist kein automatischer Beleg für eine Paketregression.
2. Neue Fehlschläge in Update-Service-, Settings-, EF-, StatusServer- oder HTTP-Flow-Tests sind dagegen hochgradig update-relevant.
3. Ein Bruch der bislang grünen Update-E2E-Bündel `General_UpdateFixtureSmoke_E2E` oder `General_UpdateStartvarianten_E2E` ist besonders kritisch, weil diese die echte Desktop-Update-Pipeline abdecken.
4. Bei FlaUI-/OS-interface-Fehlschlägen muss immer zuerst das Test-App-Log und der konkrete Szenarienkontext geprüft werden, weil diese Lane reale Fenster, Prozesse und Zeitverhalten nutzt.
5. Wegen der gebündelten E2E-Struktur kann ein einzelner Fehlschlag mehrere fachliche Aspekte in einer Methode betreffen; die Anzahl der `[Fact]`-Methoden unterschätzt die tatsächliche fachliche Abdeckung.
