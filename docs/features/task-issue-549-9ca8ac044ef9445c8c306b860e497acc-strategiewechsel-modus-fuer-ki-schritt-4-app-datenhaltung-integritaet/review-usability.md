# Usability-Review – Schritt 4 (App-Datenhaltung/Integrität)

Durchgeführt im selben Agentenkontext (dokumentierte Abweichung, siehe code-review.md). Grundlage: konsolidierter FlaUI-E2E-Lauf mit Screenshots unter `evidence/` und manuelle Sichtprüfung der Aufnahmen.

## Sichtprüfung der Evidence

| Screenshot | Befund |
|---|---|
| `01-doppelzuordnung-abgelehnt.png` | Fehlerbanner am unteren Rand der Projektdetailansicht, vollständig lesbar; die Meldung nennt Repository- und Projektnamen sowie den Auflösungsweg („Entfernen Sie die bestehende Zuordnung…") — verständlich ohne Fachjargon der Implementierung. |
| `02-konflikt-sichtbar.png` | Konflikt-Kachel mit rotem Rahmen und ⚠-Symbol prominent oberhalb der Projektinhalte; erklärt Mehrfachzuordnung, Konsequenz („nimmt nicht an der Ereignisverarbeitung teil") und Auflösungsweg; der Ribbon-Button „Zuordnung entfernen" ist im selben Blick sichtbar. |
| `03-konflikt-aufgeloest.png` | Nach dem Entfernen ist die Konflikt-Kachel verschwunden; die Rückbestätigung benennt ausdrücklich, dass das Repository selbst bestehen bleibt (keine Datenverlust-Angst). |
| `04-eindeutigkeit-nach-aufloesung.png` | Erneute Doppelzuordnung wird nach der Auflösung weiterhin verständlich abgelehnt — diesmal mit dem anderen Projektnamen; die Eindeutigkeit bleibt bestehen. |

## Bewertung

- **Verständlichkeit:** Alle Meldungen nennen die beteiligten Projekte/Repositories beim Namen und beschreiben den nächsten Schritt; keine technischen Schlüssel oder Exceptions für den Benutzer.
- **Auffindbarkeit:** Der Konflikt ist ohne Benutzeraktion in der Projektdetailansicht sichtbar (nicht hinter Menüs versteckt); die Auflösung ist ein einziger Ribbon-Klick mit Rückbestätigung.
- **Konsistenz:** Fehlerbanner folgt dem bestehenden Banner-Muster der Projektliste/Aufgabendetailansicht (ErrorBrush, zentriert unten).
- **Ehrlichkeit:** Es wird nichts stillschweigend korrigiert oder verworfen — weder Zuordnungen noch Prompts noch Payloads; Trunkierung ist stets markiert und hasht-belegt.

## Kleinere Beobachtungen (nicht blockierend)

- Aufnahme 03 zeigt noch den schließenden nativen Bestätigungsdialog im Vordergrund — die Konflikt-frei-Ansicht dahinter ist dennoch erkennbar; als Evidenz ausreichend.
- Das Fehlerbanner blendet sich erst bei der nächsten ViewModel-Aktion wieder aus (bestehendes Verhalten der anderen Ansichten, hier bewusst konsistent übernommen).
