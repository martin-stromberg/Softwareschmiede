# Lizenzprüfung der Abhängigkeiten

Stand: 2026-12-26

## Ergebnis

Keine neue oder geänderte externe Abhängigkeit.

## Prüfumfang

- Die Implementierung verwendet ausschließlich vorhandene Projekttechnik: BCL
  (`System.Runtime.InteropServices`, `System.IO`, `System.Environment`),
  die bestehende Orchestrierungs-/Resolver-Infrastruktur sowie xUnit und FlaUI in den Tests.
- Selbst ausgeführter Nachweis: `git diff --name-only` und `git ls-files --others --exclude-standard`,
  jeweils gefiltert auf `*.csproj`, `*.props`, `*.targets`, `packages.lock.json` — **kein Treffer**
  (grep-Exitcode 1 in beiden Fällen, Stand 2026-12-26).
- Es wurde kein NuGet-Paket hinzugefügt, entfernt oder versionsseitig angehoben.
- Die neuen Quell- und Testdateien (`OrchestrationUserEnvironmentInspector.cs`,
  `OrchestrationErrorEscalationPolicy.cs` und die zugehörigen Testdateien) sind projekteigener
  Quellcode unter der bestehenden Repository-Lizenz.
- Die Registry-Leseweise erfolgt ausschließlich über die BCL
  (`Environment.GetEnvironmentVariable(..., EnvironmentVariableTarget.User)`); es kommt kein
  neuer externer Registry-/Interop-Bibliotheksbezug hinzu.

Damit entstehen keine neuen Lizenzpflichten, Copyleft-Fragen oder Transitive-Dependency-Risiken.
Eine erneute vollständige Lizenzinventur ist für diesen Schritt nicht erforderlich.
