# Bestandsaufnahme: Wöchentliche NuGet-Paketprüfung 2026-KW51 (Issue #565)

Bestandsaufnahme der gesamten `Softwareschmiede.slnx` für den wöchentlichen, quellenbasierten Abhängigkeitsreview. Grundlage ist `requirement.md` im selben Verzeichnis. Es wurden keine Paketversionen, Projektdateien oder Produktivdateien geändert; alle erzeugten Nachweise liegen unter `inventory/`.

## Untersuchter Stand

- Branch: `task/issue-565-de3fa4c94fcb42bf8e2f9163dc81f8ef-woechentliche-nuget-paketpruef`
- Commit/merge-base mit `origin/staging`: `fee62510d6cbc0bdc1ee217d9585d1370943cf7f` (`fix: SCM-Polling von ACP-Turnlaufzeit entkoppelt (#563)`)
- Erhebungszeitpunkt: 15.12.2026, lokale Windows-/Desktop-Umgebung
- .NET SDK: `11.0.101`, Runtime/Host `11.0.1`
- Solution: `Softwareschmiede.slnx` mit 17 eingebundenen `.csproj`-Dateien

## Zusammenfassung

- **Paketstruktur:** 47 direkte `PackageReference`-Einträge mit 25 unterschiedlichen Paket-IDs. Es gibt kein Central Package Management, kein `Directory.Packages.props`, keine Lockfiles und kein `global.json`. Versionen werden dezentral je Projektdatei gepflegt.
- **Projekte ohne direkte Pakete:** Alle 8 Plugin-Projekte sowie `Softwareschmiede.AcpTestServer`, `Softwareschmiede.Plugin.Contracts` und `Softwareschmiede.StatusContracts` haben keine direkte Paketreferenz. Die eigentliche Paketfläche konzentriert sich auf Core, WPF-App, StatusServer und die drei Testprojekte.
- **Security-/Deprecation-Baseline:** `dotnet list Softwareschmiede.slnx package --vulnerable --include-transitive` meldet für jedes Projekt keine anfälligen Pakete; `dotnet list Softwareschmiede.slnx package --deprecated` meldet keine veralteten Pakete. Beide Läufe waren erfolgreich (Exitcode 0). Das ist ein Momentbefund der konfigurierten Quellen und ersetzt keine externe Advisory-/Release-Notes-Bewertung.
- **Wichtige Scan-Lücke:** `dotnet list Softwareschmiede.slnx package --outdated --include-transitive` bricht mit `error: Sequence contains no matching element` ab. Projektweise funktioniert der transitive Outdated-Scan für 16 von 17 Projekten; nur `src/Softwareschmiede.IntegrationTests` scheitert mit demselben Fehler. Die direkte Outdated-Sicht auf Solution-Ebene ist dagegen vollständig erfolgreich.
- **Direkte Update-Kandidaten:** Der überwiegende Teil sind Patch-Updates der Microsoft-/EF-Core-/ASP.NET-Familie von `11.0.0` auf `11.0.1`. Daneben meldet das Tool Testinfrastruktur (`Microsoft.NET.Test.Sdk 18.12.0 → 18.13.0`, `xunit.v3 4.0.3 → 4.0.4`, `xunit.runner.visualstudio 4.0.1 → 4.0.2`), `Moq 4.20.72 → 4.21.0` nur im StatusServer-Testprojekt, `Serilog.Sinks.Console 6.1.1 → 6.1.2`, `Serilog.Sinks.File 7.0.0 → 8.0.0` und `Microsoft.Extensions.TimeProvider.Testing 11.0.1 → 11.1.0`.
- **Versionsdrift:** `Moq` ist bereits uneinheitlich (`4.21.0` in Desktop-/Integrationstests, `4.20.72` im StatusServer-Testprojekt). Innerhalb der Microsoft-Paketfamilie steht `Microsoft.AspNetCore.Identity.EntityFrameworkCore` bereits auf `11.0.1`, während direkte EF-/Extensions-/ASP.NET-Clientpakete überwiegend auf `11.0.0` stehen. Ob diese Drift bewusst oder versehentlich ist, muss die Planung entscheiden.
- **Besondere Risikoposition `msTools.Updater`:** Der StatusServer und seine Tests binden den lokalen Prerelease `msTools.Updater 0.11.0-rc.8` aus `external/msTools.Updater` ein. Das Paket enthält nur eine `net10.0`-Lib mit `Microsoft.Extensions.* 10.0.7` und `System.Management 10.0.11`, wird aber in `net11.0`-Projekten verwendet. `dotnet list package --outdated` meldet „Nicht in den Quellen gefunden“. Eine öffentliche Update- oder Wartungslage ist damit aus der maschinellen Inventur nicht ableitbar.
- **Zwei getrennte Update-Subsysteme:** Die WPF-App besitzt einen eigenen Desktop-Updater mit GitHub-Releases, `update.json`, SHA-256-Verifikation und PowerShell-Dateiaustausch. Der StatusServer nutzt dagegen `msTools.Updater` mit `statusserver-update.json`, Admin-Oberfläche, Hintergrundorchestrierung, Locking und systemd-/Prozessintegration. Beide Systeme konsumieren unterschiedliche Manifeste und müssen getrennt bewertet werden.
- **EF-/Persistenzrisiko:** Beide Produktivsysteme führen SQLite-Migrationen beim Start aus. Die Desktop-Datenbank hat 54 Migrationen, die StatusServer-Datenbank 11. EF-Core wird nicht nur für CRUD, sondern auch für durable SCM-/Orchestrationswarteschlangen, Identity, ServerSettings und die Update-Einstellungen genutzt. EF-/SQLite-Updates sind daher trotz Patchcharakter nicht als rein mechanische Änderung einzustufen.
- **CI-Gates:** Der verbindliche PR-Gate besteht aus Formatprüfung, Security-Scan, statischem Build mit `TreatWarningsAsErrors=true`, regulären Tests und Coverage. Die OS-interface-Lane ist in der PR-CI separat und nicht blockierend. Die Packaging-Action erzeugt genau die Update-Artefakte `release.zip`, `update.json`, `statusserver-update.json` und die beiden StatusServer-RID-ZIPs; Manifestformatänderungen sind deshalb updatekritisch.
- **Test-Ausgangszustand nicht vollständig grün:** Build erfolgreich ohne Warnungen/Fehler. Reguläre Integrationstests (458/458), OS-interface-Integrationstests (19/19) und StatusServer-Tests (576 bestanden, 4 tokenbedingte Skips) sind grün. Die reguläre Desktop-Lane hat 3 bekannte Fehlschläge im ACP-/Orchestrationsbereich. Die separate OS-interface-Lane der Desktop-Tests hat 2 bekannte Fehlschläge in SCM-/WorkItems-E2E-Szenarien; die update-spezifischen Desktop-E2E-Bündel liefen dort jedoch erfolgreich.

## Detaildokumente

- [Paket- und Quelleninventar](inventory/pakete.md) — alle Projekte, direkte Paketversionen, NuGet-Quellen, Scan-Ergebnisse und Tool-Nachweise
- [CI-, Release- und Security-Inventar](inventory/ci-security.md) — wöchentliche Automatisierung, PR-/Staging-/Release-Gates und Update-Artefaktformate
- [Update-sensitive Produktivlogik und Paketintegrationen](inventory/logic.md) — Desktop-Updater, StatusServer-Updater, `msTools.Updater`, EF/SQLite, SignalR, Logging und Hosting
- [Modell-, EF-Core- und Persistenzinventar](inventory/models.md) — DbContexts, Migrationen, Update-Einstellungen, Konverter, Indizes und Bibliotheksmodellgrenzen
- [Tests und Ausgangszustand](inventory/tests.md) — ausgeführte Lanes, exakte Ergebnisse, bekannte Fehlschläge, TRX-/Log-Nachweise und update-spezifische Testabdeckung

## Maschinelle Befundlage im Überblick

| Prüfung | Ergebnis | Konsequenz für die Planung |
|---|---|---|
| `dotnet restore Softwareschmiede.slnx` | erfolgreich für alle 17 Projekte | Restore-Baseline vorhanden |
| Outdated direkt, Solution | erfolgreich, mehrere direkte Update-Kandidaten | als primäre direkte Inventur nutzbar |
| Outdated transitiv, Solution | **bricht mit `Sequence contains no matching element` ab** | transitive Bewertung darf nicht allein auf diesem Solution-Lauf aufbauen |
| Outdated transitiv, projektweise | 16/17 erfolgreich; nur IntegrationTests brechen ab | teilweise transitive Sicht vorhanden; verbleibende Lücke explizit behandeln |
| Vulnerable transitiv, Solution | keine anfälligen Pakete gemeldet | keine akuten Tool-basierten Security-Funde; externe Advisories trotzdem prüfen |
| Deprecated, Solution | keine veralteten Pakete gemeldet | Deprecation/Nachfolger extern gegen Quellen verifizieren |

Die vollständigen Logdateien und Exitcodes sind in [inventory/package-scan/](inventory/package-scan/) abgelegt.

## Planungsrelevante Risikoflächen

1. **Microsoft-/EF-Core-Patchlinie `11.0.0 → 11.0.1`**
   - Betrifft Core, WPF-App, StatusServer und Testprojekte gleichzeitig.
   - Wegen Startmigrationen, SQLite-Konvertern, Legacy-Schema-Pinning, Identity und Integrationstests ist eine koordinierte Bewertung nötig.
   - Die bereits vorhandene `11.0.1`-Version von `Microsoft.AspNetCore.Identity.EntityFrameworkCore` kann als Hinweis auf beabsichtigte Patchharmonisierung gelesen werden, ist aber kein Beweis.

2. **Testinfrastruktur**
   - `Microsoft.NET.Test.Sdk`, `xunit.v3`, `xunit.runner.visualstudio`, `coverlet.collector`, `FluentAssertions`, `Moq` und FlaUI beeinflussen Testdiscovery, VSTest-Modus, Assertions und Nachweisartefakte.
   - Die Projekte erzwingen bewusst `IsTestingPlatformApplication=false`; Änderungen am xunit-/Test-SDK-Zusammenspiel können daher alle Gates verändern, ohne Produktivcode zu betreffen.
   - Der `Moq`-Versionsunterschied ist die einzige direkte Mehrfachversion derselben Paket-ID und muss als Drift oder bewusste Abweichung eingeordnet werden.

3. **Serilog**
   - `Serilog.Sinks.Console 6.1.1 → 6.1.2` wirkt klein.
   - `Serilog.Sinks.File 7.0.0 → 8.0.0` ist dagegen ein Major-Update. Die produktive Konfiguration nutzt tägliche Rollierung, Dateigrößenlimit, `rollOnFileSizeLimit` und Retention; deshalb ist hier eine gesonderte Release-Notes-/Migrationsbewertung erforderlich.

4. **`Microsoft.Extensions.TimeProvider.Testing 11.0.1 → 11.1.0`**
   - Ein Minor-Update eines Testpakets. Besonders zeit- und timerabhängige Tests müssen danach beobachtet werden.

5. **`msTools.Updater`**
   - Lokaler Prerelease, keine maschinell auffindbare neuere Version, `net10.0`-Paket in `net11.0`-Verbrauchern, direkte Abhängigkeit des StatusServer-Self-Updates.
   - Die Bibliothek bestimmt Optionsfelder, Zustände, Ergebnis-Codes, Quelltypen, Hintergrunddienste, Locking und Installation. Ohne externe Quellenlage ist keine verantwortbare Update-Entscheidung möglich.
   - Die Testquelle nutzt ein anderes lokales Manifestschema als die produktive GitHub-Quelle; das ist eine wichtige Vertragslücke bei der Bewertung.

6. **Transitive Abhängigkeiten**
   - Wegen des Solution-weiten Toolabbruchs ist die transitive Inventur nicht vollständig belastbar.
   - Die Planung muss festlegen, ob projektweise Resultate, externe Paketquellen und Lock-/Restore-Artefakte als ausreichende Triangulation gelten oder ob der Toolfehler selbst als Folgeproblem dokumentiert wird.

7. **Release-/Update-Artefakte**
   - Desktop: erwartet `release.zip` und `update.json`, SHA-256, `Softwareschmiede.exe` im Paketroot.
   - StatusServer: erwartet `statusserver-update.json` mit Windows-/Linux-RID-Assets.
   - Paketupdates dürfen diese Verträge nicht versehentlich verändern; umgekehrt sind Manifestfragen keine Paketupdate-Kleinigkeit.

## Test-Ausgangszustand in Kurzform

| Lane | Ergebnis |
|---|---|
| Build `Debug` | erfolgreich, 0 Warnungen, 0 Fehler |
| `Softwareschmiede.Tests`, `Category!=OsInterface` | 3493 gesamt, 3487 bestanden, 3 bekannte Fehlschläge, 3 übersprungen |
| `Softwareschmiede.IntegrationTests`, `Category!=OsInterface` | 458 gesamt, 458 bestanden |
| `Softwareschmiede.IntegrationTests`, `Category=OsInterface` | 19 gesamt, 19 bestanden |
| `Softwareschmiede.StatusServer.Tests` | 580 gesamt, 576 bestanden, 4 tokenbedingt übersprungen |
| `Softwareschmiede.Tests`, `Category=OsInterface` | 117 gesamt, 107 bestanden, 2 bekannte Fehlschläge, 8 übersprungen |

Besonders relevant: Die beiden gebündelten Desktop-Update-E2E-Tests `General_UpdateFixtureSmoke_E2E` und `General_UpdateStartvarianten_E2E` waren in der OS-interface-Lane bestanden. Mindestens 85 nicht-E2E-Testmethoden plus zwei gebündelte E2E-Facts decken den Desktop-Updater ab; mindestens 46 Testmethoden decken den StatusServer-Updater ab. Details und Fehlernamen stehen in [inventory/tests.md](inventory/tests.md).

## Festgestellte Lücken und Entscheidungsbedarfe für `/plan`

1. **Externe Quellenbewertung fehlt noch bewusst:** Diese Bestandsaufnahme enthält Tool-Befunde und Codeverträge, aber noch keine vollständige Prüfung von nuget.org, GitHub-Repositories, Release Notes, Migration Guides, CVE/GHSA/NVD oder Wartungszuständen.
2. **Transitive Outdated-Sicht ist technisch eingeschränkt:** Der Solution-Lauf bricht ab; die Ursache wurde nicht verändert. Die Planung muss den Umgang mit dieser Messlücke festlegen.
3. **`msTools.Updater` ist quellenoffen im negativen Sinn:** Es existiert ein Repository-Verweis im Nuspec, aber keine verfügbare neue Version in den konfigurierten Paketquellen. Ob das GitHub-Repository, Tags oder ein Nachfolger belastbar sind, muss gesondert recherchiert und eskaliert werden.
4. **Versionsdrift ist nicht eindeutig klassifiziert:** `Moq` und die Microsoft-Patchstände können bewusste Abweichung oder versehentliche Drift sein.
5. **Testbaseline ist nicht grün:** Die bekannten drei regulären und zwei OS-interface-Fehlschläge müssen bei der späteren Bewertung von Paketupdates exakt abgeglichen werden. Sie sind keine automatische Paketregression, aber auch nicht als behoben oder irrelevant zu behandeln.
6. **Keine zentrale Versionsverwaltung:** Die dezentrale Pflege erhöht Aufwand und Drift-Risiko. Die Einführung von CPM/Lockfiles ist explizit nicht Scope dieses Laufs, kann aber als Folgeempfehlung bewertet werden.

## Abgrenzung

Diese Bestandsaufnahme trifft keine Entscheidung „aktualisieren/nicht aktualisieren/zurückstellen“ und nimmt keine Paketänderung vor. Sie liefert die verbindliche Ausgangslage für die Umsetzungsplanung: Paketfläche, maschinelle Befunde, update-sensitive Produktivpfade, CI-Gates und den realen Test-Ausgangszustand.
