# Usability-Review: Repositorybezogene Issue-Statistiken

**Ergebnis: Befunde vorhanden**

Die Prüfung erfolgte aus Sicht einer nicht-technischen Endanwenderin auf Grundlage von `requirement.md`. Geprüft wurden der finale Endpunkt-/UI-Stand der Statistikseite, die Statistik-Links im Repository-Kontext, Leer-/Fortschritts-/Fehlerzustände, Datenstand und Zeitzone, Begriffserklärungen, PR-Hinweis, SVG-/Tabellen-Zugänglichkeit, Diagrammlesbarkeit, farbunabhängige Unterscheidung, Kontraste und Touch-Ziele. Produktiv- und Testdateien wurden nicht verändert.

## Befunde

### 1. Hoch — Im endgültig fehlgeschlagenen Rate-Limit-Zustand widersprechen sich die Handlungsanweisungen

**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:277-299` und `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:501-505`; `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRunner.cs:775-788`

Wenn ein Lauf nach mehreren erfolglosen Versuchen terminal auf `Failed` steht, erklärt die obere Fehlerkarte zutreffend, dass die Aktualisierung **nicht automatisch** wiederholt wird und nach Ablauf der Sperrfrist manuell neu gestartet werden muss. Der unmittelbar folgende erklärende Fehlertext für `rate-limit` oder `secondary-rate-limit` sagt gleichzeitig: „Bitte warten Sie den automatischen Wiederanlauf ab.“ Bei GitHub-Serverfehlern bleibt die Formulierung ebenfalls zustandsunscharf („automatischen Wiederanlauf ab oder … später erneut“).

**Auswirkung:** In genau dem Zustand, in dem die Nutzerin aktiv werden muss, kann sie stattdessen auf eine nicht stattfindende automatische Wiederholung warten. Das ist keine rein textliche Unschärfe, sondern eine handlungsblockierende Fehlinformation.

**Erwartung:** Die Fehlererklärung muss den tatsächlichen Zustand kennen oder zustandsneutral formuliert sein: bei `WaitingForRetry` auf die automatische Fortsetzung verweisen, bei `Failed` eindeutig auf den manuellen erneuten Versuch nach der Sperrfrist.

### 2. Mittel — Zentrale Fehleranweisungen setzen Administratorwissen und -zugang bei der Endanwenderin voraus

**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:503-508`

Bei Netzwerkfehlern wird die Nutzerin aufgefordert, „Netzwerk, DNS und Firewall des Servers“ zu prüfen. Bei Authentifizierung bzw. nicht sichtbarem Repository soll sie Token, App-Installation und Berechtigungen prüfen. Für eine nicht-technische Endanwenderin sind das keine ausführbaren Handlungsanweisungen; sie erfordern Server- oder Betreiberzugang und Fachwissen. Eine einfache Ausweichanweisung („später erneut versuchen“ bzw. „die Verwaltung des Statusservers mit den technischen Details kontaktieren“) fehlt in diesen Kategorien bzw. steht nicht an erster Stelle.

**Auswirkung:** Die Nutzerin weiß zwar ungefähr, dass etwas mit GitHub oder der Verbindung nicht stimmt, aber nicht, was sie realistisch tun kann. Die technischen Details sind zwar vorhanden, werden jedoch nicht eindeutig als Weitergabe an die zuständige Betreiberrolle eingeordnet.

**Erwartung:** Endnutzernahe Fehlertexte sollten zuerst die für die Rolle ausführbare Handlung nennen; DNS/Firewall/Token/App-Installation gehören als optionaler Hinweis für die betreibende Person in die technischen Details oder werden ausdrücklich an diese Rolle adressiert.

### 3. Mittel — Wichtige Links sind vor allem im Dark Theme farblich nicht ausreichend als interaktiv unterscheidbar

**Bezug:** `server/Softwareschmiede.StatusServer/Pages/PageShell.cs:224`; `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:98-101`; `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs:435-480` und `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs:703-705`

Alle Links erben global `text-decoration:none`. Die neue Statistikseite nutzt dies unmittelbar für „Auf GitHub öffnen“, die Statistik-Links im Repository-Kontext und den Rücklink der 404-Seite. Für `.ext-link` und `.stat-link` gibt es weder Unterstreichung noch eine sonstige dauerhafte nichtfarbliche Interaktionsmarkierung; auch Hover/Fokus ergänzen kein konsistentes Unterstreichen. Im Dark Theme beträgt der Kontrast zwischen Linkblau (`--accent:#8faaff`) und normalem Text (`--fg:#e2e9f8`) nur etwa **1,84:1**. Ohne Unterstreichung oder eine andere Formmarkierung ist die Interaktivität damit insbesondere im Dark Theme nicht zuverlässig erkennbar.

**Auswirkung:** Gerade auf Tablets ohne Hoverzustand ist nicht zuverlässig erkennbar, dass diese Texte bedienbare Aktionen sind. Das berührt das ausdrückliche Erscheinungsbild-Kriterium, dass Farbe nicht das einzige Unterscheidungsmerkmal sein darf; zugleich ist die Bedienbarkeit wichtiger Navigationsaktionen betroffen.

**Erwartung:** Zumindest aktionsrelevante Inline-/Statistiklinks benötigen eine dauerhafte Unterstreichung oder eine andere eindeutige, nichtfarbliche Interaktionsmarkierung; Hover/Fokus sollten zusätzlich konsistent sichtbar sein.

### 4. Niedrig — Das Glossar beschreibt die Trendschwelle am Grenzwert falsch

**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:343-348`; `server/Softwareschmiede.StatusServer/Statistics/Calculation/RepositoryStatisticsCalculator.cs:211-218`

Das Glossar sagt, der Backlog gelte erst dann als wachsend oder schrumpfend, wenn er sich „um mehr als“ die Schwelle verändert habe. Die festgelegte und implementierte Regel verwendet jedoch `delta >= schwelle` bzw. `delta <= -schwelle`; ein exakt erreichtes Schwellenissue ist daher bereits wachsend/schrumpfend.

**Auswirkung:** Im Grenzfall kann die Oberfläche beispielsweise „Wachsend (+1)“ bei „Schwelle: ±1“ zeigen, obwohl das Glossar „mehr als 1“ verlangt. Das ist eine kleine, aber reale Verständnisinkonsistenz an einer erklärten Kernkennzahl.

**Erwartung:** Das Glossar sollte „um mindestens diese Anzahl“ oder „um diese Anzahl oder mehr“ formulieren.

### 5. Niedrig — Ein bereits begonnener, zwischenzeitlich wartender Lauf wird als „wartet auf Start“ bezeichnet

**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:464-470`; `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRunner.cs:125-130` und `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRunner.cs:832-845`

Der Runner unterbricht lange Scans budgetbedingt kontrolliert und setzt sie zur Fortsetzung erneut auf `Queued`. Die Fortschrittsanzeige zeigt in diesem Zustand weiterhin bereits verarbeitete Issues und teilweise einen früheren Startzeitpunkt, übersetzt `Queued` aber unverändert als „wartet auf Start“.

**Auswirkung:** Bei großen Repositories entsteht wiederholt der widersprüchliche Eindruck, der Lauf habe noch nicht begonnen, obwohl sichtbar bereits Daten verarbeitet wurden. Die Nutzerin kann den Fortschritt dadurch schwerer einordnen; eine falsche Aktion ist zwar nicht direkt zu erwarten, weil die Schaltfläche gesperrt ist.

**Erwartung:** Bei vorhandenem `ScanStartedUtc` oder bereits gezählten verarbeiteten Issues sollte der Status als „wartet auf Fortsetzung“ bzw. „wird gleich fortgesetzt“ dargestellt werden; nur ein wirklich noch nicht begonnener Lauf sollte „wartet auf Start“ heißen.

## Geprüfte Bereiche ohne weiteren Befund

- **Datenstand und Zeitzone:** Letzte erfolgreiche Aktualisierung, Datenstand der Issues, lokale Serverzeit samt UTC-Offset und Veraltungshinweis sind sichtbar und verständlich angeordnet.
- **Fortschritt:** Schritt, verarbeitete Issues, PR-Ausschlusszähler und die Erklärung der fehlenden Prozentangabe sind nachvollziehbar; die Aktualisierungsschaltfläche ist während aktiver oder gesperrter Läufe deaktiviert und begründet dies.
- **Leerzustände:** Kein Datenstand, keine Issues, keine geschlossenen Issues und nicht berechenbare Bearbeitungszeiten werden verständlich unterschieden.
- **Kennzahlen und PR-Hinweis:** Kennzahlen erhalten einen Geltungsbereich; Backlog, Bearbeitungszeit, Median, Schwelle und 30-Tage-Vergleich werden erklärt. Der PR-Ausschluss ist prominent erkennbar.
- **Diagramme:** Die inline eingebetteten SVGs besitzen `role="img"`, Titel und konkrete Datenbeschreibung; zusätzliche Datentabellen sind vorhanden und semantisch brauchbar. Monats- und Altersklassenbeschriftungen sowie numerische Achsenticks sind vorhanden und im Zusammenhang mit Überschrift/Legende verständlich.
- **Lesbarkeit Desktop/Tablet:** Das Aktivitätsdiagramm behält eine Mindestbreite mit horizontalem Scrollen statt unlesbar verkleinert zu werden; die Kennzahlen brechen auf Tablet-Breiten sinnvoll um. Der laufende Monat ist durch Kontur und Text gekennzeichnet.
- **Farbunabhängige Datenunterscheidung:** Trendzustände sind zusätzlich durch Text und Symbole unterscheidbar; im Aktivitätsdiagramm werden Balkenposition/Kontur erklärt, die Backlog-Linie ist formell von den Balken unterschieden, und Altersklassen sind direkt beschriftet.
- **Kontraste und Touch-Ziele:** Die geprüften Diagramm- und Statusfarben sind in Light/Dark grundsätzlich kontraststark. Die Aktualisierungsschaltfläche erreicht eine Touch-Höhe von 44 px; die Statistik-/Tabellen-Disclosure-Elemente sind zumindest gepolstert.

## Gesamturteil

Die erste Version ist fachlich weitgehend verständlich und deckt die geforderten Zustände sichtbar ab. Vor einer unveränderten Freigabe sollten insbesondere die widersprüchliche Retry-Anweisung im terminalen Fehlerzustand und die nicht zielgruppengerechten Fehlerhandlungsanweisungen korrigiert werden. Insgesamt wurden **5 Befunde** festgestellt: **1× hoch, 2× mittel, 2× niedrig**.
