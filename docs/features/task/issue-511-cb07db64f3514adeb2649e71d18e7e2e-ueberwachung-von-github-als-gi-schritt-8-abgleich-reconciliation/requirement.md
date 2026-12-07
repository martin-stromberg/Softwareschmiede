# Anforderung – Start- und periodischer Abgleich sowie Reconciliation bei Serverausfall

Die folgende Kundenanforderung wurde unverändert aus dem verbindlichen Projektplan übernommen:

### Schritt 8: Start- und periodischer Abgleich sowie Reconciliation bei Serverausfall

**Beschreibung:**
Die Softwareschmiede soll beim Start sowie periodisch einen Abgleich fahren, der sicherstellt, dass zwischenzeitlich im StatusServer gepufferte SCM-Arbeitsaufträge vollständig übernommen werden — insbesondere solche, die eingegangen sind, während die Softwareschmiede nicht lief, oder die durch Lease-Ablauf, Absturz oder unterbrochene Verbindung wieder frei geworden sind. Damit wird die vom Eigentümer bestätigte Anforderung erfüllt, dass die Softwareschmiede „beim Start bzw. periodisch einen Abgleich fährt, falls der Statusserver zwischenzeitlich Ereignisse gepuffert hat". Ergänzend ist die Reconciliation für den Ausfall der Statuswebanwendung selbst umzusetzen — bestätigt und verbindlich zweigleisig: primär Nutzung der GitHub-Wiederzustellung verworfener/ausgefallener Deliveries (GitHub liefert bei Nicht-2xx erneut zu; die Antwortsemantik aus Schritt 3 trägt das bereits), ergänzt durch den in Schritt 4 geschaffenen periodischen Abgleich über die GitHub-App-API, der Aktivität auf den installierten Repositories mit dem Auftragsbestand abgleicht und fehlende Aufträge nachzieht. Das Zielbild ist verbindlich: Kein valides Ereignis eines installierten Repositories bleibt dauerhaft unbearbeitet, nur weil eine der beiden Anwendungen zeitweise ausgefallen war.

**Akzeptanzkriterien:**

- Eine Softwareschmiede, die erst nach dem Eingang von Ereignissen gestartet wird, übernimmt deren gepufferte Arbeitsaufträge vollständig beim Start.
- Ein periodischer Abgleich stellt sicher, dass während eines Verbindungsausfalls oder einer Lease-Freigabe liegen gebliebene Aufträge ohne manuellen Eingriff wieder aufgenommen werden.
- Der Abgleich erzeugt keine Doppelbearbeitung (Idempotenz über die konsistente Ereignis-/Auftragsidentifikation).
- Nach einem simulierten Serverausfall holt das System verpasste Ereignisse nach (Wiederzustellung und/oder API-Abgleich); der Reconciliation-Weg ist dokumentiert.

**Abhängigkeiten:** 7

**Betroffene Bereiche:** Softwareschmiede (Hintergrunddienste, Ereigniskern), StatusServer (Reconciliation, GitHub-Anbindung)
