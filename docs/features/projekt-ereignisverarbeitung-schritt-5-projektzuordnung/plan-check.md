# Plan-Check — Kreuzverhör des Implementierungsplans

Datum: 2026-01-05

## 1. Erfüllt der Plan AK1/AK2 wirklich?

Ja. Die zentrale Stelle ist das Gateway, über das alle vier orchestrierten Startwerkzeuge laufen. Zusätzlich ruft die Produktionsnaht die beiden vorhandenen `DevelopmentProcessService`-Startpfade mit `strictPluginSelection: true`; damit ist auch der Start im vorhandenen Klon fail-closed. Es wird kein nicht-strenger Copilot-Fallback mehr verwendet.

Restrisiko: `DevelopmentProcessService` kann theoretisch weiterhin von anderen UI-Pfaden nicht-streng aufgerufen werden. Das ist zulässig, weil AK2 orchestrierte Startwerkzeuge betrifft und manuelle Nutzeraktionen bewusst Fallbacks erlauben dürfen.

## 2. Wird ein vorhandener falscher `WorkItem.AiPluginPrefix` „repariert"?

Nur dann, wenn er deaktiviert oder nicht installiert ist: Dann greift die Kette und der tatsächlich verwendete Präfix wird wie bisher vom Startdienst persistiert. Ein aktiviertes, aber fachlich unerwünschtes Bestandspräfix bleibt autoritativ, weil das System nicht unterscheiden kann, ob es ein historischer Fehler oder eine explizite Nutzerwahl war. Diese Grenze wird dokumentiert statt eine riskante Heuristik einzuführen.

## 3. Ist `PLUGIN_CONFIGURATION` ein sauberer Vertragsbestandteil?

Ja. Die MCP-Oberfläche nutzt bereits strukturierte `ErrorResult`s. Der neue Code betrifft nur Fehlerdetails, ändert keine erfolgreiche Antwort und ist nicht retrybar. `ALREADY_ACTIVE` bleibt bestehen.

Risiko: Bestandsclients kennen den neuen Code textuell nicht. Das ist akzeptabel, weil sie ohnehin generisch mit unbekannten Fehlercodes umgehen müssen; zuvor erhielten sie ein falsches `ALREADY_ACTIVE` oder falsches Erfolgsbild.

## 4. Ist das serverseitige Release-Endverhalten semantisch vertretbar?

Ja, im aktuellen System ist Release die de-facto-Nichtzuständigkeitsmeldung. Sie sofort wieder abholbar zu machen, erhält die Chance anderer Instanzen; die Zählung auf acht begrenzt den Loop. Terminal `Failed` ist kein lautloser Verlust, weil genau dieser Zustand in Schritt 2 als sichtbarer, requeue-fähiger Endzustand eingeführt wurde.

Bewusster Kompromiss: `AttemptCount` umfasst künftig Zustellversuche, nicht nur Verarbeitungsfehler. Die Diagnose benennt die Nichtzuständigkeit, und es entsteht keine Migration. Eine Umbenennung wäre schema- und kompatibilitätsrelevant und ist unverhältnismäßig.

## 5. Warum kein `NotApplicable`-Completion-Kind?

Es wäre fachlich präziser, aber inkonsistent zur vorhandenen State-Machine. `Completed/Failed` bilden Endverhalten und Administration bereits ab; ein dritter Endzustand müsste überall mitgedacht werden. Der Plan wählt deshalb die kleinere, konsistente Semantik „terminal nicht erfolgreich verarbeitet" statt eines neuen verteilten Zustands.

## 6. Ist die Sichtbarkeit ausreichend anwenderorientiert?

Ja im Rahmen des Schritt-4-Musters: Der Laufzeitstatus in den Einstellungen ist der bestehende Ort für operative Smart-Orchestrierungsprobleme. Die Meldungen enthalten Ereignis/Repository und Grund, erfordern keinen neuen Mechanismus und verschwinden automatisch nach erfolgreicher Zuordnung.

Grenze: Es gibt kein Popup und keine Push-Benachrichtigung. Das ist bewusst, weil Schritt 5 ausdrücklich das vorhandene Muster wiederverwenden soll.

## 7. Werden Races oder Sicherheitsgrenzen geschwächt?

Nein. Es wird keine Auswahl „erstbestes Plugin" eingeführt. Provider-Konflikte bleiben nicht ausführbar. Die Pluginauflösung ist projektgebunden und aktivierungsbewusst. Release bleibt owner-gebunden; die Zählung erfolgt serverseitig atomar in derselben UPDATE-Operation.

## 8. Test- und Querschnittsfalle

- Kein Migrationstest nötig, weil keine Migration entsteht.
- Kein EnumCoverage-Eingriff, weil keine Enum-Mitglieder entstehen.
- Servertests müssen die Release-Semantik explizit neu belegen; sonst bestünde die Gefahr, den Endlosschutz nur implizit zu haben.
- Format-Gate und volle Build-/Testlanes sind verbindlich; kein Hintergrund-`dotnet test`.

Ergebnis: Der Plan ist konsistent, begrenzt und umsetzbar. Die wichtigste Produktabwägung (Failed statt neuem NotApplicable-Endzustand) ist als bewusste Entscheidung dokumentiert und bedarf wegen der bestehenden Requeue-/Sichtbarkeitssemantik keiner Eskalation.

---

## Nachbesserungs-Addendum (Review-Iteration)

Die Reviews (`review.md`, `review-code.md`, `review-usability.md` gegen HEAD `e4916c00`) haben drei harte Lücken und mehrere mittlere/niedrige Befunde ergeben. Die Nachbesserung weicht dabei bewusst von zwei ursprünglichen Planannahmen ab:

1. **Es entsteht doch eine Server-Migration.** Die ursprüngliche Annahme „keine neue persistierte Spalte" gilt nicht mehr: Für die faire/endliche Zustellung erhält `ScmWorkOrders` die beiden Spalten `LastReleaseOwner` und `ReleaseBackoffUntilUtc` (Migration `ScmWorkOrderReleaseFairness`). Begründung: Ohne persistierte, owner-gebundene Sperrfrist kann dieselbe nicht zuständige Instanz alle acht Versuche innerhalb von Sekunden verbrauchen (Review-Befund „Mehrinstanzen-Fairness"), und die Lease-Ablauf-Zählung benötigt eine serverseitige Zustandsbasis, die vor dem Crash einer Instanz wirkt. Die Felder sind ausschließlich operativ (kein Backup-/Kontrakt-Bruch): Der Pull-Vertrag v1 bleibt im Übertragungsformat kompatibel; lediglich die Release-Antwort erhält das additive, ignorable Feld `orderStatus`.
2. **`AttemptCount` wird semantisch vereinheitlicht.** Er zählt jetzt alle Zustellversuche: gemeldete Verarbeitungsfehler, Nichtzuständigkeits-Releases und verlorene Zustellungen (Lease-Ablauf ohne Ergebnismeldung, gezählt erst bei der Übernahme durch eine andere Instanz oder bei der Terminalisierung). Eigene gültige Lease-Verlängerungen und erstmalige Pending-Reservierungen zählen nicht. Damit ist die verteilte Endlichkeitsgarantie auch im Crash-/Kommunikationsfehlerfall gegeben (Residualbefund 3).

Weitere Nachbesserungsentscheidungen:

- **Release-Fairness:** Ein releasender Owner wird gestaffelt (30 s → 2 min → 10 min → 30 min, mit Jitter, begrenzt auf 1 h) für erneute eigene Reservierungen desselben Auftrags gesperrt; andere Instanzen bleiben ohne jede Zusatzverzögerung sofort berechtigt. Der Server kennt keine Instanzregistrierung — die Dämpfung gilt exakt pro Owner-String. Verbleibendes Restrisiko (mehrere verschiedene falsch zuständige Instanzen können das Versuchsbudget gemeinsam verbrauchen) ist in `docs/help/status-webseite/ablauf-technisch.md` dokumentiert.
- **Aktivierungsbewusste SCM-Auflösung:** Ingestion und MCP-Repositoryauflösung nutzen `PluginActivationService.GetEnabledSourceCodeManagementPluginsAsync`; deaktivierte Provider werden mit Anzeigenamen und realer Aktivierungsanleitung gemeldet statt weiterverwendet (Residualbefund 1).
- **Typisierte Fehlerklassifikation:** Die Strict-Nachprüfung wirft eine typisierte `PluginConfigurationException`; generische `InvalidOperationException` wird nur noch dann als `ALREADY_ACTIVE` gemeldet, wenn der Laufzeitstatus eine laufende Ausführung bestätigt, sonst als ehrlicher `START_FAILED` (Residualbefund 2).
- **Zuordnungsdiagnose:** Meldungen benennen die Konsequenz („wird nicht verarbeitet"), den konkreten Einstiegspunkt (Projekt → Abschnitt „Repository"), sind instanzlokal gekennzeichnet, hart auf 50 Einträge begrenzt (älteste zuerst verdrängt, ohne jemals unbegrenzt zu wachsen) und verweisen nach terminalem serverseitigem Fehlerzustand auf den erforderlichen Admin-Requeue (Residualbefund 5).
- **Neutrale terminal-Diagnose:** Die serverseitige Enddiagnose nach erschöpften Releases ist consumer-neutral formuliert und gilt damit auch für Classic-Aufträge (Residualbefund 6).

Die übrigen Plan-Grundsätze (kein NotApplicable-Endzustand, kein Popup-Mechanismus, keine Contract-Versionserhöhung, fail-closed Pluginauflösung) bleiben unverändert gültig.
