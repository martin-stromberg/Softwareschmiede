# Trockentest der Probe-Skripte: Blockade einrichten, 12 s warten, wieder entfernen.
$probeDir = $PSScriptRoot
& (Join-Path $probeDir 'add-network-blockade.ps1')
Start-Sleep -Seconds 12
& (Join-Path $probeDir 'remove-network-blockade.ps1')
