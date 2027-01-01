# Anforderung — Schritt 7: Globaler Verarbeitungsmodus-Schalter

Quelle: Projektplan `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/project-plan.md`, Abschnitt „Schritt 7“, verbindliche Benennung/Dimensionen und grobe Vorgehensentscheidungen; ferner verbindlich `inventory/app-contract-decisions.md`.

## Ziel

Der Anwender wählt in den Einstellungen global genau einen Verarbeitungsmodus:

- **Klassische Überwachung**
- **Smarte Orchestrierung**

Die Benennung ist exakt. Der Verarbeitungsmodus ist die übergeordnete Dimension. **Beobachtungsweg** (Inbox-/Pull-Abruf oder GitHub-App) und **Kontomodus** (Benutzerkonto oder separates Konto) bleiben getrennte, untergeordnete Dimensionen der klassischen Überwachung. Im smarten Modus ist der Beobachtungsweg implizit die GitHub-App; Beobachtungsweg- und Kontomodus-Optionen werden ausgeblendet.

## Funktionale Anforderungen

1. **Persistenter globaler Schalter:** Der Modus ist global wirksam, persistent und ohne Neustart wirksam. Bestandsinstallationen ohne gespeicherten Wert bleiben im klassischen Modus. Der klassische Pfad bleibt funktional unverändert.
2. **Modusabhängige Einstellungen:** Die Oberfläche zeigt nur die zum aktiven Modus passenden Optionen. Klassisch: Kontomodus, Trigger-/Verzögerungs-Keyword, Prompt-Anhänge, Beobachtungsweg und klassische Ausführungsoptionen. Smart: Orchestrierungs-Plugin und globaler Orchestrierungs-Prompt sowie verständliche Status-/Blockadehinweise.
3. **Aktivierungs-Gating des smarten Modus:** Die Auswahl „Smarte Orchestrierung“ wird beim Speichern verweigert, wenn mindestens eine Voraussetzung fehlt:
   - GitHub-App-Anbindung ist nicht vollständig eingerichtet oder nicht bestätigbar,
   - Rechte-/Webhook-Migration aus Schritt 2 ist diagnostisch nicht erfüllt,
   - unaufgelöste Repository-Mehrfachzuordnungen bestehen,
   - das ausgewählte Orchestrierungs-Plugin besitzt keine gültige, aktuelle Zertifizierung aus Schritt 1.
   Jede Verweigerung erhält einen klaren, handlungsorientierten Hinweis. Ungültige Kombinationen werden verhindert, nicht nur dokumentiert.
4. **Plugin-Auswahl:** Als Orchestrierungs-Plugin sind ausschließlich zertifizierte Plugins wählbar. Fallback auf die globale Standard-CLI ist nur zulässig, wenn diese zertifiziert ist. In v1 ist ausschließlich Copilot zertifiziert.
5. **Globaler Orchestrierungs-Prompt:** In den Einstellungen pflegbar. Speicherung erfolgt in der eigenen `OrchestrationPrompt`-Entität aus Schritt 4, niemals in `AppSetting.Value`. Die fachliche 64-KiB-UTF-8-Grenze wird validiert; Überschreitung wird verständlich abgelehnt und nicht trunkiert. Leer ist zulässig.
6. **Harter Pull-/Inbox-Ausschluss im smarten Modus:** Im smarten Modus laufen weder der klassische Pull-/Inbox-Abruf noch der klassische Work-Order-Pull. Die heutige konservative Reaktivierung des Pull-Abrufs bei nicht bestätigbarer GitHub-App-Einrichtung ist dort ausdrücklich außer Kraft. Es gibt keinen impliziten Verfügbarkeits-Fallback. Bei Serverausfall oder nicht bestätigbarer App-Einrichtung entsteht kein Pull-Ereignis, sondern ein sichtbarer, offener Fehlerzustand.
7. **Ingestion-Verzweigung:** Die Verarbeitung verzweigt je nach Modus. Im smarten Modus entfällt die Keyword-/Kontomodus-Auslöseprüfung. Der klassische Pfad bleibt unverändert. Consumer-Trennung aus Schritt 3 bleibt transportseitig führend.
8. **Kontrollierter Moduswechsel:** Der Wechsel ist ein expliziter Übergangspfad. Beim Wegschalten von „Smarte Orchestrierung“ erhält eine laufende Orchestrierung den Status **„Abschluss findet statt“**. Bereits zugestellte/in Verarbeitung befindliche Ereignisse werden abgeschlossen; danach werden keine neuen Ereignisse mehr an die Session zugestellt und die Session endet kontrolliert. Laufende Aufgaben/CLI-Vorgänge bleiben unberührt.
9. **Keine klassische Neuverarbeitung nach Rückkehr:** Beim Zurückschalten in die klassische Überwachung werden während des smarten Modus verarbeitete Ereignisse nicht erneut klassisch verarbeitet. Der Verarbeitungsstand nutzt die monotone serverseitige Sequenz/Eventmarke aus Schritt 3; für den Pull-Zeitstempel-basierten klassischen Teil wird zusätzlich der Umschaltzeitpunkt als Watermark gesetzt.
10. **Sichtbarer Fehlerzustand:** Ein smart konfigurierter, aber derzeit nicht funktionsfähiger GitHub-App-/Serverpfad erzeugt eine sichtbare offene Fehlerdiagnose in den Einstellungen; es erfolgt kein automatischer Modusfallback.

## Akzeptanzszenarien

### Happy Path klassisch

Eine bestehende Installation ohne neuen Moduswert startet. Der Modus ist „Klassische Überwachung“. Die bisherigen Kontomodus-, Beobachtungsweg-, Keyword- und Prompt-Anhangsoptionen sind sichtbar und unverändert funktionsfähig; Bestandstests bleiben grün.

### Happy Path smart

GitHub-App vollständig, Migration erfüllt, keine Repository-Konflikte, Copilot zertifiziert. Der Anwender wählt „Smarte Orchestrierung“, speichert und sieht ausschließlich smarte Optionen. Der globale Prompt wird in `OrchestrationPrompts` gespeichert. Der klassische Pull-/Inbox- und Work-Order-Pull läuft nicht; der smarte Consumer-Pull ist aktiv. Ein smartes Ereignis wird ohne Keyword-/Kontomodusprüfung durable aufgenommen und der Orchestrierung zugestellt.

### Verweigerung

Bei unvollständiger GitHub-App, fehlender Migration, Repository-Konflikt oder unzertifiziertem Plugin wird die smarte Auswahl beim Speichern abgelehnt; der zuvor wirksame Modus bleibt bestehen und der konkrete Grund ist verständlich sichtbar.

### Moduswechsel smart → klassisch

Während ein Orchestrierungs-Turn läuft, wird auf „Klassische Überwachung“ gewechselt. Der Status lautet „Abschluss findet statt“, der laufende Turn wird zu Ende gebracht, keine neuen Ereignisse werden zugestellt, die Session endet kontrolliert; laufende Aufgaben laufen weiter. Beim klassischen Wiederanlauf werden smart verarbeitete Ereignisse nicht erneut verarbeitet (Nachweis über Sequenz/Eventmarke bzw. Umschalt-Watermark).

### Fehler ohne Fallback

Im smarten Modus ist der Server nicht erreichbar oder die App-Einrichtung nicht bestätigbar. Es entstehen keine Pull-/Inbox-Beobachtungen; der sichtbare offene Fehlerzustand bleibt bestehen, bis die Voraussetzung wieder erfüllt ist.

## Verarbeitungseinheit und auslösende Ereignisse

Verarbeitungseinheit ist der globale Anwendungsmodus; auslösendes Ereignis für den Übergang ist das erfolgreiche Speichern der Einstellungen mit geändertem Verarbeitungsmodus. Laufzeitdienste lesen den effektiven Modus zyklisch. Der kontrollierte Abschluss wird durch den expliziten Übergangsdienst ausgelöst, nicht implizit allein durch den Key-Value-Wert.

## Umgang mit fehlenden Objekten

- Fehlender Moduswert: klassische Überwachung (Migration bestehender Installationen).
- Fehlender globaler Prompt: leerer Datensatz/kein Prompt, zulässig.
- Fehlende Plugin-Auswahl: Copilot als einziges zertifiziertes v1-Plugin vorauswählen, sofern zertifiziert; sonst smarte Aktivierung verweigern.
- Fehlende oder unbekannte GitHub-App-Diagnose: smarte Aktivierung verweigern; im bereits aktiven smarten Betrieb sichtbarer offener Fehlerzustand statt Pull-Fallback.

## Scope-Ausschlüsse

Keine zusätzlichen Ausschlüsse gegenüber dem verbindlichen Projektplan. Die Projekt-UI für Session-Einsicht, Zwischenprompts, projektbezogenen Prompt, Pause und Audit ist ausdrücklich Schritt 8 und nicht Teil dieses Schritts; der für Schritt 7 erforderliche Übergangsstatus wird jedoch bereits persistiert/technisch bereitgestellt.

## Abhängigkeiten

Schritte 3 und 6 sind abgeschlossen und gemergt. Verbindliche Bausteine: Consumer-Trennung/ServerSequence, smarter Pull/Ingestion, Session-Manager/Host, eigene Prompt-Entität, Repository-Konfliktmarkierung, Plugin-Zertifizierungsfundament.
