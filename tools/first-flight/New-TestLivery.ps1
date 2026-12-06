param(
    [Parameter(Mandatory)][string]$OutputRoot,
    [int]$SlotIndex = 1,
    [string]$FolderName = '1_Test_Prototype',
    [int]$Size = 1024,
    [string]$ExportBaseFromProject = ''
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$OutputRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)
$liveryDir = Join-Path $OutputRoot $FolderName
New-Item -ItemType Directory -Force -Path $liveryDir | Out-Null

function New-CalibrationTexture {
    param(
        [string]$Path,
        [int]$Dim,
        [System.Drawing.Color]$BaseColor,
        [System.Drawing.Color]$AccentColor,
        [string]$Label
    )

    $bmp = New-Object System.Drawing.Bitmap($Dim, $Dim, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $g.Clear($BaseColor)

        $cells = 16
        $step = $Dim / [float]$cells
        $altBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(24, 255, 255, 255))
        $gridPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(85, 130, 195, 235), 1.5)
        $majorPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(160, $AccentColor.R, $AccentColor.G, $AccentColor.B), 3.0)
        $textBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(165, 210, 235, 250))
        $accentBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(215, $AccentColor.R, $AccentColor.G, $AccentColor.B))
        $cellFont = New-Object System.Drawing.Font('Consolas', [Math]::Max(9, [int]($step * 0.22)), [System.Drawing.FontStyle]::Bold)
        $bannerFont = New-Object System.Drawing.Font('Consolas', [Math]::Max(14, [int]($step * 0.36)), [System.Drawing.FontStyle]::Bold)

        # Subtle checkerboard + diagonal prototype bands for immediate visual verification
        for ($row = 0; $row -lt $cells; $row++) {
            for ($col = 0; $col -lt $cells; $col++) {
                if ((($row + $col) % 2) -eq 0) {
                    $g.FillRectangle($altBrush, $col * $step, $row * $step, $step, $step)
                }
            }
        }

        $bandPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(115, $AccentColor.R, $AccentColor.G, $AccentColor.B), [Math]::Max(6, [int]($Dim * 0.014)))
        for ($offset = -$Dim; $offset -lt $Dim * 2; $offset += [int]($Dim * 0.25)) {
            $g.DrawLine($bandPen, $offset, 0, $offset + $Dim, $Dim)
        }

        # Grid lines and A0..P15 UV coordinate labels
        for ($i = 0; $i -le $cells; $i++) {
            $pos = $i * $step
            $pen = if (($i % 4) -eq 0) { $majorPen } else { $gridPen }
            $g.DrawLine($pen, $pos, 0, $pos, $Dim)
            $g.DrawLine($pen, 0, $pos, $Dim, $pos)
        }

        $cols = 'ABCDEFGHIJKLMNOP'
        for ($row = 0; $row -lt $cells; $row++) {
            for ($col = 0; $col -lt $cells; $col++) {
                $code = "$($cols[$col])$row"
                $g.DrawString($code, $cellFont, $textBrush, $col * $step + 4, $row * $step + 4)
            }
        }

        # Stamp sheet label in each quadrant so it is always readable on the airframe
        foreach ($qx in @(0.08, 0.58)) {
            foreach ($qy in @(0.08, 0.58)) {
                $g.DrawString($Label, $bannerFont, $accentBrush, [float]($Dim * $qx), [float]($Dim * $qy))
            }
        }

        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

New-CalibrationTexture -Path (Join-Path $liveryDir 'ext1.png') -Dim $Size `
    -BaseColor ([System.Drawing.Color]::FromArgb(255, 34, 48, 68)) `
    -AccentColor ([System.Drawing.Color]::FromArgb(255, 65, 200, 245)) `
    -Label 'X-02S EXT1'

New-CalibrationTexture -Path (Join-Path $liveryDir 'ext2.png') -Dim $Size `
    -BaseColor ([System.Drawing.Color]::FromArgb(255, 40, 54, 72)) `
    -AccentColor ([System.Drawing.Color]::FromArgb(255, 245, 148, 45)) `
    -Label 'X-02S EXT2'

New-CalibrationTexture -Path (Join-Path $liveryDir 'ext3.png') -Dim ([Math]::Min($Size, 512)) `
    -BaseColor ([System.Drawing.Color]::FromArgb(255, 30, 38, 48)) `
    -AccentColor ([System.Drawing.Color]::FromArgb(255, 240, 205, 55)) `
    -Label 'EML EXT3'

$liveryJson = @"
{
  "name": "X-02S Test Prototype",
  "author": "X-02S Livery Template",
  "slotIndex": $SlotIndex,
  "ext1Tint": "#FFFFFF",
  "ext2Tint": "#FFFFFF",
  "ext3Tint": "#FFFFFF",
  "engineTint": "#FFFFFF"
}
"@

$readmeText = @"
X-02S Strike Wyvern Custom Livery Template (Slot $SlotIndex)
============================================================

This folder is a live, drop-in custom texture livery loaded at runtime by
WyvernFlight.dll (no Unity rebuild required).

Files in a Livery Folder
------------------------
- livery.json  : Sets "slotIndex" (stock livery index 0, 1, 2, 3...) and optional
                 display "name", "author", and hex tints ("ext1Tint", "ext2Tint",
                 "ext3Tint", "engineTint").
- ext1.png     : Fuselage & canopy frame diffuse texture (mat_Wyvern_ext1).
- ext2.png     : Wings, V-tail, canards, flaps, gear & pylons (mat_Wyvern_ext2).
- ext3.png     : EML railgun pod & auxiliary exterior (mat_Wyvern_ext3).
- engine.png   : Optional ERG-1000 nozzle & engine shrouds (mat_Wyvern_Engine).

All PNG files are optional - omit any file to keep the aircraft's default texture
for that material while overriding the others.

How to Create Your Own Livery
-----------------------------
1. Duplicate this folder inside <Nuclear Option>\BepInEx\plugins\X02S_Strike_Wyvern\WyvernLiveries\
   (e.g. rename the copy to "2_My_Custom_Skin"; placing folders in
   <Nuclear Option>\BepInEx\plugins\WyvernLiveries\ also works as a fallback).
2. Edit "slotIndex" in livery.json (e.g. 2) and "name".
3. Use this Test Prototype in-game to read the A0..P15 UV cell coordinates on any
   part of the fuselage (EXT1, cyan accents), wings/tail (EXT2, amber accents),
   or railgun (EXT3, yellow accents).
4. Paint your own ext1.png / ext2.png / ext3.png (1024x1024 or 2048x2048 PNG) in
   Photoshop, GIMP, or Krita and save over the files in your new folder.
5. Restart Nuclear Option and select that livery slot on the X-02S Strike Wyvern.
"@

[IO.File]::WriteAllText((Join-Path $liveryDir 'livery.json'), $liveryJson, [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $liveryDir 'README.txt'), $readmeText, [Text.UTF8Encoding]::new($false))
Write-Output "Generated test livery: $liveryDir"

if (![string]::IsNullOrWhiteSpace($ExportBaseFromProject)) {
    $repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path.TrimEnd('\') + '\'
    if (($OutputRoot.TrimEnd('\') + '\').StartsWith($repo, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to export model base textures inside the Git repository: $OutputRoot"
    }
    $vis = Join-Path (Resolve-Path -LiteralPath $ExportBaseFromProject).Path 'Assets\Blueprinter\Mods\x02s-strike-wyvern\Aircraft\Visual'
    $refDir = Join-Path $OutputRoot '_local_uv_reference'
    New-Item -ItemType Directory -Force -Path $refDir | Out-Null
    foreach ($pair in @(
        @('mat_Wyvern_ext1_Diffuse_Roughness.png', 'ext1_base_reference.png'),
        @('mat_Wyvern_ext2_Diffuse_Roughness.png', 'ext2_base_reference.png'),
        @('mat_Wyvern_ext3_Diffuse_Roughness.png', 'ext3_base_reference.png'),
        @('mat_Wyvern_Engine_Diffuse_Roughness.png', 'engine_base_reference.png')
    )) {
        $src = Join-Path $vis $pair[0]
        if (Test-Path -LiteralPath $src -PathType Leaf) {
            Copy-Item -LiteralPath $src -Destination (Join-Path $refDir $pair[1]) -Force
        }
    }
    Write-Output "Exported private local UV references to: $refDir"
}
