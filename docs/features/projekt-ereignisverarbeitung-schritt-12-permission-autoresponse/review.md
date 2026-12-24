# Plan-Review

Status: Vollständig umgesetzt

Hinweis: Selbst-Review durch den ausführenden Agenten — dokumentierte Abweichung, weil in dieser Umgebung technisch keine frischen Subagenten startbar sind. Die Prüfung erfolgte bewusst gegen jedes Planelement und nicht nur gegen die geänderten Dateien.

| Planelement | Umsetzung | Nachweis |
|---|---|---|
| Gemeinsame Permission-Normalisierung | umgesetzt in `AcpPermissionRequestPolicy` inklusive SessionId, ToolCallId, Titel und Optionsnormalisierung | `src/Softwareschmiede/Infrastructure/Acp/AcpPermissionRequestPolicy.cs` |
| Maschinelle Allow-Auswahl ohne Namensheuristik | `allow_once` zuerst, danach sonstige `allow*`-Optionen; nur `kind`/`optionId` werden ausgewertet | `SelectBestAllowOption` in derselben Datei; Tests in `AcpSessionTests.cs` |
| Auto-Response nur ohne Interaction-Subscriber | `AcpSession.HandleIncomingRequestAsync` prüft nach dem Event die Subscriber-Anwesenheit und beendet bei vorhandener UI-Anbindung weiterhin manuell | `src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs` |
| Wiederholte Requests einzeln beantworten | jede eingehende Anfrage erhält eine eigene Pending-Interaction und wird separat abgeschlossen | Test `RequestPermission_Unattended_RepeatedRequests_AutoGrantAndAudit` mit zwei Requests |
| Atomare gemeinsame Abschlusslogik des manuellen und automatischen Pfads | `CompletePendingInteraction` enthält Validierung, Pending-Entfernung und Überlappungsstatus; `RespondToInteractionAsync` behält Flush-Wartezeit | `AcpSession.cs`; bestehende Überlappungs-/Status-Tests grün |
| Audit im geordneten Eventlog | Notice-Eintrag mit Titel, Entscheidung, Option, Grund und automatischem `TimestampUtc`; strukturierte Nutzlast ohne Wiederholung der vollständigen Rohparameter | `CreateAutoPermissionAuditEvent`; Tests prüfen Text und Rohfelder |
| OrchestratedAcpSession auto-grant statt pauschalem Cancel | gemeinsame Policy wird verwendet; ohne Allow-Option bleibt `cancelled` | `HandleIncomingRequestAsync` in `OrchestratedAcpSession.cs` |
| Geheimnisfreie Diagnose mit neutraler Zählung | `RequestCount`, `GrantedCount`, `CancelledCount`, `LastRequestUtc`; keine Titel/Parameter in der Diagnose | `OrchestratedAcpPermissionDiagnostics`; Shell-Test inklusive Reflexionsassertion |
| Drainbares kuratiertes Orchestrierungs-Audit | Update-Art `host_permission_decision` mit Entscheidung, Option, Titel/ToolCallId, aber ohne rohe Optionsliste/Parameter | `OrchestratedAcpSession.cs`; Shell-Test |
| Verhinderung agentenseitig vorgetäuschter Host-Audits | `OrchestratedAcpUpdateObservation.IsHostGenerated` ergänzt; Mapper bildet hosteigene Audit-Arten nur bei dieser Herkunftsmarkierung ab | `OrchestrationModels.cs`, `ProjectOrchestrationTranscriptMapper.cs`, neuer Spoofing-Test |
| TranscriptMapper-Abbildung | lesbarer Notice-Text für Gewähren und Abbruch | `ProjectOrchestrationTranscriptMapper.cs`, `ProjectOrchestrationTranscriptMapperTests.cs` |
| Testserver-/Realprozessnachweis klassische Session | echter stdin/stdout-`Softwareschmiede.AcpTestServer`, Prompt mit `exit_plan_mode`, Turn endet ohne Mensch; Transcript enthält `selected`/`allow_once` | `AcpSessionServiceTests.SendPrompt_UnattendedExitPlanModePermission_AutoGrantsAllowOnceAgainstRealServer` |
| Realprozessnachweis Orchestrierung | Shell-Test gegen denselben echten Testserverprozess mit Frame-Log, Diagnose und drainbarem Audit-Update | `OrchestratedAcpSessionShellTests.PromptAsync_PermissionRequestIsAutoGrantedCountedAndAuditedSecretFree` |
| Bestehende manuelle Permission-Tests repräsentieren angemeldete Sessions | expliziter neutraler Interaction-Subscriber in `AcpSessionTests` und SCM-Adaptertests | `MarkAttended` bzw. dokumentierter Subscriber im Testfixture |
| Zertifizierungsdiagnosen semantisch anpassen | Zählzugriffe auf neutralen `PermissionRequestCount` umgestellt und missverständliche „nicht bedienbar/cancellbar“-Formulierungen neutralisiert | drei Certifier-Dateien; Fake-Devin-Zertifizierungstests fokussiert grün |
| Orchestrierungs-Prompt nicht mehr falsch über pauschale Ablehnung | Systemprompts beschreiben hostseitige automatische Beantwortung ehrlich, ohne die Werkzeugbegrenzung aufzuweichen | `OrchestrationPromptComposer.cs`, erweiterter Composer-Test |

## Abdeckung der Akzeptanzszenarien

1. Unbeaufsichtigter Happy Path: durch In-Memory-Tests und Realprozess-Test abgedeckt.
2. `exit_plan_mode`: im Realprozess-Test explizit benannt; keine titelbasierte Sonderklassifikation eingebaut.
3. UI-angemeldet: `RequestPermission_AttendedSubscriber_StaysPendingUntilManualResponse` prüft ausdrücklich, dass vor der manuellen Antwort kein Outcome herausgeht.
4. Keine Allow-Option: `cancelled` plus Audit getestet.
5. Wiederholung: zwei Requests in einem Turn getestet.
6. Orchestrierer: Realprozess-Shell-Test mit Diagnose, Drain-Audit und Frame-Nachweis.
7. Regression: bestehende manuelle Überlappungs-, Status- und Session-Ende-Tests laufen weiter im selben Testbestand.
8. Qualitätsnachweise: finale Gesamtauswertung erfolgt erst in `test-results.md`; fokussierte Vorläufe waren grün.

## Offene Aufgaben

Keine gegen den Plan.

## Ehrliche Einschränkungen des Selbst-Reviews

- Reviewer und Implementierer sind identisch; Betriebsblindheit ist nicht ausgeschlossen.
- Die bestätigte Auto-Gewähren-Policy ändert die praktische Bedeutung einer Permission-Eskalation in unbeaufsichtigten Sessions: Sie ist nicht mehr automatisch eine wirkungslose Blockade. Das ist keine unbeabsichtigte Planabweichung, sondern die ausdrücklich bestätigte Produktentscheidung. Die bestehenden Zertifizierungen zählen solche Eskalationen weiterhin als unerwartete Abweichung von vorkonfigurierten Werkzeugregeln; sie beweisen jedoch — wie zuvor — mit der Fake-CLI nur das skriptierte Verhalten dieser Fake-CLI, nicht das reale Modell-/CLI-Verhalten.
