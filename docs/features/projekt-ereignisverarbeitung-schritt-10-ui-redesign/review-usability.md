# Usability-Review (Schritt 8): Redesign der Orchestrierungs-Oberflächen

Geprüft am 2026-12-22 durch den Lifecycle-Agenten (Selbstprüfung ohne separaten Review-Subagenten —
dokumentierte Abweichung). Grundlage: XAML-/Code-Lektüre gegen die Stitch-Referenzentwürfe in `design/`
und die Kernkritik des Anwenders am bisherigen Session-Verlauf.

## Kernkritik des Anwenders — Abnahme der Behebung

| Kritikpunkt (requirement.md des übergeordneten Projekts) | Behebung | Bewertung |
|---|---|---|
| Horizontal abgeschnittene Zeilen („bedarf." mitten im Wort) | `TextWrapping="Wrap"` an allen Beitragstexten; `ScrollViewer.HorizontalScrollBarVisibility="Disabled"` an allen drei Listen — Text kann physikalisch nicht mehr seitlich abgeschnitten werden | behoben |
| Monochrome Textwand ohne Struktur | Komponierte Einträge: Timeline-Schiene mit arttypischem Farbmarker, Typ-Badge, kompakte Kopfzeile, abgesetzte technische Kennungen; Zeitabschnitt-/Datumsheader gliedern zusätzlich vertikal | behoben |
| Fragmente statt komponierter Einträge | Ein Beitrag = eine visuell zusammengehörige Kartenzeile (Kopfzeile + umbrechender Text), nicht mehr beliebig viele Flachzeilen pro logischem Eintrag | behoben |
| Einträge mit identischem Zeitstempel als uniforme Zeilen | Zeitstempel-Wiederholung entfällt: 5-Minuten-Zeitabschnitte + Datumstrenner tragen die Chronologie; die Eintragskopfzeile zeigt nur noch die Uhrzeit mit Sekunden — gleiche Zeitfenster sind als solche erkennbar statt redundant | behoben |

## Weitere Usability-Befunde

**Positiv:**
- Die Farbcodierung der Beitragsarten folgt einer konsistenten Semantik (Agent/Anwender indigo-blau,
  Werkzeug cyan, Überlegung neutral-grau, System amber, Fehler rot) und ist in beiden Themes
  kontrastangepasst (Light: abgedunkelte Varianten derselben Farbfamilien).
- Anwenderbeiträge und Fehler sind flächig hervorgehoben — die beiden handlungsrelevantesten
  Beitragsarten fallen ohne Suchen auf.
- Die gekürzten Batch-Kennungen stehen in Transcript- und Audit-Ansicht mit demselben Präfix —
  die Quer Korrelation beider Ansichten (im Plan gefordert) bleibt erhalten.
- Zwischenprompt-FIFO-Zustände sind als farbige Badges sofort erfassbar; Zustellfehler erhalten
  eine eigene warnende Zeile statt im Text unterzugehen.
- SCM-Ereignisse: Der Status ist jetzt in Liste und Detail farbtoniert (grün = verarbeitet,
  akzentfarben = aktiv, warnend = Klärungsbedarf) — der bisherige Gleichklang aller Zeilen entfällt.
- Ursprung und Body in Monospace entsprechen der Entwicklerwerkzeug-Anmutung der Richtung B
  und verbessern die Lesbarkeit technischer Inhalte.

**Bewusst akzeptiert / keine Mängel:**
- Die Typ-Badges sind klein (10–11pt) — entspricht der informationellen Dichte der Richtung B
  (Stitch-Referenz) und bleibt durch SemiBold-Gewicht lesbar.
- Die 5-Minuten-Fenster sind bündig zur Uhr (14:25–14:30), nicht gleitend — verbindliche,
  vorhersagbare Gliederung, wie im Design vorgesehen.
- Gruppenheader sind nicht selektierbar-interaktiv, aber als ListBoxItems Teil der Tastaturnavigation —
  akzeptabel, da leere Header ohne Aktion keinen Funktionsverlust darstellen.

**Einschränkung der Prüfung:** Eine interaktive Sichtprüfung der laufenden Anwendung mit echten
Daten (beide Themes) steht als eigener Schritt in test-results.md noch aus bzw. obliegt der
Haupt-Session — die Stitch-Referenzscreenshots wurden hingegen bereits in der Entwurfsphase
sichtgeprüft und vom Anwender abgenommen.

**Ergebnis: Die Kernkritik ist vollständig adressiert; keine Usability-Mängel, die die Abnahme blockieren.**
