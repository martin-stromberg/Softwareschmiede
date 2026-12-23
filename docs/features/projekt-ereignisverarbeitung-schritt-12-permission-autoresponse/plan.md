# Umsetzungsplan

## Scope-Klärung

- **Verarbeitungseinheit:** die hostseitige ACP-Berechtigungsbehandlung in zwei Laufzeitpfaden: (1) aufgabenbezogene `AcpSession` (klassische und orchestrierte Worker-Sessions), (2) UI-lose `OrchestratedAcpSession` des Projekt-Orchestrierers, plus deren Verlaufs-/Audit-Mapping.
- **Auslösendes Ereignis:** eingehender `session/request_permission` des Agenten.
- **Erwartete Wirkung:** Ohne aktuell angemeldete UI wird die Anfrage sofort hostseitig beantwortet und der Turn läuft weiter; mit angemeldeter UI bleibt die bestehende Berechtigungskarte manuell. Jede Auto-Entscheidung erscheint mit Art/Entscheidung/Zeitpunkt im Session-Verlauf bzw. Orchestrierungs-Transkript.
- **Technische Bestimmung „unbeaufsichtigt“:** zum Eingangszeitpunkt hat `InteractionRequested` keinen Abonnenten. Die einzige produktive Subscription wird vom eingebetteten `AcpSessionViewModel` gesetzt und beim Schließen/Wechseln entfernt; sie repräsentiert daher die aktuelle UI-Interaktionsmöglichkeit. Die Orchestrierer-Hülle ist definitionsgemäß immer unbeaufsichtigt.
- **Umgang mit fehlenden Objekten:** keine neuen Domänenobjekte oder Persistenzentitäten. Fehlt eine erkennbare Allow-Option, wird die Anfrage protokollgemäß `cancelled`; dieser Fall wird ebenfalls auditiert.
- **Scope-Ausschlüsse:** keine Deny-Klassifikation einzelner gefährlicher Tools; keine Änderung an Devin-CLI oder `permission_mode=smart`; keine neue UI-Ansicht. Eine manuell gestartete, aber aktuell nicht in der UI eingebettete ACP-Session gilt der bestätigten Definition nach ebenfalls als unbeaufsichtigt und wird automatisch beantwortet — dies ist bewusst dynamisch am Bedienbarkeitszustand statt an der Startherkunft orientiert.
- **Status der Scope-Ausschlüsse:** bestätigt durch die im Auftrag dokumentierten Nutzerentscheidungen (2026-12-23); insbesondere „gewähren inkl. exit_plan_mode“ und „nur unbeaufsichtigte Sessions“. 

## Querschnittsliste

- `src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs`
- `src/Softwareschmiede/Infrastructure/Acp/AcpSessionEvent.cs` bzw. neue interne Policy-/Parser-Datei im selben Bereich
- `src/Softwareschmiede/Infrastructure/Orchestration/OrchestratedAcpSession.cs`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationTranscriptMapper.cs`
- Orchestrierungs-Zertifizierungsaufrufe der Permission-Diagnose (`DevinOrchestrationCertifier`, `CopilotOrchestrationCertifier`, `OrchestrationRealServerCertifier`) nur semantisch anpassen, keine Konzeptänderung
- Tests: `AcpSessionTests`, `AcpSessionServiceTests` (realer ACP-Testserver), `OrchestratedAcpSessionShellTests`, `ProjectOrchestrationTranscriptMapper`-Tests (vorhandene Testdatei suchen/ergänzen), `FakeAcpAgent`/ACP-Testserver nur soweit für Optionsvarianten nötig

## Umsetzungsschritte

### 1. Gemeinsame Permission-Normalisierung und Allow-Auswahl

1. Interne Hilfslogik im ACP-Bereich einführen, die `session/request_permission`-Parameter einheitlich auf Titel, ToolCallId, SessionId und normalisierte Optionen abbildet.
2. Auswahlpolicy implementieren:
   - Priorität 1: Option mit Kind/ID `allow_once` (case-insensitiv), weil sie die geringste dauerhafte Privilegierung erteilt.
   - Priorität 2: sonstige eindeutig erkennbare Allow-Optionen (`Kind` oder `OptionId` beginnt mit `allow`, z. B. `allow_always`) in angebotener Reihenfolge.
   - Keine Allow-Option: `cancelled`.
3. Keine heuristische Auswertung lokalisierter Anzeigenamen; Kind/OptionId sind die maschinellen Vertragsfelder.

### 2. Auto-Response in `AcpSession`

1. `HandleIncomingRequestAsync` registriert den Request wie bisher, protokolliert den Eingang und löst `InteractionRequested` aus.
2. Danach prüft die Session, ob ein `InteractionRequested`-Abonnent existiert:
   - **Ja:** keine Auto-Antwort; bisheriger manueller Pfad unverändert.
   - **Nein:** beste Allow-Option bestimmen und die Pending-Interaction sofort intern abschließen (`selected` mit OptionId oder `cancelled`). Die bestehende Statuslogik (`WaitingForInput` → `Running` bis Turn-Ende) wird wiederverwendet.
3. Vor dem Erfüllen der JSON-RPC-Antwort einen Notice-Eintrag ins geordnete Eventlog schreiben, z. B. „Berechtigungsanfrage automatisch gewährt: {Titel} — Option „{Name}“ ({OptionId}).“ bzw. „automatisch abgelehnt … keine Allow-Option“. Der Eintrag trägt automatisch `TimestampUtc` und die ToolCallId; Rohparameter werden nicht erneut als Freitext gespiegelt.
4. Die öffentliche manuelle `RespondToInteractionAsync` bleibt verhaltensgleich inklusive Flush-Wartezeit. Gemeinsame interne Abschlusslogik darf extrahiert werden, muss aber die bestehenden Validierungen und Überlappungsregeln erhalten.
5. Wiederholte Requests benötigen keinen Sonderfall: Jeder eingehende Request erhält eine eigene Pending-Interaction und wird einzeln entschieden.

### 3. Auto-Grant und Audit in `OrchestratedAcpSession`

1. Die bisherige sofortige `cancelled`-Behandlung durch dieselbe Allow-Auswahl ersetzen. Der Orchestrierer ist immer unbeaufsichtigt.
2. Diagnose semantisch korrigieren: RequestCount weiterhin geheimnisfrei zählen, zusätzlich GrantedCount/CancelledCount; die alte irreführende `PermissionRequestsCancelled`-Bezeichnung an allen internen Verwendungsstellen durch eine neutral benannte Anfragenzählung ersetzen.
3. Für jede Entscheidung ein kuratiertes hostseitiges Update in die drainbare Update-Liste einfügen: Art `host_permission_decision`, Titel/ToolCallId, Entscheidung, Options-ID/Anzeigename; keine Rohparameter, kein Secretmaterial.
4. `ProjectOrchestrationTranscriptMapper` bildet dieses Update auf einen durable sichtbaren System-/Audit-Text ab. Der gespeicherte `ProjectOrchestrationTranscriptEntry` erhält wie bisher den Zeitpunkt aus `TimestampUtc`.

### 4. Tests

Unit-/Integrationstests nach Repo-Konvention (xUnit + FluentAssertions):

1. **Auto-Response unbeaufsichtigt:** `AcpSession` ohne `InteractionRequested`-Subscriber erhält einen Permission-Request; der Prompt-Turn endet ohne manuelles Eingreifen, `allow_once` wurde transportiert, keine PendingInteraction bleibt.
2. **Kein Auto-Response mit UI-Subscriber:** Derselbe Test mit einem Subscriber bleibt pending; kein Outcome geht vor manueller Antwort heraus; nach `RespondToInteractionAsync` endet der Turn regulär.
3. **Beste Allow-Option:** Bei Optionen `reject_once`, `allow_always`, `allow_once` wird `allow_once` gewählt; bei ausschließlich `allow_always` wird `allow_always` gewählt.
4. **Keine Allow-Option:** Nur Reject-Optionen führen zu `cancelled` und Audit-Eintrag.
5. **Wiederholungsfestigkeit:** Zwei überlappende oder nacheinander ausgelöste Requests werden jeweils einzeln automatisch beantwortet.
6. **Audit:** Eventlog enthält Titel, Entscheidung/Option und einen Zeitstempel; der ACP-Transkript-Recorder bzw. Testserver-Frame-Log zeigt die tatsächliche `session/request_permission.response`.
7. **OrchestratedAcpSession:** echter ACP-Testserver-Prozess: Permission wird mit `selected`/`allow_once` beantwortet, der Turn endet, Diagnose zählt granted statt cancelled, drainbares Audit-Update ist vorhanden und vom TranscriptMapper lesbar.
8. Bestehende Permission-Tests, die den manuellen Pfad prüfen, erhalten einen expliziten UI-Ersatz-Subscriber, damit sie weiterhin die angemeldete Session repräsentieren.

### 5. Reale End-to-End-Abnahme

Keine neue Benutzer-Oberfläche und kein neuer sichtbarer UI-Fluss. Die reale Abnahme erfolgt auf Protokoll- und Prozessebene gegen den echten `Softwareschmiede.AcpTestServer` (nicht In-Memory-Mock):

- ACP-Session starten, Prompt mit Permission-Szenario senden, ohne UI-Subscriber laufen lassen.
- Nachweis: Der Turn endet ohne manuelle Interaktion; Frame-Log enthält die korrelierte `session/request_permission.response` mit `selected`/`allow_once`; Eventlog enthält die Auto-Entscheidung.
- Orchestrierungs-Hülle ebenfalls gegen den echten Testserverprozess; Nachweis über Turn-Ende, Frame-Log, Diagnose und drainbarem Audit-Update.

Diese Abnahme ist kein Ersatz für ein Verhaltenstest der realen Devin-CLI; eine produktive Devin-CLI wird in diesem Schritt nicht gestartet. Die Protokollsemantik ist aber mit einem realen stdin/stdout-Prozess statt nur In-Memory verifiziert.

## Akzeptanzszenarien (überprüfbar)

1. **Happy Path Worker/klassisch unbeaufsichtigt:** Permission-Request ohne UI-Subscriber → automatische beste Allow-Antwort, Turn-Ende ohne Mensch, Audit-Eintrag mit Zeitpunkt.
2. **Spezialfall `exit_plan_mode`:** Der Titel eines Requests wird nicht gesondert klassifiziert; ein Request mit Titel/Tool-Kontext `exit_plan_mode` durchläuft denselben Gewähren-Pfad. Testdaten benennen diesen Fall explizit.
3. **UI-angemeldet:** Subscriber vorhanden → pending Karte/Interaction bleibt, kein automatisches Outcome; manuelle Antwort weiterhin möglich.
4. **Negativfall:** keine Allow-Option → `cancelled`, Audit sichtbar; keine falsche Option wird erfunden.
5. **Wiederholung:** mehrere Permission-Requests werden jeweils einzeln beantwortet.
6. **Orchestrateur:** UI-lose Orchestrierung gewährt automatisch, schreibt durable kuratierte Transcript-Information und zählt die Entscheidung geheimnisfrei.
7. **Regression:** bestehende manuelle Überlappungs-, Status- und Session-Ende-Tests bleiben grün.
8. **Qualitätsnachweise:** voller Build, stabile Lane `Category!=OsInterface` synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, relevante OS-Interface-ACP-Tests separat, `dotnet format Softwareschmiede.slnx --verify-no-changes` sauber.

## Restrisiken (bewusst akzeptiert)

Die unabhängige Abnahme hat die folgenden Restrisiken bestätigt; sie sind bewusste Konsequenzen der
vom Anwender bestätigten Entscheidungen und werden nicht weiter behoben:

1. **„Beaufsichtigt ohne Mensch":** Das Vorhandensein eines UI-Subscribers (`InteractionRequested`)
   ist nicht gleichbedeutend mit tatsächlicher Antwortbereitschaft — ein minimiertes oder verdecktes
   Fenster lässt die Anfrage weiterhin beim Menschen warten, obwohl faktisch niemand hinsieht.
   Die Abgrenzung „beaufsichtigt = UI-Subscription" ist die bewusst gewählte Heuristik gemäß
   Nutzerentscheidung 1 (Geltungsbereich); ein schlafender Request in einer formal beaufsichtigten
   Session bleibt möglich und wird akzeptiert. Der umgekehrte Übergang (Aufsicht endet ohne Antwort)
   ist seit der Residuen-Nacharbeit dagegen abgedeckt: Beim Entfernen des letzten Subscribers werden
   pendelnde Anfragen automatisch nachbeantwortet (Audit-Grund `supervision_ended`).
2. **Race bei gerade öffnender UI:** Zwischen dem Eingang eines Permission-Requests und dem
   Abschluss des UI-Subscribe im ViewModel-Konstruktor liegt ein schmales Zeitfenster, in dem die
   Session noch als unbeaufsichtigt gilt und die Auto-Entscheidung bereits gefallen sein kann —
   die Karte erscheint dann nie, obwohl die Ansicht gleichzeitig öffnet. Das Verhalten ist bewusst
   dynamisch (der Aufsichtsstatus wird je Request neu bewertet); der Spalt ist schmal und wird
   akzeptiert.
3. **Einstufiges Sicherheitsniveau:** Durch das automatische Gewähren unbeaufsichtigter Sessions
   beruht der Schutz vor unerwünschten Werkzeugausführungen jetzt allein auf der Profil-Exklusion
   und den Deny-Regeln des `smart`-Permission-Mode der Devin-CLI. Ein eigenes zweistufiges
   Regelwerk in der Softwareschmiede ist ausdrücklich Nicht-Ziel (Nutzerentscheidung 2) und wird
   nicht in diesem Schritt eingeführt.

## Offene Punkte

Keine.
