# Usability-Review — Schritt 2: Serverseitiger Ereignisausbau I

## Geprüfte Benutzerführung

Die Migrationsdiagnose wurde in den bestehenden Remote-Übersichtsabschnitt der Einstellungen eingefügt, nicht als separater technischer Dialog. Dadurch bleibt der Zusammenhang aus Serververbindung, GitHub-App-Einrichtung und Beobachtungsweg erhalten.

## Positive Befunde

- Die Zusammenfassung unterscheidet klar zwischen „vollständig migriert und zustellfähig“ und „noch nicht für alle erweiterten Ereignisse migriert“.
- Fehlende Voraussetzungen werden nicht als technische JSON-Felder, sondern als verständliche Repository-Berechtigungen und Webhook-Abonnements benannt (z. B. „Actions (read)“, „Workflow runs“).
- Die manuelle Anleitung beschreibt den tatsächlich notwendigen GitHub-Pfad inklusive Speichern und Genehmigung neuer Installationsberechtigungen.
- Die Diagnose bleibt ohne vollständige Verbindung oder bei nicht lesbaren Metadaten verständlich und täuscht keine erfolgreiche Migration vor.
- Die Einrichtungshilfe erklärt die Berechtigungen und Ereignis-Haken in derselben Terminologie, die auch die Diagnose anzeigt; der Checks-Bereich ist ausdrücklich als nicht erforderlich benannt.
- Die bestehende Warnung beim Beobachtungsweg „GitHub-App“ bleibt konservativ: Solange die Einrichtung nicht bestätigt ist, läuft der bisherige Abruf weiter, damit keine Ereignisse verloren gehen.

## Sichtprüfung der Screenshots

Die drei Abnahme-Screenshots wurden nach dem finalen fokussierten E2E-Lauf manuell gesichtet:

- `artifacts/e2e-screenshots/github-app-migration-unmigrated.png`: Der nicht migrierte Zustand ist als solcher erkennbar; fehlende Actions-Berechtigung und Workflow-run-Subscription sind konkret sichtbar, gefolgt von der nummerierten manuellen Anleitung. Der zugleich sichtbare Verbindungsstatus-Fehler entsteht dadurch, dass der minimale Loopback-HTTP-Stub bewusst kein SignalR-Relay implementiert; er beeinflusst die gezeigte Admin-Diagnose nicht, ist aber als Testumgebungsartefakt erkennbar.
- `artifacts/e2e-screenshots/github-app-migration-migrated.png`: Der migrierte Zustand zeigt eine positive Zusammenfassung und die zustellfähige Ereignisart ohne manuelle Migrationsanleitung.
- `artifacts/e2e-screenshots/scm-observation-mode-github-app-warning.png`: Auswahl und roter Warnhinweis sind im sichtbaren Bereich; der Text erklärt verständlich, warum der bisherige Abruf aktiv bleibt.

## Einschränkungen / bewusste Vereinfachung

- Die Diagnose listet jede Zielereignisart einzeln. Das ist bei sieben Arten ausführlich, aber absichtlich transparent; ein Verbergen bereits zustellfähiger Altarten hätte die Migrationsprüfung weniger nachvollziehbar gemacht.
- Die E2E-Stub-Antwort verwendet `workflow_run` als repräsentativen Nachweis für den UI-Vertrag; die vollständige Sieben-Ziel-Logik ist durch Server-API-/Unit-Tests abgedeckt.
- Es gibt keine direkte Schaltfläche zur GitHub-App-Registrierung, weil die konkrete Besitzer-/Organisations-URL serverseitig nicht zuverlässig ableitbar ist. Die nummerierte Anleitung und die Hilfe beschreiben den Weg stattdessen eindeutig.

## Ergebnis

Bestanden. Die Benutzerführung ist verständlich, ehrlich bei Fehlersituationen und ausreichend konkret für die manuelle Migration.
