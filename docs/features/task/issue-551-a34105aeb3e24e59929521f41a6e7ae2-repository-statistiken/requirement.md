# Requirement: Repositorybezogene Issue-Statistiken in der Statuswebanwendung

**Quelle:** GitHub-Issue #551 (Aufgabe `a34105ae-b3e2-4e59-9295-21f41a6e7ae2`)

## Ziel

Die ASP.NET-Core-Statuswebanwendung soll um eine repositorybezogene Statistikseite für GitHub-Issues erweitert werden. Sie zeigt aktuellen Zustand und zeitliche Entwicklung eines einzelnen Repositories (Arbeitsaufkommen, Durchsatz, Backlog) und macht unerwünschte Entwicklungen frühzeitig erkennbar — ohne manuelle GitHub-Auswertung. Ein Google-Stitch-Entwurf ist als verbindliche gestalterische Orientierung beigefügt; fachliches Verhalten und Berechnungen legt ausschließlich diese Beschreibung fest. Umfang der ersten Version sind ausschließlich issuebezogene Statistiken; PR-Statistiken, Actions-Auswertungen, Entwickler-/Label-Auswertungen, Forecasts, repositoryübergreifende Statistiken und Export/APIs sind ausdrücklich Nichtziele.

## Festgelegte Entscheidungen

- **Adressierung:** Route über die numerische GitHub-Repository-ID (z. B. `/repositories/123456789/statistics`); stabil bei Umbenennungen, Owner/Name sind veränderliche Anzeige-Metadaten. `owner/repo`-Konfigurationen werden einmalig auf die numerische ID aufgelöst; bei nicht auflösbarer ID kontrollierter Fehlerzustand statt unzuverlässigem Link.
- **Repository-Umfang:** Als bekannt gilt jedes Repository aus allen Erkennungsquellen: Konfiguration, automatische Erkennung, GitHub-App-Installation, App-/Webhook-/SCM-Ereignis. Deduplizierung erfolgt über die numerische GitHub-Repository-ID.
- **Backlog:** Minimaler Näherungsansatz aus synchronisierten Stammdaten: `Backlog(t) = Anzahl Issues mit created_at <= t − Anzahl Issues mit closed_at <= t`. Wiederöffnungen sind nicht exakt abbildbar (bekannte, erkennbar zu machende Einschränkung); Datenmodell soll spätere ereignisbasierte Berechnung ohne Neuentwurf erlauben.
- **Trendregel:** Rollierender 30-Tage-Vergleich in lokaler Zeit: `delta = Backlog(heute) − Backlog(vor 30 Tagen)`, `schwelle = max(1, aufgerundet(5 % des Backlogs vor 30 Tagen))`; `delta >= schwelle` → wächst (rot), `delta <= -schwelle` → schrumpft (grün), dazwischen → stabil (orange). Bei weniger als 30, aber mindestens 7 Tagen Historie frühester Stützpunkt mit Kennzeichnung; unter 7 Tagen Hinweis statt Trend.
- **Zeitbasis:** Aggregationen, Monatsgrenzen, Altersklassen und Beschriftungen in lokaler Serverzeit (Version 1); Zeitzone bzw. lokaler Zeitwert ist in der Oberfläche erkennbar.
- **Zeitraum:** Monatliche Aggregation über die letzten 12 Kalendermonate inklusive des aktuellen (als laufend/unvollständig gekennzeichnet).
- **Aktualisierung:** On-Demand — beim Seitenaufruf nur auslösen, wenn kein erfolgreicher Stand vorliegt oder der letzte älter als eine Stunde ist (Stundenfrische); zusätzlich manueller Refresh. Erstbefüllung als serverseitiger Hintergrundlauf mit persistiertem Fortschritt und Fortschrittsanzeige auf der Seite (kein HTTP-Timeout, Fortsetzung nach Abbruch über Fortschrittsmarken).
- **Diagramme:** Serverseitig erzeugte, inline eingebettete SVG-Komponenten (keine JavaScript-Abhängigkeit), als wiederverwendbare UI-Komponenten.
- **PR-Ausschluss:** GitHub-Pull-Requests werden nachweislich nicht als Issues mitgezählt (bei REST-Issues-API: Einträge mit `pull_request`-Objekt ausschließen).

## Akzeptanzkriterien

1. Für jedes bekannte Repository unabhängig vom Erkennungsweg (Konfiguration, automatische Erkennung, GitHub-App-Installation, App-/Webhook-/SCM-Ereignis) ist ein Statistik-Link im Repository-Kontext der Statuswebanwendung erreichbar.
2. Die Statistikseite ist repositorybezogen und über die numerische GitHub-Repository-ID unter einer stabilen, serverseitig validierten Route erreichbar; unbekannte/nicht erreichbare Repositories erzeugen kontrollierte 404-/Fehlerzustände.
3. Repositories aus unterschiedlichen Erkennungsquellen werden anhand der numerischen GitHub-Repository-ID dedupliziert.
4. Die Kennzahlenkarten zeigen: offene Issues, geschlossene Issues, durchschnittliche Bearbeitungszeit (`closed_at − created_at`), Median der Bearbeitungszeit und den Backlog-Trend — jeweils ohne Pull-Requests.
5. Pull-Requests werden nachweislich nicht als Issues mitgezählt (durch Tests abgesichert).
6. Das Aufgabenentwicklungs-Diagramm zeigt als kombiniertes Balken-/Liniendiagramm neue Issues (blau), geschlossene Issues (grün) und Backlog am Periodenende (rot) für den aktuellen Monat und die elf vorangegangenen Monate; der laufende Monat ist als unvollständig gekennzeichnet.
7. Das Altersstruktur-Diagramm zeigt aktuell offene Issues in den vier überschneidungsfreien Klassen 0–7 Tage, 8–30 Tage, 31–90 Tage und älter als 90 Tage.
8. Der Backlog wird nach dem dokumentierten minimalen Näherungsansatz berechnet; die Einschränkung bei Wiederöffnungen ist in Implementierung und Tests berücksichtigt und erkennbar.
9. Der Trend folgt der rollierenden 30-Tage-Regel mit 5-%-Schwelle und Mindestschwelle von einem Issue, einschließlich der Regelungen für 7–30 Tage Historie (Kennzeichnung) und weniger als 7 Tagen (Hinweis statt Trend); die Zustände sind farblich (grün/orange/rot) und zusätzlich textlich unterscheidbar.
10. Der Datenstand ist auf der Seite erkennbar: Zeitpunkt der letzten erfolgreichen Aktualisierung, Hinweis bei veralteten/unvollständigen Daten, Fehlerhinweis bei fehlgeschlagener letzter Aktualisierung mit älterem Stand.
11. Ein Seitenaufruf löst keine vollständige GitHub-Neusynchronisation aus, wenn ein verwertbarer Datenstand nicht älter als eine Stunde ist; bei fehlendem/veraltetem Stand wird die Aktualisierung durch den Seitenaufruf angestoßen, zusätzlich ist manuelle Aktualisierung möglich.
12. Issue-Stammdaten und vorberechnete Statistikdaten werden lokal persistiert (mindestens monatliche Aggregation und Backlog-Stützstellen der letzten 12 Monate, Altersstruktur, Kennzahlen); Persistenzänderungen sind migrationssicher.
13. Während der Erstbefüllung und längerer Aktualisierungen wird ein persistierter Fortschritt mit erkennbarem Status angezeigt; die Erstbefüllung läuft als Hintergrundlauf außerhalb des Request-Zeitfensters und kann nach Abbruch/Fehler anhand von Fortschrittsmarken fortgesetzt werden.
14. Parallele oder mehrfache Aktualisierungen desselben Repositories werden verhindert oder sicher serialisiert; weitere Seitenaufrufe während eines Laufs lösen keine zusätzlichen Läufe aus.
15. Rate-Limits, Netzwerkfehler, unvollständige Antworten und vorübergehende GitHub-Fehler führen nicht zum Verlust bereits gespeicherter Datenstände; Fehler und veraltete Daten werden verständlich dargestellt.
16. Die Diagramme werden als serverseitig erzeugte, inline eingebettete SVG-Komponenten dargestellt und sind als wiederverwendbare UI-Komponenten implementiert.
17. Die Seite ist auf Desktop- und Tablet-Breiten les- und bedienbar, nutzt die verfügbare Breite und bleibt im Light- und Dark-Theme lesbar; Farbe ist nie das einzige Unterscheidungsmerkmal.
18. Leere Repositories, noch nicht synchronisierte Repositories, fehlende geschlossene Issues und nicht berechenbare Bearbeitungszeiten erhalten verständliche Leer-/Fehlermeldungen.
19. Die Seite unterliegt der bestehenden Authentifizierung/Rollensteuerung; keine GitHub-Tokens oder Geheimnisse in HTML, Logs oder Fehlermeldungen; externe GitHub-Inhalte werden nicht ungeprüft als HTML übernommen.
20. Berechnungen, Trendregel, Backlog-Rekonstruktion und Pull-Request-Ausschluss sind durch automatisierte Tests abgesichert; Berechnungen sind deterministisch mit injizierbarer Zeitquelle testbar; Datenbeschaffung/-aufbereitung sind von der Darstellung getrennt.
