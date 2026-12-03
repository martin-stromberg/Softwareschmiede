← [Zurück zur Übersicht](index.md)

# Terminal-Integration — Fehlerbehebung für Anwender

## „Devin konnte im ACP-Modus nicht gestartet werden"

**Symptom:** Beim Start einer Aufgabe erscheint die Meldung „Devin konnte im ACP-Modus nicht gestartet werden. Prüfen Sie, ob Devin installiert und aktuell ist, oder stellen Sie den Session-Modus … auf „Konsole" …". Die Aufgabe startet nicht.

**Ursache:** Die Devin CLI konnte im ACP-Modus nicht gestartet werden — typischerweise ist Devin nicht installiert, nicht auffindbar oder es ist eine veraltete Version installiert, die den ACP-Modus noch nicht beherrscht.

**Lösung:**
1. Prüfen Sie in PowerShell, ob `devin --version` eine aktuelle Version anzeigt; installieren oder aktualisieren Sie Devin bei Bedarf (siehe [Devin-Plugin — Installation](../plugins/devin-plugin/installation.md)).
2. Starten Sie die Aufgabe anschließend erneut.
3. Alternativ: Stellen Sie unter **Einstellungen → Plugins → Devin CLI** den **Session-Modus** auf **Konsole** und starten Sie die Aufgabe erneut — die bewährte Konsolen-Ansicht funktioniert auch mit älteren Devin-Versionen.

> **Hinweis:** Durch den fehlgeschlagenen Start geht nichts verloren — die Aufgabe wurde nicht als laufend markiert und kann jederzeit neu gestartet werden.

## Die Berechtigungsanfrage verschwindet nicht / die KI wartet

**Symptom:** Die Karte „Berechtigungsanfrage" bleibt sichtbar, und die KI arbeitet nicht weiter.

**Ursache:** Die KI wartet auf Ihre Antwort — sie arbeitet erst weiter, wenn Sie eine der angebotenen Möglichkeiten gewählt haben.

**Lösung:**
1. Klicken Sie eine der Schaltflächen auf der Karte.
2. Erscheint danach eine Fehlermeldung, klicken Sie erneut — die Karte bleibt absichtlich offen, bis die Antwort erfolgreich zugestellt wurde.

## Eigene Nachricht lässt sich nicht senden

**Symptom:** Die Schaltfläche **Senden** ist ausgegraut oder es erscheint „Der Prompt konnte nicht gesendet werden: …".

**Ursache:** Entweder ist das Eingabefeld leer, die Sitzung bereits beendet — dann zeigt ein Hinweisband den Endzustand an — oder die Zustellung an die laufende KI ist vorübergehend fehlgeschlagen.

**Lösung:**
1. Bei beendeter Sitzung ist keine weitere Eingabe möglich — starten Sie die KI bei Bedarf neu. Der bisherige Verlauf bleibt lesbar.
2. Bei einer fehlgeschlagenen Zustellung bleibt Ihr Text im Eingabefeld erhalten — versuchen Sie das Senden erneut.

## „ACP-Transkript" ist nicht verfügbar / „kein ACP-Mitschnitt vorhanden"

**Symptom:** Die Schaltfläche **ACP-Transkript** ist deaktiviert, oder der Export meldet, dass kein Transkript vorliegt.

**Ursache:** Der Mitschnitt entsteht nur während einer ACP-Ausführung und liegt ausschließlich im Arbeitsspeicher. Nach einem Neustart der Anwendung oder wenn die Aufgabe im Konsolen-Modus lief, ist kein Mitschnitt mehr vorhanden.

**Lösung:**
1. Exportieren Sie das Transkript während derselben Anwendungslaufzeit, in der die ACP-Sitzung lief bzw. läuft.
2. Für Konsolen-Sitzungen stehen stattdessen die Exporte **Aufzeichnung exportieren** und **Rohausgabe exportieren** zur Verfügung.

## Wann Hilfe nötig ist

Wenden Sie sich an Ihren Administrator oder Betreiber, wenn die Devin-Installation aktuell ist und der ACP-Start dennoch wiederholt fehlschlägt, oder wenn Berechtigungsanfragen trotz erfolgreicher Bestätigung nicht weiterlaufen — das deutet auf ein Problem der CLI-Installation oder der Netzwerk-/Anmeldesituation hin, das außerhalb der Softwareschmiede liegt.
