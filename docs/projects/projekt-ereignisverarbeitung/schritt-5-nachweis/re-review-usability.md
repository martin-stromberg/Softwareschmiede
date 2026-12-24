# Usability-Re-Review Schritt 5 — Projektzuordnung (Nachprüfung der Iteration)

Reviewer-Sicht: nicht-technischer Anwender (App) bzw. Administrator (Server) bzw. Agent (MCP).
Geprüfter Stand: Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`, HEAD `1c49dd3a`.
Grundlage: `review-usability.md` (12 Befunde, Stand `e4916c00`). Die Iteration beansprucht
Befunde 1–7 und 9–12 als umgesetzt, Befund 8 bewusst nicht.

---

## Befund-für-Befund-Nachprüfung

### 1. Statuszeile nennt Konsequenz — **umgesetzt**

`SettingsViewModel.cs` Z. 640: Die Zeile lautet jetzt
„Nicht zugeordnete Ereignisse — erkannt seit {Datum}. **Diese Ereignisse werden nicht verarbeitet
(es entsteht keine Aufgabe und keine KI-Ausführung), solange die Zuordnung fehlt**: …".
Konsequenz und Bedingtheit sind eindeutig benannt, bevor die Detailzeilen folgen. Erfüllt den
Formulierungsvorschlag vollständig.

### 2. Benannter Einstiegspunkt — **umgesetzt, mit kleiner Restungenauigkeit**

`SmartOrchestrationIngestionService.cs` Z. 153–154: „Öffnen Sie das Projekt, zu dem das Repository
gehört, und ordnen Sie das Repository dort im Abschnitt ‚Repository' zu." — Abgleich mit der realen
UI (`ProjectDetailView.xaml` Z. 66–84): Die Ribbon-Gruppe heißt tatsächlich **„Repository"**, der
Pfad Projekt öffnen → Gruppe „Repository" stimmt also. Kleinigkeit: Die auslösende Schaltfläche
heißt **„Zuweisen"** — sie wird nicht benannt. Da die Gruppe nur vier Schaltflächen enthält und
„Zuweisen" die erste ist, ist der Weg auffindbar; „Abschnitt" statt „Ribbon-Gruppe" bzw. das
fehlende Benennen der Schaltfläche ist eine Restungenauigkeit auf niedrigem Niveau.

### 3. Mehrinstanzen-Jargon — **umgesetzt**

Die Meldungen sprechen jetzt von „auf dieser Installation"; der Instanz-Hinweis ist als
optionale Klammer ausgelagert: „(Bei mehreren Installationen: auf der Installation, die das
Projekt verwaltet.)" (`MultiInstanceHint`, Z. 67). Entspricht exakt dem Formulierungsvorschlag.
**Aber:** siehe Neubefund N1 — in den Plugin-Meldungen ist die Klammer ein logischer
Fehlgriff (dangling reference).

### 4. Plugin-Anzeigename und reale Aktion — **umgesetzt**

Z. 100–130: Die Auflösung ist jetzt aktivierungsbewusst (installiert-aber-deaktiviert wird von
nicht-vorhanden unterschieden) und die Meldung nennt `installedPlugin.PluginName` — den
Anzeigenamen, nicht mehr den technischen Prefix. Die Handlungsanweisung lautet „Aktivieren und
richten Sie es unter Einstellungen → Plugins ein." — das unmögliche „Installieren" gebündelter
Plugins ist entfernt. Der nur noch im Nicht-vorhanden-Fall verbleibende Prefix ist dort korrekt,
weil es keinen Anzeigenamen gibt. Vollständig erfüllt.

### 5. Verifikations-Handlungsanleitung — **umgesetzt**

Z. 190–192: „Prüfen Sie in der Projektverwaltung, ob die im Projekt hinterlegte Repository-Adresse
noch zum Repository passt (z. B. nach einer Umbenennung beim SCM-Anbieter), und ordnen Sie es
gegebenenfalls erneut zu." — Prüfrichtung, typischer Anlass (Umbenennung) und Ort sind benannt,
fast wörtlich wie vorgeschlagen. Erfüllt.

### 6. Requeue-Kette sichtbar — **umgesetzt**

Der `HealingHint` (Z. 60–62) hängt jetzt an **allen** Zuordnungsdiagnosen: „Nach der Behebung wird
das Ereignis automatisch erneut zugestellt; war die maximale Versuchszahl bereits erreicht, muss
der Auftrag zusätzlich in der Server-Administration (Ereignis-Fehler) erneut freigegeben werden."
Zusätzlich erklärt der neue Hilfeabschnitt die Kette in Anwendersprache inklusive Deutungsbrücke
(„Meldungen, die nach Ihrer Korrektur stehen bleiben, sind daher fast immer ein Zeichen für diesen
zweiten, serverseitigen Schritt"). Erfüllt. **Einschränkung:** siehe Neubefund N2 — das Versprechen
„automatisch erneut zugestellt" verschweigt die serverseitige Owner-Backoff-Verzögerung, und
Neubefund N3 — der Hinweis wird pro Ereignis wiederholt.

### 7. Server-Diagnose — **umgesetzt**

`ScmWorkOrderStore.cs` Z. 503–507: „Keine Instanz hat sich für diesen Auftrag zuständig erklärt;
reservierende Instanzen haben ihn wieder freigegeben. Typische Ursachen: Das Repository ist auf
keiner empfangenden Installation einem aktiven Projekt zugeordnet, oder die zuständige Installation
verarbeitet diesen Ereignisstrom nicht (deaktivierte Überwachung bzw. smarte Orchestrierung) oder
ist vorübergehend nicht erreichbar. Beheben Sie die Zuordnung bzw. Aktivierung und geben Sie den
Auftrag anschließend erneut frei." — Hauptsache voran, Vertragsjargon („als nicht anwendbar
freigegeben") vermieden, Brücke zum Requeue geschlagen. Zusätzlich sogar die Erreichbarkeits-Ursache
benannt. Übererfüllt. Positiv: Die Diagnose wird bewusst erst beim terminalen Übergang geschrieben,
damit sie keine konkretere frühere Verarbeitungsfehler-Ursache überlagert — das ist diagnostisch
sauber begründet im Kommentar.

### 8. Requeue-Tooltip — **bewusst nicht umgesetzt, akzeptabel**

Niedrigbefund ohne Änderungszwang; die implizite Ableitung aus „nach der Ursachenbehebung" bleibt
vertretbar. Kein Einwand.

### 9. PLUGIN_CONFIGURATION-Handlungsanweisung — **umgesetzt**

`IOrchestrationExecutionGateway.cs` Z. 110–116: „Starten Sie die Aufgabe nicht erneut, sondern
weisen Sie den Anwender darauf hin, in den Einstellungen der Softwareschmiede-App eines der
genannten Plugins zu aktivieren bzw. einzurichten oder die Plugin-Zuordnung der Aufgabe zu
korrigieren." — Agentenleitung inklusive ausdrücklichem Restart-Verbot, genau wie vorgeschlagen.
Auch `PluginSelectionService.cs` Z. 96–99 (strikt gewählte CLI) trägt jetzt die
Anwender-Hinweisung. Erfüllt.

### 10. Oxymoron und Konstantfeld — **umgesetzt**

Leerer Fall jetzt: „Es ist überhaupt keine Plugin-Zuordnung konfiguriert." statt „Ignorierte
Zuordnungen: keine konfigurierte Zuordnung" (Z. 107–109); nicht-leerer Fall: „Ignorierte, nicht
ausführbare Zuordnungen: …". Das konstante JSON-Feld `configuredFallbackChain` ist aus
`PluginConfigurationErrorResult` entfernt (`OrchestrationMcpToolService.cs` Z. 1093–1098), das
verbliebene `ignoredPluginPrefixes` ist variabel und informativ. Konsistenz der technischen Doku:
`architektur.md`, `business-rules.md`, `ablauf-technisch.md`, `api.md`, `server/README.md` enthalten
keine Referenz auf das Feld (es war dort nie dokumentiert). **Einziger Wermutstropfen:** Das
iterationsinterne `review.md` (Z. 60) beschreibt den MCP-Fehler noch **mit** `configuredFallbackChain`
— als Arbeitsdokument vernachlässigbar, als Bestandsdokumentation minimal inkonsistent (niedrig).

### 11. Anwenderhilfe — **umgesetzt, vollständig**

`ablauf-anwender.md` neuer Unterabschnitt „Nicht zugeordnete Ereignisse" (Z. 138–150): Bedeutung,
**fett hervorgehobene Konsequenz** („Diese Ereignisse werden nicht verarbeitet — es entsteht weder
eine Aufgabe noch eine KI-Ausführung"), ausdrückliche Einordnung als handlungsbedürftiger Zustand,
vier typische Ursachen mit jeweils konkretem Behebungspfad (Projektseite/Abschnitt „Repository",
Einstellungen → Plugins, Konfliktauflösung, veraltete Adresse), Mehrinstanzen-Klammer, und ein
vollständiger Gesundungsabsatz inklusive terminalem Sonderweg über Server-Administration/„Erneut
freigeben" samt Deutungshilfe für stehenbleibende Meldungen. Alle vier geforderten Elemente
(Bedeutung, Konsequenz, Behebungspfad, Requeue-Hinweis) vorhanden. Übererfüllt.

### 12. Sprachliche Kleinigkeiten — **umgesetzt**

- `architektur.md` Z. 102–106: „endlich zählend" ist ersetzt durch „die Freigabe zählt als
  Zustellversuch und begrenzt die Zustellung endlich" — grammatikalisch sauber.
- Die Server-Diagnose nennt jetzt die App-Benennung: „deaktivierte Überwachung bzw. smarte
  Orchestrierung" — beide Oberflächenbegriffe des Administrators abgedeckt.
- Die RELEASE_NOTES-Einträge (en) sind überarbeitet: Der Projektzuordnungs-Eintrag nennt jetzt
  Konsequenz, Einstiegspunkt und — entscheidend — „the required requeue step in the server
  administration" für terminale Aufträge. Der zweite Eintrag beschreibt faire/endliche Zählung
  inklusive Lease-Verlust-Zählung und Owner-Backoff korrekt und vollständig.
- de/en-Aufteilung konsistent: Release Notes en, Hilfe/README de — entspricht dem Bestand.

---

## Neue Befunde der Iteration

### N1. Mehrinstanzen-Klammer in Plugin-Meldungen ohne Referenz — niedrig

In den beiden Plugin-Problemmeldungen (`SmartOrchestrationIngestionService.cs` Z. 106–118) endet
die Handlungsanweisung mit „…unter Einstellungen → Plugins ein. (Bei mehreren Installationen: auf
der Installation, die das Projekt verwaltet.)" — doch in diesen Meldungen war nie von einem Projekt
die Rede: Der Anwender soll ein **Plugin** aktivieren, nichts zuordnen. Die Klammer verweist damit
auf ein nicht existentes Bezugsziel und verwirrt eher, als dass sie hilft. Im Zuordnungsfall
(Z. 154) ist sie dagegen korrekt platziert. Die Klammer gehört in den Plugin-Fällen entweder
gestrichen oder umformuliert (z. B. „…auf der Installation, die das Ereignis empfängt").

### N2. „Automatisch erneut zugestellt" verschweigt die Backoff-Verzögerung — mittel

Der `HealingHint` verspricht: „Nach der Behebung wird das Ereignis automatisch erneut zugestellt."
Tatsächlich sperrt der neue serverseitige Owner-Backoff (`ReleaseBackoffUntilUtc`, gestaffelt
30 s → 2 min → 10 min → 30 min) genau die Instanz, die freigegeben hat — und auf der
Einzelplatz-Installation (dem Regelfall) gibt es **keine andere** Instanz, die sofort abholen
könnte. Nach der Zuordnungskorrektur kann die erneute Zustellung daher bis zu 30 Minuten auf sich
warten lassen, während die Meldung weiter steht. Der Anwender, der gerade korrigiert hat, erlebt
genau das in der Hilfe beschriebene „stehen bleibende Meldung"-Muster — **ohne** dass es der
terminale Fall wäre, für den die Hilfe die Deutung reserviert. Damit ist der Hilfetext („fast immer
ein Zeichen für diesen zweiten, serverseitigen Schritt") in genau diesem Fall irreführend: Nach
der Korrektur stehenbleiben ist auch im Normalfall bis zu einer halben Stunde erwartbar.
**Formulierungsvorschlag:** Im HealingHint bzw. Hilfeabschnitt ergänzen: „…wird das Ereignis
automatisch erneut zugestellt (je nach bisheriger Versuchszahl kann dies einige Minuten bis zu
einer halben Stunde dauern)" — und in der Hilfe die Deutungsbrücke um die Geduldsanweisung ergänzen.

### N3. HealingHint-Wiederholung erzeugt Textwand bei Mehrfachproblemen — niedrig

Der identische, rund 230 Zeichen lange HealingHint ist Bestandteil **jeder** einzelnen
Ereignismeldung. `BuildAssignmentMessage` (`SmartOrchestrationRuntimeStatus.cs` Z. 217–227) zeigt
bis zu drei Beispielmeldungen untereinander — bei zwei oder mehr offenen Zuordnungsproblemen steht
derselbe mehrzeilige Hinweis damit bis zu dreimal (plus Konfliktvarianten) in der Statuszeile.
Die redundante Wiederholung verwässert die eigentlich ereignisspezifische Information und bläht die
Statusanzeige zur Textwand auf. **Formulierungsvorschlag:** Den Hinweis einmalig auf Ebene der
Statuszeile (nach den Beispielen) statt pro Ereignis ausgeben.

### N4. Iterationsdokument `review.md` beschreibt entferntes Feld — niedrig

`review.md` Z. 60 nennt `configuredFallbackChain` als Bestandteil des `PLUGIN_CONFIGURATION`-Fehlers,
obwohl das Feld in derselben Iteration entfernt wurde. Für Außenstehende irrelevant, aber als
Bestandsdokumentation des Schritts irreführend.

### N5. START_FAILED-Fehlertext ist für den Agenten ehrlich, aber roh — niedrig

`OrchestrationMcpToolService.cs` Z. 774/833: „Die Ausführung konnte nicht gestartet werden …: "
+ `ex.Message` einer generischen `InvalidOperationException`. Die Botschaft ist ehrlich und
verhindert den früheren falschen `ALREADY_ACTIVE`-Erfolgskanal (positiv!), aber die angehängte
Meldung ist je nach Ursprung intern-technisch (z. B. Klonpfad-Prüfungen) und enthält keine
Handlungsleitung wie bei `PLUGIN_CONFIGURATION`. Da der Agent die Meldung typischerweise an den
Anwender weiterreicht, wäre mindestens ein einordnender Zusatz („technische Ursache: …") hilfreich.
Nicht blockierend, da der Fehler nun wenigstens nicht mehr falsch positiv ist.

### N6. Gemischte Anführungszeichen in den neuen Meldungen — niedrig

Die neuen Texte verwenden ‚…' (einfache deutsche Anführungszeichen: ‚Repository', ‚GitHub'), die
Bestandstexte und die Hilfe überwiegend „…". Rein kosmetisch, aber in derselben Statuszeile
nebeneinander sichtbar.

---

## Positivbefunde der Iteration

1. **Aktivierungsbewusste Drei-Fälle-Diagnose** (deaktiviert / nicht vorhanden / ohne Ereignisquelle)
   statt einer undifferenzierten „nicht verfügbar"-Meldung — der Anwender erhält die jeweils reale
   Handlung, und „Installieren" als unmöglicher Weg ist vollständig verschwunden.
2. **MCP-Ehrlichkeit konsequent erweitert:** `START_FAILED` verhindert, dass generische
   Startprüfungsfehler (fehlender Klonpfad, beendete Aufgabe) als „bereits aktiv" missgedeutet
   werden — der Kommentar in `TryStartExecutionAsync` begründet die Beweislageprüfung per
   Live-Zustand nachvollziehbar.
3. **Serverseitige Endlichkeit ist anwenderübergreifend konsistent erklärt:** Release-Zählung,
   Lease-Verlust-Zählung und Owner-Backoff sind in **allen** fünf technischen Dokumenten
   (`ablauf-technisch.md`, `api.md`, `architektur.md`, `business-rules.md`, `server/README.md`)
   einheitlich und mit der Fairness-Begründung nachgezogen — einschließlich der ehrlich benannten
   Grenze („mehrere verschiedene nicht zuständige Instanzen können die Versuche gemeinsam schneller
   verbrauchen … bewusst akzeptiert"). Diese Grenzoffenlegung ist vorbildlich.
4. **Terminale Release-Folge ist clientseitig sichtbar gemacht:** Die App erkennt den terminalen
   Übergang an `orderStatus` und protokolliert warnend den Requeue-Pfad
   (`ScmSmartWorkOrderPullService.cs` Z. 344, `ScmWorkOrderPullService.cs` Z. 241) — die
   Log-Kette App ↔ Server-Administration ist geschlossen.
5. **Owner-Backoff selbst bleibt zutreffend unsichtbar:** Er ist ein reines Server-Fairness-Instrument,
   erzeugt keine neue anwendersichtbare Oberfläche und keine Fehlinterpretation — Administratoren
   erfahren ihn über die Doku, nicht über kryptische Laufzeitmeldungen. Seine einzige
   anwenderwirksame Nebenwirkung (verzögerte Gesundung) ist in N2 erfasst.
6. **Hilfeabschnitt übererfüllt:** Die Deutungsbrücke für stehenbleibende Meldungen geht über den
   ursprünglichen Formulierungsvorschlag hinaus und ist genau die Art von Fehlerdiagnose-Hilfe, die
   nicht-technische Anwender brauchen.

---

## Gesamturteil

**Die Iteration ist in der Sache erfolgreich: Alle elf beanspruchten Befunde (1–7, 9–12) sind am
realen Stand nachweisbar und in mindestens der vorgeschlagenen Qualität umgesetzt; Befund 8 ist als
bewusste Nicht-Umsetzung vertretbar.** Die Nachbesserungen sind nicht nur oberflächliche
Textkorrekturen, sondern strukturell korrekt verankert (aktivierungsbewusste Plugin-Auflösung,
typisierte Fehlerklassifikation, faire serverseitige Zählung).

Vorbehalt für die Freigabe ist ein einziger neuer **mittlerer** Befund: **N2** — das
Gesundungsversprechen „automatisch erneut zugestellt" kollidiert auf Einzelplatz-Installationen
(dem Regelfall) mit dem neu eingeführten Owner-Backoff von bis zu 30 Minuten, und der Hilfetext
deutet ein stehenbleibendes Meldungsbild in genau diesem Zeitraum fälschlich als terminalen
Sonderfall. Das ist kein Implementierungsfehler des Backoffs (der fachlich richtig und gut
begründet ist), sondern eine Erwartungslücke in den neuen Texten — mit einem Satz Ergänzung in
`HealingHint` und Hilfe behebbar. Die übrigen Neubefunde (N1, N3–N6) sind niedrig und können mit
N2 in einer kleinen Textiteration gemeinsam erledigt werden.
