# Plan-Review Schritt 5 — Projektzuordnung, deterministische Worker-Ausführung, NotApplicable-Endverhalten

Geprüfter Stand: Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`, HEAD `e4916c00`.  
Prüfgrundlage: realer Code unter `src/` und `server/`, nicht die Selbstauskunft in `test-results.md`.

## Gesamturteil

**Nicht vollständig erfüllt — Nachbesserung erforderlich.** Die zentrale Worker-Pluginauflösung ist im normalen MCP-Startpfad weitgehend sauber und fail-closed umgesetzt. Ebenso ist das erfolgreiche owner-gebundene Release-Endverhalten serverseitig atomar und endlich. Die Abnahme scheitert jedoch an zwei harten Lücken:

1. Ein deaktiviertes SCM-Provider-Plugin wird in der smarten Ingestion weiterhin wie ein verfügbares Plugin benutzt; der explizit geforderte Sichtbarkeits-/Zuordnungsfall „Provider-Plugin fehlt/deaktiviert" ist daher nicht erfüllt.
2. Die MCP-Fehlerunterscheidung ist nicht wirklich fail-closed: Die Strict-Nachprüfung im konkreten Startdienst wirft eine gewöhnliche `InvalidOperationException`, die weiterhin pauschal als `ALREADY_ACTIVE` maskiert wird.

Zusätzlich bleibt das NotApplicable-Endverhalten bei Lease-Ablauf ohne erfolgreiches Release weiterhin unendlich zustellbar; die Endlichkeit gilt nur für den fehlerfreien Release-Pfad.

Schweregrade: **hoch** = Akzeptanzkriterium objektiv nicht erfüllt bzw. fachlich falsches Verhalten; **mittel** = wesentliche Robustheits-/Betriebslücke oder eingeschränkte AK-Erfüllung; **niedrig** = Diagnose-/Konsistenzmangel ohne unmittelbare Kernverletzung.

---

## AK1 — Projekt-Default und aktivierungsbewusste Worker-Auswahl

**Status: erfüllt, mit dokumentierter Bestandsbegrenzung.**

Fundstellen:

- `src/Softwareschmiede/Application/Services/PluginSelectionService.cs:137-210` implementiert die Kette Aufgaben-Plugin → Projekt-Default → globaler Default → konfigurierte Standard-CLI ausschließlich über `GetEnabledDevelopmentAutomationPluginsAsync`. Nicht installierte/deaktivierte konfigurierte Werte werden in `IgnoredPluginPrefixes` gesammelt.
- `src/Softwareschmiede/Application/Services/IOrchestrationExecutionGateway.cs:97-116` ruft genau diesen Resolver zentral auf und bricht ohne aufgelösten Prefix mit `PluginConfigurationException` ab.
- `src/Softwareschmiede/Application/Services/DevelopmentProcessService.cs:185-197` und `:299-320` verwenden im Strict-Modus erneut `ResolveDevelopmentAutomationPluginStrictAsync` statt des früheren beliebigen Fallback-Resolvers.
- Die Resolver-Kette ist durch `src/Softwareschmiede.Tests/Application/Services/PluginSelectionServiceTests.cs:337-541` breit abgedeckt, einschließlich deaktiviertem Aufgaben-, Projekt- und Global-Plugin sowie benannten ignorierten Zuordnungen.

Skeptische Einordnung:

- Ein positiver Einzeltest „aktivierter Projekt-Default schlägt aktivierten Global-Default bei leerem Aufgaben-Plugin" ist nicht unmittelbar sichtbar; die Code-Reihenfolge ist aber eindeutig und die umliegenden Kettenfälle sind getestet. Das ist eine Testergänzungs-, keine Implementierungslücke.
- Ein aktiviertes `WorkItem.AiPluginPrefix` bleibt autoritativ, auch wenn es historisch nur aus einer früheren Auflösung stammt und der Projekt-Default inzwischen geändert wurde. Das ist die in `plan-check.md` bewusst getroffene Bestandsentscheidung und daher hier kein AK-Verstoß.

## AK2 — alle orchestrierten Startwerkzeuge sowie Erststart/Neustart

**Status: weitgehend erfüllt.**

Fundstellen:

- `src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs:542-548` dispatcht alle vier Startwerkzeuge (`start_issue_task`, `start_security_issue_task`, `start_pull_request_task`, `start_cli`) in denselben Ausführungszweig.
- `start_issue_task`, `start_pull_request_task` und `start_security_issue_task` enden in `StartCreatedWorkItemAsync` (`OrchestrationMcpToolService.cs:764-787`); `start_cli` nutzt denselben `TryStartExecutionAsync`-Pfad (`:789-835`).
- `TryStartExecutionAsync` ruft ausschließlich `execution.StartOrRestartAsync` (`:1036-1047`), also das zentrale Gateway.
- Die produktive Naht unterscheidet Erststart und vorhandenen Klon und ruft beide Pfade strict: `IOrchestrationExecutionGateway.cs:60-75`.
- Die klassische Pull-Verarbeitung umgeht die strikte Auswahl nicht: Sie verwendet denselben aktivierungsbewussten Resolver und strict starts in `ScmEventOrchestrator.cs:318-362` sowie für Issue-Aufbereitung in `:851-860`.
- Eine separate produktive Startumgehung wurde nicht gefunden: `StartTerminalSessionAsync` wird produktiv nur über `DevelopmentProcessService` erreicht; Zwischenprompt-Sessions sprechen über denselben MCP-Server/denselben Tool-Service und damit über dasselbe Gateway.

Einordnung:

- Die Startauswahl selbst ist damit für die genannten Pfade einheitlich. Die Fehlerklassifikation hinter dieser Naht ist jedoch nicht einheitlich ehrlich — siehe Residualbefund 2 und AK3.
- Für `start_pull_request_task` und `start_security_issue_task` existiert kein eigener PLUGIN_CONFIGURATION-Test; wegen der gemeinsamen Naht ist das Risiko gering, aber der verlangte Werkzeugumfang wäre explizit testbar.

## AK3 — PLUGIN_CONFIGURATION vs. ALREADY_ACTIVE

**Status: nicht vollständig erfüllt.**

Positive Fundstellen:

- Das Gateway wirft bei vollständig erfolgloser Kettenauflösung eine eigene `PluginConfigurationException` (`IOrchestrationExecutionGateway.cs:105-113`).
- `PluginConfigurationErrorResult` erzeugt ein strukturiertes MCP-Fehlerergebnis mit `PLUGIN_CONFIGURATION`, `retryable=false`, `configuredFallbackChain` und `ignoredPluginPrefixes` (`OrchestrationMcpToolService.cs:1058-1070`). *(Redaktionelle Nachschrift der Nachbesserungs-Iteration: Das konstante Feld `configuredFallbackChain` wurde in der Iteration wieder entfernt, weil es keine variable Information trug; verblieben ist das informative `ignoredPluginPrefixes`.)*
- `start_cli` unterscheidet diesen Fehler vom Zustand `alreadyActive` (`:814-827`); die drei ereignisbasierten Startwerkzeuge verwenden die gleiche Unterscheidung über `StartCreatedWorkItemAsync` (`:764-776`).

Harter Einwand:

- `TryStartExecutionAsync` bildet weiterhin **jede** gewöhnliche `InvalidOperationException` pauschal auf `AlreadyActive` ab (`OrchestrationMcpToolService.cs:1052-1055`).
- Die zweite Strict-Prüfung im echten Startdienst wirft aber genau eine solche gewöhnliche `InvalidOperationException`, wenn das Plugin nicht mehr installiert/aktiviert ist (`PluginSelectionService.cs:88-94`). Diese Prüfung wird sowohl beim Erststart als auch beim Neustart erneut ausgeführt (`DevelopmentProcessService.cs:167-187`, `:299-301`).
- Ein Aktivierungsrennen — Gateway-Auflösung sieht das Plugin noch als aktiviert, die Strict-Nachprüfung danach nicht mehr — wird daher nicht als `PLUGIN_CONFIGURATION`, sondern irreführend als `ALREADY_ACTIVE` gemeldet. Damit ist die verlangte Unterscheidbarkeit nicht für die gesamte fail-closed Kette garantiert.
- Unabhängig davon werden auch völlig andere Startfehler (`AiExecutionService` nicht konfiguriert, fehlender Klonpfad, beendete Aufgabe, Pausen-/Prozessstartfehler) als „bereits aktiv" falsch klassifiziert. Das ist keine Plugin-Verwechslung im engsten Sinne, aber ein strukturell falsches MCP-Ergebnis für den Agenten.

Damit ist der Normalfall „gar kein ausführbares Plugin" korrekt gelöst, die absolute AK-Formulierung „kein … statt ALREADY_ACTIVE-Maskierung" aber nicht robust erfüllt.

## AK4 — Ende des NotApplicable-Endlos-Loops

**Status: teilweise erfüllt.**

Positive Fundstellen:

- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:430-452` zählt ein erfolgreiches Release atomar als Zustellversuch, setzt zunächst auf `Pending` und terminiert ab `MaxAttempts` als `Failed` mit `FailedUtc`.
- Die Owner-Bindung steht in derselben atomaren UPDATE-Bedingung (`:448-450`). Der Endpoint prüft zusätzlich Token- und Consumer-Art-Zugehörigkeit (`server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs:97-117`).
- Mehrere Instanzen, die abwechselnd erfolgreich releasen, erzeugen **keinen** neuen Endlos-Loop: `AttemptCount` ist auftragsweit monoton und wird nicht owner- oder instanzbezogen zurückgesetzt. Nach insgesamt acht erfolgreichen Releases ist Schluss.
- Ein fremdes Release zählt nicht, weil es die Owner-Bedingung nicht erfüllt und mit 409 endet.
- Terminal `Failed` ist nicht spurlos: `RequeueFailedAsync` setzt nach administrativer Ursachenbehebung den Zähler bewusst zurück (`ScmWorkOrderStore.cs:547-564`); die automatische Retention löscht Failed-Aufträge nicht mehr (`:514-533`).

Skeptische Gegenprobe:

- Die Lease-Übernahme nach Ablauf ist ausdrücklich möglich (`ScmWorkOrderStore.cs:379-390`), erhöht aber **keinen** Versuchszähler. Nur ein erfolgreich beim Server ankommendes Release zählt.
- Der Client behandelt einen fehlgeschlagenen Release ausdrücklich so, dass „der Lease-Ablauf übernimmt" (`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs:346-357`). In genau diesem Fall bleibt die Zustellung unbegrenzt wiederholbar: Claim → NotApplicable → Release scheitert/Client stürzt ab → Lease läuft ab → erneuter Claim, ohne dass je ein Zähler erhöht wurde.
- Damit ist der normale, fehlerfrei kommunizierende Loop endlich; die verteilte Endlichkeitsgarantie im Fehler-/Crashfall ist es nicht.

Zusätzliches Betriebsrisiko ohne erneuten Loop:

- Acht erfolgreiche Releases falscher/nicht zuständiger Instanzen können den Auftrag terminal machen, bevor eine tatsächlich zuständige, aber langsamere oder vorübergehend offline gewesene Instanz ihn je gesehen hat. Das erzeugt keinen Loop, kann aber einen zustellbaren Auftrag falsch terminalisieren. Es ist eine Konsequenz der bewusst gewählten instanzübergreifenden Zählung und sollte als Restrisiko dokumentiert/bleiben oder produktiv neu bewertet werden.

## AK5 — Sichtbarkeit von Zuordnungsproblemen und Konflikt-Regressionsschutz

**Status: nicht vollständig erfüllt.**

Positive Fundstellen:

- Zuordnungsprobleme werden ereignisscharf nach `EventKey`/Delivery/Order geführt (`SmartOrchestrationIngestionService.cs:60-67`).
- Die Runtime-Statusstruktur hält mehrere Probleme nebeneinander, bewahrt den ersten Sichtbarkeitszeitpunkt und löscht einzelne Einträge (`SmartOrchestrationRuntimeStatus.cs:137-165`).
- Die Einstellungen zeigen die kompakte Zuordnungsdiagnose im Smart-Laufzeitstatus (`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs:637-642`).
- Der bestehende Konfliktweg bleibt fail-closed und handlungsleitend: Mehrfach-/Konfliktzuordnungen werden nicht „erstbeste" ausgeführt, sondern als `Failed` mit konkreter Auflösungsanweisung behandelt (`SmartOrchestrationIngestionService.cs:119-132`).
- Die Provider-Gegenprobe gegen Host, Repository-ID und kanonischem Alias ist weiterhin vorhanden (`:141-153`); erfolgreiche eindeutige Verifikation löscht das ereignisscharfe Problem (`:156`).

Harter Einwand:

- `SmartOrchestrationIngestionService` fragt das rohe `IPluginManager.GetSourceCodeManagementPlugins()` ab (`SmartOrchestrationIngestionService.cs:88-90`) und hat gar keinen `PluginActivationService` als Abhängigkeit (`:51-58`).
- `PluginManager.GetSourceCodeManagementPlugins` liefert ungefiltert alle geladenen SCM-Plugins (`src/Softwareschmiede/Infrastructure/Plugins/PluginManager.cs:59-62`). Die aktivierungsbewusste Alternative existiert mit `PluginActivationService.GetEnabledSourceCodeManagementPluginsAsync` (`src/Softwareschmiede/Application/Services/PluginActivationService.cs:50-54`), wird hier aber nicht verwendet.
- Folge: Ein installiertes, aber ausdrücklich deaktiviertes SCM-Plugin wird weiterhin für Aliasvergleich, Repositoryverifikation und Aufnahme benutzt. Der im Plan ausdrücklich geforderte Fall „Projekt vorhanden, aber Provider-Plugin fehlt/deaktiviert" wird weder erkannt noch sichtbar gemeldet; schlimmer, die Verarbeitung läuft über ein deaktiviertes Plugin weiter.
- Dieselbe ungefilterte Pluginliste wird auch in der MCP-Repositoryauflösung verwendet (`OrchestrationMcpToolService.cs:1119`), sodass anschließende Providerzugriffe der Startwerkzeuge ebenfalls nicht aktivierungsbewusst sind.

Weitere Einschränkung der Selbstheilung:

- Die Löschung erfolgt nur bei erneuter erfolgreicher Ingestion desselben Ereignisses (`SmartOrchestrationIngestionService.cs:156`). Nach dem terminalen `Failed`-Zustand erfolgt aber keine automatische erneute Zustellung mehr; die Anwenderdiagnose nennt nur die Zuordnung (`:115`), nicht den anschließend erforderlichen Admin-Requeue (`ScmWorkOrderStore.cs:547-564`). Dadurch ist die Kette im wahrscheinlichen Endzustand nicht vollständig handlungsleitend und der Vermerk kann nach Behebung scheinbar „kleben", bis ein Administrator requeuet.

---

## Konsistenz mit Schritt 1–4

- **Per-Projekt-Schalter:** In diesem Schritt wurde keine direkte Umgehung des Ingestion-Schalters eingeführt. Das Ingestion-Gate bleibt vor der durable Aufnahme; `list_project_events` ist zusätzlich frisch gesperrt. Die Zwischenprompt-Ausnahme ist ein bewusstes Schritt-4-Design; ihre MCP-Starts laufen jedenfalls nicht an der strict Plugin-Naht vorbei.
- **Zwei-Token-/Consumer-Modell:** Der Release-Endpunkt prüft Token-Consumer-Art und Auftrags-Consumer-Art weiterhin (`ScmWorkOrderEndpoints.cs:97-107`); die smarten und klassischen Clients senden ihre jeweilige Art. Keine unmittelbare Aufweichung gefunden.
- **Watchdog/Host-Kontinuität:** Schritt 5 ändert die Watchdog- und Sessionhost-Semantik nicht; kein neuer Verstoß erkennbar.
- **Klassische Pull-Verarbeitung:** Sie nutzt bereits dieselbe aktivierungsbewusste Worker-Auflösung und strict starts, ist aber vom neuen serverseitigen Release-Endverhalten mitbetroffen. Das ist grundsätzlich konsistent zur generischen NotApplicable-Semantik, erzeugt jedoch eine falsch spezialisierte Diagnose für Classic (Residualbefund 6).

---

## Residualbefunde

1. **[hoch] Deaktivierte SCM-Provider-Plugins werden weiterverwendet statt als Zuordnungsproblem erkannt.**  
   Fundstellen: `SmartOrchestrationIngestionService.cs:51-58`, `:88-95`; `PluginManager.cs:59-62`; ungenutzte korrekte Alternative `PluginActivationService.cs:50-54`; ebenso `OrchestrationMcpToolService.cs:1119`.  
   Auswirkung: AK5-Fall „Provider-Plugin fehlt/deaktiviert" nicht erfüllt; deaktivierte Plugins bleiben fachlich aktiv.  
   Erwartete Korrektur: aktivierungsbewusste SCM-Auflösung in Ingestion und MCP-Repositoryauflösung; getrennte Diagnosen für fehlend, deaktiviert und ohne `IScmEventSource`; Regressionstests mit deaktiviertem Provider-Plugin.

2. **[hoch] Strict-Pluginversagen kann weiterhin als `ALREADY_ACTIVE` maskiert werden.**  
   Fundstellen: pauschaler Catch `OrchestrationMcpToolService.cs:1052-1055`; Strict-Ausnahme `PluginSelectionService.cs:88-94`; erneute Strict-Prüfung `DevelopmentProcessService.cs:167-187`, `:299-301`.  
   Auswirkung: AK3 ist in einem realen Aktivierungsrennen nicht erfüllt; zudem werden alle sonstigen `InvalidOperationException`-Startfehler falsch als bereits aktiv gemeldet.  
   Erwartete Korrektur: Strict-Pluginversagen typisiert bis zum MCP-Rand propagieren oder im Gateway/Starter eindeutig in `PluginConfigurationException` übersetzen; den Catch-all nicht weiter als AlreadyActive interpretieren.

3. **[mittel] Endlichkeit gilt nicht bei Release-Verlust oder Client-Crash vor dem Release.**  
   Fundstellen: Lease-Übernahme ohne Zähler `ScmWorkOrderStore.cs:379-390`; Zählung nur in `ReleaseAsync` `:439-451`; clientseitiger Lease-Ablauf-Pfad `ScmSmartWorkOrderPullService.cs:346-357`.  
   Auswirkung: Ein Crash-/Kommunikationsfehlermuster kann weiterhin unbegrenzte Zustellung desselben nicht zuständigen Ereignisses erzeugen.  
   Erwartete Korrektur: Zustellversuche serverseitig bereits beim Claim/Bei Lease-Übernahme begrenzen oder eine vergleichbare endliche Lease-Ablauf-Zählung definieren.

4. **[mittel] Falsche Instanzen können die acht Versuche vollständig verbrauchen, bevor eine zuständige Instanz drankommt.**  
   Fundstelle: auftragsweite monotone Zählung in `ScmWorkOrderStore.cs:441-444`.  
   Auswirkung: Kein Loop, aber möglicherweise falsch terminales Ende in Mehrinstanzen-Betrieb mit langsamer/offline zuständiger Instanz.  
   Einordnung: bewusste Plan-Konsequenz, aber ein reales Zustellrisiko; mindestens als dokumentierte Grenze zu entscheiden/zu akzeptieren.

5. **[mittel] Selbstheilung und Handlungsführung enden am terminalen Zustand ohne benannten Requeue-Schritt.**  
   Fundstellen: Zuordnungstext ohne Requeue-Hinweis `SmartOrchestrationIngestionService.cs:114-116`; Löschung nur bei erfolgreicher erneuter Ingestion `:156`; terminaler Zähler `ScmWorkOrderStore.cs:441-444`; manueller Reset erst in `RequeueFailedAsync` `:547-564`.  
   Auswirkung: Der Anwender kann die Ursache beheben und dennoch keine Verarbeitung/Heilung erhalten; die Meldung bleibt dann irreführend stehen.  
   Erwartete Korrektur: Diagnose und/oder Hilfe eindeutig auf die Server-Administration und das erneute Freigeben terminaler Aufträge verweisen.

6. **[niedrig] Die terminale Release-Diagnose ist für Classic-Aufträge falsch spezialisiert.**  
   Fundstellen: klassischer Release-Pfad `src/Softwareschmiede/Application/Services/ScmWorkOrderPullService.cs:234-240`; feste Smart-Diagnose `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:438`.  
   Auswirkung: Ein classic Consumer erhält nach terminalen Nichtzuständigkeits-Releases den Hinweis auf „Smart-Orchestrierungs-Aktivierung", obwohl dieser Modus für den Auftrag irrelevant sein kann.  
   Erwartete Korrektur: consumerabhängige oder neutrale Diagnose.

7. **[niedrig] Explizite Vertragsabdeckung ist nicht für alle vier Startwerkzeuge testgesichert.**  
   Fundstellen: positive gemeinsame Implementierung `OrchestrationMcpToolService.cs:764-835`; Tests vorhanden für `start_cli` und `start_issue_task`, nicht analog für Pull-Request-/Security-Start.  
   Auswirkung: geringes Regressionsschutzrest Risiko trotz gemeinsamer Naht.  
   Erwartete Korrektur: kleine parametrisierte MCP-Vertragstests für alle vier Werkzeuge inklusive Erststart und vorhandenem Klon.

8. **[niedrig] Nachweisdokumentation vermischt die AK-Nummerierung.**  
   Fundstelle: `docs/features/projekt-ereignisverarbeitung-schritt-5-projektzuordnung/test-results.md` ordnet das NotApplicable-Endverhalten in der Tabelle „AK3" zu, obwohl es im Projektplan AK4 ist.  
   Auswirkung: keine Codeverletzung, aber erschwerte Nachweisführung.  

---

## Prüfumfang und Einschränkungen

- Statische, skeptische Codeprüfung der produktiven Client-, MCP-, Ingestion- und Serverpfade an HEAD `e4916c00`.
- Die in `test-results.md` behaupteten vollständigen Build-/Testläufe wurden im Rahmen dieses Reviews nicht erneut ausgeführt; die Befunde folgen unabhängig davon direkt aus dem Code.
- Keine Hinweise auf Geheimnislecks in den neuen Plugin-/Zuordnungsdiagnosen gefunden: Es werden überwiegend Präfixe, Repositorybezeichner und EventKeys ausgegeben; der RuntimeStatus redigiert zusätzlich.
