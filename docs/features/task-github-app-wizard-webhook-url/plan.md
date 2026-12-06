# Umsetzungsplan

## Zielbild
Nach erfolgreicher Übertragung zeigt der Wizard einen dritten Ergebnisschritt mit vollständiger Webhook-URL und klarem nächstem Auftrag für den Anwender. Die URL wird clientseitig aus der bereits konfigurierten Server-URL (inklusive Reverse-Proxy-Unterpfad über `RemoteStatusUrlParser`) und der vom Server in der POST/PUT-Antwort gelieferten Anbindungs-ID gebildet. Die Doku erhält eine vollständige Einrichtungsanleitung.

## Schritte
1. `RemoteStatusUrlParser` um eine Webhook-API-Basis-URL ergänzen; Parser-Tests für Host, Unterpfad und `ws(s)` erweitern.
2. `IGitHubAppAdminService.SaveConnectionAsync` auf ein Ergebnismodell mit gespeicherter Anbindung und fertiger Webhook-URL erweitern. Die Implementierung nutzt weiterhin die ID aus POST/PUT; ein GET-Fallback ist nicht erforderlich, weil der Serververtrag die ID garantiert zurückgibt.
3. Wizard-ViewModel um Schritt 2 (Ergebnis), `WebhookUrl`, Hinweis-/Abschlusszustand und FinishCommand erweitern; erfolgreiche Übertragung schließt nicht mehr automatisch, Secrets werden weiterhin sofort verworfen.
4. XAML um Ergebnisansicht mit selektierbarer URL, Kopieren-Schaltfläche und Erklärtext erweitern; Schritt 1/2 erläutert vorab, dass die finale URL erst nach Übertragung existiert. Bei Aktualisierung erklärt der Text, dass die bestehende URL unverändert gültig bleibt.
5. Unit-Tests für URL-Bildung, Nicht-Schließen nach Speichern, Ergebnisschritt und Finish-Verhalten ergänzen/anpassen; bestehende E2E-Abdeckung nur soweit erweitern, wie ohne echten Server sinnvoll möglich.
6. Dokumentation: neue/erweiterte laienverständliche Anleitung zur GitHub-App-Registrierung, Berechtigungen, Events, Secret/Key, Wizard, nachträglicher Webhook-Aktivierung, Installation, Modusauswahl und Troubleshooting. `server/README.md`, `README.md`, `docs/RELEASE_NOTES.md` konventionsgemäß ergänzen.
7. Reviews, synchroner Build und Tests mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ausführen; Ergebnisse dokumentieren.

## Akzeptanzszenarien
- Erfolgreiche Neueinrichtung: Nach POST erscheint Schritt „Fertigstellen“ mit `https://host[/unterpfad]/api/github-apps/{guid}/webhook`; der Dialog bleibt offen; Secrets sind leer; Fertig schließt erfolgreich.
- Aktualisierung per PUT: Dieselbe ID bleibt in der URL; Hinweis vermeidet unnötige Neu-Eintragung.
- Reverse-Proxy: `wss://host/status` ergibt `https://host/status/api/github-apps/{guid}/webhook`.
- Fehlerhafte Eingabe/API-Ablehnung: bisheriges Fehlerverhalten bleibt.

## Scope-Klärung
### Scope-Ausschlüsse
Keine.

## Offene Punkte
Keine.
