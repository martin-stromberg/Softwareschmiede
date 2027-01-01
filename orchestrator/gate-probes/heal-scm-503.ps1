# Heilung der serverseitigen 503-Injektion (sofort, ohne auf die Selbstbegrenzung zu warten).
$ErrorActionPreference = 'Stop'
$probeLog = Join-Path $PSScriptRoot 'probe-log.jsonl'
$tokenFile = Join-Path $env:LOCALAPPDATA 'Softwareschmiede.Orchestrator\secrets\statusserver-admin-maschinentoken.txt'
$baseUrl = 'https://mstromberg.ddns.net/softwareschmiede'

function Write-ProbeLog($event, $data) {
    $entry = @{ timestampUtc = (Get-Date).ToUniversalTime().ToString('o'); event = $event; data = $data } | ConvertTo-Json -Compress
    Add-Content -Path $probeLog -Value $entry -Encoding utf8
}

try {
    $token = (Get-Content -Path $tokenFile -Raw -Encoding utf8).Trim()
    $response = Invoke-RestMethod -Method Delete -Uri "$baseUrl/api/admin/fault-injection/scm-503" -Headers @{ Authorization = "Bearer $token" } -TimeoutSec 30
    Write-ProbeLog 'scm-503-geheilt' @{ warAktiv = $response.warAktiv }
    Write-Host "Injektion beendet (war aktiv: $($response.warAktiv))"
} catch {
    Write-ProbeLog 'scm-503-heilung-fehlgeschlagen' @{ fehler = $_.Exception.Message }
    throw
}
