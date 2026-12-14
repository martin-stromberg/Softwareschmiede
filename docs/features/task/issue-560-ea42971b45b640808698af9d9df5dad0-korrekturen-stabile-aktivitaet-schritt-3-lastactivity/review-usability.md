# Usability-Review — Schritt 3: Persistente Aktivitätserfassung

**Status: Keine Befunde**

Hinweis: Kein delegierbarer Unteragent verfügbar; die Prüfung erfolgte durch den ausführenden Agenten als dokumentierte Abweichung.

## Endanwender-Perspektive

- Der Schritt ändert bewusst keine Bedienoberfläche: Es gibt kein neues Feld, keine neue Schaltfläche, keine neue Einstellung und keine veränderte Sortierung. `LastActivityUtc` ist in diesem Schritt ein persistenter fachlicher Grundlagendatenwert; die sichtbare Listen-Sortierung folgt erst in Schritt 4.
- Für Endanwender ändert sich daher kein Bedienablauf. Manuelle ACP-Prompts und Promptvorlagen bleiben in ihrer Bedienung unverändert; die Aktivitätsaufzeichnung erfolgt im Hintergrund erst nach der technisch bestätigten Übergabe.
- Die nicht sichtbare Fehlersemantik ist benutzerwerthaltig: Eine Busy-Ablehnung oder fehlgeschlagene Übergabe erzeugt keine falsche Aktivität und keinen falschen Zustellerfolg; dadurch bleiben spätere Sortierung und Zustellwiederholungen auf ehrlichen Daten aufgebaut.
- Zeitgesteuerte Prompts werden nach bestätigter Übergabe nicht erneut zugestellt, selbst wenn der spätere Turn fehlschlägt. Das verhindert für Benutzer unverständliche Doppelprompts; bei tatsächlich fehlgeschlagener Übergabe bleibt der Plan dagegen sichtbar wartend und wird später zugestellt.
- SCM- und Orchestrierungsflüsse zeigen keine Scheinzustellung bei Busy oder Transportfehlern. Das ist konsistent zu den vorhandenen ehrlichen Warte-/Fehlerzuständen und vermeidet falsche Handlungsempfehlungen.
- Direkte Konsolen-Tastatur-/Paste-Eingaben zählen bewusst nicht als Prompt-Aktivität. Diese fachliche Grenze ist in der Hilfedokumentation ausdrücklich beschrieben, damit spätere sichtbare Aktivitätswerte nicht missverstanden werden.

## Konsistenz und Verständlichkeit

- Die neuen Dokumentationsabschnitte verwenden dieselben deutschen Fachbegriffe wie Oberfläche und bestehende Hilfe („Aufgabe", „Prompt", „Übergabe", „zeitgesteuert", „Orchestrierung").
- Die Backfill-Näherung `LastCliStartUtc ?? CreatedAt` ist transparent als Näherung dokumentiert. Da der Wert noch nicht sichtbar sortiert, entsteht in diesem Schritt keine unerklärte UI-Verhaltensänderung.
- Es wurden keine Screenshots erzeugt, weil es keine sichtbare UI-Änderung und damit keine Bildschirmabnahme gibt.

## Befunde

Keine.
