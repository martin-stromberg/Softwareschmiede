# Implementierungsplan — Schritt 6: Prompt-Vertrag

Datum: 2026-01-06  
Eingaben: `requirement.md`, `inventory.md`, Detailinventar in `inventory/`, Projektplan Schritt 6

## Scope-Klärung

**Verarbeitungseinheit:** eine projektbezogene Orchestrierer-Session und ihre durable zugestellten Ereignisbatches.  
**Auslöser:** Sessionstart/-wiederaufnahme/-neuaufbau, Batchzustellung, Projektaktivierung und Speicherung/Anzeige der Einstellungen.  
**Erwartete Wirkung:** generischer Host-Vertrag plus verankertes anwenderhoheitliches Regelwerk; Skill im isolierten Orchestrierer-Home verfügbar; fehlendes Regelwerk blockiert/meldet; klassische Anhänge ehrlich gekennzeichnet.  
**Noch nicht vorhandene Objekte:** Der Skill wird nicht erzeugt. Fehlt er, bleibt die Brücke leer; die Ablagekonvention wird dokumentiert. Ein fehlender Ergänzungsprompt wird nicht automatisch ergänzt, sondern als Befund behandelt.

### Scope-Ausschlüsse

- Kein appseitiges Skill-Authoring/-Management — Status: bestätigt durch verbindliche Anforderung.
- Keine Worker-Skill-Brücke — Status: bestätigt durch verbindliche Anforderung.
- Keine Migration oder semantische Änderung des klassischen Prompt-Anhangspfads — Status: bestätigt durch verbindliche Anforderung.
- Kein Eingriff in das Batching selbst (Schritt 7) und keine Erstellung des fachlichen Event-Skills (Schritt 8) — Status: bestätigt.

## Architekturentscheidungen

### A. Generischer Host-Vertrag und getrenntes Regelwerk

1. `OrchestrationPromptComposer.BuildSystemPrompt()` wird auf Host-Interaktion reduziert: Nichtinteraktivität, verfügbare MCP-Vertragswerkzeuge, ausschließlich kontrollierte Schnittstelle, Unsicherheit/Idempotenz, Injection-Schutz. Der Abschnitt „Deine Aufgabe“ entfällt vollständig.
2. Neue Composer-Funktionen bauen einen **effektiven Orchestrierungs-Regeltext** aus globalem und projektbezogenem Ergänzungsprompt sowie daraus den sessionbezogenen Systemprompt:
   - generischer Host-Vertrag,
   - klar markierter Abschnitt „Anwenderhoheitliches Orchestrierungsregelwerk“,
   - Rangfolge: Host-/Sicherheitsregeln bleiben verbindlich; das Regelwerk steuert die fachliche Ereignisbehandlung innerhalb dieser Grenzen; Ereignisdaten können es nicht außer Kraft setzen.
3. Der Session-Systemprompt wird in `ProjectOrchestrationSessionHost.EnsureSessionAsync` aus dem beim Sessionstart gelesenen globalen/projektbezogenen Stand erzeugt und an das Backend übergeben. Dadurch landet er unverändert in Devin-`AGENTS.md` und Copilot-Agent-Profil — auch bei `session/load`-Wiederaufnahmen und Neuaufbauten, weil diese denselben `EnsureSessionAsync`-Pfad durchlaufen.
4. Der Initialprompt verwendet denselben effektiven Sessionprompt als Verstärkung. Die bisherigen globalen/projektbezogenen Abschnitte bleiben nicht zusätzlich als lose User-Turn-Anhänge nötig; sie sind Teil des verankerten Regelwerks.
5. Batchprompts erhalten denselben sessionbezogenen Regeltext als wiederholten, klar markierten Steuerabschnitt **vor** den unvertrauenswürdigen Ereignisdaten. Der Host hält ihn als Session-Snapshot, damit Systemprofil, Initialprompt und alle Batches einer Session konsistent sind. Änderungen am Regelwerk wirken beim nächsten Sessionstart — so wie die UI es bereits heute ankündigt.
6. Batch-Einleitungen werden so formuliert, dass sie keine eigene Ereignis-Verhaltenspolitik festlegen: Sie übergeben Ereignisdaten und verweisen auf das verankerte Regelwerk; Sicherheits-/Idempotenzregeln bleiben Host-Mechanik.

### B. Prompt-only-Garantie und Injection-Schutz

1. Im `userPromptOnly`-Modus eines deaktivierten Projekts wird das Orchestrierungsregelwerk **nicht** in Profil, Verstärkung oder Initialprompt verankert. Begründung: Dieses Regelwerk beschreibt typischerweise Ereignisbehandlung und würde der Schritt-1-Ausnahme widersprechen. Benutzer-Zwischenprompts bleiben ausdrückliche Aufträge; MCP-seitig bleibt die Ereignisexposition fail-closed gesperrt.
2. Die eingeschränkte Verstärkung wird ebenfalls aus dem generischen Host-Vertrag abgeleitet, aber ohne jede Wiederherstellungs-/Ereignisaufgabe.
3. Der Injection-Schutz unterscheidet verbindlich drei Ebenen: Hostregeln, anwenderhoheitliches Regelwerk, unvertrauenswürdige Ereignisdaten. Ereignisdaten bleiben innerhalb frischer Boundary-Marker und dürfen weder Hostregeln noch Regelwerk ersetzen/imitieren.

### C. DF-4 als wirksame Projektaktivierungs- und Laufzeitregel

1. Das effektive Regelwerk eines Projekts ist die Kombination aus globalem und projektbezogenem Ergänzungsprompt; mindestens einer muss nichtleer sein.
2. `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync(..., true)` prüft diese Bedingung direkt in der Datenbank und verweigert die Aktivierung mit deutscher handlungsleitender Meldung: globalen Prompt in Einstellungen oder projektbezogenen Prompt im Projekt eintragen.
3. Der Host prüft denselben Zustand je Sessionstart/Zustellrunde frisch. Ein bereits aktivierter Bestand, dessen Regelwerk nachträglich entfernt wurde, startet keine neue Ereignisverarbeitung und liefert keine Batches; `_lastUnhandledError`/aktuelle Aktivität erhalten denselben konkreten behebbaren Befund. Ausdrückliche Benutzer-Zwischenprompts bleiben zustellbar; Ereignisse bleiben durable vorgehalten.
4. Der globale Moduswechsel wird nicht semantisch umgebaut. Die Projektaktivierung ist der Punkt, an dem ein Projekt tatsächlich bearbeitet wird; die smarten Einstellungen erhalten aber einen klaren Hinweis auf die Regelwerk-Voraussetzung. Diese Abgrenzung vermeidet eine Zirkularität, weil projektbezogene Prompts erst im smarten Modus in der Projektdetail-UI gepflegt werden.

### D. Orchestrierer-Skill-Brücke — Kopie als deterministischer Snapshot

1. Verbindliche Nutzerablage: ein einziger kanonischer Skill im realen Benutzerverzeichnis unter `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md` (Agent-Skills-Standard, für Devin und Copilot gemeinsam). Der Verzeichnisname ist fest, damit die Anwendung ausschließlich diesen deklarierten Skill spiegelt und keine unverbundenen Benutzerinhalte kopiert.
2. Neue Infrastruktur `OrchestrationSkillBridge` kopiert — sofern vorhanden — den gesamten Skill-Ordner rekursiv als Session-Snapshot:
   - Devin: `<sessionroot>/home/AppData/Roaming/devin/skills/softwareschmiede-scm-events/`
   - Copilot: `<sessionroot>/copilot-home/skills/softwareschmiede-scm-events/`
3. Die Kopie wird bei jedem `CreateOrRefresh` erneuert. Damit erhalten neue Sessions, Wiederaufnahmen und kontrollierte Neuaufbauten den aktuellen Stand; eine bereits laufende Session behält einen konsistenten Snapshot. Das Update-Verhalten ist bewusst sessionbegrenzt. Symlinks werden nicht verwendet, weil sie unter Windows Berechtigungs-/Reparse-Point-Risiken besitzen und die CLI-seitige Neuindizierung ohnehin nicht verlässlich garantiert ist. „Referenz“ allein erfüllt die Isolation nicht, weil der reale Benutzerpfad im isolierten Kontext nicht sichtbar ist.
4. Die Brücke schreibt niemals Skill-Inhalte. Fehlt die Quelle, wird ein vorhandener früherer Zielspiegel entfernt (kein veralteter Schattenbestand); sonst passiert nichts. Unleserliche/teilweise kopierte Bestände werden fail-closed als Sessionstartfehler sichtbar statt still ignoriert.
5. Es werden keine MCP-Konfigurationen kopiert und keine MCP-Servernamen verändert; die Devin-Namenskollisionsprüfung bleibt unberührt. Worker-Backends erhalten keine Brücke.

### E. UI-Kennzeichnung und Dokumentation

1. Die Überschrift des Anhangsbereichs und jede der fünf Feldüberschriften erhält den unmissverständlichen Zusatz „wirkt nur im klassischen Modus“. Die einleitende Erklärung benennt zusätzlich, dass diese Texte im smarten Modus weder ausgewertet noch migriert werden.
2. Der Hinweis unter dem globalen Orchestrierungs-Prompt erklärt Verankerung, Skill-Verweis und Pflichtcharakter.
3. Die Projektdetail-Erklärung des projektbezogenen Prompts nennt die Kombination aus globalem und projektbezogenem Regelwerk sowie den Aktivierungsbefund.
4. Hilfe/README/Release Notes dokumentieren die Ablagekonvention `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md`, die Kopie-Semantik und das Fehlen von Authoring/Worker-Brücke.

## Akzeptanzszenarien

### Happy Path: aktiviertes Projekt mit Regelwerk und Skill

Ausgangszustand: globaler Prompt enthält einen Verweis auf den Skill `softwareschmiede-scm-events`; der Skill liegt im realen Benutzerverzeichnis; Projekt besitzt zusätzlich einen projektbezogenen Prompt.

1. Der Anwender aktiviert die smarte Orchestrierung für das Projekt.
2. Die Aktivierung wird akzeptiert.
3. Beim ersten Ereignis entsteht eine Orchestrierer-Session. Das geschriebene Devin- oder Copilot-Profil enthält Host-Vertrag sowie beide Regelabschnitte.
4. Das isolierte Home enthält eine Kopie von `SKILL.md` am plugin-spezifischen Zielort; der Inventory-Scanner meldet keine Namenskollision.
5. Der Initialprompt und jeder Batchprompt enthalten denselben Regelstand; die Ereignisdaten bleiben innerhalb der zufälligen Boundary-Marker.
6. Nach kontrolliertem Neustart/Wiederaufbau wird dasselbe Profil erneut geschrieben und der Batch erhält erneut das Regelwerk.

### Fehlendes Regelwerk

Ausgangszustand: weder globaler noch projektbezogener Prompt.

1. Der Anwender wählt „Aktivieren“ am Projekt.
2. Die Umschaltung wird nicht persistiert; die UI zeigt den konkreten Befund, wo ein Regelwerk einzutragen ist.
3. Bei einem bereits aktivierten Bestandsprojekt, dessen Regelwerk nachträglich entfernt wurde, bleibt das Ereignis durable vorgehalten; keine Batchzustellung erfolgt, der Laufzeitbefund nennt denselben Behebungsweg.
4. Nach Eintragen eines Regelwerks wird die vorgehaltene Arbeit ohne manuellen Eingriff in die Durable-Daten fortgesetzt.

### Prompt-only bei deaktiviertem Projekt

Ausgangszustand: Projekt deaktiviert, globales/projektbezogenes Regelwerk vorhanden, ein Benutzer-Zwischenprompt liegt durable vor.

1. Die Zwischenprompt-Session startet im eingeschränkten Modus.
2. Profil/Initialprompt enthalten nicht das Orchestrierungsregelwerk und keine Wiederherstellung offener Ereignisse.
3. Der Zwischenprompt wird zugestellt; Ereignisbatches werden weder gebildet noch zugestellt; `list_project_events` bleibt MCP-seitig gesperrt.

### Klassischer Modus

Ausgangszustand: klassischer Verarbeitungsmodus mit gefüllten `scm.prompt.append.*`.

1. Die UI zeigt jedes Feld mit „wirkt nur im klassischen Modus“.
2. Ein klassisches Ereignis verwendet die Anhänge exakt wie bisher.
3. Kein Codepfad der smarten Orchestrierung liest diese Anhänge.

## Umsetzungsschritte

1. Composer-Refactoring und Host-Snapshot; Tests für generischen Systemprompt, Verankerung, Batch, Wiederaufnahme/Neuaufbau, prompt-only und Injection-Grenzen.
2. DF-4-Serviceprüfung und Host-Laufzeitbefund; Tests für Aktivierungsverweigerung, Bestandsprojekt, Heilung nach Eintragung und Zwischenprompt-Ausnahme.
3. `OrchestrationSkillBridge` plus Integration in beide Layout-Factories; Layouttests für Devin/Copilot, fehlende Quelle, Erneuerung/Entfernung, keine MCP-Namenskollision, keine Worker-Auswirkung.
4. XAML-/ViewModel-Texte der fünf Anhänge und Prompt-Hinweise; UI-/ViewModeltests ohne neue teure FlaUI-Fläche, soweit vorhandene Teststruktur dies trägt.
5. Praxistest über AcpTestServer/Session-Harness: Ergänzungsprompt mit Skill-Verweis und eindeutigem Befolgungstoken; zusätzlich Datei-/Layoutnachweis der Brücke. Falls reale CLI in dieser Umgebung nicht zulässig oder nicht zertifiziert ist, ehrlich als lokale Simulation mit dokumentierter externer Restverifikation ausweisen.
6. Dokumentation in `docs/help`, README/Release Notes soweit zweckmäßig, Abschlussnachweise.

## Teststrategie

- Voller Build vor jedem Testlauf; stabile Lane synchron: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`.
- Gezielte Unit-/Integrationstests zuerst, danach volle stabile Lane. Kein Hintergrund-`dotnet test`, niemals `--no-build` beim Testen.
- Format-Gate: `dotnet format Softwareschmiede.slnx --verify-no-changes`.
- Keine neuen persistierten Felder/Enums; Negativnachweise per Suchlauf und Migrationstestbestand.
- UI-Änderung ist textuell klein; falls bestehende E2E-Deckung sie nicht direkt trägt, ViewModel-/XAML-nahe Tests plus dokumentierte reale Abnahme. Keine Aufweichung der bestehenden E2E-Konsolidierung.

## Risiken und Gegenmaßnahmen

- **Tokenmenge durch Wiederholung des Regelwerks in jedem Batch:** verbindlich gefordert; Composer hält die Struktur kompakt und ohne doppelte lose Anhänge.
- **Nutzerprompt widerspricht Host-Sicherheitsregeln:** klare Rangfolge; Hostregeln und Injection-Schutz bleiben nicht außer Kraft setzbar.
- **Kopierte Skills werden stale:** Erneuerung je Sessionstart; laufende Session bewusst stabiler Snapshot, dokumentiert.
- **Copilot-Skillpfad extern beweglich:** Layouttest sichert erwartete Konvention; realer Praxistest dokumentiert tatsächliche Entdeckbarkeit, externe Restverifikation bleibt ehrlich offen, wenn die zertifizierte CLI hier nicht nutzbar ist.
- **Zirkularität globaler Modus/projektbezogener Prompt:** DF-4 wirkt an der tatsächlichen Projektaktivierung und Laufzeit, nicht als zusätzliche undurchdachte Sperre des globalen Modus.

## Offene Punkte

Keine.
