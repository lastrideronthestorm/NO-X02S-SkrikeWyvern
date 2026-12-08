param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$Model,
    [Parameter(Mandatory)][string]$Output,
    [string]$Cockpit,
    [string]$Unity = 'C:\Program Files\Unity 2022.3.62f2\Editor\Unity.exe',
    [string]$Game = 'C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option',
    [switch]$Inspect
)

$ErrorActionPreference = 'Stop'
$Project = (Resolve-Path -LiteralPath $Project).Path
$Model = (Resolve-Path -LiteralPath $Model).Path
$Unity = (Resolve-Path -LiteralPath $Unity).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ($Cockpit) { $Cockpit = (Resolve-Path -LiteralPath $Cockpit).Path }
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path.TrimEnd('\') + '\'
foreach ($privatePath in @($Project, $Output)) {
    if (($privatePath.TrimEnd('\') + '\').StartsWith($repo, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Use a private project and output outside the checkout: $privatePath"
    }
}
if (!(Select-String -LiteralPath (Join-Path $Project 'ProjectSettings/ProjectVersion.txt') -SimpleMatch '2022.3.62f2' -Quiet)) {
    throw 'Open the private project in Unity 2022.3.62f2.'
}
if (!(Test-Path -LiteralPath (Join-Path $Project 'BlueprinterCache/Assetbundles/_donotship') -PathType Leaf)) {
    throw 'Build the matching Blueprinter placeholder cache before building the aircraft.'
}

$manifestPath = Join-Path $Project 'Packages/manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$dependencies = $manifest.dependencies
if ($dependencies.'com.nikkorap.blueprinter' -notlike '*#e441cd74993fbeb87d2ec336a9bde8d788f1758e') {
    throw 'The private project must use the pinned Blueprinter editor revision.'
}
if (!$dependencies.'com.unity.cloud.gltfast') {
    $dependencies | Add-Member -NotePropertyName 'com.unity.cloud.gltfast' -NotePropertyValue '6.15.1'
    [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 20))
} elseif ($dependencies.'com.unity.cloud.gltfast' -ne '6.15.1') {
    throw 'The model and animation bindings require glTFast 6.15.1.'
}

$modelFolder = Join-Path $Project 'Assets/Blueprinter/Mods/x02s-strike-wyvern/Model'
$iconFolder = Join-Path $Project 'Assets/Blueprinter/Mods/x02s-strike-wyvern/Icons'
$editorFolder = Join-Path $Project 'Assets/Editor/WyvernFirstFlight'
New-Item -ItemType Directory -Force -Path $modelFolder, $iconFolder, $editorFolder, $Output | Out-Null
$stagedModel = Join-Path $modelFolder 'X-02S_Strike_Wyvern.glb'
if (!(Test-Path -LiteralPath $stagedModel) -or
    (Get-FileHash -LiteralPath $Model).Hash -ne (Get-FileHash -LiteralPath $stagedModel).Hash) {
    Copy-Item -LiteralPath $Model -Destination $stagedModel
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Assets/weaponIcon_X02S_EML.png') `
    -Destination (Join-Path $iconFolder 'weaponIcon_X02S_EML.png') -Force
foreach ($name in @('x02s_cockpit_outline.png', 'x02s_cockpit_folded.png')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "Assets/$name") -Destination (Join-Path $iconFolder $name) -Force
}
Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Editor') -File | Copy-Item -Destination $editorFolder
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'WyvernBindings.cs') -Destination $editorFolder

$method = if ($Inspect) { 'Inspect' } else { 'Build' }
$log = Join-Path $Output ('unity-' + $method.ToLowerInvariant() + '.log')
$previousOutput = $env:X02S_FIRST_FLIGHT_OUTPUT
$previousCockpit = $env:X02S_FIRST_FLIGHT_COCKPIT
try {
    $env:X02S_FIRST_FLIGHT_OUTPUT = $Output
    $env:X02S_FIRST_FLIGHT_COCKPIT = $Cockpit
    $unityArgs = @('-batchmode', '-nographics', '-quit', '-projectPath', ('"' + $Project + '"'),
        '-executeMethod', "WyvernFirstFlight.$method", '-logFile', ('"' + $log + '"'))
    $editorProcess = Start-Process -FilePath $Unity -ArgumentList $unityArgs -WindowStyle Hidden -PassThru
    $editorProcess.WaitForExit()
    if ($editorProcess.ExitCode -ne 0) {
        throw "Unity $method failed with exit code $($editorProcess.ExitCode). See $log"
    }
} finally {
    $env:X02S_FIRST_FLIGHT_OUTPUT = $previousOutput
    $env:X02S_FIRST_FLIGHT_COCKPIT = $previousCockpit
}
if ($Inspect) { Get-Item -LiteralPath $log; return }

& (Join-Path $PSScriptRoot 'Compile-FlightPlugin.ps1') -Output $Output -Unity $Unity -Game $Game
Get-FileHash -LiteralPath (Join-Path $Output 'X-02S Strike Wyvern_0.1.0.nobp'), (Join-Path $Output 'WyvernFlight.dll')
