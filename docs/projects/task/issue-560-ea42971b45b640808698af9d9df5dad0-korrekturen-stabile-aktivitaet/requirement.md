# Korrekturen: stabile Aktivitätssortierung der Aufgabenliste und ACP-Chat-UX

Quelle: GitHub-Issue #560 (`martin-stromberg/Softwareschmiede`), konsolidierte Anforderung vom 2026-12-13.

## Ziel

Der Datums-Modus der aktiven Aufgabenliste soll eine **stabile, nachvollziehbare chronologische Reihenfolge** ergeben. Maßgeblich ist die letzte fachliche Chat-Aktivität der Aufgabe, nicht der zuletzt gestartete Prozess und nicht die zuletzt empfangene Ausgabe.

Ergänzend werden drei Korrekturen an der ACP-Chat-UX gebündelt: theme-taugliche Eintragsart-Symbole, sofortiges Leeren der Prompt-Eingabe und sparsame Zeitmarken im Verlauf. Das Issue bündelt damit zwei technisch weitgehend getrennbar implementierbare Korrekturbereiche:

1. stabile aktivitätsbasierte Sortierung der aktiven Aufgabenliste einschließlich persistentem `LastActivityUtc` und EF-Core-Migration,
2. ACP-Chat-UX (Eintragsart-Symbole, Prompt-Eingabe, Zeitmarken).

Die Umsetzung darf in sinnvoll getrennte Teil-PRs aufgeteilt werden, sofern jedes Akzeptanzkriterium nachvollziehbar zugeordnet bleibt und das Issue erst abgeschlossen wird, wenn alle Teile umgesetzt sind.

## Fachliche Anforderungen

### Aufgabenliste: Aktivitätsfeld und Sortierung

**Ausgangslage (Ist-Zustand):**

- Im Datums-Modus steht vor dem Zeitstempel die Prioritätsstaffel `Running → NeedsClarification → Other`; dadurch springt eine Aufgabe bereits beim Statuswechsel zwischen „läuft" und „wartet auf Eingabe".
- Als Zeitstempel wird derzeit `LastCliStartUtc ?? CreatedAt` verwendet. `LastCliStartUtc` ist jedoch kein stabiler historischer Aktivitätszeitpunkt:
  - Neue Issues werden heute typischerweise sofort zur Anforderungsanalyse gestartet; der CLI-Startzeitpunkt unterscheidet sich dadurch kaum vom Erstellungszeitpunkt und ist als „letzte relevante Aktivität" nicht mehr aussagekräftig.
  - Beim Beenden eines CLI-Laufs wird `LastCliStartUtc` zusammen mit den Laufzustandsdaten gelöscht; die Sortierung fällt dann auf `CreatedAt` zurück, wodurch die Aufgabe erneut springt.
- Empfangene Antworten oder Streaming-Ausgaben dürfen den Sortierzeitstempel nicht ständig aktualisieren, sonst veranstalten parallel bearbeitete Aufgaben ein fortlaufendes Kopf-an-Kopf-Rennen um die vorderen Positionen.

**1. Sortierreihenfolge im Datums-Modus korrigieren**

Im flachen Datums-Modus muss der Aktivitätszeitstempel das erste Sortierkriterium werden. Gewünschte Reihenfolge:

1. `SortTimestamp` absteigend
2. `Priority` aufsteigend
3. `Title` aufsteigend als stabiler Tie-Breaker
4. `Id` aufsteigend als endgültig deterministischer Tie-Breaker

Die Priorität darf nur noch innerhalb gleicher bzw. auf Persistenzgenauigkeit gleicher Zeitstempel wirken. Ein reiner Statuswechsel von „läuft" nach „wartet auf Eingabe" darf keine Umsortierung gegenüber Aufgaben mit anderem Aktivitätszeitpunkt auslösen. Die Anforderung betrifft ausdrücklich den Datums-Modus; ob die gruppierten Modi ebenfalls angepasst werden, ist separat zu entscheiden (siehe offene Entscheidungen).

**2. Neues historisches Aktivitätsfeld `LastActivityUtc`**

- Auf `WorkItem` ist ein neues persistiertes Feld erforderlich, z. B. `LastActivityUtc`.
- Das Feld ist ein historischer Fachwert und kein flüchtiger Laufzustand; es darf beim Beenden eines CLI-Prozesses nicht zurückgesetzt werden.
- `LastCliStartUtc` soll nicht weiter als semantische Quelle der Aktivitätssortierung dienen. Es kann weiterhin als technischer Diagnose- oder Laufzeitwert existieren, sofern noch benötigt, ist aber für die Sortierung ungeeignet.

**3. Aktivitätszeitpunkt aus dem Absenden von Prompts ableiten**

`LastActivityUtc` soll den UTC-Zeitpunkt der letzten erfolgreichen Übergabe eines fachlichen Chat-Prompts an die Agentensitzung enthalten.

Als fachliche Chat-Prompts gelten grundsätzlich:

- manuell im UI abgesendete Prompts,
- über Promptvorlagen abgesendete Prompts,
- automatisch zugestellte fachliche Fortsetzungs-/Analyse-Prompts, sofern sie Teil der sichtbaren Aufgabenkonversation sind.

Nicht als Aktivität gelten insbesondere:

- empfangene Antworten, Streaming-Chunks, Tool-Ausgaben oder sonstige Agentenaktivität,
- Heartbeats und Laufzeitstatuswechsel,
- technische Zugriffs-, Gesundheits- oder Protokollprüfungen,
- `session/load`, Abbruch- oder Permission-Protokollnachrichten,
- erfolglose Prompt-Versendungen.

Der Zeitpunkt darf erst nach erfolgreicher Übergabe des Prompts an die Session gesetzt werden, nicht bereits beim Klick bzw. beim Versuch.

**4. Automatische Prompts gesondert bewerten**

Für automatisch versendete fachliche Prompts ist explizit zu entscheiden, welche den Aktivitätszeitstempel aktualisieren (initialer Analyse-Prompt, SCM-/Issue-/PR-Folgeprompts, zeitgesteuerte Prompts, Retry-Prompts — siehe offene Entscheidungen). Vorläufige fachliche Leitlinie: Ein Prompt zählt, wenn er einen echten neuen Arbeitsauftrag oder eine neue fachliche Information in die Konversation einbringt; reine technische Steuer- oder Prüfinteraktionen zählen nicht. Falls auch automatische Folgeprompts zu häufigem Umsortieren führen, kann eine Unterscheidung zwischen benutzerinitiierter und systeminitiierter Aktivität nötig werden — dieses Risiko ist vor der Implementierung zu bewerten.

**5. Stabilität gegen Kopf-an-Kopf-Umsortieren**

- Antworten und Ausgaben aktualisieren `LastActivityUtc` niemals.
- Pro Aufgabe darf `LastActivityUtc` nicht rückwärtslaufen; bei konkurrierenden oder verspätet persistierten Schreibvorgängen ist der höchste bekannte UTC-Wert zu behalten. Ein naiver Read-Modify-Write ohne Serialisierung oder atomare Maximum-Aktualisierung ist nicht ausreichend — `LastActivityUtc` ist ein monoton wachsender historischer Fachwert.
- Die Persistenzgenauigkeit ist zu berücksichtigen; bei Zeitstempel-Gleichstand müssen die weiteren Sortierkriterien deterministisch sein.
- Statuswechsel wie Running/Waiting dürfen keine zeitstempelübergreifende Neupositionierung auslösen.

**6. UI- und Dokumentationskonsistenz**

Die Bezeichnung „Datum" soll nach der Umstellung eindeutig als „letzte fachliche Chat-Aktivität" interpretiert werden (nicht als CLI-Start- oder Erstellungsdatum). XML-Kommentare, Hilfetexte und ggf. Tooltips müssen diese Semantik beschreiben; es darf nicht weiter der Eindruck entstehen, der CLI-Startzeitpunkt sei das Sortierdatum.

### Verbindliche Auslegung der Aktivitätssortierung (Präzisierungen aus dem Issue)

- Eingehende Agentenantworten, Streaming-Chunks, Tool-Ausgaben, Heartbeats und technische Protokollinteraktionen aktualisieren den Wert niemals.
- Zeitmarken im Chat-Verlauf sind reine Anzeigeinformationen und beeinflussen weder `LastActivityUtc` noch die Aufgabenliste.

### „Erfolgreiche Übergabe" eines Prompts (verbindliche fachliche Grenze)

`LastActivityUtc` und das Leeren des Eingabefelds dürfen nicht erst vom Endzustand des vollständigen Agenten-Turns abhängen. Fachliche Grenze:

- Klick, Versuch oder bloßes Erstellen der Anfrage zählen nicht.
- Ein erfolgreich übergebener Prompt zählt auch dann als Aktivität, wenn der anschließende Agenten-Turn später fehlschlägt oder abgebrochen wird.
- Ein Prompt, dessen technische Übergabe selbst fehlschlägt, zählt nicht als Aktivität und darf im UI nicht verloren gehen.
- Das Turn-Ende ist nicht automatisch der Übergabezeitpunkt. Die aktuelle API `AcpSession.SendPromptAsync` kapselt Übergabe und kompletten Turn gemeinsam; falls kein getrenntes Annahmesignal existiert, ist die API bzw. ihre Aufrufschicht so zu zerlegen oder zu ergänzen, dass UI und Aktivitätszeitstempel nicht erst auf das Turn-Ergebnis warten müssen. (Der konkrete technische Punkt je Session-/ACP-Implementierung ist vor Implementierung festzulegen, z. B. erfolgreiches Schreiben des korrelierten `session/prompt`-Requests oder ein explizites Annahmesignal der Session-Implementierung — siehe offene Entscheidungen.)

### Symbole: Eintragsart-Symbole müssen im dunklen Theme sichtbar sein

Ausgangslage: Die Symbole am linken Rand der ACP-Verlaufseinträge (Sprechblase für Agenten-/Benutzernachrichten, Denkblase für Gedanken, Werkzeugsymbol für Tool-Aufrufe) werden ohne explizite theme-taugliche Vordergrundfarbe gerendert, erscheinen faktisch schwarz bzw. sehr dunkel und sind auf dunklem Hintergrund praktisch nicht erkennbar.

Anforderungen:

1. Die Eintragsart-Symbole müssen eine helle, theme-taugliche Vordergrundfarbe erhalten, damit sie im dunklen Theme klar sichtbar sind.
2. Die Farbe darf nicht hart schwarz bzw. themenunabhängig dunkel sein; sie soll über eine Dynamic Resource bzw. eine zentrale Theme-Ressource aufgelöst werden, damit auch das helle Theme weiterhin ausreichenden Kontrast besitzt.
3. Die Korrektur gilt einheitlich für alle Eintragsart-Symbole in der linken Symbolspalte: Agentennachricht, Benutzernachricht, Denkspur, Tool-Aufruf.
4. Falls semantische Statusfarben für Tool-Ausgänge bestehen bleiben, sind diese davon getrennt zu betrachten; auch sie müssen in beiden Themes erkennbar sein.

### Prompt-Eingabe: unmittelbar beim Absenden leeren

Ausgangslage: `AcpSessionViewModel.SendPromptAsync` leert das Feld zwar unmittelbar nach dem `await` von `_session.SendPromptAsync(...)`; dieser Aufruf endet aber erst mit der ACP-Antwort zu `session/prompt` einschließlich Turn-Ende/`stopReason`. Für die Anwenderin entsteht der Eindruck, das Eingabefeld werde erst nach Erhalt der finalen Antwort freigegeben; ein Folgeprompt kann nicht komfortabel vorbereitet werden.

Anforderungen:

1. Der Eingabetext muss beim Absenden des Prompts unmittelbar aus dem Eingabefeld verschwinden — nicht erst nach Eingang der finalen Agentenantwort.
2. Die Anwenderin muss einen Folgeprompt bereits vorbereiten können, während der vorherige Turn noch läuft.
3. Das Leeren muss an die tatsächliche Übergabe des Prompts gekoppelt sein:
   - Sobald der Prompt erfolgreich zur Session übergeben wurde, wird das Eingabefeld geleert.
   - Der danach laufende Agenten-Turn darf das bereits geleerte Feld nicht wieder blockieren oder den alten Text zurückholen.
4. Ein Fehler vor bzw. während der technischen Übergabe darf den formulierten Prompt nicht verlieren; der Text muss dann entweder wiederhergestellt werden oder anderweitig unmittelbar erneut sendbar bleiben.
5. Es ist fachlich festzulegen und technisch abzusichern, was beim erneuten Absenden geschieht, während ein vorheriger Turn noch läuft. Das Vorbereiten des Folgeprompts muss in jedem Fall möglich sein; das tatsächliche parallele Senden kann je nach Protokollfähigkeit entweder unterstützt, sequenziell gequeued oder mit verständlicher Rückmeldung verhindert werden.
6. Die bisherige Schutzfunktion bei fehlgeschlagenem Versand — der formulierte Text geht nicht verloren — muss erhalten bleiben, darf aber nicht dazu führen, dass erfolgreich abgesendete Prompts während des gesamten Turns im Eingabefeld stehen bleiben.

### Zeitmarken: Ausgaben im ACP-Verlauf zeitlich einordnen

Ausgangslage: Im ACP-Verlauf ist nicht erkennbar, wann eine Information zuletzt ausgegeben wurde; bei längeren Verarbeitungen fehlt ein zeitlicher Orientierungspunkt. Die normalisierten ACP-Session-Events besitzen bereits einen UTC-Empfangszeitstempel (`AcpSessionEvent.TimestampUtc`), der im gerenderten Verlauf bislang nicht angezeigt wird.

Ziel: Zeitstempel sollen angezeigt werden, ohne den Verlauf bei schneller Verarbeitung durch eine Vielzahl nahezu gleicher Zeitangaben zu überladen — nicht an jedem Eintrag/Streaming-Chunk, sondern als eigene, sparsam eingestreute Zeitmarken mit Minutenauflösung.

Anforderungen:

1. Für sichtbare Ausgaben des Agenten sollen Zeitmarken im Verlauf angezeigt werden.
2. Eine Zeitmarke ist ein eigener Verlaufseintrag bzw. Trenner, kein zusätzlicher Text an jedem Ausgabeeintrag.
3. Höchstens eine Zeitmarke pro Minute: Sobald eine Ausgabe in einer Minute erfolgt, für die noch keine Zeitmarke angezeigt wurde, wird vor dieser Ausgabe eine neue Zeitmarke eingefügt; weitere Ausgaben in derselben Minute erhalten keine zusätzliche Zeitmarke.
4. Die Minutenbildung erfolgt aus Sicht der angezeigten lokalen Benutzerzeit. Zugrunde liegender Ereigniszeitpunkt bleibt `TimestampUtc`; die Anzeige erfolgt lokal, typischerweise als `HH:mm`. Bei Datumswechsel oder mehrtägigen Verläufen muss das Datum erkennbar sein.
5. Als Ausgabe zählen alle sichtbaren Verlaufsereignisse, insbesondere: Benutzer-Prompts bzw. deren lokale Prompt-Ausgabe, Agentennachrichten, Denkspuren, Tool-Aufrufe und Tool-Statusaktualisierungen, Pläne, Hinweise und Fehler. Auch die Promptausgabe muss eine Zeitmarke auslösen, wenn in ihrer Minute noch keine angezeigt wurde.
6. Die Zeitmarke muss den Zeitpunkt des auslösenden Ereignisses verwenden, nicht den Zeitpunkt des Renderns oder des Öffnens der Ansicht.
7. Bei Reattach/Hydratisierung aus dem bestehenden Session-Eventlog müssen die Zeitmarken deterministisch rekonstruiert werden; es dürfen keine doppelten oder nachträglich veränderten Zeitmarken entstehen.
8. Streaming-Chunks dürfen nicht zu einer Flut von Zeitmarken führen. Überschreitet ein kontinuierlicher Ausgabestrom eine Minutengrenze, muss dennoch genau eine neue Zeitmarke für diese Minute erscheinen; dafür darf die visuelle Zusammenfassung des Textstroms an der Minutengrenze unterbrochen werden, falls das für die korrekte chronologische Position der Zeitmarke erforderlich ist.
9. Zeitmarken müssen optisch dezent und theme-tauglich dargestellt werden — als Orientierung erkennbar, aber nicht konkurrierend mit eigentlichen Agenten- oder Benutzereinträgen.
10. Zeitmarken sind reine Anzeigeinformationen; sie dürfen weder `LastActivityUtc` noch die Sortierung der Aufgabenliste beeinflussen.
11. Für Barrierefreiheit und UI-Automatisierung muss der Zeitmarkeneintrag einen lesbaren Automation-Namen erhalten, z. B. „Ausgaben um 14:37".

## Betroffene Bereiche

### Aufgabenliste

- `WorkItemListLayout.CreateSortDescriptors` — sortiert im Datums-Modus aktuell zuerst nach `Priority`, erst danach nach `SortTimestamp`.
- `MainWindowViewModel.MapActiveWorkItemPanelItem` — bildet `SortTimestamp` aktuell aus `LastCliStartUtc ?? CreatedAt`.
- `WorkItemService.GetActiveWorkItemsAsync` — sortiert die Datenquelle aktuell nach `LastCliStartUtc ?? CreatedAt`.
- `WorkItemService.EndActiveRunAsync` — löscht aktuell auch `LastCliStartUtc`.
- `PromptScheduleDispatchService`, `TaskDetailViewModel`, SCM-Adapter und Session-Implementierungen — enthalten verschiedene Wege, über die Prompts erfolgreich an Sessions übergeben werden; die Aktivitätsaktualisierung sollte nicht uneinheitlich an vielen Einzelstellen verstreut werden.
- `WorkItem` (neues persistiertes Feld `LastActivityUtc`) und EF-Core-Migration.

### ACP-Chat

- `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml` — Eintragsart-Symbole ohne explizite theme-taugliche Farbe; Templates `AgentMessageEntryTemplate`, `UserMessageEntryTemplate`, `ThoughtEntryTemplate` und `ToolCallEntryTemplate` enthalten die Symbol-`TextBlock`-Elemente in der linken Spalte; das Eingabefeld bindet `PromptInput` mit `UpdateSourceTrigger=PropertyChanged`.
- `src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs` — `SendPromptAsync` leert `PromptInput` aktuell erst nach Abschluss des awaits auf `_session.SendPromptAsync`; bildet Session-Events auf gerenderte Verlaufseinträge ab und führt Text-Chunks teilweise zusammen (hier ist die Zeitmarkenlogik voraussichtlich anzusiedeln).
- `src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs` — `SendPromptAsync` kapselt den kompletten Prompt-Turn und endet erst mit dem Turn-Ergebnis (`stopReason`).
- `src/Softwareschmiede/Infrastructure/Acp/AcpSessionEvent.cs` — enthält bereits `TimestampUtc` je normalisiertem Session-Ereignis.
- `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml.cs` — Template-Auswahl und Darstellung müssen um einen eigenen Zeitmarken-Eintrag ergänzt werden.

## Abläufe und Auslöser

- **Prompt-Übergabe als Aktivitätsauslöser:** Der Aktivitätszeitpunkt entsteht ausschließlich bei erfolgreicher Übergabe eines fachlichen Prompts an die Agentensitzung — nicht beim Klick/Versuch, nicht erst beim Turn-Ende, und auch bei später fehlschlagendem/abgebrochenem Turn weiterhin gültig. Fehlschlag der technischen Übergabe selbst zählt nicht als Aktivität und darf den formulierten Text im UI nicht verlieren.
- **Kein Aktivitätsauslöser:** eingehende Agentenantworten, Streaming-Chunks, Tool-Ausgaben, Heartbeats, Laufzeitstatuswechsel, technische Protokollinteraktionen (`session/load`, Abbruch, Permission-Nachrichten, Zugriffs-/Gesundheitsprüfungen), erfolglose Prompt-Versendungen.
- **Umsortierungslogik der Aufgabenliste:** Zwei parallel arbeitende Aufgaben verändern ihre Reihenfolge nur, wenn eine davon einen neuen fachlichen Prompt erhält — nicht aufgrund laufender Antwortausgaben. Reine Statuswechsel (Running/Waiting) sortieren nicht um. Beim Beenden eines CLI-Prozesses bleibt die zeitliche Position erhalten (kein Fallback-Sprung auf das Erstellungsdatum).
- **Prompt-Eingabe-Workflow:** Beim Absenden wird das Feld sofort nach erfolgreicher Übergabe geleert; der Folgeprompt kann während des laufenden Turns vorbereitet werden. Verhalten beim erneuten Absenden während eines laufenden Turns ist festzulegen und abzusichern (parallel, sequenzielle Queue oder verständliche Verhinderung).
- **Zeitmarken-Auslöser:** Jede sichtbare Verlaufsausgabe (inkl. lokaler Prompt-Ausgabe) löst eine Zeitmarke aus, wenn in ihrer Minute (lokale Benutzerzeit) noch keine angezeigt wurde. Bei Reattach/Hydratisierung werden Zeitmarken deterministisch aus dem Eventlog rekonstruiert.

## Konfiguration/Migration

Da `LastActivityUtc` persistiert werden muss, ist eine EF-Core-Migration erforderlich. Anforderungen:

- keine destruktiven Schemaänderungen,
- bestehende Installationen müssen upgrade-sicher bleiben,
- die Migration ist per EF-Core-CLI zu erzeugen,
- für Bestandsdaten ist ein kontrollierter Backfill zu definieren.

Sinnvoller Initial-Backfill, sofern keine bessere historische Promptinformation verfügbar ist:

```text
LastActivityUtc = LastCliStartUtc ?? CreatedAt
```

Falls verlässliche Prompt-Protokolle vorhanden sind, ist zu prüfen, ob stattdessen der letzte bekannte fachliche Promptzeitpunkt übernommen werden kann. Der Backfill muss explizit dokumentiert werden (gewählte Näherung und ihre Grenzen).

## Akzeptanzkriterien

### Aufgabenliste

1. Im Datums-Modus ist der Aktivitätszeitstempel das erste Sortierkriterium; die Priorität ist erst das zweite Kriterium.
2. Eine Aufgabe springt nicht mehr allein deshalb, weil ihr Status zwischen „läuft" und „wartet auf Eingabe" wechselt.
3. Nach dem Ende eines CLI-Prozesses bleibt die zeitliche Position der Aufgabe erhalten; es gibt keinen Fallback-Sprung auf das Erstellungsdatum mehr.
4. Das erfolgreiche Absenden eines fachlichen Prompts aktualisiert `LastActivityUtc`.
5. Empfangene Ausgaben, Streaming-Ereignisse, Heartbeats und technische Protokollinteraktionen aktualisieren `LastActivityUtc` nicht.
6. Zwei parallel arbeitende Aufgaben verändern ihre Reihenfolge nur dann, wenn eine davon einen neuen fachlichen Prompt erhält — nicht aufgrund laufender Antwortausgaben.
7. Bei gleichem Aktivitätszeitstempel ist die Reihenfolge deterministisch stabil.
8. Bestehende Datenbanken werden ohne Datenverlust migriert und erhalten einen dokumentierten Initialwert.

### Symbole

1. Im dunklen Theme sind alle Eintragsart-Symbole ohne Anstrengung erkennbar.
2. Im hellen Theme bleiben die Symbole ebenfalls gut lesbar.
3. Es wird keine feste Farbe verwendet, die nur in einem der beiden Themes funktioniert.
4. Die Sichtbarkeit ist mindestens manuell in beiden Themes zu verifizieren; soweit technisch sinnvoll möglich, soll ein automatisierter Test bzw. ein zentraler Style die Wiederverwendung der korrekten Ressource sichern.

### Prompt-Eingabe

1. Nach dem Absenden ist das Eingabefeld sofort leer, auch wenn der Agent anschließend noch lange arbeitet.
2. Während der Agent auf den vorherigen Prompt antwortet, kann bereits neuer Text eingegeben werden.
3. Schlägt die technische Übergabe fehl, bleibt der ursprüngliche Text erhalten oder wird wiederhergestellt.
4. Ein späterer Fehler oder Abbruch im bereits angenommenen Agenten-Turn führt nicht dazu, dass der abgesendete Text erneut im Eingabefeld erscheint.
5. Das Verhalten bei einem weiteren Sendeversuch während eines laufenden Turns ist definiert und durch Tests abgesichert.

### Zeitmarken

1. Vor der ersten Ausgabe einer neuen Minute erscheint genau eine Zeitmarke.
2. Mehrere Ausgaben innerhalb derselben Minute erzeugen keine weiteren Zeitmarken.
3. Bei schnell aufeinanderfolgenden Streaming-Chunks bleibt der Verlauf lesbar und wird nicht von Zeitstempeln überladen.
4. Nach einem erneuten Anhängen an eine bestehende Session erscheinen dieselben Zeitmarken an denselben Positionen wie im Live-Verlauf.
5. Ein laufender Ausgabestrom, der über eine Minutengrenze hinweg weitergeht, erhält für die neue Minute genau eine zusätzliche Zeitmarke.
6. Die Anzeige ist in beiden Themes lesbar.
7. Die Aufgabenlisten-Sortierung bleibt von diesen Ausgabezeitpunkten unberührt.

### Zu erstellende bzw. anzupassende Tests (aus dem Issue vorgegeben)

- Unit-Test der Sortdeskriptoren: Zeitstempel vor Priorität im Datums-Modus.
- Unit-/Integrationstest: erfolgreicher Prompt-Versand setzt `LastActivityUtc`.
- Unit-/Integrationstest: empfangene Ausgaben und Heartbeats verändern `LastActivityUtc` nicht.
- Unit-/Integrationstest: `LastActivityUtc` wird beim Beenden eines Laufs nicht zurückgesetzt.
- Test gegen verspätete/konkurrierende Schreibvorgänge: der Wert darf nicht rückwärtslaufen.
- Migrationstest bzw. Upgrade-Test gegen eine Bestandsdatenbank.
- Falls UI-sichtbar: konsolidierter E2E-Test der sichtbaren Reihenfolge ohne neue Einzeltestmethoden pro Teilaspekt.

## Explizite Nicht-Ziele

Das Issue benennt keine separat ausgewiesenen Nicht-Ziele. Aus den Anforderungen ergibt sich jedoch als belegte Abgrenzung:

- Eingehende Agentenantworten, Streaming-Chunks, Tool-Ausgaben, Heartbeats und technische Protokollinteraktionen aktualisieren `LastActivityUtc` **niemals** — sie sind ausdrücklich keine Aktivitätsquelle.
- Zeitmarken im Chat-Verlauf sind reine Anzeigeinformationen und dürfen weder `LastActivityUtc` noch die Aufgabenlistensortierung beeinflussen.
- `LastCliStartUtc` soll nicht weiter als semantische Quelle der Aktivitätssortierung verwendet werden (kein Sortierdatum mehr).
- Die Anpassung der gruppierten Listenmodi ist **nicht** automatisch im Scope — sie ist separat zu entscheiden (siehe offene Entscheidungen).
- Keine destruktiven Schemaänderungen in der Migration.

## Offene Fragen bzw. vor Implementierung zu treffende Entscheidungen

Aus dem Issue verbindlich als vor der Implementierung explizit zu entscheiden benannt:

1. **Gruppierte Listenmodi:** Sollen sie unverändert bleiben oder innerhalb ihrer Gruppen ebenfalls zuerst nach Aktivität und erst dann nach Priorität sortieren?
2. **Automatische Prompt-Klassen:** Welche aktualisieren `LastActivityUtc` konkret — initialer Analyse-Prompt eines neuen Issues, SCM-/Issue-/Pull-Request-Folgeprompts, zeitgesteuerte Prompts, Wiederholungs-/Retry-Prompts? Fachliche Leitlinie: nur echte neue Arbeitsaufträge oder neue fachliche Informationen zählen. Zusätzlich ist das Risiko zu bewerten, ob automatische Folgeprompts zu häufigem Umsortieren führen und eine Unterscheidung benutzerinitiiert/systeminitiiert nötig wird.
3. **Technischer Übergabepunkt:** Welcher Punkt ist je Session-/ACP-Implementierung die erfolgreiche Übergabe (z. B. erfolgreiches Schreiben des korrelierten `session/prompt`-Requests oder explizites Annahmesignal), und welche API-Änderung an `AcpSession.SendPromptAsync` bzw. seiner Aufrufschicht ist dafür nötig?
4. **Senden während laufendem Turn:** paralleles Senden, sequenzielle Queue oder verständliche Verhinderung? Das Vorbereiten des Folgeprompts muss in allen Varianten möglich bleiben.
5. **Backfill-Qualität:** Kann der Backfill aus verlässlichen Prompt-Protokollen verbessert werden, oder ist `LastCliStartUtc ?? CreatedAt` der beste verfügbare Initialwert? Die gewählte Näherung und ihre Grenzen sind zu dokumentieren.
6. **Zeitmarken-Formatierung:** Wie werden Zeitmarken bei Datumswechsel, Zeitzone/Sommerzeit und mehrtägigen Verläufen exakt formatiert?
