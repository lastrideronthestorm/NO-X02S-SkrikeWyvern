param(
    [Parameter(Mandatory)][string]$OutputRoot,
    [int]$SlotIndex = 4,
    [string]$FolderName = '4_Wyvern_Base_Template',
    [int]$Size = 2048,
    [string]$Project = '',
    [string]$ExportBaseFromProject = ''
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$OutputRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)
$resolvedProject = if (![string]::IsNullOrWhiteSpace($Project)) { $Project } else { $ExportBaseFromProject }

if (![string]::IsNullOrWhiteSpace($resolvedProject)) {
    $repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path.TrimEnd('\') + '\'
    if (($OutputRoot.TrimEnd('\') + '\').StartsWith($repo, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to export model base textures inside the Git repository: $OutputRoot"
    }
}

$liveryDir = Join-Path $OutputRoot $FolderName
New-Item -ItemType Directory -Force -Path $liveryDir | Out-Null

function Export-BaseDiffuseTexture {
    param(
        [string]$SourcePath,
        [string]$DestPath,
        [int]$MaxDim
    )

    if (!(Test-Path -LiteralPath $SourcePath -PathType Leaf)) {
        throw "Missing Wyvern base texture: $SourcePath"
    }

    $srcImg = [System.Drawing.Bitmap]::FromFile($SourcePath)
    try {
        if ($srcImg.Width -le $MaxDim -and $srcImg.Height -le $MaxDim) {
            Copy-Item -LiteralPath $SourcePath -Destination $DestPath -Force
            return
        }

        $targetW = [Math]::Min($srcImg.Width, $MaxDim)
        $targetH = [Math]::Min($srcImg.Height, $MaxDim)
        $dstBmp = New-Object System.Drawing.Bitmap($targetW, $targetH, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $g = [System.Drawing.Graphics]::FromImage($dstBmp)
        $attrs = New-Object System.Drawing.Imaging.ImageAttributes
        try {
            $attrs.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
            $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $destRect = New-Object System.Drawing.Rectangle(0, 0, $targetW, $targetH)
            $g.DrawImage($srcImg, $destRect, 0, 0, $srcImg.Width, $srcImg.Height, [System.Drawing.GraphicsUnit]::Pixel, $attrs)
            $dstBmp.Save($DestPath, [System.Drawing.Imaging.ImageFormat]::Png)
        } finally {
            $attrs.Dispose()
            $g.Dispose()
            $dstBmp.Dispose()
        }
    } finally {
        $srcImg.Dispose()
    }
}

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

$usedBaseTextures = $false
if (![string]::IsNullOrWhiteSpace($resolvedProject)) {
    $vis = Join-Path (Resolve-Path -LiteralPath $resolvedProject).Path 'Assets\Blueprinter\Mods\x02s-strike-wyvern\Aircraft\Visual'
    $mappings = @(
        @('mat_Wyvern_ext1_Diffuse_Roughness.png', 'ext1.png'),
        @('mat_Wyvern_ext2_Diffuse_Roughness.png', 'ext2.png'),
        @('mat_Wyvern_ext3_Diffuse_Roughness.png', 'ext3.png'),
        @('mat_Wyvern_Engine_Diffuse_Roughness.png', 'engine.png')
    )
    foreach ($pair in $mappings) {
        $src = Join-Path $vis $pair[0]
        $dst = Join-Path $liveryDir $pair[1]
        Export-BaseDiffuseTexture -SourcePath $src -DestPath $dst -MaxDim $Size
        if (!(Test-Path -LiteralPath $dst -PathType Leaf)) {
            throw "Failed to create template texture: $dst"
        }
    }
    $usedBaseTextures = $true
} else {
    $fallbackDim = [Math]::Min($Size, 1024)
    New-CalibrationTexture -Path (Join-Path $liveryDir 'ext1.png') -Dim $fallbackDim `
        -BaseColor ([System.Drawing.Color]::FromArgb(255, 34, 48, 68)) `
        -AccentColor ([System.Drawing.Color]::FromArgb(255, 65, 200, 245)) `
        -Label 'X-02S EXT1'

    New-CalibrationTexture -Path (Join-Path $liveryDir 'ext2.png') -Dim $fallbackDim `
        -BaseColor ([System.Drawing.Color]::FromArgb(255, 40, 54, 72)) `
        -AccentColor ([System.Drawing.Color]::FromArgb(255, 245, 148, 45)) `
        -Label 'X-02S EXT2'

    New-CalibrationTexture -Path (Join-Path $liveryDir 'ext3.png') -Dim ([Math]::Min($fallbackDim, 512)) `
        -BaseColor ([System.Drawing.Color]::FromArgb(255, 30, 38, 48)) `
        -AccentColor ([System.Drawing.Color]::FromArgb(255, 240, 205, 55)) `
        -Label 'EML EXT3'
}

$liveryName = if ($usedBaseTextures) { 'X-02S Base Template' } else { 'X-02S Test Prototype' }
$liveryAuthor = if ($usedBaseTextures) { 'X-02S Base Texture Template' } else { 'X-02S Livery Template' }

$liveryJson = @"
{
  "name": "$liveryName",
  "author": "$liveryAuthor",
  "slotIndex": $SlotIndex,
  "ext1Tint": "#FFFFFF",
  "ext2Tint": "#FFFFFF",
  "ext3Tint": "#FFFFFF",
  "engineTint": "#FFFFFF"
}
"@

$readmeText = @"
X-02S Strike Wyvern Custom Livery Template (Slot $SlotIndex)
===========================================================

This folder is a live, drop-in custom texture livery loaded at runtime by
WyvernFlight.dll (no Unity rebuild required).

Files in a Livery Folder
------------------------
- livery.json  : Sets "slotIndex" (livery index 0, 1, 2, 3...) and optional
                 display "name", "author", and hex tints ("ext1Tint", "ext2Tint",
                 "ext3Tint", "engineTint").
- ext1.png     : Fuselage, intake, & canopy frame diffuse texture (mat_Wyvern_ext1).
- ext2.png     : Wings, V-tail, canards, flaps, gear, & pylons (mat_Wyvern_ext2).
- ext3.png     : EML railgun pod & auxiliary exterior (mat_Wyvern_ext3).
- engine.png   : ERG-1000 nozzle & engine shrouds (mat_Wyvern_Engine).

In this template folder, ext1.png, ext2.png, ext3.png, and engine.png are the
X-02S Strike Wyvern's current base diffuse textures (${Size}x${Size}) exported directly
so you can paint over them in Photoshop, GIMP, Krita, or Paint.NET without
starting from scratch.

All PNG files are optional - omit any file to keep the aircraft's default texture
for that material while overriding the others.

How to Create Your Own Livery
-----------------------------
1. Edit this template in place for slot 1, OR duplicate this folder inside
   <Nuclear Option>\BepInEx\plugins\X02S_Strike_Wyvern\WyvernLiveries\
   (e.g. rename the copy to "2_My_Custom_Skin"; placing folders in
   <Nuclear Option>\BepInEx\plugins\WyvernLiveries\ also works as a fallback).
2. If you made a new folder, update "slotIndex" in livery.json (e.g. 2) and "name".
3. Paint directly over ext1.png / ext2.png / ext3.png / engine.png and save as PNG
   (or clear/delete any PNG you want left as stock).
4. Launch or restart Nuclear Option and select that livery slot on the X-02S Strike Wyvern.
"@

[IO.File]::WriteAllText((Join-Path $liveryDir 'livery.json'), $liveryJson, [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $liveryDir 'README.txt'), $readmeText, [Text.UTF8Encoding]::new($false))
Write-Output "Generated template livery: $liveryDir (baseTextures=$usedBaseTextures)"
