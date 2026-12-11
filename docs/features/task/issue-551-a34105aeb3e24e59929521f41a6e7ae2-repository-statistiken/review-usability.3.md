# Usability-Review: Repositorybezogene Issue-Statistiken

**Ergebnis: Befunde vorhanden**

**Prüfstand:** aktueller Arbeitsbaum, Branch `task/issue-551-a34105aeb3e24e59929521f41a6e7ae2-repository-statistiken`  
**Perspektive:** nicht-technische Endanwenderin; fachliche Grundlage ausschließlich `requirement.md`  
**Prüfumfang:** serverseitig gerenderte Statistikseite, Statistik-Einstiege in der Statusübersicht, Refresh-/PRG-Zustände, Fortschritt und Fehlerzustände, Light-/Dark-Theme sowie Desktop- und Tablet-Breiten. Die Seite wurde zusätzlich mit beispielhaften Daten in 1366-, 768- und 600-Pixel-Breite stichprobenartig gerendert.

## Bewertung

Die Seite ist insgesamt verständlich aufgebaut und erfüllt bereits wichtige Grundlagen: Datenstand und Serverzeitzone werden sichtbar ausgewiesen, Pull Requests werden explizit als nicht mitgezählt benannt, der Fortschritt erklärt die fehlende Prozentangabe, Fehler werden verständlich und farbsemantisch dargestellt, der Refresh-Button wird mit Begründung deaktiviert, die Diagramme besitzen SVG-Titel/-Beschreibungen sowie Tabellenalternativen, und die geprüften Kontraste sind in Light- und Dark-Theme überwiegend ausreichend.

Dennoch bestehen die folgenden konkreten Verständnis- und Bedienungsnachteile.

## Befunde

### 1. Mittel – Widersprüchliche Handlungsanweisung bei erster Aktualisierung mit ausstehendem Wiederanlauf

**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:67-72`, `:152-176`, `:206-220`

Wenn die Erstbefüllung fehlgeschlagen ist, noch kein Snapshot existiert und ein Rate-Limit-Wiederanlauf in der Zukunft liegt, zeigt die Seite gleichzeitig:

- einen deaktivierten Button „Aktualisierung derzeit gesperrt“ mit dem Hinweis, dass ein früherer Versuch nicht möglich ist,
- eine Wiedanlauf-Karte „Die Aktualisierung wird ... automatisch fortgesetzt“,
- und den Leerzustand „Starten Sie die Aktualisierung über die Schaltfläche ‚Jetzt aktualisieren‘.“

Die letzte Anweisung ist in diesem Zustand nicht ausführbar und widerspricht der automatischen Fortsetzung. Eine nicht-technische Anwenderin kann daraus nicht erkennen, ob sie warten oder etwas tun soll. Zusätzlich sagen die verständlichen Fehlertexte teilweise „die gespeicherten Daten bleiben erhalten“, obwohl im Erstbefüllungsfall noch keine gespeicherten Statistikdaten existieren (`RepositoryStatisticsPageComposer.cs:414-422`).

**Erwartbares Verhalten:** Der Leerzustand berücksichtigt Retry-/Fehlerzustände. Bei ausstehendem Wiederanlauf sollte er sinngemäß „Bitte warten Sie den automatischen erneuten Versuch ab“ sagen; eine manuelle Klickanweisung sollte nur erscheinen, wenn die Schaltfläche tatsächlich verfügbar ist.

### 2. Mittel – Kennzahlen lassen Zeitraum und zentrale Fachbegriffe unklar

**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:247-280`, `:364-369`; Berechnungsgrundlage `server/Softwareschmiede.StatusServer/Statistics/Calculation/RepositoryStatisticsCalculator.cs:28-61`

Die Kennzahlenkarten nennen nur „Geschlossene Issues“, „Ø Bearbeitungszeit“ und „Median Bearbeitungszeit“. Die Berechnung verwendet alle synchronisierten Issue-Stammdaten, während das unmittelbar folgende Diagramm ausdrücklich nur zwölf Monate zeigt. Auf der Seite fehlt eine Angabe wie „insgesamt / seit Beginn der Synchronisation“. Dadurch kann eine Anwenderin die Kennzahlen fälschlich auf denselben Zwölfmonatszeitraum beziehen.

Außerdem erklärt das Glossar Backlog, Bearbeitungszeit und 30-Tage-Vergleich, nicht aber „Median“ und die Bedeutung der angezeigten „Schwelle“. Gerade der Unterschied zwischen Durchschnitt und Median ist für die Interpretation der zwei nebeneinander stehenden Bearbeitungszeiten wesentlich.

**Erwartbares Verhalten:** Die Karten oder der Glossar-Abschnitt nennen den Geltungsbereich der Kennzahlen und erklären „Median“ sowie die Trendschwelle in einfacher Sprache.

### 3. Mittel – Aufgabenentwicklungs-Diagramm wird auf schmalen Tablet-Breiten zu klein und überladen

**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/Svg/IssueActivityChartRenderer.cs:13-14`, `:64-83`, `:92-95`; `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:510-513`, `:541`

Das Aktivitätsdiagramm ist intern fest auf 720 × 300 SVG-Einheiten ausgelegt und skaliert mit der Kartenbreite. Bei etwa 600 Pixel Viewport-Breite beträgt die verfügbare Innenbreite nur noch ungefähr 560 CSS-Pixel. Die im SVG auf 9–10 Einheiten gesetzten Wert- und Achsenbeschriftungen werden dadurch auf ungefähr 7–8 CSS-Pixel verkleinert. Monatslabels, Backlog-Werte und der Hinweis „laufender Monat (unvollständig)“ wirken dann sehr klein und teilweise gedrängt; die Kerninformation des Diagramms ist auf schmalen Tablets nur noch mit Mühe lesbar.

Die vorhandene Tabelle ist eine wichtige Alternative, ändert aber nichts daran, dass das geforderte Diagramm selbst auf Tablet-Breiten lesbar bleiben soll.

**Erwartbares Verhalten:** Für schmale Breiten sollte das Diagramm entweder eine Mindestbreite mit horizontalem Scrollen erhalten, Beschriftungen adaptiv reduzieren/vergrößern oder ein eigenes kompaktes Tablet-Layout nutzen.

### 4. Mittel – Neue/geschlossene Issues sind im Diagramm praktisch nur über Farbe zugeordnet

**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/Svg/IssueActivityChartRenderer.cs:61-62`, `:105-110`

Neue und geschlossene Issues werden als zwei gleichförmige, unbeschriftete Rechteckbalken je Monat gezeichnet. Die Legende besteht aus Farbkästchen plus Text, benennt aber keine zusätzliche positions- oder formbasierte Zuordnung (z. B. „links/rechts“ oder unterschiedliche Muster/Konturen). Für eine farbfehlsichtige Anwenderin ist daher nicht zuverlässig erkennbar, welcher Balken welcher Serie entspricht. Die rote Backlog-Linie ist dagegen bereits durch ihre Form unterscheidbar; das Altersdiagramm besitzt direkte Achsenlabels.

**Erwartbares Verhalten:** Mindestens eine farbunabhängige Zuordnung innerhalb des Diagramms, etwa direkte Serienbeschriftung, unterschiedliche Muster/Konturen oder ein ausdrücklicher Hinweis auf die feste Links-/Rechts-Position in der Legende.

### 5. Niedrig – Mehrere sekundäre Touch-Ziele unterschreiten eine komfortable Tablet-Zielgröße

**Bezug:** Einstiege in `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs:225-230`, `:318-323`, `:435-436`; Tabellen-Disclosure in `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:300`, `:327`, `:558-560`

Der primäre Refresh-Button erreicht durch `min-height:44px` eine gute Touch-Größe. Die Statistik-Links in der Statusübersicht sind dagegen ungepolsterte Inline-Textlinks; im Katalog stehen sie in einer eigenen Tabellenzelle, ohne dass die Zellpolsterung zur klickbaren Fläche gehört. Die `<summary>`-Zeilen für die Tabellenalternativen sind in der gerenderten Seite nur etwa 19 CSS-Pixel hoch. Beides liegt unter dem verbreiteten Mindestziel von 24 CSS-Pixeln und ist auf Tablets deutlich schwerer zu treffen als der Hauptbutton.

**Erwartbares Verhalten:** Statistik-Einstiege und Disclosure-Controls erhalten ausreichendes Padding bzw. eine Mindesthöhe, ohne ihr textliches Erscheinungsbild grundlegend zu ändern.

## Nicht als Befund gewertet

- Die automatische Aktualisierung während eines Laufs ist als Meta-Refresh JavaScript-frei umgesetzt und im Fortschrittstext erkennbar erklärt.
- PRG-Meldungen nach dem manuellen Refresh sind semantisch unterschieden (Erfolg/Info/Warnung) und der Buttonzustand wird textlich begründet.
- Der Pull-Request-Hinweis ist an prominenter Stelle und zusätzlich im Fortschritt vorhanden.
- Die SVGs enthalten `role="img"`, Titel, konkrete Datenbeschreibung und ergänzende Tabellen; die Altersklassen sind direkt beschriftet.
- Die stichprobenartig geprüften Farbkontraste der Statuskarten, Diagrammfarben und Theme-Texte sind in Light und Dark ausreichend.

**Anzahl der Befunde:** 5 (4 × Mittel, 1 × Niedrig)
