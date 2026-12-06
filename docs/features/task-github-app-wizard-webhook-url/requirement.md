# Übersetzte Anforderung

## Ziel
Nach erfolgreichem GitHub-App-Setup-Wizard soll die vollständige serverseitige Webhook-URL inklusive vom Server vergebener Anbindungs-ID angezeigt und kopierbar sein. Zusätzlich wird eine vollständige laienverständliche deutsche Anleitung zur Registrierung, Konfiguration und Installation der GitHub App dokumentiert.

## Akzeptanzkriterien
1. Der Wizard schließt nach erfolgreicher Übertragung nicht sofort, sondern zeigt einen Ergebniszustand.
2. Der Ergebniszustand enthält die vollständige Webhook-URL aus Serverbasis (inkl. Unterpfad laut `RemoteStatusUrlParser`) und `/api/github-apps/{id}/webhook`.
3. Die Anbindungs-ID wird aus der POST/PUT-Antwort verwendet; falls nicht enthalten, wird sie per GET nachgeladen.
4. Ein verständlicher deutscher Hinweis erklärt, dass die URL in den GitHub-App-Einstellungen als Webhook-URL einzutragen ist und vorher keine Ereignisse fließen.
5. Bei PUT-Aktualisierung wird klar, dass die bestehende URL/ID unverändert gültig bleibt.
6. Die URL ist kopierbar/selektierbar; vorhandenes Verhalten zum Verwerfen der Secrets bleibt erhalten.
7. Schritt 1/2 erklärt vorab, dass die finale URL erst nach der Übertragung existiert.
8. Die Dokumentation enthält eine vollständige Schritt-für-Schritt-Anleitung inklusive exakt recherchierter Berechtigungen und Ereignis-Abonnements sowie Troubleshooting.
9. README/server-README/Release Notes werden konventionsgemäß ergänzt, soweit einschlägig.
10. Bestehende E2E-Abdeckung des Wizard-Dialogs wird minimal erweitert; Build und relevante Tests laufen synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`.

## Scope-Ausschlüsse
Keine.

## Offene Punkte
Keine.
