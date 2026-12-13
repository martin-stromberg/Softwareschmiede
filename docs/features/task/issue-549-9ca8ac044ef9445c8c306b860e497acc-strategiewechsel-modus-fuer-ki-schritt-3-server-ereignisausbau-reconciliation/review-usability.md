# Usability-Review — Schritt 3: Serverseitiger Ereignisausbau II

## Geprüfte Benutzerführung

Die einzige sichtbare Oberflächenänderung liegt in der serverseitigen HTML-Verwaltung der Relay-Tokens. Die Desktop-App-Oberfläche wurde nicht geändert.

## Positive Befunde

- Die Consumer-Art erscheint direkt im bestehenden Anlege-Formular als Auswahlfeld und nicht als technischer JSON-/Enum-Text für Endanwender. Die Ausprägungen tragen dieselben fachlichen Benennungen wie das Projekt: „Klassische Überwachung“ und „Smarte Orchestrierung“.
- Die Vorauswahl bleibt „Klassische Überwachung“. Dadurch verändert sich das bisherige Verhalten für Administratoren nicht und ein versehentlich smartes Token entsteht nicht implizit.
- Der Hinweistext unter dem Feld erklärt in einem Satz die sicherheitsrelevante Wirkung: Die Zuordnung ist serverseitig authoritative; smarte Tokens erhalten nur smarte Aufträge, klassische Tokens nur den klassischen Strom.
- Die Token-Liste enthält eine eigene Consumer-Spalte, sodass die serverseitige Zuordnung später nachvollziehbar bleibt und nicht nur beim Anlegen sichtbar ist.
- Bei einem Validierungsfehler bleiben das bereits eingegebene Label und die gewählte Consumer-Art im Formular erhalten. Gerade die Consumer-Art wäre sonst bei einer Korrektur leicht unbeabsichtigt auf klassisch zurückgesetzt worden; dieser im Review erkannte Punkt wurde vor Abschluss behoben und ist im HTTP-Flow-Test belegt.
- Unbekannte Consumer-Werte werden als Fehler im vorhandenen Fehlerbereich der Seite dargestellt; der Klartext eines Tokens wird weiterhin nur einmalig nach erfolgreichem Anlegen gezeigt.

## Sichtprüfung des Abnahme-Screenshots

Die produktiv gerenderte Seite wurde über `AdminPagesComposer.RenderTokenList` als vollständiges HTML-Dokument erzeugt und mit Microsoft Edge headless als Screenshot aufgenommen:

- `artifacts/status-server-token-ui/token-page.png`

Die Sichtprüfung des finalen Screenshots zeigt:

- die neue Consumer-Spalte mit lesbaren Ausprägungen in beiden Token-Zeilen,
- das Auswahlfeld „Consumer-Art“ im Anlege-Formular mit klassischer Vorauswahl,
- den erklärenden Hinweistext vollständig im sichtbaren Bereich,
- keine Überlagerung, keinen Layoutbruch und keine technische Rohbezeichnung `SmartOrchestration` in der Benutzerführung.

Der Renderer und der Screenshot liegen unter `artifacts/status-server-token-ui/`; dieser Pfad ist wie die bisherigen E2E-Nachweise git-ignoriert und dient nur der lokalen Abnahme.

## Einschränkungen / bewusste Vereinfachung

- Das Auswahlfeld erklärt nicht die spätere Moduswechsel-Sequenz im Detail. Das ist in der Token-Verwaltung nicht erforderlich; die technische Semantik steht in API- und Architekturdokumentation.
- Die Seite bietet keine nachträgliche Änderung der Consumer-Art eines bestehenden Tokens. Das ist sicherheitsfachlich gewünscht: Die Zuordnung bleibt stabil und nachvollziehbar; eine andere Art wird durch ein neues Token und anschließenden Widerruf des alten Tokens erreicht.
- Es wurde kein Dropdown-geöffneter Zustand automatisiert fotografiert. Die beiden Optionen sind durch Composer-Tests abgedeckt; der sichtbare geschlossene Zustand und die Listenwirkung wurden manuell gesichtet.

## Ergebnis

Bestanden. Die kleine Admin-UI-Erweiterung ist verständlich, kompatibel mit dem bisherigen klassischen Standard und macht die serverseitig authoritative Consumer-Zuordnung sichtbar, ohne technische Vertragsdetails falsch als frei wählbare Clienteigenschaft erscheinen zu lassen.
