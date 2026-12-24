# Lizenzprüfung der Abhängigkeiten — Schritt 2

## Neue Abhängigkeit

| Paket | Version | Lizenz (SPDX) | Einsatz |
|---|---|---|---|
| ModelContextProtocol.AspNetCore | 2.5.0 | **Apache-2.0** | Status-Server (ausgeliefert) |
| ModelContextProtocol (transitiv) | 2.5.0 | **Apache-2.0** | transitiv |
| ModelContextProtocol.Core (transitiv) | 2.5.0 | **Apache-2.0** | transitiv — ergänzt nach unabhängiger Gegenprüfung (`license-check-unabhaengig.md`), im ursprünglichen Selbstreview übersehen |
| Microsoft.Extensions.AI.Abstractions (transitiv) | 11.1.0 | **MIT** | transitiv — ergänzt nach unabhängiger Gegenprüfung; erstmals ein Paket aus dem Microsoft-AI-Bereich im Server-Closure |

Nachweis: `license type="expression">Apache-2.0` in beiden `.nuspec`-Dateien des NuGet-Cache
(Verweis `https://licenses.nuget.org/Apache-2.0`).

## Bewertung

- Apache-2.0 ist eine permissive Lizenz mit explizitem Patentgrant und mit der MIT-Lizenz des
  Hauptprojekts kompatibel — dieselbe Einordnung wie die bereits ausgelieferten
  Serilog-/SQLitePCLRaw-Pakete (ebenfalls Apache-2.0).
- **Korrektur zur Planungsannahme:** `plan.md` vermerkte „MIT" — tatsächlich ist es Apache-2.0.
  Die Konsequenz ist dieselbe (permissiv, zulässig); die Planannahme war nur im SPDX-Kürzel falsch.
- Das Paket unterstützt `net11.0` nativ (lib/net11.0 vorhanden) — kein Kompatibilitätsmodus.
- Keine weiteren neuen Abhängigkeiten: Alle übrigen Neuerungen nutzen Bestandspakete.

## Inventarisierung

`THIRD_PARTY_LICENSES.md` ist seinem eigenen Kopf zufolge auf die Desktop-Anwendung
(`Softwareschmiede.App` + Plugins) begrenzt; die Server-Abhängigkeiten (u. a. auch das bereits
zuvor ausgelieferte `msTools.Updater` und die ASP.NET-Core-Identity-Pakete) sind dort generell
nicht geführt. Die neue MCP-Abhängigkeit betrifft ausschließlich den Server und ändert am
Inventar der Desktop-Anwendung nichts. Ob die Server-Auslieferung künftig ebenfalls inventarisiert
werden soll, ist eine projektweite Bestandsfrage und nicht Teil dieses Entwicklungsschritts —
hier dokumentiert als offener Hinweis für die Projektsteuerung.

## Ergebnis

Lizenzrechtlich unbedenklich; keine Copyleft- oder Quelltext-Offenlegungspflichten.
Apache-2.0 verlangt §4 (Beigabe des Lizenztexts, Erhalt der Copyright-Hinweise bei
Weitergabe) — das macht die unten vermerkte Inventar-Lücke der Server-Auslieferung
compliance-relevant und nicht nur kosmetisch; sie ist als ausstehende Verifikation in
`../pending-verification.md` vermerkt.
