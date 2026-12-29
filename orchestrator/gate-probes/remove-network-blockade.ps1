# Gatter-Probe: Netzwerk-Blockade wieder entfernen (Heilung).
# Absichtlich schlicht gehalten — dieses Skript ist der kritische Rueckkehrpfad.
$probeLog = Join-Path $PSScriptRoot 'probe-log.jsonl'
$ruleName = 'Softwareschmiede-GateProbe-NetzwerkBlockade'

function Write-ProbeLog($event, $data) {
    $entry = @{ timestampUtc = (Get-Date).ToUniversalTime().ToString('o'); event = $event; data = $data } | ConvertTo-Json -Compress
    Add-Content -Path $probeLog -Value $entry -Encoding utf8
}

try {
    $vorhanden = Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
    if ($vorhanden) {
        Remove-NetFirewallRule -DisplayName $ruleName
        Write-ProbeLog 'blockade-entfernt' @{ regel = $ruleName }
    } else {
        Write-ProbeLog 'blockade-entfernt' @{ regel = $ruleName; hinweis = 'regel war nicht vorhanden' }
    }
} catch {
    Write-ProbeLog 'entfernung-fehlgeschlagen' @{ fehler = $_.Exception.Message }
    throw
}
