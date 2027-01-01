# Lizenzprüfung der Abhängigkeiten

Stand: 2026-12-20  
Branch: `projekt-ereignisverarbeitung-schritt-1-projekt-schalter`  
Basisbranch: `projekt-ereignisverarbeitung`

## Ergebnis

**Status:** Keine Unstimmigkeiten

Der Branch führt **keine neue oder geänderte Drittanbieter-Abhängigkeit** ein. Weder committed noch im uncommitted Working Tree wurde eine Paket-Manifestdatei (`*.csproj`, `package.json`, `package-lock.json` oder Manifeste anderer Paketökosysteme) verändert oder neu angelegt. Die vorhandenen Abhängigkeiten wurden dennoch direkt und — soweit aus den vorhandenen Lock-/Assets-Dateien ermittelbar — transitiv auf Lizenzkompatibilität geprüft; es wurden keine GPL-/AGPL-Lizenzen und keine unbekannten Lizenzen gefunden.

## Projektlizenz und Vertriebsmodell

- Projektlizenz: MIT (Quelle: `LICENSE`, Zeilen 1–21; zusätzlich `README.md`, Abschnitt „Lizenz")
- Vertriebsmodell: Open-Source-Release mit Quell- und Binärweitergabe über GitHub-Releases (Quelle: `README.md` Release-/Update-Abschnitte sowie `THIRD_PARTY_LICENSES.md`, Einleitung). Das Repository enthält zusätzlich den optional separat zu betreibenden ASP.NET-Core-`StatusServer`; damit wäre Netzwerk-Copyleft grundsätzlich relevant, es wurde aber keine AGPL-lizenzierte Abhängigkeit gefunden.

## Branch-Differenz und Nachweis

Ermittelte Paketökosysteme im Repository:

- NuGet: `*.csproj` unter `src/`, `server/` und `plugins/`; keine `packages.config` und keine `Directory.Packages.props` gefunden.
- npm: nur Root-`package.json` und `package-lock.json` für die Release-Automatisierung.
- Python, Go, Rust und Java/Kotlin: keine Manifestdateien gefunden.

Prüfung der Branch-Differenz:

1. `git diff --name-only --diff-filter=AM $(git merge-base HEAD projekt-ereignisverarbeitung) -- '*.csproj' 'packages.config' 'Directory.Packages.props' 'package.json' 'package-lock.json' 'yarn.lock' 'requirements.txt' 'pyproject.toml' 'Pipfile.lock' 'go.mod' 'go.sum' 'Cargo.toml' 'Cargo.lock' 'pom.xml' 'build.gradle' 'build.gradle.kts'`  
   Ergebnis: **keine Ausgabe**.
2. Ergänzend wegen des uncommitted Implementierungsstands: `git diff --name-only --diff-filter=AM projekt-ereignisverarbeitung -- <dieselben Manifestmuster>`  
   Ergebnis: **keine Ausgabe**.
3. `git ls-files --others --exclude-standard -- <dieselben Manifestmuster>`  
   Ergebnis: **keine Ausgabe** — auch die neuen, noch untrackten Migrationsdateien sind keine Paketmanifeste.
4. Der Working-Tree-/Branch-Diff enthält nur Feature-Dokumentation, C#-Quell-/Testdateien und EF-Core-Migrationsdateien. Die Implementierung besteht erkennbar aus einem projektbezogenen booleschen Schalter sowie dessen Verarbeitung und verwendet vorhandene Projekt- und Frameworkfunktionen.

Damit ist belegt: In diesem Branch ist jedes Paket in der folgenden Tabelle bereits Bestandteil des Basisbranches; die Spalte „Neu/geändert" ist ausnahmslos `Nein`.

## Abhängigkeiten

### Direkte NuGet-Abhängigkeiten

| Paket | Version | Neu/geändert in diesem Branch | Lizenz | Kategorie | Bewertung |
|-------|---------|-------------------------------|--------|-----------|-----------|
| coverlet.collector | 10.1.1 | Nein | MIT | Permissiv | Unauffällig |
| FlaUI.Core | 5.0.0 | Nein | MIT (mitgelieferte `LICENSE.txt`) | Permissiv | Unauffällig |
| FlaUI.UIA3 | 5.0.0 | Nein | MIT (mitgelieferte `LICENSE.txt`) | Permissiv | Unauffällig |
| FluentAssertions | 8.11.0 | Nein | Xceed Community License / kommerzielle Lizenz für Nutzung außerhalb der Community-Bedingungen | Proprietär/Kommerziell | Unauffällig im aktuellen Einsatz: MIT-lizenziertes Open-Source-Projekt, ausschließlich Testprojekte, kein Publish-Output; eine kommerzielle Nutzung der Testwerkzeuge außerhalb dieser Bedingungen wäre separat zu lizenzieren |
| Microsoft.AspNetCore.Identity.EntityFrameworkCore | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.AspNetCore.Mvc.Testing | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.AspNetCore.SignalR.Client | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.EntityFrameworkCore.Design | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.EntityFrameworkCore.InMemory | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.EntityFrameworkCore.Sqlite | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.Extensions.Caching.Memory | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.Extensions.DependencyInjection | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.Extensions.Hosting | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.Extensions.Logging | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.Extensions.Logging.Console | 11.0.1 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.Extensions.TimeProvider.Testing | 11.1.0 | Nein | MIT | Permissiv | Unauffällig |
| Microsoft.NET.Test.Sdk | 18.13.0 | Nein | MIT | Permissiv | Unauffällig |
| Moq | 4.21.0 | Nein | BSD-3-Clause | Permissiv | Unauffällig |
| msTools.Updater | 0.11.0-rc.8 | Nein | MIT | Permissiv | Unauffällig |
| Serilog.Extensions.Hosting | 11.0.1 | Nein | Apache-2.0 | Permissiv | Unauffällig |
| Serilog.Sinks.Console | 6.1.2 | Nein | Apache-2.0 | Permissiv | Unauffällig |
| Serilog.Sinks.File | 7.0.0 | Nein | Apache-2.0 | Permissiv | Unauffällig |
| SQLitePCLRaw.lib.e_sqlite3 | 3.53.3 | Nein | SQLite Public Domain (mitgelieferte `LICENSE.txt`); zugehörige SQLitePCLRaw-Basispakete Apache-2.0 | Permissiv/Public Domain | Unauffällig |
| xunit.runner.visualstudio | 4.0.2 | Nein | Apache-2.0 | Permissiv | Unauffällig |
| xunit.v3 | 4.0.4 | Nein | Apache-2.0 | Permissiv | Unauffällig |

### Direkte npm-Abhängigkeiten

Die npm-Pakete sind ausschließlich `devDependencies` der Release-Automatisierung (`semantic-release`) und werden nicht als Teil der Anwendung ausgeliefert.

| Paket | Version laut Lockfile | Neu/geändert in diesem Branch | Lizenz | Kategorie | Bewertung |
|-------|-----------------------|-------------------------------|--------|-----------|-----------|
| @semantic-release/commit-analyzer | 9.0.2 | Nein | MIT | Permissiv | Unauffällig |
| @semantic-release/github | 8.1.0 | Nein | MIT | Permissiv | Unauffällig |
| @semantic-release/release-notes-generator | 10.0.3 | Nein | MIT | Permissiv | Unauffällig |
| semantic-release | 25.0.7 | Nein | MIT | Permissiv | Unauffällig |

### Transitive Abhängigkeiten

Ohne Build oder Restore wurden die bereits vorhandenen `obj/project.assets.json`-Dateien aller 17 .NET-Projekte sowie das Root-`package-lock.json` ausgewertet.

- NuGet: 110 eindeutige Paketversionen inklusive transitiver Pakete. Für alle lag maschinenlesbare Lizenzmetadata oder eine mitgelieferte Lizenzdatei vor; unbekannte Lizenzen: **0**. Die Rohdaten enthielten zwei dateibasierte Lizenzen, die manuell als MIT (`Interop.UIAutomationClient`) und SQLite Public Domain (`SQLite`) verifiziert wurden. Verteilung nach dieser Auflösung: 86 MIT, 20 Apache-2.0, 1 BSD-3-Clause, 2 SQLite Public Domain (`SQLitePCLRaw.lib.e_sqlite3` und `SQLite`), 1 Xceed Community License (`FluentAssertions`). Keine GPL-, AGPL-, LGPL- oder MPL-Lizenz gefunden.
- npm: 587 Lockfile-Paketentries der reinen Release-Entwicklungswerkzeuge. Lizenzverteilung: überwiegend MIT/ISC/Apache-2.0/BSD/BlueOak/CC0; zusätzlich 1 Artistic-2.0 (`npm` selbst als ausgeführtes Entwicklungswerkzeug), 2 CC-BY-3.0 (`spdx-exceptions`-Daten), 1 Python-2.0 (`argparse`). Das im Lockfile ohne Lizenzfeld geführte `qrcode-terminal` 0.12.0 wurde über die versionspassende Upstream-`LICENSE` (`gtanner/qrcode-terminal`, Tag `0.12.0`) als Apache-2.0 verifiziert. Keine GPL- oder AGPL-Lizenz gefunden.
- Die genannten npm-Sonderlizenzen erzeugen hier keine Unstimmigkeit, weil die Pakete nicht in die Anwendung eingebunden oder mit ihr weitergegeben werden, sondern ausschließlich als Release-/Entwicklungswerkzeug ausgeführt werden. Ebenso wenig entsteht durch die ausschließlich testbezogene Nutzung von `FluentAssertions` eine zusätzliche Pflicht im ausgelieferten Produkt.

## Unstimmigkeiten

Keine.

## Einschränkungen der Prüfung

- Gemäß Vorgabe wurden kein Build, kein Restore und keine Tests ausgeführt. Die transitive NuGet-Auswertung nutzt die bereits im Working Tree vorhandenen `obj/project.assets.json`-Dateien. Da keine Paketmanifeste gegenüber dem Basisbranch verändert wurden, betrifft diese Einschränkung die Branch-Bewertung nicht.
- Die Bewertung der Xceed Community License gilt für den aktuell dokumentierten Einsatz im MIT-lizenzierten Open-Source-Projekt als reine Testabhängigkeit ohne Publish-Output. Bei einem Wechsel zu kommerzieller/closed-source Entwicklung oder einer Auslieferung der Testassemblies wäre diese Bewertung erneut zu prüfen.
