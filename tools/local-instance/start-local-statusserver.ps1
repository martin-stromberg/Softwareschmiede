<#
.SYNOPSIS
    Startet eine frische lokale StatusServer-Instanz für die SCM-Simulation (Schritt 0b).

.DESCRIPTION
    Die Instanz läuft mit eigener SQLite-Datenbank, eigenem SecretStorage und eigenem
    Port unter tools/local-instance/localinstance-data/<InstanceName>/ — vollständig
    getrennt von jeder produktiven Installation. Admin-Maschinentoken (McpAdmin:Token)
    und SecretStorage-Master-Schlüssel werden beim ersten Start zufällig erzeugt und
    in instance.json im Datenverzeichnis der Instanz abgelegt (lokale Simulation,
    keine Produktivgeheimnisse).

    Nach dem ersten Start muss die Instanz einmalig mit dem Seed-Helfer versehen werden,
    damit sie Webhooks annimmt (Anbindung + Webhook-Secret):

        python tools/local-instance/local_instance_seed.py `
            --base-url http://127.0.0.1:<Port> `
            --database <Datenverzeichnis>/statusserver.db `
            --output <Datenverzeichnis>/seed.json `
            --with-installation-fixture tools/fixtures/01_installation_created.json

.PARAMETER Port
    Der lokale HTTP-Port der Instanz (Standard 5080).

.PARAMETER InstanceName
    Name der Instanz — bestimmt das Datenverzeichnis (Standard "default").

.PARAMETER Foreground
    Startet den Server im Vordergrund des aktuellen Konsolenfensters statt als
    Hintergrundprozess mit Logdateien.
#>
[CmdletBinding()]
param(
    [int]$Port = 5080,
    [string]$InstanceName = "default",
    [switch]$Foreground
)

$ErrorActionPreference = "Stop"

# Repo-Wurzel: dieses Skript liegt in tools/local-instance/.
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$serverDll = Join-Path $repoRoot "server\Softwareschmiede.StatusServer\bin\Debug\net11.0\Softwareschmiede.StatusServer.dll"
if (-not (Test-Path $serverDll)) {
    throw "Server-Build nicht gefunden: $serverDll — bitte zuerst 'dotnet build server/Softwareschmiede.StatusServer' ausfuehren."
}

$dataDir = Join-Path $PSScriptRoot ("localinstance-data\" + $InstanceName)
$secretsDir = Join-Path $dataDir "secrets"
New-Item -ItemType Directory -Force -Path $dataDir, $secretsDir | Out-Null

$instanceFile = Join-Path $dataDir "instance.json"
if (Test-Path $instanceFile) {
    # Wiederholter Start: bestehende Zugangsdaten wiederverwenden, damit Export-
    # und Replay-Werkzeuge unverändert weiterarbeiten.
    $instance = Get-Content $instanceFile -Raw | ConvertFrom-Json
    $adminToken = $instance.adminToken
    $masterKey = $instance.masterKey
} else {
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $tokenBytes = New-Object byte[] 32
    $rng.GetBytes($tokenBytes)
    $adminToken = [Convert]::ToBase64String($tokenBytes)
    $keyBytes = New-Object byte[] 32
    $rng.GetBytes($keyBytes)
    $masterKey = [Convert]::ToBase64String($keyBytes)
    $rng.Dispose()
}

$databasePath = Join-Path $dataDir "statusserver.db"

# Prozessumgebung der Instanz: eigene Datenablage, eigener Port, eigenes Admin-Token.
# Die Hintergrunddienste für den produktiven GitHub-API-Abgleich laufen zwar mit,
# schlagen ohne erreichbare API aber nur in den Logs fehl und beeinflussen die
# Webhook-Ingestion nicht.
$env:ASPNETCORE_URLS = "http://127.0.0.1:$Port"
$env:Data__DatabasePath = $databasePath
$env:Data__SecretsDirectory = $secretsDir
$env:SecretStorage__MasterKey = $masterKey
$env:McpAdmin__Token = $adminToken
# Selbst-Update und Update-Hintergrunddienste sind in der Simulation ausdrücklich aus.
$env:Update__Enabled = "false"
$env:Update__HostedServicesEnabled = "false"

if (-not (Test-Path $instanceFile)) {
    $instanceInfo = [ordered]@{
        instanceName = $InstanceName
        port = $Port
        baseUrl = "http://127.0.0.1:$Port"
        databasePath = $databasePath
        secretsDirectory = $secretsDir
        adminToken = $adminToken
        masterKey = $masterKey
        note = "Lokale Simulationsinstanz (Schritt 0b) — keine Produktivgeheimnisse."
    }
    ($instanceInfo | ConvertTo-Json) | Set-Content -Path $instanceFile -Encoding UTF8
}

Write-Host "Starte lokale StatusServer-Instanz '$InstanceName' auf http://127.0.0.1:$Port"
Write-Host "  Datenverzeichnis: $dataDir"

if ($Foreground) {
    & dotnet $serverDll
    exit $LASTEXITCODE
}

$stdoutLog = Join-Path $dataDir "server.out.log"
$stderrLog = Join-Path $dataDir "server.err.log"
$process = Start-Process -FilePath "dotnet" -ArgumentList ('"' + $serverDll + '"') `
    -WorkingDirectory $dataDir `
    -RedirectStandardOutput $stdoutLog -RedirectStandardError $stderrLog `
    -PassThru -WindowStyle Hidden

Write-Host "  Prozess-Id: $($process.Id) (Logs: $stdoutLog)"
Write-Host "  Zugangsdaten: $instanceFile"
Write-Host ""
Write-Host "Naechster Schritt (einmalig pro frischer Datenbank):"
Write-Host "  python tools/local-instance/local_instance_seed.py --base-url http://127.0.0.1:$Port --database `"$databasePath`" --output `"$dataDir\seed.json`" --with-installation-fixture tools/fixtures/01_installation_created.json"
