# Token-Fakten zu den AK4-Entscheidungsfragen (Issue #586, offene Punkte)

Codeverifiziert am 2026-12-22 gegen Client (`src/`) und Server nach dem gemergten Schritt 2 (`server/`). Diese Fakten sind die Grundlage der im Abschlussbericht eskalierten Produktentscheidungen.

## Fakt 1: Der Snapshot-Push ist consumer-art-agnostisch

`server/Softwareschmiede.StatusServer/Relay/StatusRelayHub.cs` — `OnConnectedAsync` (Zeilen ~41-63) validiert das Token ausschließlich über `RelayTokenValidator.IsValidAsync` (Gültigkeit, nicht widerrufen). Es gibt **keine** Consumer-Art-Prüfung im Hub — weder beim Verbindungsaufbau noch bei `RegisterInstance`/`PushSnapshot`. `RelayTokenValidator.ValidateAsync` liefert die Art zwar in der `RelayTokenIdentity`, der Hub wertet sie aber nicht aus (grep-Negativbefund: kein `ConsumerKind` in `StatusRelayHub.cs`).

**Konsequenz:** Ein als `SmartOrchestration` registriertes Token bedient den klassischen Remote-Status-Snapshot-Push (und damit die Remote-Überwachungs-Webseite) vollständig und nebenwirkungsfrei weiter. Die zentrale technische Vorbedingung der Token-Doppelnutzung ist erfüllt.

## Fakt 2: Ein einzelnes Token kann niemals beide Pull-Pfade bedienen

Die Pull-Endpunkte erzwingen Token-Art == deklarierte Art fail-closed (`TryValidateConsumerDeclaration`, siehe `server-antworten-und-fehlerklassen.md`). Ein Classic-registriertes Token scheitert am smarten Pull; ein Smart-registriertes Token scheitert am klassischen Pull (`ScmWorkOrderPullService` deklariert implizit/explizit `Classic`). Das betrifft **ausschließlich die Pull-Pfade**, nicht den Push.

**Fail-closed-Symmetrie (Risiko aus den Issue-Kommentaren, bestätigt):** Hängt ein Bestands-Token von Classic auf Smart um und der Anwender wechselt später zurück in den klassischen Modus, wird der klassische Pull mit demselben Token dauerhaft abgelehnt — dieselbe Fehlerklasse wie der Originalbefund, nur spiegelverkehrt. Ohne zweites Token ist der Wechsel der Token-Art ein harter Wechsel der nutzbaren Pull-Art.

## Fakt 3: Die Instanzkonfiguration kennt genau ein Relay-Token

`AppSettingService.RemoteStatusRelayTokenCredentialTarget` (Zeile 190, `"Softwareschmiede:RemoteStatus:RelayToken"`) ist die einzige Credential-Zielstelle für den Relay-Zugang. Sie wird sowohl für den Snapshot-Push (SignalR-Hub-Verbindung) als auch für die Pull-Endpunkte (klassisch wie smart) verwendet. Eine Zwei-Token-Konfiguration (Push-Token + getrenntes Smart-Pull-Token bzw. Classic-Token + Smart-Token) existiert nicht und wäre Neuentwicklung: zusätzliche Credential-Zielstelle, Einstellungs-UI, Verwendung im Pull-Dienst, Diagnose/Migration.

## Fakt 4: Die Consumer-Art ist seit Schritt 2 nachträglich änderbar — ohne Token-Neuwert

`AdminEndpoints.cs` Zeilen 52-53: `GET/POST /admin/tokens/{id}/consumer-kind` mit Bestätigungsseite (`RenderTokenConsumerKindConfirm`, `ChangeConsumerKindAsync`). StatusMessages: `token-consumer-kind-changed` — „die Stream-Zuordnung gilt sofort". Die ursprüngliche Issue-Feststellung „nachträglich nicht änderbar" gilt nicht mehr. Zusätzlich entfällt der stille Classic-Default bei der Token-Neuerstellung (Zeilen 231-248: fehlende/ungültige Art ist jetzt Validierungsfehler).

**Konsequenz für den Migrationspfad:** Eine Bestandsinstallation kann ohne Token-Neuwert und ohne neuen Eintrag in der Instanz geheilt werden — allein durch Umstellen der Consumer-Art des bestehenden Tokens in der Server-Administration. Das ist der denkbar einfachste manuelle Heilungspfad, aber mit der Fail-closed-Symmetrie aus Fakt 2 behaftet.

## Fakt 5: Keine maschinelle Token-Provisionierungs-API für Instanzen

Die Token-Erstellung ist formularbasiert in der interaktiven Admin-Oberfläche (`AdminEndpoints.PostToken`, Cookie-Auth + Antiforgery). Es gibt keinen maschinellen Endpunkt, mit dem eine Instanz sich selbst ein Smart-Token provisionieren könnte. Der einzige maschinelle Admin-Zugang ist das dedizierte MCP-Admin-Maschinentoken des Update-Triggers (Schritt-2-Entscheidung E1) — bewusst **nicht** für Consumer-Tokens und auf Anwender-Maschinen nicht verteilt. Selbstprovisionierung erforderte eine neue Server-API (Serveränderung — außerhalb des Schritt-3-Scopes „clientseitig") plus sichere Hinterlegung eines Admin-Zugangs in der Instanz.

## Fakt 6: Fanout-Kopplung — die serverseitige Ereigniserzeugung folgt den registrierten Token-Arten

`ListEnabledConsumerKindsAsync` (Schritt-2-Entscheidung E3): Eine Consumer-Art gilt nur dann als aktiviert, wenn mindestens ein aktives Token dieser Art existiert (Ausnahme: Null-Token-Notfall-Fallback auf Classic). Konsequenzen:

- Ein reiner Smart-Token-Betrieb erzeugt **keine** Classic-Arbeitsaufträge mehr — die Classic-Nachrüstung entfällt bewusst.
- Installationen, die sowohl klassische Automation (Pull klassisch) als auch smarte Orchestrierung betreiben wollen, brauchen zwingend Tokens **beider** Arten auf dem Server.

## Optionsbewertung (Vorentscheidungsanalyse für die Eskalation)

| Option | Beschreibung | Vorteile | Nachteile/Risiken |
|--------|--------------|----------|-------------------|
| **1 — Ein Token, Umhängen auf Smart** | Bestands-Token in der Server-Administration auf `SmartOrchestration` umstellen; Push läuft weiter (Fakt 1), Smart-Pull funktioniert | Einfachster Pfad; keine Client-Entwicklung; Heilung ohne Token-Neuwert | Rückweg in den klassischen Modus bricht den klassischen Pull (Fakt 2); keine echte Koexistenz beider Pull-Arten; Classic-Fanout entfällt (Fakt 6) |
| **2 — Zwei Tokens (Classic + Smart)** | Classic-Token bleibt für Push + klassischen Pull; zusätzliches Smart-Token nur für den Orchestrierungs-Pull; Client wird um zweite Credential-Zielstelle + UI erweitert | Saubere Vertrauenstrennung; beide Modi jederzeit wechselbar; beide Fanout-Arten aktiv | Größter Client-Umfang (neue Credential-Stelle, Einstellungs-UI, Migration); zwei Tokens einrichten/verstehen |
| **3 — Zwei Tokens, Smart-Token optional mit Fallback auf Ein-Token-Betrieb** | Wie 2, aber der Client nutzt bei fehlendem Smart-Token das Haupttoken (Kompatibilitätspfad) und meldet die Konstellation ehrlich | Migrationsschonend; Bestandsinstallationen ohne Zusatzschritt diagnostizierbar | Komplexere Auflösungslogik; Fehlkonfigurationen schwerer erklärbar |
| **C — Selbstprovisionierung per Admin-API** | Client provisioniert das Smart-Token bei Aktivierung selbst | Kein manueller Serverschritt | Serveränderung (außerhalb Schritt-3-Scope), Admin-Credential-Verteilung auf Anwender-Maschinen, Sicherheitsfragen — nach Schritt-2-E1 bewusst eng begrenzt |

Gemeinsamer, entscheidungsunabhängiger Kern: Der manuelle Pfad (Token in der Server-Administration als Smart registrieren — neuerstellen oder umhängen — und in der Instanz hinterlegen) ist unter **allen** Optionen gültig und kann in den Handlungsanleitungen von AK1/AK2 bereits jetzt beschrieben werden.

## Bestandsinstallationen (Teilfrage 4)

Funktionslose Bestandsinstallationen (bereits aktiviert, Classic-Token) werden durch AK2/AK3 automatisch erfasst: Der Laufzeitstatus meldet die permanente Ablehnung mit konkreter Ursache und Handlungsanleitung — ohne dass eine gesonderte einmalige Diagnose beim Update nötig wäre. Offene Produktfrage bleibt, ob zusätzlich eine einmalige, proaktive Migrationsführung beim Update gewünscht ist (z. B. ein geführter Hinweisdialog) oder die Laufzeitdiagnose genügt.
