# Planprüfung

Status: **Plan vollständig**

## Prüfung gegen die Anforderung

- Der Plan trennt technische Prompt-Übertragung und fachliches Turn-Ende eindeutig.
- Der sequentielle SCM-Dispatchzyklus wird nicht durch eine ACP-spezifische Sonderbehandlung umgangen, sondern durch Korrektur der bestehenden `ICliSession.WritePromptAsync`-Vertragssemantik entkoppelt.
- Doppelzustellungsschutz über `Busy`/`Running`, Lease/Aufgabensperre und sequentielle Orchestrierung bleibt erhalten.
- Recovery und fachliche Korrelation über die Exchange-Artefakte bleiben erhalten.
- Die UI und die explizit turnumfassende `SendPromptAsync`-API werden nicht unbeabsichtigt geändert.

## Testabdeckung

- Der zentrale Regressionstest prüft die ursprüngliche Blockade direkt an der fehlerhaften Vertragsstelle mit echtem JSON-RPC-/ACP-Session-Stack.
- Adaptertests prüfen die für den SCM-Schutz relevante Busy/Ready-Folge.
- Der bestehende SCM-Orchestrierungstest bleibt als Ende-zu-Ende-Nachweis des Dispatchpfads im Testbestand.
- Protokoll-, Berechtigungs-, Cancel- und Echo-Tests decken Nebenwirkungen der internen Turn-Nachverfolgung ab.

## Scope- und Risikoabgleich

- Keine Datenmodelländerung, daher keine EF-Migration erforderlich.
- Keine neue externe Abhängigkeit.
- Keine offenen Punkte und keine unbestätigten Scope-Ausschlüsse.
- Die nicht automatisierbare reale Produktivabnahme ist benannt und wird nicht stillschweigend als erfolgreich gewertet.

## Hinweis zur Ausführungsform

Der Lifecycle sieht Unteragenten vor. In dieser Umgebung dürfen Unteragenten nur nach ausdrücklicher Nutzeranweisung gestartet werden; die inhaltlichen Schritte wurden deshalb vom Hauptagenten ausgeführt.
