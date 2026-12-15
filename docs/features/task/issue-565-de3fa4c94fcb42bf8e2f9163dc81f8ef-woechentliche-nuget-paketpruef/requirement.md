# Anforderung: Wöchentliche NuGet-Paketprüfung 2026-KW51 (Issue #565)

## Anforderungstyp

`Feature-Wunsch` — genauer: eine wiederkehrende Wartungs- und Qualitätssicherungsaufgabe. Es liegt kein Fehlerbericht vor, weil kein vorhandenes, von Spezifikation oder berechtigter Erwartung abweichendes Laufzeitverhalten beschrieben wird.

## Fachliche Zusammenfassung

Für die Kalenderwoche 2026-KW51 ist ein vollständiger, quellenbasierter Abhängigkeitsreview der gesamten `Softwareschmiede.slnx` durchzuführen. Geprüft werden alle direkten `PackageReference`-Einträge der Produktions-, Test-, Plugin- und Serverprojekte sowie sicherheits-, veraltungs- oder update-relevante transitive Abhängigkeiten. Unbedenkliche Patch-/Minor-Updates und vertretbare mittelriskante Updates sollen direkt in einem Pull Request gegen `staging` umgesetzt werden; risikoreiche, blockierte oder bewusst zurückgestellte Maßnahmen müssen sichtbar begründet und gegebenenfalls als Folge-Issue nachverfolgt werden. Der lokal eingebundene Prerelease `msTools.Updater` `0.11.0-rc.8` ist wegen seiner besonderen Bezugsquelle und seiner zentralen Rolle im StatusServer-Self-Update gesondert zu bewerten.

## Fachlicher Scope

- **Verarbeitungseinheit:** Ein wöchentlicher Paketprüfungslauf für den aktuellen `staging`-Stand der gesamten `Softwareschmiede.slnx`. Innerhalb dieses Laufs ist jede direkte Paketreferenz je Projekt sowie jede für Sicherheit, Veraltung, Update-Blocker oder Versionsdrift relevante transitive Abhängigkeit eine eigene Bewertungs- und Entscheidungseinheit mit dem Ergebnis „aktualisieren“, „nicht aktualisieren“, „zurückstellen“, „ersetzen“ oder „gesondert eskalieren“.
- **Auslösende Ereignisse:** Der wiederkehrende Review-Auftrag wurde durch den Workflow `.github/workflows/review-nuget-packages.yml` als Issue erzeugt und über die Mention an `@softwarewerkstatt` in die Bearbeitung gegeben. Die konkrete Ausführung erfolgt einmalig für 2026-KW51; vor der Umsetzung ist der Arbeitsstand gegen den dann aktuellen `staging`-Stand erneut zu verifizieren.
- **Erwartete Wirkung:** Sichtbares Ergebnis ist ein nachvollziehbarer, entscheidungsreifer Paketbefund sowie — soweit vertretbar — ein Pull Request gegen `staging` mit den unbedenklichen Updates. Der Pull Request muss eine vollständige Entscheidungstabelle, Begründungen für nicht umgesetzte Updates, Hinweise auf Breaking Changes und Migrationsschritte, lokale Validierung, CI-Ergebnis sowie Links auf Folge-Issues enthalten. Falls keine Updates sinnvoll sind, ist der Prüfstand ebenso vollständig mit Quellen und Befunden zu dokumentieren.
- **Umgang mit fehlenden Objekten:**
  - **Aktueller `staging`-Stand:** Vor der Bewertung erneut herstellen bzw. den Arbeitsbranch darauf aktualisieren; die im Issue genannten Versionsstände sind nur Ausgangshinweise und keine verbindliche aktuelle Inventur.
  - **Fehlende oder nicht öffentlich verfügbare Paketinformationen:** Bei `msTools.Updater` und anderen Paketen ohne belastbare öffentliche Update-, Advisory- oder Wartungsinformationen keine Verfügbarkeit annehmen, sondern die Informationslücke ausdrücklich dokumentieren und die Entscheidung eskalieren oder zurückstellen.
  - **Fehlende Folge-Issues:** Für zurückgestellte sicherheitsrelevante, aufwendige oder entscheidungsoffene Maßnahmen ein eigenes Folge-Issue erzeugen und im Pull Request verlinken.
  - **Fehlende Update-Notwendigkeit:** Auch ein leeres Update-Ergebnis ist ein gültiger Befund; die Bewertung muss trotzdem vollständig und nachvollziehbar dokumentiert werden.
- **Scope-Ausschlüsse:**
  - Keine Einführung von Central Package Management, `Directory.Packages.props`, `packages.lock.json` oder einem Wechsel des Update-Automatisierungswerkzeugs im selben Pull Request; solche Maßnahmen dürfen nur als Folgeempfehlung dokumentiert oder als separates Issue vorgeschlagen werden.
  - Keine unabhängigen Refactorings, Formatumbauten oder Strukturänderungen im selben Pull Request.
  - Keine produktive Verhaltensänderung über das jeweils geprüfte Paketupdate hinaus; notwendige Codeanpassungen sind nur zulässig, soweit sie unmittelbar durch ein freigegebenes Update erforderlich werden.
  - Kein stiller Verzicht auf kritische oder hochstufige Security-Updates; ein solches Update darf nur mit sichtbarer Begründung und Folge-Issue zurückgestellt werden.
  - Keine automatische Harmonisierung abweichender Paketversionen ohne Bewertung, ob es sich um bewusste Abweichung oder versehentliche Drift handelt.

## Betroffene Klassen und Komponenten

Voraussichtlich werden vor allem Projekt- und Nachweis-Artefakte verändert; neue Fachklassen, Datenmodelle, Interfaces, Enums oder UI-Komponenten sind nicht Ziel dieser Aufgabe. Paketbedingte Codeanpassungen bleiben vorbehalten.

### Projekt- und Paketartefakte

- `Softwareschmiede.slnx` als Bewertungs- und Validierungseinheit.
- Direkte Paketreferenzen in:
  - `src/Softwareschmiede/Softwareschmiede.csproj`
  - `src/Softwareschmiede.App/Softwareschmiede.App.csproj`
  - `src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj`
  - `src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj`
  - `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`
  - `server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj`
  - allen Plugin-Projekten unter `plugins/Softwareschmiede.Plugin.*` sowie den Vertrags-/Hilfsprojekten `src/Softwareschmiede.Plugin.Contracts`, `src/Softwareschmiede.StatusContracts` und `src/Softwareschmiede.AcpTestServer`, auch wenn dort aktuell keine oder nur wenige direkte Paketreferenzen vorliegen.
- `NuGet.config` mit der zusätzlichen lokalen Quelle `external/msTools.Updater` sowie `external/msTools.Updater/msTools.Updater.0.11.0-rc.8.nupkg` als gesondert zu bewertender lokaler Prerelease-Bezug.
- Insbesondere die bekannten direkten Referenzen `Microsoft.AspNetCore.Identity.EntityFrameworkCore`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.AspNetCore.SignalR.Client`, `Microsoft.EntityFrameworkCore.Design`, `Microsoft.EntityFrameworkCore.InMemory`, `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.Extensions.Caching.Memory`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.Hosting`, `Microsoft.Extensions.Logging`, `Microsoft.Extensions.Logging.Console`, `Microsoft.Extensions.TimeProvider.Testing`, `SQLitePCLRaw.lib.e_sqlite3`, `Serilog.Extensions.Hosting`, `Serilog.Sinks.Console`, `Serilog.Sinks.File`, `FlaUI.Core`, `FlaUI.UIA3`, `coverlet.collector`, `FluentAssertions`, `Microsoft.NET.Test.Sdk`, `Moq`, `xunit.v3`, `xunit.runner.visualstudio` und `msTools.Updater`.

### Update-sensitive Produktivkomponenten

- Entity Framework Core und SQLite:
  - `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs` und die zugehörigen Migrationen unter `src/Softwareschmiede/Migrations/`
  - `server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs`, `StatusServerDatabaseInitializer.cs` und die Migrationen unter `server/Softwareschmiede.StatusServer/Migrations/`
  - ASP.NET-Core-Identity-Verhalten im StatusServer bei Updates von `Microsoft.AspNetCore.Identity.EntityFrameworkCore`
- Self-Update-Integration von `msTools.Updater`:
  - `server/Softwareschmiede.StatusServer/Program.cs`
  - `server/Softwareschmiede.StatusServer/Update/StatusServerUpdateService.cs`
  - `server/Softwareschmiede.StatusServer/Update/StatusServerUpdateSourceFactory.cs`
  - `server/Softwareschmiede.StatusServer/Update/StatusServerAutoUpdateOptionsMapper.cs`
  - `server/Softwareschmiede.StatusServer/Update/AutoUpdateApplicationExtensions.cs`
  - die administrativen Endpunkte und Renderer in `Endpoints/AdminEndpoints.cs` und `Pages/AdminPagesComposer.cs`, soweit ein Bibliotheksupdate deren Verträge oder Verhalten berührt
- Hosting-, Dependency-Injection- und Logging-Verhalten der WPF-Anwendung in `src/Softwareschmiede.App`, insbesondere bei Updates der `Microsoft.Extensions.*`- und `Serilog.*`-Pakete.
- SignalR-/Statuskommunikation über `Microsoft.AspNetCore.SignalR.Client` in `src/Softwareschmiede` und den StatusServer-Tests.
- Plugin- und Prozessintegrationspfade der Projekte unter `plugins/`, soweit transitive Updates oder Laufzeitverhalten betroffen sind.

### CI-, Test- und Nachweiskomponenten

- Verbindliche PR-Nachweise aus `.github/workflows/pr-staging-ci.yml`, insbesondere `Format check`, `Security scan`, `Static analysis`, `build & test` und das abschließende `ci gate`-Ergebnis.
- Der gemeinsame Scan `.github/actions/security-scan/action.yml` mit `dotnet list package --vulnerable --include-transitive` sowie der wöchentliche Hintergrundscan `.github/workflows/security-scan.yml` als bestehende Nachweis- und Vergleichsquelle.
- Reguläre, blockierende Testprojekte `src/Softwareschmiede.Tests`, `src/Softwareschmiede.IntegrationTests` und `server/Softwareschmiede.StatusServer.Tests` in der nicht OS-abhängigen Lane.
- Bei betroffenen Paketen zusätzlich gezielte OS-/Integrationstests, insbesondere FlaUI-/UI-Automatisierung, ConPTY-/Prozessstartverhalten, EF-Core-/Datenbanktests, Plugin-Tests und StatusServer-Update-Tests.
- Testinfrastruktur-Pakete `FlaUI.Core`, `FlaUI.UIA3`, `Microsoft.NET.Test.Sdk`, `xunit.v3`, `xunit.runner.visualstudio`, `coverlet.collector`, `FluentAssertions` und `Moq`, deren Updates Laufzeitverhalten, Testrunner-Kompatibilität oder Assertions-Verhalten ändern können.

## Implementierungsansatz

1. **Baseline herstellen:** Auf dem aktuellen `staging`-Stand arbeiten, den vorhandenen Arbeitsbranch dafür aktualisieren und `dotnet restore Softwareschmiede.slnx` ausführen.
2. **Maschinelle Inventur erheben:** Mindestens die Ausgaben von `dotnet list Softwareschmiede.slnx package --outdated --include-transitive`, `dotnet list Softwareschmiede.slnx package --vulnerable --include-transitive` und `dotnet list Softwareschmiede.slnx package --deprecated` auswerten, soweit die eingesetzte .NET-Version diese Sichten unterstützt.
3. **Externe Quellenbewertung durchführen:** Ergebnisse gegen nuget.org, GitHub Advisories/NVD, Projekt-Repositories, Release Notes und Migration Guides prüfen. Für Security-Befunde sind CVE/GHSA, Schweregrad und betroffene Versionsbereiche zu erfassen; für veraltete Pakete Deprecation-Status, Wartungszustand und empfohlene Nachfolgepakete.
4. **Versionsdrift beurteilen:** Abweichungen zwischen Projekten — insbesondere `Moq` `4.20.72` in `server/Softwareschmiede.StatusServer.Tests` gegenüber `4.21.0` in anderen Testprojekten sowie unterschiedliche Patchstände bei Microsoft-, EF-Core- und Extensions-Paketen — als bewusste Abweichung oder versehentliche Drift einordnen.
5. **Entscheidung je Paket ableiten:** Für jede relevante Abhängigkeit genau eine Entscheidung treffen: aktualisieren, nicht aktualisieren, zurückstellen, ersetzen oder gesondert eskalieren. Security-Updates werden priorisiert behandelt.
6. **Einheitliche Risikoenteilung anwenden:**
   - **Niedrig:** Patch- oder kleinere Minor-Updates ohne bekannte Breaking Changes, begrenzte Auswirkung und erfolgreiche Build-/Testvalidierung.
   - **Mittel:** größere Minor-Updates, moderate API-/Verhaltensänderungen oder mehrere betroffene Projekte; nur im Wochen-PR zulässig, wenn keine nennenswerten Breaking Changes vorliegen und alle verbindlichen Prüfungen erfolgreich sind.
   - **Hoch:** Major-Updates, unklare Migrationspfade, sicherheitsrelevante transitive Abhängigkeiten ohne sauberen direkten Updatepfad, EF-Core-/Identity-/Datenbankverhalten, UI-/Prozessintegrationsrisiken, Prerelease-/Wartungsunsicherheit oder relevante Breaking Changes.
7. **Updates umsetzen:** Niedrigriskante Updates direkt in den betroffenen `.csproj`-Dateien aktualisieren. Mittelriskante Updates nur unter den genannten Bedingungen im selben Pull Request aufnehmen. Hochriskante, blockierte oder unklare Updates nicht still auslassen, sondern mit Grund, Quellenlage und Folge-Issue dokumentieren.
8. **`msTools.Updater` gesondert prüfen:** Neben Versions- und Advisorylage auch Wartungszustand, öffentliche Bezugsquelle, Nachfolger und die besondere Betriebsbedeutung für den StatusServer-Self-Update-Pfad bewerten. Ohne belastbare öffentliche Quelle ist das Ergebnis transparent zu machen statt eine nicht prüfbare Aktualisierung zu erzwingen.
9. **Verbindlich validieren:** Vor dem mergefähigen Melden müssen `dotnet format Softwareschmiede.slnx --verify-no-changes`, ein vollständiger `dotnet build Softwareschmiede.slnx` und die blockierenden regulären Testläufe erfolgreich sein. Betreffen Updates EF Core, Datenbankverhalten, UI-Automatisierung, Prozessstarts oder Plugins, sind zusätzlich die relevanten gezielten Tests auszuführen und im Pull Request zu benennen. Der PR-Check für `staging` muss erfolgreich sein, und der bestehende Security-Scan darf keine unbehandelten neuen kritischen oder hohen Befunde melden.
10. **PR-Dokumentation erstellen:** Der PR-Body enthält mindestens die Tabelle aller geprüften relevanten Pakete mit aktueller Version, neuer Version, Update-Typ, Schwachstellen-/Deprecationsstatus, Risikobewertung und Entscheidung; ferner Begründungen für nicht umgesetzte oder aufgeschobene Updates, Breaking-Change-/Migrationshinweise, ausgeführte lokale Validierung, CI-Ergebnis und Links auf erzeugte Folge-Issues.

## Konfiguration

Es ist keine neue Anwendungs- oder Benutzerkonfiguration vorgesehen. Die bestehende Paketquellenkonfiguration in `NuGet.config` und die lokale Quelle `external/msTools.Updater` sind Bestandteil der Bewertung, aber keine neue konfigurierbare Laufzeitfunktion. Risikoentscheidungen und Nachweisanforderungen werden durch diese Aufgabenstellung fest vorgegeben und nicht über Anwendungseinstellungen gesteuert.

## Offene Fragen

- Ist die wöchentliche Aufgabe primär als manuell kuratierter Review gedacht oder soll perspektivisch Dependabot/Renovate ergänzend eingesetzt werden?
- Wer entscheidet bei mittlerem Risiko im Einzelfall, ob ein Update im Wochen-Pull-Request enthalten sein darf?
- Wie soll mit `msTools.Updater` umgegangen werden, wenn kein vergleichbarer öffentlicher Paketfeed oder Nachfolger ermittelt werden kann?
- Sollen Versionsungleichheiten wie die unterschiedlichen `Moq`-Stände in dieser Aufgabe harmonisiert oder nur dokumentiert werden, wenn sie keinen unmittelbaren Fehler verursachen?
- Sollen Central Package Management und/oder Lockfiles als separates Folge-Issue vorgeschlagen werden, um künftige Prüfungen reproduzierbarer zu machen?
- Falls kein einziges Paketupdate sinnvoll ist und daher kein änderungsbehafteter Pull Request entsteht: Soll die vollständige Befunddokumentation als Issue-Kommentar, als separates Dokument im Repository oder auf einem anderen verbindlichen Weg abgelegt werden?
