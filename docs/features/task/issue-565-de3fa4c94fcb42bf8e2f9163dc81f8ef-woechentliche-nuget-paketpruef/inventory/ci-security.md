# CI-, Release- und Security-Inventar

Dieses Dokument erfasst die Automatisierung, die Paketprüfungen und Release-/Update-Artefakte erzeugt oder bei Paketänderungen als Gate wirkt.

## Wöchentliche Automatisierung

| Workflow | Zeitplan | Zweck |
|---|---|---|
| `.github/workflows/security-scan.yml` | montags 04:00 UTC plus `workflow_dispatch` | scannt direkte und transitive NuGet-Pakete auf bekannte Schwachstellen |
| `.github/workflows/review-nuget-packages.yml` | montags 06:00 UTC plus `workflow_dispatch` | erzeugt über `create-review-issue.yml` das wöchentliche NuGet-Review-Issue |

Das Review-Issue fordert ausdrücklich Analyse verfügbarer Updates, Security-Updates, Schwachstellen, veralteter/ungepflegter Pakete, Nachfolgepakete und Breaking Changes sowie konkrete Update-Empfehlungen mit Risikobewertung. Niedriges bis mittleres Risiko soll direkt als PR gegen `staging` umgesetzt werden; riskante/aufgeschobene Punkte gehören in PR-Body oder Folge-Issue.

## Security-Scan-Implementierung

Die gemeinsame Composite Action `.github/actions/security-scan/action.yml` führt aus:

```powershell
dotnet list Softwareschmiede.slnx package --vulnerable --include-transitive
```

Die Ausgabe wird in `vulnerable-packages-scan.log` geschrieben und als Artefakt hochgeladen. Die Action schlägt fehl, wenn die Ausgabe entweder `has the following vulnerable packages` oder `Severity` enthält. Sie wird verwendet:

- als Gate 2 der statischen PR-Checks in `.github/workflows/pr-staging-ci.yml` (Artefakt `vulnerable-packages-pr`),
- als Gate 2 der Staging-Checks in `.github/workflows/staging-ci.yml` (Artefakt `vulnerable-packages-staging`),
- im eigenständigen Wochenscan `.github/workflows/security-scan.yml` (Artefakt `vulnerable-packages-scan`).

Der Scan hängt damit exakt an der Erkennungslogik und Ausgabeform des aktuellen .NET SDKs. Eine SDK-/NuGet-CLI-Änderung der Ausgabetexte kann die String-Erkennung beeinflussen.

## PR-CI gegen `staging`

`.github/workflows/pr-staging-ci.yml` läuft auf `windows-latest` mit .NET `11.0.x` und ist in folgende Gates gegliedert:

1. `dotnet format Softwareschmiede.slnx --verify-no-changes --no-restore`
2. Security Scan über die Composite Action
3. `dotnet build Softwareschmiede.slnx -c Debug --no-restore -p:TreatWarningsAsErrors=true`
4. reguläre Tests aller drei Testprojekte (`Category!=OsInterface` für die beiden ersten Testprojekte)
5. Coverage-Schwelle 70 % für `Softwareschmiede.Tests` plus `Softwareschmiede.IntegrationTests`

Die OS-Interface-Lane ist ein separater, nicht blockierender Job (`continue-on-error: true`, bis zu 30 Minuten) und setzt auf GitHub-Runnern `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1` sowie `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`. Bei Fehlern werden Flaky-Tests einmal über `scripts/Retry-FlakyTests.ps1` wiederholt und anschließend analysiert. Der aggregierende `ci gate`-Job hängt nur an `static-checks` und `build-and-test`, nicht an der OS-Interface-Lane.

## Staging-/Pre-Release-CI

`.github/workflows/staging-ci.yml` wiederholt die statischen und regulären Gates auf Push nach `staging`. Zusätzlich ermittelt ein `version`-Job über semantic-release die nächste Version und einen RC-Zähler. Bei releasewürdigen Änderungen erzeugt der `prerelease`-Job ein GitHub-Prerelease mit diesen Assets:

- `release.zip`
- `update.json`
- `statusserver-update.json`
- `statusserver-win-x64.zip`
- `statusserver-linux-x64.zip`

Der `release-gate`-Job aggregiert static checks, build/test, Versionsentscheid und Prerelease.

## Finale Release-CI

`.github/workflows/release.yml` läuft auf Push nach `main` und Tags `v*.*.*`. Für neu erzeugte Releases führt sie erneut die drei regulären Testprojekte aus; die OS-Interface-Läufe sind dort `continue-on-error`. Danach nutzt sie dieselbe Composite Packaging Action wie die Staging-CI und lädt bzw. repariert die gleichen fünf Release-Assets.

## Packaging- und Update-Artefakte

`.github/actions/build-and-package/action.yml` ist für Paketprüfungen besonders relevant, weil es die tatsächlichen Update-Verträge erzeugt:

- Desktop: `dotnet publish src/Softwareschmiede.App/Softwareschmiede.App.csproj -c Release -r win-x64 --self-contained true`.
- Die publizierte `Softwareschmiede.App.exe` wird für Releases bewusst in `Softwareschmiede.exe` umbenannt; lokale Dev-Builds behalten den Namen `Softwareschmiede.App.exe`.
- `publish/version.json` enthält `version`, `tagName`, `commit`, `createdAtUtc` und ist Eingang des eigenen Desktop-Updaters.
- StatusServer: self-contained Publishes für `win-x64` und `linux-x64`.
- Pro StatusServer-RID wird `release-metadata.json` mit `version`, `publishedAt`, `commitSha`, `repository`, `runtimeIdentifier` erzeugt. Der Kommentar nennt ausdrücklich `msTools.Updater` bzw. `ReleaseMetadataInstalledVersionProvider` als Konsumenten.
- `update.json` enthält genau einen Asset-Eintrag `platform=windows`, `runtimeIdentifier=win-x64`, `assetName=release.zip`, Download-URL, SHA-256 und Größe.
- `statusserver-update.json` enthält zwei Asset-Einträge: Windows/`win-x64` mit `statusserver-win-x64.zip` und Linux/`linux-x64` mit `statusserver-linux-x64.zip`, jeweils mit URL, SHA-256 und Größe.

Damit gibt es zwei unterschiedliche Update-Konsumenten desselben Release-Formats:

1. Der eigene Desktop-Updater erwartet hart codiert `release.zip` und `update.json` und validiert den SHA-256-Eintrag für `release.zip`.
2. `msTools.Updater` im StatusServer erwartet `statusserver-update.json` und wählt darin über Plattform plus Runtime-Identifier das passende ZIP.

## Konsequenz für die Paketprüfung

- Ein Update von Testpaketen (`xunit.v3`, Test SDK, Moq, FlaUI, coverlet) kann die blockierenden und nicht blockierenden Lanes unterschiedlich beeinflussen.
- Ein Update von EF-Core oder ASP.NET/Identity kann Build, Migrationen, Tests und Release gleichzeitig berühren.
- Ein Update von Serilog oder Microsoft-Extensions kann den Desktop-Start und damit sowohl reguläre Tests als auch FlaUI-E2E-Starts verändern.
- `msTools.Updater` wird von keinem CI-Job selbst gebaut; die CI konsumiert nur die binäre lokale `.nupkg`. Release-/Manifest-Erzeugung liegt dagegen vollständig im Repo und ist in der Packaging Action dokumentiert.
