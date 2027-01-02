param(
    [Parameter(Mandatory)][string]$Output,
    [string]$Game = 'C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option',
    [string]$Unity = 'C:\Program Files\Unity 2022.3.62f2\Editor\Unity.exe',
    [switch]$StartupOnly,
    [switch]$AutomatedFlight,
    [switch]$Cosmetics
)

$ErrorActionPreference = 'Stop'
$Output = (Resolve-Path -LiteralPath $Output).Path
$Game = (Resolve-Path -LiteralPath $Game).Path
$bundle = Join-Path $Output 'X-02S Strike Wyvern_0.1.0.nobp'
$companion = Join-Path $Output 'WyvernFlight.dll'
$portable = [Reflection.Assembly]::ReflectionOnlyLoadFrom($companion).GetManifestResourceNames() -contains "Wyvern.Portable.nobp"
$pluginPath = Join-Path $Game 'BepInEx/plugins'
$modPluginDir = Join-Path $pluginPath 'X02S_Strike_Wyvern'
$gameLog = Join-Path $Game 'BepInEx/LogOutput.log'
$runName = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$clientLog = Join-Path $Output "client-$runName.log"
$loaderLog = Join-Path $Output "bepinex-$runName.log"

if ($StartupOnly -and ($AutomatedFlight -or $Cosmetics)) { throw 'Choose either -StartupOnly or a flight probe.' }
if ($Cosmetics) {
    $AutomatedFlight = $true
    foreach ($override in @('X02S_PROBE_AIRCRAFT', 'X02S_PROBE_SPAWN_ONLY', 'X02S_PROBE_RESPAWN_ONLY', 'X02S_PROBE_MENU_ONLY', 'X02S_PROBE_WEAPONS', 'X02S_PROBE_AIRBORNE_LOADOUT', 'X02S_PROBE_PRESENTATION', 'X02S_PROBE_DAMAGE_AND_LIVERY', 'X02S_PROBE_DAMAGE_ZONES', 'X02S_PROBE_TAILSTRIKE', 'X02S_PROBE_GEAR_DOORS', 'X02S_PROBE_WING_STRESS', 'X02S_PROBE_SURFACES', 'X02S_PROBE_KULBIT', 'X02S_PROBE_ALARM_LIGHTS', 'X02S_PROBE_BURNER_GLOW', 'X02S_PROBE_COCKPIT_LOSS', 'X02S_PROBE_AUDIO')) {
        if ([Environment]::GetEnvironmentVariable($override)) {
            throw "Clear $override before using -Cosmetics."
        }
    }
}

if (Get-Process NuclearOption -ErrorAction SilentlyContinue) {
    throw 'Close the existing Nuclear Option client before starting an isolated test.'
}
if (!(Test-Path -LiteralPath (Join-Path $pluginPath 'Blueprinter_2.2.2.dll') -PathType Leaf)) {
    throw 'This test requires the Blueprinter 2.2.2 runtime in BepInEx/plugins.'
}
if (Test-Path -LiteralPath $modPluginDir) {
    throw "A test artifact folder is already installed at $modPluginDir"
}
$rootArtifacts = @()
if ($AutomatedFlight) {
    & (Join-Path $PSScriptRoot 'Compile-FlightPlugin.ps1') -Output $Output -Unity $Unity -Game $Game -Probe
    $rootArtifacts += Join-Path $Output 'WyvernSinglePlayerProbe.dll'
}
$installed = @()
$staged = @()
$installedDirs = @()
$client = $null
$started = Get-Date
$previousEvidence = $env:X02S_FIRST_FLIGHT_EVIDENCE
try {
    New-Item -ItemType Directory -Force -Path $modPluginDir | Out-Null
    $installedDirs += $modPluginDir
    $stagingPlan = @(
        if (!$portable) { @{ Source = $bundle; DestDir = $modPluginDir } }
        @{ Source = $companion; DestDir = $modPluginDir }
    ) + ($rootArtifacts | ForEach-Object { @{ Source = $_; DestDir = $pluginPath } })
    foreach ($entry in $stagingPlan) {
        $file = Get-Item -LiteralPath $entry.Source
        $target = Join-Path $entry.DestDir $file.Name
        if (Test-Path -LiteralPath $target) { throw "A test artifact is already installed at $target" }
        $expectedHash = (Get-FileHash -LiteralPath $file.FullName).Hash
        $pending = Join-Path $entry.DestDir ('.x02s-' + [Guid]::NewGuid().ToString('N') + '.tmp')
        $staged += $pending
        [IO.File]::Copy($file.FullName, $pending)
        if ((Get-FileHash -LiteralPath $pending).Hash -ne $expectedHash) { throw "Staged file differs: $pending" }
        [IO.File]::Move($pending, $target)
        $installed += $target
        Write-Output "$($file.Name) SHA-256 $expectedHash"
    }
    $companionHash = (Get-FileHash -LiteralPath $companion -Algorithm SHA256).Hash.ToLowerInvariant()
    $metaJson = @"
{
  "id": "X-02S Strike Wyvern",
  "displayName": "X-02S Strike Wyvern",
  "description": "Playable X-02S Strike Wyvern multirole stealth fighter with variable-geometry folding wings and V-tail, tandem pilot and WSO cockpit visuals, deployable ventral EML railgun with custom HUD icon, animated port 27 mm cannon hatch, retractable side weapon bays, animated flare countermeasure doors, fitted hitboxes, recessed panoramic four-zone cockpit MFD, carrier compatibility, drop-in custom PNG liveries, and drop-in WyvernMusic custom soundtrack support.",
  "artifact": {
    "fileName": "WyvernFlight.dll",
    "version": "0.9.49",
    "category": "release",
    "type": "plugin",
    "gameVersion": "0.35.4",
    "downloadUrl": null,
    "downloadURL": null,
    "hash": "sha256:$companionHash",
    "extends": null,
    "dependencies": [],
    "incompatibilities": []
  }
}
"@
    [IO.File]::WriteAllText((Join-Path $modPluginDir 'meta.json'), $metaJson, [Text.UTF8Encoding]::new($false))
    $sourceLiveries = Join-Path $Output 'WyvernLiveries'
    if (Test-Path -LiteralPath $sourceLiveries -PathType Container) {
        $targetLiveries = Join-Path $modPluginDir 'WyvernLiveries'
        Copy-Item -LiteralPath $sourceLiveries -Destination $targetLiveries -Recurse
        Write-Output "Staged custom liveries from $sourceLiveries"
    }
    $sourceMusic = Join-Path $Output 'WyvernMusic'
    if (Test-Path -LiteralPath $sourceMusic -PathType Container) {
        $targetMusic = Join-Path $modPluginDir 'WyvernMusic'
        Copy-Item -LiteralPath $sourceMusic -Destination $targetMusic -Recurse
        Write-Output "Staged custom soundtrack folder from $sourceMusic"
    }

    $windowStyle = if ($StartupOnly) { 'Hidden' } else { 'Normal' }
    $clientArgs = @('-screen-fullscreen', '0', '-screen-width', '1280', '-screen-height', '800',
        '-logFile', ('"' + $clientLog + '"'))
    if ($AutomatedFlight) {
        $clientArgs += '-x02s-single-player-probe'
        if ($Cosmetics) { $clientArgs += '-x02s-cosmetics-probe' }
        $env:X02S_FIRST_FLIGHT_EVIDENCE = Join-Path $Output "probe-$runName"
    }
    $client = Start-Process -FilePath (Join-Path $Game 'NuclearOption.exe') -WorkingDirectory $Game `
        -ArgumentList $clientArgs -WindowStyle $windowStyle -PassThru
    Write-Output "PID $($client.Id), client log $clientLog"
    $timeout = (Get-Date).AddSeconds(120)
    do {
        Start-Sleep -Seconds 2
        $client.Refresh()
        $ready = (Test-Path -LiteralPath $clientLog) -and
            (Select-String -LiteralPath $clientLog -SimpleMatch 'ApplyingOps -> Ready' -Quiet)
    } until ($ready -or $client.HasExited -or (Get-Date) -ge $timeout)

    if (!(Test-Path -LiteralPath $clientLog)) { throw 'The fresh client did not write its log.' }
    $log = Get-Content -LiteralPath $clientLog -Raw
    $fileName = if ($portable) { "Wyvern\.Portable\.nobp" } else { [regex]::Escape((Split-Path -Leaf $bundle)) }
    $patches = [regex]::Match($log, '(?m)X-02S Strike Wyvern (\d+)/(\d+) locations applied')
    Select-String -LiteralPath $clientLog -Pattern 'BundleRegistry|Wyvern|ApplyingOps -> Ready' | ForEach-Object Line
    if (!$ready -or $log -notmatch "(?m)BundleRegistry.*Loaded.*$fileName" -or
        $log -notmatch '(?m)Applying ops.*X-02S Strike Wyvern' -or
        !$patches.Success -or $patches.Groups[1].Value -ne $patches.Groups[2].Value -or
        $log -match '(?m)\[Error\s*:\s*(Blueprinter|X-02S Wyvern flight visuals)\]') {
        throw "Startup verification failed. See $clientLog"
    }
    Write-Output "Fresh client reached Ready."
    if ($AutomatedFlight) {
        $probeDeadline = (Get-Date).AddMinutes(8)
        while (!$client.WaitForExit(2000)) {
            if ((Get-Date) -ge $probeDeadline) { throw "The single-player probe timed out. See $clientLog" }
        }
        Select-String -LiteralPath $clientLog -Pattern 'X-02S single-player test|X-02S Wyvern flight visuals' | ForEach-Object Line
        $result = if ($env:X02S_PROBE_STORES) { 'Stores verified:' }
            elseif ($env:X02S_PROBE_COCKPIT_LOSS) { 'Cockpit breakup verified:' }
            elseif ($env:X02S_PROBE_AUDIO) { 'Audio parity verified for ' }
            elseif ($env:X02S_PROBE_CARRIER -eq '1') { 'Deck launch verified:' }
            elseif ($env:X02S_PROBE_MENU_ONLY) { 'Stock aircraft selection verified:' }
            elseif ($env:X02S_PROBE_WEAPONS) { 'Weapons verified:' }
            elseif ($env:X02S_PROBE_TAILSTRIKE) { 'Tailstrike clearance verified:' }
            elseif ($env:X02S_PROBE_GEAR_DOORS) { 'Gear doors verified:' }
            elseif ($env:X02S_PROBE_WING_STRESS) { 'Wing stress verified:' }
            elseif ($env:X02S_PROBE_SURFACES) { 'Control surfaces verified:' }
            elseif ($env:X02S_PROBE_KULBIT) { 'Kulbit verified:' }
            elseif ($env:X02S_PROBE_BURNER_GLOW) { 'Deck engine check passed:' }
            elseif ($env:X02S_PROBE_ALARM_LIGHTS) { 'Alarm lights verified:' }
            elseif ($env:X02S_PROBE_DAMAGE_AND_LIVERY) { 'Damage and livery verified:' }
            elseif ($env:X02S_PROBE_DAMAGE_ZONES) { 'Damage zones audit complete:' }
            elseif ($env:X02S_PROBE_AIRBORNE_LOADOUT) { 'Airborne loadout verified:' }
            elseif ($env:X02S_PROBE_SPAWN_ONLY -and $env:X02S_PROBE_PRESENTATION) { 'Spawn presentation captured:' }
            elseif ($env:X02S_PROBE_PRESENTATION) { 'Presentation verified:' }
            elseif ($env:X02S_PROBE_ROLL) { 'Neutral roll probe completed:' }
            elseif ($env:X02S_PROBE_SPAWN_ONLY) { 'Spawn state:' }
            else { 'Respawn verified:' }
        if ($client.ExitCode -ne 0 -or !(Select-String -LiteralPath $clientLog -SimpleMatch $result -Quiet)) {
            throw "The single-player probe failed. See $clientLog"
        }
        if ($Cosmetics -and !(Select-String -LiteralPath $clientLog -SimpleMatch 'Cosmetics probe passed' -Quiet)) {
            throw "The canopy and wingtip probe failed. See $clientLog"
        }
    } elseif (!$StartupOnly) {
        $client.WaitForExit()
    }
} finally {
    $env:X02S_FIRST_FLIGHT_EVIDENCE = $previousEvidence
    if ($client -and !$client.HasExited) {
        if ($client.CloseMainWindow()) { $null = $client.WaitForExit(5000) }
        if (!$client.HasExited) { Stop-Process -Id $client.Id }
    }
    if ((Test-Path -LiteralPath $gameLog) -and (Get-Item -LiteralPath $gameLog).LastWriteTime -ge $started) {
        Copy-Item -LiteralPath $gameLog -Destination $loaderLog
        Write-Output "Loader log $loaderLog"
    }
    foreach ($target in ($installed + $staged)) {
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target }
    }
    foreach ($dir in $installedDirs) {
        if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    }
}
