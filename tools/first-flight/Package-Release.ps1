# Repackage a protected test build without handling plaintext aircraft assets.
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$inputZip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Source).Path)
try {
    $dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
    $prefix = 'BepInEx/plugins/X02S_Strike_Wyvern/'
    $notice = [IO.File]::ReadAllText("$PSScriptRoot\Portable-Notice.txt")
    $header = ($notice -split '\r?\n')[0]
    $outputZip = [IO.Compression.ZipFile]::Open($dest,'Create')
    try {
        foreach ($item in $inputZip.Entries) {
            $name = $item.FullName.Replace('\','/')
            if (!$name.StartsWith($prefix) -or $name.Contains('..') -or
                $name.Substring($prefix.Length) -notmatch '^(WyvernFlight\.dll|NOTICE\.txt|LICENSE\.md|WyvernMusic/(README\.txt|[A-Za-z]+/)|WyvernLiveries/[A-Za-z0-9_-]+/(ext[123]\.png\.sealed|livery\.json))$') {
                throw "Unexpected archive entry $name"
            }
            $entry = $outputZip.CreateEntry($name.Substring('BepInEx/plugins/'.Length))
            if ($name.EndsWith('/')) { continue }
            $src = $item.Open()
            $dst = $entry.Open()
            try {
                if ($name -eq ($prefix + 'NOTICE.txt')) {
                    if ([IO.StreamReader]::new($src).ReadLine() -ne $header) { throw 'Build version mismatch' }
                    $bytes = [Text.Encoding]::UTF8.GetBytes(($notice.Replace(' - PORTABLE TEST BUILD','') -replace '(?m)^For test ZIPs.*\r?\n',''))
                    $dst.Write($bytes,0,$bytes.Length)
                } else { $src.CopyTo($dst) }
            } finally { $src.Dispose(); $dst.Dispose() }
        }
    } finally { $outputZip.Dispose() }
} finally { $inputZip.Dispose() }
Get-FileHash -LiteralPath $dest
