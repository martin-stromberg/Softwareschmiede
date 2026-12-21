# Abnahme Entwicklungsschritt 1 — Per-Projekt-Schalter für die smarte Orchestrierung

**Prüfstand:** Branch `projekt-ereignisverarbeitung-schritt-1-projekt-schalter`, Commit `a56c1e8b`  
**Prüfungsart:** unabhängige, read-only durchgeführte Abnahme am Produktivcode sowie stichprobenartige Prüfung der Tests und Nachweisdokumentation  
**Datum:** 2026-12-20

## Gesamturteil

**Nicht abgenommen — unter den verbindlich formulierten Akzeptanzkriterien derzeit nicht mergefähig.**

Der implementierte Schalter funktioniert als **Aufnahmefilter für neu eingehende smarte SCM-Transportaufträge** weitgehend sauber: Ein deaktiviertes Projekt nimmt neue Ereignisse nicht durable auf, protokolliert die Ablehnung im Audit und meldet den Transportauftrag ohne Endlos-Retry als abgeschlossen. Der sichere Default `false` ist ebenfalls korrekt umgesetzt.

Die verbindlichen Kriterien verlangen jedoch mehr: Bei deaktiviertem Projekt darf **kein Ereignis orchestriert und keine Aufgabe gestartet werden** bzw. ein deaktiviertes Projekt darf **niemals verarbeitet werden**. Diese Zusagen werden downstream nicht eingehalten: Bereits durable vorgehaltene Ereignisse und bestehende Sessions werden ohne Prüfung von `SmartOrchestrationEnabled` weiterhin wiederhergestellt, geweckt, gebündelt und zugestellt. Die Lücke ist kein rein theoretischer Testpfad, sondern eine direkte Folge der bewusst durable entkoppelten Ingestion-/Verarbeitungsarchitektur.

Die Schrittunterlagen benennen diese Einschränkung zwar, belegen aber zugleich, dass sie keine endgültig abgenommene Scope-Entscheidung ist: In `schritt-1-nachweis/requirement.md:18-19` ist der Ausschluss für bereits vorgehaltene Ereignisse noch **offen**; `schritt-1-nachweis/plan.md:13` stuft ihn lediglich als konservative delegierte Entscheidung ein und sagt ausdrücklich „zur Nachbestätigung an den Anwender im Abschlussbericht“. Eine solche noch nicht bestätigte Scope-Einengung kann die verbindlichen Abnahmekriterien nicht ersetzen.

## Bewertung der Akzeptanzkriterien

Verbindliche Bewertungsgrundlage sind die im Schritt-Requirement selbst wiederholten drei Kriterien (`schritt-1-nachweis/requirement.md:44-46`). Sie entsprechen der vom Auftraggeber für diese Abnahme vorgegebenen Formulierung.

| Kriterium | Ergebnis | Kurzbegründung |
|---|---|---|
| **AK 1: Schalter pro Projekt; bei deaktiviertem Projekt kein orchestriertes Ereignis/keine Aufgabe; Ablehnung nachvollziehbar; keine Endlos-Retry-Schleife** | **Nicht erfüllt** | Für **neu eingehende** Transportaufträge erfüllt. Für bereits durable vorgehaltene Ereignisse und bestehende Sessions fehlt jede downstream Prüfung; diese Ereignisse können nach Deaktivierung weiter orchestriert werden. |
| **AK 2: Bestehende und neue Projekte sicher standardmäßig deaktiviert; Aktivierung dokumentiertes Opt-in; Wechsel wirkt ohne App-Neustart** | **Erfüllt** | Migration und CLR-Neuanlage starten mit `false`; die Aktivierung ist dokumentiert und UI-/Service-seitig explizit; die Ingestion liest den aktuellen Wert je Ereignis ohne Cache und daher ohne Neustart. Die Wirkung ist allerdings auf die Neuaufnahme begrenzt (siehe AK 1). |
| **AK 3: Filter unabhängig vom globalen Smart-Modus; bei aktivem Smart-Modus wird deaktiviertes Projekt niemals verarbeitet** | **Nicht erfüllt** | Der Ingestion-Filter selbst ist global unabhängig. Das Wort „niemals“ ist jedoch downstream verletzt: Rescan, Session-Wiederherstellung und Batch-Zustellung verarbeiten durable Ereignisse deaktivierter Projekte weiter. |

## Nachweise und Fundstellen

### 1. Umgesetzter und funktional positiver Aufnahmefilter

Der Produktivpfad für neue smarte SCM-Ereignisse ist korrekt angeordnet:

- Projektauflösung und idempotente Wiederholungsprüfung erfolgen zuerst; danach liest `SmartOrchestrationIngestionService` den Projektschalter je Auftrag frisch aus der Datenbank (`src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs:170-181`). Es gibt keinen Cache; dadurch wirkt ein Wechsel für später eingehende Aufträge ohne Anwendungsneustart.
- Bei fehlendem Projekt-Datensatz wird fail-safe wie „deaktiviert“ behandelt, weil die `bool`-Projektion ohne Treffer `false` liefert (`SmartOrchestrationIngestionService.cs:175-181`).
- Bei `false` erfolgt die Ablehnung vor der Absenderprüfung und vor jeder durable Aufnahme (`SmartOrchestrationIngestionService.cs:189-198`). Erst im nicht abgelehnten Pfad folgt die eigentliche Aufnahme über `eventStore.IngestAsync` (`SmartOrchestrationIngestionService.cs:233`).
- Die Ablehnung wird mit `ToolName = "ingestion_project_disabled"`, `Outcome = "rejected"` und einem stabilen, handlungsorientierten Kurzcode im Audit gespeichert (`SmartOrchestrationIngestionService.cs:253-271`). Der deutsche Anzeigename ist registriert (`src/Softwareschmiede/Application/Services/ProjectOrchestrationAuditDisplayNames.cs:26`), und die UI zeigt Tool, Ergebnis und vollständigen Fehlercode an (`src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs:1092-1103`).
- Der Pull-Dienst meldet die projektbedingte Ablehnung als `Completed` (`src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs:171-181`) und stößt wegen `!result.ProjectDisabled` keine Orchestrierungsbenachrichtigung an (`ScmSmartWorkOrderPullService.cs:196-203`). Dadurch entsteht für **neu abgelehnte** Transportaufträge keine Endlos-Wiederholung.

Diese Teilumsetzung ist substanziell und nicht nur deklarativ.

### 2. Blockierender Abnahmemangel: durable Bestands- und Recovery-Pfade ignorieren den Schalter

Die Verarbeitung ist bewusst durable von der Aufnahme entkoppelt. Deshalb ist der Normalfall nicht „Ereignis wird sofort nach Aufnahme vollständig verarbeitet“, sondern: Ereignisse können pending, delivered oder processing bestehen, während eine Pause läuft, der Agent beschäftigt ist, ein Fehler/Backoff auftritt, ein Pluginwechsel läuft oder die Anwendung neu gestartet wird.

Genau diese Bestands- und Recovery-Pfade prüfen `SmartOrchestrationEnabled` nicht:

- `ProjectOrchestrationSessionHost.DeliverPendingEventsAsync` startet zunächst die Session (`src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:464-470`). `EnsureSessionAsync` startet das Backend bzw. den Agentenprozess (`ProjectOrchestrationSessionHost.cs:753-868`, insbesondere `StartAsync` in Zeile 814 und `StartNewSessionAsync` in Zeilen 861-868).
- `PrepareNextDeliveryAsync` prüft Pause/FIFO und erzeugt anschließend über den Event-Store Zustellbatches, ohne den Projektschalter erneut zu lesen (`ProjectOrchestrationSessionHost.cs:510-542`).
- `ProjectOrchestrationEventStore.CreateDeliveryBatchAsync` filtert nur nach Projekt und Status `Pending`, nicht nach `SmartOrchestrationEnabled` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationEventStore.cs:187-201`).
- Nach einem Anwendungsneustart stellt `RestoreSessionsAsync` Hosts für alle Projekte mit persistierter Session-ID oder durable pending/delivered/processing Ereignissen wieder her — ebenfalls ohne Projektschalter-Filter (`src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:867-920`). Dieser Pfad ist produktiv beim Anwendungsstart aktiv (`src/Softwareschmiede.App/App.xaml.cs:139`).
- Der pending-Rescan sammelt alle Projekte mit durable pending/delivered/processing Ereignissen oder Zwischenprompts ohne Projektschalter-Filter (`ProjectOrchestrationSessionManager.cs:701-727`) und erzeugt/weckt anschließend über `ResumeProjectIngestAsync` einen Host (`ProjectOrchestrationSessionManager.cs:669-690`).

#### Konkretes Verletzungsszenario

1. Projekt A ist aktiviert; ein Ereignis wird durable als `Pending` aufgenommen (`ProjectOrchestrationEventStore.cs:97-100`).
2. Vor der Zustellung wird die Anwendung neu gestartet, das Projekt pausiert, der Agent ist beschäftigt oder ein Recovery-/Backoff-Fenster liegt vor.
3. Der Anwender deaktiviert die smarte Orchestrierung für Projekt A.
4. Der Neustart- oder Rescan-Pfad findet das durable Ereignis weiterhin, erzeugt/weckt einen Host und stellt den Batch zu — ohne den Schalter zu prüfen.
5. Der Agent kann das Ereignis verarbeiten und daraus Aufgaben starten.

Damit ist die Kernaussage „bei deaktiviertem Projekt wird kein Ereignis orchestriert und keine Aufgabe gestartet“ nicht gewährleistet. Das Szenario ist praxisrelevant, weil die durable Entkopplung ausdrücklich für Neustarts, Wiederzustellung und kontrollierte Übergänge gebaut wurde.

Besonders kritisch ist dabei der Upgrade-Fall: Bestandsprojekte erhalten durch die Migration den sicheren Wert `false`. Hatte ein solches Projekt vor dem Update bereits eine persistierte Orchestrierungs-Session oder durable unverarbeitete Ereignisse, stellt `RestoreSessionsAsync` sie beim nächsten Anwendungsstart trotz des neuen sicheren Defaults wieder her. Der Default ist damit datenbankseitig sicher, verhindert aber die Fortsetzung bereits bestehender Verarbeitung nicht.

Zusätzlich passieren idempotente Wiederholungen bereits verarbeiteter Ereignisse die Schalterprüfung gar nicht: Der Retention-/Duplikatpfad endet vor ihr mit `Completed` und implizit `ProjectDisabled = false` (`SmartOrchestrationIngestionService.cs:152-168`). Eine solche Wiederholung nimmt das Ereignis zwar nicht erneut auf, kann aber denselben Benachrichtigungsweg wie eine frische Aufnahme auslösen. Da der Host seine Session vor der Prüfung vorhandener Arbeit startet (`ProjectOrchestrationSessionHost.cs:464-470`), kann selbst ein Duplikat eines Alt-Ereignisses ein deaktiviertes Projekt als Wecksignal nutzen; liegt noch Bestandsarbeit vor, wird sie anschließend zugestellt.

### 3. Sicherer Default und dokumentiertes Opt-in

Positiv verifiziert:

- Die Migration fügt `SmartOrchestrationEnabled` mit `nullable: false, defaultValue: false` hinzu; bestehende SQLite-Zeilen erhalten dadurch `false` (`src/Softwareschmiede/Migrations/20261220190810_AddProjectSmartOrchestrationEnabled.cs:11-18`).
- Die Entität dokumentiert den sicheren Default (`src/Softwareschmiede/Domain/Entities/Project.cs:43-45`).
- `ProjectService.CreateAsync` setzt das Flag nicht; neue Projekte erhalten daher den CLR-/Datenbankdefault `false` (`src/Softwareschmiede/Application/Services/ProjectService.cs:77-87`).
- Die Service-Methode zum Umschalten ist persistent und projektbezogen (`src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs:133-143`).
- Die UI bietet den Schalter im Orchestrierungsbereich an (`src/Softwareschmiede.App/Views/ProjectDetailView.xaml:227-242`) und ruft den Service direkt auf (`ProjectDetailViewModel.cs:979-1000`). Die Rückmeldungen sprechen zutreffend von **neuen** Ereignissen.
- Hilfe und Änderungsprotokoll beschreiben Opt-in, sicheren Default und überwiegend auch ausdrücklich die Beschränkung auf neue Ereignisse (`docs/help/projekte/orchestrierung-ui.md:9`, `docs/help/projekte/orchestrierung-ui.md:29`, `changes.log:3-5`).

### 4. Unabhängigkeit vom globalen Smart-Modus

Der Ingestion-Service selbst liest keinen globalen Smart-Schalter; die Projektentscheidung ist damit implementierungsseitig unabhängig (`SmartOrchestrationIngestionService.cs:170-198`). Der Pull-Dienst läuft zwar nur im global aktivierten smarten Modus, aber genau dort gilt der Projektfilter für neue Aufträge zusätzlich.

Die klassische Verarbeitung ist im smarten Modus hart deaktiviert (`src/Softwareschmiede/Application/Services/ScmWorkOrderEventIngestionService.cs:55-62`). Es wurde kein Produktivpfad gefunden, über den klassische Beobachtungen in smarte `ProjectOrchestrationEvents` umgelenkt werden.

Trotzdem ist AK 3 wegen des Wortes „niemals“ nicht erfüllt: Die downstream Recovery- und Batch-Pfade verarbeiten Bestandsereignisse deaktivierter Projekte bei aktivem globalem Smart-Modus weiter.

## Skepsis-Gegenprobe: Einspeise- und Umgehungspfade

Ergebnis der gezielten Gegenprobe:

1. **Einziger produktiver Schreibpfad:** Der einzige produktive Aufruf von `ProjectOrchestrationEventStore.IngestAsync` ist `SmartOrchestrationIngestionService.cs:233`; der einzige produktive `Add` auf `ProjectOrchestrationEvents` liegt im Store selbst (`ProjectOrchestrationEventStore.cs:100`).
2. **Keine klassische Umgehung:** `ScmWorkOrderEventIngestionService` bricht im smarten Modus vor klassischer Verarbeitung ab (`ScmWorkOrderEventIngestionService.cs:55-62`) und schreibt keine smarten Orchestrierungsereignisse.
3. **Keine MCP-/Tool-Umgehung gefunden:** Es wurde kein Produktivcode gefunden, der smarte Ereignisse an der Ingestion vorbei direkt anlegt.
4. **Direkte Seeds sind test-only:** Direkte `ProjectOrchestrationEvents.Add`-Aufrufe außerhalb des Stores existieren in Testcode, darunter `src/Softwareschmiede.Tests/E2E/E2E_ProjectOrchestration.cs:410` und `:463`. Sie sind kein Produktiv-Bypass. Sie zeigen aber zugleich, dass downstream keine defense-in-depth-Prüfung existiert.
5. **Kein alternativer externer Einspeisepfad gefunden:** Für neu eintreffende serverseitige smarte Arbeitsaufträge ist der implementierte Filter daher der wirksame und vollständige Gatekeeper.

Die Gegenprobe entlastet also die **Neuaufnahme**, bestätigt aber zugleich den Abnahmemangel: Die Verletzung entsteht nicht durch einen alternativen Einspeisepfad, sondern durch den regulären produktiven Recovery-/Zustellpfad bereits aufgenommener Ereignisse.

## Tests und Nachweisdokumentation

Stichprobenbewertung:

- Die Integrations-Tests der Ingestion sind echte, assertionsstarke Tests. Sie prüfen Ablehnung, fehlende durable Aufnahme, fehlende Watermark-Fortschreibung, Audit-Inhalt und Completed ohne Retry (`src/Softwareschmiede.Tests/Application/Services/SmartOrchestrationIngestionServiceTests.cs:263-297`).
- Der Neustartfreiheits-Test verwendet dieselbe Service-Instanz und schaltet mehrfach um; er belegt die neustartfreie Wirkung **für neu eingehende Aufträge** (`SmartOrchestrationIngestionServiceTests.cs:299-328`).
- Der Pull-Test prüft die serverseitige Endmeldung, das Fehlen einer durable Aufnahme und den Audit-Vermerk (`src/Softwareschmiede.Tests/Application/Services/ScmSmartWorkOrderPullServiceTests.cs:315-355`).
- Der Roundtrip-Test des Schalters prüft den sicheren Default sowie persistente Aktivierung/Deaktivierung direkt in der Datenbank (`src/Softwareschmiede.Tests/Application/Services/OrchestrationPromptTests.cs:138-169`).
- Der E2E-Test belegt die UI-Bedienung und die sichtbare Statuszeile, seedet Orchestrierungsereignisse aber direkt in die Datenbank (`E2E_ProjectOrchestration.cs:410`, `:463`). Er prüft daher nicht die reale Kette Transportauftrag → Ingestion-Filter → keine durable Aufnahme. Die vorhandenen Integrations-Tests decken diese Kette weitgehend ab.
- Es existiert kein Test für die entscheidende Bestandsfall-Kombination: durable pending/delivered/processing Ereignisse oder persistierte Session → Deaktivierung → Rescan/Neustart/Host-Zustellung. Die vorhandenen Schaltertests enden an der Ingestion bzw. am Flag-Roundtrip; `RestoreSessionsAsync`- und Host-Tests kennen den neuen Schalter nicht.
- Die eingesehenen Screenshots sind real und plausibel; sie zeigen den aktivierten bzw. deaktivierten Zustand. Auffällig ist dabei zugleich der weiterhin „Aktiv“ angezeigte Sessionstatus nach Deaktivierung — ein sichtbares Symptom der ingestion-only Semantik.
- Die behaupteten 3807 erfolgreichen stabilen Tests wurden in dieser Abnahme nicht erneut ausgeführt. Die Testdateien und zentralen Assertions existieren jedoch wirklich; es handelt sich nicht um Platzhalter.

### Dokumentationsbefunde

- Die Schrittunterlagen sind transparent, dass die Lücke bei bereits vorgehaltenen Ereignissen bewusst besteht; zugleich ist der Scope-Ausschluss im Requirement noch offen und im Plan nur delegiert/zur Nachbestätigung vorgemerkt (`schritt-1-nachweis/requirement.md:18-19`, `schritt-1-nachweis/plan.md:13`). Das ist redlich, aber eben keine Abnahme der Einengung.
- Große Teile der Produktdokumentation sind inzwischen präzise: Die UI-Hilfe sagt ausdrücklich, dass nur neue Ereignisse abgelehnt und bereits vorgehaltene nicht verworfen werden (`docs/help/projekte/orchestrierung-ui.md:9`, `:29`); dasselbe steht im Änderungsprotokoll (`changes.log:4-5`) und in der Plugin-Dokumentation (`docs/help/plugins/copilot-acp-orchestrierung.md:141`).
- Zugleich bleiben massiv sichtbare Stellen intern widersprüchlich bzw. übersteigen die tatsächliche Semantik: `README.md:68` behauptet „Selbst bei aktiviertem Smart-Modus wird ein deaktiviertes Projekt niemals verarbeitet“, obwohl derselbe Absatz anschließend die Nichtverwerfung bereits aufgenommener Ereignisse einräumt. Ebenso steht in `docs/help/projekte/orchestrierung-betrieb.md:10` pauschal „niemals verarbeitet“, während Zeile 16 zutreffend auf „nur auf neu eingehende Ereignisse“ einschränkt. Diese Formulierungen müssen harmonisiert werden — unabhängig davon, für welche Scope-Entscheidung sich der Nutzer entscheidet.
- Kleinere Nachweisinkonsistenzen ohne eigenständigen Abnahmeimpact: `test-results.md` verweist auf einen Screenshot-Pfad unter `docs/features/...`, tatsächlich liegen die Bilder unter `docs/projects/projekt-ereignisverarbeitung/schritt-1-nachweis/screenshots`; die Usability-Review nennt den Commit-Zustand „uncommitted“, obwohl das Paket inzwischen in `a56c1e8b` committed ist.

## Weitere Restrisiken und Beobachtungen

1. **Audit-Korrelation ist begrenzt:** Die Ablehnung enthält Projekt, Repository, Zeitpunkt und einen zufälligen Correlation-Wert, aber weder Event-Key, Delivery-ID noch Serversequenz (`SmartOrchestrationIngestionService.cs:262-271`). Die Entscheidung ist sichtbar, bei mehreren nahe beieinanderliegenden Ereignissen jedoch nur eingeschränkt einem konkreten SCM-Ereignis zuordbar. Das ist kein stiller Verlust und daher kein eigenständiger Blocker, aber ein Nachvollziehbarkeitsrisiko.
2. **Aktivierung stößt Bestandsarbeit nicht gezielt an:** `SetSmartOrchestrationEnabledAsync` ändert nur das Flag (`ProjectOrchestrationService.cs:136-142`). Falls downstream künftig korrekt gefiltert wird, muss auch definiert werden, ob und wie bereits vorgehaltene Ereignisse nach erneuter Aktivierung fortgesetzt werden.
3. **Race-Fenster sind nicht vollständig ausgeschlossen:** Der Schalter wird je Auftrag gelesen, aber Lesen, Policy-Prüfung und durable Aufnahme sind nicht mit dem UI-Umschalten in einer gemeinsamen Projekttransaktion synchronisiert. Für die Anforderung „ohne Neustart“ ist das ausreichend; es ist jedoch keine strikte sofortige global serialisierte Zustandsumschaltung.
4. **Zwischenprompts bleiben unberührt:** Der Schalter ist bewusst ereignisbezogen. Manuelle Zwischenprompts und bereits laufende Sessions werden nicht gestoppt. Das kann produktseitig so gewollt sein, muss dann aber eindeutig als Semantik bestätigt und dokumentiert werden.

## Mergefähigkeit

**Als Umsetzung der verbindlichen Schritt-1-Kriterien: nicht mergefähig.**

Technisch ist der neue Ingestion-Filter sauber platziert, getestet und für neue Transportaufträge wirksam. Er wäre als Teilfunktion „Opt-in für die Aufnahme neuer smarter SCM-Ereignisse“ grundsätzlich tragfähig. Der Schritt wird jedoch als Projekt-Schalter dafür abgenommen, dass deaktivierte Projekte nicht verarbeitet werden. Genau diese zentrale Verhaltenszusage ist wegen der durable Bestands- und Recovery-Pfade nicht erfüllt.

## Erforderliche Entscheidung bzw. Nacharbeit

Vor einer erneuten Abnahme ist einer der beiden Wege erforderlich:

### Weg A — Verbindliche Kriterien vollständig umsetzen

Den Schalter zusätzlich downstream wirksam machen. Mindestens zu klären und umzusetzen wären:

- keine Batch-Bildung/Zustellung von SCM-Ereignissen für deaktivierte Projekte in `PrepareNextDeliveryAsync` bzw. `CreateDeliveryBatchAsync`;
- kein ereignisgetriebener Host-/Agentenstart für deaktivierte Projekte in `RestoreSessionsAsync`, `RunPendingWorkRescanAsync` und `ResumeProjectIngestAsync`;
- eine explizite Semantik für bestehende Sessions und Zwischenprompts (nur Ereignis-Zustellung stoppen oder Orchestrierung insgesamt pausieren/beenden);
- keine automatische Löschung oder fälschliche Markierung vorgehaltener Ereignisse als verworfen, solange keine Nutzerentscheidung zur endgültigen Endbehandlung vorliegt;
- definiertes Verhalten bei erneuter Aktivierung, einschließlich gezieltem Wiederanstoß vorhandener pending Ereignisse;
- Regressionstests für mindestens: pending Backlog → Deaktivierung → Rescan/Neustart → keine Zustellung/kein Agentenstart sowie Deaktivierung während laufender Session.

### Weg B — Scope verbindlich und nutzerbestätigt einschränken

Der Nutzer bestätigt ausdrücklich, dass Schritt 1 ausschließlich **neu eingehende** Ereignisse filtert und dass bereits durable vorgehaltene Ereignisse sowie laufende Sessions bewusst weiterlaufen dürfen. Dann müssen Akzeptanzkriterien, Plan, Hilfe und Release-Notes konsistent auf diese engere Semantik umformuliert werden. Formulierungen wie „niemals verarbeitet“ oder „kein Ereignis wird orchestriert“ wären ohne Zusatz „neu eingehend“ nicht zulässig. Die downstream Absicherung sollte dennoch als eigenständiger Mangel/Folgeschritt erfasst werden, weil sie für die Zielaussage „nur dieses Repository wird verarbeitet“ praktisch relevant ist.

## Abschließende Feststellung

Die Implementierung ist keine Scheinlösung: Der wichtigste neue Pfad ist real, nachvollziehbar und mit sinnvollen Tests versehen. Die Abnahme scheitert nicht an Kleinigkeiten, sondern an einer zentralen Semantiklücke zwischen „neue Ereignisse werden nicht aufgenommen“ und „ein deaktiviertes Projekt wird nicht verarbeitet“. Solange diese Lücke entweder nicht geschlossen oder nicht ausdrücklich vom Nutzer als verbindlicher Scope akzeptiert ist, lautet das Abnahmeergebnis:

**Entwicklungsschritt 1: nicht abgenommen.**
