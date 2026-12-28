# Mini-Abnahme Schritt 0b — Nutzdaten-Werkzeuge am produktiven Server

Datum: 2026-12-28 · Ausführender: Agent · Gegenstand: produktiver Export → lokaler Replay → Identitätsvergleich, wiederholt

## Ergebnis in einem Satz

Der produktive Export–Replay–Vergleich ist **bestanden, ohne eine einzige unerklärte Abweichung**: 1407/1407 Deliveries byte-identisch (SHA-256), 529/531 produktive Ereignisidentitäten exakt reproduziert, und beide Ausnahmen sowie alle mengenmäßigen Differenzen sind vollständig erklärt und nachgewiesen.

## Bewiesene Glieder, einzeln und getrennt

| Glied | Nachweis | Ergebnis |
|---|---|---|
| Export-Endpunkt produktiv erreichbar + Admin-Token gültig | HTTP 200 mit Token, 401 ohne/falschem | ✓ |
| Export-Vollständigkeit | Keyset-Paginierung, 8 Seiten Deliveries, 4 Seiten Work-Orders | 1407 Belege, 34 MB, 0 trunkiert |
| Byte-Treue der Rohpayloads | SHA-256-Vergleich je DeliveryId, Export vs. Replay-Instanz | **1407:1407, null Mismatch, null fehlend** |
| Transformations-Treue | EventKey-Mengenvergleich Produktion vs. Replay | 529/531 exakt; Ausnahmen siehe unten |
| Wiederholbarkeit Export | inkrementeller Zweitlauf über `_state.json`-Fortsetzungsmarke | 0 Dubletten, korrekt fortgesetzt |
| V2-Fanout produktiv | Testkommentar Sample-Calculator → Work-Order in 2,7 s; EventKey stimmt mit GitHub-API-Wahrheit (Node-ID, Zeitstempel, Body) überein | ✓ |

## Abweichungsinventar — vollständig erklärt, kein offener Rest

Der Vergleich erzeugte drei sichtbare Differenzen. Alle drei sind untersucht und erwiesenermaßen kein Replay-Defekt:

**1. Zwei fehlende EventKeys lokal (`issue_comment.created`, Issues #675/#676, 7.12.).**
Ursache nachgewiesen: Diese Orders haben im produktiven Normalformat `deliveryId: null` — sie stammen nicht aus einer Webhook-Zustellung, sondern aus der serverseitigen **Reconciliation** (Synthese aus GitHub-API-Wahrheit, Order-Erstellung 22:49 bei Kommentarzeit 17:00). Die Node-IDs kommen in keiner einzigen exportierten Rohpayload vor. Der Replay adressiert per Konstruktion nur den Webhook-Pfad; Reconciliation-Orders liegen außerhalb seiner Eingabedomäne. **Kein Defekt — Domänenlogik.** Konsequenz für den künftigen Wahrheitsabgleich: Der Abgleich muss den Auftragsursprung (Webhook vs. Reconciliation) als Dimension führen, sonst erzeugt er genau diese Scheinbefunde.

**2. 161 „zusätzliche" Alt-Format-Keys lokal.**
Ursache nachgewiesen: Produktiv fächern State-Events (`issues.closed`, `issues.assigned`, `pull_request.closed` u. a.) erst **seit dem 19.12.** in Work-Orders — die Zeitreihe der produktiven Orders zeigt keinen einzigen State-Event-Auftrag vor diesem Datum. Die lokale Instanz transformiert mit dem aktuellen Transformer die gesamte 30-Tage-Historie einheitlich und erzeugt daher State-Event-Keys auch für die Zeit vor dem produktiven Wirksamwerden. **Kein Defekt — produktive Transformer-Evolution, im Export eingefroren.** Das ist genau das Produktionsparitäts-Delta, das die Prozess-Erkenntnisse beschreiben: Der Export bildet die Historie der damals jeweils laufenden Software ab, der Replay die aktuelle Software.

**3. Format-Dualität der EventKeys (`softwareschmiede.github/…` vs. `github/issue/…`).**
Kein Fehler, sondern Design: Content-Ereignisse (Kommentare, Eröffnungen) erhalten das neue inhaltsbasierte Format, State-Events das zustandsbasierte `CreateStateEventKey`-Format — in Produktion wie lokal identisch ereignistyp-abhängig.

## Nebenbefund (behoben)

`start-local-statusserver.ps1` nutzte `RandomNumberGenerator.Fill` — existiert nicht im .NET Framework der Windows PowerShell 5.1; der damalige Selbsttest lief unbemerkt unter pwsh 7. Produktiv schlug der Instanz-Start fehl. Fix auf `Create().GetBytes()` (beide Welten), verifiziert durch erfolgreichen 5.1-Lauf, Commit `05db1eca`. Ein Lehrstück Produktionsparität: Die Verifikationsumgebung des Selbsttests wich still von der Zielumgebung ab.

## Verbleibende ehrliche Lücken

- Die Replay-**Idempotenz** (Zweit-Replay desselben Exports in dieselbe Instanz muss dublettenfrei absorbiert werden) ist code-seitig durch die Dedupe-Grenzen begründet, aber noch nicht empirisch ausgeführt — sie wird Teil der Wahrheitsabgleich-Routine der Schicht (a), die diesen Abgleich ohnehin automatisiert.
- Der Export umfasst exakt die 30-Tage-Retention der Produktion; ältere Wahrheit ist nicht mehr abrufbar (erwartet und akzeptiert).
