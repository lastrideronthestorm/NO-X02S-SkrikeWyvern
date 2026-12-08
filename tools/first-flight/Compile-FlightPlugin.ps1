param(
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$Unity,
    [Parameter(Mandatory)][string]$Game,
    [switch]$Probe
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path $Game 'NuclearOption_Data/Managed'
$bepinex = Join-Path $Game 'BepInEx/core'
$editorData = Join-Path (Split-Path -Parent $Unity) 'Data'
$references = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll', 'Assembly-CSharp.dll',
    'Mirage.dll', 'UnityEngine.dll', 'UnityEngine.CoreModule.dll', 'UnityEngine.AnimationModule.dll',
    'UnityEngine.AudioModule.dll', 'Unity.TextMeshPro.dll', 'UnityEngine.UI.dll', 'UnityEngine.TextCoreTextEngineModule.dll', 'UnityEngine.TextCoreFontEngineModule.dll', 'UnityEngine.PhysicsModule.dll', 'UnityEngine.TextRenderingModule.dll',
    'UnityEngine.ImageConversionModule.dll', 'UnityEngine.UnityWebRequestModule.dll',
    'UnityEngine.UnityWebRequestAudioModule.dll') | ForEach-Object { '/reference:' + (Join-Path $managed $_) }
$references += @('BepInEx.dll', '0Harmony.dll') | ForEach-Object { '/reference:' + (Join-Path $bepinex $_) }
$bindings = Join-Path $PSScriptRoot 'WyvernBindings.cs'

if ($Probe) {
    $references += '/reference:' + (Join-Path $managed 'UniTask.dll')
    $references += '/reference:' + (Join-Path $managed 'UnityEngine.ScreenCaptureModule.dll')
    $references += '/reference:' + (Join-Path $managed 'UnityEngine.UIModule.dll')
    $references += '/reference:' + (Join-Path $Game 'BepInEx/plugins/Blueprinter_2.1.2.dll')
    $source = Join-Path $PSScriptRoot 'Test/WyvernSinglePlayerProbe.cs'
    $target = Join-Path $Output 'WyvernSinglePlayerProbe.dll'
} else {
    $references += '/reference:' + (Join-Path $managed 'Rewired_Core.dll')
    $source = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Runtime') -Filter '*.cs' -File).FullName
    $target = Join-Path $Output 'WyvernFlight.dll'
}

& (Join-Path $editorData 'NetCoreRuntime/dotnet.exe') (Join-Path $editorData 'DotNetSdkRoslyn/csc.dll') `
    /nologo /noconfig /nostdlib+ /target:library /optimize+ /deterministic+ ('/out:' + $target) $references $bindings $source
if ($LASTEXITCODE -ne 0) { throw "Could not compile $target" }
