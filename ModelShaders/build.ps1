# Builds ModelShaders.dll (BepInEx plugin) and modelshaders.bundle (the shaders, compiled by Unity 2022.3 in batch mode).
#   powershell -File build.ps1 -GameDir "D:\Games\Virtual Succubus"              both, into .\bin
#   powershell -File build.ps1 -GameDir "D:\Games\Virtual Succubus" -PluginOnly  just the plugin (needs the .NET SDK)
#   powershell -File build.ps1 -GameDir "D:\Games\Virtual Succubus" -BundleOnly  just the shaders (needs a Unity 2022.3 editor)
#   add -Install to copy the results into the game (close the game first for the plugin).
param(
    [Parameter(Mandatory = $true)][string]$GameDir,
    [switch]$BundleOnly, [switch]$PluginOnly, [switch]$Install,
    [switch]$DesktopTest  # testing only: a plugin that also runs without VR (-novr)
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$game = Resolve-Path $GameDir
$managed = Join-Path $game 'Virtual Succubus_Data\Managed'
$core = Join-Path $game 'BepInEx\core'
if (-not (Test-Path $managed)) { throw "Not a game folder (no Virtual Succubus_Data\Managed): $game" }
$bin = Join-Path $here 'bin'
New-Item -ItemType Directory -Force $bin | Out-Null

if (-not $BundleOnly) {
  if (-not (Test-Path $core)) { throw "BepInEx isn't installed in $game" }
  $csc = Get-ChildItem 'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll' -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1
  if (-not $csc) { throw "C# compiler not found: install the .NET SDK (https://dotnet.microsoft.com/download)" }
  $refs = @('mscorlib.dll','System.dll','System.Core.dll','netstandard.dll','UnityEngine.dll','UnityEngine.CoreModule.dll',
            'UnityEngine.AnimationModule.dll','UnityEngine.InputLegacyModule.dll','UnityEngine.AssetBundleModule.dll',
            'UnityEngine.IMGUIModule.dll','UnityEngine.TextRenderingModule.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll') |
    ForEach-Object { '/reference:' + (Join-Path $managed $_) }
  $refs += @('BepInEx.Core.dll','BepInEx.Unity.Mono.dll','BepInEx.Unity.Common.dll','0Harmony.dll') | ForEach-Object { '/reference:' + (Join-Path $core $_) }
  $out = Join-Path $bin 'ModelShaders.dll'
  $defs = @(); if ($DesktopTest) { $defs += '/define:DESKTOP_TEST' }
  & dotnet $csc.FullName /nologo /noconfig /nostdlib+ /target:library /optimize+ /langversion:7.3 /nowarn:1701,1702 "/out:$out" @defs @refs (Join-Path $here 'ModelShaders.cs')
  if ($LASTEXITCODE -ne 0) { throw "Plugin build failed" }
  "Built plugin: $out"
  if ($Install) { Copy-Item $out (Join-Path $game 'BepInEx\plugins\ModelShaders.dll') -Force; "Installed plugin." }
}

if (-not $PluginOnly) {
  # The game is Unity 2022.3.8f1; any 2022.3 editor makes compatible bundles.
  $unity = Get-ChildItem 'C:\Program Files\Unity\Hub\Editor\2022.3.*\Editor\Unity.exe' -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -First 1
  if (-not $unity) { throw "No Unity 2022.3 editor found under C:\Program Files\Unity\Hub\Editor (or use the prebuilt modelshaders.bundle from the release)" }
  $proj = Join-Path $here 'UnityProject'
  $assets = Join-Path $proj 'Assets\Shaders'
  $editor = Join-Path $proj 'Assets\Editor'
  New-Item -ItemType Directory -Force $assets, $editor | Out-Null
  # Mirror Shaders\ into the project (remove ones deleted from the source).
  Get-ChildItem $assets -File | Where-Object { $_.Extension -ne '.meta' -and -not (Test-Path (Join-Path $here "Shaders\$($_.Name)")) } |
    ForEach-Object { Remove-Item $_.FullName, "$($_.FullName).meta" -ErrorAction SilentlyContinue }
  Copy-Item (Join-Path $here 'Shaders\*') $assets -Force
  Copy-Item (Join-Path $here 'BuildBundle.cs') $editor -Force

  $log = Join-Path $bin 'unity-build.log'
  "Compiling shaders with $($unity.FullName) (first run sets up the project and takes a few minutes)..."
  $p = Start-Process $unity.FullName -ArgumentList @('-batchmode','-quit','-projectPath',"`"$proj`"",'-buildTarget','Win64','-executeMethod','BuildBundle.Build','-logFile',"`"$log`"") -Wait -PassThru -NoNewWindow
  Get-Content $log | Select-String -Pattern '\[ModelShaders\]|Shader error|Shader warning|error CS' | ForEach-Object { $_.Line }
  if ($p.ExitCode -ne 0) { throw "Unity bundle build failed (exit $($p.ExitCode)); see $log" }
  Copy-Item (Join-Path $proj 'Build\modelshaders.bundle') (Join-Path $bin 'modelshaders.bundle') -Force
  "Built bundle: $(Join-Path $bin 'modelshaders.bundle')"
  if ($Install) {
    $cfgDir = Join-Path $game 'BepInEx\config\ModelShaders'
    New-Item -ItemType Directory -Force $cfgDir | Out-Null
    Copy-Item (Join-Path $bin 'modelshaders.bundle') (Join-Path $cfgDir 'modelshaders.bundle') -Force
    "Installed bundle into $cfgDir"
  }
}
