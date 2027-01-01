# Usability-Review — Schritt 7: Orchestrierer-Batching (2-Sekunden-Sammelfenster)

Prüfstand: Branch `projekt-ereignisverarbeitung-schritt-7-batching`, HEAD `4c3d54a5`.
Geprüfte Stellen: `docs/help/projekte/orchestrierung-betrieb.md` (:13, :82), `docs/help/projekte/architektur.md` (:171–175), `docs/help/plugins/copilot-acp-orchestrierung.md` (Batch-Disziplin im Abschnitt „Projektverankerte Orchestrierungs-Session"), `docs/RELEASE_NOTES.md` (en :14, de :87), Querschnittsprüfung auf Widersprüche in den übrigen Hilfeseiten.

## Positivbefunde

1. **Fachlich korrekt und überall deckungsgleich.** Alle vier dokumentierten Stellen beschreiben dasselbe Modell mit denselben verbindlichen Kennzahlen: festes, nicht gleitendes Fenster, höchstens 2 Sekunden, verankert an der durable Aufnahme des ältesten wartenden Ereignisses, keine Zusatzverzögerung für gealterten Backlog / Recovery / volle Batches, Zwischenprompt-Vorrang. Die Betriebsgrenzen-Tabelle (`orchestrierung-betrieb.md:82`) enthält denselben Vertrag in Kurzform — keine Drift zwischen Fließtext und Tabelle.
2. **Ehrlich statt beschönigend.** Die Doku behauptet nicht „keine Verzögerung", sondern benennt die Verzögerung exakt und begründet ihren Nutzen (gemeinsame Zustellung aufeinanderfolgender Ereignisse statt versehentlicher Einzelfolgezustellungen). Das ist für einen Betriebs-/Grenzen-Text die richtige Ehrlichkeit.
3. **Keine Widersprüche zu Bestandsdoku.** Querschnittssuche nach Zusagen wie „sofort", „in Echtzeit", „unmittelbar zugestellt", „ohne Verzögerung" über `docs/help/`: kein Treffer verspricht eine sofortige Ereignisverarbeitung. Die „sofort"-Treffer betreffen ausschließlich UI-Verhalten (Filterung, Seitenleisten-Refresh, Schalterwirkung) — dort ist „sofort" korrekt und wird durch das Sammelfenster nicht tangiert. Es gibt also **keine** Stelle, an der ein Anwender eine Erwartung aufbaut, die die 2 Sekunden enttäuschen würden.
4. **Release Notes de/en konsistent.** Beide Sprachfassungen stehen in der jeweils richtigen Sektion („What's New" :14 / „Neuerungen" :87), beschreiben Fenstergröße, Verankerung, Zweck und die Unverändertheit von Sequenztreue, 32/1-MiB-Grenzen und Injection-Schutz in gleichem Umfang. Die deutsche Fassung ist keine verkürzte Übersetzung.
5. **Verständlichkeit des Kernsatzes.** Die Formulierung „damit unmittelbar aufeinanderfolgende Ereignisse desselben Vorgangs gemeinsam den Orchestrierer erreichen" erklärt das *Warum* in Anwenderlogik — das gelingt und ist die wichtigste usability-relevante Information dieses unsichtbaren Schritts.

## Befunde

### Klein (nitpick)

- **„Batch" ist nicht eingeführt.** `orchestrierung-betrieb.md:13` verwendet „als Batch zugestellt" erstmals ohne jede Erklärung; erst die Grenztabelle (:81) quantifiziert den Begriff. Da die Hilfeseiten ein technisch interessiertes, aber nicht notwendig entwicklerisches Publikum ansprechen, wäre ein einmaliges „(Paket mehrerer Ereignisse)" beim Erstgebrauch hilfreich. In der Anwenderoberfläche selbst taucht „Orchestrierungsbatch" zusätzlich als Aktivitätstext auf (`orchestrierung-ui.md:10`) — dort steht der Begriff ganz ohne Kontext. Angesichts des insgesamt technischen Sprachniveaus der Orchestrierungs-Doku akzeptabel, aber der einzige echte Jargon-Punkt des Schritts.
- **„Sammelfenster" ist als Kompositum selbsterklärend** und braucht keine weitere Glosse — kein Befund, nur zur Klarstellung des Jargon-Checks: das deutsche Wort ist gut gewählt; die technischen Zusätze „fest, nicht gleitend" sind für den Anwender allerdings nur halb verständlich (was heißt „nicht gleitend"?). Der folgende Halbsatz „wird durch spätere Ereignisse nicht verlängert" (:13) übersetzt den Fachbegriff aber unmittelbar in Alltagssprache — die Verständnislücke schließt sich also im selben Satz. Deshalb kein eigener Befund, sondern Bestandteil des Positivbefunds 5.

### Hinweis (kein Mangel)

- **Anwendersichtbarkeit bewusst null — und die Doku spiegelt das korrekt.** Die anwenderseitigen Seiten (`orchestrierung-ui.md`, `ablauf-anwender.md`) erwähnen das Sammelfenster nicht. Das ist angemessen: 2 Sekunden liegen weit unterhalb der ohnehin bestehenden Latenzen (minütliche Hintergrundprüfung, Agenten-Verarbeitungszeit), und die Statuszeile kann das Fenster gar nicht sichtbar machen. Es besteht kein Erklärungsbedarf an der Oberfläche; die Angabe gehört genau dorthin, wo sie steht (Betrieb/Grenzen, Architektur, Release Notes).
- **Relevanz der 2 Sekunden für den Anwender:** praktisch keine. Selbst im ungünstigsten Fall (einzelnes isoliertes Ereignis) ist die Zusatzlatenz 2 s gegenüber einer Agenten-Verarbeitungszeit im Minutenbereich vernachlässigbar; im günstigen Fall (Burst eines Vorgangs, z. B. Push + PR-Ereignisse) *verbessert* das Fenster die wahrgenommene Qualität, weil der Orchestrierer den Vorgang in einem Stück sieht statt nacheinander. Keine Doku-Stelle erweckt eine gegenteilige Erwartung.

## Gesamturteil

**Freigabe aus Usability-Sicht.** Der Schritt ist anwendersichtbar praktisch unsichtbar, und die Doku behandelt ihn genau so: ehrlich und präzise an den richtigen (technischen) Stellen, ohne falsche Sofort-Versprechen an den anwenderseitigen Stellen. Einzige kleine Verbesserungsoption: einmalige Erläuterung des Begriffs „Batch" bei Erstgebrauch.
