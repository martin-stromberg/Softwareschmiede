# Usability-Review: Repositorybezogene Issue-Statistiken

**Perspektive:** nicht-technische Endanwenderin, die ausschließlich die Oberfläche der Statuswebanwendung bedient.
**Geprüft:** tatsächliche Implementierung im Arbeitsbaum (serverseitiges HTML in `RepositoryStatisticsPageComposer`, `StatusPageComposer`, `PageShell`, SVG-Renderer, Endpunkte, ViewModel-Factory, Sync-Runner). Bewusst **nicht** geprüft: `plan.md`, `review.md`, `review-code.md`.

## Ergebnis: **Befunde vorhanden**

Die Seite ist in der Grundstruktur verständlich aufgebaut (deutsche Überschriften, erklärte Leerzustände, verständliche 404-Seite, Post/Redirect/Get mit klaren Rückmeldungen, SVGs mit `<title>`/`<desc>`/`aria-labelledby`, Farben im Diagramm nie alleiniges Merkmal dank Textlegende und Zahlenlabels, numerische IDs müssen nirgends eingegeben werden). Es gibt jedoch eine Reihe konkreter Verständnis- und Darstellungsprobleme.

---

## Befunde

### Mittel

**U1 — Interner technischer Feldname „DataThroughUtc“ und widersprüchliche Zeitzone in der Datenstandsanzeige**
`server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:117-119`
Die Zeile lautet „Fachlicher Datenstand (DataThroughUtc): …“. Der englische Feldname in Klammern ist für Endanwender bedeutungslos und wirkt wie aus Versehen stehen gebliebener Entwicklertext. Zusätzlich wird genau dieser Wert mit der Formatierung `… 'UTC'` (Zeile 273-274) in UTC ausgegeben, während alle anderen Zeiten in lokaler Serverzeit formatiert werden und direkt darunter der Satz „Alle Uhrzeiten in lokaler Serverzeit (…)“ steht — ein direkter Widerspruch, der die Datenaktualität unklar macht. Erwartet: nur „Datenstand der Issues“ o. ä., einheitlich in lokaler Serverzeit (oder klar benannt und begründet).

**U2 — Fortschrittszustand zeigt englische Enum-Namen und unbearbeitete technische Schlüssel**
`RepositoryStatisticsPageComposer.cs:143-144`, `RepositoryStatisticsViewModelFactory.cs:106-107`, `RepositoryStatisticsSyncRunner.cs:16-19`, `GitHubRepositoryStatisticsSyncStatus.cs`
Im Fortschrittskasten steht wörtlich „Status: Running“ / „Queued“ / „WaitingForRetry“ (rohe Enum-Namen) und als Schritt ggf. „Loeschpruefung“ (ASCII-Umschrift statt „Löschprüfung“) oder „Issues“. Eine nicht-technische Anwenderin kann daraus weder den Zustand noch die verbleibende Arbeit ableiten. Erwartet: übersetzte Zustandstexte wie „wartet auf Start“, „läuft“, „wartet auf erneuten Versuch“, „Löschprüfung“, „Berechnung“.

**U3 — Fehlermeldungen sind rohe englische Techniktexte ohne Erklärung oder Handlungsanleitung**
`RepositoryStatisticsPageComposer.cs:169-178`, `RepositoryStatisticsSyncRunner.cs:714`
`LastError` wird als `Kategorie: Nachricht` direkt in `<code>` ausgegeben, z. B. „rate-limit: …“, „network: …“ bzw. englische GitHub-/.NET-Fehlertexte. Weder wird in verständlichem Deutsch erklärt, was passiert ist, noch was die Anwenderin tun kann (abwarten? Admin informieren? später erneut versuchen?). Gerade bei Rate-Limits — dem Regelfall — fehlt ein Satz wie „GitHub hat die Abfrage vorübergehend gedrosselt; die Aktualisierung wird automatisch um <Zeit> fortgesetzt.“

**U4 — Keine automatische Aktualisierung der Fortschrittsanzeige bei der Erstbefüllung**
`RepositoryStatisticsPageComposer.cs:158`, `PageShell.cs:376-380` (kein `<meta http-equiv="refresh">`), Kontrast: `StatusPageComposer.cs:50` (die Hauptseite hat Meta-Refresh)
Während der — potenziell langen — Erstbefüllung bleibt die Seite statisch; die Anwenderin muss selbst wiederholt neu laden. Der einzige Hinweis („Die Seite aktualisiert sich beim erneuten Laden mit dem aktuellen Fortschritt.“) ist umständlich formuliert und leicht zu übersehen. Das widerspricht auch der Erwartung, die die auto-aktualisierende Statusübersicht weckt. Zusätzlich gibt es keinerlei Mengengerüst (kein Prozentwert, keine Gesamtzahl der Seiten/Issues): „Seiten: 12“, „Verarbeitete Issues: 480“ erlaubt keine Einschätzung, ob der Lauf fast fertig oder erst am Anfang ist.

**U5 — Farbfelder der Altersstruktur-Legende sind unsichtbar (CSS-Fehler)**
`AgeDistributionChartRenderer.cs:60-70` nutzt die Klassen `chart-age-0..3` für die HTML-Legenden-Swatches; in `RepositoryStatisticsPageComposer.cs:307-310` definieren diese Klassen aber nur `fill:` — eine SVG-Eigenschaft, die auf ein HTML-`<span>` nicht wirkt. Die Farbkästchen in der Legende bleiben damit leer/transparent (bei der Aufgabenentwicklung-Legende ist es korrekt per `background` gelöst, `.swatch-*`). Die Legende bleibt über den Text lesbar, aber der visuelle Farbbezug zwischen Legende und Balken fehlt komplett.

**U6 — Nicht berechenbare Kennzahlen erscheinen als nacktes „–“ ohne jede Erklärung**
`RepositoryStatisticsPageComposer.cs:194-195, 256-268`
Gibt es keine geschlossenen Issues (oder keine berechenbare Bearbeitungszeit), steht in den Kennzahlenkarten nur „–“. Eine Endanwenderin weiß nicht, ob das ein Fehler, ein leeres Repository oder einfach „noch keine abgeschlossenen Issues“ bedeutet. Akzeptanzkriterium 18 verlangt hier verständliche Leer-/Fehlermeldungen, z. B. „– (noch keine geschlossenen Issues)“ oder einen erklärenden Hinweis unter den Karten.

**U7 — Backlog-Trend hat keinerlei farbliche Kennzeichnung**
`RepositoryStatisticsPageComposer.cs:189-198, 231-243` — keine Trend-Farbklasse im gesamten `StatisticsCss`
Die Trendregel sieht ausdrücklich vor, dass die Zustände farblich (grün/orange/rot) **und** textlich unterscheidbar sind. Tatsächlich ist der Trend ausschließlich Text („wachsend (+5)“), ohne Farbe, ohne Richtungspfeil/Symbol. Der wichtigste Frühwarnindikator der Seite fällt damit visuell überhaupt nicht auf und ist von den übrigen Kennzahlen nicht zu unterscheiden.

### Niedrig

**U8 — Hinweislabel „laufender Monat (unvollständig)“ kann am rechten Diagrammrand abgeschnitten werden/überlappen**
`IssueActivityChartRenderer.cs:63` — der zentrierte Text wird im letzten (rechtesten) Monatsslot nahe am SVG-Rand platziert; bei schmaler Skalierung auf Tablet-Breiten überlappt er zusätzlich die Nachbar-Monatslabels.

**U9 — Dauerformat „5 d 3 h“ verwendet die im Deutschen unübliche Abkürzung „d“**
`RepositoryStatisticsPageComposer.cs:263-267` — „d“ (engl. days) ist für deutsche Endanwender nicht selbstverständlich; „T“ oder ausgeschrieben „Tage“/„Std.“ wäre klarer.

**U10 — Leeres Repository ohne Issues erhält keine explizite Leerzustands-Aussage**
Bei einem Repository ganz ohne Issues zeigt die Seite lauter Nullen, ein flaches Null-Linien-Diagramm und den Trend „keine ausreichende Historie“ — als wäre die Historie das Problem. Eine verständliche Ansage wie „Dieses Repository enthält keine Issues“ fehlt (AC 18).

**U11 — Zeitzonenanzeige potenziell sehr langer, englisch geprägter Systemstring**
`RepositoryStatisticsPageComposer.cs:119` nutzt `TimeZoneInfo.Local.DisplayName`; unter Windows ist das z. B. „(UTC+01:00) Amsterdam, Berlin, Bern, Rom, Stockholm, Wien“ — technisch und überlang. Eine kompakte Angabe wie „lokale Serverzeit (UTC+1, MEZ)“ wäre verständlicher.

**U12 — Hinweis zur Wiedereröffnungs-Näherung ist für Endanwender zu technisch formuliert**
`RepositoryStatisticsPageComposer.cs:211-212`: „Wiedereröffnete Issues werden näherungsweise im Zeitraum ihres letzten Abschlusses gewertet; ein erneutes Öffnen nach Monatsende kann einzelne Monatswerte nicht rückwirkend verändern.“ — der Satz erklärt die Einschränkung nicht in Alltagssprache (z. B. „Wiedereröffnungen können in den Monatswerten nicht exakt abgebildet werden; die Werte sind daher eine Näherung.“). Dass die Einschränkung überhaupt sichtbar gemacht wird, ist positiv.

**U13 — „Seiten“ als Fortschrittsgröße ist API-Jargon**
`RepositoryStatisticsPageComposer.cs:150` — was eine „Seite“ ist (GitHub-API-Paginierung), weiß eine Endanwenderin nicht; die Zahl taugt ohne Gesamtzahl auch nicht als Fortschrittsmaß (vgl. U4).

**U14 — Y-Achsen-Ticks können bei kleinen Maximalwerten doppelte Werte zeigen**
`SvgChartBuilder.cs:47-63` — bei Maximalwert 1 oder 2 entstehen durch die Rundung Achsenbeschriftungen wie „0, 0, 1, 1, 1“; kosmetisch, wirkt aber wie ein Darstellungsfehler.

**U15 — Statusmeldung bei Backoff ist sperrig und redundant**
`RepositoryStatisticsViewModelFactory.cs:128` — „Vor dem frühesten Wiederanlaufzeitpunkt wird keine Aktualisierung gestartet.“ ist Nominalstil-Bürokratiese; der konkrete Zeitpunkt steht zwar in der Fehlerkarte, die Meldung selbst könnte ihn aber direkt nennen („Eine Aktualisierung ist frühestens um … möglich.“).

**U16 — Trendtexte beginnen klein und wirken wie unbearbeitete Rohwerte**
`RepositoryStatisticsPageComposer.cs:233-239` — „wachsend (+5)“, „keine ausreichende Historie“ in Kleinschreibung in einer ansonsten sauber versalten Oberfläche; zusammen mit U7 entsteht der Eindruck eines Platzhalters.

---

## Positiv festgestellt (keine Befunde)

- Numerische Repository-IDs müssen nirgends eingegeben werden; sämtliche Zugänge sind klickbare Links (Katalog-Tabelle, GitHub-Sektionen, Aufgabenzeilen, SCM-Feed); die angezeigte „ID 123456789“ ist reine Zusatzinformation.
- 404-/Fehlerseite bei unbekannter ID ist in verständlichem Deutsch formuliert und bietet einen Rückweg zur Statusübersicht.
- Leerzustand ohne Daten erklärt die Lage und nennt die Handlungsmöglichkeit („Jetzt aktualisieren“); manueller Refresh ist per Post/Redirect/Get gegen Doppelabsendung geschützt, Blockaden (bereits laufend, Wiederanlaufzeitpunkt) werden per Meldung erklärt statt still ignoriert.
- Zeitpunkt der letzten erfolgreichen Aktualisierung, Veraltungshinweis und Fehlerkarte mit altem Stand sind auf der Seite erkennbar; der früheste Wiederanlaufzeitpunkt wird konkret mit Uhrzeit genannt.
- SVG-Diagramme tragen `role="img"`, `aria-labelledby`, `<title>` und `<desc>`; Monatswerte und Altersklassen haben Zahlenlabels bzw. Textlegenden — Farbe ist im Diagramm nie das einzige Unterscheidungsmerkmal; hartcodierte Diagrammfarben sind in Light- und Dark-Theme lesbar; Diagramme skalieren über `viewBox` responsiv, Kennzahlenkarten brechen auf Tablet-Breiten in zwei Spalten um.
- Laufender Monat ist nicht nur farblich, sondern per gestrichelter Kontur und Text „laufender Monat (unvollständig)“ gekennzeichnet; kurze Historie (7–30 Tage) wird mit erklärendem Hinweis und Tagesszahl kenntlich gemacht; fehlende Historie (< 7 Tage) führt zu einer Textansage statt eines irreführenden Trends.
- „Übersprungene Pull Requests“ im Fortschritt macht den PR-Ausschluss für die Anwenderin nachvollziehbar sichtbar.

## Zusammenfassung

**Befunde vorhanden:** 16 Befunde (7 mittel, 9 niedrig). Die schwerwiegenderen betreffen durchgängig das gleiche Thema: an mehreren Stellen sickern interne technische Bezeichner und englische Rohwerte in eine ansonsten verständliche deutsche Oberfläche (U1–U3), die Erstbefüllung ist ohne Auto-Refresh und ohne Fortschrittsmaß schlecht begleitet (U4), die Legende der Altersstruktur verliert ihre Farben (U5), nicht berechenbare Kennzahlen bleiben unerklärt (U6) und der zentrale Backlog-Trend fehlt jede farbliche Hervorhebung (U7).
