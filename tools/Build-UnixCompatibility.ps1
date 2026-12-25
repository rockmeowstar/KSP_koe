[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $StockGame,
    [Parameter(Mandatory)][string] $ModdedGame,
    [Parameter(Mandatory)][string] $RetooledGame,
    [Parameter(Mandatory)][string] $Output
)

$ErrorActionPreference = 'Stop'
$work = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$build = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output); New-Item -ItemType Directory -Force $build | Out-Null
$game = (Resolve-Path -LiteralPath $StockGame).Path
$managed = "$game/KSP_x64_Data/Managed"
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'No SDK' }
$compiler = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$core = @('mscorlib.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','UnityEngine.CoreModule.dll') | ForEach-Object { "/r:$managed/$_" }
$ui = Get-ChildItem -LiteralPath $managed -File -Filter 'UnityEngine.*Module.dll' | Where-Object Name -ne 'UnityEngine.CoreModule.dll' | ForEach-Object { "/r:$($_.FullName)" }
dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /langversion:7.3 "/out:$build/0_KOE.RuntimeRouter.dll" $core "$work/src/distribution/RuntimeRouter.cs" "$work/src/distribution/RuntimeFiles.cs" "$work/src/retooled/RetooledRuntime.cs"
if ($LASTEXITCODE) { throw 'Router compilation' }
$script = Get-Content -Raw -Encoding UTF8 "$work/tools/Build-PotatoMode.ps1"
$list = [regex]::Match($script,'(?s)\$names=@\((.*?)\)\s*\$sources').Groups[1].Value
$sources = [regex]::Matches($list,"'([^']+)'") | ForEach-Object { "$work/src/settings-and-integrations/$($_.Groups[1].Value).cs" }
$extra = [regex]::Match($script,'(?s)\$sources \+= @\((.*?)\)').Groups[1].Value
$sources += [regex]::Matches($extra,"'([^']+)'") | ForEach-Object { "$work/$($_.Groups[1].Value)" }
dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /unsafe /langversion:7.3 /nowarn:0618 /define:SOE_CLOUD_RELEASE "/out:$build/0_SoeSettings.dll" $core $ui "/r:$game/GameData/000_Harmony/0Harmony.dll" "/r:$managed/UnityEngine.UI.dll" $sources
if ($LASTEXITCODE) { throw 'Stock menu compilation' }

$common = $core + $ui + @("/r:$game/GameData/000_Harmony/0Harmony.dll", "/r:$managed/UnityEngine.UI.dll", "/r:$build/0_SoeSettings.dll")
$flags = @('/nologo','/noconfig','/nostdlib+','/target:library','/optimize+','/unsafe','/langversion:7.3','/nowarn:0618')
$contract = "$work/src/settings-and-integrations/MethodContract.cs"
$map = "$work/src/settings-and-integrations/CloudDdsMappedStream.cs"
foreach ($name in @('EveMappedSdfUpload','ScattererMappedAtlasUpload')) {
    dotnet $compiler $flags $common "/out:$build/KOE.$name.dll" "$work/src/resource-lifetime/$name.cs" $contract $map
    if ($LASTEXITCODE) { throw "Build $name" }
}
$names = @('UnixStockContract','UnixPngCache','SaveLoad','SaveText','FlightUiLifecycle','FlightResourceLifetime','FlightAuxiliaryLifetime','FlightManagedLifetime','FlightCallbackLifetime','FlightPatchOwnership')
$files = $names | ForEach-Object { "$work/src/core/$_.cs" }
dotnet $compiler $flags $common /define:KOE_UNIX_COMPANION,SOE_CLOUD_RELEASE "/out:$build/KOE.UnixManagedLifetime.dll" $contract $files
if ($LASTEXITCODE) { throw 'Build Unix companion' }
$names = @('WaterfallCompatibility','WaterfallNumericKernels','WaterfallMaterialLifetime','MaterialBatchRuntime','MaterialBatchBridge')
$files = $names | ForEach-Object { "$work/src/waterfall/$_.cs" }
$waterfall = (Join-Path $ModdedGame 'GameData/Waterfall/Plugins/Waterfall.dll')
dotnet $compiler $flags $common "/r:$waterfall" /define:KOE_WATERFALL_COMPAT "/out:$build/WaterfallMaterialBatchRuntime.dll" $files
if ($LASTEXITCODE) { throw 'Build Waterfall' }
$managed = (Join-Path $RetooledGame 'KSP_x64_Data/Managed')
$refs = @('mscorlib.dll','netstandard.dll','Assembly-CSharp.dll','UnityEngine.CoreModule.dll','System.dll','System.Core.dll','UnityEngine.UI.dll') | ForEach-Object { "/r:$managed/$_" }
$refs += Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine.*Module.dll' | Where-Object Name -ne 'UnityEngine.CoreModule.dll' | ForEach-Object { "/r:$($_.FullName)" }
$sources = @('OptionsWindow.cs', 'StartupOptions.cs', 'OptimizationSettings.cs', 'MultiCorePhysics.cs', 'RadiantVisibilityGraph.cs', 'AeroPowerCache.cs',
        'DesktopGraphics.cs',
        'ShockConvectionCache.cs', 'RealPriorityFuel.cs', 'CollisionBodyCache.cs', 'FarMeshTransform.cs', 'FarStressCheck.cs',
        'FarCrossFlow.cs', 'FarVoxelPublication.cs', 'FarDebugVoxel.cs', 'FarVoxelEdges.cs') | ForEach-Object { "$work/src/settings-and-integrations/$_" }
$sources += @("$work/src/retooled/RetooledRuntime.cs","$work/src/retooled/RetooledOptions.cs")
dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /langversion:7.3 /nowarn:0618 /define:KOE_RETOOLED,SOE_CLOUD_RELEASE "/out:$build/KOE.Retooled.Options.dll" $refs $sources
if ($LASTEXITCODE) { throw 'Retooled menu compilation' }


& "$work/src/retooled/cloud/Build-RetooledCloud.ps1" -Managed $managed -Harmony (Join-Path $RetooledGame 'GameData/000_Harmony/0Harmony.dll') -Output "$build/KOE.Retooled.Cloud.dll"

