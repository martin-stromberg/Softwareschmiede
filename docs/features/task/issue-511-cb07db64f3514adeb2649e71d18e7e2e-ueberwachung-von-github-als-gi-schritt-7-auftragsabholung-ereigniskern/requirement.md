# Anforderung – Abholung der Arbeitsaufträge und Integration in den Ereigniskern

Die folgende Kundenanforderung wurde unverändert aus dem verbindlichen Projektplan übernommen:

### Schritt 7: Abholung der Arbeitsaufträge in der Softwareschmiede und Integration in den generischen Ereigniskern

**Beschreibung:**
Die Softwareschmiede soll offene SCM-Arbeitsaufträge von der in Schritt 6 geschaffenen HTTP-Pull-Schnittstelle abrufen, atomar reservieren und in ihren vorhandenen generischen Ereigniskern überführen. Der Abruf erfolgt im 30–60-Sekunden-Intervall (bestätigt) als ergänzender Hintergrunddienst der App und nutzt das bereits in der App hinterlegte Relay-Token sowie die vorhandenen Verbindungs-/Backoff-Muster. Der Ereigniskern (persistente Eingangsereignisse, Aufgaben-Leases, Validierung, Zustellung, Outbox) bleibt die einzige Verarbeitungspipeline — es entsteht kein paralleler Verarbeitungsweg. Da der Kern heute auf Pull/Watermark zugeschnitten ist, ist der Push-Eingangsweg so anzubinden, dass ab der Aufnahme dieselben Mechanismen greifen: Ereignisvalidierung (Trigger/Keyword bzw. Erwähnung — die bestehenden Auslösemechanismen bleiben unverändert), Aufgabenzuordnung, instanzübergreifende Aufgabenleases und Zustellung an CLI-Sitzungen. Die eigentliche Analyse und Bearbeitung erfolgt weiterhin ausschließlich innerhalb der Softwareschmiede; sie verarbeitet ausschließlich das generische Modell und keine GitHub-Payloads. Nach Abschluss der Verarbeitung meldet die Softwareschmiede den Bearbeitungsstatus (`Completed`/`Failed`) an den StatusServer zurück; bei Scheitern vor Abschluss muss der Auftrag durch Lease-Ablauf wieder frei werden statt verloren zu gehen. In diesem Schritt ist die Integration noch nicht mit einer Modusumschaltung verbunden — beide Eingangswege können parallel laufen; Koexistenz, Deduplizierung und Modusauswahl folgen in Schritt 9.

**Akzeptanzkriterien:**

- Eine laufende Softwareschmiede holt offene SCM-Arbeitsaufträge im 30–60-Sekunden-Takt vom StatusServer ab und reserviert sie atomar; zwei parallel laufende App-Instanzen bearbeiten denselben Auftrag nicht doppelt.
- Abgeholte Aufträge werden als Ereignisse des generischen Ereigniskerns aufgenommen und durchlaufen die bestehende Validierung und Zustellung wie bisherige Ereignisse.
- Die Softwareschmiede verarbeitet keine GitHub-spezifischen Webhook-Payloads (nachgewiesen durch die ausschließliche Verwendung des generischen Modells am Eingangsweg).
- Nach Abschluss der Verarbeitung wird der Status `Completed` bzw. bei Fehlschlag `Failed` an den StatusServer zurückgemeldet; der Auftrag gilt dort als abgeschlossen.
- Stürzt die App während der Bearbeitung ab oder meldet sie nichts zurück, wird der Auftrag nach Lease-Ablauf erneut abholbar — er geht nicht verloren.
- Die bestehenden Auslösemechanismen (Keyword, Erwähnung/Inbox) funktionieren unverändert weiter.

**Abhängigkeiten:** 6

**Betroffene Bereiche:** Softwareschmiede (Ereigniskern, Hintergrunddienste, Verbindung zum StatusServer), geteilte Verträge

