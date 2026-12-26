# Usability-Review

Status: Keine Blocking-Befunde

Hinweis: Sichtprüfung durch den ausführenden Agenten — dokumentierte Abweichung, weil in dieser Umgebung kein frischer Subagenten-Startmechanismus verfügbar ist.

## Geprüfte reale Bilder

Grundlage sind die finalen FlaUI-Nachweise aus der realen Orchestrierungsabnahme, die im Feature-Verzeichnis unter `acceptance/` abgelegt sind. Insbesondere wurden selbst geöffnet und geprüft:

1. `acceptance/orch-07a-audit-dialog.png` — geöffneter ungefilterter modaler Audit-Dialog mit Projektbezug, Liste, Aktualisieren und Schließen,
2. `acceptance/orch-07b-audit-dialog-filter.png` — derselbe Dialog mit wirksamem Filter `absender` und sichtbarer Absenderprüfungs-Ablehnung,
3. `acceptance/orch-08-smart-toggle-disabled.png` — Projektansicht mit Audit-Schaltfläche im Ribbon und ohne permanente Audit-Liste bzw. ohne toten Inline-Abschnitt.

Zusätzlich wurden die übrigen acht Ablauf-Screenshots der selben finalen Abnahme (`orch-01` bis `orch-06`) auf Vollständigkeit und erkennbare Bedienzustände gesichtet.

## Bewertung

- Der Dialog ist eindeutig als **Audit-Einsicht** erkennbar und nennt unmittelbar darunter den Projektbezug. Dadurch ist auch bei mehreren Projekten nachvollziehbar, welchen Datenbestand die Lesefläche anzeigt.
- Titelleiste, Überschrift, Filterhinweis, Aktualisieren- und Schließen-Schaltfläche folgen den vorhandenen dunklen Stitch-Oberflächenfarben. Es entsteht keine zweite, abweichende Dialoggestaltung.
- Das Filterfeld liegt direkt unter seinem verständlichen Hinweis. Der Hinweis erklärt ausdrücklich, dass keine separate Anwenden-Schaltfläche erforderlich ist; die reale Abnahme bestätigt die Filterwirkung während der Eingabe.
- Die gefilterte Absenderprüfungs-Ablehnung zeigt Zeit, übersetzten Werkzeugnamen, farblich hervorgehobenes Ergebnis, Fehlercode, Repository und technische Kennungen in einer ruhigen Hierarchie. Es gibt kein horizontales Abschneiden; die Repositoryzeile und technische Detailzeile bleiben lesbar.
- Der große leere Listenbereich ist bei einem einzelnen Treffer dominant, aber fachlich sinnvoll: Der Dialog ist auf typischerweise mehrere Auditzeilen ausgelegt und lässt sich vergrößern. Das Listenende folgt weiterhin dem bisherigen Endfolge-Scrollverhalten.
- Die Schließen-Schaltfläche sitzt erwartungskonform rechts unten; zusätzlich steht die normale Fenster-Schließen-Schaltfläche zur Verfügung. Die Abnahme schließt den Dialog real und setzt danach die bisherige Projektbedienung fort.
- In der Projektansicht bleibt der Orchestrierungsbereich nach Schalter, Status, Plugin-Diagnose und Projektchat verständlich. Es ist kein leerer Auditrest, keine abgeschnittene Karte und kein toter Filter sichtbar.
- Die neue Audit-Schaltfläche ist im Ribbon sichtbar und erreichbar. Wie bereits bei den benachbarten Ribbon-Schaltflächen können längere deutsche Beschriftungen zweizeilig umbrechen; die Bedeutung bleibt eindeutig und die Bedienbarkeit ist durch die reale Klickabnahme nachgewiesen.

## Lokalisierung und Textqualität

- Alle neuen sichtbaren Texte der Aufruf-/Dialogfläche kommen aus `UiStrings.resx` beziehungsweise `UiStrings.en.resx`: Ribbon-Text, Projektbezug, leerer Zustand, Ladezustand, Ladefehler und Schließen. Der Dialogtitel nutzt den bereits vorhandenen Schlüssel `Orch_AuditTitle` weiter.
- Der bestehende Untertitel der Orchestrierungs-Kachel nennt das Audit nicht mehr als permanenten Bestandteil. Damit stimmt der verbleibende statische Text mit der neuen Bedienlogik überein.
- Technische Schlüssel werden nicht als unübersetzte Bedienbegriffe eingeführt; die sichtbaren Werkzeug- und Ergebnisnamen verwenden weiterhin das bestehende übersetzte Anzeigemapping.

## Nicht als Befund gewertete Grenze

Die automatischen Permission-Entscheidungen unbeaufsichtigter Sessions sind weiterhin kuratierte Ereignisse des Projektchats beziehungsweise der Transkriptquelle, nicht Zeilen des unveränderten Audit-Datenbestands. Da der Auftrag Datenerfassung und Audit-Datenquelle ausdrücklich unverändert verlangt, wird daraus keine neue gemischte Präsentation erfunden. Diese fachliche Trennung ist im Plan-Check und Abschlussbericht transparent benannt.

Befunde: keine offenen.
