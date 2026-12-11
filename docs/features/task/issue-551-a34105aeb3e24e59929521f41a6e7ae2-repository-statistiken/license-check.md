# Lizenzprüfung: Repository-Statistiken

## Ergebnis

**Keine Unstimmigkeiten**

## Geprüfter Stand

- Branch: `task/issue-551-a34105aeb3e24e59929521f41a6e7ae2-repository-statistiken`
- Basisbranch: `staging`
- Projekt-Lizenz: MIT (`LICENSE`, Zeilen 1-21)

## Prüfumfang

Gegen `staging` wurden Projekt-, Lock- und Manifestdateien für Drittanbieter-Abhängigkeiten verglichen, insbesondere:

- `*.csproj` / `**/*.csproj`
- `Directory.Packages.props` sowie weitere `*.props`/`*.targets`
- `packages.lock.json` / `**/packages.lock.json`
- `package.json` / `package-lock.json`
- `pyproject.toml` / `requirements*.txt`
- `go.mod` / `go.sum`
- `Cargo.toml` / `Cargo.lock`
- `*.sln` / `*.slnx`

Zusätzlich wurde geprüft, ob neu hinzugekommene, noch nicht versionierte Dateien solche Manifeste enthalten.

## Befund

Die einzige Änderung an einer relevanten Projektdatei ist:

- `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`

Dabei wurde ausschließlich folgendes Build-/Metadaten-Item ergänzt:

```xml
<InternalsVisibleTo Include="Softwareschmiede.StatusServer.Tests" />
```

Es wurde keine `PackageReference` hinzugefügt, entfernt oder in der Version geändert. Ebenso gibt es keine Änderungen an Lock- oder Manifestdateien anderer Paketmanager. Die im Projekt weiterhin referenzierten Pakete (`Microsoft.AspNetCore.Identity.EntityFrameworkCore`, `Microsoft.EntityFrameworkCore.Design`, `Microsoft.EntityFrameworkCore.Sqlite`, `msTools.Updater`) sind unverändert und daher nicht Gegenstand einer neuen Lizenzbewertung in diesem Branch.

## Bewertung

Da dieser Branch keine neue oder geänderte Drittanbieter-Abhängigkeit einführt, besteht kein zusätzliches Lizenzrisiko gegenüber `staging`. Die MIT-Projektlizenz bleibt unverändert; es wurden keine Kompatibilitätsprobleme festgestellt.

## Auflösungsweg

Nicht erforderlich.
