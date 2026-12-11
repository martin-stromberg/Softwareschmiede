# Kompatibilitaets-Wrapper fuer die reproduzierbare Live-Abnahme von Issue #551.
# Die eigentliche CDP-Implementierung liegt in capture_live_screenshots.py, weil
# System.Net.WebSockets unter Windows PowerShell 5.1 nicht zuverlaessig ladbar ist.
# Dieser Wrapper behaelt den geplanten PowerShell-Einstiegspunkt bei, ohne die
# nicht lauffaehige WebSocket-Implementierung zu duplizieren.
[CmdletBinding()]
param(
    [string]$BaseUrl = 'http://127.0.0.1:5055',

    [Parameter(Mandatory = $true)]
    [string]$CookieFile,

    [Parameter(Mandatory = $true)]
    [string]$OutDir,

    [int]$ChromeDebuggingPort = 9222,

    [string]$StatPath = '/repositories/123456789/statistics',

    # Diagnose-Schalter: uebersetzt die PowerShell-Parameter, gibt sie als JSON aus
    # und endet vor dem Verbindungsaufbau zu Chrome.
    [switch]$PrintArgs,

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$PythonArgs
)

$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'capture_live_screenshots.py'
$python = Get-Command python -ErrorAction SilentlyContinue
if ($null -eq $python) {
    throw 'Python wurde nicht gefunden. Die Abnahme-Skripte benoetigen Python 3.10+ im PATH.'
}

$arguments = @(
    '--base-url', $BaseUrl,
    '--cookie-file', $CookieFile,
    '--out-dir', $OutDir,
    '--debug-port', [string]$ChromeDebuggingPort,
    '--stat-path', $StatPath
)
if ($PrintArgs.IsPresent) {
    $arguments += '--print-args'
}
if ($null -ne $PythonArgs -and $PythonArgs.Count -gt 0) {
    $arguments += $PythonArgs
}

& $python.Source $script @arguments
exit $LASTEXITCODE
