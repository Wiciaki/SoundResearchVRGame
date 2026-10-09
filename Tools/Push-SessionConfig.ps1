<#
.SYNOPSIS
  Copies one participant's session_config.json to the connected Quest.

.EXAMPLE
  .\Tools\Push-SessionConfig.ps1 -Participant P07
  .\Tools\Push-SessionConfig.ps1 -File .\my_config.json
#>
param(
    [string]$Participant,
    [string]$File,
    [string]$PlanDir = (Join-Path $PSScriptRoot '..\plan'),
    [string]$Package = 'com.DefaultCompany.VRTemplate'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Adb.ps1')

if (-not $File) {
    if (-not $Participant) { throw 'Give -Participant P07 (uses plan\P07.json) or -File path.json.' }
    $File = Join-Path $PlanDir "$Participant.json"
}
if (-not (Test-Path $File)) { throw "Config file not found: $File" }

$adb = Get-Adb
Assert-Device $adb

$dir = "/sdcard/Android/data/$Package/files"
$dest = "$dir/session_config.json"
& $adb shell mkdir -p $dir | Out-Null
& $adb push $File $dest
if ($LASTEXITCODE -ne 0) { throw 'adb push failed.' }

Write-Host "On device ($dest):"
& $adb shell cat $dest
