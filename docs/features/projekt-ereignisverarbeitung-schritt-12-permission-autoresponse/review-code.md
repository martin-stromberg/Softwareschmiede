# Code-Review

Status: Befund während des Reviews behoben; keine offenen Blocking-Befunde

Hinweis: Selbst-Review durch den ausführenden Agenten — dokumentierte Abweichung, weil keine frischen Subagenten technisch startbar sind.

## Selbst durchgeführte Prüfungen

1. **Vollständigen Diff gelesen** (`git diff` über Produktiv- und Testdateien), insbesondere Kontrollfluss, Locking, Statusübergänge, Transportkorrelation und Testaussagen.
2. **Subscriber-Inventar selbst verifiziert:** Suche nach `InteractionRequested +=` in `src/Softwareschmiede`, `src/Softwareschmiede.App` und `plugins` ergab ausschließlich `src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs:129`. Die technische Definition „beaufsichtigt = Interaction-Subscriber vorhanden“ bildet daher derzeit die reale UI-Anmeldung ab.
3. **Alte irreführende Diagnosebenennung selbst verifiziert:** Suche nach `PermissionRequestsCancelled` in `src/Softwareschmiede` ergab keinen verbleibenden Produktivtreffer; die neutralen Zähler werden verwendet.
4. **Host-Audit-Herkunft selbst verifiziert:** `host_permission_decision` wird nur in `OrchestratedAcpSession.cs` mit `IsHostGenerated: true` erzeugt und im Mapper nur unter dieser Bedingung abgebildet.
5. **Format:** `dotnet format Softwareschmiede.slnx --verify-no-changes --verbosity minimal` wurde selbst ausgeführt, Exitcode 0, keine Ausgabe.

## Bewertung der zentralen Produktivänderungen

### `AcpSession.cs`

- Die Extraktion von `CompletePendingInteraction` erhält die bisherige Validierung unbekannter Optionen, das atomare Entfernen aus beiden Pending-Strukturen und die Überlappungsregel für den Laufzeitstatus.
- Der manuelle Pfad behält die Flush-Wartezeit; dadurch bleibt die Ordering-Zusage beim direkt anschließenden Session-Ende erhalten.
- Der Auto-Pfad verwendet dieselbe atomare Zustandsabschlusslogik. Eine zeitgleiche Session-Ende-Abbruchbehandlung wird fail-closed als bereits entschieden akzeptiert statt eine zweite Antwort zu erzeugen.
- Das Audit wird vor der Completion in das geordnete Eventlog gestellt; damit ist keine stille Gewährung möglich.
- Der Statusübergang bei überlappenden Requests bleibt durch den bestehenden Zähler korrekt: Solange weitere Pending-Requests existieren, kippt der Status nicht vorzeitig auf `Running`.

### `AcpPermissionRequestPolicy.cs`

- Die Auswahl nutzt ausschließlich `kind`/`optionId` und keine lokalisierten Anzeigenamen.
- `allow_once` wird bewusst vor breiteren Allow-Optionen gewählt; wiederholte Requests werden ohnehin einzeln beantwortet.
- Ohne erkennbare Allow-Option wird keine Option erfunden.

### `OrchestratedAcpSession.cs` und Transcript-Mapping

- Die Diagnose zählt nur geheimnisfreie Ereigniszahlen und Zeitpunkte. Titel/Optionen stehen ausschließlich im kuratierten Verlauf, nicht im Diagnose-Record.
- Das drainbare Audit enthält nicht die vollständige rohe Optionsliste und keine Requestparameter.
- Die Entscheidung wird in derselben drainbaren Update-Reihenfolge wie Agentenupdates persistiert und erhält dadurch den tatsächlichen Entscheidungszeitpunkt.

## Während des Reviews gefundener und behobener Befund

**Befund:** Die erste Fassung hätte ein agentenkontrolliertes `session/update` mit demselben Kind-String `host_permission_decision` ebenfalls als Host-Audit gemappt. Ein Agent hätte damit eine nicht existente hostseitige Freigabe im Verlauf vortäuschen können.

**Behebung:** `OrchestratedAcpUpdateObservation.IsHostGenerated` wurde ergänzt. Nur die hostseitig erzeugte Beobachtung trägt dieses Flag; `ProjectOrchestrationTranscriptMapper` ignoriert gleichnamige agentenkontrollierte Updates ohne Herkunftsmarkierung. Ein neuer negativer Mapper-Test und eine Shell-Testassertion belegen das Verhalten.

**Nachprüfung:** fokussierter Testlauf `FullyQualifiedName~ProjectOrchestrationTranscriptMapperTests|FullyQualifiedName~OrchestratedAcpSessionShellTests`: 20 erfolgreich, 0 fehlgeschlagen, 0 übersprungen.

## Weitere Einzelprüfungen

- `OrchestrationPromptComposer.cs`: Die frühere Aussage, Permission-Requests würden grundsätzlich abgelehnt, war nach der neuen Policy falsch und wurde in beiden Systemprompt-Varianten korrigiert. Die Werkzeugbegrenzung bleibt ausdrücklich bestehen; der Text stellt die Auto-Beantwortung nicht als Ermächtigung zum Umgehen dar.
- `AcpTestServer`-Änderung: Sie betrifft ausschließlich den deterministischen Testserver und macht den `exit_plan_mode`-Fall in den Testdaten explizit. Kein Produktivpfad.
- SCM-Adaptertests: Der neutrale Interaction-Subscriber ist eine bewusste Testfixture für den manuellen/zustandsbasierten Pfad. Er verändert keine Produktivsemantik und verhindert nur, dass die neue Auto-Policy die zu prüfenden Zwischenzustände vorab abschließt.
- Keine neue externe Abhängigkeit, keine Datenbankschemaänderung, keine UI-/Blazor-Änderung.
- `RaiseUiActionRequested`-Handler-Regel: nicht anwendbar.

## Verbleibende, bewusst akzeptierte fachliche Einschränkung

Die Auto-Gewähren-Policy ist ausdrücklich bestätigte Anforderung. Sie bedeutet dennoch, dass ein Permission-Request in einer unbeaufsichtigten Session nicht mehr automatisch eine wirkungslose Blockade ist. Die Implementierung macht diese Entscheidungen auditierbar, kann aber keine inhaltliche Gefährlichkeitsbewertung einzelner Tools leisten; ein solches Deny-Regelwerk ist ausdrücklich Nicht-Ziel dieses Schritts.

Offene Code-Befunde: keine.
