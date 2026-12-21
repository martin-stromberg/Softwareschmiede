# Bedrohungsbetrachtung: MCP-Update-Trigger (`/mcp`) — Schritt 2

Gefordert durch AK7 („Absicherung des Triggers + dokumentierte Bedrohungsbetrachtung").
Die Betrachtung legt fest, **wer den Trigger auslösen darf**, und begründet die gewählten
Schutzmaßnahmen. Stand: nach der Konsolidierung der Review-Befunde (K1/W2/W3/M5) und der
Minor-Nachzügler der Re-Review-Iteration (N1/N2).

## 1. Schutzgut und Wirkung des Triggers

Der MCP-Endpunkt `POST /mcp` mit dem Tool `trigger_update` steuert drei eskalierende
Aktionen auf dem internetexponierten produktiven Status-Server:

1. **Prüfung** — harmlos, aber lasterzeugend (GitHub-API-Abrufe, Rate-Limit-Budget).
2. **Download** — Paketbezug aus dem eigenen Release-Kanal (SHA-256-Manifest,
   ZIP-Integrität); belegt Plattenplatz im Update-Workspace.
3. **Installation** — **Code-Austausch und Neustart des produktiven Servers**
   (Downtime, Abbruch laufender `/relay`-SignalR-Verbindungen, neues Anmelde-Cookie).

Die Paketinhalte kontrolliert ein Aufrufer **nicht**: Quelle und Manifest sind
serverseitig fixiert, Integrität wird per SHA-256 gegen das Manifest geprüft. Die
verbleibende Angriffsfläche ist daher nicht Fremdcode, sondern **Kontrolle über
Zeitpunkt, Häufigkeit und Zielversion des Update-/Neustart-Geschehens** sowie
**erzwungene Installation des jeweils neuesten Pre-Releases** (je nach Kanal).

## 2. Bedrohungen

| # | Bedrohung | Auswirkung ohne Gegenmaßnahme |
|---|-----------|-------------------------------|
| T1 | Inhaber eines **Consumer-Relay-Tokens** (flächendeckend auf Anwender-Maschinen in den App-Einstellungen verteilt) löst den Trigger aus | Jeder einzelne überwachte Arbeitsplatz — nicht nur die Administration — kontrolliert Update-Zeitpunkt und Downtime des Produktivservers; ein kompromittiertes oder mutwillig genutztes Client-Token wird zum dauerhaften DoS-/Downtime-Primitiv (Installationsschleifen, erzwungene Neustarts) |
| T2 | Beliebig häufige Installationsauslösungen durch einen legitimen oder kompromittierten Aufrufer | Neustart-Schleifen: Der Server ist faktisch dauerhaft nicht erreichbar; jede Installation startet den Prozess neu, ohne dass der Zähler im Prozessgedächtnis verlöre |
| T3 | Fehlerhafte Automatisierung (Orchestrator-Bug, Retry-Sturm) | Dasselbe Bild wie T2 ohne böse Absicht — die Schutzmaßnahme muss unabhängig vom Authentisierungsgrad greifen |
| T4 | Untrügliche Zuordnung im Schadensfall | Ohne Audit-Spur ist forensisch nicht klärbar, **welches** Token wann welche Aktion mit welchem Ergebnis ausgelöst hat — Voraussetzung für Widerruf/Rotation und für die Abgrenzung Automatisierungsfehler ↔ Angriff |
| T5 | Token-Verlust über den Transportweg | Query-Token landen in Proxy-/Access-Logs; Cookie-Sessions würden den maschinellen Endpunkt ungewollt für interaktive Browser-Wege (CSRF-nahe Aufrufe) öffnen |
| T6 | Abbruch des auslösenden HTTP-Requests mitten im Installationsanlauf | Ein abgebrochener Request darf die einmal angestoßene Installation nicht halb angewendet abbrechen — sonst entsteht genau der inkonsistente Zustand, den der Trigger vermeiden soll |
| T7 | Trigger im nicht konfigurierten Zustand erreichbar | Ein versehentlich oder testweise erreichbarer Endpunkt ohne hinterlegte Betreiberfreigabe darf niemals Aktionen ausführen |

## 3. Maßnahmen und ihre Begründung

### M-A: Dediziertes Admin-Maschinentoken (gegen T1/T5) — K1-Entscheidung

**Festlegung: Nur das dedizierte Admin-Maschinentoken aus der Server-Konfiguration
(`McpAdmin:Token`) berechtigt zum Trigger.** Consumer-Relay-Tokens beliebiger Art
(`Classic`/`SmartOrchestration`) werden an `/mcp` ausnahmslos mit 401 abgelehnt.

Begründung der Abwägung:

- Consumer-Relay-Tokens werden **flächendeckend** an App-Installationen auf
  Anwender-Maschinen ausgegeben und liegen dort in den App-Einstellungen. Ihr
  Kompromittierungsrisiko und ihre Verbreitung sind strukturell höher als die eines
  betreiberseitig gepflegten Konfigurationswerts. Eine Berechtigung, die den
  **Code-Austausch des Servers** erlaubt, darf nicht implizit an diesen
  Verteilungskreis gekoppelt sein.
- Die interaktive Admin-Anmeldung (Cookie/Identity) ist maschinell nicht nutzbar;
  die Referenz für die geforderte administrativ höherwertige Berechtigung ist die
  maschinelle Admin-API `/api/admin/github-apps`. Das Admin-Maschinentoken ist die
  bewusst gewählte, dokumentierte Gleichwertigkeit: Es wird ausschließlich vom
  Betreiber an die Orchestrierungs-Automatisierung vergeben, niemals an
  Consumer-Clients, und ist von der Consumer-Token-Verwaltung (Erzeugung, Widerruf,
  Rotation in `/admin/tokens`) vollständig getrennt.
- **Fail-closed ohne Konfiguration (T7):** Ist `McpAdmin:Token` nicht gesetzt, lehnt
  die Middleware sämtliche Anfragen ab — der Trigger existiert betrieblich erst, wenn
  der Betreiber ihn ausdrücklich freischaltet. Der Serverstart protokolliert den
  deaktivierten Zustand als Warnung; Tokens unter der empfohlenen Mindestlänge
  (32 Zeichen) erzeugen ebenfalls eine Startwarnung.
- Der Vergleich ist konstantzeit (`SecretComparer.FixedTimeEquals`) — kein
  Seitenkanal über die Antwortzeit. Ausschließlich `Authorization: Bearer` wird
  akzeptiert: kein Query-Token (T5), kein Cookie-Weg — die Middleware sitzt vor
  `UseAuthentication` und blendet die interaktive Session aus.

### M-B: Audit-Logging (gegen T4) — W2

Jeder Trigger-Aufruf wird mit protokolliert:

- **Token-Fingerabdruck** (erste 12 Hex-Zeichen des SHA-256 des vorgelegten Tokens) —
  nicht reversibel bei hochwertigen Tokens, aber generationsscharf zuordenbar;
- angeforderte **Parameter** (`install`, `confirmDowntime`) und die zurückgewiesenen
  Kombinationen (z. B. `install` ohne Downtime-Bestätigung);
- das **Ergebnis** je Teilschritt (Prüfung, Download, Installation) inklusive
  Fehlergründen und der Versionsnummern.

Der Klartext des Tokens wird niemals protokolliert. Zusätzlich protokolliert die
`/mcp`-Middleware jede 401-Ablehnung als Security-/Audit-Warnung — mit Grund (`fehlend`
oder `ungueltig`), Remote-IP-Adresse, soweit die Server-Pipeline sie kennt, und bei einem
vorgelegten Token ebenfalls nur dessen Fingerabdruck. Dadurch bleiben fehlerhafte
Orchestrierungs-Konfigurationen und Scan-/Sondierungsversuche forensisch sichtbar; weil
legitime Fehlversuche selten sind, wird bewusst nicht gedrosselt und damit kein einzelner
Fehlversuch unsichtbar.

### M-C: Persistentes Rate-Limit der Installationsauslösungen (gegen T2/T3) — W3

Installations**starts** sind auf höchstens **3 je rollierender Stunde** begrenzt
(`UpdateTriggerRateLimiter`, Konstante `MaxInstallStartsPerHour`). Entscheidend ist
die **persistente** Verzeichnung in der SQLite-Datenbank: Da jede Installation den
Serverprozess neu startet, wäre ein In-Memory-Zähler wirkungslos — der Zähler überlebt
sowohl den installationsbedingten Neustart als auch Neustart-Schleifen. Das Fenster ist
rollierend; Einträge außerhalb der vergangenen Stunde zählen schlicht nicht mehr (kein
kalendergebundener Reset).

Die Härte im Gleichzeitigkeitsfall ist seit der N2-Korrektur Teil der Konstruktion, nicht
nur eine Erwartung: Das Tool reserviert den Installationsplatz **vor** dem
Installationsanlauf, und Zählung plus Einfügung erfolgen in **einer einzigen atomaren
SQLite-Anweisung (`INSERT … SELECT`)**. Jede Reservierung ist eine eigene, eindeutig
schlüsselbelegte Zeile in `ServerSettings`; gleichzeitige Schreiber werden von SQLite
serialisiert und können daher nicht beide denselben vermeintlich freien Platz sehen —
auch dann nicht, wenn sie innerhalb derselben Millisekunde oder in kurz überlappenden
Serverprozessen dieser Verzeichnungsgeneration anlaufen. Zeitstempel der ersten
Rate-Limit-Generation (damals eine kommagetrennte Liste in einem einzelnen
Einstellungsschlüssel) werden weiterhin mitgezählt, damit ein Versionswechsel innerhalb
der laufenden Stunde das Limit nicht aushebelt. Eine etwaige Mischphase mit einem noch
laufenden Prozess der alten, nicht atomaren ersten Generation kann die alte Generation
selbstverständlich nicht nachträglich härten; der reguläre Update-Pfad beendet den alten
Serverprozess jedoch vor dem produktiven Weiterbetrieb.

Die Begrenzung gilt weiterhin ausschließlich für tatsächlich gestartete Installationen:
Meldet das Update-Subsystem eindeutig, dass kein Installationsanlauf gestartet wurde, gibt
das Tool die vorab reservierte Zeile wieder frei. Endet der Anlauf dagegen mit einer
Ausnahme ohne verlässlichen Ergebnisstatus, bleibt die Reservierung bewusst konservativ
bestehen — im Zweifel höchstens eine stündliche Sperre zu viel, niemals eine nicht
gezählte Installation. Prüfung und Download bleiben unbegrenzt, weil sie keinen
Downtime-Effekt haben und das GitHub-Rate-Limit die Prüfung bereits natürlich begrenzt.
Der Grenzwert ist als Obergrenze bewusst knapp gewählt: Mehr als drei Installationen in
einer Stunde ist in keinem legitimen Betriebsszenario erforderlich; die automatisierte
Tagesinstallation (Scheduler) ist davon unberührt, weil sie nicht über den Trigger läuft.

### M-D: Downtime-Pflichtbestätigung (mitbestehende Maßnahme)

Die Installation erfordert `install=true` **und** `confirmDowntime=true`; der
Tool-Vertrag benennt den Neustart ausdrücklich. Das bleibt als zweite Hürde gegen
versehentliche Auslösung bestehen, ersetzt aber keine der übrigen Maßnahmen (ein
Automatisierungsaufrufer kann beide Flags bewusst setzen).

### M-E: Behandlung des Request-Abbruchs bei der Installation (gegen T6) — M5

Prüfung und Download sind an den Request-Cancellation-Token gebunden (harmlos, kein
bleibender Zustand). Der **Installationsanlauf** läuft dagegen bewusst entkoppelt
(`CancellationToken.None`): Bricht der Client die Verbindung ab, nachdem die
Installation angestoßen wurde, darf der Dateiaustausch nicht mittendrin verwaisen —
der einmal begonnene Austausch muss kontrolliert zu Ende laufen, inklusive
protokolliertem Ergebnis. Die Entscheidung ist hiermit dokumentiert; sie ist kein
Versehen, sondern Schutzmaßnahme gegen halb angewendete Updates.

## 4. Verbleibende Restrisiken (bewusst akzeptiert)

- **Inhaber des Admin-Maschinentokens** kann den Server weiterhin in
  Neustart-Schleifen versetzen — allerdings begrenzt das persistente, atomar verzeichnende
  Rate-Limit die Schadenshöhe auf 3 gestartete Installationen je rollierender Stunde.
  Diese Obergrenze gilt seit der N2-Korrektur auch für gleichzeitige Trigger-Aufrufe;
  der Vorbehalt ist nicht mehr die Gleichzeitigkeit, sondern nur die übliche
  Betriebsvoraussetzung einer intakten lokalen SQLite-Datenbank. Der Kreis der
  Token-Inhaber ist auf die betreiberseitige Orchestrierung eingeschränkt.
  Kompromittierung erfordert Zugang zur Server-Konfiguration oder zur
  Orchestrierungs-Infrastruktur — in beiden Fällen lägen ohnehin weitreichendere
  Kontrollmöglichkeiten vor.
- Der Token-Wert steht im Klartext in der Server-Konfiguration (nicht im Repo;
  Berechtigungen der Datei sind Betreiberpflicht). Eine Hash-Speicherung ist nicht
  möglich, weil der konstantzeitige Vergleich den konfigurierten Wert benötigt —
  eine Rotation des Tokens ist eine einzeilige Konfigurationsänderung mit Neustart
  und wird im README beschrieben.
- Erzwungene Installation des **neuesten Pre-Releases** (je nach Kanal) bleibt
  möglich: Der Aufrufer wählt keine Version, aber er entscheidet über den Zeitpunkt.
  Die Produktivvorgabe des Pre-Release-Kanals (siehe `schritt-2-entscheidungen.md`)
  ist eine bewusste Projektentscheidung für die Pilotphase, keine technische
  Notwendigkeit — der Kanal ist in der Admin-UI jederzeit auf `Stable` umstellbar.

## 5. Testbelege

- `McpEndpointRejectsConsumerRelayTokens` — Consumer-Relay-Tokens (beide Arten)
  erhalten 401 am `/mcp`-Endpunkt.
- `McpEndpointServesTriggerUpdateToolOverRealProtocol` — das konfigurierte
  Admin-Maschinentoken erhält Zugang und das Tool `trigger_update` ist über das
  reale MCP-Protokoll bedienbar.
- `McpEndpointRejectsMissingInvalidAndQueryTokens` — fehlende/falsche Tokens und
  Query-Token erhalten 401 mit `WWW-Authenticate: Bearer`; zugleich ist die N1-Audit-Verdrahtung
  belegt (je Ablehnung eine Warnung mit Grund, Remote-IP-Feld und Fingerabdruck statt Token-Klartext).
- `McpEndpointIsFailClosedWithoutConfiguredAdminToken` — ohne `McpAdmin:Token`
  ist der Endpunkt für jede Anfrage fail-closed.
- `McpTriggerUpdateEnforcesInstallRateLimit` — die persistente Begrenzung der
  Installationsauslösungen greift über den realen Endpunkt.
- `UpdateTriggerRateLimiterTests` — Höchstzahl, Freigabe nicht gestarteter Anläufe,
  rollierendes Fenster, Altbestand-Kompatibilität, Persistenz über eine simulierte
  Prozess-Neuinstanz hinweg sowie der N2-Gleichzeitigkeitsfall
  (`ConcurrentReservationsNeverExceedRateLimit`: zwölf parallele Reservierungen über
  unabhängige SQLite-Verbindungen, exakt drei erfolgreich).
