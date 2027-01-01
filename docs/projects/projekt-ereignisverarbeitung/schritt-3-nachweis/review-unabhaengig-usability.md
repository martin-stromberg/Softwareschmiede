# Unabhängige Usability-Prüfung — Schritt 3 „Zuverlässiger Abruf" (Endanwendersicht)

Prüfer: unabhängig, nicht an der Implementierung beteiligt.
Geprüft am realen XAML-/C#-Markup und den Textliteralen (kein Build, keine Änderungen).
Geprüfte Stellen: `src/Softwareschmiede.App/Views/SettingsView.xaml` (~Z. 924–1022, 430–560),
`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`,
`src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs`,
`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs`,
`src/Softwareschmiede/Application/Services/SmartOrchestrationPullProbe.cs`,
`docs/help/einstellungen/remote-uebersicht.md`.

## Gesamteindruck

Die Texte sind durchgehend deutsch, ehrlich (kein falscher Erfolg, kein stiller Fallback —
das wird sogar explizit benannt) und überwiegend handlungsleitend mit konkret benannten
Feldern und Orten. Das Zwei-Token-Modell ist im Einstellungsfeld selbst gut erklärt.
Es gibt jedoch einige konsistente Befunde:

## Befunde

### B1 (mittel): Abschnittsname in den Handlungsanleitungen stimmt nicht mit der UI überein

Die Aktivierungs-Gate- und Laufzeit-Texte verweisen wiederholt auf die
**„Remote-Status-Einstellungen"** (z. B. `ScmSmartWorkOrderPullService.cs` Z. 134, 351, 353;
`ScmProcessingModeService.cs` Z. 207; `SmartOrchestrationPullProbe.cs` Z. 83). In der
Einstellungen-UI heißt der aufklappbare Abschnitt aber **„Remote-Übersicht"**
(`SettingsView.xaml` Z. 931) — der Begriff „Remote-Status-Einstellungen" existiert für den
Anwender nirgendwo sichtbar. Ein Laie, der der Anleitung folgen will, findet den benannten
Ort nicht wörtlich wieder. Kritischerweise ist die Bezeichnung inkonsistent: dieselben
Texte verwenden stellenweise auch „Remote-Übersicht" korrekt (`ScmProcessingModeService.cs`
Z. 202). Empfehlung: einheitlich „im Abschnitt „Remote-Übersicht" der Einstellungen".

### B2 (mittel): Die Vorab-Voraussetzungsliste beim Verarbeitungsmodus verschweigt das neue Token

Der statische Hinweis unter der Modusauswahl („Voraussetzungen beim Speichern: …",
`SettingsViewModel.cs` ~Z. 584–587) nennt nur GitHub-App, Repository-Mehrfachzuordnungen
und Aktivierungsprobe/Zertifizierung. Das neue dedizierte Smart-Token bzw. der erforderliche
gelingende Probe-Abruf fehlt dort vollständig. Der Anwender erfährt von dieser
Voraussetzung erst nach dem fehlgeschlagenen Speichern — obwohl sie deterministisch vorab
prüfbar und benennbar wäre. Gerade weil das Token-Feld in einem anderen Abschnitt
(„Remote-Übersicht") liegt, ist die fehlende Vorab-Nennung ein vermeidbare Irritation:
Der Einrichtungspfad ist erst im Fehlerfall nachvollziehbar, nicht vorher.

### B3 (klein): „Relay-Token" vs. „Haupt-Relay-Token" — uneinheitliche Benennung desselben Tokens

Das Einstellungsfeld heißt schlicht **„Relay-Token"** (`SettingsView.xaml` Z. 985), die
Hilfe ebenso. Gate- und Laufzeittexte sprechen dagegen vom **„Haupt-Relay-Token"**
(`ScmProcessingModeService.cs` Z. 202, `ScmSmartWorkOrderPullService.cs` Z. 351). Die
Abwandlung ist verstehbar gemeint (Abgrenzung zum Smart-Token), aber ein wörtlich
suchender Anwender findet kein Feld „Haupt-Relay-Token". Empfehlung: entweder im Feldlabel
oder in den Texten vereinheitlichen.

### B4 (klein): „Consumer-Art" ist übersetzter Interna-/Admin-Jargon, in der App selbst nie erklärt

Der Begriff „Consumer-Art" (aus `ScmWorkOrderConsumerKind`) wird in Einstellungs-Erklärtext,
Gate-Texten und Laufzeitmeldungen verwendet, ohne je in der App erklärt zu werden. Er ist
zwar immer in Anführungszeichen und als Bezeichnung in der Admin-UI des Status-Servers
kontextualisiert („unter „Tokens" mit der Consumer-Art „Smarte Orchestrierung" erzeugt"),
sodass ein Anwender, der die Admin-UI vor sich hat, ihn zuordnen kann — vorausgesetzt, die
Admin-UI verwendet exakt diese deutsche Bezeichnung (serverseitig nicht Gegenstand dieser
Prüfung; in der Hilfe `remote-uebersicht.md` Z. 22–23 ist er konsistent). Ohne Admin-UI-
Kontext bleibt der Begriff für Laien jedoch abstrakt („Art wovon?"). Hinweis: Die Hilfe
erklärt ihn implizit gut über das Zwei-Token-Modell; die App-Texte selbst tun das nicht.
Als akzeptabel-grenzwertig eingestuft, weil die Handlungsanweisung trotzdem konkret
nachvollziehbar ist. „SmartOrchestration" als untrennbarer Englisch-Interna-Begriff taucht
in anwendersichtbaren Texten erfreulicherweise **nicht** auf — durchgehend wird die
eingedeutschte Form „smarte Orchestrierung" verwendet.

### B5 (klein): Nur eine der Laufzeitmeldungen benennt explizit, dass der Rest weiter funktioniert

Die Frage „betrifft das auch mein Haupttoken / meinen sonstigen Betrieb?" beantwortet nur
die permanente-Ablehnungs-Meldung mit der ausdrücklichen Klarstellung „Das Haupt-Relay-Token
(Push und klassischer Abruf) bleibt davon unberührt." (`ScmSmartWorkOrderPullService.cs`
Z. 351). Die anderen Laufzeitmeldungen — Token abgelehnt/widerrufen (Z. 353), Server nicht
erreichbar (Z. 174), kein Token hinterlegt (Z. 134) — lassen diese Klarstellung weg, obwohl
sie dort denselben beruhigenden und einordnenden Effekt hätte. Bei der
Nicht-erreichbar-Meldung (Z. 174) ist immerhin die automatische Wiederholung benannt
(„wird automatisch im Minutentakt wiederholt"), was gut ist.

### B6 (klein): Sehr lange Einzelnachrichten in den Handlungsempfehlungen

Die permanente-Ablehnungs-Gate-Begründung (`ScmProcessingModeService.cs` Z. 205–207) ist ein
einzelner Aufzählungspunkt mit ~600 Zeichen und drei verschachtelten Teilschritten
(Administration öffnen → Consumer-Art prüfen/umstellen oder neu erzeugen → in den
Einstellungen hinterlegen → erneut aktivieren). Inhaltlich vollständig und in korrekter
Reihenfolge, aber als Fließtext-Wand in einem Bullet schwer erfassbar; die Reihenfolge der
Teilschritte geht typografisch unter. Kein Abbruch/Truncation-Problem (TextWrapping überall
gesetzt, `AutomationProperties.HelpText` gepflegt), eher ein Lesbarkeitsproblem.

## Positive Feststellungen (keine Befunde)

- **Unterschied der beiden Tokens ist im Einstellungsfeld klar**: Der Erklärtext unter dem
  Smart-Token-Feld (`SettingsView.xaml` Z. 1019) benennt Zweck, Erzeugungsort, Umstellungsoption
  und — besonders gut — die Wechselbarkeit beider Modi ohne Token-Umhängen sowie die
  Speicherung im CredentialStore. Das Feld steht direkt unter dem Relay-Token, der Bezug
  („das Relay-Token oben") ist räumlich korrekt.
- **Gate-Verweigerungen sind ehrlich und modus-erhaltend**: Es wird explizit gesagt, dass der
  bisherige Modus unverändert bleibt, und bei früher Verweigerung sogar, dass die Devin-Probe
  „ungeprüft geblieben" ist statt ein falsches Ergebnis zu behaupten. Die Unterscheidung der
  Fehlerbanner-Überschriften je nach Situation (Aktivierung vs. Pluginwechsel vs.
  Pfadänderung) ist vorbildlich ehrlich.
- **Laufzeit-Fehler unterscheiden sauber** „Server nicht erreichbar / vorübergehend,
  automatischer Retry" vs. „dauerhaft abgelehnt — dies ist keine vorübergehende Störung"
  (Z. 174 vs. Z. 371) — genau die vom Anwender benötigte Einordnung „warten vs. handeln".
- **Kein stiller Fallback** wird kommuniziert und auch benannt („es werden keine Ereignisse
  über den klassischen Pull-/Inbox-Weg geholt", „ein klassischer Fallback bleibt deaktiviert") —
  der Hinweis-Text unter dem Modus (`SettingsViewModel.cs` ~Z. 592) warnt sogar vorab:
  „auch bei einem Serverausfall gibt es keinen Fallback". Erwartungsmanagement vorhanden.
- **Terminologie sonst konsistent**: „smarte Orchestrierung", „Token für die smarte
  Orchestrierung" (Feldlabel = exakt die Benennung in allen Handlungsanleitungen — wörtlich
  auffindbar), „Verarbeitungsmodus" (Banner-Verweis passt zum sichtbaren Abschnitt).
- **Deutsch durchgehend**, Sie-Form konsistent, keine hartkodierten englischen Reste in
  anwendersichtbaren Texten; Diagnose-Interna (Prüfpunkt-ID) sind korrekt hinter den
  eingeklappten Expander „Technische Details für den Support" verbannt.
- **Hilfe-Doku** (`remote-uebersicht.md`) beschreibt das Zwei-Token-Modell, die
  Einrichtungsreihenfolge und die ehrliche Verweigerung konsistent zu den App-Texten.
- Stored-hint („Ein Token ist bereits hinterlegt…") ist auch am neuen Feld vorhanden und
  konsistent zum Relay-Token-Verhalten.

## Zusammenfassung

Keine Blocker; die Kernziele von Schritt 3 (ehrliche Verweigerung mit Begründung,
unterscheidbare Laufzeitfehler mit Handlungsanleitung) sind anwenderseitig erreicht.
Wesentliche Verbesserungspotenziale: B1 (Abschnittsname „Remote-Übersicht" statt
„Remote-Status-Einstellungen") und B2 (Smart-Token/Probe-Abruf in die Vorab-Voraussetzungsliste
aufnehmen) — beide kosten den Anwender sonst Orientierung genau in dem Moment, in dem die
Meldungen ihn zur Tat auffordern.
