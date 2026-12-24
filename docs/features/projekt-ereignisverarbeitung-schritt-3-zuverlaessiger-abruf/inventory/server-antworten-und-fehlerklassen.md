# Serverseitige Ablehnungssemantik der Pull-Endpunkte (Stand nach Schritt 2)

Verifiziert gegen `server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs` und `server/Softwareschmiede.StatusServer/Security/RelayTokenValidator.cs` am 2026-12-22.

## Endpunkte und Ablehnungsfälle

Alle vier Pull-Endpunkte (`GET /pending`, `POST /{id}/claims`, `POST /{id}/claims/release`, `POST /{id}/completion`) folgen derselben Validierungskette:

| Fall | HTTP-Status | Antwort | Klasse |
|------|-------------|---------|--------|
| Token ungültig, widerrufen oder fehlend | **401 Unauthorized** | leer/`Results.Unauthorized()` (`ValidateTokenAsync` → `null`, Zeile ~60/97 u. a.) | **permanent** — heilt erst nach Token-Korrektur |
| Consumer-Art-Deklaration ≠ registrierte Token-Art | **400 BadRequest** | `{ error: "consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens." }` bzw. bei Smart-Token: `"consumerKind muss für dieses Token explizit SmartOrchestration sein."` (`TryValidateConsumerDeclaration`, Zeilen 170-188) | **permanent** — die ursprüngliche #586-Falle |
| `consumerKind` unbekannt/ungültig | **400 BadRequest** | `{ error: "consumerKind ist unbekannt." }` | permanent (Client-Fehler, produktiv nicht erreichbar) |
| Ungültige InstanceId/LeaseDuration | **400 BadRequest** | `{ error: … }` | permanent (Client-Fehler) |
| Auftrag nicht vorhanden / fremde Consumer-Art | **404 NotFound** | Vertragsantwort mit `not-found` | einzelauftragsbezogen, kein Verbindungsfehler (bereits separat behandelt) |
| Claim/Release/Completion im Multi-Instanz-Verliererfall | **409 Conflict** | Vertragsantwort (`allowConflict: true` im Client) | Normalfall, keine Ausnahme |
| Server-interner Fehler, Wartung, Neustart | **5xx** | nicht vertragsspezifisch | **transient** |
| Netzwerkfehler, DNS, Verbindungsabbruch, Timeout | keine Antwort | `HttpRequestException`/`TaskCanceledException` clientseitig | **transient** |

## Fail-closed-Regeln (Schritt 2, unverändert)

- `TryValidateConsumerDeclaration` (Zeilen 170-188): Die effektive Deklaration defaultet auf `Classic`, wenn der Client keine angibt (`effectiveDeclaration = declaredConsumerKind ?? Classic`, Zeile 178). Deklaration ≠ Token-Art → 400 fail-closed.
- Die Token-Consumer-Art ist serverseitig authoritative (`RelayTokenIdentity`, `RelayTokenValidator.cs`): Sie stammt aus der persistenten Token-Registrierung und kann clientseitig nicht überschrieben werden.
- `GET /pending` listet ausschließlich Aufträge der **Token-eigenen** Consumer-Art (`identity.ConsumerKind`, Zeile 43) — ein Smart-Token sieht nur Smart-Aufträge, ein Classic-Token nur Classic-Aufträge.

## Konsequenz für die clientseitige Klassifizierung

- **Permanent:** HTTP 400 und 401 (und 403, defensiv). Diese Fälle heilen niemals durch schnelle Wiederholung — nur durch eine Konfigurations-/Token-Korrektur. Sie dürfen nicht im Minutentakt wiederholt werden.
- **Transient:** `HttpRequestException`, `TaskCanceledException` (ohne eigenen Abbruch), HTTP 5xx und sonstige nichtpermanente Statuscodes. Weiter automatisch wiederholen.
- Der Server-Fehlertext (`error`-Property) wird clientseitig bereits in die Exception-Message übernommen (`ScmWorkOrderPullClient.ReadErrorDetailAsync`, Zeilen 128-145 — liest `error`/`detail`/`title`) und kann damit in den Laufzeitstatus übernommen werden, ohne den Server zu lockern.
