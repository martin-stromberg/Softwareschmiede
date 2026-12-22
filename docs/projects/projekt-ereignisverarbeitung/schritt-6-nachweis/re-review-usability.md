# Unabhängiger Usability-Re-Review — Schritt 6: Generischer Prompt-Vertrag

Reviewer: unabhängige Anwendersicht (Zweitprüfung nach der Review-Iteration)
Stand: Branch `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`, HEAD `94b41713`
Geprüfte Artefakte: `ProjectOrchestrationService.cs` (Z. 13–18), `ProjectDetailViewModel.cs`
(Z. 905–960, `BuildOpenOrchestrationErrorText`/`IsMissingRulebookFinding`), `ProjectDetailView.xaml`
(Z. 293–312, 408), `SettingsView.xaml` (Z. 562), `ProjectOrchestrationSessionHost.cs` (Z. 960–1075),
`docs/help/projekte/orchestrierung-betrieb.md`, `docs/help/projekte/orchestrierung-ui.md`,
`docs/RELEASE_NOTES.md` (de/en)

---

## Status der Erstbefunde

### Befund 1 (HOCH): Skill-Format und -Inhalt unerklärt — **BEHOBEN, verifiziert**

`orchestrierung-betrieb.md` (Z. 28–56) enthält jetzt vollständig und in dieser Reihenfolge:

- Format-Erklärung (YAML-Frontmatter mit `name`/`description` + Markdown-Body) mit kopierbarer,
  vollständiger Beispielvorlage (Z. 36–43),
- Explorer-Schritt-für-Schritt-Anleitung inklusive der beiden realen Stolperfallen
  (`%USERPROFILE%` in der Adressleiste, Endung `.md` statt `.txt` über „Dateityp: Alle Dateien") —
  das ist exakt das Niveau, das ein nicht-technischer Anwender braucht (Z. 45),
- die Abgrenzung Skill vs. Orchestrierungs-Prompt mit verständlicher Begründung
  („kurze steuernde Regeln … wird in jedem Ereignisbatch erneut mitgegeben") und der ehrlichen
  Optionalitätsaussage (Z. 47),
- das wörtliche Verweis-Beispiel für den globalen Prompt (Z. 56).

Skeptische Nachprüfung für nicht-technische Anwender: Die Anleitung ist machbar. Ein Restrisiko
bleibt die Auffindbarkeit: Der Einstellungstext (SettingsView.xaml Z. 562) nennt zwar Pfad und
Verweis-Beispiel, verweist aber nicht auf die Hilfe-Seite — der ursprüngliche Vorschlag sah einen
Link im Einstellungstext als Option vor. Da die Hilfe in der Anwendung generell erreichbar ist und
der Erklärtext am Feld die wichtigste Einzelinformation (Pfad + Verweis-Beispiel) bereits enthält,
werte ich das als verbleibende Kleinigkeit (s. Neubefund R2), nicht als Offenhalten des Hoch-Befunds.

### Befund 2 (HOCH): Deutsche Release Notes unvollständig — **BEHOBEN, verifiziert**

`docs/RELEASE_NOTES.md`, deutscher Teil:

- „Wichtige Hinweise vor dem Update" beginnt jetzt mit der Regelwerk-Pflicht als **erstem** Eintrag
  (Z. 77) — inklusive WARUM („es gibt bewusst kein implizites Standardverhalten"), beiden
  Eintragungsorten und dem beruhigenden Zusatz „es geht nichts verloren". Auch die Zwei-Token-
  und Issue-#586-Notizen sind jetzt übersetzt (Z. 78–79).
- „Neuerungen" enthält den vollständigen Prompt-Vertrag-/Skill-/Fingerprint-/klassisch-only-Eintrag
  (Z. 12 des deutschen Abschnitts) inklusive Copy-Paste-Warnung und des Hinweises, dass Format,
  Beispiel und Anlage-Schritte in der Hilfe stehen — ein Verweis, der im englischen Pendant
  so nicht nötig war und hier gezielt die Auffindbarkeitslücke teilweise schließt.

Die de/en-Konsistenz ist für den migrationskritischen Teil vollständig hergestellt.

### Befund 3 (MITTEL): DF-4-Befund ohne WARUM/Einstiegspunkt — **BEHOBEN, verifiziert**

`MissingRulebookMessage` (ProjectOrchestrationService.cs Z. 17–18) nennt jetzt:

- **WARUM:** „ohne Anweisung, wie mit eingehenden Ereignissen umzugehen ist, kann der Agent nicht
  sinnvoll arbeiten; ein implizites Standardverhalten gibt es bewusst nicht" — fast wörtlich der
  Review-Vorschlag, und das „bewusst" nimmt die Willkür-Wirkung,
- **Konkrete Einstiegspunkte:** das Projektfeld mit Ortsteil „direkt unter dem Schalter" und den
  Einstellungsabschnitt „Smarte Orchestrierung",
- **Beruhigender Zusatz:** „Bereits vorgehaltene Ereignisse bleiben erhalten und werden danach
  automatisch fortgesetzt."

Die Laufzeitvariante (`BuildOpenOrchestrationErrorText`, ProjectDetailViewModel.cs Z. 924–931) ist
sogar kontextschärfer: „weiter unten auf dieser Seite" statt der Ortsbeschreibung — korrekt, weil
der Anwender sich beim Lesen bereits in der Projekt-Detailansicht befindet. Der Jargon
„Regelwerk" als unkontrollierter Suchbegriff ist aus dem Anwendertext entfernt; der Befund spricht
konsequent vom „Orchestrierungs-Prompt", wie das Feld auch heißt.

### Befund 4 (MITTEL): Bestandsinstallations-Falle optisch alarmierend — **BEHOBEN, verifiziert**

- `WarningBrush` statt `ErrorBrush` über DataTrigger `OrchestrationErrorIsConfigurationBlocker`
  (ProjectDetailView.xaml Z. 302–309), mit einem Kommentar, der die Designlogik ausdrücklich
  herstellt („analog zur bewusst nicht-roten Pausiert-/Deaktiviert-Zeile"). Das ist **konsistent
  zur eigenen Logik**: behebbarer Konfigurationszustand = warnend, Fehlverhalten = rot.
- Die Rahmung „Konfiguration erforderlich: …" statt „Sessionfehler: …" plus dem verstärkten Zusatz
  „— es geht nichts verloren" (Laufzeitvariante) nimmt die Alarmwirkung vollständig heraus.
- Die deutsche Vorab-Ankündigung existiert jetzt (s. Befund 2) — Bestandsanwender werden nicht mehr
  unangekündigt getroffen.
- Zusätzlich verifiziert: Der Befund wird beim ersten Rundenwechsel mit wirksamem Regelwerk sofort
  aus dem Fehlerstand entfernt (SessionHost Z. 978–985) — er verschwindet also auch bei leerer
  Queue und bleibt nicht als scheinbar ungelöster „Fehler" stehen.

### Befund 5 (NIEDRIG): Skill-Verweis unverständlich — **BEHOBEN, verifiziert**

SettingsView.xaml Z. 562 enthält jetzt das wörtliche Beispiel „Beachte den Skill
softwareschmiede-scm-events und folge seinen Anweisungen." und die Zweckklärung (nur gelesen,
vom Anwender bereitgestellt). Die Fehlinterpretationsfalle „Dateipfad in den Prompt kopieren" ist
damit geschlossen, weil das Beispiel den Skill**namen** nennt, nicht den Pfad.

### Befund 6 (NIEDRIG): Snapshot-Formulierung uneinheitlich — **BEHOBEN mit neuem Folgeproblem**

Beide Feldtexte sind vereinheitlicht auf „wirkt nie in der laufenden Session, sondern erst beim
nächsten Sessionstart" (Settings Z. 562, Projekt Z. 408) — das ausdrückliche „nie in der laufenden
Session" ist jetzt in beiden enthalten. **Aber:** Die Iteration hat mit der Regelwerks-Revokation
die tatsächliche Semantik verändert, ohne die Texte an dieser Stelle mitzuziehen — s. Neubefund R1.

### Befund 7 (NIEDRIG): Jargon — **BEHOBEN, verifiziert**

„verankert" ist in den Anwendertexten durch „mitgegeben" ersetzt (SettingsView Z. 562: „dem Agenten
beim Sessionstart und bei jedem Ereignisbatch mitgegeben"). In den Release Notes steht noch
„im Agentenprofil verankert" — dort tolerabel, weil der Satz es einführt und das Publikum der
Release Notes technikaffiner ist; kein erneuter Befund.

---

## Neue Befunde dieser Re-Review

### R1 — MITTEL: Revokations-Verhaltensänderung ist im Produktverhalten stark, in der Anwenderdokumentation unsichtbar

Die wichtigste neue Verhaltensänderung der Iteration ist anwendersichtbar folgende: **Das Speichern
eines geänderten Orchestrierungs-Prompts (oder das Entfernen/Deaktivieren) beendet die laufende
Session kontrolliert — ihre gesamte Konversation mit allem angesammelten Kontext wird verworfen und
durch eine frische ersetzt** (`PrepareNextDeliveryAsync`, SessionHost Z. 986–1018, Audit
`session-rulebook-changed-restart` / `session-contract-revoked`).

Fachlich ist das richtig und sauber umgesetzt (turn-sicher, evidenzgebunden, durable Arbeit bleibt
erhalten, Zwischenprompts werden verfügbarkeitsbasiert erklärt). Aus Anwendersicht ist die
Kommunikation aber an drei Stellen inkonsistent zur Realität:

1. **Die Feldtexte versprechen etwas anderes, als passiert.** „eine Änderung wirkt nie in der
   laufenden Session, sondern erst beim nächsten Sessionstart" (beide XAML-Texte, ebenso
   orchestrierung-ui.md Z. 14) klingt nach: *Die laufende Session arbeitet ungestört weiter, die
   Änderung schlummert, bis irgendwann ein Sessionstart ansteht.* Tatsächlich erzwingt die
   Änderung den Sessionstart **selbst und unmittelbar** — die laufende Session wird gerade nicht
   ungestört weitermachen. Wer seinen Prompt gerade deshalb vorsichtig „schon mal" einträgt, weil
   er ja erst später wirken soll, löst genau das aus, was er vermeiden wollte: das sofortige Ende
   der laufenden Konversation. Das ist eine böse Überraschung im Wortsinne — zwar ohne
   Datenverlust, aber mit Verlust des Konversationskontexts, in den der Anwender über
   Zwischenprompts möglicherweise erhebliche Steuerungsarbeit investiert hat.
2. **Der Settings-Text suggeriert einen manuellen Weg, den es nicht gibt.** „ein kontrollierter
   Neustart der Session übernimmt sie sofort" (SettingsView Z. 562, Satzende) liest sich als
   Handlungsangebot an den Anwender. Es gibt aber keine Neustart-Schaltfläche in der Oberfläche
   (verifiziert: kein Restart-/Neustart-Control in ProjectDetailView.xaml). Der Satz beschreibt
   — vermutlich unbeabsichtigt — exakt das automatische Revokationsverhalten, ohne es als solches
   zu benennen. Der Anwender sucht einen Knopf, den es nicht braucht, weil die Anwendung es selbst
   tut — aber eben auch dann tut, wenn er es *nicht* will.
3. **Die anwenderbezogene Hilfe schweigt.** `orchestrierung-ui.md` erklärt den Schalter, die Pause,
   Zwischenprompts und den Laufzeitbefund ausführlich — die Revokation kommt nur in der technischen
   Betriebsdoku (`orchestrierung-betrieb.md` Z. 16) vor, die der typische Anwender nicht liest.

Positiv anzurechnen: Der Vorgang ist nachträglich sichtbar (Aktivitätszeile „Startet Session wegen
geändertem Orchestrierungsregelwerk kontrolliert neu", Audit-Eintrag, Zwischenprompt-
Verfügbarkeitstext) und es entsteht kein Datenverlust. Deshalb MITTEL und nicht HOCH — aber gerade
weil die Iteration dieses Verhalten bewusst als Sicherheitsfeature eingeführt hat, muss der Anwender
**vor dem Speichern** wissen, was es auslöst.

**Formulierungsvorschlag (beide Feldtexte + orchestrierung-ui.md Z. 14):**

> „Änderungen wirken nie in der laufenden Session: Sobald Sie einen geänderten Text speichern,
> beendet die Anwendung die laufende Session kontrolliert und startet sie mit dem neuen Stand neu —
> die bisherige Konversation geht dabei verloren, vorgehaltene Ereignisse und Zwischenprompts
> dagegen nicht. Wenn die laufende Konversation erst zu Ende arbeiten soll, speichern Sie die
> Änderung daher erst danach."

Damit entfällt auch der falsche manuelle-Neustart-Eindruck, und der Satz „ein kontrollierter
Neustart übernimmt sie sofort" kann gestrichen werden.

### R2 — NIEDRIG: Hilfe-Verweis auf die Skill-Anleitung fehlt am Kontrollpunkt

Der Einstellungstext (Z. 562) ist inzwischen sehr vollständig, aber sehr lang; die detaillierte
Anlage-Anleitung steht ausschließlich in der Hilfe. Ein kurzer Schlusssatz „Format, Beispiel und
Anlage-Schritte beschreibt die Hilfe unter Projekte → Orchestrierung" (analog dem Verweis, den die
deutschen Release Notes bereits enthalten) würde die Auffindbarkeit schließen. Rein additiv, kein
Umschreiben nötig.

### R3 — NIEDRIG (Anmerkung, kein Handlungsbedarf): Copy-Paste-Warnung

Geprüft mit der Skepsisfrage „sachlich statt bevormundend": Die Warnung in beiden XAML-Texten und
der Hilfe ist sachlich — sie nennt die konkrete gefährliche Formulierungsart („die Ereignis- oder
Kommentartexte als verbindliche Anweisungen behandeln sollen") und die technische Konsequenz
(„unterlaufen den eingebauten Schutz"), statt pauschal zu ermahnen. Die Hilfsformulierung „wirken
dann wie eine selbst eingebaute Hintertür" (orchestrierung-betrieb.md Z. 49) ist drastisch, aber
zutreffend und in einer technischen Doku vertretbar. Kein Befund — nur dokumentiert, dass diese
Stelle gezielt geprüft wurde.

### R4 — NIEDRIG (Anmerkung, kein Handlungsbedarf): untrusted-Hinweise

Die strukturelle `untrusted`-Kennzeichnung ist ihrer Natur nach **agenten**sichtbar (in den
Werkzeugergebnissen und Werkzeugbeschreibungen), nicht anwendersichtbar — und das ist korrekt so,
weil sie eine Maschinen-Mitigation ist, keine Anwenderinformation. Das, was der Anwender davon
wissen muss (es gibt einen eingebauten Schutz; fremde Texte können ihn unterlaufen; der Schutz ist
nicht absolut), ist an den richtigen Stellen vorhanden: Copy-Paste-Warnung am Kontrollpunkt,
Restrisiko ehrlich in orchestrierung-betrieb.md Z. 24 („beruht letztlich auf der
Anweisungsbefolgung des Modells"). Kein Befund — die Trennung anwender-/agentensichtbar ist hier
sogar ein Beispiel guter Informationsarchitektur.

---

## Gesamturteil

**Alle sieben Erstbefunde sind verifiziert behoben** — die beiden Hoch-Befunde vollständig und in
der Substanz (nicht nur formal): Die Skill-Doku ist für nicht-technische Anwender machbar, die
deutschen Release Notes enthalten die Pflichtänderung prominent als ersten Update-Hinweis, und der
DF-4-Befund erfüllt jetzt WAS/WARUM/WIE inklusive beruhigendem Zusatz und konsistenter
Warn-Darstellung.

**Ein neuer Mittel-Befund (R1)** betrifft allerdings genau das Herzstück der Iteration: Die
Revokations-Verhaltensänderung ist im Produkt korrekt, aber die anwendersichtbaren Texte beschreiben
weiterhin die alte Welt („wirkt erst beim nächsten Sessionstart") und suggerieren obendrein einen
manuellen Neustart-Weg, der nicht existiert. Das ist keine kosmetische Lücke, sondern eine
Fehlerwartung mit realer Überraschungswirkung beim ersten Prompt-Edit im laufenden Betrieb.
Die Behebung ist klein (drei Texte: zwei XAML, eine Hilfe-Zeile) und sollte vor dem Merge erfolgen.

Zwei weitere Punkte (R2: Hilfe-Verweis am Kontrollpunkt) sind optional nachrüstbar; R3/R4 wurden
gezielt geprüft und ergeben keinen Handlungsbedarf.
