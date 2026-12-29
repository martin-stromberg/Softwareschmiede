# Gatter-Probe: maschinenweite Netzwerk-Blockade gegen den Statusserver einrichten.
# Einmalige geplante Aufgabe — dokumentiert Injektionszeitpunkt in probe-log.jsonl.
$ErrorActionPreference = 'Stop'
$probeLog = Join-Path $PSScriptRoot 'probe-log.jsonl'
$ruleName = 'Softwareschmiede-GateProbe-NetzwerkBlockade'

function Write-ProbeLog($event, $data) {
    $entry = @{ timestampUtc = (Get-Date).ToUniversalTime().ToString('o'); event = $event; data = $data } | ConvertTo-Json -Compress
    Add-Content -Path $probeLog -Value $entry -Encoding utf8
}

try {
    $ip = [System.Net.Dns]::GetHostAddresses('mstromberg.ddns.net') |
        Where-Object { $_.AddressFamily -eq 'InterNetwork' } |
        Select-Object -First 1 -ExpandProperty IPAddressToString
    if (-not $ip) { throw 'DNS-Aufloesung lieferte keine IPv4-Adresse' }

    # Idempotent: bestehende Regel zuerst entfernen, dann neu anlegen
    Remove-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
    New-NetFirewallRule -DisplayName $ruleName -Direction Outbound -Action Block -RemoteAddress $ip | Out-Null
    Write-ProbeLog 'blockade-eingerichtet' @{ zielIp = $ip; regel = $ruleName }
} catch {
    Write-ProbeLog 'blockade-fehlgeschlagen' @{ fehler = $_.Exception.Message }
    throw
}
