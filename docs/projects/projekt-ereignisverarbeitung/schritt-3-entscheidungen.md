# Schritt 3 — Entscheidungsgrundlagen und eskalierte Produktentscheidungen (AK4, Issue #586)

Stand: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`.
Dieses Dokument konsolidiert die codeverifizierten Fakten, die Optionsbewertung und das implementierte Verhalten, damit die offenen Produktentscheidungen nachgeholt werden können, ohne die Analyse zu wiederholen. Detailnachweise: `docs/features/projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf/inventory/token-fakten-ak4.md`.

## In Schritt 3 implementiert (entscheidungsunabhängig, unter allen Optionen gültig)

1. **Ehrliche Aktivierung (AK1):** Das Aktivierungs-Gate der smarten Orchestrierung führt einen seitenefektfreien Probe-Abruf der Pending-Schnittstelle mit deklarierter Art `SmartOrchestration` durch (`SmartOrchestrationPullProbe`). Scheitert die Probe permanent (400/401/403) oder ist die Verbindung nicht konfiguriert, wird die Aktivierung mit konkreter Ursache und Handlungsanleitung verweigert; bei transienter Unerreichbarkeit wird ehrlich verweigert („Nachweis derzeit nicht möglich — später erneut versuchen"). Es gibt kein „erfolgreich aktiviert" ohne nachgewiesene Abholfähigkeit mehr — die #586-Aktivierungslücke ist geschlossen.
2. **Zuverlässige Laufzeitdiagnose (AK2):** Der smarte Pull-Dienst klassifiziert Fehler zentral (`ScmWorkOrderPullErrorClassification`): permanent (HTTP 400/401/403 — heilt nicht durch Wiederholung) vs. transient (Netzwerk, Timeout, 5xx). Permanente Ablehnungen erzeugen eine stehen bleibende Meldung mit der konkreten serverseitigen Ursache (z. B. consumerKind-Konflikt, ungültiges/widerrufenes Token) und einer Handlungsanleitung; transiente Störungen melden ehrlich „nicht erreichbar" und heilen sichtbar bei Erfolg.
3. **Eskalation statt Minuten-Hammering (AK3):** Nach permanenter Ablehnung werden Server-Aufrufe exponentiell ausgesetzt (2 → 4 → 8 → 16 → 32 → 60 min, gekappt). Erfolg setzt die Eskalation vollständig zurück; ein App-Neustart beginnt von vorn (gewollt — sofortige Re-Diagnose nach möglicher Konfigurationskorrektur).
4. **Koexistenz-Nachweis (AK5, entscheidungsunabhängiger Teil):** Tests belegen server- und clientseitig, dass ein einzelnes Smart-registriertes Token gleichzeitig den klassischen Snapshot-Push (SignalR-Hub ist consumer-art-agnostisch) und den smarten Pull bedient (`SmartTokenCoexistenceTests` serverseitig, `SmartTokenCoexistenceClientTests` clientseitig). Die ursprüngliche #586-Falle ist damit **technisch** geschlossen, sobald das Token korrekt registriert ist.
5. **Handlungsanleitung (manueller Pfad, unter allen Optionen gültig):** Token in der Server-Administration als „Smarte Orchestrierung" registrieren — seit Schritt 2 nachträglich ohne Token-Neuwert umstellbar (`/admin/tokens/{id}/consumer-kind`) — oder neuen Token dieser Art erstellen und in den Einstellungen hinterlegen.

## Codeverifizierte Fakten (Kurzfassung)

- **Fakt 1:** Der Snapshot-Push ist consumer-art-agnostisch — ein Smart-Token bedient die Remote-Überwachungs-Webseite vollständig weiter.
- **Fakt 2:** Ein einzelnes Token kann niemals beide Pull-Pfade bedienen (fail-closed-Symmetrie). Umhängen auf Smart bricht den klassischen Pull bei Rückkehr in den Classic-Modus.
- **Fakt 3:** Der Client kennt genau eine Relay-Token-Credential-Stelle, die Push und beide Pull-Pfade gemeinsam nutzen — eine Zwei-Token-Konfiguration wäre Neuentwicklung (Credential-Stelle, Einstellungs-UI, Auflösungslogik).
- **Fakt 4:** Die Consumer-Art eines Tokens ist seit Schritt 2 nachträglich änderbar — Heilung von Bestandsinstallationen ohne Token-Neuwert möglich.
- **Fakt 5:** Es gibt keine maschinelle Token-Provisionierungs-API; Selbstprovisionierung erforderte eine Serveränderung (außerhalb Schritt 3) plus Admin-Zugang auf Anwender-Maschinen.
- **Fakt 6:** Der serverseitige Fanout erzeugt nur Aufträge für Consumer-Arten, zu denen aktive Tokens existieren — reiner Smart-Token-Betrieb erzeugt keine Classic-Aufträge mehr.

## Eskalierte Produktentscheidungen (offen, Anwenderentscheidung erforderlich)

### Entscheidung 1+2 — Token-Doppelnutzung / Koexistenz der Pull-Arten

| Option | Beschreibung | Vorteile | Nachteile/Risiken |
|--------|--------------|----------|-------------------|
| **1 — Ein Token, Umhängen auf Smart** | Bestands-Token in der Server-Administration auf `SmartOrchestration` umstellen; Push läuft weiter, Smart-Pull funktioniert | Einfachster Pfad; **keine Client-Entwicklung**; Heilung ohne Token-Neuwert; mit dem jetzigen Stand sofort nutzbar | Rückweg in den klassischen Modus bricht den klassischen Pull (Fail-closed-Symmetrie, Fakt 2) — allerdings wird der Bruch jetzt dank AK2/AK3 ehrlich und eskaliert diagnostiziert statt still; keine echte Koexistenz beider Pull-Arten; Classic-Fanout entfällt (Fakt 6) |
| **2 — Zwei Tokens (Classic + Smart)** | Classic-Token für Push + klassischen Pull; zusätzliches Smart-Token nur für den Orchestrierungs-Pull; Client um zweite Credential-Stelle + UI erweitern | Saubere Vertrauenstrennung; beide Modi jederzeit verlustfrei wechselbar; beide Fanout-Arten aktiv | Größter Client-Umfang; zwei Tokens einrichten/verstehen |
| **3 — Zwei Tokens mit Ein-Token-Fallback** | Wie 2, aber ohne Smart-Token nutzt der Client das Haupttoken und meldet die Konstellation ehrlich | Migrationsschonend | Komplexere Auflösungslogik; Fehlkonfigurationen schwerer erklärbar |

### Entscheidung 3 — Provisionierung

- **Manuell (implementiert):** Server-Administration als verbindlicher Einrichtungspfad — jetzt vollständig nutzbar, in den Fehlermeldungen beschrieben.
- **Selbstprovisionierung per Admin-API:** erfordert Serveränderung und sichere Admin-Credential-Verteilung auf Anwender-Maschinen; nach Schritt-2-Entscheidung E1 sind Maschinentokens bewusst eng begrenzt — Sicherheitsabwägung nötig.

### Entscheidung 4 — Bestandsinstallationen

- **Implementiert:** Funktionslose Bestandsinstallationen werden durch die Laufzeitdiagnose (AK2/AK3) automatisch erfasst — permanente Ablehnung mit Ursache und Handlungsanleitung, ohne Update-Zusatz.
- **Offene Frage:** Genügt das, oder ist eine einmalige proaktive Migrationsführung beim Update gewünscht (z. B. geführter Hinweisdialog)?

## Empfehlung des Umsetzungsstands (unverbindlich, zur Anwenderentscheidung)

Der implementierte Kern macht **Option 1** ohne weitere Entwicklung sofort sicher nutzbar: Der einzige verbleibende Nachteil (klassischer Pull bricht bei Rückkehr in den Classic-Modus mit einem Smart-Token) wird durch die neue Laufzeitdiagnose ehrlich, konkret und handlungsleitend gemeldet statt still zu scheitern — und die Umstellung der Token-Art ist in beiden Richtungen ohne Token-Neuwert möglich. Option 2/3 ist nur dann nötig, wenn der parallele Dauerbetrieb beider Pull-Arten in ein und derselben Installation ein reales Produktszenario ist.
