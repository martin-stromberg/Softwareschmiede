# Usability-Review (Schritt 17)

Schritt 17 ist verifikationsdominant und hat absichtlich keine neue Bedienoberfläche geschaffen.
Die Review prüft daher die nachgewiesene Ist-Bedienung der orchestrierten Aufgabe anhand der
Abnahme-Screenshots (`acceptance/`).

## Sichtprüfung der Screenshots

| Screenshot | Befund |
|------------|--------|
| `schritt17-a-01-zentrale-liste.png` | Die orchestrierte Aufgabe „SCM Referenz 42" erscheint in der zentralen Seitenleistenliste „Aktive Aufgaben" mit denselben Status-/Aktions-Icons wie die klassische „SCM Aufgabe 6" — kein optischer Sonderstatus, keine Herkunfts-Sonderbehandlung. Modus-Umschalter (Datum/Repository/KI/Art) unverändert. |
| `schritt17-a-02-detail-aus-zentraler-liste.png` | Detailansicht nach Öffnen aus der zentralen Liste: vollständiges Standard-Ribbon (Zurück/Speichern/Löschen/Starten/Beenden/Pause, IDE/Issue/PR), Info-Panel mit Titel und Status „Started", Protokoll gefüllt. Identisch zur klassischen Aufgabenansicht. |
| `schritt17-a-03-projektliste.png` | Projektansicht: Orchestrierungs-Kachel mit Projektchat zeigt die Session- und Ereignis-Hinweise verständlich („Issue erstellt: Repository-Ereignis"). |
| `schritt17-a-05-projektliste-nach-dedupe.png` | Projektinterne Aufgabenliste: „SCM Referenz 42 / Started" als genau ein Eintrag an oberster Stelle zwischen klassischen Aufgaben („SCM Aufgabe 11–17 / New") — einheitliche Zeilenstruktur (Titel + Status), keine Duplikate, keine Technikliste. |
| `schritt17-b-01-orchestrierer-prompt-im-chat.png` | ACP-Aufgabenchat: Der orchestriererseitige Prompt `ORCH-ACP-PROMPT-*` erscheint als normale Benutzernachricht im Gesprächsstrom, gefolgt von Gedanke/Plan/Berechtigungshinweisen und Abschluss — dieselbe Darstellung wie bei manuell eingegebenen Prompts. Eingabefeld und „Senden"-Schaltfläche unten frei zugänglich. |
| `schritt17-b-02-permission-karte.png` | Berechtigungskarte im Aufgabenchat unverändert mit den üblichen Antwortschaltflächen. |
| `schritt17-b-03-manueller-prompt-abgeschlossen.png` | Orchestrierer-Prompt und manueller Prompt vollständig abgearbeitet im selben chronologischen Chat; keine Vermischung, keine versteckte Technikansicht. |

## Verständnis- und Bedienaspekte

1. **Sprecheranzeige orchestrierter Prompts**: Orchestrierer-`send_prompt`-Eingaben erscheinen als
   Benutzernachricht ohne Herkunftsmarkierung (Bestand L2). Das ist die bewusst einheitliche
   Semantik: Für die Aufgabe ist der Orchestrierer ein weiterer „Benutzer" derselben Session —
   die Nachweisführung in Schritt 17 bestätigt, dass daraus keine Bedienverwirrung entsteht, weil
   die Chatfolge (Prompt → Gedanke → Plan → Ergebnis) unverändert lesbar bleibt. Im Projektchat
   ist die Orchestrierungsherkunft dagegen sichtbar (Session-Hinweise), sodass der Zusammenhang
   für den Anwender herstellbar bleibt. Bewusst so belassen — kein Feinschliff.
2. **Auffindbarkeit in der Projektliste**: Bei aktiver Orchestrierung liegt die Aufgaben-Kachel
   unterhalb der (großen) Orchestrierungs-Kachel und erfordert Scrollen. Das gilt für alle
   Aufgaben gleichermaßen und ist keine orchestrierungsspezifische Benachteiligung; die zentrale
   Seitenleiste bietet zudem den scrollfreien Schnellzugriff. Kein Handlungsbedarf in diesem Schritt.
3. **Statusdarstellung**: „Started" bzw. die CLI-Statusleiste („Ausführung läuft", „Wartet auf
   Eingabe") entsprechen exakt der klassischen Aufgabe — keine inkonsistente Darstellung festgestellt.

## Ergebnis

Keine Usability-Mängel im Scope des Schritts; die zwei dokumentierten Beobachtungen sind bewusste,
begründete Ist-Zustände. Keine Korrekturen erforderlich.
