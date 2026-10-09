<#
.SYNOPSIS
  Generates a counterbalanced between-subject assignment and one session_config.json per participant.

.DESCRIPTION
  Factors: sonification (continuous / pulsed) and, with -Mirror, maze mirroring.
  Participants are assigned in balanced blocks (every cell once per block, block order shuffled
  with a fixed seed), so any prefix of the list is as balanced as possible when recruitment stops early.

  Output: <Out>\plan.csv and <Out>\P01.json ... ready for Push-SessionConfig.ps1.

.EXAMPLE
  .\Tools\New-StudyPlan.ps1 -Participants 30 -Mirror
  .\Tools\New-StudyPlan.ps1 -Participants 20 -Sonification continuous -Spatialize:$false
#>
param(
    [int]$Participants = 30,
    [int]$From = 1,
    [int]$Seed = 2026,
    [ValidateSet('continuous', 'pulsed')]
    [string[]]$Sonification = @('continuous', 'pulsed'),
    [switch]$Mirror,
    [bool]$Spatialize = $true,
    [ValidateSet('white', 'pink')]
    [string]$NoiseColor = 'white',
    [bool]$TrainingHaptics = $true,
    [float]$MinTrainingSeconds = 60,
    [string]$Out = (Join-Path $PSScriptRoot '..\plan')
)

$ErrorActionPreference = 'Stop'
$Out = [System.IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force $Out | Out-Null

$mirrorLevels = if ($Mirror) { @($false, $true) } else { @($false) }
$cells = foreach ($s in $Sonification) { foreach ($m in $mirrorLevels) { [pscustomobject]@{ sonification = $s; mazeMirror = $m } } }

$rng = [System.Random]::new($Seed)
$assign = @()
while ($assign.Count -lt $Participants) {
    $assign += @($cells | Sort-Object { $rng.Next() })
}

$rows = for ($i = 0; $i -lt $Participants; $i++) {
    $id = 'P{0:D2}' -f ($From + $i)
    $c = $assign[$i]
    $condition = $c.sonification + $(if ($Spatialize) { '_hrtf' } else { '_stereo' }) + $(if ($c.mazeMirror) { '_mirror' } else { '' })

    $cfg = [ordered]@{
        participantId       = $id
        condition           = $condition
        notes               = ''
        trajectoryHz        = 20
        sonification        = $c.sonification
        spatialize          = $Spatialize
        pulseMinHz          = 1.5
        pulseMaxHz          = 8
        noiseColor          = $NoiseColor
        noiseSeed           = 12345
        noiseAmplitude      = 0.5
        randomizeNoisePhase = $true
        soundMinDistance    = 1.2
        soundMaxDistance    = 2.5
        mazeMirror          = $c.mazeMirror
        volumeCalibration   = $true
        startVolume         = 0.7
        trainingHaptics     = $TrainingHaptics
        mazeHaptics         = $false
        minTrainingSeconds  = $MinTrainingSeconds
        headPushback        = $true
    }
    $json = $cfg | ConvertTo-Json -Depth 3
    [System.IO.File]::WriteAllText((Join-Path $Out "$id.json"), $json, [System.Text.UTF8Encoding]::new($false))

    [pscustomobject]@{
        participant  = $id
        condition    = $condition
        sonification = $c.sonification
        spatialize   = $Spatialize
        mazeMirror   = $c.mazeMirror
        configFile   = "$id.json"
    }
}

$rows | Export-Csv -Path (Join-Path $Out 'plan.csv') -NoTypeInformation -Encoding UTF8
$rows | Format-Table -AutoSize
Write-Host "Plan written to $Out (seed $Seed, $($cells.Count) cells)."
