<#
.SYNOPSIS
  Downloads all recorded sessions from the connected Quest and lists them.

.EXAMPLE
  .\Tools\Pull-Sessions.ps1
  .\Tools\Pull-Sessions.ps1 -Out D:\badanie\sessions
#>
param(
    [string]$Out = (Join-Path $PSScriptRoot '..\sessions'),
    [string]$Package = 'com.DefaultCompany.VRTemplate'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Adb.ps1')

$adb = Get-Adb
Assert-Device $adb

$Out = [System.IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force $Out | Out-Null
$remote = "/sdcard/Android/data/$Package/files/sessions"

& $adb pull "$remote/." $Out
if ($LASTEXITCODE -ne 0) { throw 'adb pull failed (no sessions on the device yet?).' }

Get-ChildItem $Out -Directory | ForEach-Object {
    $summary = Join-Path $_.FullName 'summary.json'
    $done = if (Test-Path $summary) { (Get-Content $summary -Raw | ConvertFrom-Json).completed } else { 'no summary' }
    [pscustomobject]@{
        session   = $_.Name
        completed = $done
        files     = (Get-ChildItem $_.FullName -File).Count
    }
} | Format-Table -AutoSize
Write-Host "Sessions are in $Out"
