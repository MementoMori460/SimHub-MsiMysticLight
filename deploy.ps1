$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$simHubDir = 'C:\Program Files (x86)\SimHub'

$pluginDll = Join-Path $root 'SimHub.MsiMysticLight\bin\Release\net48\SimHub.MsiMysticLight.dll'
$destPlugin = Join-Path $simHubDir 'SimHub.MsiMysticLight.dll'
$legacySdk = Join-Path $simHubDir 'MysticLight_SDK.dll'

if (-not (Test-Path $pluginDll)) {
    throw "Plugin DLL not found: $pluginDll. Build Release first."
}

$running = Get-Process -Name 'SimHubWPF' -ErrorAction SilentlyContinue
if ($running -and (Test-Path $destPlugin)) {
    try {
        $fs = [System.IO.File]::Open($destPlugin, 'Open', 'ReadWrite', 'None')
        $fs.Close()
    }
    catch {
        throw "SimHubWPF is currently running (PID: $($running.Id -join ', ')) and locks $destPlugin. Please close SimHub, then run deploy.bat."
    }
}

Copy-Item -Path $pluginDll -Destination $destPlugin -Force
if (Test-Path $legacySdk) {
    Remove-Item -Path $legacySdk -Force -ErrorAction SilentlyContinue
}

Write-Host "Deployed successfully to $simHubDir"
Write-Host " - SimHub.MsiMysticLight.dll (Direct USB HID)"
