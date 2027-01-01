# Unabhängiger Usability-Review — Schritt 6: Generischer Prompt-Vertrag

Reviewer: unabhängige Anwendersicht (kein Selbstreview)
Stand: Branch `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`, HEAD `45c65edc`
Geprüfte Artefakte: `SettingsView.xaml` (~Z. 540–700), `ProjectDetailView.xaml` (~Z. 280–420), `ProjectOrchestrationService.cs` (DF-4-Befund Z. 14–16), `ProjectOrchestrationSessionHost.cs` (Z. 869/957), `ProjectDetailViewModel.cs` (Z. 985–1033), `docs/help/projekte/orchestrierung-betrieb.md`, `docs/help/plugins/copilot-acp-orchestrierung.md`, `docs/help/einstellungen/beschreibung.md` + `ablauf-anwender.md`, `docs/RELEASE_NOTES.md`

---

## Befunde

### Befund 1 — HOCH: Skill-Format und -Inhalt sind nirgends erklärt; kein Beispiel, kein Verweis

**Frage 3 — nicht bestanden.** Der Anwender erfährt zwar mehrfach den korrekten Ablagepfad
(`%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md`, u. a. SettingsView.xaml Z. 562,
orchestrierung-betrieb.md Z. 29–31), aber **nirgends**, was eine `SKILL.md` überhaupt ist und was hineingehört:

- kein Wort zum Agent-Skills-Format (YAML-Frontmatter mit `name`/`description`, Markdown-Body),
- kein Beispiel-Template, das man kopieren und anpassen könnte,
- kein Verweis auf die Agent-Skills-Spezifikation oder eine externe Doku,
- keine inhaltliche Orientierung, welche Anweisungen in den Skill gehören (z. B. „Bearbeitungsregeln
  für SCM-Ereignisse, die nicht in jeden Batch wiederholt werden sollen") vs. was in den Orchestrierungs-Prompt gehört,
- kein Hinweis, wie ein nicht-technischer Anwender den Ordner überhaupt anlegt (Explorer-Adressleiste,
  `%USERPROFILE%` eintippen, Ordner erstellen, Datei mit Editor anlegen, Endung `.md` statt `.txt`).

Ein nicht-technischer Anwender scheitert damit mit hoher Wahrscheinlichkeit — entweder legt er eine
leere/inhaltslose oder formatungültige Datei an (die dann wirkungslos bleibt, ohne dass die App das meldet),
oder er gibt auf. Die Konvention ist korrekt dokumentiert, aber nicht die Nutzung.

**Formulierungsvorschlag (Ergänzung in orchestrierung-betrieb.md + Hilfe-Seite und per Link im Einstellungstext):**

> „Ein Skill ist eine Textdatei `SKILL.md` im Format des Agent-Skills-Standards: ein kurzer Kopf
> (YAML-Frontmatter mit `name` und `description`), gefolgt von freien Markdown-Anweisungen an den Agenten.
> Beispiel:
>
> ```
> ---
> name: softwareschmiede-scm-events
> description: Bearbeitungsregeln für eingehende SCM-Ereignisse der Softwareschmiede
> ---
>
> Weise bei Issue-Ereignissen stets ein passendes Label zu. Bei Pull-Request-Kommentaren …
> ```
>
> So legen Sie die Datei an: Öffnen Sie den Windows-Explorer, geben Sie in der Adressleiste
> `%USERPROFILE%\.agents\skills` ein, erstellen Sie den Ordner `softwareschmiede-scm-events` und darin
> die Datei `SKILL.md` (in einem Texteditor; achten Sie auf die Endung `.md` statt `.txt`)."

Zusätzlich sollte die Hilfe einen Satz zur Abgrenzung liefern: *kurze steuernde Regeln gehören in den
Orchestrierungs-Prompt, ausführlichere wiederverwendbare Bearbeitungsanleitungen in den Skill.*

### Befund 2 — HOCH: Deutsche Release-Notes unvollständig — der gesamte Schritt-6-Inhalt fehlt im deutschen Teil

**Frage 6 — nicht bestanden (Konsistenz de/en).** `docs/RELEASE_NOTES.md`:

- Englisch: „Important Notes Before Update" enthält den Regelwerk-Pflicht-Hinweis (Z. 8) und „What's New"
  den vollständigen Prompt-Vertrag-/Skill-/klassisch-only-Eintrag (Z. 25).
- Deutsch: „Wichtige Hinweise vor dem Update" (ab Z. 76) enthält **nur drei ältere Bullets** (Opt-in pro Projekt,
  Master-Schlüssel, Logging). Der Hinweis auf die neue Regelwerk-Pflicht — **der** migrationskritische Punkt
  für Bestandsanwender — fehlt im Deutschen vollständig, ebenso der gesamte „What's New"-Eintrag zu
  Prompt-Vertrag, Skill-Ablagekonvention und klassisch-only-Kennzeichnung.

Die Anwendung selbst ist vollständig deutschsprachig; die Hauptzielgruppe liest den deutschen Teil.
Dass ausgerechnet die Update-relevante Pflichtänderung nur auf Englisch steht, ist ein klarer
Konsistenz- und Informationsmangel. Hinzu kommt: Im deutschen Teil fehlen auch die beiden ersten
englischen Important-Notes (Zwei-Token-Modell Z. 5, Issue-#586-Aufdeckung Z. 6) — das mag älteren
Schritten geschuldet sein, verstärkt aber den Eindruck fortlaufender Divergenz.

**Vorschlag:** Deutsche Übersetzung der Z. 5/6/8 und von Z. 25 in den deutschen Abschnitt übernehmen.

### Befund 3 — MITTEL: DF-4-Befund benennt WAS und grob WIE, aber nicht WARUM und keinen konkreten Einstiegspunkt

**Frage 1 — teilweise bestanden.** Der Befund (`ProjectOrchestrationService.cs` Z. 14–16):

> „Die smarte Orchestrierung kann nicht aktiviert oder fortgesetzt werden, weil kein wirksames
> Orchestrierungsregelwerk eingerichtet ist. Tragen Sie entweder einen globalen Orchestrierungs-Prompt
> in den Einstellungen oder einen projektbezogenen Orchestrierungs-Prompt im Projekt ein."

Positiv: Der Text nennt zwei alternative Behebungswege — gut, weil der Anwender wählen kann.
Schwächen:

1. **WARUM fehlt.** Warum ist der Prompt Pflicht? Der eigentliche Grund — es gibt bewusst kein
   implizites Standardverhalten, der Agent braucht Ihre fachlichen Bearbeitungsregeln — steht nur in
   Code-Kommentaren und der Hilfe, nicht im Befund. Ohne diesen Grund wirkt die Pflicht wie eine
   willkürliche Hürde, insbesondere bei Bestandsanwendern.
2. **Kein konkreter Einstiegspunkt.** „in den Einstellungen" nennt weder den Abschnitt
   (Verarbeitungsmodus/Smarte Orchestrierung) noch dass das Projektfeld *in derselben Ansicht direkt
   unter dem Schalter* liegt — der Anwender steht beim Aktivierungsversuch in der Projekt-Detailansicht,
   das projektbezogene Eingabefeld ist nur wenige Pixel entfernt, wird aber nicht benannt.
3. **Jargon „Orchestrierungsregelwerk"** — der Begriff taucht im UI sonst nur im Erklärtext des
   Projektfeldes auf; das Eingabefeld selbst heißt „Orchestrierungs-Prompt". Ein Anwender, der nach
   einem Feld „Regelwerk" sucht, findet keines.

**Formulierungsvorschlag:**

> „Die smarte Orchestrierung benötigt Ihre fachlichen Bearbeitungsregeln — ohne Anweisung, wie mit
> eingehenden Ereignissen umzugehen ist, kann der Agent nicht sinnvoll arbeiten; ein implizites
> Standardverhalten gibt es bewusst nicht. Tragen Sie einen Text im Feld **„Projektbezogener
> Orchestrierungs-Prompt“** weiter unten auf dieser Seite ein, oder hinterlegen Sie projektübergreifend
> einen **globalen Orchestrierungs-Prompt** in den Einstellungen (Abschnitt Smarte Orchestrierung).
> Bereits vorgehaltene Ereignisse bleiben erhalten und werden danach automatisch fortgesetzt."

Der letzte Satz ist besonders für den Laufzeitfall wichtig (s. Befund 4): Er nimmt die Alarmwirkung
aus der rot dargestellten Meldung.

### Befund 4 — MITTEL: Bestandsinstallations-Falle — fachlich sauber gelöst, aber optisch alarmierend und nur englisch ankündigt

**Frage 2 — größtenteils bestanden.** Die technische Führung ist vorbildlich: fehlendes Regelwerk wird
je Zustellrunde frisch geprüft (SessionHost Z. 946–958), vorgehaltene Ereignisse bleiben durable erhalten,
die Verarbeitung setzt nach Eintragung automatisch fort, Zwischenprompts bleiben zustellbar. Der
Befundstext ist der gleiche wie bei der Aktivierungsverweigerung — konsistent.

Zwei Abzüge aus Anwendersicht:

1. **Darstellung als Fehler.** Der Laufzeitbefund wird über `OrchestrationErrorText` in
   `ErrorBrush` (rot) dargestellt (ProjectDetailView.xaml Z. 293–298) und die Aktivitätszeile lautet
   nüchtern „Orchestrierungsregelwerk fehlt". Für einen Zustand, der *kein Datenverlust, kein
   Fehlverhalten* ist und jederzeit behebbar bleibt, ist Rot als Fehlerfarbe überzogen — ein
   Bestandsanwender interpretiert das als Defekt. Ein warnender/stateschematischer Ton
   (analog „Pausiert"/„deaktiviert", die bewusst *nicht* rot sind) plus der beruhigende Zusatz
   „Ihre Ereignisse bleiben erhalten" wäre konsistenter zur eigenen Designlogik: Pausieren ist
   Normalzustand, fehlendes Regelwerk aber ebenfalls ein behebbarer Konfigurationszustand, kein Fehler.
2. **Die Vorab-Ankündigung in den Release Notes steht nur auf Englisch** (s. Befund 2). Genau die
   betroffenen Bestandsanwender lesen im deutschen Teil nichts davon, dass sie vor/nach dem Update
   einen Prompt eintragen sollten. Die nicht-alarmierende Führung beginnt daher erst, nachdem der
   Anwender bereits überraschend getroffen wurde.

### Befund 5 — NIEDRIG: „Ein Verweis auf den Skill kann hier zentral erfolgen" bleibt unverständlich

SettingsView.xaml Z. 562: Der Satz erklärt nicht, **wie** ein solcher Verweis aussieht (wörtlich den
Skillnamen nennen? einen Pfad?) und **wozu** er dient. Ein Anwender, der den Satz wörtlich nimmt,
könnte den Dateipfad in den Prompt kopieren — was im Kontrollierten-Home nicht existiert (dort liegt
nur der kopierte Snapshot unter einem anderen Pfad). Mindestens ein Beispiel wäre nötig.

**Formulierungsvorschlag:**

> „Falls Sie den optionalen Skill nutzen, weisen Sie den Agenten hier zentral darauf hin, z. B.:
> ‚Beachte den Skill softwareschmiede-scm-events und folge seinen Anweisungen.'"

### Befund 6 — NIEDRIG: Snapshot-Semantik verständlich, aber leicht uneinheitlich formuliert

**Frage 5 — bestanden mit Anmerkung.** Beide Erklärtexte beantworten die Kernfrage korrekt und an der
richtigen Stelle (direkt am Eingabefeld): SettingsView — „Bereits laufende Sessions behalten ihre
bisherige Anweisung; eine Änderung wirkt erst beim nächsten kontrollierten Sessionstart."
ProjectDetailView — „Änderungen werden validiert gespeichert und beim nächsten Sessionstart wirksam."
Das ist verständlich. Kleinigkeiten:

- „nächster kontrollierter Sessionstart" (Settings) vs. „nächster Sessionstart" (Projekt) — das
  Weglassen von „kontrolliert" im Projekt ist sogar die bessere, einfachere Variante; in den Einstellungen
  erzeugt „kontrolliert" die unnötige Frage, ob es auch *unkontrollierte* Starts gibt, die der Anwender
  beeinflussen könnte. Vorschlag: vereinheitlichen auf „beim nächsten Sessionstart".
- Beide Texte sagen nicht explizit „nie in der laufenden Session" — die Settings-Variante impliziert
  es hinreichend („behalten ihre bisherige Anweisung"), die Projekt-Variante nicht ganz so klar.
  Klein, aber ein denkbarer Leser könnte sich fragen, ob ein sofortiger Neustart der Session die
  Änderung übernimmt (ja — und das ist sogar ein legitimer Workaround, den die Doku nicht nennt).

### Befund 7 — NIEDRIG: Jargon-Check überwiegend sauber, zwei Begriffe grenzwertig

**Frage 6 — überwiegend bestanden.**

- **„verankert"** (SettingsView Z. 562: „im Agentenprofil und in jedem Ereignisbatch verankert") —
  ein Fachbegriff, dessen Nutzen sich dem Anwender nicht erschließt; er kostet Leseverständnis, ohne
  Handlungsrelevanz. Vorschlag: „wird dem Agenten beim Sessionstart und bei jedem Ereignisbatch
  mitgegeben".
- **„Regelwerk"** — s. Befund 3; im Hilfetext des Projektfeldes („Das wirksame Regelwerk kombiniert…")
  funktioniert er, weil der Satz ihn einführt; im DF-4-Befund steht er ohne Einordnung.
- **„Skill"** ist als Produktbegriff der Agentenwelt vertretbar, bräuchte aber genau deshalb die
  Erklärung aus Befund 1.
- **„Snapshot"** wird in den Anwendertexten glücklicherweise gar nicht verwendet (nur in Hilfe/Doku,
  dort eingeführt) — positiv.
- Positiv: In den WPF-Texten stehen technische Bezeichner in deutschen Anführungszeichen statt
  Markdown-Backticks; technische Diagnosetexte sind in einen zugeklappten Expander „Technische Details
  für den Support" verbannt.

---

## Positivbefunde

1. **Klassisch-only-Kennzeichnung (Frage 4) — vorbildlich.** Die Überschrift „Prompt-Anhänge (wirken nur
   im klassischen Modus)", der erklärende Absatz („werden im smarten Orchestrierungsmodus weder ausgewertet
   noch migriert; dort gilt ausschließlich der Orchestrierungs-Prompt") **und** jede der fünf Feldlabels
   einzeln („… — wirkt nur im klassischen Modus") lassen keinerlei Missverständnis zu — auch nicht beim
   direkten Hinspringen auf ein einzelnes Feld. Der klassische Modus wird dabei nicht abgewertet: Der
   Modus-Hinweistext (SettingsViewModel Z. 579) beschreibt ihn neutral als gleichwertigen Verarbeitungsweg
   („werden wie bisher klassisch überwacht"), und auch der Smart-Modus-Hinweis sagt sachlich „vollständig
   außer Kraft", ohne den klassischen Weg zu diskreditieren. Das bloße Ausblenden der klassischen
   Optionen im Smart-Modus (`IsClassicExecutionOptionsVisible`) verhindert zusätzlich Fehlbedienung.
2. **Fail-closed an beiden Enden konsistent.** Die DF-4-Prüfung greift sowohl bei der Aktivierung
   (Service Z. 184–189) als auch je Zustellrunde zur Laufzeit — ein nachträglich entleertes Regelwerk
   führt nicht zu ungesteuerter Weiterverarbeitung. Die Aktivierungsverweigerung zeigt die Meldung direkt
   als `OrchestrationOperationMessage` am Ort der Aktion (ProjectDetailViewModel Z. 1030).
3. **Kein Datenverlust-Pathos, sondern durable Sicherheit.** Vorgehaltene Ereignisse bleiben erhalten,
   Fortsetzung erfolgt automatisch nach Eintragung — genau die richtige Grundlage für eine
   nicht-alarmierende Kommunikation (die in der Darstellung nur noch konsequent genutzt werden müsste,
   s. Befund 4).
4. **Snapshot-Ehrlichkeit.** Die Hilfe (orchestrierung-betrieb.md) dokumentiert präzise, dass laufende
   Sessions ihren Snapshot behalten, fehlende Quellen den Schattenbestand entfernen und Symlinks
   abgelehnt werden — inklusive der beiden konkreten Kopieziele je Plugin. Das ist mehr Transparenz,
   als Anwender üblicherweise bekommen.
5. **Erklärtexte direkt am Kontrollpunkt.** Weder der globale noch der projektbezogene Prompt erfordern
   einen Umweg in die Hilfe, um die Pflichtlogik „mindestens einer der beiden" und die
   Wirkungszeitpunkt-Semantik zu verstehen — die Information steht jeweils direkt am Eingabefeld.
6. **Der Erklärtext zum globalen Prompt benennt ehrlich die Nur-Lese-Beziehung zum Skill**
   („von der Anwendung nur gelesen") und verhindert damit die falsche Erwartung appseitigen Skill-Authorings.
7. **Bytecount-Anzeige und Anti-Trunkierungszusage direkt am Feld** („niemals trunkiert") schaffen
   Vertrauen in die 64-KiB-Grenze, statt sie als spätere Fehlermeldung überraschen zu lassen.

---

## Zusammenfassung der Prüffragen

| # | Frage | Ergebnis |
|---|---|---|
| 1 | DF-4-Befund verständlich (WAS/WARUM/WIE)? | WAS ja, WIE grob ja, WARUM nein, Einstiegspunkt ungenau — **Befund 3** |
| 2 | Bestandsinstallations-Falle verständlich, nicht alarmierend? | Fachlich ja, aber rot als „Fehler" und nur englische Vorab-Ankündigung — **Befunde 2, 4** |
| 3 | Skill-Ablage für nicht-technische Anwender machbar? | Pfad klar, aber Format/Inhalt/Wie vollständig undokumentiert — **Befund 1** |
| 4 | Klassisch-only-Kennzeichnung? | **Bestanden, vorbildlich** (Positivbefund 1) |
| 5 | Snapshot-Semantik verständlich? | Ja, mit Kleinigkeiten — **Befund 6** |
| 6 | Konsistenz de/en, Jargon? | Release Notes divergent (deutsch unvollständig); Jargon überwiegend sauber — **Befunde 2, 7** |
