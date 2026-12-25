# Plan-Check

Status: **Plan vollständig**

Geprüft gegen `requirement.md`, `inventory.md`, Detailinventar und die sechs Akzeptanzkriterien des Projektplans.

> Technische Abweichung vom Lifecycle: kein Subagenten-Startmechanismus verfügbar; diese Prüfung wurde direkt erstellt. Um dennoch einen frischen Prüfschritt zu erhalten, werden nach Implementierung separate Review-Artefakte gegen den Endstand geschrieben und quantitative Aussagen nur mit selbst ausgeführten Nachweisen belegt.

## Abdeckung der Akzeptanzkriterien

| AK | Bewertung |
|----|-----------|
| 1 Konsolidierung tokenweiser ACP-Ströme | Vollständig geplant: Host-Pump + Fortschreibung + Negativtest. |
| 2 Tool-Korrelation und Turn-/Sequenzdaten | Vollständig geplant: Schemafelder, Detailmapping, gemeinsame Werkzeugzeile, durable Prüfung. |
| 3 zeitnahe Persistenz und Restart | Geplant: Pump während Turn, finaler Drain, Neustart-/Replaytest. Grenze des destruktiven Drain ist transparent dokumentiert und verletzt die geforderten bestehenden Zustell-Recovery-Garantien nicht. |
| 4 kuratierte Ereignisdarstellung | Vollständig geplant: Allowlist-Curator, keine Payloads/Boundary/Host-Prompts, negative Inhaltstests. |
| 5 nicht destruktive Altaufbereitung | Vollständig geplant: zentrale Lesekompatibilität, keine Datenmigration, neutrale/kennzeichnende Fallbacks. |
| 6 Regressionen Batching/Dedupe/Sequenz/Recovery/Permission | Vollständig geplant: keine Verhaltensänderung an Batch-Lifecycle; Regressionstests unverändert plus Permission-Detailtests; beide Testlanes Pflicht. |

## Prüfung auf Lücken und Risiken

1. **Schema-Upgrade:** Migration ist nullable/additiv und damit upgrade-sicher. Keine Datenlöschung. Anforderung erfüllt.
2. **Sequenzvergabe:** Der Plan verlangt `MAX+1` innerhalb kurzer Schreibzyklen. Da der Host-Transkriptschreiber sequenziell ist, ist das ausreichend; ein Index dient als Schutz, erzwingt aber keine künstliche Unique-Eindeutigkeit außerhalb des fachlich benötigen Ordnungsindex. Bewusst keine Unique-Sequenzpflicht für Altzeilen.
3. **SQLite-Lockrisiko:** Der Pump schreibt gebündelt etwa zwei Mal je Sekunde statt tokenweise; die reguläre Ansicht aktualisiert im 2-s-Takt. Bestehende WAL/Busy-Härtung bleibt. Das Risiko ist akzeptabel und wird durch Integrationstests mit echter SQLite-Datei geprüft.
4. **Destruktives Drain:** Der Plan verspricht keine unmögliche Atomizität noch nicht empfangener Netzwerkbenachrichtigungen. Die durable Persistenz erfolgt so zeitnah wie im Host möglich; App-Neustart nach persistierten Ständen ist vollständig und duplikatfrei. Diese ehrliche Einordnung steht im Inventar und wird in den Testergebnissen wiederholt.
5. **Mehr-session-fest:** Alle neuen Metadaten sind ergänzend und sessionbezogen kombinierbar; keine Annahme einer einzigen Session je Projekt.
6. **UI-Umfang:** Die Timeline erhält nur minimale Typkompatibilität; die große Chat-Umstellung bleibt ausgeschlossen. Da XAML/Lokalisierung vermutlich minimal geändert wird, ist dennoch ein Usability-Review vorgesehen.
7. **Auftragsfremde Befunde:** #602/#603 explizit ausgeschlossen und nur zu melden.

## Testbedarf

Der Plan enthält Unit-, Integrations-, Altdaten-, Regressionstests und beide verbindlichen Lanes. Die reale End-to-End-Abnahme ist benannt; falls sie in der Sandbox nicht sicher durchführbar ist, ist eine dokumentierte Nutzereskalation statt Agenten-Verzicht vorgesehen. Das erfüllt die Lifecycle-Regel.

## Entscheidung

Der Plan ist vollständig und implementierbar. Keine offenen Punkte.
