← [Zurück zur Übersicht](index.md)

# Projekte — Fehlerbehebung für Anwender

## Neue Ereignisse eines Projekts werden nicht orchestriert

**Symptom:** Der globale smarte Orchestrierungsmodus ist aktiv, aber für ein bestimmtes Projekt startet keine Orchestrierung und es wird keine Aufgabe aus neuen Ereignissen erzeugt. In der Audit-Einsicht erscheint „Ereignis bei deaktivierter Projekt-Orchestrierung" mit dem Ergebnis „abgelehnt".

**Ursache:** Der projektbezogene Schalter **„Smarte Orchestrierung für dieses Projekt"** ist deaktiviert. Das ist bei bestehenden und neu angelegten Projekten zunächst der sichere Ausgangszustand.

**Lösung:**

1. Öffnen Sie das betroffene Projekt.
2. Prüfen Sie in der Orchestrierungs-Kachel den obersten Block **„Smarte Orchestrierung für dieses Projekt"**.
3. Wählen Sie **„Aktivieren"**.
4. Prüfen Sie, dass der Statustext zu **„Aktiviert — neue Ereignisse dieses Projekts werden orchestriert."** wechselt und die Erfolgsmeldung angezeigt wird.

Die Aktivierung wirkt ohne Neustart. Bereits abgelehnte Ereignisse werden dadurch nicht nachträglich verarbeitet; erst neue eingehende Ereignisse werden orchestriert.

## Bereits vorgehaltene Ereignisse werden nicht zugestellt

**Symptom:** Die Session ist vorhanden, aber vorgehaltene Ereignisse oder Zwischenprompts werden nicht verarbeitet.

**Ursache:** Möglicherweise ist zusätzlich die projektbezogene Pause aktiv. Die Pause und der Schalter „Smarte Orchestrierung für dieses Projekt" haben unterschiedliche Wirkungen: Die Pause hält bereits aufgenommene Arbeit vorübergehend zurück; der Schalter entscheidet, ob neue Ereignisse überhaupt aufgenommen werden.

**Lösung:**

1. Prüfen Sie den Pause-Block in der Orchestrierungs-Kachel.
2. Wählen Sie **„Pause beenden"**, falls die Verarbeitung fortgesetzt werden soll.
3. Prüfen Sie anschließend den Schalter **„Smarte Orchestrierung für dieses Projekt"**, damit auch künftige neue Ereignisse aufgenommen werden.

## Der Orchestrierungsbereich fehlt vollständig

**Symptom:** In der Projektdetailansicht ist keine Orchestrierungs-Kachel und daher auch kein Schalter sichtbar.

**Ursache:** Der globale Verarbeitungsmodus ist nicht auf smarte Orchestrierung gestellt. Im klassischen Modus wird der Bereich nicht angezeigt.

**Lösung:** Prüfen Sie den globalen Verarbeitungsmodus in den Einstellungen. Erst wenn die smarte Orchestrierung global aktiv ist, erscheint die projektbezogene Steuerung in der Projektdetailansicht.

## Wann Hilfe nötig ist

Wenden Sie sich an den Administrator oder Betreiber, wenn der Schalter aktiviert ist, keine Pause besteht und neue Ereignisse trotzdem nicht verarbeitet werden oder die Audit-Einsicht andere fehlgeschlagene Einträge zeigt.
