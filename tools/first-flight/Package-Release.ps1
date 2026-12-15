param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Destination,
    [string]$Version = '0.9.30',
    [string]$Project = ''
)

$ErrorActionPreference = 'Stop'
$Source = (Resolve-Path -LiteralPath $Source).Path
$Destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path.TrimEnd('\') + '\'
if (($Destination.TrimEnd('\') + '\').StartsWith($repo, [StringComparison]::OrdinalIgnoreCase) -or
    $Destination.StartsWith($repo, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to package a model-bearing archive inside the Git repository: $Destination"
}

$bundle = Join-Path $Source 'X-02S Strike Wyvern_0.1.0.nobp'
$plugin = Join-Path $Source 'WyvernFlight.dll'
foreach ($required in @($bundle, $plugin)) {
    if (!(Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Missing required build artifact: $required"
    }
}

$bundleHash = (Get-FileHash -LiteralPath $bundle -Algorithm SHA256).Hash
$pluginHash = (Get-FileHash -LiteralPath $plugin -Algorithm SHA256).Hash

$staging = Join-Path $env:TEMP ('x02s-release-stage-' + [Guid]::NewGuid().ToString('N'))
$modDir = Join-Path $staging 'BepInEx\plugins\X02S_Strike_Wyvern'
New-Item -ItemType Directory -Force -Path $modDir | Out-Null
try {
    Copy-Item -LiteralPath $bundle -Destination $modDir
    Copy-Item -LiteralPath $plugin -Destination $modDir
    $sourceLiveries = Join-Path $Source 'WyvernLiveries'
    if (Test-Path -LiteralPath $sourceLiveries -PathType Container) {
        Copy-Item -LiteralPath $sourceLiveries -Destination (Join-Path $modDir 'WyvernLiveries') -Recurse
    } else {
        & (Join-Path $PSScriptRoot 'New-TestLivery.ps1') -OutputRoot (Join-Path $modDir 'WyvernLiveries') -Project $Project -FolderName '4_Wyvern_Base_Template' -SlotIndex 4 -Size 2048 | Out-Null
    }
    $musicDir = Join-Path $modDir 'WyvernMusic'
    New-Item -ItemType Directory -Force -Path $musicDir | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'WyvernMusic-README.txt') -Destination (Join-Path $musicDir 'README.txt')

    $metaPath = Join-Path $modDir 'meta.json'
    $metaJson = @"
{
  "id": "X-02S Strike Wyvern",
  "displayName": "X-02S Strike Wyvern",
  "description": "Playable X-02S Strike Wyvern multirole stealth fighter with balanced independent variable-geometry folding wings and V-tail (-5% wing area, -15% drag, -25% RCS when folded) controlled automatically by speed/gear or manually via Custom Axis 1 Up/Down, per-side combat jam state cleared on repair, custom X-02S aircraft damage HUD UI, layered panoramic four-zone cockpit MFD wing indicator, sealed ventral main bay with five compact lowering missile racks and deployable EML railgun, stabilized pylon-reparented hardpoints, tandem pilot and WSO cockpit visuals, animated 27 mm gun hatch and flare doors, carrier compatibility, base-texture editable custom PNG liveries, and drop-in WyvernMusic custom soundtrack support.",
  "artifact": {
    "fileName": "WyvernFlight.dll",
    "version": "$Version",
    "category": "release",
    "type": "plugin",
    "gameVersion": "0.34.6",
    "downloadUrl": null,
    "downloadURL": null,
    "hash": "sha256:$($pluginHash.ToLowerInvariant())",
    "extends": null,
    "dependencies": [],
    "incompatibilities": []
  }
}
"@
    [IO.File]::WriteAllText($metaPath, $metaJson, [Text.UTF8Encoding]::new($false))
    $metaHash = (Get-FileHash -LiteralPath $metaPath -Algorithm SHA256).Hash

    $installText = @"
X-02S Strike Wyvern for Nuclear Option (Private Test Build v$Version)
====================================================================

Requirements
------------
- Nuclear Option 0.34.6 (Steam build 26327221)
- BepInEx 5.4.23.6 (Windows x64) installed in your Nuclear Option folder
- Blueprinter Runtime 2.1.2 (Blueprinter_2.1.2.dll) in BepInEx\plugins\

Installation
------------
1. Close Nuclear Option completely.
2. Copy the X02S_Strike_Wyvern folder from this archive's BepInEx\plugins\ into:
      <Nuclear Option>\BepInEx\plugins\X02S_Strike_Wyvern\
      - meta.json
      - WyvernFlight.dll
      - X-02S Strike Wyvern_0.1.0.nobp
      - WyvernLiveries\4_Wyvern_Base_Template\
      - WyvernMusic\README.txt
   (Or extract this zip directly into your Nuclear Option root folder so the
   BepInEx\plugins\ paths merge alongside Blueprinter_2.1.2.dll.)
3. Launch Nuclear Option normally through Steam.

Where to Spawn
--------------
Select "X-02S Strike Wyvern" at any compatible base or carrier:
- Airbases with revetment1 or hangar_med (e.g. Maris, Boscali)
- Fleet Carrier rear elevators (FleetCarrier1: hangar_R1, hangar_R2, hangar_R3)

Controls & Features
-------------------
- Variable-Geometry Wings & V-Tail:
    * Automatic in flight: folds cleanly >= 220 m/s (gear retracted) for
      -5% wing area, -15% wing drag, and -25% RCS; unfolds <= 185 m/s or
      when gear extends.
    * Manual control (ground or flight):
        Custom Axis 1 Up    Open / spread wings & V-tail
        Custom Axis 1 Down  Close / fold wings & V-tail
      (Also supports Axis Modifier + Throttle or a mapped analog slider on
      Custom Axis 1. Manual selection holds until the other Custom Axis 1
      direction is pressed or an automatic speed/gear threshold is crossed.)
    * Canopy opens automatically when exiting/ejecting; F7/F8 animations are
      removed. F9 mutes/unmutes custom WyvernMusic (remappable in config).
    * Independent Left / Right damage: wingtip damage jams the affected
      wing actuator in place (spread, folded, or mid-transit) while the
      healthy side continues operating normally; repairs clear the jam.
- Weapons & EML Railgun:
    * Equip "EML Railgun (20 rounds)" or one of the 5 compact Wyvern internal
      missile racks in the Main Weapon Bay loadout slot. The rear ventral
      bay cutout stays sealed cleanly when flying with non-EML loadouts.
    * Selecting EML deploys the ventral railgun pod, activates its boresight
      aiming reticle with ballistic lead pipper and deploy/recharge status
      cues, and displays its custom EML HUD icon; firing main-bay missiles
      lowers the internal rack smoothly on the bay parallel arm; selecting
      27 mm cannon opens the dorsal gun hatch; side-bay doors and retractable
      under-intake pylons open independently on only the firing side (left or
      right); wing/pylon hardpoints move solidly with their pylons; deploying
      flares opens the twin ventral countermeasure doors.
- Custom Soundtrack (WyvernMusic folder):
    * No music ships in this archive for copyright reasons.
    * Drop your MP3 as:
        BepInEx\plugins\X02S_Strike_Wyvern\WyvernMusic\soundtrack.mp3
      (See WyvernMusic\README.txt for playlist, .ogg/.wav, F9 mute, and config.)
- Cockpit & Visual FX:
    * Detailed AC7-style front cockpit (angled brow annunciators, dual live
      ADI pitch/bank displays, compass rings, analog gauge faces with needles
      hidden pending calibration, and side consoles). The panoramic MFD shows
      flight data, tactical radar, engine and fuel levels, and aircraft systems.
      The rear cockpit retains the tandem Pilot + WSO visuals.
    * Twin independent ERG-1000 animated nozzles & segmented amber-orange
      afterburner rings, arresting hook, nav/landing/strobe lights, and 5
      formation slime-light strips tied to Nav Lights.
- Liveries (built-in + drop-in custom PNG textures):
    * Select livery index in the stock aircraft customization screen:
      0 = Sol 1 / Mihaly (Default),
      1 = Osea Low-Vis Tactical, 2 = Erusea Naval / Night Ops,
      3 = Arid Strike, 4 = X-02S Base Template (ready-to-edit PNG textures copied from the
          Wyvern's current base textures: ext1.png, ext2.png, ext3.png,
          engine.png in BepInEx\plugins\X02S_Strike_Wyvern\WyvernLiveries\4_Wyvern_Base_Template\),
    * To make your own skin without rebuilding Unity, edit slot 4 directly or
      duplicate BepInEx\plugins\X02S_Strike_Wyvern\WyvernLiveries\4_Wyvern_Base_Template\
      (see its README.txt), update slotIndex in livery.json, and paint over
      ext1.png / ext2.png / ext3.png / engine.png.
- Crew & Canopy:
    * Tandem pilot + rear-seat WSO rendered visibly in external views and
      hidden automatically in cockpit view; parked exit swings the canopy
      open while in-flight ejection physically jettisons the canopy.
- Battle Damage & Custom Damage UI:
    * Dedicated X-02S aircraft damage HUD diagram tracks spread, folded,
      mid-transit, and asymmetric wing states, amber L JAM / R JAM badges on
      jammed wingtips, and crimson X markers on detached structural parts.
    * Detached wings, canards, V-tails, nozzles, broken gear struts, side
      bays, and ejected canopy hide their matching X-02S visual assemblies.

Uninstall
---------
Remove the <Nuclear Option>\BepInEx\plugins\X02S_Strike_Wyvern\ folder.
"@

    $noticeText = @"
NOTICE - PRIVATE TEST BUILD ONLY (FAN PROJECT)
===============================================
Model & Asset Credits (Strictly Non-Commercial Fan Project):
- Exterior X-02S Strike Wyvern 3D model: BorisBC
  (https://sketchfab.com/3d-models/x-02s-strike-wyvern-2e0fc9ab03e44b30817d53ff9c3c2d21)
- X-02S Strike Wyvern original aircraft design and first-person cockpit assets:
  Bandai Namco Entertainment / Project Aces (Ace Combat 7: Skies Unknown).
  All trademarks, models, and textures remain the property of their respective owners.

Redistribution and sale require permission from all applicable rights holders.
Do not upload or publicly redistribute this archive without verified permission.
"@

    $sumsText = @"
$metaHash  BepInEx/plugins/X02S_Strike_Wyvern/meta.json
$bundleHash  BepInEx/plugins/X02S_Strike_Wyvern/X-02S Strike Wyvern_0.1.0.nobp
$pluginHash  BepInEx/plugins/X02S_Strike_Wyvern/WyvernFlight.dll
"@

    [IO.File]::WriteAllText((Join-Path $staging 'INSTALL.txt'), $installText, [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $staging 'NOTICE.txt'), $noticeText, [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $staging 'SHA256SUMS.txt'), $sumsText, [Text.UTF8Encoding]::new($false))

    $destDir = Split-Path -Parent $Destination
    if ($destDir) { New-Item -ItemType Directory -Force -Path $destDir | Out-Null }
    if (Test-Path -LiteralPath $Destination) { Remove-Item -LiteralPath $Destination -Force }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($staging, $Destination, [IO.Compression.CompressionLevel]::Optimal, $false)

    $zipItem = Get-Item -LiteralPath $Destination
    $zipHash = (Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash
    Write-Output "Packaged: $($zipItem.FullName)"
    Write-Output "Size: $($zipItem.Length) bytes ($([Math]::Round($zipItem.Length / 1MB, 2)) MB)"
    Write-Output "SHA-256: $zipHash"
} finally {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
}
