# Lizenzprüfung — Schritt 1: Copilot-ACP-Orchestrierungsfundament

## Geprüfte Änderungen

- Neue C#-Dateien unter `src/Softwareschmiede/Infrastructure/Orchestration/`
- Neue xUnit-Tests unter `src/Softwareschmiede.Tests/Infrastructure/Orchestration/`
- Dokumentations- und Nachweisdateien im Feature- und Hilfebereich

## Ergebnis der Abhängigkeitsprüfung

- Es wurden **keine neuen NuGet-Abhängigkeiten**, keine neuen Projektreferenzen und keine neuen Runtime-/Framework-Abhängigkeiten eingeführt.
- Keine `.csproj`-, `packages.lock`- oder zentrale Paketverwaltungsdatei wurde geändert.
- Es wurde kein fremder Quellcode, keine fremde Textvorlage und keine Binärdatei in das Repository kopiert.
- Die Implementierung des kontrollierten MCP-Testservers und der ACP-Orchestrierungshülle ist projekteigener Code auf Basis der bereits verwendeten .NET-Standardbibliothek.
- Die GitHub Copilot CLI wird **nicht distribuiert oder eingebettet**. Sie bleibt eine externe, auf dem Zielsystem installierte Ausführungsdatei; die neue Infrastruktur startet sie lediglich kontrolliert. Dadurch entsteht keine neue Copyleft-/Attribution-Pflicht im Repository.
- Die vorhandenen NU1902/NU1903-Buildhinweise betreffen bereits vorhandene ASP.NET-Identity-Pakete in StatusServer-/IntegrationTest-Projekten und wurden durch diesen Schritt nicht neu eingeführt oder verändert.

## Lizenzbewertung

Keine neuen Lizenzrisiken erkennbar. Die MIT-lizenzierte Projektcodebasis bleibt unverändert; es gibt keine neuen Drittanbieter-Artefakte, deren Lizenz kompatibel geprüft oder dokumentiert werden müsste.

## Ergebnis

Bestanden ohne Maßnahmen.
