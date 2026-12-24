# Korrektur: Master-Schlüssel produktiv zwingend aus der Konfiguration

## Nutzerentscheidung (verbindlich)

- Produktiv ist der Master-Schlüssel des `ProtectedSecretStorage` zwingend über
  `SecretStorage:MasterKey` aus der Konfiguration (außerhalb der Datenablage) zu
  beziehen.
- Der lokale `master.key`-Fallback ist nur noch im Entwicklungsmodus
  (ASP.NET Core Environment `Development`) zulässig.

## Umsetzung

- `ProtectedSecretStorage` erhält den neuen Konstruktorparameter
  `allowMasterKeyFileFallback` (Default `false`). Ohne konfigurierten Schlüssel
  und ohne erlaubten Fallback wirft der Konstruktor eine
  `InvalidOperationException` mit klarer Fehlermeldung (Benennung von
  `SecretStorage:MasterKey` bzw. `SecretStorage__MasterKey`).
- **Fail-fast-Design:** Der Fehler wird bereits im Konstruktor ausgelöst — da
  `Program.cs` den Speicher beim Registrieren als Singleton eager erzeugt,
  scheitert damit der Serverstart selbst (nicht erst der erste Secret-Zugriff).
  Das ist das robustere Design: Eine Fehlkonfiguration wird sofort beim
  Deployment/Start sichtbar statt erst zur Laufzeit beim ersten Zugriff auf eine
  GitHub-App-Anbindung, und es kann niemals eine inkonsistente Schlüsseldatei in
  einer Produktivumgebung entstehen.
- `Program.cs` übergibt `builder.Environment.IsDevelopment()`; nur dort ist der
  Fallback erlaubt. Eine vorhandene `master.key` wird produktiv auch dann nicht
  verwendet, wenn sie noch existiert.
- Formatgleichheit bleibt bestehen: Beide Wege verwenden denselben
  Base64-kodierten 32-Byte-Wert mit unveränderter AES-256-GCM-Krypto — ein
  Wert aus einer Entwicklungs-`master.key` kann 1:1 in die Konfiguration
  übernommen werden (durch Tests abgesichert).
- `StatusWebApplicationFactory` (Tests laufen bewusst in der
  Production-Umgebung) konfiguriert nun einen festen Testschlüssel über
  `SecretStorage:MasterKey` — das prüft gleichzeitig den verbindlichen
  Produktivweg.

## Tests

`ProtectedSecretStorageTests` erweitert/angepasst:

- Fallback im Entwicklungsmodus erzeugt und nutzt `master.key` weiterhin.
- Ohne Schlüssel und ohne Fallback scheitert der Konstruktor klar
  (`InvalidOperationException`), auch bei vorhandener `master.key`.
- Konfigurierter Schlüssel funktioniert ohne Fallback und legt keine
  Schlüsseldatei an (inkl. Neustart-Simulation).
- Konfigurierter Schlüssel und `master.key` sind austauschbar (Formatgleichheit).

Ergebnis: 204/204 Server-Tests bestanden
(`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests`).

## Dokumentation

Angepasst: `server/README.md`, `docs/help/status-webseite/installation.md`,
`troubleshooting.md`, `architektur.md`, `ablauf-technisch.md`, `datenmodell.md`
sowie `docs/RELEASE_NOTES.md` (Hinweis vor dem Update).
