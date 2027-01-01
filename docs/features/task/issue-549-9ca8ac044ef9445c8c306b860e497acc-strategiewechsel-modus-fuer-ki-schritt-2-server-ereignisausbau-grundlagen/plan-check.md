# Plan-Check – Schritt 2

Der Plan deckt die vier Teilergebnisse (a)-(d) und alle Akzeptanzkriterien ab. Besonders geprüft:

- **Verbindliches Mapping:** Die 13 Typen sind einzeln im Transformationsschritt vorgesehen; Typ 4/9/11/12/13 enthalten die verlangten Varianten.
- **Mindestdatenvertrag:** Das eingebettete normalisierte Modell führt alle genannten Pflichtfelder; die serverseitige Sequenz ist nullable und bleibt bewusst Schritt 3 vorbehalten, weil der Projektplan sie dort erst funktional einführt.
- **Kompatibilität:** Keine harte Erhöhung der HTTP-Pull-Protokollversion, weil bestehende Apps eine Abweichung derzeit als Fehler behandeln. Versionierung erfolgt additiv auf Ereignisdatenebene plus optionaler Fähigkeitserklärung; alte Server ignorieren den zusätzlichen Query-Parameter, alte Apps erhalten keine neuen Typen. Dadurch sind beide Mischstandsrichtungen fehlerfrei.
- **Klassischer Pfad:** Legacy-EventKeys bleiben unverändert; Ingestion neuer Typen ist explizit nicht klassisch und erzeugt keinen Fehler.
- **UI:** Diagnose wird im vorhandenen Remote-/GitHub-App-Abschnitt ergänzt; ein einziger konsolidierter FlaUI-Test deckt migriert/nicht migriert ab.
- **Testbedarf:** Unit-/Endpoint-/Vertrags-/E2E-Tests sind benannt; die bestehenden Baselines bleiben Pflicht.
