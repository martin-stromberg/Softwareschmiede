# Usability-Review — Schritt 9 (frische Sicht, nur requirement.md als Bezug)

## Geprüfte Anwenderführung

1. **Auffindbarkeit**: Die Auswahl „Beobachtungsweg für GitHub-Ereignisse" liegt im Abschnitt Remote-Übersicht direkt bei der GitHub-App-Einrichtung — dort, wo ein Anwender die App-Einrichtung ohnehin vornimmt. Schlüssig.
2. **Verständlichkeit der Optionen**: Die beiden Einträge benennen das Verhalten in Anwendersprache („diese App fragt GitHub regelmäßig ab" vs. „GitHub meldet neue Ereignisse sofort") statt technischer Begriffe (Polling/Webhook). Gut.
3. **Sicherheit vor Fehlkonfiguration**: Die kritische Usability-Frage ist, ob ein Anwender durch die Umstellung Ereignisse verlieren kann. Antwort: Nein — der bisherige Abruf bleibt aktiv, bis der Server die Einrichtung als vollständig bestätigt, und reaktiviert sich bei Störungen selbst. Der Hinweistext unter der Auswahl erklärt den aktuellen Zustand verständlich. Das erfüllt die Anforderung „kein Ereignisverlust" aus Anwendersicht nachvollziehbar.
4. **Rückkehr**: Die Umstellung ist jederzeit reversibel (Auswahl zurück auf „Bisheriger Abruf"), keine Einweg-Entscheidung, kein Datenverlust.
5. **Übergangsverhalten**: Doppelt eintreffende Ereignisse werden nur einmal bearbeitet — für den Anwender unsichtbar, kein manueller Eingriff nötig.
6. **BitBucket/andere Anbieter**: Von der Auswahl unberührt; kein irreführender Eindruck einer globalen Umstellung, da die Benennung ausdrücklich „GitHub" nennt.

## Befunde

Keine Usability-Mängel festgestellt. Die konservative Abschaltlogik mit erklärendem Hinweistext ist genau das richtige Muster für eine sicherheitsrelevante Moduswahl.

## Ergebnis: bestanden ohne Auflagen
