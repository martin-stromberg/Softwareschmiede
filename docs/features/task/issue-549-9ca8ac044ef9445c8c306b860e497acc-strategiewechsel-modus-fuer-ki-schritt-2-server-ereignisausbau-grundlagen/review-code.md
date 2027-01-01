# Code-Review — Schritt 2: Serverseitiger Ereignisausbau I

## Review-Schwerpunkte

- Kompatibilität des bestehenden SCM-Textbeobachtungsmodells
- Vollständigkeit und Deterministik des GitHub-Mappings
- Idempotenz, Deduplizierung und Lease-/Pull-Verhalten
- Payloadgröße, Hash und UTF-8-Sicherheit
- Schutz von Geheimnissen in Admin- und Diagnosepfaden
- UI-/E2E-Testbarkeit ohne echte externe GitHub- oder Serverdienste

## Gefundene und vor Abschluss behobene Punkte

1. **Dependabot-Berechtigungsschlüssel:** Die GitHub-App-API verwendet für Dependabot-Alerts den Berechtigungsschlüssel `vulnerability_alerts`, nicht `dependabot_alerts`. Der Diagnose-Service und die API-Testdaten wurden korrigiert; die sichtbare Benutzerbezeichnung bleibt „Dependabot alerts“.
2. **Beobachtete Zustellungen in der Migration:** Eine bereits eingegangene Zustellung beweist Zustellfähigkeit. Die Diagnose behandelt fehlende oder nicht lesbare Metadaten in diesem Fall nicht mehr fälschlich als fehlende Anforderung.
3. **UTF-8-Grenze der Payload-Trunkierung:** Eine harte Byte-Kappung konnte unvollständige UTF-8-Sequenzen und damit Ersatzzeichen sowie eine zu große Textform erzeugen. `GitHubWebhookPayloadLimits` kürzt jetzt auf die letzte vollständige Zeichengrenze; Unit- und Endpointtests belegen dies.
4. **Screenshot-Aussagekraft:** Der Warnhinweis zum Beobachtungsweg lag im ersten Nachweis unterhalb des sichtbaren Ausschnitts. Der konsolidierte E2E rollt den Automatisierungstab vor dem Screenshot jetzt bewusst ans Ende; der neue Screenshot zeigt den Warnhinweis tatsächlich.
5. **Dokumentationsrechtschreibung:** Die versehentliche XML-Kommentar-Schreibweise „Webhookeignis“ wurde in den drei betroffenen Quelldateien zu „Webhookereignis“ korrigiert.

## Verbleibende, bewusst akzeptierte Entscheidungen

- Erweiterte Ereignisse werden von der aktuellen App nach durablem serverseitigem Transport als `NotApplicable` freigegeben, weil der projektbezogene Ereignisspeicher und die smarte Orchestrierung erst spätere Schritte sind. Dadurch können sie erneut abholbar werden; der Pull-Dienst macht bei ausschließlich solchen Aufträgen aber keinen Fortschritt und erzeugt keine enge Fehlerschleife. Diese Semantik entspricht der Schritt-2-Anforderung „sauber freigeben“ und ist kein fachlicher Endstatus der späteren Orchestrierung.
- `ServerSequence` ist im Vertrag vorgesehen, bleibt aber `null`, weil monotone Serversequenzen ausdrücklich Schritt 3 sind.
- Viewer-/Berechtigungsfelder bleiben konservative serverseitige Platzhalter (`github-app`, `CanWrite=false`); die App löst Berechtigungen im klassischen Kern weiterhin selbst auf.
- Der Loopback-E2E-Stub implementiert nur die benötigten Admin-JSON-Endpunkte und kein SignalR-Relay. Der dadurch im Screenshot sichtbare Verbindungsstatus-Fehler ist ein Testumgebungsartefakt und wurde im Usability-Review dokumentiert; die Migrationsanzeige selbst wird über den produktiven HTTP-Client geladen.
- Neue Enum-Werte werden numerisch serialisiert und wurden ausschließlich am Ende angehängt. Das ist kompatibel, bleibt aber eine langfristige Vertragsverpflichtung.

## Sicherheitsbewertung

- Die Migrationsdiagnose gibt keine Private Keys, Webhook Secrets oder Relay-Tokens zurück.
- Der Admin-Endpunkt akzeptiert Bearer-Tokens nur im Authorization-Header und nicht als Query-Token.
- Die Rohpayload ist ein authentisch signaturvalidierter Beleg; ihre Größe ist serverseitig begrenzt und der Hash bezieht sich auf das vollständige Original.
- Keine fremden Session-/Repositorydaten werden durch die neue Diagnose verändert; sie liest nur App-Metadaten und servereigene Webhook-Beobachtungen.

## Ergebnis

Bestanden ohne offene Code-Review-Mängel für den Umfang von Schritt 2.
