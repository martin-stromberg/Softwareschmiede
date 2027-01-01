# Schicht-(b)-Probe: Fehlerklasse 'server' gezielt provozieren.
# Aktiviert die serverseitige 503-Injektion fuer die SCM-Arbeitsauftrags-Abholung —
# der echte Server antwortet ab dann mit echten 503, die der Pull-Dienst als
# 'server' klassifizieren muss. Die Injektion ist serverseitig selbstbegrenzend
# (Heilung eingebaut); dieses Skript waehlt ein kurzes Fenster und dokumentiert sich
# wie alle Proben im probe-log.jsonl.
# Voraussetzung: Der Server traegt die FaultInjectionEndpoints (Release ab PR #605).
param([int]$DauerMinuten = 15)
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
    $uri = "$baseUrl/api/admin/fault-injection/scm-503?durationMinutes=$DauerMinuten"
    $response = Invoke-RestMethod -Method Post -Uri $uri -Headers @{ Authorization = "Bearer $token" } -TimeoutSec 30
    Write-ProbeLog 'scm-503-aktiviert' @{ dauerMinuten = $DauerMinuten; bisUtc = $response.bisUtc }
    Write-Host "Injektion aktiv bis $($response.bisUtc) UTC"
} catch {
    Write-ProbeLog 'scm-503-aktivierung-fehlgeschlagen' @{ fehler = $_.Exception.Message }
    throw
}
