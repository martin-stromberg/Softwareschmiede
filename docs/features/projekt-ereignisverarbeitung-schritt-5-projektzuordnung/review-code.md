# Code-Review — Schritt 5: Projektzuordnung

Geprüfter Stand: Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`, HEAD `e4916c00`, Diff gegen `projekt-ereignisverarbeitung`.

Art der Prüfung: unabhängige statische Code-Review mit Fokus auf verteilte Zustandssemantik, Fail-closed-Pluginauflösung, Mischstand, Sichtbarkeit und Verlustfreiheit. Die bereits dokumentierten Testläufe wurden nicht erneut ausgeführt.

Schweregrade:

- **kritisch**: Ereignisse/Aufträge können unverarbeitet enden oder zentrale Zusagen der verteilten Verarbeitung werden verletzt.
- **wichtig**: reale Fehlfunktion, irreführende Diagnose oder inkompatible Verhaltensänderung mit operativem Risiko.
- **minor**: begrenzte Inkonsistenz ohne unmittelbar großen Datenverlust, aber mit Wartungs-/Diagnosefolgen.

## Gesamtergebnis

**Nicht ohne Nacharbeit abschlussfähig.** Die Plugin-Auswahlkette ist im Kern richtig eingebaut, und die serverseitigen SQL-Zustandsübergänge sind weitgehend atomar sauber implementiert. Die neue Release-Endlichkeit ist jedoch verteilungssemantisch nicht beweisbar korrekt: Sie kann Aufträge — auch klassische — nach wenigen Minuten terminal machen, ohne dass eine zuständige Instanz je eine reale Verarbeitungschance hatte. Zusätzlich bleibt ein Typloch in der Plugin-Fehlerklassifikation, und die neue Zuordnungsdiagnose ist weder im Mehrinstanzenfall noch nach dem terminalen Endzustand lebenszykluskorrekt.

Kurzantworten auf die zentralen Prüffragen:

- **Plugin-Auflösung:** Die Kette Aufgaben-Plugin → Projekt-Default → globaler Default → Standard-CLI wird aktivierungsbewusst durchlaufen; beide produktiven Startpfade bleiben strict. Die Strict-Prüfung liest die Aktivierung beim Start erneut. Ein danach dennoch auftretender Strict-Fehler wird aber als generische `InvalidOperationException` erneut auf `ALREADY_ACTIVE` abgebildet. Die Ignored-Liste ist im Fehlerfall für die tatsächlich durchlaufenen ungültigen Kettenglieder vollständig; nach einer erfolgreichen Stufe werden tiefer liegende Stufen nicht mehr ausgewertet und daher auch nicht als „ignoriert“ benannt. Kleinliche Einschränkung: Bei der Standard-CLI-Einstellung kann der gemeldete Wert ein Plugin-Name statt des kanonischen Prefixes sein, weil diese Einstellung beide Formen akzeptiert.
- **Klassischer Consumer:** Ja. Der klassische Pull nutzt denselben Release-Endpunkt (`ScmWorkOrderPullService.cs:234-249`); dessen neue Zählung kann klassische Aufträge ebenso terminal machen. Die Tests verwenden sogar standardmäßig einen Classic-Auftrag (`ScmWorkOrderStoreTests.cs:339-370`).
- **Server-Migration:** Eine Schema-Migration ist für die gewählte Implementierung nicht erforderlich, weil keine neuen Felder entstehen. Fachlich ist das aber Teil des Problems: Ohne neue Persistenz kann der Server nicht unterscheiden, welche Instanzen einen Auftrag abgelehnt haben oder ob ein Versuch ein Routing-Miss bzw. echter Verarbeitungsfehler war.
- **Terminalverhalten:** Der SQL-Übergang nach `Failed` funktioniert und ist owner-gebunden atomar. „Endlich“ ist die Behandlung deshalb, aber nicht notwendigerweise „korrekt endlich“: wegen fehlender Backoff-/Fairness-Semantik kann das Terminale wesentlich zu früh eintreten.
- **Watchdog:** Kein unmittelbarer neuer Watchdog-Endlosloop. Nicht zugeordnete Ereignisse werden gar nicht erst durable in den projektbezogenen Ereignisspeicher aufgenommen; der Projekt-Watchdog sieht sie daher nicht. Die Endbehandlung liegt allein im Server-Transportpuffer.
- **Sichtbarkeit/Thread-Safety:** Die technische Thread-Safety des RuntimeStatus ist solide. Die fachliche Lebenszyklus- und Kardinalitätslogik der ereignisscharfen Meldungen ist dagegen nicht korrekt: Mehrinstanzen-Fehlpositive, nicht heilbare Altanzeigen und unbegrenztes Wachstum sind möglich.

---

## Befunde

### 1. Release-Versuche sind sofort wieder fällig und können Aufträge ohne faire Zustellchance terminal machen — kritisch

**Ort:**

- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:107-120` (gestaffelte `RetryDelay`-Semantik für echte Verarbeitungsfehler)
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:324-357` (fällige Pending-Aufträge)
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:430-451` (`ReleaseAsync`)
- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderStoreTests.cs:285-324`
- `src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs:333-359`
- `src/Softwareschmiede/Application/Services/ScmWorkOrderPullService.cs:234-249`

**Befund:**

`ReleaseAsync` erhöht jetzt `AttemptCount`, plant aber im Gegensatz zu `RecordFailureAsync` keinen neuen `NextAttemptUtc`-Zeitpunkt. Ein frisch erzeugter Auftrag hat ohnehin `NextAttemptUtc = null`; bei einem bereits zurückgestellten Auftrag liegt der Wert im Moment der erfolgreichen Reservierung definitionsgemäß in der Vergangenheit. Nach jedem Release ist der Auftrag daher sofort wieder abholbar.

Der neue Test belegt genau dieses Verhalten nicht nur, sondern kodiert den problematischen Extremfall als Erwartung: Dieselbe Instanz `app-a` reserviert und released denselben Auftrag in einer Schleife bis `MaxAttempts`, ohne dass die Zeit fortgeschritten oder eine andere Instanz beteiligt wird (`ScmWorkOrderStoreTests.cs:308-314`). Produktiv bedeutet das: Eine nicht zuständige Instanz kann alle acht „Zustellversuche“ selbst verbrauchen. Selbst wenn der Pull-Takt normalerweise etwa eine Minute beträgt, ist der Auftrag nach grob acht Minuten terminal — bei gemischten Batches mit `madeProgress = true` auch schneller innerhalb desselben Pull-Vorgangs.

Das ist verteilungssemantisch keine gültige Endlichkeitsbedingung. Acht Releases beweisen nicht „keine Instanz ist zuständig“, sondern nur „die jeweils claim-gewinnenden Instanzen haben sich für nicht zuständig erklärt“. Dasselbe falsche oder noch nicht konfigurierte Exemplar kann wiederholt gewinnen, während die tatsächlich zuständige Instanz gerade offline, langsam, überlastet oder nur im Claim-Rennen benachteiligt ist. Danach steht das Ereignis terminal auf `Failed`; es wird nicht mehr automatisch zugestellt und benötigt eine manuelle Requeue-Aktion in der Server-Administration.

Die Auswirkung gilt nicht nur für die neue smarte Consumer-Art: Der klassische Pull-Dienst ruft bei derselben lokalen Nichtzuständigkeit denselben Release-Endpunkt auf (`ScmWorkOrderPullService.cs:234-249`). Der betroffene Auftragsbestand ist zwar nach `ConsumerKind` getrennt, innerhalb beider Ströme gilt die neue Endlichkeit aber gleichermaßen. Damit ändert Schritt 5 entgegen der Rahmenbedingung, Schritt-1-bis-4-Semantik und Consumer-Trennung unverändert wirksam zu lassen, auch das bisherige klassische Transportverhalten.

Zusätzlich vermischt die Zählung zwei verschiedene Ursachen in einem Feld: echte Verarbeitungsfehler (`RecordFailureAsync`, mit Backoff) und bloße Routing-/Zuständigkeitsmeldungen (`ReleaseAsync`, ohne Backoff). Ein Auftrag mit mehreren echten, transienten Fehlversuchen kann anschließend durch wenige Routing-Misses endgültig enden; umgekehrt überlagert die generische Release-Diagnose die frühere konkrete Fehlerursache.

**Warum das kritisch ist:**

Ein SCM-Ereignis kann unverarbeitet terminal enden, obwohl eine zuständige Projektinstanz existiert oder kurze Zeit später verfügbar wäre. Für die Anwenderin ist das faktisch ein Verlust der automatischen Verarbeitung; die Sichtbarkeit nur in der Server-Administration ist keine ausreichende Kompensation, weil weder die App-Meldung noch der Client-Vertrag den erforderlichen manuellen Requeue-Zusammenhang herstellt. Gleichzeitig wird die bestehende Retry-State-Machine umgangen: Release-Versuche nutzen nicht die bereits definierte gestufte Verzögerung.

**Korrekturrichtung:**

- Routing-Nichtzuständigkeit und echte Verarbeitungsfehler fachlich und persistent trennen (z. B. Negative-Acknowledgement-Tabelle oder eigener Zähler mit Instanzliste).
- Ein Routing-Release nicht als vollwertigen Verarbeitungsversuch desselben `AttemptCount`-Konzepts zählen; insbesondere klassische Legacy-Releases nicht ohne ausdrückliche Vertrags-/Opt-in-Entscheidung endlich machen.
- Mindestens die bestehende `RetryDelay`-Staffel auch für gezählte Releases anwenden und `NextAttemptUtc` konsistent setzen.
- Besser: Terminal erst nach einem Zeitfenster bzw. nach Ablehnung durch mehrere unterschiedliche Instanzen oder nach einer serverseitig nachweisbaren Zustellrunde, nicht nach acht beliebigen Claims derselben Instanz.
- Mehrinstanzen- und Zeitverlaufstests ergänzen: unterschiedliche Owner, eine zunächst offline zuständige Instanz, gemischte Failure/Release-Historie sowie Classic/Smart-Trennung.

### 2. Die Semantik des v1-Release-Vertrags wird inkompatibel geändert, ohne Versionierung oder clientseitige Unterscheidbarkeit — wichtig

**Ort:**

- `src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs:6-11` (weiterhin Protokollversion 1)
- `src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs:34` (`AttemptCount` weiterhin als „fehlgeschlagene Verarbeitungsversuche“ beschrieben)
- `src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs:84` (Release weiterhin „ohne Endstatus“)
- `src/Softwareschmiede/Application/Services/ScmWorkOrderPullClient.cs:61-68` (dieselbe veraltete Vertragsbeschreibung clientseitig)
- `server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs:89-120`

**Befund:**

Die HTTP-Form bleibt unverändert, die fachliche Vertragsbedeutung nicht: Ein Release war bisher ausdrücklich eine Freigabe „ohne Endstatus“ und ohne Versuchszählung; jetzt kann derselbe Aufruf den Auftrag in einen terminalen `Failed`-Zustand überführen. Die Protokollversion bleibt dennoch `1`, und die Anfrage enthält kein Feld, mit dem ein älterer Client die alte Semantik oder ein neuer Client die neue Semantik verbindlich deklarieren könnte.

Das ist in dieser Architektur besonders heikel, weil Server und Apps verteilt und versioniert getrennt aktualisiert werden können. Ein bereits installierter klassischer Client eines älteren Stands sendet weiterhin denselben v1-Release, erfährt aber eine neue Endlichkeit, die er weder kennt noch diagnostizieren kann. Die Release-Antwort enthält auch weiterhin nur `released` und `reason`, nicht den resultierenden Auftragsstatus; selbst ein neuer Client erfährt daher nicht, dass dieser Release terminal war.

Die technischen Hilfedokumente wurden zwar aktualisiert, der eigentliche Vertragsquelltext nicht: `ScmWorkOrderReleaseRequest` und beide Client-Überladungen sprechen weiterhin von „ohne Endstatus“, und `AttemptCount` wird weiterhin nur als Anzahl fehlgeschlagener Verarbeitungsversuche beschrieben. Das ist nicht bloß ein Kommentarfehler, sondern Ausdruck der unentschiedenen Vertragsversionierung.

Für bestehende Datenbanken ist keine Schema-Migration nötig; fachlich wirkt die neue Semantik aber sofort auch auf bereits vorhandene Pending-/Running-Aufträge und auf ihren bisherigen `AttemptCount`. Da die Historie nicht nach Fehler- und Release-Versuchen unterscheidbar ist, lässt sich nachträglich nicht mehr rekonstruieren, wie viele echte Verarbeitungsversuche ein Altauftrag tatsächlich hatte.

**Korrekturrichtung:**

- Entweder die neue Endlichkeit ausschließlich für `SmartOrchestration`-Aufträge/neue Clients aktivieren und Classic vollständig bei der bisherigen Release-Semantik belassen,
- oder den Vertrag versionieren bzw. einen expliziten NotApplicable-/Negative-Ack-Vertrag einführen, inklusive sichtbarem Ergebnisstatus in der Release-Antwort,
- die XML-Vertrags- und Client-Kommentare unabhängig davon sofort an die reale Semantik angleichen,
- für Altaufträge eine dokumentierte Übergangsregel treffen.

### 3. Strict-Pluginfehler nach der Erstauflösung werden weiterhin als `ALREADY_ACTIVE` gemeldet — wichtig

**Ort:**

- `src/Softwareschmiede/Application/Services/IOrchestrationExecutionGateway.cs:101-116`
- `src/Softwareschmiede/Application/Services/PluginSelectionService.cs:88-94`
- `src/Softwareschmiede/Application/Services/DevelopmentProcessService.cs:167-187`
- `src/Softwareschmiede/Application/Services/DevelopmentProcessService.cs:299-301`
- `src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs:1036-1055`
- `src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs:814-827`

**Befund:**

Die neue zentrale Auflösung erzeugt `PluginConfigurationException` nur dann, wenn bereits die erste aktivierungsbewusste Auflösung keinen Prefix findet (`IOrchestrationExecutionGateway.cs:101-116`). Der Strict-Start selbst validiert die Aktivierung später erneut — das ist grundsätzlich richtig und fail-closed. `ResolveDevelopmentAutomationPluginStrictAsync` wirft in diesem Fall aber eine generische `InvalidOperationException` („nicht mehr installiert oder aktiviert“, `PluginSelectionService.cs:88-94`), keine `PluginConfigurationException`.

Dadurch entsteht ein Typloch:

1. Das Gateway findet ein aktiviertes Plugin.
2. Das Plugin wird vor dem tatsächlichen Start deaktiviert oder die Strict-Nachprüfung scheitert aus einem anderen Grund.
3. `DevelopmentProcessService` wirft die generische Strict-`InvalidOperationException`.
4. `TryStartExecutionAsync` fängt zwar `PluginConfigurationException` gesondert, bildet aber jede andere `InvalidOperationException` pauschal auf `AlreadyActive` ab (`OrchestrationMcpToolService.cs:1043-1055`).

Bei `start_issue_task` entsteht so der falsche Fehlercode `ALREADY_ACTIVE`. Bei `start_cli` ist es noch irritierender: `AlreadyActive` wird dort als erfolgreiches Ergebnis mit `state = "alreadyActive"` zurückgegeben (`OrchestrationMcpToolService.cs:820-827`), obwohl womöglich gar keine Ausführung läuft.

Das Problem ist nicht auf die kleine Deaktivierungs-Race beschränkt. Der generische Catch maskiert weiterhin zahlreiche fachlich völlig andere Startfehler als „bereits aktiv“ — etwa fehlende Klone, beendete Aufgaben, Repository-/Startprüfungsfehler oder andere `InvalidOperationException`s aus dem koordinierten Startpfad. Damit ist die geforderte Unterscheidbarkeit des Plugin-Konfigurationsfehlers nur im einfachsten Fall gegeben, nicht im tatsächlich strict abgesicherten End-to-End-Pfad.

**Korrekturrichtung:**

- Der Strict-Resolver bzw. der strict gekennzeichnete Startpfad sollte einen typisierten Plugin-Konfigurationsfehler propagieren (oder `StrictOrchestratedWorkItemStarter` bzw. das Gateway sollte genau diesen bekannten Strict-Fehler in `PluginConfigurationException` übersetzen).
- `InvalidOperationException` nicht pauschal als `AlreadyActive` interpretieren. Entweder eine dedizierte Already-active-Ausnahme verwenden oder im Catch den tatsächlichen Laufzustand erneut prüfen und alle übrigen Fehler als internen/validierten Startfehler durchreichen.
- Tests für die Race/das Typloch ergänzen: Auflösung erfolgreich, Strict-Revalidation scheitert; zusätzlich ein nicht-pluginbezogener `InvalidOperationException`-Startfehler darf nicht als `alreadyActive` erscheinen.

### 4. Die Zuordnungsdiagnose ist nicht lebenszykluskorrekt: Mehrinstanzen-Fehlpositive, Altanzeigen und unbegrenzte Ereignisanzahl — wichtig

**Ort:**

- `src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs:60-67`
- `src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs:87-116`
- `src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs:122-156`
- `src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs:20`
- `src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs:137-165`
- `src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs:202-212`
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs:637-641`

**Befund:**

Die technische Implementierung des neuen RuntimeStatus ist thread-sicher, aber die fachliche Bedeutung der gemeldeten „nicht zugeordneten Ereignisse“ ist nicht korrekt begrenzt.

Erstens wird bereits die lokale Nichtzuständigkeit als anwenderseitiges Zuordnungsproblem gemeldet. In einer Mehrinstanzeninstallation ist lokale Nichtzuständigkeit aber der normale Routingfall: Instanz B besitzt das Repository nicht, released den Auftrag, damit Instanz A ihn verarbeiten kann. Instanz B meldet trotzdem dauerhaft „nicht zugeordnet“. Sie kann diese Meldung auch niemals durch eine spätere erfolgreiche Verarbeitung heilen, weil gerade Instanz A — nicht B — das Ereignis erfolgreich aufnimmt.

Zweitens hängt die Heilung ereignisscharf an exakt derselben erneuten Aufnahme auf derselben Instanz (`SmartOrchestrationIngestionService.cs:60-67,156`). Nach einem terminalen Server-`Failed` gibt es ohne manuellen Admin-Requeue keine erneute Zustellung. Nach einem App-Neustart ist der flüchtige RuntimeStatus zudem leer; weil der terminale Auftrag nicht erneut zugestellt wird, entsteht die Diagnose auch nicht erneut. Der dauerhaft unverarbeitete Endzustand wird damit in der App unsichtbar, obwohl das Problem weiterhin besteht.

Drittens ist das Dictionary `_assignmentProblems` unbegrenzt (`SmartOrchestrationRuntimeStatus.cs:20`). Die ereignisscharfe Deduplikation verhindert nur exakte Wiederholungen desselben Ereignisses, nicht viele verschiedene Ereignisse mit derselben Ursache. Ein falsch zugeordnetes aktives Repository kann beliebig viele neue EventKeys erzeugen; jeder Eintrag bleibt bis zu seiner exakten individuellen Heilung oder zum App-Neustart gespeichert. Die Anzeige kappt zwar bei drei Beispielen (`BuildAssignmentMessage`, `SmartOrchestrationRuntimeStatus.cs:202-212`), aber das ist nur Darstellung: Speicher, Zähler und `Changed`-Benachrichtigungen wachsen weiter pro neuem Ereignis.

Die Mehrdeutigkeit bleibt ebenfalls bestehen: Der Zähler nennt „nicht zugeordnete Ereignisse“, mischt aber nicht zuständige Routingfälle, tatsächlich fehlende Projektzuordnungen, Provider-Verifikationswidersprüche und echte Mehrfachzuordnungs-Konflikte. Nur der Konflikt ist eindeutig ein lokales Konfigurationsproblem dieser Instanz; die übrigen Fälle können im Mehrinstanzenbetrieb völlig gesund sein.

**Korrekturrichtung:**

- Lokale Nichtzuständigkeit nicht automatisch als anwenderaktionables Problem behandeln. Entweder nur serverseitig terminal/ohne jeden erfolgreichen Zustellnehmer sichtbar machen oder eindeutig als instanzlokale Routingdiagnose kennzeichnen.
- Bei Mehrfachzuordnungs-Konflikten ist die lokale Meldung dagegen berechtigt und sollte erhalten bleiben.
- Nach Ursache/Repository aggregieren oder zumindest Anzahl und Speicher hart begrenzen bzw. alte Einträge verdrängen; zusätzlich UI-Änderungen debouncen.
- Einen expliziten Heilungs-/Endzustandslebenszyklus schaffen: serverseitigen terminalen Zustand in der App sichtbar machen, Requeue-Pfad verbindlich verknüpfen oder die Diagnose persistent bzw. aus dem Serverzustand ableiten.

### 5. Die neuen Tests belegen die Mechanik, aber nicht die entscheidenden verteilten und räumlichen Randbedingungen — wichtig

**Ort:**

- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderStoreTests.cs:285-324`
- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderRequeueDismissTests.cs:14-42`
- `src/Softwareschmiede.Tests/Application/Services/OrchestrationExecutionGatewayTests.cs` (neue Fälle bei ca. Zeilen 112-177)
- `src/Softwareschmiede.Tests/Application/Services/OrchestrationMcpToolServiceTests.cs` (neue Fälle bei ca. Zeilen 1134-1163 und 1213-1241)
- `src/Softwareschmiede.Tests/Application/Services/SmartOrchestrationRuntimeStatusTests.cs` (neuer Fall bei ca. Zeilen 66-92)
- `src/Softwareschmiede.Tests/Application/Services/SmartOrchestrationIngestionServiceTests.cs` (neue Fälle bei ca. Zeilen 360-417)

**Befund:**

Die hinzugefügten Tests sind nicht wertlos — sie belegen mehrere wichtige Mechanismen (owner-gebundenes Release, terminales SQL-Ergebnis, fail-closed vor dem Prozessstart, direkte `PluginConfigurationException`, ereignisscharfes Löschen im Idealfall). Sie prüfen aber gerade nicht die Bedingungen, unter denen die neue verteilte Semantik gefährlich ist:

- Der Release-Test verwendet ausschließlich denselben Owner `app-a` und keine Zeitprogression. Er beweist damit nicht, dass eine faire Zustellchance an andere Instanzen bestand, sondern zementiert den Schnellloop als erwartetes Verhalten.
- Es fehlt ein Server-/Endpoint-Test, der mehrere Releases über HTTP bis zum terminalen Zustand und anschließenden Requeue durchspielt.
- Es fehlt ein Vergleich Classic versus Smart: Die gleiche Release-Zählung gilt für beide Consumer-Arten, wird aber nicht als bewusste, getrennt abgesicherte Verhaltensentscheidung getestet.
- `NextAttemptUtc`/Backoff wird für den Release-Pfad nicht geprüft; die Diskrepanz zu `RecordFailureAsync` bleibt unsichtbar.
- Die Gateway-Tests verwenden eine Fake-Startnaht. Dadurch wird zwar die Auflösung geprüft, nicht aber das produktive Zusammenspiel mit `StrictOrchestratedWorkItemStarter`, den beiden realen DevelopmentProcess-Pfaden und der Strict-Revalidation.
- Es gibt keinen Test für das Typloch aus Befund 3: erste Auflösung erfolgreich, strict finale Prüfung wirft generisch, MCP meldet fälschlich Already-active.
- Die RuntimeStatus-/Ingestion-Tests prüfen nur denselben EventKey auf derselben Instanz. Mehrinstanzen-Fehlpositive, App-Neustart, terminaler Serverzustand, viele verschiedene EventKeys derselben Ursache und Eviction/Begrenzung sind ungetestet.

**Korrekturrichtung:**

Die Tests nicht nur ergänzen, sondern den vorhandenen Release-Test fachlich hinterfragen: Zeitverlauf und mehrere Owner sollten verbindlich werden; ein Test sollte ausdrücklich verhindern, dass eine einzelne nicht zuständige Instanz alle Versuche ohne Zeitfenster verbrauchen kann. Für die Plugin-Auflösung ist ein Integrationstest über die produktive Startnaht und ein MCP-Klassifikationstest für nicht-pluginbezogene `InvalidOperationException`s erforderlich.

### 6. Terminale Release-Zeilen können ein veraltetes `NextAttemptUtc` behalten — minor

**Ort:**

- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:439-451`
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:496-505` (zum Vergleich: `RecordFailureAsync` setzt terminal explizit `NULL`)
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:547-565` (`RequeueFailedAsync` bereinigt später)

**Befund:**

`ReleaseAsync` verändert `NextAttemptUtc` weder im Pending- noch im terminalen Fall. Bei einem Auftrag, der zuvor bereits einen echten Retry-Zeitpunkt hatte, bleibt dieser beim Übergang nach `Failed` als veralteter Vergangenheitswert stehen. `RecordFailureAsync` setzt das Feld im terminalen Fall dagegen ausdrücklich auf `NULL`.

Das hat derzeit keine direkte Zustellwirkung, weil `Failed`-Aufträge statusseitig nicht mehr abholbar sind und `RequeueFailedAsync` das Feld ohnehin zurücksetzt. Es ist aber eine inkonsistente Endzustandsrepräsentation und erschwert administrative Diagnose sowie spätere Erweiterungen auf denselben Feldern.

**Korrekturrichtung:**

In `ReleaseAsync` denselben Endzustandsvertrag wie in `RecordFailureAsync` herstellen: terminal `NextAttemptUtc = NULL`; im nichtterminalen Fall entweder bewusst `NULL` für sofortige Fälligkeit oder — nach Korrektur von Befund 1 — den berechneten nächsten Versuch.

---

## Positive Feststellungen

1. **Die zentrale Auflösungskette ist an der richtigen Stelle eingebunden.** `OrchestrationExecutionGateway.StartOrRestartAsync` nutzt den vorhandenen projekt- und aktivierungsbewussten Resolver für alle orchestrierten Startwerkzeuge gemeinsam (`IOrchestrationExecutionGateway.cs:97-116`). Dadurch gilt das Verhalten einheitlich für `start_issue_task`, `start_pull_request_task`, `start_security_issue_task` und `start_cli`.
2. **Die Stufenreihenfolge des Resolvers ist korrekt.** Aufgaben-Plugin, Projekt-Default, globaler Default und konfigurierte Standard-CLI werden nacheinander geprüft; nicht installierte oder deaktivierte Zuordnungen werden übersprungen und in `IgnoredPluginPrefixes` benannt (`PluginSelectionService.cs:137-210`). Es gibt keine stille Copilot- oder Anbieter-Ersatzwahl mehr.
3. **Beide realen Startpfade bleiben strict.** `StrictOrchestratedWorkItemStarter` übergibt `strictPluginSelection: true` sowohl für Erststart als auch für Neustart im Klon (`IOrchestrationExecutionGateway.cs:57-75`). Die Strict-Auflösung prüft die Aktivierung beim Start erneut (`PluginSelectionService.cs:88-94`, `DevelopmentProcessService.cs:185-187,299-301`) und verhindert damit eine späte Ersatzplugin-Substitution.
4. **Die serverseitigen Kernmutationen sind atomar.** `TryReserveAsync`, `MarkCompletedAsync`, `ReleaseAsync`, `RecordFailureAsync`, `RequeueFailedAsync` und `DismissFailedAsync` sind jeweils einzelne status-/owner-prädikatierte SQL-Statements ohne Read-modify-write-Rennen. Der Owner-Schutz von Release ist korrekt implementiert (`ScmWorkOrderStore.cs:367-392,399-451,462-512,547-585`).
5. **Terminal `Failed` wird nicht versehentlich retention-gelöscht.** `CleanupRetainedAsync` entfernt nur erfolgreich abgeschlossene Aufträge; terminal fehlgeschlagene Aufträge bleiben administrativ sichtbar (`ScmWorkOrderStore.cs:514-535`). Requeue und Dismiss sind hart an den Endstatus gebunden.
6. **Die Consumer-Trennung der Auftragsbestände bleibt serverseitig wirksam.** Die authoritative Art kommt aus dem Token, nicht aus der Client-Deklaration; fremde Auftrags-Ids werden als nicht vorhanden behandelt (`ScmWorkOrderEndpoints.cs:24-120,169-194`). Das verhindert Cross-Consumer-Zugriff, auch wenn die neue Release-Endlichkeit selbst querschnittlich problematisch ist.
7. **Die Ingestion-Zuordnung selbst ist fail-closed und verifikationsbasiert.** Providerpräfix, aktive lokale Repositories, kanonische Aliasvergleiche und die Provider-Gegenprobe sind konsistent; eine Mehrfachzuordnung wird nicht geraten oder still einem Projekt zugeordnet, sondern als `Failed` mit Diagnose behandelt (`SmartOrchestrationIngestionService.cs:87-166`).
8. **Keine neue Watchdog-Schleife durch nicht zugeordnete Ereignisse.** Solche Ereignisse erreichen den durable projektbezogenen Ereignisspeicher nicht; `ProjectOrchestrationSessionManager` rescannt daher keine nicht zuordenbaren Transportaufträge unbegrenzt. Die idempotente durable Aufnahme bleibt zusätzlich der Schutz gegen Doppelverarbeitung bei Lease-Ablauf oder verlorener Endmeldung.
9. **Der RuntimeStatus ist technisch thread-sicher aufgebaut.** Alle Mutationen und Snapshots laufen unter `_sync`; `Changed` wird außerhalb der Sperre ausgelöst, nur bei echten Änderungen, und Abonnentenfehler werden von der Diagnosequelle isoliert (`SmartOrchestrationRuntimeStatus.cs:12-37,140-165,183-200`).
10. **Neue Diagnosen und Audit-Einträge vermeiden erkennbare Geheimnislecks.** Runtime-Meldungen laufen durch `OrchestrationSecretRedactor`; serverseitige Fehlermeldungen der Ingestion verwenden bei internen Ausnahmen nur den Typnamen statt potenziell sensitiver Ausnahmetexte. Die Audit-Erweiterung begrenzt `ErrorCode` und nutzt Event-/Delivery-Kennungen statt Payload-Inhalten (`SmartOrchestrationIngestionService.cs:160-165,261-303`).
11. **Deterministische Ablehnungen bleiben fachlich sauber.** Projekt-deaktivierte oder Policy-verworfene Ereignisse werden nicht endlos transportiert, sondern nachvollziehbar audit-protokolliert und transportseitig abgeschlossen; das ist konsistent zur Schritt-1-Entscheidung (`SmartOrchestrationIngestionService.cs:189-238`).
12. **Die vorhandenen positiven Testbausteine sind sinnvoll.** Sie belegen insbesondere fail-closed ohne Prozessstart, die Direktabbildung einer bereits typisierten `PluginConfigurationException`, owner-gebundene Release-Mechanik, terminalen Endstatus sowie ereignisscharfes Löschen im Idealfall. Die Lücken liegen in den verteilten Randbedingungen, nicht in einer völlig fehlenden Basisabsicherung.

## Abschließende Bewertung

Die Umsetzung erfüllt mehrere lokale mechanische Anforderungen sauber, vor allem die zentrale projekt- und aktivierungsbewusste Pluginauflösung und die atomaren SQL-Zustandsmutationen. Für den verteilten End-to-End-Vertrag reicht das jedoch noch nicht aus. Vor einem Abschluss sollten mindestens Befund 1 vollständig geklärt/korrigiert und Befund 3 sowie die Lebenszyklusprobleme aus Befund 4 behoben werden; Befund 2 erfordert zumindest eine explizite Produkt-/Vertragsentscheidung. Erst danach sind die Testlücken aus Befund 5 zielführend schließbar.
