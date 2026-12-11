# Usability-Abschlussreview: Repositorybezogene Issue-Statistiken

**Status: Befunde vorhanden**

Geprüft wurde der finale Arbeitsbaumstand aus Sicht einer nicht-technischen Endanwenderin. Fachliche Grundlage war ausschließlich `requirement.md`; frühere Planungs- oder Review-Artefakte wurden nicht herangezogen.

## Befunde

### U1 — Hoch: Terminal fehlgeschlagene Aktualisierung wird fälschlich als automatische Wiederholung dargestellt und erzeugt eine Sackgasse

Nach wiederholten vorübergehenden Fehlern kann der Sync-State terminal auf `Failed` stehen, aber weiterhin einen zukünftigen `NextRetryUtc` enthalten (`server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRunner.cs:775-784`). Die Oberfläche wertet jedoch bereits jeden vorhandenen `NextRetryUtc` als ausstehende automatische Wiederholung:

- Der Refresh-Button wird deaktiviert und erklärt: „Ein neuer Versuch ist frühestens um … möglich; die Seite übernimmt ihn dann automatisch.“ (`server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:157-162`)
- Die Retry-Karte sagt ebenfalls: „Die Aktualisierung wird frühestens um … automatisch fortgesetzt; ein früherer erneuter Versuch ist nicht möglich.“ (`server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:240-251`)
- Der Leerzustand fordert entsprechend zum Warten auf den automatischen Versuch auf (`server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:185-198`).

Tatsächlich werden nur `Queued`, fälliges `WaitingForRetry` oder verwaiste `Running`-Leases automatisch wieder aufgenommen; `Failed` ist im Worker-Übergang nicht enthalten (`server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsStore.cs:477-488`). Gleichzeitig erhält ein terminal `Failed`-Zustand kein Meta-Refresh zum Retry-Zeitpunkt, weil dieses nur bei aktivem Lauf oder `WaitingForRetry` gesetzt wird (`server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsViewModelFactory.cs:103-123`).

**Endanwenderwirkung:** Die Nutzerin sieht eine deaktivierte Schaltfläche und die eindeutige Zusage, die Seite werde den Versuch automatisch übernehmen. In diesem Zustand passiert jedoch auch nach Erreichen der genannten Uhrzeit nichts, solange sie die Seite nicht eigenständig neu lädt oder erneut aufruft. Die vermeintlich richtige Handlung — abwarten — führt also in eine Sackgasse. Dies betrifft zentrale Fehlerfälle wie Rate-Limits, Netzwerkstörungen, Zeitüberschreitungen und GitHub-Serverfehler.

**Erwartbares Verhalten:** Die Oberfläche muss terminal gescheiterte Läufe mit Sperrfrist von echten automatischen Wiederholungen unterscheiden. Entweder wird der Lauf tatsächlich automatisch fortgesetzt, oder die Seite erklärt nachvollziehbar, dass bzw. wann die Nutzerin nach Ablauf der Sperrfrist selbst erneut aktualisieren muss.

### U2 — Mittel: Y-Achsenbeschriftungen sind bei kleinen Issue-Zahlen falsch positioniert oder fehlen

Die gemeinsame Achsenhilfe rundet ganzzahlige Tick-Beschriftungen und unterdrückt doppelte gerundete Werte positionsunabhängig (`server/Softwareschmiede.StatusServer/Statistics/Svg/SvgChartBuilder.cs:50-78`). Bei kleinen Wertebereichen entstehen dadurch sachlich falsche Achsen:

- Bei Maximalwert 1 werden Zwischenwerte wie 0,75 auf „1“ gerundet. Die Beschriftung „1“ erscheint dadurch an der 0,75-Linie, während die tatsächliche obere 1er-Gitlinie unbeschriftet bleibt.
- Bei Maximalwert 2 kann die Beschriftung „2“ an der 1,5-Linie erscheinen; die echte 2er-Linie oben bleibt wiederum unbeschriftet.
- Balken mit dem tatsächlichen Maximalwert ragen dann visuell über die höchste noch beschriftete Gitlinie hinaus.

Betroffen sind sowohl die Aufgabenentwicklung als auch die Altersstruktur, weil beide Renderer dieselbe Y-Achsenhilfe verwenden (`server/Softwareschmiede.StatusServer/Statistics/Svg/IssueActivityChartRenderer.cs:40-42`, `server/Softwareschmiede.StatusServer/Statistics/Svg/AgeDistributionChartRenderer.cs:38-45`).

**Endanwenderwirkung:** Gerade kleine oder wenig aktive Repositories — ein normaler und häufiger Fall — erhalten eine Diagrammachse, deren Zahlen nicht zu den Gitlinien passen. Die Nutzerin kann die Anzahl neuer, geschlossener oder alter Issues dadurch falsch ablesen oder dem Diagramm insgesamt misstrauen. Die versteckte Tabelle ist keine ausreichende Kompensation, weil die primäre visuelle Aussage selbst irreführt.

**Erwartbares Verhalten:** Achsenbeschriftungen müssen an den Gitlinien jeweils den tatsächlichen Wert dieser Linie nennen. Für kleine ganzzahlige Bereiche sollten die Tick-Schritte ganzzahlig gewählt oder weniger Ticks erzeugt werden, statt gerundete Zwischenwerte als falsche ganze Zahlen darzustellen.

## Geprüfte Bereiche ohne weiteren Befund

- **Datenstand und Zeitzone:** Letzte erfolgreiche Aktualisierung, fachlicher Datenstand, veraltete Stände und die lokale Serverzeitzone inklusive UTC-Offset sind sichtbar. (`RepositoryStatisticsPageComposer.cs:117-176`)
- **Fortschritt:** Status, aktueller Schritt, Startzeit und fachlich verständliche Zähler werden gezeigt; die fehlende Prozentangabe ist verständlich begründet. (`RepositoryStatisticsPageComposer.cs:214-235`)
- **PRG und Mehrfachauslösung:** Der manuelle Refresh nutzt Post/Redirect/Get; aktive Läufe und Sperrfristen deaktivieren die Schaltfläche mit Erklärung. Abgesehen von U1 sind die üblichen Queued-/Running-/Waiting-for-Retry-Zustände nachvollziehbar.
- **Handlungsanweisungen und Fehlerübersetzung:** Häufige Fehlerkategorien werden in verständliche deutsche Erklärungen übersetzt; technische Details sind zusätzlich, aber eingeklappt. (`RepositoryStatisticsPageComposer.cs:238-277`, `450-473`)
- **Kennzahlen und Begriffe:** Backlog, Bearbeitungszeit, Median, Schwelle und 30-Tage-Vergleich werden endanwenderverständlich erklärt; der Geltungsbereich der Kennzahlen ist benannt. (`RepositoryStatisticsPageComposer.cs:279-325`)
- **PR-Hinweis:** Der Ausschluss von Pull Requests ist direkt am Datenstand erkennbar, inklusive der Anzahl bewusst übersprungener Einträge. (`RepositoryStatisticsPageComposer.cs:122-128`)
- **Diagramme auf Desktop/Tablet:** Die Diagramme nutzen die verfügbare Breite; das Aktivitätsdiagramm behält auf schmalen Tablet-Breiten per horizontalem Scrollen eine Mindestbreite, statt unleserlich zusammengedrückt zu werden. Abgesehen von U2 sind Beschriftungen, laufender Monat und Legenden grundsätzlich erkennbar.
- **Farbunabhängige Unterscheidbarkeit:** Trendzustände haben Text und Symbole; neue/geschlossene Issues unterscheiden sich zusätzlich durch Position und Kontur; der Backlog ist als Linie benannt; Altersklassen stehen unmittelbar an den Balken.
- **SVG- und Tabellen-Zugänglichkeit:** Die SVGs haben `role="img"`, Titel und konkrete Textbeschreibung; vollständige Wertetabellen mit Zeilen- und Spaltenüberschriften sind vorhanden. (`SvgChartBuilder.cs:38-47`, `RepositoryStatisticsPageComposer.cs:343-375`)
- **Kontraste:** Die verwendeten Diagramm- und Statusfarben erreichen in Light- und Dark-Theme ausreichende Kontraste; auch die Trendfarben sind auf den Karten lesbar.
- **Touch-Ziele:** Die zentrale Refresh-Schaltfläche hat eine ausreichende Höhe; Statistik-Links und aufklappbare Tabellen erreichen mindestens die kompakte Mindestzielgröße und sind nicht farb- oder icon-only bedienbar.
- **Leerzustände:** Keine Statistikdaten, keine Issues, keine geschlossenen Issues und nicht berechenbare Bearbeitungszeiten erhalten verständliche Erklärungen. (`RepositoryStatisticsPageComposer.cs:179-212`, `279-325`)

## Ergebnis

**Befunde vorhanden — 2 Befunde** (1× hoch, 1× mittel).
