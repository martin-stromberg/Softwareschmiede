# Paket- und Quelleninventar

Erfasst sind alle direkten `PackageReference`-Einträge der Projekte unter `src/`, `server/` und `plugins/` im Arbeitsstand `fee62510d6cbc0bdc1ee217d9585d1370943cf7f`. Es wurden keine Paketversionen oder Projektdateien verändert.

## Gesamtbefund

- 17 `.csproj`-Dateien sind in `Softwareschmiede.slnx` eingebunden.
- 47 direkte `PackageReference`-Einträge mit 25 unterschiedlichen Paket-IDs existieren.
- 11 Projekte haben keine direkte Paketreferenz: sämtliche 8 Plugin-Projekte unter `plugins/`, `src/Softwareschmiede.AcpTestServer`, `src/Softwareschmiede.Plugin.Contracts` und `src/Softwareschmiede.StatusContracts`.
- Es gibt kein `Directory.Packages.props`, kein `Directory.Build.props`, kein `Directory.Build.targets`, kein `packages.lock.json` und kein `global.json` im Repository (Suchtiefe Projektwurzel bis einschließlich Ebene 3). Paketversionen werden dezentral je `.csproj` gepflegt.
- Die einzige direkte Versionsungleichheit derselben Paket-ID ist `Moq`: `4.21.0` in `src/Softwareschmiede.Tests` und `src/Softwareschmiede.IntegrationTests`, aber `4.20.72` in `server/Softwareschmiede.StatusServer.Tests`.
- Innerhalb der Microsoft-/EF-Core-Familie besteht zusätzlich Patchdrift über verschiedene Paket-IDs: viele Pakete stehen auf `11.0.0`, während `Microsoft.AspNetCore.Identity.EntityFrameworkCore` und `Microsoft.Extensions.TimeProvider.Testing` bereits auf `11.0.1` stehen.

## Projekte und direkte Paketreferenzen

### `src/Softwareschmiede/Softwareschmiede.csproj`

TargetFramework: `net11.0` (Zeile 4)

| Paket | Version | Zeile | Besonderheiten |
|---|---:|---:|---|
| `Microsoft.AspNetCore.SignalR.Client` | `11.0.0` | 18 | — |
| `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | 19 | — |
| `SQLitePCLRaw.lib.e_sqlite3` | `3.53.3` | 20 | — |
| `Microsoft.EntityFrameworkCore.Design` | `11.0.0` | 21 | `IncludeAssets=runtime; build; native; contentfiles; analyzers`, `PrivateAssets=all` |
| `Microsoft.Extensions.Caching.Memory` | `11.0.0` | 25 | — |
| `Microsoft.Extensions.DependencyInjection` | `11.0.0` | 26 | — |
| `Microsoft.Extensions.Logging` | `11.0.0` | 27 | — |

### `src/Softwareschmiede.App/Softwareschmiede.App.csproj`

TargetFramework: `net11.0-windows10.0.17763.0` (Zeile 10), `UseWPF=true`, `OutputType=WinExe`

| Paket | Version | Zeile | Besonderheiten |
|---|---:|---:|---|
| `Microsoft.Extensions.DependencyInjection` | `11.0.0` | 53 | — |
| `Microsoft.Extensions.Hosting` | `11.0.0` | 54 | — |
| `Microsoft.Extensions.Logging` | `11.0.0` | 55 | — |
| `Microsoft.Extensions.Logging.Console` | `11.0.0` | 56 | — |
| `Serilog.Extensions.Hosting` | `11.0.0` | 57 | — |
| `Serilog.Sinks.File` | `7.0.0` | 58 | — |
| `Serilog.Sinks.Console` | `6.1.1` | 59 | — |
| `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | 60 | — |
| `SQLitePCLRaw.lib.e_sqlite3` | `3.53.3` | 61 | — |

### `src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj`

TargetFramework: `net11.0-windows10.0.17763.0` (Zeile 4), `UseWPF=true`, `IsTestingPlatformApplication=false`

| Paket | Version | Zeile | Besonderheiten |
|---|---:|---:|---|
| `FlaUI.Core` | `5.0.0` | 19 | `PrivateAssets=all`, eigene `IncludeAssets` |
| `FlaUI.UIA3` | `5.0.0` | 23 | `PrivateAssets=all`, eigene `IncludeAssets` |
| `coverlet.collector` | `10.1.1` | 27 | `PrivateAssets=all`, eigene `IncludeAssets` |
| `FluentAssertions` | `8.11.0` | 31 | — |
| `Microsoft.EntityFrameworkCore.InMemory` | `11.0.0` | 32 | — |
| `Microsoft.Extensions.TimeProvider.Testing` | `11.0.1` | 33 | — |
| `Microsoft.NET.Test.Sdk` | `18.12.0` | 34 | — |
| `Moq` | `4.21.0` | 35 | — |
| `xunit.v3` | `4.0.3` | 36 | — |
| `xunit.runner.visualstudio` | `4.0.1` | 37 | `PrivateAssets=all`, eigene `IncludeAssets` |

### `src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj`

TargetFramework: `net11.0` (Zeile 4), `IsTestingPlatformApplication=false`

| Paket | Version | Zeile | Besonderheiten |
|---|---:|---:|---|
| `coverlet.collector` | `10.1.1` | 18 | `PrivateAssets=all`, eigene `IncludeAssets` |
| `FluentAssertions` | `8.11.0` | 22 | — |
| `Microsoft.AspNetCore.Mvc.Testing` | `11.0.0` | 23 | — |
| `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | 24 | — |
| `Microsoft.NET.Test.Sdk` | `18.12.0` | 25 | — |
| `Moq` | `4.21.0` | 26 | — |
| `xunit.v3` | `4.0.3` | 27 | — |
| `xunit.runner.visualstudio` | `4.0.1` | 28 | `PrivateAssets=all`, eigene `IncludeAssets` |

### `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`

SDK: `Microsoft.NET.Sdk.Web`; TargetFramework: `net11.0` (Zeile 4)

| Paket | Version | Zeile | Besonderheiten |
|---|---:|---:|---|
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | `11.0.1` | 18 | bereits Patchstand `11.0.1` |
| `Microsoft.EntityFrameworkCore.Design` | `11.0.0` | 19 | `IncludeAssets=runtime; build; native; contentfiles; analyzers; buildtransitive`, `PrivateAssets=all` |
| `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | 23 | — |
| `msTools.Updater` | `0.11.0-rc.8` | 24 | lokaler Prerelease aus `external/msTools.Updater` |

### `server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj`

TargetFramework: `net11.0` (Zeile 4), `IsTestingPlatformApplication=false`

| Paket | Version | Zeile | Besonderheiten |
|---|---:|---:|---|
| `coverlet.collector` | `10.1.1` | 15 | `PrivateAssets=all`, eigene `IncludeAssets` |
| `FluentAssertions` | `8.11.0` | 19 | — |
| `Microsoft.AspNetCore.Mvc.Testing` | `11.0.0` | 20 | — |
| `Microsoft.AspNetCore.SignalR.Client` | `11.0.0` | 21 | — |
| `Microsoft.NET.Test.Sdk` | `18.12.0` | 22 | — |
| `Moq` | `4.20.72` | 23 | abweichend zu `4.21.0` in den beiden anderen Testprojekten |
| `msTools.Updater` | `0.11.0-rc.8` | 24 | lokaler Prerelease aus `external/msTools.Updater` |
| `xunit.v3` | `4.0.3` | 25 | — |
| `xunit.runner.visualstudio` | `4.0.1` | 26 | `PrivateAssets=all`, eigene `IncludeAssets` |

### Projekte ohne direkte Paketreferenzen

| Projekt | TargetFramework | Bemerkung |
|---|---|---|
| `src/Softwareschmiede.AcpTestServer/Softwareschmiede.AcpTestServer.csproj` | `net11.0` | keine `PackageReference` |
| `src/Softwareschmiede.Plugin.Contracts/Softwareschmiede.Plugin.Contracts.csproj` | `net11.0` | keine `PackageReference` |
| `src/Softwareschmiede.StatusContracts/Softwareschmiede.StatusContracts.csproj` | `net11.0` | keine `PackageReference` |
| `plugins/Softwareschmiede.Plugin.BitBucket/Softwareschmiede.Plugin.BitBucket.csproj` | `net11.0` | keine `PackageReference` |
| `plugins/Softwareschmiede.Plugin.ClaudeCli/Softwareschmiede.Plugin.ClaudeCli.csproj` | `net11.0` | keine `PackageReference` |
| `plugins/Softwareschmiede.Plugin.Codex/Softwareschmiede.Plugin.Codex.csproj` | `net11.0` | keine `PackageReference` |
| `plugins/Softwareschmiede.Plugin.Devin/Softwareschmiede.Plugin.Devin.csproj` | `net11.0` | keine `PackageReference` |
| `plugins/Softwareschmiede.Plugin.GitHub/Softwareschmiede.Plugin.GitHub.csproj` | `net11.0` | keine `PackageReference` |
| `plugins/Softwareschmiede.Plugin.GitHubCopilot/Softwareschmiede.Plugin.GitHubCopilot.csproj` | `net11.0` | keine `PackageReference` |
| `plugins/Softwareschmiede.Plugin.KiSimulator/Softwareschmiede.Plugin.KiSimulator.csproj` | `net11.0` | keine `PackageReference` |
| `plugins/Softwareschmiede.Plugin.LocalDirectory/Softwareschmiede.Plugin.LocalDirectory.csproj` | `net11.0` | keine `PackageReference` |

## NuGet-Quellenkonfiguration

`NuGet.config` enthält ausschließlich eine explizit zusätzliche lokale Quelle:

```xml
<add key="local-msTools.Updater" value="external/msTools.Updater" />
```

Die Scan-Ausgaben zeigen als tatsächlich verwendete Quellen:

1. `D:\Repositories\softwareschmiede\de3fa4c9-4fcb-42bf-8e2f-9163dc81f8ef\external\msTools.Updater`
2. `https://api.nuget.org/v3/index.json`
3. `C:\Program Files (x86)\Microsoft SDKs\NuGetPackages\`

`nuget.org` ist nicht explizit in der Repository-`NuGet.config` eingetragen, sondern kommt aus der standardmäßigen NuGet-Konfiguration der Ausführungsumgebung.

## Lokaler Prerelease `msTools.Updater`

Datei: `external/msTools.Updater/msTools.Updater.0.11.0-rc.8.nupkg` (132.679 Bytes)

Der extrahierte Nuspec-Nachweis liegt unter [msTools.Updater.0.11.0-rc.8.nuspec.xml](package-scan/msTools.Updater.0.11.0-rc.8.nuspec.xml). Zentrale Metadaten:

- ID/Version: `msTools.Updater` `0.11.0-rc.8`
- Autor: `Softwareschmiede`, Lizenz: MIT
- Repository: `https://github.com/martin-stromberg/msTools.Updater`, Commit `45843c68a3c1762c629df91a0aced7460ebb533b`
- enthaltene Zielplattform im Paket: `lib/net10.0/msTools.Updater.dll`
- deklarierte Abhängigkeitsgruppe: `net10.0`
- deklarierte Abhängigkeiten: `Microsoft.Extensions.Configuration.Binder` `10.0.7`, `Microsoft.Extensions.DependencyInjection.Abstractions` `10.0.7`, `Microsoft.Extensions.Hosting.Abstractions` `10.0.7`, `Microsoft.Extensions.Http` `10.0.7`, `Microsoft.Extensions.Logging.Abstractions` `10.0.7`, `Microsoft.Extensions.Options` `10.0.7`, `System.Management` `10.0.11`

Der StatusServer und dessen Tests targetieren `net11.0`, binden also ein Paket ein, dessen einzige explizite Lib-Gruppe `net10.0` ist.

## Erhobene maschinelle Paketbefunde

| Befundlauf | Befehl | Exit-Code | Ergebnis | Nachweis |
|---|---|---:|---|---|
| Restore | `dotnet restore Softwareschmiede.slnx` | 0 | alle 17 Projekte wiederhergestellt | [dotnet-restore.log](package-scan/dotnet-restore.log) |
| Outdated, Solution, direkt | `dotnet list Softwareschmiede.slnx package --outdated` | 0 | vollständige direkte Outdated-Sicht erzeugt | [dotnet-list-outdated-toponly.log](package-scan/dotnet-list-outdated-toponly.log) |
| Outdated, Solution, transitiv | `dotnet list Softwareschmiede.slnx package --outdated --include-transitive` | 1 | bricht nach Restore mit `error: Sequence contains no matching element` ab | [dotnet-list-outdated-include-transitive.log](package-scan/dotnet-list-outdated-include-transitive.log) |
| Outdated, projektweise, transitiv | `dotnet list <projekt> package --outdated --include-transitive` für alle 17 Projekte | 16×0, 1×1 | nur `src/Softwareschmiede.IntegrationTests` scheitert mit demselben `Sequence contains no matching element`; alle anderen Projekte liefern eine Sicht | [per-project-log](package-scan/dotnet-list-outdated-per-project-include-transitive.log), [Exit-Codes](package-scan/dotnet-list-outdated-per-project-exitcodes.txt) |
| Vulnerable, transitiv | `dotnet list Softwareschmiede.slnx package --vulnerable --include-transitive` | 0 | für jedes Projekt „keine anfälligen Pakete“ | [dotnet-list-vulnerable-include-transitive.log](package-scan/dotnet-list-vulnerable-include-transitive.log) |
| Deprecated | `dotnet list Softwareschmiede.slnx package --deprecated` | 0 | für jedes Projekt „keine veralteten Pakete“ | [dotnet-list-deprecated.log](package-scan/dotnet-list-deprecated.log) |

Zusätzliche Probe: `dotnet list src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj package --outdated` ohne `--include-transitive` ist erfolgreich (Exit 0) und zeigt direkte Updates; siehe [probe-outdated-integrationtests-toponly.log](package-scan/probe-outdated-integrationtests-toponly.log). Die Ursache des Transitiv-Abbruchs wurde in der Bestandsaufnahme nicht verändert oder repariert.

## Von `dotnet list package --outdated` gemeldete direkte Update-Kandidaten

Diese Tabelle ist eine reine Bestandsaufnahme der Tool-Ausgabe, keine Update-Entscheidung.

| Projekt | Paket | aktuell | neueste laut Tool |
|---|---|---:|---:|
| `Softwareschmiede.App` | `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.App` | `Microsoft.Extensions.DependencyInjection` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.App` | `Microsoft.Extensions.Hosting` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.App` | `Microsoft.Extensions.Logging` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.App` | `Microsoft.Extensions.Logging.Console` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.App` | `Serilog.Extensions.Hosting` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.App` | `Serilog.Sinks.Console` | `6.1.1` | `6.1.2` |
| `Softwareschmiede.App` | `Serilog.Sinks.File` | `7.0.0` | `8.0.0` |
| `Softwareschmiede.IntegrationTests` | `Microsoft.AspNetCore.Mvc.Testing` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.IntegrationTests` | `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.IntegrationTests` | `Microsoft.NET.Test.Sdk` | `18.12.0` | `18.13.0` |
| `Softwareschmiede.IntegrationTests` | `xunit.runner.visualstudio` | `4.0.1` | `4.0.2` |
| `Softwareschmiede.IntegrationTests` | `xunit.v3` | `4.0.3` | `4.0.4` |
| `Softwareschmiede.Tests` | `Microsoft.EntityFrameworkCore.InMemory` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.Tests` | `Microsoft.Extensions.TimeProvider.Testing` | `11.0.1` | `11.1.0` |
| `Softwareschmiede.Tests` | `Microsoft.NET.Test.Sdk` | `18.12.0` | `18.13.0` |
| `Softwareschmiede.Tests` | `xunit.runner.visualstudio` | `4.0.1` | `4.0.2` |
| `Softwareschmiede.Tests` | `xunit.v3` | `4.0.3` | `4.0.4` |
| `Softwareschmiede` | `Microsoft.AspNetCore.SignalR.Client` | `11.0.0` | `11.0.1` |
| `Softwareschmiede` | `Microsoft.EntityFrameworkCore.Design` | `11.0.0` | `11.0.1` |
| `Softwareschmiede` | `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | `11.0.1` |
| `Softwareschmiede` | `Microsoft.Extensions.Caching.Memory` | `11.0.0` | `11.0.1` |
| `Softwareschmiede` | `Microsoft.Extensions.DependencyInjection` | `11.0.0` | `11.0.1` |
| `Softwareschmiede` | `Microsoft.Extensions.Logging` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.StatusServer.Tests` | `Microsoft.AspNetCore.Mvc.Testing` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.StatusServer.Tests` | `Microsoft.AspNetCore.SignalR.Client` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.StatusServer.Tests` | `Microsoft.NET.Test.Sdk` | `18.12.0` | `18.13.0` |
| `Softwareschmiede.StatusServer.Tests` | `Moq` | `4.20.72` | `4.21.0` |
| `Softwareschmiede.StatusServer.Tests` | `msTools.Updater` | `0.11.0-rc.8` | „Nicht in den Quellen gefunden“ |
| `Softwareschmiede.StatusServer.Tests` | `xunit.runner.visualstudio` | `4.0.1` | `4.0.2` |
| `Softwareschmiede.StatusServer.Tests` | `xunit.v3` | `4.0.3` | `4.0.4` |
| `Softwareschmiede.StatusServer` | `Microsoft.EntityFrameworkCore.Design` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.StatusServer` | `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | `11.0.1` |
| `Softwareschmiede.StatusServer` | `msTools.Updater` | `0.11.0-rc.8` | „Nicht in den Quellen gefunden“ |

Nicht als veraltet gemeldet wurden unter anderem `FlaUI.Core`/`FlaUI.UIA3` `5.0.0`, `coverlet.collector` `10.1.1`, `FluentAssertions` `8.11.0`, `Microsoft.AspNetCore.Identity.EntityFrameworkCore` `11.0.1`, `Moq` `4.21.0` und `SQLitePCLRaw.lib.e_sqlite3` `3.53.3`.
