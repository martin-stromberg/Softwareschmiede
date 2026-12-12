# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Grüner automatisierter Real-CLI-Lauf mit allen Prüfpunkten | Programmablauf „Zertifizierung gegen die reale Copilot CLI“ Schritte 1–8 | `Certify_RealCopilotCli_ProvesIsolationAndSessionLoad` | Abgedeckt |
| Token nur als `${VAR}`-Referenz und expandiert am Server | Layout-Schritt 3, Zertifizierungsschritt 5 | Layout-Test + realer Lauf | Abgedeckt |
| Agent-Profil in `configOptions`, wirksame Instruktion, tools-Restriktion | Launch-Schritt 2/4, Zertifizierungsschritte 4–5 | realer Lauf + Layout-Test | Abgedeckt |
| minimale `config.json` | Layout-Schritt 2 | Layout-Test + realer Lauf | Abgedeckt |
| Replay-Idempotenz | generischer Ablauf und Zertifizierungsschritt 6 | Idempotenztest + realer Lauf | Abgedeckt |
| nur Testserver-Werkzeuge, keine Builtin-/Benutzerkonfiguration | CLI-Flags und isoliertes Home/cwd | realer Lauf inkl. forbidden-Tool und statischer Layoutprüfung | Abgedeckt |
| Environment-Whitelisting | `IsolatedAcpProcessFactory` | Whitelist-Test + realer statischer Nachweis | Abgedeckt |
| vollständiges Prozessende ohne Verwaiste/fremde Treffer | Prozessbaumverwaltung und Zertifizierungsschritt 7 | realer Lauf | Abgedeckt |
| fail-closed bei Versions-/Verhaltensabweichung | Registry/Zertifizierer | Registry- und Simulationsabweichungstests | Abgedeckt |
| vertrauliche `COPILOT_HOME`-Daten | ACL-geschütztes Sessionverzeichnis, keine Token-/Sessiondaten in Reports | Layout-Test; Testserver protokolliert tokenlos | Abgedeckt |
| klassischer Modus unverändert | keine Änderung bestehender produktiver Klassen | stabile Lane + bestehende ACP-Tests | Abgedeckt |

## Fehlende oder unvollständige Testanforderungen

Keine.

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| UI-Benutzerfluss | Keiner geplant | Nicht erforderlich mit Begründung: Die Anforderung erzeugt in Schritt 1 ausdrücklich keine UI und keinen Benutzerfluss; primärer Nachweis ist der reale ACP/MCP-OsInterface-Zertifizierungslauf |
| externe Protokollschnittstelle | realer Copilot-Zertifizierungstest mit echtem `tools/list`/`tools/call` gegen kontrollierten Testserver | Abgedeckt |

## Fehlende oder unvollständige Planbestandteile

Keine.

## Hinweise

Die reale Zertifizierung ist bewusst separat als `OsInterface` markiert, weil sie installierte CLI, Betriebssystemprozesse, Loopback-Netzwerk und die bestehende Copilot-Anmeldung berührt. Die stabile Lane bleibt dadurch reproduzierbar, während der verbindliche reale Nachweis separat ausgeführt und dokumentiert wird.
