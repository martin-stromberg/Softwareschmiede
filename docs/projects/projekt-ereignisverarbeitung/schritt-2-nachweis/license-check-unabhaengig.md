# Unabhängige Lizenzprüfung — Schritt 2 (Gegenprüfung zu `license-check.md`)

Prüfer: unabhängiger Sub-Agent, ohne Beteiligung am Implementierungslauf.
Nachweisquelle: `.nuspec`-Dateien im lokalen NuGet-Cache (`~/.nuget/packages/`), jeweils
`<license type="expression">` mit Verweis auf `https://licenses.nuget.org/...`.

## 1. Verifizierte Lizenzlage aller neuen (transitiven) Pakete

Direkte neue Abhängigkeit: `ModelContextProtocol.AspNetCore` 2.5.0 in
`server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`.
Der Server targetet `net11.0`; maßgeblich sind daher die `net11.0`-Dependency-Groups
(die zahlreichen `System.*`/`Microsoft.Bcl.*`-Abhängigkeiten aus der
`.NETStandard2.0`-Group von `ModelContextProtocol.Core` werden für net11.0 **nicht**
aufgelöst und nicht ausgeliefert).

| Paket | Version | Lizenz (nuspec) | Rolle für net11.0 |
|---|---|---|---|
| ModelContextProtocol.AspNetCore | 2.5.0 | **Apache-2.0** | direkt |
| ModelContextProtocol | 2.5.0 | **Apache-2.0** | transitiv (einzige Dependency von AspNetCore) |
| ModelContextProtocol.Core | 2.5.0 | **Apache-2.0** | transitiv — **im Selbstreview nicht aufgeführt!** |
| Microsoft.Extensions.AI.Abstractions | 11.1.0 | MIT | transitiv; **nicht Teil des ASP.NET-Shared-Frameworks → wird mit dem Server ausgeliefert**; im Selbstreview nicht erwähnt |
| Microsoft.Extensions.Logging.Abstractions | 11.0.1 | MIT | transitiv, Bestandspaket/Shared Framework, keine neue Lizenzlage |
| Microsoft.Extensions.Caching.Abstractions / Hosting.Abstractions | 11.0.1 | MIT | transitiv über `ModelContextProtocol`, Bestandspakete/Shared Framework |

Microsoft.Bcl.Memory, Microsoft.Bcl.TimeProvider, System.Net.ServerSentEvents,
System.IO.Pipelines u. a. erscheinen nur in der `.NETStandard2.0`-Group und sind für den
net11.0-Server irrelevant (allesamt ohnehin MIT).

**Kernaussage bestätigt:** Die MCP-Pakete sind Apache-2.0, nicht MIT. Die
Planungsannahme („MIT") war falsch, die Korrektur im Selbstreview ist in diesem Punkt
zutreffend.

## 2. Vereinbarkeit mit der Projektlizenz

Das Projekt steht unter **MIT** (`LICENSE` im Repo-Root). Apache-2.0 ist permissiv und
mit MIT in Kombination zulässig (gleiche Einordnung wie die bereits ausgelieferten
Serilog-/SQLitePCLRaw-Pakete). Kein Copyleft, keine Quelltext-Offenlegungspflicht.
Apache-2.0 verlangt allerdings §4: Beigabe des Lizenztexts und Erhalt der
Copyright-/Attribution-Hinweise **bei Weitergabe** — das macht ein vollständiges
Lizenz-Inventar für den ausgelieferten Server nicht nur kosmetisch, sondern
compliance-relevant.

## 3. Inventar-Lücke: Behauptung bestätigt, und zwar vollumfänglich

- `THIRD_PARTY_LICENSES.md` (Kopf, Zeilen 3–8) begrenzt sich ausdrücklich auf
  `Softwareschmiede.App` inkl. Domain-/Service-Bibliothek und Plugins — die
  **Server-Auslieferung ist dort generell nicht inventarisiert**.
- Der StatusServer ist eine eigenständige, produktiv betriebene Auslieferung
  (öffentlich erreichbarer Webserver mit Self-Update über `msTools.Updater`, siehe
  `server/README.md`). Es existiert **keinerlei** serverseitiges Lizenz-Inventar —
  weder eine eigene Datei noch ein Abschnitt in `THIRD_PARTY_LICENSES.md`.
- Die Lücke ist nicht durch diesen Schritt entstanden (msTools.Updater,
  ASP.NET-Core-Identity-/EF-Core-Pakete waren schon vorher unbewirtschaftet), aber der
  Schritt verschärft sie: Erstmals kommt mit `Microsoft.Extensions.AI.Abstractions`
  ein Paket hinzu, das nicht im Shared Framework steckt, und mit den MCP-Paketen drei
  Apache-2.0-Pakete, für die §4-Attribution gilt.
- **Empfehlung:** Eigenes Inventar für die Server-Auslieferung schaffen (z. B.
  `server/THIRD_PARTY_LICENSES.md` oder Erweiterung der bestehenden Datei um einen
  Server-Abschnitt) und idealerweise dem Server-Deployment beilegen. Das ist ein
  projektweiter Bestandsmangel — kein Blocker für diesen Schritt, sollte aber als
  eigenes Issue/Todo festgehalten werden. Die Einordnung des Selbstreviews („offener
  Hinweis für die Projektsteuerung") ist sachlich richtig, aber angesichts der
  Apache-2.0-§4-Pflicht eher als „zeitnah nachzuholen" denn als „optional" zu lesen.

## 4. Abgleich mit dem Selbstreview (`license-check.md`)

| Aussage im Selbstreview | Befund |
|---|---|
| ModelContextProtocol.AspNetCore 2.5.0 = Apache-2.0 | ✅ verifiziert |
| „ModelContextProtocol (transitiv)" = Apache-2.0 | ✅ verifiziert, aber **unvollständig**: `ModelContextProtocol.Core` 2.5.0 (das eigentliche Kernpaket) fehlt in der Tabelle |
| „Keine weiteren neuen Abhängigkeiten: Alle übrigen Neuerungen nutzen Bestandspakete." | ❌ **falsch**: `Microsoft.Extensions.AI.Abstractions` 11.1.0 (MIT) ist neu und wird mit dem Server publiziert (nicht Teil des Shared Frameworks). Lizenzrechtlich unbedenklich, aber die Aussage ist unzutreffend und die Paketliste damit unvollständig. |
| „unterstützt net11.0 nativ" | ✅ plausibel (eigene net11.0-Dependency-Group im nuspec) |
| Inventar-Lücke / Desktop-Begrenzung von THIRD_PARTY_LICENSES.md | ✅ zutreffend beschrieben |

## Ergebnis

Lizenzrechtlich **unbedenklich** — alle neuen Pakete sind MIT oder Apache-2.0, kein
Copyleft, mit der MIT-Projektlizenz vereinbar. Zwei Unstimmigkeiten im Selbstreview
(fehlende Pakete `ModelContextProtocol.Core` und `Microsoft.Extensions.AI.Abstractions`,
falsche „keine weiteren Abhängigkeiten"-Aussage) ändern am Ergebnis nichts, sollten
aber im Selbstreview-Dokument korrigiert werden, da es als Nachweis-Artefakt dient.
Die Inventar-Lücke der Server-Auslieferung ist real und mit Blick auf
Apache-2.0-§4-Attribution zeitnah zu schließen (Empfehlung: eigenes Issue).
