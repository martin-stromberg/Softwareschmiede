# Usability-Review Schritt 5 — Projektzuordnung

Reviewer-Sicht: nicht-technischer Anwender (App) bzw. Administrator (Server) bzw. Agent (MCP).
Geprüfter Stand: Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`, HEAD `e4916c00`.

Schweregrade: **hoch** = Anwender handelt falsch oder gar nicht; **mittel** = Anwender braucht
zusätzliche Hilfe oder Rückfragen; **niedrig** = Stil/Konsistenz.

---

## Befunde

### 1. Statuszeile „Nicht zugeordnete Ereignisse" nennt keine Konsequenz — mittel

`SettingsViewModel.cs` (~Z. 640): Die Zeile lautet
„Nicht zugeordnete Ereignisse — erkannt seit {Datum}: …". Ein nicht-technischer Anwender erfährt
weder, was „zugeordnet" bedeutet (Repository ↔ Projekt), noch — entscheidend — dass diese
Ereignisse **nicht verarbeitet werden** (keine Aufgabe, keine KI-Ausführung). Ohne diese
Konsequenz wirkt die Zeile wie eine reine Information, nicht wie ein handlungsbedürftiger Fehler.

**Formulierungsvorschlag:** Der Kopfzeile eine feste Einordnung voranstellen, z. B.:
„Diese Ereignisse werden nicht verarbeitet, weil ihr Repository keinem Projekt zugeordnet ist:" —
alternativ die Detailzeilen zwingend mit der Konsequenz beginnen lassen.

### 2. Kein benannter Einstiegspunkt für die Zuordnung — hoch

`SmartOrchestrationIngestionService.cs` Z. 115: „Ordnen Sie das Repository auf der zuständigen
Instanz genau einem Projekt zu." Der Anwender erfährt nicht, **wo** er das tut. Der tatsächliche
Weg in der App ist: Projekt öffnen → Ribbon-Gruppe „Repository" → Schaltfläche zum Zuordnen
(`ProjectDetailView.xaml` Z. 66–73, `AssignRepositoryCommand`). Nur die Konfliktmeldung (Z. 127)
nennt wenigstens „Projektverwaltung".

**Formulierungsvorschlag:** „Öffnen Sie das Projekt, zu dem das Repository gehört, und ordnen Sie
das Repository dort im Abschnitt ‚Repository' zu. Danach wird das Ereignis automatisch erneut
zugestellt."

### 3. „Zuständige Instanz" ist Mehrinstanzen-Jargon — mittel

Mehrere Meldungen (Z. 94, 115) sprechen von der „zuständigen Instanz". Auf der weit überwiegenden
Einzelplatz-Installation ist der Begriff nicht auflösbar — der Anwender kennt keine „Instanzen",
er kennt „diese App auf diesem Rechner". In der Einstellungs-Doku (`ablauf-anwender.md`) wird der
Begriff nur im Server-/Token-Kontext eingeführt, nicht als Anwenderkonzept.

**Formulierungsvorschlag:** Bei Einzelinstanz-Betrachtung neutral formulieren: „… auf dieser
Installation" bzw. den Instanz-Hinweis optionalisieren: „(bei mehreren Installationen: auf der
Installation, die das Projekt verwaltet)".

### 4. Plugin-Meldung nennt technischen Prefix statt Klarnamen und unmögliche Aktion — mittel

Z. 94: „… weil das SCM-Plugin '{ProviderPrefix}' auf dieser Instanz nicht verfügbar ist.
Installieren oder aktivieren Sie das passende Plugin …". Zwei Probleme: (a) `ProviderPrefix` ist
ein technischer Schlüssel (z. B. `github`), nicht der Anzeigename, den der Anwender in der
Plugin-Verwaltung sieht; (b) „installieren" ist für gebündelte SCM-Plugins kein realer Weg —
real ist nur „aktivieren" bzw. „einrichten". Der Anwender sucht sonst nach einer
Installationsmöglichkeit, die es nicht gibt.

**Formulierungsvorschlag:** Anzeigenamen auflösen und auf die reale Aktion verweisen:
„… weil das Plugin ‚GitHub' nicht aktiviert ist. Aktivieren und richten Sie es unter
Einstellungen → Plugins ein."

### 5. Verifikationswiderspruch ohne Handlungsanleitung — mittel

Z. 151–153: „… die Verifikation widerspricht jedoch der Ereignisidentität. Prüfen Sie die
Repository-Zuordnung." Was bedeutet „prüfen" konkret? Der Anwender weiß nicht, wonach er suchen
soll (falsche URL? umbenanntes Repository? falsches Projekt?) und wo.

**Formulierungsvorschlag:** Mindestens die Prüfrichtung benennen: „Prüfen Sie, ob die im Projekt
hinterlegte Repository-Adresse noch zum Repository passt (z. B. nach einer Umbenennung auf
GitHub), und ordnen Sie es ggf. erneut zu."

### 6. Gesundung hängt an der erneuten Zustellung desselben Ereignisses — der Weg dahin ist unsichtbar — mittel

Die ereignisscharfe Löschung (`ClearAssignmentProblem`, nur in `SmartOrchestrationIngestionService`
Z. 156 aufgerufen) greift ausschließlich, wenn **dasselbe** Ereignis erneut erfolgreich eingelesen
wird. Das ist konsistent zum Schritt-4-Muster „Löschung nach Gesundung" — aber: Endet der Auftrag
serverseitig terminal `Failed`, erfolgt keine erneute Zustellung mehr; die Gesundung hängt dann am
**Admin-Requeue in der Server-Administration**. Diese Kette (App-Meldung → Ursache in der App
beheben → Auftrag in der Server-Administration erneut freigeben) wird dem Anwender nirgends
erklärt — weder in der Statuszeile noch in der Anwenderhilfe. Er behbt die Zuordnung, die Meldung
bleibt stehen und das Ereignis wird trotzdem nie verarbeitet.

**Formulierungsvorschlag:** In den Meldungen bzw. der Hilfe ergänzen: „Nach der Behebung wird das
Ereignis automatisch erneut zugestellt; war die maximale Versuchszahl bereits erreicht, muss der
Auftrag zusätzlich in der Server-Administration (Ereignis-Fehler) erneut freigegeben werden."

### 7. Server-Diagnose benennt das Zuordnungsproblem nur indirekt — mittel

`ScmWorkOrderStore.cs` Z. 438: „Mindestens eine reservierende Instanz hat den Auftrag als nicht
anwendbar freigegeben; nächste Prüfstelle sind Projektzuordnung und Smart-Orchestrierungs-
Aktivierung der zuständigen Instanz." Der Administrator erkennt zwar eine Prüfstelle, aber nicht
eindeutig, **dass** dies ein Zuordnungs-/Zuständigkeitsproblem war: „als nicht anwendbar
freigegeben" ist Vertragsjargon (Nichtzuständigkeitsmeldung), der nur Eingeweihten geläufig ist.
Zudem ist die hauptsächliche Ursache (kein Projekt hat das Repository zugeordnet / keine Instanz
aktiv) erst hinter dem Nebensatz „Mindestens eine …" versteckt.

**Formulierungsvorschlag:** „Keine Instanz hat sich für diesen Auftrag zuständig erklärt und ihn
wieder freigegeben. Typische Ursachen: Das Repository ist in keinem Projekt der empfangenden
Installationen zugeordnet, oder die smarte Orchestrierung ist auf der zuständigen Installation
nicht aktiv. Beheben Sie die Zuordnung/Aktivierung und geben Sie den Auftrag anschließend erneut
frei." — Damit wird zugleich die Brücke zum vorhandenen, guten Requeue-Hinweis geschlagen.

### 8. Requeue-Erklärung in der Administration: gut, aber Folge des erneuten Loops unausgesprochen — niedrig

`AdminPagesComposer.cs` Z. 448–456: Der Erläuterungstext („Nach der Ursachenbehebung geben Sie den
Auftrag mit ‚Erneut freigeben' wieder in die Verarbeitung") ist vorbildlich konkret, inklusive
Abgrenzung zu „Quittieren". Kleinliche Lücke: Der Tooltip sagt „gibt den Auftrag **sofort** wieder
in die Verarbeitung" — dass ein Requeue ohne Ursachenbehebung nach erneuten Maximalversuchen
wieder in derselben Liste landet, ergibt sich zwar implizit aus „nach der Ursachenbehebung",
könnte aber für ungeduldige Administratoren explizit sein. Kein Änderungszwang.

### 9. PLUGIN_CONFIGURATION-Fehler: Kette verständlich, aber keine Handlungsanweisung — mittel

`IOrchestrationExecutionGateway.cs` (~Z. 107–114): „Keine ausführbare Entwicklungs-CLI
konfiguriert. Die Kette Aufgaben-Plugin → Projekt-Default → globaler Default → Standard-CLI
enthält kein installiertes und aktiviertes Plugin. Ignorierte Zuordnungen: …". Für den Agenten
ist die Kette nachvollziehbar (positiv: `retryable: false`, eigener Code statt irreführendem
`ALREADY_ACTIVE`). Aber weder Agent noch Anwender erfahren, **was zu tun ist**: kein Hinweis auf
„Einstellungen → Plugins aktivieren/installieren" oder „Plugin-Zuordnung der Aufgabe ändern".
Der Agent weiß nicht, dass er den Anwender informieren soll — ein schweigsamer Abbruch der
Orchestrierung ist die Folge.

**Formulierungsvorschlag:** Anhängen: „Starten Sie die Aufgabe nicht erneut, sondern weisen Sie
den Anwender darauf hin, in den Einstellungen der Softwareschmiede-App eines der genannten
Plugins zu installieren und zu aktivieren oder die Plugin-Zuordnung der Aufgabe zu korrigieren."

### 10. „Ignorierte Zuordnungen: keine konfigurierte Zuordnung" ist selbstwidersprüchlich — niedrig

Z. 104–106: Wenn `IgnoredPluginPrefixes` leer ist, lautet der Text wörtlich „Ignorierte
Zuordnungen: keine konfigurierte Zuordnung" — ein Oxymoron, das Agenten und Log-Leser irritiert.
Außerdem ist das JSON-Feld `configuredFallbackChain: true` konstant und damit informationslos.

**Formulierungsvorschlag:** Leeren Fall als „es ist überhaupt keine Plugin-Zuordnung konfiguriert"
ausformulieren und das Konstantfeld entweder mit der tatsächlich durchlaufenen Kette füllen oder
streichen.

### 11. Anwenderhilfe nicht nachgezogen — mittel

`docs/help/einstellungen/ablauf-anwender.md` beschreibt im Abschnitt „Laufzeitdiagnose des smarten
Abrufs" (ab Z. 129) ausschließlich die Schritt-3/4-Diagnosen (Ablehnung, Unerreichbarkeit). Die
neue Statuszeile „Nicht zugeordnete Ereignisse" fehlt vollständig — genau dort würde der Anwender
nachlesen, was sie bedeutet, was die Konsequenz ist (Befund 1) und wie die Gesundung abläuft
(Befund 6). Die technische Server-Doku (`status-webseite/ablauf-technisch.md`, `api.md`,
`architektur.md`, `server/README.md`) ist dagegen konsistent nachgezogen.

**Formulierungsvorschlag:** Eigenen Unterabschnitt „Nicht zugeordnete Ereignisse" in
`ablauf-anwender.md` ergänzen: Bedeutung, Konsequenz („wird nicht verarbeitet"), Behebungspfad
über die Projektseite, automatische Gesundung bzw. Hinweis auf die Server-Administration bei
terminal fehlgeschlagenen Aufträgen.

### 12. Sprachliche Kleinigkeiten in der technischen Doku — niedrig

- `architektur.md` Z. 102–104: „gibt die eigene Lease als Nichtzuständigkeitsmeldung endlich
  zählend wieder frei" — das Adverbial „endlich zählend" ist grammatikalisch holprig und auch
  für technische Leser schwer parsbar. Besser: „… wieder frei; die Freigabe zählt dabei als
  Zustellversuch und begrenzt so die Zustellung endlich".
- Terminologie-Mischung in den neuen Texten: „Entwicklungs-CLI", „KI-Plugin", „Plugin-Zuordnung",
  „Consumer-Art" (Administration) vs. „smarte Orchestrierung" (App) — in der
  Server-Diagnose (Befund 7) steht „Smart-Orchestrierungs-Aktivierung", die App selbst nennt den
  Modus „Smarte Orchestrierung". Für den Administrator, der beide Oberflächen bedient, wäre die
  exakte App-Benennung hilfreich.
- Die neuen RELEASE_NOTES-Einträge (en) sind wie ihre Vorgänger einzeilige Riesensätze;
  der Eintrag zur Projektzuordnung ist fachlich korrekt und nennt erfreulicherweise die
  automatische Heilung („clears the event-specific notice automatically") — er verschweigt aber
  wie die UI die Requeue-Abhängigkeit bei terminalen Aufträgen (Befund 6). de/en-Aufteilung
  (Release Notes en, Hilfe/README de) ist konsistent zum Bestand.

---

## Positivbefunde

1. **Musterkonsistenz zu Schritt 4:** Die neue Zeile folgt exakt dem eingeführten Muster
   „{Zustand} — erkannt seit {Datum}" (wie „Verarbeitungsunterbrechung — erkannt seit",
   „Quarantäne seit"), inklusive Lokalisierung der Uhrzeit und Nebeneinander unabhängiger
   Fehlerquellen, ohne dass ein Zustand den anderen verdeckt (`UpdateSmartOrchestrationRuntimeLines`).
2. **Ereignisscharfe, additive Diagnose:** Mehrere Zuordnungsprobleme bleiben nebeneinander
   sichtbar; die kompakte Darstellung kappt bei drei Beispielen und zählt den Rest („… und N
   weitere") — nachvollziehbar statt überflutend (`BuildAssignmentMessage`).
3. **Selbstheilung im Normalfall:** Solange der Auftrag nicht terminal ist, heilt die Meldung
   nach der Zuordnungskorrektur von selbst bei der nächsten Zustellung — ohne Neustart, ohne
   manuelles Quittieren. Das entspricht dem Versprechen „Löschung nach Gesundung" aus Schritt 4.
4. **Konfliktdiagnose vorbildlich konkret:** Die Mehrfachzuordnungs-Meldung (Z. 125–127) benennt
   die Ursache, den Ort („Projektverwaltung") und die konkrete Auflösungshandlung („Zuordnung in
   allen bis auf ein Projekt entfernen") — das ist genau das handlungsleitende Niveau, das den
   anderen Meldungen fehlt.
5. **Server-Administration:** Die Fehlersicht erklärt den terminalen Zustand, die Nicht-Löschung,
   beide Handlungswege (Erneut freigeben / Quittieren) samt Abgrenzung und warnt vor der
   Unwiderruflichkeit mit Pflichtbestätigung — administrativ voll verwertbar aufgebaut.
6. **Fail-closed statt irreführender Erfolg:** `PLUGIN_CONFIGURATION` mit `retryable: false`
   und benannten ignorierten Zuordnungen ist für den Agenten ehrlich und maschinell verwertbar;
   kein stiller Copilot-Fallback, kein falsches `ALREADY_ACTIVE` — die ehrliche
   Fehlerkommunikation der Vorgängerschritte wird konsequent fortgesetzt.
7. **Server-Vertrag ehrlich dokumentiert:** Die geänderte Release-Semantik (Zählung als
   Zustellversuch, terminales Ende) ist in allen vier technischen Dokumenten (`api.md`,
   `ablauf-technisch.md`, `architektur.md`, `server/README.md`) einheitlich und mit der
   Begründung „statt unbegrenzt erneut zugestellt" nachgezogen — Administratoren und
   Integrationsentwickler erfahren die Verhaltensänderung verlässlich.
