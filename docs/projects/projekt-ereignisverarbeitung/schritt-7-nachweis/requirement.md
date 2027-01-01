# Übersetzte Anforderung — Schritt 7: Orchestrierer-Batching

Anforderungstyp: **Feature-Wunsch** (mit reproduzierendem Diagnose-Nachweis)
Quelle: `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Entwicklungsschritt 7 (verbindlich, AK1–AK3)
Erstellt: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-7-batching`

## Ausgangslage / Kernproblem

„Zusammengefasst gemeldet“ (FA-5) bedeutet in diesem Schritt ausschließlich **Orchestrierer-Batching**, keine Anwendersicht. Die technischen Batch-Bausteine existieren bereits:

- `ProjectOrchestrationEventStore.CreateDeliveryBatchAsync` bildet durable Batches in lokaler Sequenzreihenfolge mit den verbindlichen Grenzen höchstens 32 Ereignisse und 1 MiB summierter normalisierter Payloads.
- `OrchestrationPromptComposer.BuildBatchPrompt` erzeugt den gemeinsamen Batch-Prompt inklusive Boundary-/Injection-Schutz und der seit Schritt 6 verankerten Regelwerk-Platzierung vor den unvertrauenswürdigen Ereignisdaten.

Die Batchbildung ist jedoch **verfügbarkeits-, nicht zeitgetrieben**: Der minütliche smarte Pull verarbeitet Aufträge einzeln, ingestiert jedes Ereignis synchron durable und ruft danach sofort `ProjectOrchestrationSessionManager.NotifyEventIngestedAsync`. Dadurch kann die Zustellung des ersten Ereignisses bereits beginnen, während das zweite Ereignis desselben fachlichen Vorgangs erst noch ingestiert wird. Im Normalbetrieb entsteht so ein Batch der Größe 1, obwohl mehrere zusammengehörige Ereignisse wenige Momente später vorliegen.

## Akzeptanzkriterien (verbindlich)

- **AK1 — Diagnose reproduzierend belegt:** Ein automatisierter Test belegt, dass rein verfügbarkeitsgetriebene Batchbildung im Normalbetrieb zu Einzelzustellungen führt (Batch der Größe 1). Verifikation: lokal.
- **AK2 — gemeinsame Zustellung:** Treffen mehrere Ereignisse eines Projekts innerhalb kurzer Folge ein oder liegen bei Zustellbeginn bereits mehrere vor, erreichen sie den Orchestrierer in einem gemeinsamen Batch-Prompt. Verifikation: lokal.
- **AK3 — keine Regression:** Dedupe, Sequenztreue, Größenbegrenzung (32 Ereignisse/1 MiB) und Boundary-/Injection-Schutz bleiben nachweislich intakt. Ein etwaiges Sammelfenster ist kurz und begrenzt; einzelne Ereignisse werden nicht nennenswert verzögert und gehen nie verloren. Verifikation: lokal.

## Verbindliche Leitplanken

1. Das Sammelfenster ist eine produktive Design-Entscheidung. Der Wert muss konkret gewählt und begründet werden; er muss zum minütlichen Pull-Takt passen.
2. Benutzer-Zwischenprompts aus Schritt 1 haben Vorrang und dürfen durch das Sammelfenster nicht verzögert werden.
3. Die Turn-Überwachung/der Watchdog aus Schritt 4 darf ein wartendes Sammelfenster nicht als hängenden Turn oder hängende Session-Etablierung fehlinterpretieren.
4. Die Regelwerk-vor-Daten-Platzierung und Boundary-Verankerung aus Schritt 6 darf der Batch-Aufbau nicht verletzen.
5. Kein Merge und kein Push in diesem Lifecycle-Teilauftrag.

## Scope-Klärung

- **Verarbeitungseinheit:** Clientseitige Orchestrierung in `src/Softwareschmiede` — insbesondere Host-Zustelllogik und ihre unmittelbaren Tests. Keine Serveränderung.
- **Auslösende Ereignisse:** durable Aufnahme smarter SCM-Ereignisse und Benachrichtigung des Session-Managers; Wiederanstoß durch den pending-Rescan/Watchdog; Benutzer-Zwischenprompts als vorrangige Anwenderaktionen.
- **Erwartete Wirkung:** Ereignisse eines kurzen Sammelfensters werden erst nach Ablauf der festen, begrenzten Wartezeit gemeinsam als Batch zugestellt; bereits ältere vorgehaltene Arbeit wird nicht künstlich zusätzlich verzögert.
- **Umgang mit noch nicht vorhandenen Objekten:** Es werden keine neuen persistenten Entitäten/Felder benötigt. Der durable Ereignisspeicher bleibt führend; das Sammelfenster ist eine flüchtige Laufzeitentscheidung und erzeugt keinen eigenen Verlustpfad.

## Scope-Ausschlüsse

| Ausschluss | Begründung | Status |
|------------|-----------|--------|
| Keine Anwender-Benachrichtigung oder sichtbare Batching-UI | Der Projektplan grenzt Schritt 7 ausdrücklich auf Orchestrierer-Batching ein | bestätigt durch verbindliche Auftragsvorgabe 2026-12-22 |
| Keine Änderung des Pull-Takts und keine serverseitige Batching-API | Schritt 7 ist clientseitig und bewusst klein; der Server liefert bereits Arbeitsaufträge zuverlässig | bestätigt durch verbindliche Auftragsvorgabe 2026-12-22 |
| Keine Verhaltensänderung für Zwischenprompts außer dem Schutz ihrer bestehenden Priorität | Schritt 1 ist gemergt; Zwischenprompts sind ausdrückliche Anwenderaktionen und dürfen nicht in ein Ereignis-Sammelfenster fallen | bestätigt durch verbindliche Auftragsvorgabe 2026-12-22 |
| Keine UI-/FlaUI-E2E-Neuabnahme | Es entsteht kein neuer Benutzerfluss und keine Oberflächenänderung | bestätigt durch Scope der Anforderung 2026-12-22 |

## Offene Punkte

Keine. Der konkrete Sammelfenster-Wert wird als technisch-produktive Designfestlegung im Plan gewählt und begründet; die Auftragsvorgabe erlaubt diese Festlegung ausdrücklich, solange der Wert kurz, begrenzt und zum Minutentakt passend ist.
