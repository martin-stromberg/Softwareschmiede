# Unabhängiger Usability-Review — Schritt 2 (Server-Ereignisbereitstellung)

Prüfperspektive: Administrator der Server-Administration **ohne Interna-Kenntnis**.
Geprüft am realen Markup bzw. den Endpunkt-Handlern (kein Build, keine Ausführung):

- `server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs`
- `server/Softwareschmiede.StatusServer/Pages/PageShell.cs`
- `server/Softwareschmiede.StatusServer/Endpoints/AdminEndpoints.cs`
- `server/Softwareschmiede.StatusServer/Endpoints/StatusMessages.cs`
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs`
- `server/Softwareschmiede.StatusServer/Security/RelayTokenService.cs`

## Zusammenfassung

Die neue Fehlersicht `/admin/events/errors` und die geänderte Token-Verwaltung sind
**solide und in die bestehende Admin-UI konsequent eingebettet**: Navigation vorhanden,
deutsche Sprache durchgehend (Konvention der bestehenden Admin-UI ist Deutsch), Zeitstempel
lesbar formatiert (`dd.MM.yyyy HH:mm[:ss]`, UTC explizit ausgewiesen), Post/Redirect/Get und
JS-freie Bestätigungsseiten folgen den bestehenden Bedienmustern, keine toten Links/Buttons
gefunden (deaktivierte Buttons sind das etablierte Muster, z. B. bei widerrufenen Tokens).

Es gibt **vier Befunde**, keiner davon blockierend:

---

## Befund 1 (mittel): Consumer-Art-Wahl bei Neuanlage ist erzwungen, aber die Erklärung hilft nicht bei der Entscheidung

`AdminPagesComposer.AppendTokenCreateForm` (Z. 696–699) erklärt:

> „**Klassische Überwachung** erhält den klassischen Strom der Remote-Übersicht,
> **Smarte Orchestrierung** die Aufträge der smarten Orchestrierung."

Das ist eine **zirkuläre Definition**: Der Begriff wird mit sich selbst erklärt. Ein
Administrator, der nicht weiß, was „smarte Orchestrierung" ist, kann hieraus **nicht
ableiten, welche Art für seine Instanz die richtige ist** — genau die Entscheidung, die
das Formular jetzt zwingend verlangt. Die konkret hilfreiche Orientierung existiert zwar
in der README („für die bestehende App **Klassische Überwachung** wählen"), aber nicht an
der Stelle, an der die Entscheidung fällt. Ein Hinweis der Art „Wählen Sie im Zweifel /
für bestehende Instanzen Klassische Überwachung; Smarte Orchestrierung nur, wenn die
Instanz im smarten Verarbeitungsmodus betrieben wird" fehlt in der UI.

Positiv: Die Wahl ist wirklich erzwungen — keine Vorauswahl, leere Platzhalteroption
(„— bitte ausdrücklich wählen —"), serverseitige Ablehnung mit klarer Fehlermeldung
und Formular-Vorbelegung bei Fehler (`AdminEndpoints.PostToken`, Z. 229–243). Kein
verwirrender stiller Default.

## Befund 2 (mittel): Irreführender Einleitungstext der Fehlersicht — Fehler verschwinden nicht bei Ursachenbehebung

Der Seiten-Untertitel (`RenderEventErrorStates`, Z. 398–401) behauptet:

> „Diese Zustände verschwinden niemals lautlos — sie bleiben hier sichtbar,
> **bis die Ursache behoben ist**."

Tatsächlich werden endgültig fehlgeschlagene Aufträge **niemals erneut verarbeitet und
unabhängig von der Ursachenbehebung erst nach 30 Tagen** aus der Aufbewahrung gelöscht
(`ScmWorkOrderStore.TerminalRetention = 30 Tage`, Z. 20; Bereinigung Z. 508–525). Ein
Administrator, der die Ursache behebt und die Seite erneut aufruft, sieht die Einträge
weiterhin und wird vermutlich annehmen, die Ursache sei **nicht** behoben — ein
erfundener Fehlerzustand aus Anwendersicht. Zudem gibt es keinerlei Aktion auf der Seite
(kein Zurücksetzen/Als-erledigt-Markieren), sodass der Administrator dem Eintrag
hilflos gegenübersteht. Mindestens der Text sollte die 30-Tage-Aufbewahrung ehrlich
benennen und klären, dass verpasste Ereignisse über die Nachrüstung (Backfill) in
**neuen** Aufträgen erneut zugestellt werden — nicht über die hier gelisteten.

## Befund 3 (klein): Warn- und Erklärtexte der Umhängung sind jargon-dicht

Die Bestätigungsseite der Consumer-Art-Änderung (`RenderTokenConsumerKindConfirm`,
Z. 345–350) verwendet für Laien schwer verdauliche Begriffe: „fail-closed",
„Stream-Zuordnung", „die Instanz muss ihre **Deklaration** zur neuen Art passend
einstellen", „nachgerüstet — niemals historische". Die Kernbotschaft (Achtung, danach
funktioniert die bisherige Anbindung nicht mehr, und die App muss passend umgestellt
werden) geht im Jargon unter — ausgerechnet bei der Aktion, die durch die Warnung
geschützt werden soll. Die **Pflichtbestätigung selbst ist wirksam umgesetzt**:
Checkbox mit `required` clientseitig **und** serverseitige Prüfung mit Kontext-
Neurendering bei fehlender Bestätigung (`AdminEndpoints.PostTokenConsumerKind`,
Z. 278–284) — nicht umgänglich-flüchtig, aber auch nicht übermäßig nervig (Checkbox
statt Abtippen). Zusätzlich wird die neue Art erneut ausdrücklich gewählt
(kein versteckter Default). Das Bedienmuster entspricht exakt dem etablierten
Token-Widerruf.

## Befund 4 (klein): Erfolgsmeldung auch bei Schein-Umhängung auf dieselbe Art

Wählt der Administrator auf der Umhängungs-Seite die **bereits aktuelle** Consumer-Art,
ist die Änderung fachlich ein No-Op (`RelayTokenService.ChangeConsumerKindAsync`,
Z. 135–136 gibt `true` zurück ohne Änderung), die Erfolgsmeldung behauptet aber
„Die Consumer-Art des Tokens wurde geändert — die Stream-Zuordnung gilt sofort."
(`StatusMessages.TokenConsumerKindChanged`). Marginal irritierend; wünschenswert wäre
entweder ein Hinweis „die gewählte Art ist bereits aktiv" oder die Ausblendung der
aktuellen Art im Select.

---

## Positiv festgestellt (keine Befunde)

- **Navigation:** Die neue Seite ist im Administrations-Dropdown der Shell verlinkt
  („Ereignis-Fehler", `PageShell.cs` Z. 448) — ohne Log-Lektüre oder URL-Kenntnis auffindbar.
- **Fehlersicht-Inhalte:** Klartext statt reiner Maschinencodes — Repository als
  `owner/name`, Ereignis als lesbare Kombination (z. B. „issues.opened Issue #123";
  die technischen Ereignisschlüssel sind trotz englischer Herkunft selbsterklärend),
  Verweis auf HTTP-401-Bedeutung und die Nicht-Wiederholung durch GitHub in verständlichem
  Deutsch erklärt (Z. 417–420), inkl. konkreter Handlungsanweisung (Secret korrigieren).
  Zähler-Pillen und Kennzahlen-Chips geben schnellen Überblick; Leerzustand positiv
  formuliert („keine Fehlerzustände").
- **Zeitstempel:** einheitlich `dd.MM.yyyy HH:mm[:ss]`, UTC jeweils im Spaltentitel
  bzw. Pill-Text ausgewiesen.
- **Sprachkonsistenz:** durchgehend Deutsch, konsistent mit der bestehenden Admin-UI
  (Benutzer-/Tokenverwaltung). Terminologie („Consumer-Art", „Klassische Überwachung",
  „Smarte Orchestrierung") ist über Token-Tabelle, Anlegeformular und Umhängeseite
  einheitlich. Kein ungewollter de/en-Mix in den neuen Texten.
- **Bedienmuster:** Bestätigungsseiten (GET → POST) mit Abbrechen-Link, Danger-Card,
  Pflicht-Checkbox — identisch zum bestehenden Widerruf-/Löschmuster. Keine toten
  Links oder Buttons gefunden; widerrufene Tokens zeigen konsistent deaktivierte Buttons.
- **Sicherheit der Meldungen:** Redirect-Meldungen über feste Schlüssel statt Freitext
  (`StatusMessages`), Antiforgery auf allen POST-Endpunkten.
