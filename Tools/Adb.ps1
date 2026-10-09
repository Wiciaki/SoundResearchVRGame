# Shared helper: locate adb.exe. Dot-source this file from the other scripts.

function Get-Adb {
    $cmd = Get-Command adb -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Meta Quest Developer Hub\resources\bin\adb.exe'),
        'C:\Program Files\Unity\Hub\Editor\6000.6.0f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    throw 'adb.exe not found. Install Android platform-tools or add adb to PATH.'
}

function Assert-Device {
    param([string]$Adb)
    $lines = & $Adb devices | Select-Object -Skip 1 | Where-Object { $_ -match '\tdevice$' }
    if (-not $lines) { throw 'No Quest connected (adb devices shows nothing). Enable developer mode and allow USB debugging in the headset.' }
    if (@($lines).Count -gt 1) { Write-Warning 'More than one device connected; adb will refuse. Unplug the others.' }
}
