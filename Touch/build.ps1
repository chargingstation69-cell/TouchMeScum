# Builds Touch.dll against the game's assemblies. Needs the .NET SDK (for its C# compiler) and a game folder with
# BepInEx 6 (Unity Mono) installed.
#   powershell -File build.ps1 -GameDir "D:\Games\Virtual Succubus"            # build into .\bin
#   powershell -File build.ps1 -GameDir "D:\Games\Virtual Succubus" -Install   # and copy into BepInEx\plugins
# Close the game before -Install (it locks the DLL while it runs).
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [switch]$Install,
    [switch]$DesktopTest  # testing only: a build that also runs without VR (-novr)
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$game = Resolve-Path $GameDir
$managed = Join-Path $game 'Virtual Succubus_Data\Managed'
$core = Join-Path $game 'BepInEx\core'
if (-not (Test-Path $managed)) { throw "Not a game folder (no Virtual Succubus_Data\Managed): $game" }
if (-not (Test-Path $core)) { throw "BepInEx isn't installed in $game" }
$csc = Get-ChildItem 'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll' -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1
if (-not $csc) { throw "C# compiler not found: install the .NET SDK (https://dotnet.microsoft.com/download)" }

$refs = @('mscorlib.dll','System.dll','System.Core.dll','netstandard.dll','UnityEngine.dll','UnityEngine.CoreModule.dll',
          'UnityEngine.AnimationModule.dll','UnityEngine.InputLegacyModule.dll','UnityEngine.XRModule.dll','UnityEngine.VRModule.dll','UnityEngine.AudioModule.dll','UnityEngine.PhysicsModule.dll','UnityEngine.UIModule.dll','UnityEngine.UI.dll','UnityEngine.ImageConversionModule.dll','UnityEngine.ScreenCaptureModule.dll',
          'Unity.TextMeshPro.dll','PlayMaker.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll') |
  ForEach-Object { '/reference:' + (Join-Path $managed $_) }
$refs += @('BepInEx.Core.dll','BepInEx.Unity.Mono.dll','BepInEx.Unity.Common.dll','0Harmony.dll') | ForEach-Object { '/reference:' + (Join-Path $core $_) }

$out = Join-Path $here 'bin\Touch.dll'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$src = Get-ChildItem $here -Filter *.cs | ForEach-Object { $_.FullName }
$defs = @(); if ($DesktopTest) { $defs += '/define:DESKTOP_TEST' }
& dotnet $csc.FullName /nologo /noconfig /nostdlib+ /target:library /optimize+ /langversion:7.3 /nowarn:1701,1702 "/out:$out" @defs @refs @src
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Copy-Item (Join-Path $here 'TouchHands.glb') (Join-Path $here 'bin\TouchHands.glb') -Force
"Built: $out"
if ($Install) {
    $plugins = Join-Path $game 'BepInEx\plugins'
    Copy-Item $out (Join-Path $plugins 'Touch.dll') -Force
    Copy-Item (Join-Path $here 'TouchHands.glb') (Join-Path $plugins 'TouchHands.glb') -Force
    "Installed into $plugins"
}
