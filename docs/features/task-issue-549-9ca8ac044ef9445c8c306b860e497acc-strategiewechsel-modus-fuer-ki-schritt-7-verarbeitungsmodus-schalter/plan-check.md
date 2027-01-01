# Plan-Check — Schritt 7

## Prüfung gegen Anforderung und negative Pfade

Der Plan deckt die benannten Akzeptanzszenarien ab: klassische Migration, smarte Aktivierung, Verweigerung, harter Pull-Ausschluss, kontrollierter Rückwechsel, Promptspeicherung und UI-Nachweise. Die folgenden Schärfungen sind vor Implementierung verbindlich in den Plan übernommen.

## Festgestellte Punkte und Korrekturen

### 1. Migrationsdiagnose nicht überbewerten

`CanDeliver` kann nach den bisherigen Modellen auch dann false sein, wenn Berechtigung und Webhook korrekt registriert sind, aber noch keine Zustellung beobachtet wurde. Für das Gating ist daher nicht jede einzelne `CanDeliver == false` automatisch ein Verweigerungsgrund. Verbindlich ist:

- Admin-Diagnose erfolgreich abrufbar,
- mindestens eine vollständig konfigurierte Verbindung vorhanden,
- kein `MetadataError`,
- kein `RequiresMigration`,
- keine benannten `MissingRequirements` an relevanten EventTypes.

Damit wird die „erfüllte Rechte-/Webhook-Migrationsdiagnose“ geprüft, ohne unbeobachtete, aber korrekt registrierte Zustellungen falsch zu verweigern.

### 2. Drain darf bereits zugestellte Ereignisse nicht mit neuen Pending-Ereignissen vermischen

Der ursprüngliche Plan „bei Completing keine neue Batch“ ist für den Normalfall korrekt, deckt aber einen wichtigen Recovery-Pfad nicht ausreichend ab: Schlägt die Kommunikation während des bereits laufenden Turns fehl oder startet die App neu, werden die bereits zugestellten Ereignisse wieder auf Pending zurückgesetzt. Ein reines Verbot neuer Batches würde sie nie abschließen; ein uneingeschränktes Zustellen würde aber auch neue, niemals zugestellte Pending-Ereignisse verarbeiten.

Verbindliche Schärfung:

- `ProjectOrchestrationEventStore.CreateDeliveryBatchAsync` erhält einen optionalen Recovery-Filter.
- Im Drain-Zustand dürfen nur Pending-Ereignisse mit der durable `RedeliveryUncertaintyMarker`-Markierung erneut gebündelt werden. Diese Markierung entsteht ausschließlich durch Rückstellung einer bereits zugestellten/in Verarbeitung befindlichen Zustellung.
- Neue Pending-Ereignisse ohne diese Markierung werden im Drain niemals zugestellt.
- So werden „bereits zugestellte/in Verarbeitung befindliche Ereignisse“ auch nach Kommunikationsfehler oder App-Neustart kontrolliert abgeschlossen, während neue Ereignisse ausgeschlossen bleiben.

### 3. Modusänderung ist eine kritische Race-Zone

Das bloße Umschalten eines AppSetting-Schlüssels reicht nicht. Verbindliche Reihenfolge/Verhaltensregeln:

1. Bei smart→klassisch wird der Modus zuerst durable umgestellt und der Umschalt-Watermark gesetzt.
2. Der Host prüft vor jeder neuen Batchbildung nicht nur den in-memory Drain, sondern auch den persistenten Projekt-Transition-State. Ein Notify/Ingestion in einer kleinen Race kann dadurch keine neue Zustellung mehr auslösen.
3. `BeginControlledCompletionAsync` markiert alle betroffenen Projekte, stellt/aktiviert deren Hosts und ruft die in-memory Drain-Markierung.
4. Der laufende `SendPromptAndWaitTurnEndAsync`-Aufruf wird nicht abgebrochen.

Ein quickes Zurückschalten nach smart während eines noch laufenden Drains belebt die alte Session nicht wieder; der Drain bleibt für die alte Session verbindlich. Neue Ereignisse bleiben durable vorgehalten und können erst nach abgeschlossenem Drain in eine spätere neue Session einlaufen. Diese konservative Interpretation ist sicherer als eine Mehrdeutigkeit zwischen alter und neuer Session.

### 4. Sichtbarer Fehlerzustand braucht eine klare Mindestwirkung

Ein reines Log reicht nicht. Der singleton `SmartOrchestrationRuntimeStatus` ist die technische Wahrheitsquelle innerhalb der laufenden Anwendung; die Settings zeigen ihn im smarten Bereich sichtbar. Nach einem Neustart entsteht der Fehler beim nächsten smarten Pull erneut. Es wird kein persistenter Pull-Fallback und kein ModusfallBack eingeführt. Das erfüllt die geforderte Sichtbarkeit ohne den verbotenen klassischen Nebenpfad.

### 5. Plugin-Zertifizierung bleibt fail-closed und testbar getrennt

Die produktive Prüfung darf nicht von npm/cmd-Shims oder Shell-Aufrufen abhängen. Die Versionsprobe startet ausschließlich die nativ aufgelöste `copilot.exe` direkt. Unit-Tests der Gating-Logik verwenden eine gefakte Zertifizierungsschnittstelle; die reale native Probe wird separat bzw. im echten Abnahmeumfeld geprüft. Dadurch werden Unit-Tests nicht unbeabsichtigt OS-abhängig.

### 6. Teilpersistenz beim Speichern vermeiden

Das Settings-ViewModel muss die moduskritische Validierung durchführen, bevor es den Erfolg meldet. Wird smart verweigert, darf der alte wirksame Modus nicht verändert werden. Der globale Prompt wird erst nach erfolgreicher Modusentscheidung bzw. unabhängig davon nur bei insgesamt zulässigem Speichern geschrieben. Eine zu große Prompteingabe ist ein harter Validierungsfehler, keine Trunkierung.

### 7. Klassische Einstellungen bleiben erhalten

Ausblenden im smarten Modus bedeutet nicht Löschen oder Zurücksetzen. Kontomodus, Beobachtungsweg, Keywords und Prompt-Anhänge bleiben persistent und sind beim Rückwechsel unverändert wieder wirksam. Das ist notwendig, damit „klassisch bleibt unverändert“ nicht durch einen Moduswechsel verletzt wird.

### 8. Verbleibende bewusste technische Grenze

Ein harter Betriebssystem- oder Prozessabbruch mitten im externen Agenten-Turn kann den externen internen Turnzustand nicht beweisen. Der durable Speicher und die Redelivery-Markierung sind führend; die Ereignisse werden mit Recovery-Hinweis kontrolliert abgeschlossen bzw. bleiben bei dauerhaftem externem Versagen sichtbar offen. Es entsteht in keinem Fall ein klassischer Fallback.

## Ergebnis

Nach den oben dokumentierten Schärfungen ist der Plan vollständig genug für die Implementierung. Keine zusätzliche Scope-Einschränkung gegenüber dem Projektplan ist erforderlich; der Schritt-8-Ausschluss ist bereits Teil der verbindlichen Projektplanung.
