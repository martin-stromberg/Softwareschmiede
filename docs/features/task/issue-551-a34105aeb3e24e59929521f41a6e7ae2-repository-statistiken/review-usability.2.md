# Usability-Review: Repositorybezogene Issue-Statistiken

**Status:** Befunde vorhanden

**Perspektive:** nicht-technische Endanwenderin, die den Statusserver über die vorhandenen Links nutzt und keine internen Begriffe, IDs oder GitHub-Mechaniken kennt.

**Geprüfter Stand:** aktueller Arbeitsbaum auf `task/issue-551-a34105aeb3e24e59929521f41a6e7ae2-repository-statistiken`. Grundlage war ausschließlich `requirement.md` als fachliche Eingabe; geprüft wurden die aktuell implementierten Endpunkte, die server-gerenderte HTML-/CSS-/SVG-Ausgabe sowie gerenderte Desktop- und Tablet-Beispiele.

## Befunde

### 1. Veraltete Erfolgsmeldung überlebt den automatischen Refresh und den Abschluss der Aktualisierung

**Schweregrad:** Mittel  
**Bezug:** `server/Softwareschmiede.StatusServer/Endpoints/RepositoryStatisticsEndpoints.cs:99-114`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsViewModelFactory.cs:145-159`, `server/Softwareschmiede.StatusServer/Pages/PageShell.cs:381-384`

Nach „Jetzt aktualisieren“ leitet der Endpunkt auf `/repositories/{id}/statistics?m=statistics-refresh-queued` um. Der Meta-Refresh lädt anschließend dieselbe URL inklusive Query erneut. Dadurch bleibt die Einmalmeldung „Die Aktualisierung wurde eingereiht und startet in Kürze.“ während des gesamten Laufs sichtbar — und auch auf der letzten automatisch nachgeladenen Seite, wenn die Aktualisierung bereits abgeschlossen ist. Da dann kein weiterer Refresh erfolgt, steht die veraltete Meldung dauerhaft über den fertigen aktuellen Daten.

Aus Endanwendersicht widerspricht die grüne Meldung dem sichtbaren Endzustand: Die Daten sind fertig, aber die Seite behauptet weiterhin, die Aktualisierung starte erst in Kürze. Entsprechendes gilt für die Meldungen „läuft bereits“ und „frühestens … möglich“, wenn sich der Zustand inzwischen geändert hat.

### 2. Die Zeitzone ist vor dem ersten erfolgreichen Datenstand nicht erkennbar, obwohl lokale Uhrzeiten angezeigt werden

**Schweregrad:** Mittel  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:115-128`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:145-148`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:167-181`

Der Hinweis „Alle Uhrzeiten in lokaler Serverzeit …“ wird nur im Snapshot-Zweig ausgegeben. Gerade bei der Erstbefüllung oder bei einem Fehler vor dem ersten erfolgreichen Stand fehlt er. In genau diesen Zuständen zeigt die Seite aber bereits lokale Zeiten, z. B. „Gestartet“, „Technischer Fehlertext (…)" und den frühesten Wiederanlaufzeitpunkt.

Eine Endanwenderin kann dann nicht beurteilen, in welcher Zeitzone diese Angaben zu lesen sind — insbesondere wenn Server und Benutzerin nicht in derselben Zeitzone liegen.

### 3. „Jetzt aktualisieren“ bleibt auch dann unverändert klickbar, wenn die Aktion aktuell nicht ausgeführt werden kann

**Schweregrad:** Mittel  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:130-137`, `server/Softwareschmiede.StatusServer/Endpoints/RepositoryStatisticsEndpoints.cs:86-105`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRequestService.cs:91-109`

Die Schaltfläche wird während eines laufenden Laufs und auch während einer gesperrten Wiederholungsfrist immer als aktive Aktion „Jetzt aktualisieren“ dargestellt. Tatsächlich startet sie dann keine Aktualisierung, sondern erzeugt erst nach dem Klick eine Rückmeldung wie „Für dieses Repository läuft bereits eine Aktualisierung.“ oder „… nicht möglich“.

Während der Erstbefüllung ist das besonders irritierend: Oben steht bereits „Aktualisierung läuft“, daneben bleibt aber eine primäre Schaltfläche aktiv, die genau das nicht tut. Eine nicht verfügbare Aktion sollte deaktiviert, um beschriftet („Aktualisierung läuft …“) oder zumindest unmittelbar an der Schaltfläche erklärt werden, nicht erst nach dem Fehlversuch.

### 4. Während einer automatischen Wiederholung können sich „läuft“ und „derzeit nicht möglich“ gleichzeitig widersprechen

**Schweregrad:** Mittel  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:42-50`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:140-190`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsStore.cs:282-294`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRunner.cs:661-664`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRunner.cs:741-779`

`NextRetryUtc` wird beim erneuten Lease-Erwerb nicht zurückgesetzt, sondern erst beim erfolgreichen Abschluss. Die Seite zeigt daher während eines bereits wieder laufenden Retry-Laufs gleichzeitig:

- „Aktualisierung läuft“ mit Status „läuft“ und
- die Fehlerkarte „Aktualisierung derzeit nicht möglich“.

Für eine Endanwenderin ist nicht erkennbar, welcher Zustand gilt. Die letzte Fehlerursache darf gern sichtbar bleiben, sollte dann aber als „Letzter Versuch fehlgeschlagen — Wiederholung läuft jetzt“ eingeordnet werden.

### 5. Fehler- und Blockadehinweise wirken visuell wie Erfolgsmeldungen oder sind gar nicht als Fehlerzustand hervorgehoben

**Schweregrad:** Mittel  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:37`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:164-190`, `server/Softwareschmiede.StatusServer/Pages/PageShell.cs:185-187`, `server/Softwareschmiede.StatusServer/Endpoints/StatusMessages.cs:101-103`

Die PRG-Meldungen werden immer mit dem Standard-`msg`-Styling gerendert. Dieses ist grün/erfolgsartig; es gibt im Statistik-ViewModel keine Unterscheidung zwischen Erfolg, neutraler Information und Blockade. Dadurch erscheinen auch „läuft bereits“ und „ist frühestens … nicht möglich“ visuell wie positive Bestätigungen.

Zusätzlich benutzt die Karte für eine fehlgeschlagene Aktualisierung mit älterem Datenstand den Text „Letzte Aktualisierung fehlgeschlagen …“ ebenfalls in einer grünen `msg`-Box. Die Klasse `stat-error` hat in `StatisticsCss` keine eigene Fehlergestaltung; die eigentliche Fehlerkarte ist daher optisch kaum von einem normalen Inhalt zu unterscheiden.

### 6. Grün- und Orangetöne der Trend-/Diagrammfarben sind im Light-Theme kontrastschwach

**Schweregrad:** Mittel  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:429-454`

Auf weißem Kartenhintergrund erreichen zentrale Farben nur sehr geringe Kontraste:

- `#22c55e` (schrumpfend/grün): ca. 2,28:1
- `#f59e0b` (stabil/orange): ca. 2,15:1
- `#84cc16` (Altersklasse 8–30 Tage): ca. 1,98:1
- `#ef4444` (wachsend/rot): ca. 3,76:1

Damit sind insbesondere der farbig gesetzte Trendtext und die grünen/orangefarbenen Balken im Light-Theme für Benutzerinnen mit eingeschränktem Sehvermögen schwerer erkennbar. Die zusätzlichen Texte/Symbole sind vorhanden und hilfreich, kompensieren aber nicht vollständig die schwache Wahrnehmbarkeit der grafischen Elemente. Im Dark-Theme sind dieselben Farben deutlich kontraststärker.

### 7. Die SVG-Diagramme bieten keine robuste vollständige Textalternative; auch die Beschreibung ist nicht zuverlässig verknüpft

**Schweregrad:** Mittel  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/Svg/SvgChartBuilder.cs:38-44`, `server/Softwareschmiede.StatusServer/Statistics/Svg/IssueActivityChartRenderer.cs:20-106`, `server/Softwareschmiede.StatusServer/Statistics/Svg/AgeDistributionChartRenderer.cs:28-75`

Die SVGs haben `role="img"`, einen Titel und eine kurze generische `<desc>`. Die `<desc>` besitzt aber keine ID und wird nicht über `aria-labelledby` oder `aria-describedby` referenziert; die robuste Verknüpfung ist damit nicht gegeben. Vor allem fehlt außerhalb der Grafik eine Datentabelle oder eine ausführliche Textzusammenfassung der konkreten Werte.

Ein Screenreader erhält daher nicht zuverlässig dieselbe Information wie eine sehende Benutzerin — etwa die Anzahl offener Issues je Altersklasse oder die Monatswerte für neue/geschlossene Issues. Die rein generische Beschreibung „Vier Balken …“ reicht als Datenzugang nicht aus.

### 8. Neue und geschlossene Issues sind im Monatsdiagramm nur ungefähr ablesbar

**Schweregrad:** Niedrig  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/Svg/IssueActivityChartRenderer.cs:55-87`

Die Backlog-Linie erhält exakte Zahlenlabels, die blauen und grünen Balken dagegen nicht. Ihre Werte müssen über die Y-Achse geschätzt werden. Bei kleinen oder nahe beieinanderliegenden Werten kann eine Endanwenderin nicht erkennen, ob z. B. 3 oder 4 Issues neu bzw. geschlossen wurden.

Für die zentrale Frage „Wie viel kam herein, wie viel wurde fertig?“ ist das spürbar umständlich. Entweder direkte Wertlabels, eine Legende mit aktuellen Werten oder eine kompakte Tabelle würden die Diagramminformation vollständig zugänglich machen.

### 9. Zentrale Begriffe und Berechnungsbedeutung werden nicht erklärt

**Schweregrad:** Niedrig  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:193-220`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:281-296`

„Backlog“, „30-Tage-Vergleich“ und „Bearbeitungszeit“ werden als bekannt vorausgesetzt. Nirgendwo steht in Endanwendersprache, dass Backlog die noch offenen, nicht abgeschlossenen Issues meint. Ebenso wenig ist erkennbar, dass die Bearbeitungszeit die reine Kalenderdauer von Erstellung bis Schließung ist — nicht etwa tatsächliche aktive Arbeitszeit.

Gerade die Bearbeitungszeit kann dadurch falsch interpretiert werden. Die Trendschwelle „±n im 30-Tage-Vergleich“ erklärt außerdem nicht, welcher heutige Wert mit welchem früheren Wert verglichen wird.

### 10. Die Fortschrittsanzeige verwendet technische bzw. missverständliche Begriffe ohne Einordnung

**Schweregrad:** Niedrig  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:140-161`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:320-329`

Als Schritt können sehr knappe interne Begriffe wie „Issues“, „Metadaten“, „Löschprüfung“ oder „Berechnung“ erscheinen. Sie sagen nicht, was gerade passiert. „Löschprüfung“ kann sogar den Eindruck erwecken, Daten der Benutzerin würden gelöscht.

Zusätzlich heißt es „Übersprungene Pull Requests“. Für eine nicht-technische Benutzerin klingt das nach einem Fehler oder nach verlorenen Daten, obwohl die Pull Requests absichtlich nicht als Issues mitgezählt werden. Eine Formulierung wie „Pull Requests bewusst nicht mitgezählt“ wäre verständlicher.

### 11. Fehlermeldungen enthalten nicht durchgehend eine konkrete nächste Handlung

**Schweregrad:** Niedrig  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:331-347`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:172-182`

Mehrere übersetzte Fehler erklären die Ursache gut, aber nicht immer, was die Benutzerin jetzt tun kann. Beispiele:

- „not-found“ nennt fehlende Sichtbarkeit, aber nicht, ob Repository-Adresse, Berechtigung oder App-Installation geprüft werden sollte.
- „invalid-response“ und der generische Fallback nennen keine Ansprechperson oder sinnvolle Wiederholungsstrategie.
- Der technische Fehlertext kann für eine nicht-technische Benutzerin lang und einschüchternd wirken; er ist zwar hilfreich für die Diagnose, aber nicht als optional einklappbare oder nachrangige Detailinformation gestaltet.

Die vorhandenen Texte sind verständlich formuliert und tokenfrei; die Handlungsorientierung ist jedoch uneinheitlich.

### 12. Bei nicht auflösbarer Repository-ID ist die Begründung der blockierten Statistik nur im Tooltip versteckt

**Schweregrad:** Niedrig  
**Bezug:** `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs:477-485`

Wenn die numerische Repository-ID noch nicht aufgelöst ist, erscheint auf der Statusseite der nicht anklickbare Text „Issue-Statistik noch nicht verfügbar“. Die eigentliche Erklärung steht nur im `title`-Attribut. Auf Tablets gibt es dafür praktisch keinen Hover-Zugriff; auch Tastatur- und Screenreader-Nutzerinnen erhalten diese Erklärung nicht zuverlässig.

Die Blockade ist damit zwar sichtbar, aber nicht ausreichend erklärt. Grund und ggf. nächster Schritt sollten als normaler Text daneben stehen.

### 13. Auf Desktop-Breite wird die Trend-Kennzahl unnötig eng und bricht unruhig um

**Schweregrad:** Niedrig  
**Bezug:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:418-420`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:266-296`

Die Kennzahlen nutzen bei ausreichender Breite fünf gleich schmale Spalten. Der deutsche Trendtext „▲ Wachsend (+6)“ bzw. entsprechende Varianten passt in dieser Spalte nicht gut und bricht in mehreren Zeilen um; auch die Schwellenzeile wirkt beengt. Auf einem breiten Desktop entsteht so ein unruhiger, schwerer erfassbarer Kennzahlenbereich, obwohl horizontal genug Platz für eine 3+2- oder größer bemessene Grid-Aufteilung vorhanden wäre.

Die Werte bleiben lesbar; die scanning- und Vergleichbarkeit der Kennzahlen ist aber schlechter als nötig.

### 14. Die wichtigste Aktion ist auf Tablet-Breiten als Touch-Ziel klein

**Schweregrad:** Niedrig  
**Bezug:** `server/Softwareschmiede.StatusServer/Pages/PageShell.cs:194-197`, `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:130-137`

Die Schaltfläche „Jetzt aktualisieren“ verwendet das globale Button-Styling mit 8 px vertikalem Innenabstand und 13,5 px Schrift. Die effektive Höhe liegt damit deutlich unter den berührungsfreundlichen ca. 44 px. Auf einem Tablet ist die zentrale Aktion dadurch kleiner als empfohlen, insbesondere wenn die Seite im Zoom oder mit höherer Textgröße genutzt wird.

## Positiv festgestellt

- Die numerische Repository-ID muss nicht manuell eingegeben werden. Statistik-Links in Repository-Kontexten und im Katalog führen direkt zur numerisch adressierten Seite.
- Die Statistik-Endpunkte und Formularaktionen verwenden `PageShell.BasePath` konsistent; auch der PRG-Redirect berücksichtigt ihn. In den geprüften Statistik-Links und der Shell-Navigation wurde kein PathBase-Verstoß gefunden.
- Unbekannte numerische IDs erzeugen eine verständliche HTML-404 mit Rückweg statt eines technischen Fehlers.
- Nach erfolgreichem Stand sind letzte erfolgreiche Aktualisierung, Datenstand, lokale Serverzeit und Veraltungshinweis grundsätzlich sichtbar.
- Während eines Laufs ist ein persistenter Fortschritt ohne Prozentangabe erkennbar und wird verständlich begründet; Meta-Refresh funktioniert ohne JavaScript.
- Der Backlog-Trend ist nicht nur farbig, sondern zusätzlich mit Symbol und Text („▲ Wachsend“, „▼ Schrumpfend“, „■ Stabil“) unterscheidbar.
- Leere bzw. teilweise nicht berechenbare Daten erhalten verständliche Hinweise, z. B. bei noch fehlenden Statistikdaten, keinem Issue-Bestand oder fehlenden geschlossenen Issues.
- Beide Diagramme besitzen sichtbare Textlegenden; der laufende Monat ist zusätzlich textlich als unvollständig gekennzeichnet.
- Die SVGs sind inline, skriptfrei und besitzen zumindest `role="img"`, Titel und generische Beschreibung.
- Die Desktop- und Tablet-Darstellung ist insgesamt responsiv; Karten und Diagramme bleiben in der geprüften Tablet-Breite grundsätzlich lesbar und bedienbar.
- Externe GitHub-Links werden auf http/https beschränkt und HTML-codiert ausgegeben.
