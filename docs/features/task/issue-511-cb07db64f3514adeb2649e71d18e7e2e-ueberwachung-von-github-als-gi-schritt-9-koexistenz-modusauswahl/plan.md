# Umsetzungsplan – Schritt 9: Koexistenz, Deduplizierung und Modusauswahl

## Scope-Klärung

- **Verarbeitungseinheit:** Der generische Ereigniskern der Softwareschmiede (persistente `ScmIncomingEvent`-Pipeline). Kein zweiter Verarbeitungsweg.
- **Auslösende Ereignisse:** Beobachtungen aus beiden Eingangswegen (GitHub-App-Weg über Arbeitsaufträge; bisheriger Pull-/Inbox-Abruf) sowie die Nutzerwahl des Beobachtungsmodus in den Einstellungen.
- **Erwartete Wirkung:** Dasselbe fachliche Ereignis erzeugt genau eine Bearbeitung; im GitHub-App-Modus wird der Pull-Abruf für GitHub abgeschaltet, sobald die Einrichtung bestätigt ist.
- **Scope-Ausschlüsse:**
  - Die Keyword-basierte Auslösung (Trigger-/Verzögerungs-Keyword-Validierung im Kern) bleibt unverändert — explizites Nicht-Ziel der Anforderung (bestätigt durch Anforderungstext selbst).
  - Der GitHub-App-Weg existiert nur für GitHub (`github.com`); andere Provider (BitBucket) und GHES-Hosts werden vom Modus nicht erfasst — ihr Pull-Abruf bleibt in beiden Modi unverändert aktiv. Begründung: Die GitHub-App-Anbindung des StatusServers ist github.com-spezifisch (harter Host im Transformer); die Anforderung spricht ausschließlich von GitHub. Status: **bestätigt** (konservative, anforderungsnahe Annahme; 2026-06-14).
  - Eine automatische Modus-Umschaltung ohne Nutzerwahl entfällt: Der Nutzer wählt den Modus explizit; die Einrichtungsbestätigung ist zusätzliche Schutzbedingung, kein Auto-Switch. Status: **bestätigt** (direkte Lesart der Anforderung; 2026-06-14).

## Führungsregel (verbindlich, zu dokumentieren)

Der Ereigniskern ist die Führungsinstanz. Beobachtungen beider Eingangswege werden ausschließlich über ihre konsistente Ereignisidentifikation (`EventKey` aus Provider/Host/Repository-Node-ID/Referenz/Inhalts-Node-ID/Revision/BodyHash) dedupliziert; die zuerst eintreffende Beobachtung gewinnt, die spätere wird verworfen. Es gibt keinen fachlich führenden Eingangsweg. Die Konsistenz der Schlüssel ist dadurch gegeben, dass beide Erzeuger (serverseitiger Webhook-Transformer, pluginseitiger Pull-Leser) dasselbe Wertobjekt `ScmEventObservation` mit identischen schlüsseltragenden Feldern befüllen (GitHub-Node-IDs sind kanalübergreifend stabil; nur Erstellungsereignisse im Umfang, `Revision == CreatedAt`; `BodyHash` = SHA-256 über denselben bei GitHub gespeicherten Text). **Zeilenenden-Entscheidung:** Keine Normalisierung — beide Wege lesen denselben bei GitHub gespeicherten Text und lassen ihn durch dieselbe Hash-Funktion laufen; GitHub serialisiert den gespeicherten Datensatz auf beiden Kanälen identisch. Dokumentiert in `docs/help/status-webseite/ablauf-technisch.md`.

## Umsetzungsschritte

### 1. Modus-Einstellung (Persistenz)

- Neuer Enum `ScmObservationMode { InboxPull = 0, GitHubApp = 1 }` in `src/Softwareschmiede/Domain/Enums/ScmObservationMode.cs`. Standard: `InboxPull` (bestehendes Verhalten, rückwärtskompatibel).
- `AppSettingService`: Schlüssel `scm.observation.mode` (`ScmObservationModeKey`), `GetScmObservationModeAsync`/`SetScmObservationModeAsync` exakt nach dem `ScmAccountMode`-Muster (numerisch, ungültige Werte fallen auf Standard zurück).

### 2. Wirksamkeitsprüfung (Laufzeit)

- Neuer Dienst `ScmObservationModeService` (scoped, `src/Softwareschmiede/Application/Services/`): `IsInboxPullReplacedAsync(string pluginPrefix, CancellationToken)` → `true` nur wenn (a) Modus = `GitHubApp`, (b) `pluginPrefix` der GitHub-Provider ist (`Softwareschmiede.GitHub`, ordinal-ignore-case — dieselbe Konstante wie im serverseitigen Transformer), (c) die Einrichtung über `IGitHubAppAdminService.GetStatusAsync` bestätigt vollständig ist (`IsComplete`). Jeder Fehler/nicht abfragbare Zustand → `false` (konservative Richtung: Pull bleibt aktiv, nichts geht verloren — erfüllt Akzeptanzkriterium 4 auch bei Serverausfall, weil der Pull sich dann automatisch reaktiviert).
- `ScmEventMonitoringService.RunOnceAsync`: in der Plugin-Schleife bei `IsInboxPullReplacedAsync(plugin.PluginPrefix)` das GitHub-Plugin protokolliert überspringen — damit ruhen alle drei Beobachtungswege (verknüpft, Enumeration, Inbox) für GitHub; andere Provider laufen unverändert. Die Prüfung erfolgt je Zyklus live (kein Cache): Der Status-Endpunkt ist ein lokaler/naher Serveraufruf gegenüber ohnehin dutzenden GitHub-Calls je Zyklus; die Live-Prüfung garantiert die automatische Wiederaktivierung des Pulls bei Serververlust bzw. entzogener Einrichtung.

### 3. Modusauswahl in den Einstellungen (UI)

- `ScmObservationModeOption`/`ScmObservationModeText` nach dem `ScmAccountModeOption`-Muster. Laienverständliche Labels:
  - `InboxPull`: „Bisheriger Abruf (diese App fragt GitHub regelmäßig ab)"
  - `GitHubApp`: „GitHub-App (GitHub meldet neue Ereignisse sofort)"
- `SettingsViewModel`: `ObservationModeOptions`, `SelectedObservationMode`, Laden in `LoadAsync`, Speichern in `SaveAsync` (Validierung wie bei den übrigen Modusauswahlen). Neuer abhängiger Hinweistext `ObservationModeHintText` + Sichtbarkeitssteuerung:
  - Modus `GitHubApp` + Einrichtung bestätigt → „Die GitHub-App ist vollständig eingerichtet. Der regelmäßige Abruf ist für GitHub abgeschaltet; andere Anbieter (z. B. BitBucket) werden weiterhin abgefragt."
  - Modus `GitHubApp` + nicht bestätigt/nicht abfragbar → warnend: „Die GitHub-App-Einrichtung ist noch nicht bestätigt. Der bisherige Abruf bleibt aktiv, bis die Einrichtung vollständig ist — richten Sie die GitHub-App über „GitHub-App einrichten…" ein." (erfüllt Akzeptanzkriterium 3, Hinweis auf fehlende Einrichtung)
  - Modus `InboxPull` → neutral: „Diese App fragt GitHub und andere Anbieter regelmäßig ab. Ereignisse, die zusätzlich über eine GitHub-App eintreffen, werden automatisch nur einmal bearbeitet."
- `SettingsView.xaml`: Auswahl-ComboBox (`AutomationProperties.Name="ScmObservationMode"`) samt erklärendem Hinweistext (`AutomationProperties.Name="ScmObservationModeHint"`) im Abschnitt „GitHub-App-Einrichtung" des Remote-Übersicht-Expanders — unmittelbar bei der Einrichtung, von der die Wirksamkeit abhängt. Hinweistext ist immer sichtbar (erklärt den gewählten Zustand), warnt farblich im unbestätigten Zustand.

### 4. End-to-end-Dedup-Nachweis und Schlüsselkonsistenz (Tests)

Neue Testdatei `src/Softwareschmiede.Tests/Application/Services/ScmEventStoreCoexistenceTests.cs` (Testklassen-Struktur beachten: eine Produktivklasse je Testdatei, benannt nach Szenario):

- **Schlüsselkonsistenz:** Dieselbe fachliche Beobachtung, einmal wie der serverseitige Transformer konstruiert (Felder exakt wie `GitHubWebhookEventTransformer`: Host `github.com`, RepositoryId = Node-ID, `LastEditedAt = null`) und einmal wie der Pull-Pfad (`lastEditedAt = null` bei Erstellung) → identischer `EventKey`. Zusätzlich: CRLF/LF-Dokumentationstest ist bewusst kein Normalisierungstest — stattdessen wird in einem Kommentar/test die getroffene Entscheidung festgehalten. (Reine Konstruktion identischer Eingaben → identischer Schlüssel.)
- **„Zuerst gewinnt", beide Reihenfolgen:** Push-Aufnahme (`AcceptPushedObservationAsync`) gefolgt von Pull-Aufnahme (`AcceptBatchAsync`) derselben fachlichen Beobachtung → genau ein `ScmIncomingEvent` mit dem EventKey, kein zweites, die zweite Aufnahme erzeugt kein neues Ereignis. Und umgekehrt (Pull zuerst, Push danach). Beobachtung mit auslösender Erwähnung/eingetragenem Trigger, damit sie nicht validierungsseitig verworfen wird (Aufgabe/WorkItem-Zuordnung wie in `ScmEventStoreTests` aufsetzen).
- **Verschiedene fachliche Ereignisse** (andere Kommentar-Node-ID) erzeugen weiterhin zwei Ereignisse (kein falsches Dedup).

### 5. Tests der Moduslogik

- `AppSettingServiceTests_ScmMonitoring` erweitern: Roundtrip `Get/SetScmObservationModeAsync`, Default `InboxPull` bei fehlendem/ungültigem Wert.
- Neue `ScmObservationModeServiceTests` (mit Fake-/Mock-`IGitHubAppAdminService` nach vorhandenem Muster in `GitHubAppAdminServiceTests`): Modus `InboxPull` → nie ersetzt; Modus `GitHubApp` + `IsComplete` → ersetzt für `Softwareschmiede.GitHub`; nicht-GitHub-Prefix → nie; nicht vollständig/abfragbar/Fehler → nicht ersetzt.
- Monitoring-Gating: Bestehende Testzugänge prüfen; falls `ScmEventMonitoringService` keine unit-testbare Schnittstelle hat, wird die Gating-Entscheidung über `ScmObservationModeServiceTests` plus einem gezielten Test des Schleifen-Skips abgesichert (sofern mit vertretbarem Aufwand mockbar; sonst ist der E2E/Pfad über den Service-Unit-Test der Moduslogik der Nachweis und die Integration bleibt dedup-abgesichert).

### 6. E2E-Test (FlaUI, konsolidiert)

Erweiterung der Einstellungs-E2E um **eine** konsolidierte Testmethode (in `E2E_RemoteStatusSettings.cs` bzw. bestehender Settings-E2E-Struktur): Öffnet die Einstellungen einmal und prüft in derselben laufenden Instanz: (a) Modusauswahl ist sichtbar mit Standard „Bisheriger Abruf", (b) Hinweistext erklärt den Zustand laienverständlich, (c) Umschalten auf „GitHub-App" zeigt wegen fehlender Server-Einrichtung den warnenden Hinweis, dass der Abruf aktiv bleibt, (d) Speichern + Neuöffnen beweist Persistenz der Auswahl, (e) Rückschalten auf den Ursprungszustand. Geometrische Assertion: Hinweistext innerhalb der Dialoggrenzen (BoundingBox).

### 7. Dokumentation

- `docs/help/status-webseite/ablauf-technisch.md` (oder passende benachbarte Hilfedatei): Übergangs-/Führungsregel („zuerst gewinnt", Ereigniskern-Dedup, konsistente Ereignisidentifikation, Zeilenenden-Entscheidung) sowie die Modusauswahl und ihre Wirksamkeitsbedingung.
- Nutzerdokumentation der Einstellung im Hilfebereich der Einstellungen (laienverständlich).
- `docs/RELEASE_NOTES.md` ergänzen; `README.md` nur bei Bedarf (voraussichtlich keine Änderung nötig — Feature ist einstellungsintern; wird geprüft).

## Akzeptanzszenarien (prüfbar)

1. **Happy Path Koexistenz:** Ein Issue-Kommentar mit Erwähnung wird zeitgleich über beide Wege beobachtet (Push zuerst) → genau ein Ereignis im Kern, genau eine Zustellung/Bearbeitung; Reihenfolge umgedreht ebenso. (Test in Schritt 4)
2. **Modusumschaltung bestätigt:** Nutzer richtet die GitHub-App vollständig ein (Status-Endpunkt `IsComplete`), wählt „GitHub-App" → nach Speichern überspringt der Monitor das GitHub-Plugin; im Server-auftragslosen Zustand bleibt alles unverändert. (Unit-Test Moduslogik + Integration)
3. **Modusumschaltung unbestätigt:** Nutzer wählt „GitHub-App" ohne vollständige Einrichtung → Hinweis in den Einstellungen; der Pull-Abruf bleibt aktiv (keine Ereignisse gehen verloren). (Unit-Test Moduslogik + E2E-Hinweistext)
4. **Serverausfall im GitHub-App-Modus:** Status-Endpunkt nicht erreichbar → Pull reaktiviert sich automatisch (konservative Richtung). (Unit-Test)
5. **Keyword-Auslösung unverändert:** Trigger-/Verzögerungs-Validierung läuft in beiden Modi durch dieselbe `ScmEventValidationService`-Prüfung — keine Änderung am Codepfad; bestehende Validierungstests bleiben grün.
6. **Persistenz:** Auswahl überlebt Speichern/Schließen/Öffnen der Einstellungen. (E2E)

## Offene Punkte

Keine.
