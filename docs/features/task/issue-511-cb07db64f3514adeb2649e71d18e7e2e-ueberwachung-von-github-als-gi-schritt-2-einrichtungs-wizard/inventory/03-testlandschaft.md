# Testlandschaft

Stable Lane: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`. Servertests liegen unter `server/Softwareschmiede.StatusServer.Tests`. FlaUI-E2E wird in den bestehenden Remote-Status-E2E konsolidiert erweitert. Zusätzlich werden Client-Unit-Tests und ein echter HTTP-Integrationstest des Produktivclients gegen die TestServer-Instanz der StatusServer-API angestrebt.
