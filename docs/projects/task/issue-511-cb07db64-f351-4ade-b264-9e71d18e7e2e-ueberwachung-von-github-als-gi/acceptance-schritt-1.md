# Abnahmeprüfung – Entwicklungsschritt 1

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- [ ] Keine Abweichungen gefunden.

## Hinweise

Dies ist **Runde 2** der Abnahme nach der Master-Key-Korrektur in Commit `7cf07851`
(Nutzerentscheidung aus `klaerungen-schritt-1.md`, Punkt 3: Master-Schlüssel produktiv
zwingend aus Konfiguration, lokaler `master.key`-Fallback nur in Development).
Die Runde-1-Prüfung ist als `acceptance-schritt-1.1.md` im selben Verzeichnis archiviert;
sämtliche dortigen Prüffeststellungen zur Schritt-1-Anforderung (project-plan.md,
Zeilen 33–51) bleiben gültig und wurden durch die Korrektur nicht gebrochen (Nachweis unten).

### Prüfung der Korrekturumsetzung

- **Produktiv zwingend Konfiguration:** `server/Softwareschmiede.StatusServer/Program.cs`
  (Zeilen 82–86) erzeugt den `ProtectedSecretStorage` als Singleton mit
  `builder.Configuration["SecretStorage:MasterKey"]` und
  `allowMasterKeyFileFallback: builder.Environment.IsDevelopment()` — der Fallback ist
  damit ausschließlich in der Development-Umgebung erlaubt.
- **Fail-fast beim Start:** `ProtectedSecretStorage.cs` (Zeilen 242–260) wirft die
  `InvalidOperationException` bereits im Konstruktor (`LoadOrCreateMasterKey`); da der
  Speicher beim Registrieren eager erzeugt wird, scheitert der Serverstart selbst — nicht
  erst der erste Secret-Zugriff. Eine vorhandene `master.key` wird produktiv nicht
  verwendet (die Prüfung auf die Datei erfolgt erst hinter der Fallback-Weiche).
- **Keine Umgehung:** Repositoriumweite Suche ergab genau eine Produktiv-Instanziierung
  (`Program.cs`, Zeile 83); sonstige Vorkommen von `master.key` im Server-Produktivcode
  sind nur der Kommentar in `Program.cs` (Zeile 80) und die Implementierung selbst. Kein
  andernorts implizit erlaubter Fallback.
- **Formatgleichheit:** Konfigurationsschlüssel und Dateischlüssel sind beide
  Base64-kodierte 32-Byte-Werte mit unveränderter AES-256-GCM-Krypto
  (`ProtectedSecretStorage.cs`, Zeilen 283–303) — ein Entwicklungswert ist 1:1 in die
  Konfiguration übernehmbar.
- **Testfabrik prüft den Produktivweg:** `StatusWebApplicationFactory.cs` (Zeilen 46–48)
  läuft in der Production-Umgebung und konfiguriert einen festen Testschlüssel über
  `SecretStorage:MasterKey` — der master.key-Fallback ist dort nicht erlaubt.

### Stichprobe Fehlermeldung (Wortlaut bei fehlendem Schlüssel)

> „Der SecretStorage-Master-Schlüssel ist nicht konfiguriert. Außerhalb der
> Development-Umgebung muss der Schlüssel zwingend über die Konfiguration
> 'SecretStorage:MasterKey' (bzw. die Umgebungsvariable 'SecretStorage__MasterKey')
> als Base64-kodierter 32-Byte-Wert bereitgestellt werden. Der lokale
> master.key-Fallback ist ausschließlich im Entwicklungsmodus zulässig."

Die Meldung benennt verständlich, was zu tun ist: den exakten Konfigurationsschlüssel
sowie die alternative Umgebungsvariable, das geforderte Format (Base64, 32 Byte) und die
einzige Ausnahme (Entwicklungsmodus).

### Prüfnachweise Build und Tests (selbst ausgeführt, synchron)

- `dotnet build Softwareschmiede.slnx` — erfolgreich, 0 Warnungen, 0 Fehler.
- `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` —
  **Bestanden: 204 von 204 Tests** (Fehler: 0, übersprungen: 0), Dauer 6 s. Darunter die
  erweiterten `ProtectedSecretStorageTests` (Fallback nur Development, Konstruktor-Fehler
  ohne Schlüssel auch bei vorhandener master.key, Formatgleichheit, keine Schlüsseldatei
  bei konfiguriertem Schlüssel).
- Die Korrektur hat die bestehende Schritt-1-Erfüllung nicht gebrochen: alle 204
  Server-Tests (inkl. Admin-API-, Auth- und Storage-Tests aus Schritt 1) bestehen weiterhin.
- `Softwareschmiede.App.exe` wurde zu keinem Zeitpunkt beendet.
