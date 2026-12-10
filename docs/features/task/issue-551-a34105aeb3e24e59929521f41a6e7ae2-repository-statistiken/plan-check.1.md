Status: Plan lückenhaft

# Plan-Check – Repositorybezogene Issue-Statistiken

Geprüft gegen `requirement.md`, `inventory.md`, `plan.md` und den aktuellen Code des StatusServers. Der Plan ist in Breite und Struktur überdurchschnittlich vollständig: Authentifizierung, PathBase, Antiforgery, PR-Ausschluss, SVG ohne JavaScript, lokale Zeitbasis, Hintergrundlauf, Fortschrittsanzeige, Leerzustände und reale Abnahme sind grundsätzlich adressiert. Es gibt jedoch drei kritische Lücken in der Sync-Kernlogik sowie mehrere wesentliche offene Querschnittsfragen. Die gezählten Befunde sind durchnummeriert; reine Feststellungen ohne Korrekturbedarf stehen weiter unten.

## Kritische Probleme

### 1. `NextPage` ist keine zuverlässige Fortschrittsmarke über einer veränderlichen Offset-Paginierung

**Planbezug:** `plan.md` Zeilen 181–190, besonders seitenweise Verarbeitung, `NextPage` als Fortschrittsmarke und Löschung nicht mehr gesehener Issues beim Full-Scan.

Der Scan nutzt GitHubs offsetbasierte `page`-Paginierung über `state=all&sort=updated&direction=asc`. Diese Menge ist während eines Laufs veränderlich. Bereits eine einzige Löschung oder ein Issue-Transfer vor der aktuellen Scanposition verschiebt alle späteren Einträge nach vorn. Beispiel bei Seitengröße 100: Nach dem Commit von Seite 1 wird ein Eintrag aus Seite 1 bei GitHub gelöscht; die nächste Anfrage für Seite 2 beginnt dadurch erst beim früheren Eintrag 102. Der frühere Eintrag 101 wird nie gelesen, obwohl er weiterhin existiert.

Das ist besonders gefährlich, weil der Plan im Abschluss eines Full-Scans alle lokalen Issues mit `LastSeenUtc` vor dem Scanstart entfernt (`plan.md` Zeile 189). Ein durch Paginierungsverschiebung versehentlich übersprungenes, weiterhin existierendes Issue wird dann aktiv gelöscht; wegen des Cascade-Modells verschwinden auch seine Eventzeilen. Damit ist das Verhalten nicht nur eventual consistent, sondern kann korrekte, bereits persistierte Daten ohne GitHub-Fehler vernichten. Das kollidiert mit den Akzeptanzkriterien 12, 13 und 15 (`requirement.md` Zeilen 34–37) sowie mit der behaupteten sicheren Fortsetzung nach Abbruch.

Das Risiko ist nach einem Neustart noch größer: Die gespeicherte `NextPage` bezieht sich auf eine frühere Reihenfolge, die in der Downtime durch Updates, Löschungen oder Transfers nicht mehr existiert. Eine Seitenzahl ist damit allenfalls ein grober Wiederanlauf-Hinweis, keine fachlich verlässliche Fortschrittsmarke.

**Erforderliche Planergänzung:** Der Plan muss ein explizites Konsistenz- und Wiederaufnahmemodell für mutable REST-Paginierung festlegen. Mindestens muss entschieden und begründet werden, ob

- Full-Scans nicht mehr destruktiv aufgrund einer einzelnen Offset-Traversierung aufräumen dürfen (z. B. nur nach zwei übereinstimmenden Scans oder nach Einzelverifikation fehlender Issues),
- eine stabilere Sortierung/Cursor-Strategie (z. B. created-basierte Traversierung, GraphQL mit Cursor oder Wiederholung/Neuverifikation von Bereichen) verwendet wird,
- Offset-Fehlertoleranz bewusst als dokumentierte Einschränkung akzeptiert wird und dann keine Cascade-Löschung erfolgen darf,
- `NextPage` nur innerhalb eines ununterbrochenen Laufs gilt und nach Neustart/Lease-Verlust konservativ neu verankert wird.

Ohne diese Entscheidung ist die zentrale Persistenz- und Fortsetzungsstrategie nicht belastbar.

### 2. Das fixierte Scanfenster wird nicht erzwungen; die Pagination kann bei aktiven Repositories endlos laufen

**Planbezug:** `plan.md` Zeilen 179 und 188.

Der Plan fixiert `ScanThroughUtc = now`, ruft die Issues aber ohne obere Zeitgrenze ab. Die GitHub-Issues-API kennt bei dieser Liste kein `until`. Als Endekriterium ist nur `count < PageSize` vorgesehen. Da nach `updated` aufsteigend gelesen wird, werden während des Laufs aktualisierte Issues immer wieder hinten angehängt. In einem aktiven Repository kann dadurch faktisch ein moving target entstehen: Solange GitHub während des Scans weiterhin Aktualisierungen liefert, bleibt jede Seite voll, und der Hintergrundlauf terminiert nicht. Genau die großen Repositorys, für die Erstbefüllung und Fortschritt wichtig sind, sind davon betroffen.

Zusätzlich ist die vorgesehene Watermark-Semantik inkonsistent: Wird ein Scan nach Stunden oder Tagen fortgesetzt, enthält dieselbe Anfrage auch Aktualisierungen nach dem ursprünglichen `ScanThroughUtc`. Diese Datensätze werden verarbeitet, die Watermark soll aber nur auf den alten `ScanThroughUtc` gesetzt werden. Das ist fachlich konservativ, erzeugt aber große unnötige Wiederholungsfenster und macht die Bedeutung der Fortschrittsmarke unklar. Auch Clock-Skew zwischen StatusServer und GitHub ist nicht behandelt.

**Erforderliche Planergänzung:** Der Plan muss ein deterministisches Abbruch- bzw. Endekriterium definieren, etwa eines der folgenden Modelle:

- bei aufsteigender `updated_at`-Sortierung stoppen, sobald der erste Datensatz oberhalb einer definierten Scan-Obergrenze liegt, inklusive expliziter Clock-Skew-Regel;
- die Watermark nicht mehr als fixiertes Startfenster, sondern als tatsächlich vollständig verarbeiteten maximalen `updated_at`-Wert führen;
- ein hartes Budget aus maximalen Seiten/Dauer je Lease festlegen und danach kontrolliert fortsetzbar pausieren, ohne Endlosschleife;
- Rohzählung und Endbedingung eindeutig vor dem PR-Filter definieren.

Außerdem muss festgelegt werden, ob Aktualisierungen nach `ScanThroughUtc` verarbeitet oder verworfen werden und welche Watermark daraus folgt. Aktuell ist weder Termination noch Watermark-Semantik hinreichend spezifiziert.

### 3. Die Kombination aus persistiertem `Queued`-Zustand und bounded In-Memory-Channel kann Läufe dauerhaft verhungern lassen

**Planbezug:** `plan.md` Zeilen 172–179 und 193–195.

`RequestAsync` schreibt den Sync-State persistent auf `Queued`. Die eigentliche Ausführung hängt aber an einem prozessinternen bounded `Channel`. Der Plan legt weder Kapazität noch Backpressure-/Fehlerverhalten fest. Wenn der Channel voll ist oder das Einreihen aus einem anderen Grund fehlschlägt, bleibt die Datenbank dauerhaft auf `Queued`. Nach der geplanten Logik melden weitere GETs/POSTs dann nur „bereits aktiv“, weil sie den persistenten Zustand sehen; sie reparieren das fehlende In-Memory-Queue-Element aber nicht. Eine Wiederherstellung ist nur beim Serverstart vorgesehen. Der Lauf kann damit innerhalb eines dauerhaft laufenden Prozesses vollständig verhungern.

Auch das Zusammenspiel der `ConcurrentDictionary<long, byte>`-Dedup-Tabelle mit Abbruch, Fehler und erneutem Anfordern ist nicht vollständig definiert: Wann Einträge entfernt werden, was bei einem vollen Channel passiert und wie ein verlorener In-Memory-Eintrag erkannt wird, bleibt offen.

**Erforderliche Planergänzung:** Die persistenten Zustände müssen die authoritative Queue sein oder zumindest geschlossen mit ihr abgeglichen werden. Geeignet wäre zum Beispiel ein Worker, der nach jedem Lauf und periodisch die Datenbank nach `Queued` bzw. verwaisten/abgelaufenen `Running`-Leases abfragt; der Channel dient dann nur als Wake-up. Alternativ müssen unbounded Queue, garantiertes Einreihen vor dem persistenten Statuswechsel oder eine explizite Wiederanlauf-Logik bei vollem Channel festgelegt werden. Kapazität, Dedup-Entfernung und Fehlerverhalten müssen im Plan stehen.

## Wesentliche Schwächen

### 4. Credential- und Tokenmodell für Statistik-API und ID-Auflösung ist nicht eindeutig

**Planbezug:** `plan.md` Zeilen 111, 149–163. **Codebezug:** `Program.cs` Zeilen 35–46; `GitHub/GitHubAppInstallationStore.cs` Zeilen 368–379; `GitHub/GitHubAppAuthService.cs` Zeilen 56–99.

Der Plan verlangt für `github-statistics` eine Registrierung „exakt nach dem bestehenden `github-status`-Muster“. Der vorhandene `github-status`-Client trägt das PAT jedoch statisch in `DefaultRequestHeaders.Authorization` (`Program.cs` Zeilen 42–45). Gleichzeitig sieht der Statistikstrang mehrere Credential-Kandidaten vor: Installationstokens, PAT und schließlich anonymer Zugriff. Diese beiden Modelle sind nicht ohne explizite Klarstellung kompatibel. Insbesondere kann ein anonymer Endtest nicht zuverlässig erfolgen, wenn der HttpClient weiterhin automatisch ein Default-PAT mitsendet.

Ebenso fehlt die Credential-Strategie des `GitHubRepositoryIdentityResolver`: Der Plan nennt nur `GET /repos/{owner}/{repo}`, aber nicht, mit welchem Token die einmalige Auflösung erfolgt. Für private Repositories liegt im vorhandenen Code bereits eine lookup-Möglichkeit per vollständigem Namen vor (`FindMappingsByFullNameAsync`, `GitHubAppInstallationStore.cs` Zeile 373); der Plan nutzt sie nicht. Dadurch bleibt unklar, ob ein privates Repository, für das lediglich `owner/repo` und eine passende Installation bekannt sind, korrekt aufgelöst wird oder unnötig im Zustand „Statistik noch nicht verfügbar“ hängen bleibt.

Zusätzlich wird verlangt, denselben Installationstoken konsistent für den ganzen Scan zu verwenden. Installationstokens besitzen aber einen von GitHub gelieferten Ablaufzeitpunkt (`GitHubAppAuthService.cs` Zeilen 86–98). Bei großen Full-Scans oder Rate-Limit-Unterbrechungen ist ein Ablauf mitten im Scan realistisch; Token-Refresh oder bewusster Fehler-/Fortsetzungspfad sind nicht spezifiziert.

**Erforderliche Planergänzung:** Eine Credential-Matrix je Operation festlegen: Metadaten per ID, Metadaten per `owner/repo`, Issues-Scan, anonymer Fallback. Der `github-statistics`-Client sollte kein statisches Authorization-Default tragen; Tokens gehören ausschließlich explizit pro Request. Für die ID-Auflösung ist `FindMappingsByFullNameAsync` einzubeziehen oder bewusst zu verwerfen. Token-Ablauf während eines Laufs und der Umgang mit ungültigen PATs müssen definiert werden.

### 5. Rate-Limit-Behandlung ist deklariert, aber nicht zuende entworfen; manueller Refresh ist unnötig aggressiv

**Planbezug:** `plan.md` Zeilen 155, 177–179 und 190–193; Akzeptanzkriterium 15 in `requirement.md` Zeile 37.

Die API-Exception soll einen optionalen Retry-Zeitpunkt enthalten, aber kein späterer Planteil nutzt ihn. Es gibt kein `NextRetryUtc`, keine Sperr-/Backoff-Logik und keine Aussage, ob ein Rate-Limited Scan automatisch erst nach dem Reset fortgesetzt wird oder ob jeder Seitenaufruf sofort einen neuen Versuch startet. Gerade beim Erstscan bleibt `LastSuccessUtc` leer; jeder manuelle Reload kann damit erneut API-Druck erzeugen. Die Anforderung verlangt zwar kein automatisches Retry, aber sie verlangt verständliches und nicht destruktives Rate-Limit-Verhalten. Ein ungenutztes Retry-Feld plus sofortiger Trigger ist keine vollständige Strategie.

Hinzu kommt eine unnötig teure fachliche Entscheidung: Jeder manuelle Refresh ist immer ein Full-Scan (`plan.md` Zeile 179). Die Anforderung verlangt nur eine manuelle Aktualisierung, keine vollständige Neuinventarisierung. Bei einem Repository mit sehr vielen Issues kann ein einzelner Benutzerklick damit hunderte bis tausende GitHub-Requests auslösen. Das erhöht das Primary-/Secondary-Rate-Limit-Risiko erheblich, ohne fachlichen Mehrwert gegenüber einem erzwungenen Incremental-Scan; die tägliche Full-Reconciliation ist bereits separat vorgesehen.

**Erforderliche Planergänzung:** `RetryAfter`/Rate-Limit-Reset persistieren oder zumindest im Sync-State berücksichtigen, Wiederholungen vor diesem Zeitpunkt unterbinden und die UI mit „frühestens erneut versuchbar ab …“ erklären. Für manuelle Refreshs sollte die Regel neu bewertet werden: erzwungener Incremental-Scan als Standard, Full nur bei fehlender Watermark, fälliger Reconciliation oder explizit dokumentierter Notwendigkeit.

### 6. Der Lebenszyklus der Repository-Erkennung ist nicht definiert; `Sources` wächst nur monoton

**Planbezug:** `plan.md` Zeilen 54–61 und 129–133; Akzeptanzkriterien 1 und 3 in `requirement.md` Zeilen 23–25.

Der Katalog upsertet Quellen mit `Sources |= source`. Es gibt keine Festlegung, was passiert, wenn eine Quelle verschwindet: Konfiguration wird entfernt, Auto-Discovery-Filter schließt ein Repository später aus, eine GitHub-App-Installation wird entfernt oder ein SCM-Ereignis läuft aus der Retention. Der Plan sagt weder, ob „bekannt“ kumulativ-historisch oder aktuell quellenbasiert gemeint ist, noch ob `LastSeenUtc`/Quellenflags jemals zurückgenommen werden.

Das ist fachlich relevant: Einmal gesehene private Repositorys könnten dauerhaft inklusive Namen und Statistik-Link sichtbar bleiben, obwohl keine aktuelle Erkennungsquelle sie mehr trägt. Umgekehrt wäre ein sofortiges Entfernen bei fehlender Discovery ebenfalls eine bewusste Entscheidung. Die Anforderung legt die Deduplizierung, aber nicht die Verfallssemantik fest; der Plan muss die von ihm gewählte kumulative Semantik explizit machen und deren Betriebs-/Sichtbarkeitsfolgen benennen.

**Erforderliche Planergänzung:** Klare Definition „einmal bekannt, immer bekannt“ versus „nur aktuell beobachtet“. Falls kumulativ: `LastSeenUtc` als Anzeige-/Diagnoseinformation nutzen und bewusst dokumentieren. Falls aktuell: Quellen müssen pro Erkennungslauf neu bewertet und Entfernungsregeln samt Datenerhaltung festgelegt werden.

### 7. Die Testmatrix deckt Deduplizierung und Erkennungsweg-Vollständigkeit nicht hinreichend konkret ab

**Planbezug:** `plan.md` Zeilen 369–372 und 392–402; Akzeptanzkriterien 1, 3 und 5 in `requirement.md` Zeilen 23–27.

Die Endpoint-Tests nennen zwar „Installation/Webhook/SCM/App-Snapshot in einem konsolidierten HTTP-Test“, lassen aber Konfiguration und automatische Erkennung als Erkennungswege nicht explizit in derselben Dedup-Matrix zu. Der Happy Path verlangt nur „mindestens einen Erkennungsweg“. Es fehlt ein konkreter Test, in dem dieselbe numerische GitHub-ID über mehrere Quellen — idealerweise mit altem und neuem `full_name` nach Umbenennung — genau einmal im Katalog landet und die Quellenflags OR-verknüpft werden.

Für den PR-Ausschluss ist zudem ein wichtiger Paginierungsgrenzfall nicht eindeutig vorgeschrieben: Die Endbedingung muss die rohe API-Elementzahl **vor** dem PR-Filter verwenden. Eine Seite mit 100 Rohdatensätzen, davon 99 Issues und 1 PR, darf nicht wegen 99 verarbeiteter Issue-Objekte als letzte Seite interpretiert werden. Die Tests nennen PR-Filter und Pagination getrennt, aber nicht diese Kombination.

**Erforderliche Planergänzung:** Eine explizite Dedup-/Source-Matrix über alle sechs Quellen aufnehmen, mindestens: Konfiguration, Auto-Discovery, App-Installation, Webhook, SCM-Ereignis, App-Snapshot; gleiche numerische ID bei unterschiedlichen Namen berücksichtigen. Ergänzend einen Paginierungstest mit voller Rohseite und PR-Anteil sowie einen Test mit exakter 100er-Grenze ohne PRs vorschreiben.

### 8. Migrationssicherheit wird nicht am Upgrade-Pfad nachgewiesen

**Planbezug:** `plan.md` Zeilen 104, 369 und 384–400; Akzeptanzkriterium 12 in `requirement.md` Zeile 34. **Codebezug:** `Data/StatusServerDatabaseInitializer.cs` bzw. `Program.cs` Zeilen 187–188; Testpattern `StatusServerTestDb` mit `EnsureCreated` laut `inventory.md` Zeilen 79–83.

Die geplante Migration ist fachlich überwiegend additiv und daher niedrigriskant. Der Nachweis im Plan ist aber schwach: Store-Tests nutzen `EnsureCreated` und prüfen keine Migration; die WebApplicationFactory-Tests erzeugen neue Datenbanken und durchlaufen damit zwar `MigrateAsync`, aber nicht den relevanten Upgrade-Pfad einer bestehenden Installation mit Daten in `ScmWorkOrders`, Installationen und Webhook-Deliverys. Gerade der neue nicht-eindeutige Index auf `ScmWorkOrders.NumericRepositoryId` betrifft eine bestehende Tabelle.

**Erforderliche Planergänzung:** Ein kompakter Migrationstest ist vorzusehen: Datenbank auf dem Migrationstand vor `RepositoryIssueStatistics` erzeugen, repräsentative Bestandszeilen einfügen, auf die neue Migration migrieren, anschließend Schema/Indizes und Bestandsdaten prüfen. Alternativ muss explizit begründet werden, warum der vorhandene lineare EF-Migrationspfad plus Fresh-Migration als ausreichender Nachweis gilt.

### 9. Die reale Kestrel-/Mock-Abnahme ist so noch nicht reproduzierbar

**Planbezug:** `plan.md` Zeilen 423–447. **Codebezug:** `Program.cs` Zeilen 87–98; fehlende Datei `server/Softwareschmiede.StatusServer/Properties/launchSettings.json`; widersprechender Bestandshinweis in `server/README.md` Zeilen 85–89.

Die Abnahme setzt voraus, dass der Server „auf `http://127.0.0.1:5055`“ gestartet wird. Die im Bestand und in der README behauptete Datei `Properties/launchSettings.json` existiert im aktuellen Branch nicht. Ohne explizites `ASPNETCORE_URLS` ist der Port daher nicht reproduzierbar. Außerdem verlangt `ProtectedSecretStorage` außerhalb von Development zwingend `SecretStorage:MasterKey` (`Program.cs` Zeilen 93–98). Der Plan nennt ein temporäres Secret-Verzeichnis, aber weder `ASPNETCORE_ENVIRONMENT` noch einen Test-Master-Key. Als ausführbare Abnahmeanleitung ist das unvollständig.

Die geplanten file-basierten Headless-Chrome-Screenshots sind für eine vollständig inline erzeugte HTML/SVG-Seite als visuelle Nachweise grundsätzlich brauchbar, und die Interaktionen werden separat per echtem HTTP geprüft. Sie beweisen aber nicht die Darstellung einer live vom Server mit PathBase/Cookies ausgelieferten Seite. Diese Einschränkung wird im Plan zwar transparent benannt, sollte aber bei der Abnahme nicht als vollwertiger Browser-E2E-Ersatz interpretiert werden.

**Erforderliche Planergänzung:** Konkrete Startumgebung und Kommandos ergänzen: `ASPNETCORE_URLS`, `ASPNETCORE_ENVIRONMENT` bzw. `SecretStorage:MasterKey`, Daten-/Secret-Pfade, Mock-Port und Reihenfolge. Klargestellt werden sollte außerdem, ob mindestens ein Screenshot direkt über die live laufende URL statt `file://` erzeugt wird.

## Geprüfte Annahmen ohne kritischen Befund

- Die im Plan genutzten GitHub-ID-Endpunkte sind zwar undokumentiert, aber nicht frei erfunden: Eine Live-Prüfung gegen `https://api.github.com/repositories/1` und `https://api.github.com/repositories/1/issues?state=all` lieferte jeweils HTTP 200. Der vorgesehene Fallback auf `repos/{owner}/{repo}` bleibt trotzdem notwendig.
- Der PR-Ausschluss über das `pull_request`-Objekt entspricht GitHubs dokumentiertem Verhalten; der bestehende StatusServer wendet dasselbe Prinzip bereits in `GitHub/GitHubStatusService.cs` Zeilen 524–536 an.
- Auth/Rollen, Antiforgery, Post/Redirect/Get, Meta-Refresh statt JavaScript, PathBase-Präfixe, HTML-Encoding und Safe-URL-Whitelisting sind im Plan an den richtigen vorhandenen Stellen angeschlossen.
- Die lokale-Zeit-Festlegung ist innerhalb der Anforderung konsistent; die injizierbare Berechnung mit explizitem `TimeZoneInfo` ist testbar, auch wenn die bestehende Statusseite bislang UTC anzeigt.
- Ein separates Statistik-Stitch-Bild liegt im Repository tatsächlich nicht vor. Die Planentscheidung, das bereits implementierte Stitch-/PageShell-Designsystem als Orientierung zu verwenden, ist transparent und angesichts der fehlenden Datei nachvollziehbar; sie wurde nicht als eigener Mangel gezählt.
- Der reine Umfang der Akzeptanzkriterien 4, 6–11 und 16–20 ist konzeptionell abgedeckt. Die kritischen Lücken betreffen vor allem die Belastbarkeit der Sync-/Fortsetzungsmechanik sowie einzelne Nachweise.

## Ergebnis

Der Plan ist nicht implementierungsreif vollständig. Vor Beginn sollten mindestens die drei kritischen Sync-Probleme (1–3) durch eine geänderte oder ausdrücklich als akzeptiertes Risiko dokumentierte Architekturentscheidung aufgelöst werden. Die wesentlichen Schwächen 4–9 sollten ebenfalls in den Plan eingearbeitet werden, weil sie sonst zu unterschiedlichen Implementierungsinterpretationen und unvollständigen Nachweisen führen.

Gezählte Befunde: 9 (3 kritisch, 6 wesentlich).
