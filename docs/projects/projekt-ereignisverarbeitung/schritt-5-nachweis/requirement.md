# Anforderung (übersetzt)

**Anforderungstyp:** Feature-Wunsch mit Fehlerbehebungsanteil (Issue #587 und der codeverifizierte M4-Endlos-Loop)
**Quelle:** `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Schritt 5; Kontext `docs/projects/projekt-ereignisverarbeitung/kontext/issue-587.txt`

## Titel

Korrekte Projektzuordnung, deterministische Worker-Ausführung und Ende des NotApplicable-Loops

## Ausgangslage / beobachtetes Fehlverhalten

1. **Plugin-Auflösung aktivierungs- und projektblind (Issue #587):** Orchestriert gestartete Aufgaben laufen über `OrchestrationExecutionGateway.StartOrRestartAsync` in `DevelopmentProcessService.StartProcessAndCliAsync` bzw. `RestartCliAsync` ohne `strictPluginSelection`. Der Nicht-Strict-Pfad nutzt `PluginSelectionService.ResolveDevelopmentAutomationPluginAsync`; diese Auflösung kennt weder Projekt-Defaults noch die Aktivierung und bevorzugt im Fallback `copilot` über `GetAiFallbackSortKey` (`PluginSelectionService.cs:410`). Die falsche Wahl wird anschließend als `WorkItem.AiPluginPrefix` persistiert. Der bereits vorhandene korrekte Resolver `ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync` wird bislang im klassischen Pfad genutzt, nicht im smarten Ausführungs-Gateway.
2. **FehlerMaskierung:** `OrchestrationMcpToolService.TryStartExecutionAsync` bildet jede `InvalidOperationException` auf denselben already-active/Startfehler-Pfad ab. Ein echter Plugin-Konfigurationsfehler ist dadurch nicht von „bereits aktiv“ unterscheidbar.
3. **NotApplicable-Endlos-Loop (M4):** Für ein Repository ohne lokales Projekt endet die smarte Ingestion als `NotApplicable`; der Pull-Dienst gibt den Serverauftrag über `claims/release` sofort wieder frei. Serverseitig zählt Release bewusst nicht als Versuch (`ScmWorkOrderStore.ReleaseAsync`), sodass derselbe Auftrag minütlich erneut geliefert und freigegeben wird — unbegrenzt und ohne anwendersichtbaren Vermerk.
4. **Zuordnungsdiagnose nicht anwenderseitig sichtbar:** Repository-Konflikte werden zwar bereits mit handlungsleitender Diagnose als `Failed` gemeldet, sind aber für die Anwenderin in der App nicht als offener Zustand sichtbar. Ereignisse ohne lokales Projekt verschwinden sogar vollständig im Transportkreislauf.

## Verbindliche Akzeptanzkriterien aus Schritt 5

1. **AK1:** Eine orchestriert gestartete Aufgabe verwendet bei konfiguriertem Projekt-Default diesen, auch wenn ein anderes Plugin global oder in der Fallback-Sortierung bevorzugt wäre; ein deaktiviertes Plugin wird in keinem orchestrierten Startpfad ausgewählt. `[lokal verifizierbar]`
2. **AK2:** Alle orchestrierten Startwerkzeuge (`start_issue_task`, `start_pull_request_task`, `start_security_issue_task`, `start_cli`) sowie Erststart und Neustart im vorhandenen Klon zeigen dasselbe aktivierungs- und projektbewusste Verhalten; ignorierte konfigurierte Zuordnungen werden nachvollziehbar benannt. `[lokal verifizierbar]`
3. **AK3:** Ohne ausführbares Plugin entsteht ein expliziter, von `ALREADY_ACTIVE` unterscheidbarer Plugin-Konfigurationsfehler — kein stiller Fallback. `[lokal verifizierbar]`
4. **AK4:** Kein Endlos-Loop mehr: Ein Ereignis ohne zuständiges Projekt wird nach einer definierten, endlichen Behandlung abgeschlossen — mit anwendersichtbarem Vermerk — statt unbegrenzt erneut geliefert und freigegeben zu werden. `[lokal verifizierbar]`
5. **AK5:** Ereignisse ohne passendes lokales Projekt bzw. mit gescheiterter Zuordnung (inkl. Mehrfachzuordnungs-Konflikt) sind für den Anwender nachvollziehbar sichtbar; die bestehende handlungsleitende Konfliktdiagnose bleibt erhalten (Regressionsschutz). `[lokal verifizierbar]`

## Verbindliche Rahmenbedingungen

- Der korrekte Resolver existiert bereits im klassischen Pfad; er wird wiederverwendet, nicht neu gebaut.
- Die fail-closed-Kette lautet: Aufgaben-Plugin → Projekt-Default → globaler Default → konfigurierte Standard-CLI. Jede Stufe gilt nur bei installiertem, ladbarem **und aktiviertem** Plugin. Keine anbieterbezogene Ersatzwahl im automatischen Pfad.
- Die Schalter- und Pausen-Semantik der Schritte 1–4, die Consumer-Trennung, das Zwei-Token-Modell und die Host-Kontinuität bleiben unverändert wirksam.
- Die Server-Work-Order-State-Machine aus Schritt 2 (`Pending`/`Running`/`Completed`/`Failed`, Retry bis `MaxAttempts = 8`) darf nicht semantisch verletzt werden.
- Anwender-Sichtbarkeit soll das Schritt-4-Muster (`SmartOrchestrationRuntimeStatus` und die Laufzeitdiagnose in den Einstellungen) wiederverwenden statt eine neue Benachrichtigungsinfrastruktur zu erfinden.
- Kein Push, kein Merge; neue persistierte Felder wären backup-relevant, neue Enum-Mitglieder EnumCoverageTests-relevant.

## Offene Produktentscheidungen

- **Ausprägung des endlichen NotApplicable-Endverhaltens:** clientseitiges endgültiges Beenden mit Begründung oder serverseitig begrenzte/ack-ed NotApplicable-Behandlung. Die Entscheidung muss mit der Schritt-1-Schalterbehandlung und der Server-State-Machine konsistent begründet oder — falls nicht eindeutig ableitbar — im Abschlussbericht mit konkreten Optionen eskaliert werden.
- Feinplatzierung der neuen Sichtbarkeit in den Einstellungen innerhalb des vorhandenen Laufzeitdiagnose-Bereichs (technisch klein; keine eigenständige neue UI-Fläche).
