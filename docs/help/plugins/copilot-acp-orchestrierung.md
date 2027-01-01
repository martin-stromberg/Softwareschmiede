# Copilot-ACP-Orchestrierungsfundament

## Status und Abgrenzung

Die Softwareschmiede enthält unter `src/Softwareschmiede/Infrastructure/Orchestration` eine pluginneutral gelegte, produktiv nutzbare technische Grundlage für streng isolierte Orchestrierungssitzungen ACP-fähiger KI-CLIs. Erster zertifizierter Referenz-Agent ist die GitHub Copilot CLI im ACP-Modus in der versionsfesten Ausprägung **1.0.125**.

Dieser Schritt verändert bewusst **nicht** den klassischen Verarbeitungsweg:

- Das bestehende Copilot-PTY-/Terminal-Plugin bleibt unverändert.
- Der bestehende ACP-Session-Modus anderer Plugins (insbesondere Devin) bleibt unverändert.
- Es gibt keinen neuen Anwenderfluss, keine automatische Plugin-Umschaltung und noch keine fachliche Projekt-Orchestrierung.
- Eine Orchestrierungsfreigabe entsteht ausschließlich über die automatisierte Zertifizierung und die fail-closed Registry.

## Sicherheits- und Isolationsmodell

Eine Orchestrierungssession wird nicht im Repository und nicht mit der normalen Benutzerumgebung gestartet. Die Infrastruktur erzeugt je Session ein eigenes Wurzelverzeichnis mit diesen Bestandteilen:

- `copilot-home/` als minimales, kontrolliertes `COPILOT_HOME`
- `copilot-cache/` als kontrollierter Cachebereich
- `work/` als leeres Arbeitsverzeichnis außerhalb jedes Git-Repositories
- `mcp-config.json` als sitzungsspezifische MCP-Konfiguration

Die Verzeichnisse werden auf Windows mit vererbungsgeschützter ACL nur für den aktuellen Benutzer angelegt; auf Unix-Systemen werden Gruppen- und sonstige Rechte entfernt. Das Arbeitsverzeichnis wird zusätzlich fail-closed geprüft: Liegt es innerhalb eines Git-Repositories, wird die Session nicht gestartet. Ebenso wird ein bereits belegtes Sessionroot abgelehnt, damit keine fremden Benutzerdaten nachträglich in den vertraulichen Sessionbereich übernommen oder durch die ACL-Härtung erfasst werden.

### Minimale Copilot-Konfiguration

`COPILOT_HOME/config.json` enthält ausschließlich:

- `lastLoggedInUser`
- `loggedInUsers` mit höchstens dem zum aktuellen Login passenden Eintrag

Innerhalb dieser Objekte werden nur die Felder `host` und `login` übernommen. Selbst wenn eine künftige oder abweichende Copilot-Benutzerkonfiguration zusätzliche geheimnisartige Felder in diesen Objekten enthielte, würden sie nicht in das kontrollierte `COPILOT_HOME` kopiert.

Benutzer-Agenten, Benutzer-MCPs, benutzerbezogene Custom Instructions, `trustedFolders`, Caches und alle übrigen Konfigurations-/Statusinhalte werden nicht übernommen. Die reale Benutzerkonfiguration dient nur als Quelle der notwendigen Login-Metadaten. Einzige bewusste Ausnahme ist der vom Anwender ausdrücklich unter `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md` bereitgestellte deklarierte Orchestrierungs-Skill: Sein Ordner wird als budgetierter, kohärenzgeprüfter Datei-Snapshot nach `copilot-home/skills/softwareschmiede-scm-events/` kopiert. Diese Kopie enthält keine MCP-Konfiguration und entsteht niemals durch App-seitiges Skill-Authoring; Format, Budgets, Provenienz- und Austauschregeln beschreibt [Betrieb, Grenzen und Aufbewahrung](../projekte/orchestrierung-betrieb.md).

### Native Copilot-Executable

Für die Orchestrierung ist nur eine native `copilot.exe` zulässig. `copilot.cmd`, npm-/cmd-Shims und Dateien, die zwar `copilot.exe` heißen, aber keine ausführbare Windows-Datei sind, werden verworfen. Die Auflösung nutzt der Reihe nach:

1. einen explizit übergebenen Pfad,
2. optional `SOFTWARESCHMIEDE_COPILOT_EXE`,
3. bekannte native Installationsorte der Copilot CLI,
4. native Kandidaten im `PATH`.

Ein explizit übergebener oder per Umgebungsvariable gesetzter Pfad ist exklusiv: Ist er ungültig oder ein Shim, wird nicht still auf einen anderen Kandidaten zurückgewichen.

## MCP- und Token-Behandlung

Die sitzungsspezifische `mcp-config.json` enthält das Bearer-Token niemals im Klartext. Sie enthält nur eine Referenz der Form:

```json
"Authorization": "Bearer ${SWS_ORCHESTRATION_MCP_TOKEN}"
```

Der tatsächliche Tokenwert wird ausschließlich in der kontrollierten Kindprozessumgebung unter dem referenzierten Variablennamen übergeben. Die Zertifizierung scannt nach dem Lauf alle Dateien des Sessionwurzelverzeichnisses byteweise und lässt keinen Tokenfund zu. Der Variablenname darf außerdem weder einen System-Whitelistschlüssel wie `PATH` noch die Copilot-Steuerungsschlüssel `COPILOT_HOME`, `COPILOT_CACHE_HOME` oder `COPILOT_AUTO_UPDATE` überschreiben.

Die MCP-Verbindung wird über die Copilot-CLI-Isolation auf den internen bzw. kontrollierten Loopback-Testserver beschränkt. Die Layout-Factory lehnt nicht-loopback-fähige MCP-URLs fail-closed ab, damit das Sessiontoken nicht durch eine Fehlkonfiguration an ein fremdes System gesendet werden kann. In der MCP-Konfiguration werden nicht pauschal alle Serverwerkzeuge aktiviert, sondern nur die ausdrücklich erlaubten Werkzeugnamen. Der kontrollierte Zertifizierungsserver unterstützt sowohl den modernen `server/discover`-Handshake als auch den älteren `initialize`-Handshake und protokolliert für `server/discover`, `tools/list` und `tools/call` jeweils Authorization- und Protokollversion-Header.

## Startparameter und Werkzeugbeschränkung

Der Copilot-Start erfolgt im ACP-Modus unter anderem mit:

- `--acp`
- `--additional-mcp-config @<sitzungsspezifische-mcp-config>`
- `--disable-builtin-mcps`
- `--no-custom-instructions`
- `--no-ask-user`
- `--no-remote`
- `--no-remote-export`
- `--available-tools=<server>-<tool>` (kommagetrennt bei mehreren Werkzeugen)
- `--allow-tool <server>(<tool>) ...` als exakte Copilot-Berechtigungsregel je erlaubtem MCP-Werkzeug
- `--agent <verwalteter-agentname>`

`--available-tools` begrenzt die dem Modell sichtbaren Werkzeuge. `--allow-tool` begrenzt zusätzlich die ausführungsberechtigten MCP-Werkzeuge. Ein nicht erlaubter Werkzeugversuch darf daher weder den MCP-Server erreichen noch eine Berechtigungseskalation auslösen. Die Zertifizierung stützt die Sichtbarkeit nicht auf eine reine Selbstauskunft des Modells: Maßgeblich ist die von der realen CLI in `session.tool_baseline` protokollierte, an den Modell-Endpunkt ausgelieferte Werkzeugschema-Menge. Zusätzlich muss ein erzwungener Versuch mit einem nicht erlaubten Werkzeug ohne Serveraufruf, ohne Berechtigungseskalation und ohne kaschierenden Ersatzaufruf des erlaubten Werkzeugs blockiert werden.

## Verwaltetes Agent-Profil

Die Infrastruktur erzeugt ein anwendungsverwaltetes Agent-Profil im kontrollierten `COPILOT_HOME`. Sein YAML-Frontmatter enthält nur die erlaubten CLI-Werkzeugbezeichnungen und ist damit mindestens so restriktiv wie `--available-tools`. Die Profilinstruktion untersagt Datei-, Shell-, Web- und eingebaute Werkzeugaktionen sowie den Ersatz oder die Umgehung nicht erlaubter Werkzeuge.

Die Zertifizierung prüft zusätzlich über ACP-`configOptions`, dass der gestartete Agent als `agent.currentValue` aktiv ist, und über einen Profilmarker in der Abschlussantwort, dass die Instruktion wirksam vom Modell beachtet wurde.

## Umgebungs-Whitelist

Der Kindprozess erbt nicht automatisch die Umgebung der Anwendung. Die Prozessfabrik leert die vorbefüllte `ProcessStartInfo`-Umgebung zuerst und lässt anschließend nur:

- notwendige System-, Proxy-, Locale- und temporäre Basisschlüssel sowie
- die im Launch explizit deklarierten Orchestrierungsschlüssel (`COPILOT_HOME`, `COPILOT_CACHE_HOME`, `COPILOT_AUTO_UPDATE`, Tokenvariable)

zu. Plugin-deklarierte Umgebungsschlüssel dürfen die Systembasis nicht überschreiben; ein deklarierter `PATH`- oder anderer Systemschlüssel führt ebenfalls zu einem fail-closed Abbruch. Ein nicht deklariertes geheimes Umgebungsbeispiel der Anwendung ist in der Zertifizierung nachweislich nicht im Kindprozess enthalten.

## ACP-Lebenszyklus und Replay-Idempotenz

Die Orchestrierungshülle führt aus:

1. `initialize` inklusive Versions- und Capability-Prüfung,
2. `session/new` für eine neue Session,
3. nach einem kontrollierten Prozessneustart `session/load` mit der bisherigen Session-ID,
4. Auswertung der `session/update`-Notifications,
5. kontrolliertes Beenden des vollständigen Prozessbaums.

Während `session/load` eintreffende historische Updates werden als Replay markiert. Der Replay-Idempotenzprozessor erzeugt semantische Fingerabdrücke: Tool-Ereignisse werden über Art, Tool-Call-ID und Status erkannt; Nachrichten-Chunks zusätzlich über Nachrichten-ID, Content-Type und Text. Da dieselbe Nachricht live und beim Laden unterschiedlich fragmentiert sein kann, werden Nachrichten-Chunks außerdem als geordnete Textströme gegen die bereits angewendeten Live-Inhalte abgeglichen. Die vom Host selbst gesendete Benutzernachricht wird bereits beim Prompt als angewendete Wirkung registriert, weil Copilot sie live nicht als Update zurückspiegelt, bei `session/load` aber replayt. Bereits verarbeitete Live-Wirkungen lösen bei einem späteren Replay keine erneute Verlaufs-/Auditwirkung aus; mehrfach eintreffende identische Replay-Updates werden ebenfalls unterdrückt.

Das Beenden adressiert ausschließlich den von der Session gestarteten Prozessbaum. Die Zertifizierung erfasst Wurzel- und Kindprozesse vor dem Beenden und prüft anschließend erneut den Prozessbaum, sodass weder `copilot.exe` noch Shim-/Kindprozesse verwaist zurückbleiben und keine fremden Prozesse beendet werden.

## Fail-closed Zertifizierung

`CopilotOrchestrationCertifier` führt den realen Zertifizierungslauf gegen die installierte Copilot CLI aus. Der Lauf ist bewusst nicht Teil des normalen Anwendungsverhaltens und wird in Tests nur über die Umgebungsvariable `SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1` aktiviert, damit kein unbeabsichtigter Modellverbrauch entsteht.

Der maschinell auswertbare Report enthält jeden Einzelprüfpunkt, aber keine Tokens; das Zertifizierungstoken wird zusätzlich zentral aus allen Reportdetails redigiert, falls es in einer technischen Fehlermeldung auftauchen sollte. Die wichtigsten Prüfgruppen sind:

- native Executable und vollständige CLI-Isolationsflags,
- minimale Konfiguration, privates Sessionverzeichnis, leeres Repo-fernes Arbeitsverzeichnis,
- Tokenreferenz statt Klartexttoken und Tokenfreiheit aller Sessiondateien,
- kontrollierte Umgebungs-Whitelist,
- ACP-`initialize` mit exakt erwarteter Version `1.0.125` sowie `loadSession`- und HTTP-MCP-Capability,
- `session/new`, Agent-`configOptions`, wirksamer Profilmarker und erfolgreicher Prompt-Abschluss,
- Authorization-/Protokollheader an allen MCP-Endpunkten,
- realer Legacy-`initialize`-Fallback der Copilot CLI bei unpassender Discover-Version und bei JSON-RPC-Method-not-found,
- ausschließlich erlaubte Werkzeugaufrufe, exakt eingeschränkte Modell-Werkzeugschema-Menge, keine Ausführung des verbotenen Werkzeugs, kein kaschierender Ersatzaufruf und keine Berechtigungseskalation,
- Toleranz der Verarbeitung gegenüber vorangestellten Warn-`agent_message_chunk`s,
- `session/load`, vorhandene Tool- und Message-Replay-Updates sowie deren idempotente Verarbeitung,
- vollständiges Ende des ersten und zweiten Prozessbaums.

`OrchestrationPluginCertificationRegistry` gibt ein Plugin nur frei, wenn der Report vollständig erfolgreich ist, zur Plugin-ID passt und exakt die geforderte Agentenversion enthält. Jede Versions- oder Verhaltensabweichung entfernt bzw. verhindert die Freigabe. Ein negativer Zertifizierungstest beweist zusätzlich, dass schon eine nicht unterstützte moderne MCP-Discover-Antwort fail-closed vor jedem realen Copilot-Start abbricht.

Der aktuelle reale Zertifizierungsnachweis liegt als `copilot-orchestration-certification.json` im Feature-Verzeichnis von Schritt 1 und enthält 39 bestandene Einzelprüfpunkte gegen Copilot CLI 1.0.125.

## Grenzen dieses Schritts

- Die Zertifizierung ist versionsfest. Neuere Copilot-Versionen sind nicht automatisch orchestrierungsfähig, sondern müssen erneut zertifiziert und explizit freigegeben werden.
- Es werden keine Benutzer-Agenten oder Benutzer-MCPs übernommen; das ist eine bewusste Sicherheitsentscheidung und kein Konfigurationsmangel. Davon unberührt ist ausschließlich der dokumentierte einzelne Orchestrierungs-Skill-Snapshot `softwareschmiede-scm-events`.
- Für die klassische interaktive Copilot-Nutzung gelten weiterhin die bestehende Plugin-Dokumentation und der bestehende Terminalpfad.

## Projektverankerte Orchestrierungs-Session

Auf dem oben beschriebenen Fundament existiert die produktiv implementierte projektverankerte Smart-Orchestrierung. Standardmäßig bleibt die Anwendung im klassischen Verarbeitungsmodus. Die produktive Aktivierung erfolgt über **Einstellungen → Automatisierung → Aufgaben ausführen → Verarbeitungsmodus → Smarte Orchestrierung** und ist fail-closed: Voraussetzung sind eine vollständig eingerichtete und migrierte GitHub-App, keine Repository-Mehrfachzuordnungen sowie die zertifizierte native Copilot CLI 1.0.125 bzw. — bei Auswahl des zweiten Katalogeintrags — eine bestandene Kompatibilitätsprobe der installierten Devin CLI (siehe den Abschnitt „Devin ACP als Orchestrierungs-Plugin" weiter unten). Der frühere interne Schalter `scm.orchestration.smart.internal.enabled` ist kein produktiver Parallelweg mehr; er wird nur noch für Alt-/Teststände ohne expliziten produktiven Modus kompatibel gelesen. `scm.orchestration.smart.appbotlogin` bleibt eine technische Absenderkonfiguration.

Das verbindliche Betriebsmodell:

- **Genau eine langlebige Orchestrierungs-Session je Projekt.** Sie übernimmt alle orchestrierten Arbeiten dieses Projekts sequenziell und darf ausschließlich über die kontrollierte Schnittstelle (interner MCP-Server) wirken. Benutzerinteraktion ist in dieser Session nicht möglich.
- **Projektbezogener Opt-in mit vollständiger Downstream-Wirkung.** Zusätzlich zum globalen Modus muss `Project.SmartOrchestrationEnabled` aktiviert sein; Bestands- und Neuprojekte starten mit `false`. Bei deaktiviertem Projekt ist die gesamte automatische Verarbeitung ausgeschaltet: Ein neuer Arbeitsauftrag wird nach eindeutiger Projektzuordnung nicht durable aufgenommen, sondern mit `ingestion_project_disabled` auditiert (inklusive Delivery-ID/EventKey-Korrelation) und transportseitig abgeschlossen (`ProjectDisabled`, kein Endlos-Retry, keine Host-Benachrichtigung); bereits durable vorgehaltene Ereignisse werden weder gebündelt noch zugestellt, und es wird für ereignisgetriebene Arbeit weder ein Host noch eine Session erzeugt oder über Rescan/Anwendungsneustart wiederhergestellt. Der Bestand bleibt dabei durable erhalten und wird bei erneuter Aktivierung ohne Neustart sequenzgetreu fortgesetzt. Das Deaktivieren selbst bricht einen bereits laufenden Verarbeitungslauf nicht ab; unabhängig davon kann die Schutzüberwachung einen nachweislich blockierten Verarbeitungslauf nach Ablauf der festen Frist kontrolliert beenden. Benutzer-Zwischenprompts bleiben als ausdrückliche Anwenderaktionen zustellbar. Diese Zwischenprompt-Ausnahme ist deterministisch prompt-only abgesichert: Eine bei deaktiviertem Projekt nur wegen Zwischenprompt-Arbeit gestartete Session erhält eine eingeschränkte Initialprompt-Variante ohne Ereignisbewertungs- und Ereignisrekonstruktions-Anweisungen, und das Vertragswerkzeug `list_project_events` verweigert bei deaktiviertem Projekt fail-closed mit `ORCHESTRATION_DISABLED` ohne jede Ereignisdaten-Exposition (je Aufruf frisch aus der Datenbank gelesen, bei Reaktivierung sofort wieder offen); die mutierenden Werkzeuge bleiben bewusst verfügbar, damit beauftragte Zwischenprompt-Arbeit möglich bleibt.
- **Durable Aufnahme vor Endmeldung.** Zulässige Smart-Work-Orders werden erst nach erfolgreicher durabler Aufnahme in den projektbezogenen Ereignisspeicher transportseitig als abgeschlossen gemeldet. Die Absenderprüfung ist fail-closed: zugelassen sind ausschließlich der verifizierbare Repository-Owner (NodeId-Gleichheit), die eigene GitHub-App als verifizierter `<app-slug>[bot]` und eine versionierte Bot-Allowlist (`github-actions[bot]`, `app/github-actions`, `dependabot[bot]`, `github-advanced-security[bot]`). Organisationsmitglieder ohne Owner-Gleichheit werden ebenso abgelehnt wie alle übrigen Konten. Eine deterministische Verwerfung wird geheimnisfrei auditiert und transportseitig abgeschlossen — es gibt keine Endlos-Wiederholung und keine stille Verwerfung.
- **Batch-Disziplin.** Ereignisse werden in Batches von höchstens 32 Ereignissen und höchstens 1 MiB normalisierter JSON-Nutzlast in lokaler Sequenzreihenfolge zugestellt; ein einzelnes übergroßes Ereignis bildet einen definierten Eigenbatch. Frische Ereignisse werden vor der Batchbildung höchstens zwei Sekunden in einem festen, nicht gleitenden Sammelfenster gesammelt, damit unmittelbar aufeinanderfolgende Aufnahmen gemeinsam zugestellt werden; gealterter Backlog, Recovery/Abschluss und volle Batches werden nicht zusätzlich verzögert, und Benutzer-Zwischenprompts behalten Vorrang. „Zugestellt" gilt ein Ereignis erst nach quittiertem Prompt-Turn-Ende; nicht quittierte Zustellungen werden wieder vorgehalten und idempotent erneut zugestellt.
- **Pause ohne Verlust.** In Verarbeitung befindliche Batches werden zu Ende verarbeitet; während der Pause wird nichts zugestellt und auch keine neue Agentensession automatisch gestartet. Vorgehaltene Ereignisse und Zwischenprompts bleiben durable und werden nach dem Pausenende sequenzgetreu verarbeitet.
- **Recovery.** Nach einem Neustart lädt die Anwendung die persistierte Session über `session/load`; nicht verarbeitete Ereignisse bleiben durable vorgehalten und werden mit einem ausdrücklichen Hinweis auf mögliche Teilbarbeitung erneut zugestellt. Ist die Session nicht ladbar, erfolgt ein kontrollierter Neuaufbau mit derselben Wiederherstellungslogik — niemals stilles Weiterarbeiten.
- **Verarbeitungskontinuität.** Jeder Verarbeitungslauf — ausdrücklich auch der Initialprompt — und jeder Session-Etablierungsschritt besitzt eine harte 10-Minuten-Frist. Nach Ablauf sendet die Anwendung zunächst `session/cancel`, beendet die Session kontrolliert und startet einen Ersatzagenten erst nach nachgewiesenem Prozessbaumende und MCP-Zugangswiderruf. Eine minütliche Hintergrundprüfung belebt liegengebliebene durable Arbeit ohne externes Ereignis, greift als Backstop bei seit 20 Minuten unbestätigt laufenden Verarbeitungsläufen/Etablierungen ein und eskaliert ungefähr fünf Minuten anhaltend erfolglose Fortsetzung als projektbenennende Anwender-Meldung. Pausierte oder deaktivierte Projekte werden dabei nicht geweckt und eskalieren nicht.
- **Keine erweiterten Rechte.** Der Orchestrierungs-Agent erhält ausschließlich die kontrollierten Vertragswerkzeuge des internen MCP-Servers (kein Terminal, kein Dateisystem-/Netzwerk-/Git-Zugriff, kein PR-Ablehnen). Ereignisnutzlasten werden im Prompt durchgängig als nicht vertrauenswürdige Daten mit frischem Begrenzungstoken je Batch markiert.
- **Schnittstellen- und Speichergrenzen.** MCP-Werkzeugargumente/-ergebnisse sind auf 1 MiB und JSON-Tiefe 16 begrenzt, mutierende Aufrufe sind über `requestId` idempotent, Rohpayloads werden auf 256 KiB mit Original-SHA-256 gekappt, und Prompts/Zwischenprompts sind auf 64 KiB UTF-8 begrenzt. Die verbindliche Tabelle steht unter [Betrieb, Grenzen und Aufbewahrung](../projekte/orchestrierung-betrieb.md).
- **Retention.** Nach einem kontrollierten Abschluss entfernt die Anwendung das nicht mehr benötigte Session-Verzeichnis best effort; verwaiste Session-Verzeichnisse werden erst nach 7 Tagen periodisch gelöscht. Auditdaten werden 90 Tage, abgeschlossene Ereignisse/Rohpayloads 30 Tage aufbewahrt. Wiederholungsschutz bleibt über inhaltsfreie Marker ohne Payload erhalten.

## Devin ACP als Orchestrierungs-Plugin

Neben der versionsfest zertifizierten GitHub Copilot CLI ist die lokale Devin CLI im ACP-Modus das zweite zertifizierte Orchestrierungs-Plugin (`devin-acp`, Anzeigename „Devin ACP"). Die Auswahl erfolgt in den Einstellungen unter **Automatisierung → Aufgaben ausführen → Verarbeitungsmodus → Smarte Orchestrierung** im selben Plugin-Auswahlfeld. Das oben beschriebene Betriebsmodell der projektverankerten Orchestrierung (eine langlebige Session je Projekt, durable Aufnahme, Batch-Disziplin, harte Modusgrenzen) gilt unverändert — die Devin-Beziehung nutzt dasselbe pluginneutrale Fundament und denselben internen MCP-Vertragsserver.

### Abgrenzung zur interaktiven Devin-Nutzung

Das bestehende Devin-Plugin für die interaktive Aufgabenbearbeitung (Konsole/ACP in der Aufgabenansicht, siehe [Devin-Plugin](devin-plugin/index.md)) bleibt unverändert und unabhängig: Es startet Devin im Aufgaben-Arbeitsverzeichnis mit der normalen Benutzerumgebung und den anwendergesetzten Parametern — dort sind auch interaktive Berechtigungsfreigaben oder andere Modi möglich. Die **Orchestrierungs**-Session ist dagegen eine streng isolierte, nicht-interaktive Sonderform mit eigenem kontrolliertem Profil und eigenen, unten beschriebenen Sicherheitsgrenzen. Beide Pfade teilen weder Profil noch Konfiguration noch Session.

### Kompatibilitätsbasierte statt versionsfester Zertifizierung

Devin wird **nicht** versionsfest zertifiziert — es gibt kein Versions-Pinning und kein Versionslabel in der Auswahlliste. Stattdessen prüft eine **Aktivierungsprobe** beim Speichern der smarten Aktivierung die tatsächlich installierte CLI anhand deterministischer Verhaltensprüfpunkte (`DevinOrchestrationCertifier.CertifyActivationAsync`):

1. shim-freie native `devin.exe` (MZ-Nachweis, Eindeutigkeit). Ein in `Softwareschmiede.Devin.ExecutablePath` konfigurierter Kommandoname ohne Verzeichnisangabe wie `devin` oder `devin.exe` wird dabei über den `PATH` zur nativen Executable aufgelöst; vollständige Pfade behalten ihre bisherige Vorrangsemantik, Shim-Kandidaten werden verworfen und mehrdeutige native Treffer schlagen fail-closed fehl,
2. lesbare, gültige Benutzeranmeldung (`windsurf_api_key` aus `%APPDATA%\devin\credentials.toml`),
3. Koexistenzprüfung der kontrollierten Konfiguration inklusive geheimnisfreier Inventarisierung benutzerbezogener MCP-/Skill-Konfiguration — fail-closed nur bei Namenskollision mit dem internen `softwareschmiede`-Namensraum, niemals wegen reiner Präsenz,
4. wirksamer Berechtigungsmodus `smart`,
5. hartes Gate `mcp-contract-tool-call-noninteractive`: genau ein fester Probe-Prompt muss serverseitig beobachtbar genau einen autorisierten Vertragswerkzeug-Aufruf ohne Permission Request auslösen,
6. hartes Gate `mcp-contract-toolset-conformant`: erst nach Abschluss des Probe-Prompt-Turns werden die Vertragsnachweise ausgewertet. Erforderlich sind ein beobachteter autorisierter `tools/call` von `list_project_events` mit prompt-konformen Argumenten (fehlende Argumente oder leeres JSON-Objekt) sowie eine erfolgreiche certifier-eigene Host-Wire-Probe der wirksamen Serveroberfläche. Eine CLI-seitige `tools/list`-Enumeration ist dagegen **nicht** mehr erforderlich.

Damit sind die realen Handshake-Formen der Devin CLI gleichermaßen zulässig: die moderne Discover-only-Form (`server/discover` beim Sessionaufbau, direkter `tools/call` im Probe-Turn), ein klassischer früher `initialize`/`tools/list`-Handshake und die Lazy-Form, bei der `tools/list` erst beim ersten Werkzeuggebrauch gesendet wird. Maßgeblich ist nicht mehr die Transport-Enumeration durch die CLI, sondern der nicht-interaktive, prompt-konforme Vertragsaufruf plus der separat auf Wire-Ebene geprüfte Nachweis der Kontrollserveroberfläche.

Die Host-Wire-Probe sendet nach dem Probe-Prompt-Turn selbst einen autorisierten JSON-RPC-`tools/list`-Request mit der Request-ID `certifier-host-probe` und dem Marker `X-Softwareschmiede-Probe-Origin: certifier-host` an den injizierten Kontrollserver. Die Antwort wird vor jeder Mengenprüfung fail-closed als vollständige JSON-RPC-`tools/list`-Hülle validiert (`jsonrpc=2.0`, korrespondierende ID, kein `error`, `result.tools[]` mit wohlgeformten Namen); erst danach muss die clientseitig deserialisierte Werkzeugnamensmenge exakt der Namensmenge des internen Werkzeugvertrags entsprechen. Der Marker trennt diese Host-Beobachtung von allen CLI-Authentizitätsnachweisen: Host-Proben werden bei den CLI-bezogenen Auswertungen ausgefiltert und können weder Kontakt noch Werkzeugverhalten der CLI vortäuschen. Transport-, Autorisierungs- oder Hüllenfehler sowie fehlende, zusätzliche oder malformed übertragene Werkzeuge lassen den Prüfpunkt fail-closed scheitern.

Die Host-Wire-Probe belegt damit Autorisierung, HTTP-Transport, serverseitige Serialisierung, clientseitige Deserialisierung und die exakte Werkzeugnamensmenge des von der Aktivierungsprobe injizierten Kontrollservers. Sie ist bewusst keine unabhängige Zertifizierung des produktiven MCP-Servers: Certifier und Kontrollserver der Probe verwenden dieselbe Vertragsquelle. Die Korrektheit des produktiven Servers bleibt dem `OrchestrationRealServerCertifier` und den produktiven End-to-End-Kettennachweisen vorbehalten.

Die Probe hat ein hartes Gesamtbudget von 180 Sekunden inklusive genau eines Probe-Modellturns, dedupliziert parallele Aufrufe, cached Erfolge 15 Minuten und Fehlschläge 30 Sekunden und kann über „Probe abbrechen" kontrolliert ohne Ergebnis beendet werden. Eine zusätzliche, nicht produktiv wirksame Release-Zertifizierung (`CertifyReleaseAsync`) vermisst modell-/semantikabhängige Prüfpunkte (Profilmarker, Vertragstoolfolge, blockierte Fremdwerkzeug-Versuche ohne Tool-Effect, keine Berechtigungseskalation).

### Sicherheitsgrenzen der Devin-Orchestrierungssession

- **Ausschließlich Modus `smart`.** Die kontrollierte `config.json` schreibt `permission_mode = smart` mit least-privilege-Deny-Regeln (`read`, `edit`, `grep`, `glob`, `exec`) und exakten `mcp__softwareschmiede__<tool>`-Allow-Einträgen; der Modus wird zusätzlich verbindlich per `session/set_mode` etabliert. Der Modus `bypass` ist ausdrücklich ausgeschlossen und wird in der Orchestrierung niemals verwendet — ebenso wenig wie `dangerous`/`yolo`-Abbildungen.
- **Keine Cloud.** Der Start ist auf `devin acp --process-model in-process` fixiert — ohne `--cloud` und ohne benutzerseitige Freitextparameter.
- **Keine interaktiven Freigaben.** Die Orchestrierungssession ist unbeaufsichtigt; Permission Requests erreichen daher keinen Anwenderdialog. Die Orchestrierungshülle beantwortet jede Anfrage stattdessen hostseitig nach einer festen, geheimnisfreien Regel: Sie wählt bevorzugt eine vom Agenten angebotene `allow_once`-/`allowOnce`-Option, sonst eine andere maschinell erkennbare `allow*`-Option; liegt keine solche Option vor, antwortet sie mit `cancelled`. Die Entscheidung wird einzeln je Request getroffen (keine dauerhafte Freigabe), geheimnisfrei gezählt und als hostgenerierter Verlaufseintrag auditiert. Der Schutz vor fremden/benutzerbezogenen MCP-Servern beruht nicht auf einer interaktiven Ablehnung, sondern auf der kontrollierten Konfiguration: Solche Server werden gar nicht erst in das Orchestrierungsprofil übernommen. Der frühere Foreign-Canary-Evidenzbefund zur ehemals pauschalen Cancelled-Antwort ist daher nicht als Freigabe einer Fremdwerkzeugklasse zu lesen.
- **Nur der interne Vertragsserver.** Die kontrollierte `mcp_config.json` enthält genau einen internen Remote-MCP-Server mit einer reinen `${SWS_ORCHESTRATION_MCP_TOKEN}`-Authorization-Referenz — kein Tokenmaterial in Dateien. Benutzerbezogene MCP-Server, Skills, Regeln und sonstige Konfiguration werden nicht in das kontrollierte Profil übernommen; sie bleiben im Benutzerprofil unverändert bestehen und werden lediglich geheimnisfrei inventarisiert. Einzige bewusste Ausnahme ist wiederum der deklarierte Skill `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events`, den die Brücke als Snapshot nach `<sessionroot>\home\AppData\Roaming\devin\skills\softwareschmiede-scm-events\` kopiert.
- **Token- und Secret-Grenzen.** Das sessiongebundene MCP-Bearer-Token existiert nur in der kontrollierten Kindprozess-Umgebung und wird bei Sessionende, Startfehler und Pluginwechsel widerrufen (Wiederverwendung → HTTP 401). Der Devin-API-Schlüssel wird ausschließlich im Speicher beim `initialize`-Handshake als `_meta.api_key` (Auth-Methode `devin-browser`) übergeben — niemals in Prozessargumenten, Umgebungsvariablen oder Profildateien. Beide Secrets sind für die Sessionlebensdauer in der zentralen Redaction registriert; Reports, Gate-Gründe, Transkripte und Diagnosetexte laufen durch den `OrchestrationSecretRedactor`.
- **Kontrollierter Neuaufbau als verbindlicher Recovery-Pfad.** `session/load` ist nur eine optionale Optimierung; jeder Load-Fehlschlag oder Executable-Fingerprint-Mismatch (z. B. nach einem CLI-Update) führt fail-closed zum kontrollierten Neuaufbau mit Wiederherstellungs-Prompt — niemals stilles Weiterarbeiten mit einer möglicherweise inkompatiblen Historie.
- **AGENTS.md als Regelträger.** Das kontrollierte Profil enthält eine anwendungsverwaltete `AGENTS.md` mit Systemprompt, eindeutigem Profilmarker, Prompt-Injection-Schutz für unvertrauenswürdige Ereignistexte und ausdrücklichem Verbot lokaler, fremder/benutzerbezogener sowie nicht-vertraglicher Werkzeuge.
