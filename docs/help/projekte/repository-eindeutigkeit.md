# Repository-Eindeutigkeit und Orchestrierungs-Datenhaltung

Die Softwareschmiede stellt sicher, dass jedes Repository nur genau einem Projekt zugeordnet ist — auch über unterschiedliche Schreibweisen derselben Adresse hinweg — und legt die projektbezogenen Orchestrierungsdaten (Session-Kennung, Prompts, Ereignisse, Audit) verlustfrei und nachvollziehbar ab.

## Eindeutigkeit über die kanonisierte Adresse

### Was wird geprüft?

Beim Zuordnen eines Repositorys zu einem Projekt (manuell, über die Suggestions oder beim Import) wird die Adresse **kanonisiert**: Schreibweisen wie `https://github.com/owner/repo.git`, `git@github.com:owner/repo.git` und `owner/repo` bezeichnen dasselbe Repository und werden auf denselben Schlüssel gebracht (Groß-/Kleinschreibung spielt keine Rolle, ein `.git`-Suffix und das Transportprotokoll ebenso wenig).

Ist die kanonische Adresse bereits einem Projekt zugeordnet — **auch einem archivierten** —, wird die Zuordnung mit einer verständlichen Meldung abgelehnt, die das betroffene Projekt und den Auflösungsweg nennt. Es entsteht in keinem Fall ein zweiter Datensatz.

### Historische Mehrfachzuordnungen (Altbestand)

Datenbestände aus älteren Versionen können Mehrfachzuordnungen desselben Repositorys enthalten. Beim Anwendungsstart nach dem Update werden alle bestehenden Zuordnungen automatisch kanonisiert (idempotenter Backfill — er verändert nichts Zerstörbares und wiederholt sich gefahrlos). Erkannte Mehrfachzuordnungen:

- lassen die Aktualisierung **nicht scheitern**,
- werden in der Projektdetailansicht als **„Repository-Konflikt"** sichtbar — mit verständlicher Erklärung, welches Repository betroffen ist und wie der Konflikt aufzulösen ist,
- nehmen bis zur Auflösung **nicht an der SCM-Ereignisverarbeitung** teil (das Repository gilt als nicht eindeutig zugeordnet; die Verarbeitung meldet eine verständliche Konfliktdiagnose statt stillschweigend ein willkürliches Projekt zu wählen).

### Konfliktauflösung

Der Konflikt wird über die Projektdetailansicht aufgelöst: **„Zuordnung entfernen"** (Ribbon-Gruppe „Repository") löst die Zuordnung in allen bis auf ein Projekt. Sobald nur noch eine Zuordnung besteht, wird die Konfliktmarkierung automatisch neu bewertet und aufgehoben — die Ereignisverarbeitung nimmt das Repository wieder auf.

## Projektbezogene Orchestrierungsdaten

Als Datenhaltungsgrundlage der projektbezogenen Orchestrierung verwaltet jedes Projekt zusätzlich:

- **SessionId** — die Kennung der zugehörigen Orchestrierungssession (maximal 128 Zeichen),
- **Orchestrierungs-Prompt** — der projektbezogene Prompt-Text als eigene Spalte am Projekt,
- **Pause** — ein projektbezogener Pausenschalter,
- **Schalter der smarten Orchestrierung** — ein projektbezogener Opt-in-Schalter (`SmartOrchestrationEnabled`) mit sicherem Default `false`; Bestands- und Neuprojekte starten deaktiviert.

Der **globale Orchestrierungs-Prompt** wird als eigene Entität (nach dem Muster der Prompt-Vorlagen) mit SHA-256-Texthash und Änderungszeitpunkt geführt — **niemals** in den allgemeinen Anwendungseinstellungen (`AppSetting.Value`).

### 64-KiB-Größenvalidierung

Globale und projektbezogene Prompts sind auf **64 KiB UTF-8** begrenzt. Übergroße Texte werden mit einer verständlichen Meldung **abgelehnt statt trunkiert** — es entsteht kein stillschweigend verkürzter Datensatz, und der bisherige Wert bleibt erhalten. Die Grenze misst Bytes, nicht Zeichen: Multibyte-Zeichen (z. B. Umlaute) zählen entsprechend mehrfach. Leere Prompts sind zulässig und bedeuten „kein zusätzlicher Prompt".

## Durabler projektbezogener Ereignisspeicher

Neue smarte Ereignisse erreichen diesen Speicher nur bei aktiviertem projektbezogenem Schalter. Bei deaktiviertem Schalter wird das Ereignis an der Aufnahme abgelehnt: Es entsteht kein durables Ereignis und keine Sequenzmarke; stattdessen zeichnet die Anwendung die vollständig geprüfte Filterentscheidung im projektbezogenen Audit auf und schließt den Transportauftrag ohne Endlos-Wiederholung ab. Bereits zuvor durable aufgenommene Ereignisse bleiben von einem späteren Deaktivieren unberührt.

Orchestrierungsereignisse werden projektbezogen **verlustfrei** vorgehalten:

- Jedes Ereignis trägt eine **lokale Zustellsequenz**, die je Projekt strikt monoton und lückenlos vergeben wird — datenbankseitig durch einen zusammengesetzten Eindeutigkeitsindex abgesichert — sowie optional die **serverseitige Sequenz** als Herkunfts-/Korrelationsfeld.
- Die Aufnahme ist über den eindeutigen **Ereignisschlüssel** je Projekt dedupliziert: Eine wiederholte Aufnahme ist idempotent und erzeugt weder ein Duplikat noch eine Sequenzlücke.
- Der Speicher ist **neustartfest**: Vorgehaltene Ereignisse überstehen den Anwendungsneustart verlustfrei.
- Der Batch-Lebenszyklus führt Ereignisse nachvollziehbar über „vorgehalten" → „zugestellt" → „in Verarbeitung" → „abgeschlossen" (bzw. „fehlgeschlagen" mit verständlicher Fehlerdiagnose) — strikt in Sequenzreihenfolge, mit Batch-Zeitstempeln und einer Obergrenze von 32 Ereignissen je Batch.

### Rohpayload-Trunkierung

Die Rohpayload eines Ereignisses wird auf **256 KiB UTF-8** begrenzt. Übergroße Payloads werden trunkiert und als trunkiert markiert; der gespeicherte **SHA-256-Hash bezieht sich immer auf die vollständige Originalpayload vor der Trunkierung**, sodass die Herkunft auch bei trunkierter Ablage nachweisbar bleibt. Die Trunkierung zerreißt keine UTF-8-Multibyte-Zeichen.

## Projektbezogenes Audit

Audit-Einträge orchestrierter Werkzeugaufrufe sowie nachvollziehbarer Eingangsablehnungen der smarten Ingestion sind projektbezogen abfragbar. Pflichtfelder sind:

- die Projektzuordnung und die **normalisierte Repository-Korrelation** (kanonische Adresse),
- Werkzeugname, Ergebnis, technische Korrelations-ID und Zeitstempel.

Je nach Eintragsart kommen optionale Diagnose- und Korrelationsfelder hinzu: Repository-Knotenkennung, SessionId, CLI-Laufkennung, Batch- oder Einzelereignisbezug, RequestId, redigierte Parameter, Bestätigungsfelder sowie der stabile Fehlercode. Eingangsablehnungen der Ingestion besitzen bewusst keinen Session- oder Batch-Bezug, weil sie vor jeder durable Aufnahme und vor einem Agentenstart entschieden werden.

Einträge mit fehlenden Pflichtfeldern werden abgelehnt; Request-, Session-, CLI-, Bestätigungs- und Korrelationskennungen werden bei Überschreitung ihrer Längengrenze ebenfalls abgelehnt statt trunkiert.

## Technischer Hintergrund

- Die datenbankseitige Eindeutigkeit der kanonischen Adresse ist über einen **gefilterten eindeutigen Index** abgesichert, der konfliktmarkierte Altbestandszeilen ausnimmt — so können historische Mehrfachzuordnungen die Aktualisierung nicht sprengen, während neue Duplikate sowohl anwendungsseitig als auch datenbankseitig abgelehnt werden.
- Die Kanonisierung nutzt bevorzugt den Normalisierungsbaustein des jeweiligen SCM-Plugins; die generische Fallback-Form erzeugt denselben Schlüssel, sodass die Eindeutigkeit unabhängig von der Plugin-Verfügbarkeit stabil bleibt.
