# Umsetzungsplan: Wöchentliche NuGet-Paketprüfung 2026-KW51 (Issue #565)

## Übersicht

Es wird ein vollständiger, quellenbasierter Abhängigkeitsreview der gesamten `Softwareschmiede.slnx` für den aktuellen `staging`-Stand durchgeführt. Alle 25 direkt referenzierten Paket-IDs sowie sicherheits-, veraltungs- oder driftrelevante transitive Abhängigkeiten werden mit maschinellen Scans und externen Quellen bewertet; unbedenkliche beziehungsweise vertretbar mittelriskante Updates werden in einem Pull Request gegen `staging` umgesetzt. Hochriskante, unklare oder blockierte Maßnahmen — insbesondere `msTools.Updater` und das Major-Update `Serilog.Sinks.File 7.0.0 → 8.0.0` — erhalten gesonderte Entscheidungs- und Nachverfolgungspfade statt stillschweigend ausgelassen oder erzwungen zu werden.

## Scope-Klärung

Verbindliche fachliche Abgrenzung vor der Umsetzung:

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Ein wöchentlicher Paketprüfungslauf für den aktuellen `staging`-Stand der gesamten `Softwareschmiede.slnx`; jede direkte Paketreferenz je Projekt und jede relevante transitive Abhängigkeit ist eine eigene Bewertungs- und Entscheidungseinheit mit genau einem Ergebnis: `aktualisieren`, `nicht aktualisieren`, `zurückstellen`, `ersetzen` oder `gesondert eskalieren`. |
| Auslösende Ereignisse | Das automatisiert erzeugte Wochenreview-Issue #565 aus `.github/workflows/review-nuget-packages.yml`; die Ausführung erfolgt einmalig für 2026-KW51 auf dem dann aktuellen `staging`-Stand. |
| Erwartete Wirkung | Ein nachvollziehbarer, quellenbelegter Paketbefund sowie — soweit vertretbar — ein Pull Request gegen `staging` mit den freigegebenen Updates, vollständiger Entscheidungstabelle, Risiko-/Breaking-Change-Begründungen, Validierung, CI-Ergebnis und Folge-Issue-Links. Da aktuell konkrete Update-Kandidaten existieren, ist dieser PR-Pfad der erwartete Happy Path. Falls ausnahmsweise kein Update vertretbar ist, wird der vollständige Befund als strukturierter Kommentar an Issue #565 bzw. im SCM-Abschluss dokumentiert; ein künstlich leerer PR wird nicht erzeugt. |
| Umgang mit fehlenden Objekten | **Aktueller `staging`-Stand:** vor Bewertung erneut herstellen und den Arbeitsbranch darauf aktualisieren. **Fehlende öffentliche Paketinformationen:** nicht annehmen, sondern als Informationslücke dokumentieren; bei `msTools.Updater` eskalieren oder zurückstellen. **Fehlende Folge-Issues:** für zurückgestellte sicherheitsrelevante, aufwendige oder entscheidungsoffene Maßnahmen erzeugen und im Pull Request verlinken. **Fehlende Update-Notwendigkeit:** vollständig dokumentieren statt künstlich Updates zu erzeugen. **Fehlende transitive Sicht:** durch projektweise Scans, `project.assets.json`-Analyse und externe Paketquellen triangulieren; verbleibende Lücke sichtbar machen. |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | Keine Einführung von Central Package Management, `Directory.Packages.props`, `packages.lock.json`, kein Dependabot-/Renovate-Rollout und kein Wechsel des Update-Automatisierungswerkzeugs in diesem Lauf. | Diese Maßnahmen sind strukturelle Umbauten und würden die Wochenprüfung mit Architektur- und Reproduzierbarkeitsentscheidungen vermischen; sie dürfen höchstens als Folgeempfehlung oder separates Issue dokumentiert werden. | bestätigt — bestätigt durch Issue #565 / SCM-Auftrag vom 15.12.2026 |
| 2 | Keine unabhängigen Refactorings, Formatumbauten oder Strukturänderungen im selben Pull Request. | Der PR soll paketbezogen klein, prüfbar und rückführbar bleiben. | bestätigt — bestätigt durch Issue #565 / SCM-Auftrag vom 15.12.2026 |
| 3 | Keine produktive Verhaltensänderung über das jeweilige Paketupdate hinaus; Codeanpassungen nur, wenn sie unmittelbar durch ein freigegebenes Update erforderlich werden. | Die Aufgabe ist Wartung, nicht Feature- oder Refactoring-Entwicklung. | bestätigt — bestätigt durch Issue #565 / SCM-Auftrag vom 15.12.2026 |
| 4 | Kein stiller Verzicht auf kritische oder hochstufige Security-Updates. | Solche Updates dürfen nur mit sichtbarer Begründung, Quellenlage und Folge-Issue zurückgestellt werden. | bestätigt — bestätigt durch Issue #565 / SCM-Auftrag vom 15.12.2026 |
| 5 | Keine automatische Harmonisierung abweichender Paketversionen ohne Bewertung, ob bewusste Abweichung oder versehentliche Drift vorliegt. | Betrifft insbesondere `Moq` und die Microsoft-/EF-/ASP.NET-Patchstände; eine Harmonisierung kann richtig sein, muss aber evidenzbasiert erfolgen. | bestätigt — bestätigt durch Issue #565 / SCM-Auftrag vom 15.12.2026 |
| 6 | Keine Behebung der fünf bereits vorab bekannten, nicht updatebezogenen Testfehlschläge als Teil dieses Paketlaufs. | Sie sind Baseline-Rauschen außerhalb des Update-Subsystems; sie müssen abgegrenzt, aber nicht in diesem Wartungsauftrag repariert werden. | bestätigt — bestätigt durch Issue #565 / SCM-Auftrag vom 15.12.2026 |

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Bewertungsgrundsatz | Evidenz vor Semver: Jede Entscheidung kombiniert maschinellen Befund, externe Quellen, Risiko und Testnachweis. | Ein reines `dotnet list package --outdated` reicht weder für Security- noch für Breaking-Change- oder Wartungsbewertung. |
| Review-Modus | Dieser Lauf bleibt ein manuell kuratierter Review. Dependabot/Renovate ist nicht Teil des PR und darf höchstens als Folgeempfehlung oder separates Thema dokumentiert werden. | Die verbindliche Aufgabenstellung verlangt Quellen-, Risiko- und Begründungspflicht je Paket; ein zusätzlicher Automatisierungsumbau würde den Wochenlauf vermischen. |
| Quellenmodell | Mehrquellen-Triangulation je Paket: nuget.org-Seite/API, verlinktes Projekt-Repository, Release Notes/Changelog/Migration Guide, GitHub Advisory Database/GHSA, CVE/NVD und Wartungszustand. | NuGet allein zeigt häufig keine Migrationen, Supportlage oder Repository-Aktivität; Advisory-Datenbanken allein erfassen keine Verhaltensänderungen. |
| Microsoft-/EF-/ASP.NET-Patchlinie | Die direkten `11.0.0 → 11.0.1`-Updates werden als koordinierte Paketfamilie bewertet und bei Freigabe möglichst einheitlich über Core, WPF-App, StatusServer und Tests aktualisiert. | Die Projekte teilen transitive `Microsoft.*`-Abhängigkeiten; eine teilweise Aktualisierung würde die bereits vorhandene Patchdrift vergrößern. EF-/Identity-/Datenbankverhalten erzwingt trotz Patchcharakter eine gesonderte Release-Notes- und Testprüfung. |
| Testinfrastruktur | `Microsoft.NET.Test.Sdk`, `xunit.v3`, `xunit.runner.visualstudio`, `Microsoft.Extensions.TimeProvider.Testing` und `Moq` werden als eigene, von der Microsoft-Produktivpatchlinie getrennte Bewertungsgruppe behandelt. | Testpakete verändern keine Produktivfunktion, können aber Discovery, VSTest-Modus, TRX, Coverage und damit jedes Gate verändern; Regressionen müssen isolierbar bleiben. |
| Serilog | `Serilog.Extensions.Hosting 11.0.0 → 11.0.1` und `Serilog.Sinks.Console 6.1.1 → 6.1.2` werden normal bewertet; `Serilog.Sinks.File 7.0.0 → 8.0.0` erhält einen eigenen Major-Update-Pfad mit Standardentscheidung `zurückstellen` plus Folge-Issue/Dokumentation. Eine Aufnahme in den Wochenlauf ist nur zulässig, wenn ein eindeutiger Migration Guide und eine eindeutig unbedenkliche Quellenlage vorliegen und alle verbindlichen Gates erfolgreich sind. | Die produktive Konfiguration nutzt tägliche Rollierung, Dateigrößenlimit, `rollOnFileSizeLimit` und Retention; genau diese Semantik kann ein Major-Update verändern. |
| `msTools.Updater` | Kein Update und kein Ersatz ohne belastbare öffentliche Quellenlage. Repository, Tags/Releases, Commits, NuGet-Verfügbarkeit, Nachfolger und Paket-/TFM-Kompatibilität werden gesondert recherchiert; bei Informationslücke ist das Ergebnis `gesondert eskalieren` oder `zurückstellen` mit separatem Folge-Issue. | Die lokale Prerelease steuert den sicherheits- und betriebskritischen Self-Update-Pfad des StatusServers und ist nicht über die konfigurierten Paketquellen aktualisierbar. |
| Transitive Abhängigkeiten | Keine neue direkte Pinning-Version für transitive Pakete, solange ein direktes Elternpaket sauber aktualisiert werden kann oder kein Security-Zwang besteht. | Direkte Pins auf transitive Pakete erhöhen Drift und Wartungslast. Ausnahme: ein kritischer/hoher Advisory-Befund ohne sauberen Eltern-Updatepfad; dann mit expliziter Begründung und Folge-Issue. |
| Versionsdrift | `Moq` und Microsoft-Patchungleichheiten werden zunächst per Git-Historie/Projektkontext als bewusst oder versehentlich klassifiziert; nur dann harmonisiert oder dokumentiert. Findet sich für `Moq 4.20.72` im StatusServer-Testprojekt kein bewusster Pinning-Grund, ist die Harmonisierung auf die bereits anderweitig verwendete Version `4.21.0` ein zulässiges niedriges/vertretbares Wartungsupdate. | Verhindert sowohl blinde Normalisierung als auch das dauerhafte Übersehen versehentlicher Drift. |
| PR-Strategie | Freigegebene Updates werden in wenigen thematisch trennbaren Blöcken in denselben Wochen-PR übernommen: Microsoft-/EF-/ASP.NET-Patchfamilie, Testinfrastruktur, Serilog-Nichtmajor-Updates sowie ggf. `Moq`-Harmonisierung. | Trennbare Blöcke erleichtern Diagnose und Revert, ohne den vorgegebenen Wochen-PR zu vervielfachen. |
| Ablage der Befunde | Der Pull-Request-Body ist der verbindliche Nachweis bei Änderungen und wegen der vorhandenen konkreten Update-Kandidaten der erwartete Happy Path. Er enthält die vollständige Entscheidungstabelle und Quellenverweise. Ist ausnahmsweise kein Update vertretbar, wird statt eines künstlich leeren PR ein strukturierter Kommentar an Issue #565 bzw. im SCM-Abschluss abgelegt. | Der PR ist der vorhandene, reviewbare Governance-Mechanismus; der Issue-/SCM-Kommentar ist der bestätigte Ablageweg für den Sonderfall ohne umsetzbare Änderung. |

## Paketbezogene Bewertungs- und Entscheidungsvorgaben

Die folgende Vorgabe ist noch keine Update-Entscheidung. Sie legt fest, welche direkten Paket-IDs vollständig bewertet werden müssen und welche vorläufige Risiko-/Entscheidungslogik gilt. „Direktkandidat“ bedeutet nur, dass `dotnet list package --outdated` eine neuere Version meldet.

| Paket / Gruppe | Verteilung im Stand | Direktkandidat laut Inventur | Pflichtprüfung und vorläufige Behandlung |
|---|---|---|---|
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | StatusServer `11.0.1` | kein Tool-Update | Security-, Identity- und EF-Patchlinienlage prüfen; als Referenz für die bereits vorhandene `11.0.1`-Linie einordnen. Keine Änderung ohne Befund. |
| `Microsoft.AspNetCore.Mvc.Testing` | IntegrationTests und StatusServer.Tests `11.0.0` | `11.0.1` | Patchfamilie Microsoft/ASP.NET; Release Notes und Security-Fixes prüfen. Bei sauberer Evidenz und erfolgreichen HTTP-/StatusServer-Tests als niedrig bis vertretbar mittel im PR möglich. |
| `Microsoft.AspNetCore.SignalR.Client` | Core und StatusServer.Tests `11.0.0` | `11.0.1` | Patchfamilie; Reconnect-/Serialisierungs-/TestServer-Hinweise prüfen. Nur koordiniert mit Microsoft-Patchfamilie aktualisieren. |
| `Microsoft.EntityFrameworkCore.Design` | Core und StatusServer `11.0.0` | `11.0.1` | Design-Time-/Migrationsverhalten prüfen; nicht isoliert von Providerpaketen aktualisieren. |
| `Microsoft.EntityFrameworkCore.InMemory` | Desktop-Tests `11.0.0` | `11.0.1` | Mit produktiver EF-Core-Version konsistent halten; sonst wird die Testlinie gegenüber Produktion verfälscht. |
| `Microsoft.EntityFrameworkCore.Sqlite` | Core, WPF-App, IntegrationTests, StatusServer `11.0.0` | `11.0.1` | Höchste Aufmerksamkeit innerhalb der Patchfamilie: Startmigrationen, SQLite-Konverter, Legacy-Schema, gefilterte Indizes, Identity, durable Queues. Nur nach Release-Notes-/Security-Prüfung und erfolgreichen EF-/Integrationsnachweisen im Wochen-PR; andernfalls zurückstellen. |
| `Microsoft.Extensions.Caching.Memory` | Core `11.0.0` | `11.0.1` | Microsoft-Patchfamilie; Verhalten/DI-Lebenszyklen prüfen. |
| `Microsoft.Extensions.DependencyInjection` | Core und WPF-App `11.0.0` | `11.0.1` | Microsoft-Patchfamilie; wegen sehr breiter Scope-/Lifetime-Nutzung keine isolierte Teilaktualisierung. |
| `Microsoft.Extensions.Hosting` | WPF-App `11.0.0` | `11.0.1` | Host-Lebenszyklus und Hosted-Service-Verhalten prüfen. |
| `Microsoft.Extensions.Logging` | Core und WPF-App `11.0.0` | `11.0.1` | Logging-Verhalten und Abhängigkeitskonsistenz mit Serilog prüfen. |
| `Microsoft.Extensions.Logging.Console` | WPF-App `11.0.0` | `11.0.1` | Microsoft-Patchfamilie; zusammen mit `Microsoft.Extensions.Logging` bewerten. |
| `Microsoft.Extensions.TimeProvider.Testing` | Desktop-Tests `11.0.1` | `11.1.0` | Minor-Update eines Testpakets; Breaking Changes/Behavior Changes in Timer-/Fake-Time-APIs prüfen. Nur bei sauberer Evidenz und grünen zeitabhängigen Tests als vertretbar mittel aufnehmen. |
| `SQLitePCLRaw.lib.e_sqlite3` | Core und WPF-App `3.53.3` | kein Tool-Update | Native SQLite-/ABI-/Plattformlage und Advisorylage prüfen; transitive `SQLite 3.53.4 → 3.55.0`-Sicht einordnen, aber keine transitive Version ohne direkten Grund pinnen. |
| `Serilog.Extensions.Hosting` | WPF-App `11.0.0` | `11.0.1` | Release Notes und Kompatibilität mit `Microsoft.Extensions.Hosting`/`Serilog` prüfen; bei Patchcharakter als niedrig bis vertretbar mittel möglich. |
| `Serilog.Sinks.Console` | WPF-App `6.1.1` | `6.1.2` | Patchnotes prüfen; bei fehlenden Breaking Changes voraussichtlich niedrigriskant. |
| `Serilog.Sinks.File` | WPF-App `7.0.0` | `8.0.0` | Gesonderter Major-Pfad: vollständiges Changelog der Major-Linie, Migration Guide, Änderungen an Rollierung/Retention/Dateilimits/Dateinamen/Buffering/Shared Access prüfen. Standard ist Zurückstellen plus Folge-Issue/Dokumentation; ohne eindeutigen Migration Guide und eindeutig unbedenkliche Quellenlage nicht im Wochen-PR. |
| `FlaUI.Core` | Desktop-Tests `5.0.0` | kein Tool-Update | Security-, Deprecation- und Wartungslage prüfen; keine Änderung ohne Befund. |
| `FlaUI.UIA3` | Desktop-Tests `5.0.0` | kein Tool-Update | Wie `FlaUI.Core`; zusätzlich UIA3-/Windows-Kompatibilität im Blick behalten. |
| `coverlet.collector` | alle drei Testprojekte `10.1.1` | kein Tool-Update | Coverage-/VSTest-Kompatibilität und Advisorylage prüfen; keine Änderung ohne Befund. |
| `FluentAssertions` | alle drei Testprojekte `8.11.0` | kein Tool-Update | Wartungs-, Lizenz- und Advisorylage prüfen; keine Änderung ohne Befund. Lizenzänderungen neuer Versionen werden als Risiko dokumentiert und in `/license-check` final geprüft. |
| `Microsoft.NET.Test.Sdk` | alle drei Testprojekte `18.12.0` | `18.13.0` | Release Notes auf Testhost-/VSTest-/TRX-/Coverage-Verhalten prüfen; wegen `IsTestingPlatformApplication=false` nur nach grünen Testlanes übernehmen. |
| `Moq` | Desktop-/Integrationstests `4.21.0`, StatusServer.Tests `4.20.72` | StatusServer.Tests `4.21.0` | Versionsdrift explizit klassifizieren. Wenn kein Pinning-Grund in Historie oder Projektdatei gefunden wird, ist die Harmonisierung des StatusServer-Testprojekts auf `4.21.0` die empfohlene Linie und als niedriges/vertretbares Wartungsupdate zulässig; Changelog auf Behavior-/Verification-Änderungen prüfen. |
| `xunit.v3` | alle drei Testprojekte `4.0.3` | `4.0.4` | Release Notes auf Testdiscovery, VSTest/MTP-Interaktion und Analyzer-Änderungen prüfen. |
| `xunit.runner.visualstudio` | alle drei Testprojekte `4.0.1` | `4.0.2` | Gemeinsam mit `xunit.v3` und `Microsoft.NET.Test.Sdk` bewerten; keine isolierte Aktualisierung. |
| `msTools.Updater` | StatusServer und StatusServer.Tests `0.11.0-rc.8`, lokal | „Nicht in den Quellen gefunden“ | Gesonderter Eskalationspfad: Repository `https://github.com/martin-stromberg/msTools.Updater`, Commit `45843c68a3c1762c629df91a0aced7460ebb533b`, Tags/Releases, NuGet-Verfügbarkeit, Nachfolger, Wartungszustand, TFM- und Abhängigkeitskompatibilität prüfen. Ohne belastbare öffentliche Quelle beziehungsweise belastbaren Updatepfad nicht aktualisieren, sondern als gesonderte Eskalation beziehungsweise Folge-Issue dokumentieren. |

Zusätzlich werden die in der Bestandsaufnahme sichtbaren relevanten transitiven Bereiche mindestens stichproben- und risikobasiert bewertet: `Castle.Core`, `Microsoft.ApplicationInsights`, `Microsoft.Bcl.AsyncInterfaces`, `Microsoft.Testing.Platform*`, `Microsoft.TestPlatform.*`, `SQLite`, `Serilog`, `Serilog.Extensions.Logging`, `System.Management`, `System.CodeDom`, MSBuild-/Roslyn-Pakete aus `Microsoft.EntityFrameworkCore.Design` sowie alle Microsoft-/EF-/SignalR-Transitivpakete der `11.0.0`-Linie. Für sie gilt: Security-Befunde priorisieren, Updatepfad über das direkte Elternpaket suchen und kein unnötiges direktes Pinning einführen.

## Programmabläufe

### 1. Baseline und maschinelle Inventur erneuern

1. Den Arbeitsbranch auf den aktuellen `staging`-Stand aktualisieren und den Abgleichscommit festhalten.
2. `git status` prüfen; vorhandene fremde Änderungen dürfen nicht überschrieben werden.
3. `dotnet restore Softwareschmiede.slnx` ausführen.
4. Direkte Outdated-, Vulnerable- und Deprecated-Sichten für die Solution erneuern:
   - `dotnet list Softwareschmiede.slnx package --outdated`
   - `dotnet list Softwareschmiede.slnx package --vulnerable --include-transitive`
   - `dotnet list Softwareschmiede.slnx package --deprecated`
5. Die transitive Outdated-Sicht solutionweit erneut versuchen; bei erneutem `Sequence contains no matching element` projektweise transitive Scans ausführen.
6. Für das fehlerhafte `src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj` die transitive Lücke über `project.assets.json` der Projekte und der referenzierten Projekte triangulieren. Der Toolfehler wird nicht repariert, sondern als Scan-Einschränkung dokumentiert.
7. Alle Paketstände erneut mit den `.csproj`-Dateien abgleichen, weil der Inventarstand nur eine Momentaufnahme ist.

Beteiligte Artefakte: `Softwareschmiede.slnx`, alle eingebundenen `.csproj`-Dateien, `NuGet.config`, `external/msTools.Updater`, `project.assets.json`.

### 2. Externe Quellenbewertung aufbauen

1. Für jede der 25 direkten Paket-IDs die nuget.org-Versionsseite beziehungsweise NuGet-API auswerten: aktuelle stabile/prerelease Version, Veröffentlichungsdatum, Deprecation, Vulnerability-Markierung, Lizenz, Projekt-/Repository-Link und Paketbesitzer.
2. Vom NuGet-Projektlink aus das zugehörige Repository ermitteln und Release Notes, Changelogs, Tags, Migration Guides, Breaking-Change-Hinweise sowie Security Policy prüfen. Für Microsoft-/EF-/ASP.NET-Pakete sind zusätzlich die offiziellen .NET-/ASP.NET-Core-/EF-Core-Release Notes und Patchankündigungen heranzuziehen.
3. Für sicherheitsrelevante Pakete und alle von `dotnet list package --vulnerable` oder NuGet markierten Pakete CVE, GHSA, betroffene Versionsbereiche, fixed Version, Schweregrad und Datum in der GitHub Advisory Database sowie — bei vorhandener CVE — im NVD abgleichen.
4. Wartungszustand je Paket beurteilen: letzte Release-Aktivität, Commit-/Release-Frequenz, Archivierungsstatus, Hinweise auf Nachfolgepakete, ungepflegte Majorlinien oder Support-Enden.
5. Bei Major- oder größeren Minor-Updates die exakte Versionsdifferenz im Changelog/Migration Guide lesen, nicht nur die neueste Release-Notiz.
6. Jede Quelle mit URL und Abrufdatum in der späteren Entscheidungstabelle festhalten; nicht verfügbare Quellen werden als explizite Informationslücke markiert.
7. Lizenzveränderungen neuer Zielversionen erfassen. Bereits absehbare Copyleft-/kommerzielle Lizenzrisiken werden im PR als Risiko genannt; die abschließende Lizenzprüfung bleibt `/license-check` vorbehalten.

Beteiligte externe Quellen: nuget.org/NuGet-API, Projekt-Repositories, offizielle Release Notes und Migration Guides, GitHub Advisory Database, CVE/NVD.

### 3. Versionsdrift und transitive Befunde einordnen

1. Für `Moq` per `git log`/`git blame` auf den drei Testprojektdateien prüfen, ob die StatusServer-Version `4.20.72` bewusst gepinnt wurde. Ein Pinning-Grund wird dokumentiert; ohne solchen Grund wird die Abweichung als versehentliche Drift behandelt.
2. Die Microsoft-/EF-/ASP.NET-Patchstände je Paket und Projekt vergleichen. Die vorhandene `11.0.1`-Version von `Microsoft.AspNetCore.Identity.EntityFrameworkCore` wird nur als Hinweis, nicht als Beweis für eine bewusste Zielplattform gewertet.
3. Die vorhandenen transitiven Abweichungen `System.Management`, `Microsoft.Extensions.Http`, `Microsoft.Bcl.AsyncInterfaces`, `SQLite` und Testplattform-Pakete den auslösenden direkten Paketen zuordnen.
4. Für jeden relevanten transitiven Kandidaten festlegen: durch direktes Elternupdate abgedeckt, bewusst unverändert, extern nicht relevant oder sicherheitsbedingt gesondert zu behandeln.
5. Besonders prüfen, ob `msTools.Updater` über seine `net10.0`-Abhängigkeiten ältere `Microsoft.Extensions.*`-/`System.Management`-Auflösungen in `net11.0`-Projekten verursacht oder lediglich eine von NuGet korrekt aufgelöste Kompatibilitätsmatrix zeigt.

Beteiligte Artefakte: die sechs pakettragenden `.csproj`-Dateien, `project.assets.json`, Git-Historie, externe Paket-/Advisoryquellen.

### 4. Entscheidungsmatrix und Risikoentscheidung erstellen

1. Für jede direkte Paket-Referenz je Projekt genau eine Entscheidung festlegen: `aktualisieren`, `nicht aktualisieren`, `zurückstellen`, `ersetzen` oder `gesondert eskalieren`.
2. Für relevante transitive Pakete dieselbe Entscheidungslogik anwenden; sie müssen nicht zwingend als eigene `.csproj`-Änderung enden.
3. Risiko einheitlich einordnen:
   - **Niedrig:** Patch oder kleinere Minor-Updates ohne bekannte Breaking Changes, begrenzte Auswirkung und erfolgreiche Validierung.
   - **Mittel:** größere Minor-Updates, moderate API-/Verhaltensänderungen oder mehrere betroffene Projekte; nur im Wochen-PR, wenn die Quellenlage eindeutig unbedenklich ist, keine nennenswerten Breaking Changes vorliegen und alle verbindlichen Gates erfolgreich sind. Andernfalls wird zurückgestellt und dokumentiert.
   - **Hoch:** Major-Updates, unklare Migrationspfade, sicherheitsrelevante transitive Abhängigkeiten ohne sauberen direkten Updatepfad, relevante EF-Core-/Identity-/Datenbankrisiken, UI-/Prozessintegrationsrisiken, Prerelease-/Wartungsunsicherheit oder relevante Breaking Changes.
4. Ein kritisches oder hohes Security-Update wird priorisiert. Kann es nicht sicher umgesetzt werden, wird es nicht still ausgelassen: Begründung, betroffener Versionsbereich, fehlender Updatepfad, Risiko und Folge-Issue werden dokumentiert.
5. `Serilog.Sinks.File 7.0.0 → 8.0.0` ist wegen Major-Charakters standardmäßig zurückzustellen und über Folge-Issue/Dokumentation nachzuverfolgen. Eine Aufnahme in den Wochen-PR ist nur zulässig, wenn ein eindeutiger Migration Guide und eine eindeutig unbedenkliche Quellenlage vorliegen und alle verbindlichen Gates erfolgreich sind; relevante Änderungen an Rollierung, Retention, Dateibesitz, Buffering, Formatierung oder Limits verhindern die Aufnahme.
6. `msTools.Updater` wird erst nach dem gesonderten Quellenpfad entschieden. Ohne belastbare öffentliche Quelle beziehungsweise belastbaren Updatepfad ist die Entscheidung `gesondert eskalieren` beziehungsweise `zurückstellen`; ein Versionswechsel ist dann nicht zulässig, stattdessen ist ein separates Eskalations-/Folge-Issue zu dokumentieren.
7. Die finale Entscheidungstabelle enthält mindestens: Paket, Projekt(e), aktuelle Version, aufgelöste Version, neueste relevante Version, Update-Typ, Security-/Deprecation-Status, externe Quellen, Wartungszustand, Risiko, Entscheidung, Begründung, Folge-Issue.

Beteiligte Artefakte: Entscheidungstabelle im PR-Body, externe Quellennotizen, ggf. Folge-Issues.

### 5. Freigegebene Updates umsetzen

1. Nur Pakete mit Entscheidung `aktualisieren` und Risiko `niedrig` oder `vertretbar mittel` ändern.
2. Die Microsoft-/EF-/ASP.NET-Patchfamilie bei Freigabe koordiniert in allen betroffenen direkten Referenzen auf denselben Patchstand bringen; keine halbierte `11.0.0`/`11.0.1`-Mischung erzeugen.
3. Testinfrastruktur nur konsistent über die drei Testprojekte aktualisieren, wenn die externe Bewertung keine VSTest-/MTP-/Coverage-Brüche zeigt.
4. `Moq` nur nach der Driftklassifizierung harmonisieren. Bei bewusstem Pinning bleibt `4.20.72` unverändert und wird begründet; findet sich kein Pinning-Grund, ist die Harmonisierung des StatusServer-Testprojekts auf die bereits anderweitig verwendete Version `4.21.0` als niedriges/vertretbares Wartungsupdate zulässig.
5. Serilog-Nichtmajor-Updates nur nach Changelog-Prüfung aufnehmen. `Serilog.Sinks.File 8.0.0` bleibt standardmäßig zurückgestellt und wird nur dann überhaupt freigabefähig, wenn der gesonderte Major-Pfad einen eindeutigen Migration Guide, eine eindeutig unbedenkliche Quellenlage und erfolgreiche verbindliche Gates belegt.
6. `msTools.Updater` bleibt unverändert, wenn keine belastbare öffentliche Quelle beziehungsweise kein belastbarer öffentlicher Updatepfad und kein klarer Migrationspfad existieren; dieser Befund wird als gesonderte Eskalation beziehungsweise Folge-Issue dokumentiert.
7. Keine `.csproj`-Änderung an Projekten ohne direkte Paketreferenzen vornehmen, solange keine Paketänderung sie unmittelbar erfordert.
8. Nach jeder Änderung `dotnet restore Softwareschmiede.slnx` ausführen und Compilerfehler paketbezogen zuordnen. Erfordert ein Update Codeanpassungen, werden diese minimal gehalten; sobald sie über unmittelbare API-Anpassung hinausgehen, wird das Update neu bewertet und ggf. zurückgestellt.

Beteiligte Artefakte: `src/Softwareschmiede/Softwareschmiede.csproj`, `src/Softwareschmiede.App/Softwareschmiede.App.csproj`, `src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj`, `src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj`, `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`, `server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj`.

### 6. Updatebedingte Regressionen von Baseline-Fehlern abgrenzen

1. Vor der Bewertung der Testergebnisse die fünf bekannten Baseline-Fehlschläge als feste Vergleichsliste verwenden:
   - `Softwareschmiede.Tests.Application.Services.ScmAcpPromptSessionAdapterTests.WritePromptAsync_HeldPromptResponse_ReturnsBeforeTurnEndAndKeepsBusy`
   - `Softwareschmiede.Tests.Application.Services.ScmProcessingModeServiceTests.ChangeMode_SmartToClassic_PersistsResumeWatermarkAndStartsControlledCompletion`
   - `Softwareschmiede.Tests.Infrastructure.Acp.AcpSessionTests.InteractionRequested_ThrowingSubscriber_IsIsolated`
   - `Softwareschmiede.Tests.E2E.ScmEventsE2ETests.ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline`
   - `Softwareschmiede.Tests.E2E.End2EndTest.General_RepositoryAndWorkItems_E2E`
2. Ein erneutes Auftreten exakt dieser Fehler wird als nicht automatisch updatebedingt behandelt, aber im PR sichtbar dokumentiert.
3. Jeder neue Fehlschlag, jede geänderte Fehleranzahl und jeder Fehlschlag in Update-, EF-, Hosting-, Logging-, SignalR-, StatusServer- oder Testinfrastruktur-Nähe ist zunächst eine updatebedingte Regression.
4. Bei FlaUI-/OS-interface-Fehlschlägen zuerst das Test-App-Log der konkreten gestarteten Instanz prüfen und unterscheiden: Startabsturz, Paketladefehler, Timing-/Desktopproblem oder echte Verhaltensänderung.
5. Bei Testinfrastruktur-Updates zusätzlich prüfen, ob Discovery, Testanzahl, Skips, TRX-Erzeugung und Coverage-Ausgabe unverändert plausibel sind; ein „grüner“ Lauf mit deutlich reduzierter Testanzahl ist kein erfolgreicher Nachweis.
6. Eine Regression wird entweder durch Rücknahme des auslösenden Updates oder durch minimal notwendige paketbedingte Anpassung behandelt. Keine Baseline-Fehler in diesem Lauf reparieren.

Beteiligte Komponenten: `Softwareschmiede.Tests`, `Softwareschmiede.IntegrationTests`, `Softwareschmiede.StatusServer.Tests`, Test-App-Logs unter `src/Softwareschmiede.App/bin/<Config>/<TargetFramework>/logs/`.

### 7. Verbindliche Validierung durchführen

1. Vor jedem Testlauf einen vollständigen Build ausführen; nicht mit `--no-build` arbeiten.
2. Format gate: `dotnet format Softwareschmiede.slnx --verify-no-changes`.
3. Build gate: `dotnet build Softwareschmiede.slnx -c Debug`.
4. Reguläre Tests synchron im Vordergrund ausführen, nicht im Hintergrund:
   - `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`
   - `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category!=OsInterface"`
   - `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj`
5. Bei Microsoft-/EF-/ASP.NET-Updates zusätzlich gezielt EF-, Datenbank-, HTTP-, SignalR- und StatusServer-nahe Tests ausführen; bei Serilog-/Hosting-Updates zusätzlich Start-, Logging- und Desktop-Update-nahe Tests.
6. Die bestehenden update-spezifischen Nachweise ausführen, wenn Produktivpakete aktualisiert wurden:
   - Desktop: `General_UpdateFixtureSmoke_E2E` und `General_UpdateStartvarianten_E2E` in der OS-interface-Lane.
   - StatusServer: die drei `StatusServerUpdateFlowTests` sowie relevante `StatusServerUpdateServiceTests`, `AdminUpdateSettingsTests`, `StatusServerUpdateSourceFactoryTests` und `AutoUpdateApplicationExtensionsTests`.
7. Die OS-interface-Lanes bei betroffenen UI-/Prozessintegrationspaketen separat mit `--filter "Category=OsInterface"` ausführen. Sie sind lokal wichtige Diagnose, auch wenn sie in der PR-CI nicht blockierend sind.
8. Bei MSB3026/MSB3027 wegen einer laufenden `Softwareschmiede.App.exe` niemals den Prozess beenden; den Anwender um Schließung bitten oder einen dokumentierten Teil-Build verwenden.
9. Nach erfolgreichen lokalen Nachweisen den PR gegen `staging` stellen und `gh pr checks <nr> --watch --fail-fast` beziehungsweise fail-fastes Polling verwenden. Bei einem roten Check sofort in die Diagnose gehen.
10. Der PR darf erst als mergefähig gemeldet werden, wenn Format, Security Scan, Static Analysis/Build, reguläre Tests, Coverage und `ci gate` erfolgreich sind beziehungsweise Abweichungen explizit vom Anwender akzeptiert wurden.

Beteiligte Artefakte: `.github/workflows/pr-staging-ci.yml`, `.github/actions/security-scan/action.yml`, Testprojekte, TRX-/Log-Ausgaben, PR-Checks.

### 8. PR-Dokumentation und Folgeverfolgung erstellen

1. Den PR-Body mit der vollständigen Entscheidungstabelle aller relevanten geprüften Pakete erstellen, nicht nur der geänderten Pakete.
2. Für nicht aktualisierte Pakete kurz begründen: kein Update verfügbar, kein Bedarf, bereits aktuell, bewusste Abweichung oder externe Informationslücke.
3. Für zurückgestellte oder eskalierte Maßnahmen Grund, Risiko, Quellenlage, betroffene Produktivpfade und Folge-Issue angeben.
4. Breaking Changes und Migrationsschritte je umgesetztem Update dokumentieren; wenn keine vorliegen, die geprüfte Quelle nennen.
5. Lokale Validierung exakt auflisten: ausgeführte Befehle, Ergebnis, bekannte Baseline-Fehlschläge und updatebedingte Abgrenzung.
6. CI-Ergebnis und Security-Scan-Ergebnis eintragen.
7. Für mindestens diese möglichen Folgepakete prüfen, ob ein separates Issue nötig ist:
   - `msTools.Updater`: öffentliche Bezugsquelle/Nachfolger/Wartung/TFM-Kompatibilität oder langfristiger Ersatz.
   - `Serilog.Sinks.File 8.0.0`: Major-Migration nach separatem Changelog-/Verhaltenstest.
   - transitive Scan-Lücke `Sequence contains no matching element` bei `Softwareschmiede.IntegrationTests`.
   - Central Package Management und/oder Lockfiles als optionale, nicht umgesetzte Folgeempfehlung.
   - Dependabot/Renovate als optionale, von diesem PR getrennte Folgebewertung der Update-Automatisierung.
   - kritische/hohe Security-Updates ohne direkt sicheren Pfad, falls solche gefunden werden.
8. Falls kein einziges Paket aktualisiert werden kann, keinen leeren PR erzwingen. Die vollständige Befunddokumentation wird als strukturierter Kommentar an Issue #565 beziehungsweise im SCM-Abschluss abgelegt. Da aktuell konkrete Update-Kandidaten existieren, bleibt der änderungsbehaftete PR gegen `staging` der erwartete Happy Path.

Beteiligte Artefakte: Pull Request gegen `staging`, Folge-Issues, ggf. strukturierter Kommentar an Issue #565 beziehungsweise SCM-Abschlusskommentar bei leerem Update-Ergebnis.

## Neue Klassen

Keine.

Diese Wartungsaufgabe plant keine neuen Fachklassen, Datenmodellklassen, Interfaces, Enums oder UI-Komponenten. Paketbedingte Kompilier- oder Verhaltensanpassungen sind nur als minimale Folge eines freigegebenen Updates zulässig und wären keine geplante neue Klassenstruktur.

## Änderungen an bestehenden Klassen

Keine geplanten Änderungen an Produktivklassen.

Voraussichtlich veränderte Artefakte sind ausschließlich `.csproj`-Paketversionen und der Pull-Request-/Issue-Nachweis. Sollte ein freigegebenes Update eine Anpassung in Produktivcode erzwingen, gilt:

- Die Anpassung muss unmittelbar durch Breaking API-/Verhaltensänderungen des Updates erforderlich sein.
- Sie muss minimal und ohne unabhängige Verbesserung erfolgen.
- Sie wird in der Entscheidungstabelle dem auslösenden Paket zugeordnet.
- Sobald die Anpassung einen strukturellen Umbau bedeutet, wird das betreffende Update zurückgestellt statt den Umbau in diesem Lauf durchzuziehen.

Potenziell berührte, aber nicht geplant zu ändernde Produktivbereiche sind `SoftwareschmiedeDbContext`, `StatusServerDbContext`, StatusServer-Updateadapter unter `server/Softwareschmiede.StatusServer/Update/`, `Program.cs` des StatusServers sowie Hosting-/Logging-Initialisierung in `src/Softwareschmiede.App/App.xaml.cs` und `AppLoggingConfiguration.cs`.

## Datenbankmigrationen

Keine.

Es werden keine neuen EF-Core-Migrationen geplant. Ein Paketupdate darf keine Migration erzeugen, solange das Modell unverändert bleibt. Würde ein EF-/Identity-Update eine neue Migration oder Schemaanpassung erzwingen, ist das ein Hochrisikosignal; das Update wird neu bewertet und voraussichtlich zurückgestellt oder eskaliert.

## Validierungsregeln

Es entstehen keine neuen Benutzereingaben und keine neue externe Fachschnittstelle. Für den Wartungsprozess selbst gelten jedoch folgende verbindliche Prüfregeln:

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| Paket-Entscheidung | Jede direkte Paketreferenz je Projekt hat genau eine dokumentierte Entscheidung. | Unvollständige Entscheidungstabelle; PR ist nicht abnahmefähig. |
| Externe Quelle | Jede Update- oder Nicht-Update-Entscheidung mit relevanter Versionsdifferenz nennt mindestens nuget.org und Projekt-/Release-Quelle; Security-Befunde zusätzlich GHSA/CVE/NVD. | Quellenloser oder nicht datierter Befund; Entscheidung wird nicht akzeptiert. |
| Security-Befund | CVE/GHSA, Schweregrad, betroffener Versionsbereich und fixed Version werden erfasst. | Kritischer/hoher Befund darf nicht mit „kein Toolfund“ abgewiesen werden; ohne Umsetzung ist Folge-Issue Pflicht. |
| Versionsdrift | `Moq` und Microsoft-Patchungleichheiten werden als bewusst/versehentlich klassifiziert, bevor harmonisiert wird. | Unbegründete Harmonisierung oder unbegründetes Beibehalten. |
| Risikostufe | Nur `niedrig` oder nachweisbar `vertretbar mittel` wird im Wochen-PR umgesetzt. | Hochriskante Updates müssen zurückgestellt/eskaliert werden. |
| `msTools.Updater` | Keine Versionsänderung ohne belastbare öffentliche Versions-, Release- und Wartungsquelle. | Informationslücke führt zu Eskalation/Zurückstellung, nicht zu blindem Update. |
| Testbaseline | Neue Fehlschläge werden paketbezogen analysiert; exakt die fünf bekannten Fehlschläge gelten nicht automatisch als Regression. | Jede zusätzliche oder veränderte Fehlkonstellation blockiert die positive Updatebewertung, bis sie zugeordnet ist. |
| Produktivänderung | Codeänderungen nur bei unmittelbarer Paketnotwendigkeit. | Unabhängige Refactorings oder Verhaltensänderungen sind aus dem PR zu entfernen. |

## Konfigurationsänderungen

Keine.

`NuGet.config` und die lokale Quelle `external/msTools.Updater` werden bewertet, aber nicht geändert. Es werden keine neuen Laufzeit-, Anwendungs- oder Benutzerkonfigurationen eingeführt.

## Seiteneffekte und Risiken

- **Entity Framework Core / SQLite / Identity:** Beide Produktivsysteme führen beim Start Migrationen aus. Der Desktop-Kontext nutzt 54 Migrationen, Unix-ms-`DateTimeOffset`-Konverter, Legacy-Schema-Pinning, gefilterte Indizes, Concurrency-Tokens und durable SCM-/Orchestrierungswarteschlangen; der StatusServer nutzt 11 Migrationen, Identity, ServerSettings und SCM-/GitHub-Arbeitsbestände. Selbst Patchupdates können SQL-Übersetzung, Migrationsscripting oder Runtime-Verhalten beeinflussen.
- **Microsoft-/ASP.NET-Patchdrift:** `Microsoft.AspNetCore.Identity.EntityFrameworkCore` steht bereits auf `11.0.1`, andere direkte Microsoft-/EF-Pakete überwiegend auf `11.0.0`. Eine weitere teilweise Aktualisierung kann die Drift erhöhen; eine erzwungene Harmonisierung ohne Quellenprüfung kann jedoch unentdeckte Breaking Changes importieren.
- **Self-Update des StatusServers:** `msTools.Updater 0.11.0-rc.8` ist lokaler Prerelease, targetiert nur `net10.0`, wird in `net11.0` verwendet und bestimmt Optionsfelder, Zustände, Ergebnis-Codes, Quellen, Hintergrunddienste, Locking und Installation. Eine nicht prüfbare Aktualisierung wäre betrieblich hochriskant.
- **Manifest-/Release-Verträge:** Die Packaging-CI erzeugt `release.zip`, `update.json`, `statusserver-update.json` und RID-ZIPs. Der Desktop-Updater erwartet `release.zip`/`Softwareschmiede.exe`/SHA-256, der StatusServer erwartet `statusserver-update.json` mit RID-Assets. Paketupdates dürfen diese Verträge nicht versehentlich verändern; die lokale Testquelle nutzt zudem ein anderes Manifestschema als die produktive GitHub-Quelle.
- **Serilog:** `Serilog.Sinks.File 8.0.0` ist ein Major-Update. Rollierung, Retention, Dateigrößenlimit, Dateinamen, File-Locking und `rollOnFileSizeLimit` sind produktiv relevante Verhaltensbereiche.
- **Hosting/DI/Logging:** `Microsoft.Extensions.*`-Updates berühren Generic Host, Service Lifetimes, Options, HttpClientFactory, MemoryCache, Logging und den WPF-Start. Ein Startabsturz kann sich in FlaUI-Tests als „Element nicht gefunden“ tarnen; App-Logs sind daher Pflichtdiagnose.
- **SignalR:** `Microsoft.AspNetCore.SignalR.Client` kann Reconnect, Serialisierung und TestServer-Interop verändern; Remote-Status- und StatusServer-Tests sind betroffen.
- **Testinfrastruktur:** `Microsoft.NET.Test.Sdk`, `xunit.v3`, `xunit.runner.visualstudio`, `coverlet.collector`, `Moq`, `FluentAssertions` und `Microsoft.Extensions.TimeProvider.Testing` können Discovery, VSTest-Modus, Skips, Assertions, Zeitverhalten, TRX und Coverage verändern, ohne Produktivcode zu betreffen.
- **Transitive Scan-Lücke:** Der solutionweite transitive Outdated-Scan bricht mit `Sequence contains no matching element` ab; die IntegrationTests scheitern auch projektweise. Dadurch bleibt eine Messlücke, die nur teilweise trianguliert werden kann.
- **Transitive Major-/Laufzeitdrifts:** `Microsoft.ApplicationInsights 2.23.0 → 3.2.0`, `Castle.Core 5.1.1 → 5.2.1`, `SQLite 3.53.4 → 3.55.0`, `System.Management` und ältere `Microsoft.Extensions.*`-Auflösungen aus `msTools.Updater` können sicherheits- oder kompatibilitätsrelevant sein. Direktes Pinning wäre jedoch selbst ein Risiko.
- **Testbaseline:** Drei reguläre ACP-/Orchestrationsfehler und zwei OS-interface-E2E-Fehler existieren bereits. Sie erzeugen Rauschen bei der Regressionbewertung und können den PR-Status beeinflussen, obwohl sie nicht paketbedingt sind.
- **Lokale Prerelease-Quelle:** `nuget.org` ist nicht explizit in `NuGet.config`, sondern kommt aus der Umgebung. Dadurch können lokale und CI-Quellenlage differieren; die verwendeten Quellen müssen im Nachweis sichtbar bleiben.
- **Lizenzrisiken:** Für neue Zielversionen können Lizenzbedingungen wechseln. Bereits absehbare Copyleft- oder kommerzielle Lizenzpflichten werden im PR als Risiko vermerkt; final entscheidet `/license-check`.
- **Self-Hosting-Risiko:** Build-Locks durch laufende `Softwareschmiede.App.exe` dürfen nicht durch Prozessbeendigung gelöst werden, weil die laufende Agentensession selbst in einer solchen Instanz gehostet sein kann.

### Querschnittsliste

Keine — es existiert kein `inventory/querschnitt.md`.

## Umsetzungsreihenfolge

1. **Arbeitsstand gegen `staging` erneuern**
   - Voraussetzungen: vorhandener Task-Branch, Zugriff auf `origin/staging`, sauberer oder explizit abgesicherter Working Tree.
   - Beschreibung: Branch aktualisieren, Merge-Base/HEAD festhalten, keine Paketdateien verändern.

2. **Restore und maschinelle Paketscans erneuern**
   - Voraussetzungen: .NET SDK passend zur Solution, Zugriff auf nuget.org und lokale Quelle `external/msTools.Updater`.
   - Beschreibung: `dotnet restore`, direkte Outdated-/Vulnerable-/Deprecated-Scans, solutionweiten Transitivscan versuchen, projektweise Transitivscans ausführen und Ergebnisse sichern.

3. **Transitive Restlücke der IntegrationTests triangulieren**
   - Voraussetzungen: Ergebnisse aus Schritt 2, vorhandene `project.assets.json` nach Restore.
   - Beschreibung: transitive Paketauflösung der IntegrationTests über Assets und referenzierte Projekte rekonstruieren; Toolfehler und verbleibende Unsicherheit dokumentieren.

4. **Externe Quellenmatrix für alle 25 direkten Paket-IDs erstellen**
   - Voraussetzungen: Internetzugriff auf nuget.org, GitHub/Repositories, Advisory-Datenbanken und NVD.
   - Beschreibung: Versionsstände, Release Notes, Migration Guides, Deprecation, Lizenz, Wartungszustand und Advisorylage je Paket erfassen; Abrufdatum und URLs festhalten.

5. **Security-Befunde priorisieren**
   - Voraussetzungen: Schritte 2-4.
   - Beschreibung: CVE/GHSA/NVD-Informationen mit betroffenen Versionsbereichen abgleichen; bei kritischem/hohem Befund zuerst direkten Updatepfad suchen, bei blockiertem Pfad Folge-Issue und Eskalation vorbereiten.

6. **Versionsdrift klassifizieren**
   - Voraussetzungen: Git-Historie und aktuelle `.csproj`-Dateien.
   - Beschreibung: `Moq 4.20.72/4.21.0` und Microsoft-/EF-/ASP.NET-Patchungleichheiten als bewusst oder versehentlich einordnen; Zielversionen erst danach festlegen.

7. **Gesonderte Quellenprüfung `msTools.Updater` durchführen**
   - Voraussetzungen: Zugriff auf das im Nuspec genannte GitHub-Repository und öffentliche Paketinformationen; falls nicht erreichbar, ist das selbst ein Befund.
   - Beschreibung: Repositoryzustand, Tags/Releases, Commit-Abgleich, NuGet-Verfügbarkeit, Nachfolger, TFM/Abhängigkeiten, Wartungszustand und Migrationspfad bewerten. Ergebnis ist eine eigenständige Entscheidung `aktualisieren`, `nicht aktualisieren`, `zurückstellen`, `ersetzen` oder `gesondert eskalieren`.

8. **Gesonderte Major-Bewertung `Serilog.Sinks.File 8.0.0` durchführen**
   - Voraussetzungen: externe Quellenmatrix aus Schritt 4.
   - Beschreibung: komplette Major-Changelogs und Migration Notes prüfen; produktive Konfiguration (`rollingInterval`, Dateilimit, `rollOnFileSizeLimit`, Retention) gegen Änderungen abgleichen. Standardentscheidung ist `zurückstellen` plus Folge-Issue/Dokumentation. Nur wenn ein eindeutiger Migration Guide und eine eindeutig unbedenkliche Quellenlage vorliegen und keine relevanten Änderungen an Rollierung, Retention, Dateibesitz, Buffering, Formatierung oder Limits erkennbar sind, darf das Update überhaupt als Kandidat für den Wochen-PR gelten.

9. **Vollständige Entscheidungsmatrix erstellen**
   - Voraussetzungen: Schritte 2-8.
   - Beschreibung: Für jede direkte Referenz und relevante transitive Abhängigkeit Entscheidung, Risiko, Quellen und Begründung festlegen. Kandidaten für den Wochen-PR von zurückgestellten/eskalierten Maßnahmen trennen.

10. **Freigegebene Paketupdates in den `.csproj`-Dateien umsetzen**
    - Voraussetzungen: abgeschlossene Entscheidungsmatrix; keine unbestätigten Hochrisikoupdates im Umsetzungsteil.
    - Beschreibung: Nur freigegebene niedrig-/vertretbar-mittelriskante Versionsstände eintragen; `msTools.Updater` und `Serilog.Sinks.File` nur bei explizit begründeter Freigabe aus ihren Sonderpfaden ändern. Keine CPM-/Lockfile-/Automatisierungsänderung.

11. **Restore und vollständigen Build ausführen**
    - Voraussetzungen: Schritt 10 oder die Entscheidung, dass keine Updates umgesetzt werden.
    - Beschreibung: `dotnet restore Softwareschmiede.slnx`, danach `dotnet build Softwareschmiede.slnx -c Debug`; Compiler-/Resolverfehler paketbezogen analysieren. Bei App-Dateilocks keinen `Softwareschmiede.App.exe`-Prozess beenden.

12. **Gezielte paketabhängige Tests ausführen**
    - Voraussetzungen: erfolgreicher vollständiger Build; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` in dieser Sandbox; synchrone Vordergrundausführung.
    - Beschreibung: Je nach aktualisierter Gruppe EF-/Persistenztests, StatusServer-Update-Tests, HTTP-/SignalR-Tests, Logging-/Hosting-/Desktop-Starttests und zeitabhängige Tests ausführen.

13. **Reguläre blockierende Testlanes ausführen**
    - Voraussetzungen: erfolgreicher vollständiger Build; keine Hintergrundausführung von `dotnet test`.
    - Beschreibung: Desktop- und Integrationstests mit `Category!=OsInterface` sowie StatusServer-Tests vollständig ausführen; Testanzahl, Skips und TRX-Plausibilität prüfen.

14. **Update-relevante vorhandene E2E-/OS-interface-Nachweise ausführen**
    - Voraussetzungen: erfolgreiche reguläre Lanes oder dokumentierte, exakt baselineidentische Fehlbilder; interaktive/geeignete Windows-Umgebung.
    - Beschreibung: Bei Produktivupdates die Desktop-Update-E2E-Bündel und StatusServer-Update-Flows ausführen; bei breiten UI-/Prozessrisiken die OS-interface-Lanes separat ausführen. Fehler zuerst über App-Logs diagnostizieren.

15. **Regressionen gegen die fünf Baseline-Fehlschläge abgrenzen**
    - Voraussetzungen: Testresultate aus Schritten 12-14 und die Inventarbaseline.
    - Beschreibung: Exakte bekannte Fehler dokumentieren, neue/veränderte Fehler als Update-Regression behandeln und entweder beheben oder das auslösende Update zurücknehmen.

16. **Format- und Security-Nachweis lokal erneuern**
    - Voraussetzungen: finale Paket-/Codeänderungen.
    - Beschreibung: `dotnet format Softwareschmiede.slnx --verify-no-changes` und den vulnerable-transitive-Scan ausführen. Neue kritische/hohe Befunde dürfen nicht unbehandelt bleiben.

17. **Folge-Issues für zurückgestellte oder eskalierte Maßnahmen erzeugen**
    - Voraussetzungen: Entscheidungsmatrix und Sonderpfade `msTools.Updater`/`Serilog.Sinks.File`.
    - Beschreibung: Je nach Ergebnis Issues für Major-Migration, Updater-Quelle/Nachfolge, Scan-Lücke, Security-Blocker, optional CPM/Lockfiles und optional Dependabot-/Renovate-Folgebewertung anlegen.

18. **Pull Request gegen `staging` mit vollständiger Befunddokumentation erstellen**
    - Voraussetzungen: lokale Validierung abgeschlossen; Folge-Issues vorhanden oder begründet nicht nötig.
    - Beschreibung: PR-Body mit Entscheidungstabelle, Quellen, Breaking-Change-/Migrationshinweisen, lokalen Testergebnissen, Baseline-Abgrenzung und Folge-Issue-Links erstellen. Bei leerem Update-Ergebnis keinen künstlichen PR erzwingen; den vollständigen Befund stattdessen als strukturierten Kommentar an Issue #565 beziehungsweise im SCM-Abschluss ablegen. Wegen der vorhandenen konkreten Update-Kandidaten bleibt der PR der erwartete Happy Path.

19. **PR-Checks fail-fast überwachen und Restbefunde behandeln**
    - Voraussetzungen: Pull Request ist erstellt.
    - Beschreibung: `gh pr checks <nr> --watch --fail-fast` oder fail-fastes Polling verwenden; bei erstem Fehler sofort Job-Logs diagnostizieren. Erst nach erfolgreichem `ci gate` als mergefähig melden.

## Tests

### Neue Tests

Keine neuen Testmethoden geplant.

Begründung: Die Anforderung ändert kein fachliches Anwendungsverhalten und führt keinen neuen Benutzerfluss ein. Die vorhandene Update-, EF-, Hosting-, HTTP- und Testinfrastruktur-Abdeckung ist bereits umfangreich. Falls ein freigegebenes Paketupdate eine paketbedingte Codeanpassung erfordert, wird geprüft, ob bestehende Tests das Verhalten bereits absichern; nur wenn eine bisher ungetestete Verhaltenslücke sichtbar wird, ist ein minimaler gezielter Regressionstest als paketbedingte Folge zulässig. Ein solcher Test ist nicht Teil des festen Plans, weil er nur bei einem konkreten Breaking Change entsteht.

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| Alle Testprojekte mit `xunit.v3`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`, `coverlet.collector` | Keine geplante Codeanpassung, aber Updates können Discovery, Ausführung, TRX, Coverage oder `IsTestingPlatformApplication=false`-Verhalten verändern. Testanzahl und Skips müssen nach Update plausibilisiert werden. |
| `Softwareschmiede.Tests` mit `Moq` und `FluentAssertions` | Bei Testpaketupdates können Verifikations-, Strict- oder Assertion-Details abweichen; nur paketbedingte minimale Testanpassung zulässig. |
| `Softwareschmiede.Tests` mit `Microsoft.Extensions.TimeProvider.Testing` | Timer-/Fake-Time-Verhalten kann sich ändern; zeitabhängige Orchestrierungs- und Scheduling-Tests besonders prüfen. |
| EF-/SQLite-Tests in `Softwareschmiede.Tests` und `Softwareschmiede.IntegrationTests` | Providerupdates können InMemory-/SQLite-Verhalten, Migrationen, SQL-Übersetzung oder Konverter berühren. |
| HTTP-/SignalR-/Admin-Tests in `Softwareschmiede.IntegrationTests` und `Softwareschmiede.StatusServer.Tests` | `Microsoft.AspNetCore.Mvc.Testing` und `SignalR.Client` können TestServer- und Hub-Interop beeinflussen. |
| `StatusServerUpdateServiceTests`, `StatusServerUpdateFlowTests`, `AdminUpdateSettingsTests`, `StatusServerUpdateSourceFactoryTests`, `AutoUpdateApplicationExtensionsTests` | Besonders sensitiv für `msTools.Updater` und Microsoft-Extensions-/Hosting-Verhalten; neue Fehlschläge sind hochgradig update-relevant. |
| Desktop-Update-Tests unter `src/Softwareschmiede.Tests/Application/Services/Updates/` sowie `MainWindowViewModelTests_Update*` | Produktive Hosting-, Logging-, EF- oder Testpaketänderungen können den eigenen Desktop-Updater und die Einstellungspersistenz beeinflussen. |

### E2E-Tests (primärer Funktionsnachweis)

Es werden keine neuen E2E-Tests geplant, weil die Aufgabe keinen neuen oder geänderten Benutzerfluss einführt und keine UI-Interaktion verändert. Der Wartungslauf besteht aus Paketbewertung, Versionsänderungen und Validierung; ein bloßer Verweis auf Unit-Tests reicht für updatebetroffene bestehende Benutzerflüsse jedoch nicht. Deshalb werden bei Produktivupdates die bereits vorhandenen E2E-Nachweise als Regressionsschutz ausgeführt:

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|-------------------|
| Pflicht bei Desktop-/Hosting-/Logging-/EF-Updates | Desktop-Update-Fixture-Pipeline mit Manifest, ZIP, SHA-256, Stable-/RC-Auswahl und kontrolliertem Launcher | `General_UpdateFixtureSmoke_E2E` in `src/Softwareschmiede.Tests/E2E/MainTest.cs` | Der bestehende Desktop-Update-Happy-Path bleibt nach Paketupdates funktionsfähig. | Deckt reale Prozess-/Datei-/HTTP-Fixture-Grenzen ab, die Unit-Tests nicht vollständig erreichen. |
| Pflicht bei Desktop-/Hosting-/EF-Updates | Update-Startvarianten, Persistenz, Kanalwahl, Safety-Abbruch und blockierte Commands | `General_UpdateStartvarianten_E2E` in `src/Softwareschmiede.Tests/E2E/MainTest.cs` | Die sichtbaren und startmodusgesteuerten Desktop-Update-Abläufe bleiben unverändert. | Benutzerfluss über echte App-Instanz und echte Persistenz; paketbedingte Start-/Shutdown-/Timingregressionen werden sichtbar. |
| Pflicht bei StatusServer-/Microsoft-Extensions-Updates oder jeder `msTools.Updater`-Entscheidung mit Änderung | Lokale StatusServer-Update-Flows über die echte `msTools.Updater`-Pipeline | `server/Softwareschmiede.StatusServer.Tests/E2E/StatusServerUpdateFlowTests.cs` | Download, Hashprüfung, Paketannahme und Installationszustand bleiben kompatibel. | Nutzt die echte Update-Bibliothek und echte Orchestrierung statt nur gemockter Adapter. |
| Bedingt bei ASP.NET-/SignalR-Updates | HTTP-/Admin-/SignalR-Integrationsflüsse | `AdminUpdateSettingsTests` und relevante Integrations-/StatusServer-Tests | Serverseitige Admin- und Relay-Kommunikation bleibt kompatibel. | TestServer-/Client-Interop ist versions- und serialisierungssensitiv. |

Anpassung bestehender E2E-Tests: Keine geplant. Werden durch ein freigegebenes Update bewusste Verhaltensänderungen nötig, ist das ein erneutes Risikosignal und muss in der Entscheidungstabelle begründet werden.

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path: vollständiger Wochenreview mit umsetzbaren Updates | Issue #565 wird bearbeitet | Branch ist auf aktuellem `staging`; noch keine Entscheidungsmatrix; externe Quellen und Folge-Issues fehlen zunächst | Baseline erneuern → Scans ausführen → externe Quellen prüfen → Drift und Sonderpfade bewerten → niedrig-/vertretbar-mittelriskante Updates aktualisieren → validieren → PR erstellen | PR gegen `staging` enthält nur freigegebene Paketupdates, vollständige Entscheidungstabelle, Quellen, Validierung und Folge-Issue-Links; CI-Gate ist erfolgreich | Lokale Build-/Testnachweise plus erfolgreiche PR-Checks |
| 2 | Kein Paketupdate ist vertretbar | Issue #565 wird bearbeitet | Scans finden Kandidaten, aber externe Quellen zeigen Breaking Changes/Hochrisiko oder Informationslücken | Vollständige Bewertung durchführen → keine `.csproj`-Version ändern → Befunde und Begründungen dokumentieren → erforderliche Folge-Issues erzeugen | Es entsteht kein künstlich leerer Änderungs-PR; der vollständige Prüfstand ist als strukturierter Kommentar an Issue #565 beziehungsweise im SCM-Abschluss nachvollziehbar | Entscheidungstabelle mit Quellen und Folge-Issue-Links im Issue-/SCM-Kommentar |
| 3 | Sicherheitsrelevantes Update ohne sauberen direkten Pfad | GHSA/CVE/NVD oder NuGet meldet kritischen/hohen Befund | Betroffene transitive Abhängigkeit kann nicht sauber über ein direktes Elternpaket aktualisiert werden | Advisory-Daten vollständig erfassen → Updatepfade prüfen → bei Blockade nichts still pinnen → Risiko und Grund dokumentieren → Folge-Issue erzeugen | PR/Issue zeigt sichtbar, warum das Security-Update zurückgestellt wurde und wie es nachverfolgt wird | Entscheidungstabelle und verlinktes Folge-Issue |
| 4 | `msTools.Updater` ist öffentlich nicht belastbar | Sonderprüfung des lokalen Prerelease | Nur lokale `.nupkg`; `dotnet list` findet keine neue Version; Repository/Release-Lage zunächst unbekannt | Repository, Tags, Releases, NuGet, Commit-Abgleich, Wartungszustand und TFM prüfen → bei fehlender belastbarer öffentlicher Quelle beziehungsweise fehlendem belastbarem Updatepfad nicht aktualisieren | Entscheidung ist `gesondert eskalieren` oder `zurückstellen`; die Informationslücke ist explizit und ein separates Eskalations-/Folge-Issue existiert | PR-Body/Issue mit Quellenlage und Folge-Issue |
| 5 | `Serilog.Sinks.File 8.0.0` zeigt fehlende Migrationssicherheit oder relevante Verhaltensänderungen | Outdated-Scan meldet Major-Update | Produktive Konfiguration nutzt Rollierung, Dateilimit und Retention | Major-Changelog und Migration Guide lesen → Konfiguration abgleichen → ohne eindeutigen Migration Guide und eindeutig unbedenkliche Quellenlage nicht aktualisieren | Major-Update bleibt aus dem Wochen-PR und erhält eigenen Migrations-/Entscheidungspfad | PR-Body mit Begründung und Folge-Issue |
| 6 | Updatebedingte Regression tritt auf | Testlauf nach Paketupdate | Baseline enthält fünf bekannte, nicht updatebezogene Fehlschläge | Testanzahl und Fehlerlisten vergleichen → neue/veränderte Fehler paketbezogen diagnostizieren → Update anpassen oder zurücknehmen | Keine neue Regression wird als „bekannter Baseline-Fehler“ kaschiert; der PR enthält entweder saubere Nachweise oder eine korrigierte Updateauswahl | Vergleich der TRX-/Log-Ausgaben und dokumentierte Abgrenzung |
| 7 | Transitive Outdated-Messlücke bleibt bestehen | Solution- oder IntegrationTests-Scan | `dotnet list package --outdated --include-transitive` bricht mit `Sequence contains no matching element` ab | Projektweise Scans und `project.assets.json` triangulieren → Restlücke dokumentieren → kein Repo-Fix im Wochenlauf | Der PR weist die eingeschränkte Messbarkeit transparent aus; die transitive Bewertung verlässt sich nicht auf einen fehlerhaften Einzelscan | Scanlogs/Entscheidungstabelle, ggf. Folge-Issue zum Toolproblem |
| 8 | Warte-/Blockadesituation beim Build durch laufende App-Instanz | `dotnet build` meldet MSB3026/MSB3027 für `Softwareschmiede.App.exe` | Eine laufende App-Instanz sperrt Dateien; es ist von außen nicht sicher unterscheidbar, ob sie die Host-Session ist | Kein Prozess beenden → Anwender informieren oder Teil-Build dokumentieren → nach Schließung vollständigen Build nachholen | Keine versehentliche Beendigung der hostenden Instanz; fehlende Vollverifikation ist transparent, falls sie nicht nachgeholt werden kann | Buildprotokoll und PR-Hinweis bzw. erfolgreicher späterer Build |

## Offene Punkte

Keine.

### Klärungsstand der früheren Rückfragen

Die früheren Klärungsfragen sind durch die verbindliche Issue-Beschreibung beziehungsweise den SCM-Auftrag vom 15.12.2026 beantwortet und daher hier nicht mehr als offene Punkte geführt. Verbindlich gilt:

- Der Lauf ist ein manuell kuratierter Review; Dependabot/Renovate ist nicht Teil dieses PR und darf nur als Folgeempfehlung oder separates Thema dokumentiert werden.
- Mittelriskante Updates kommen nur bei eindeutig unbedenklicher Quellenlage, ohne nennenswerte Breaking Changes und mit erfolgreichen verbindlichen Gates in den Wochen-PR; andernfalls werden sie zurückgestellt und dokumentiert.
- `msTools.Updater` wird ohne belastbare öffentliche Quelle beziehungsweise belastbaren Updatepfad nicht aktualisiert, sondern als gesonderte Eskalation beziehungsweise Folge-Issue nachverfolgt.
- Versionsungleichheiten werden nicht blind harmonisiert. Fehlt bei `Moq` ein erkennbarer Pinning-Grund, ist die Harmonisierung des StatusServer-Testprojekts auf die bereits anderweitig verwendete Version `4.21.0` als niedriges/vertretbares Wartungsupdate zulässig.
- Central Package Management und Lockfiles bleiben außerhalb dieses Laufs und dürfen nur als separates Folge-Issue vorgeschlagen werden.
- Ist ausnahmsweise kein Update umsetzbar, wird der vollständige Befund als strukturierter Kommentar an Issue #565 beziehungsweise im SCM-Abschluss dokumentiert; es wird kein künstlich leerer PR erzeugt. Wegen der vorhandenen konkreten Update-Kandidaten ist der PR-Pfad der erwartete Happy Path.
- `Serilog.Sinks.File 8.0.0` bleibt wegen Major-Charakters standardmäßig zurückgestellt und wird dokumentiert beziehungsweise als Folge-Issue nachverfolgt, solange kein eindeutiger Migration Guide und keine eindeutig unbedenkliche Quellenlage vorliegen.
