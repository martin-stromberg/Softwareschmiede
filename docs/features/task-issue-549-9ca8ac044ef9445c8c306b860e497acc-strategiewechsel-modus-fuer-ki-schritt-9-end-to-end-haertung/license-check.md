# Lizenzprüfung der Abhängigkeiten — Schritt 9

Stand: 2026-12-13

## Ergebnis

**Keine neue oder geänderte Abhängigkeit.** Der Schritt-9-Arbeitsstand verändert keine `*.csproj`, `NuGet.config`, `Directory.*.props`, Paketquellen- oder Paketversionsdatei. Die Implementierung nutzt ausschließlich bereits vorhandene Framework-/Bibliotheksfunktionen:

- .NET/ASP.NET Core BackgroundService, Dependency Injection, Entity Framework Core und SQLite in der App bzw. im StatusServer,
- vorhandene xUnit-/FluentAssertions-Testinfrastruktur,
- keine neue native oder externe Laufzeitkomponente.

Damit bleibt die bestehende Zusammenstellung in `THIRD_PARTY_LICENSES.md` maßgeblich. Dort sind die ausgelieferten Abhängigkeiten als permissiv lizenziert (MIT, Apache-2.0, SQLite/Public-Domain) dokumentiert; FlaUI und andere Testwerkzeuge sind als reine Test-/Build-Abhängigkeiten ohne Publish-Pfad eingestuft.

## Prüfung

1. `git diff --name-only` zeigt keine Projekt-, Paket- oder Lizenzdateiänderung.
2. `THIRD_PARTY_LICENSES.md` und `LICENSE` sind unverändert.
3. Es wurde kein neuer externer Prozess, keine neue CLI und kein neuer Service als Laufzeitvoraussetzung hinzugefügt. Copilot CLI bleibt die bereits in Schritt 1 eingeführte, separat zu installierende externe Komponente.
4. Die neuen Server- und App-Komponenten sind interne Projektbestandteile und benötigen keine zusätzliche Drittanbieter-Lizenz.

## Sicherheitswarnungen im Build (keine Lizenzabweichung)

Der Lösungsbuild meldet weiterhin NuGet-Sicherheitswarnungen für bereits vorhandene Microsoft-Identity-Pakete:

- `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 11.0.0 — moderate Advisory-Meldung,
- `Microsoft.Extensions.Identity.Core` 11.0.0 — moderate und hohe Advisory-Meldungen.

Diese Pakete wurden in Schritt 9 weder neu eingeführt noch verändert. Die Meldungen sind für den Abschlussbericht transparent zu dokumentieren; sie ändern nichts an der Lizenzverträglichkeit.

**Status:** Lizenzprüfung bestanden — keine neue Lizenz- oder Distributionspflicht aus Schritt 9.
