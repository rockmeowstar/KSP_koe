param(
    [Parameter(Mandatory)][string]$GameRoot,
    [Parameter(Mandatory)][string]$Harmony,
    [Parameter(Mandatory)][string]$Output
)

$ErrorActionPreference = 'Stop'
$managed = Join-Path (Resolve-Path -LiteralPath $GameRoot) 'KSP_x64_Data/Managed'
$harmony = (Resolve-Path -LiteralPath $Harmony).Path
$build = [IO.Path]::GetFullPath($Output)
$null = New-Item -ItemType Directory -Path $build -Force

$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'A local .NET SDK is required' }
$compiler = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$core = @('mscorlib.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','UnityEngine.CoreModule.dll') |
    ForEach-Object { "/r:$managed/$_" }
Push-Location (Split-Path $PSScriptRoot)
try {
    dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /langversion:7.3 "/out:$build/0_KOE.RuntimeRouter.dll" $core src/distribution/RuntimeRouter.cs src/distribution/RuntimeFiles.cs src/retooled/RetooledRuntime.cs
    if ($LASTEXITCODE) { throw 'Runtime router compilation failed' }

    $dds = @(Get-ChildItem 'src/legacy-components/stock/DdsUploadFix' -Filter *.cs | Select-Object -ExpandProperty FullName)
    $startup = @('src/potato/StockLoaderSettings.cs', 'src/core/SoeCommunityOwnership.cs', 'src/core/PotatoMemoryProfile.cs', 'src/core/PotatoStockArt.cs',
        'src/legacy-components/core/Options/LoadingResources.cs')
    dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /unsafe /langversion:7.3 /define:KOE_POTATO_MODE "/out:$build/SOE.KoeCandidate.Stock.DdsUploadFix.dll" $core "/r:$harmony" $dds $startup
    if ($LASTEXITCODE) { throw 'DDS compilation failed' }

    $png = @(Get-ChildItem 'src/legacy-components/stock/PngPipelineFix' -Filter *.cs | Select-Object -ExpandProperty FullName)
    $web = @('UnityEngine.ImageConversionModule.dll','UnityEngine.UnityWebRequestModule.dll',
        'UnityEngine.UnityWebRequestTextureModule.dll') | ForEach-Object { "/r:$managed/$_" }
    dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /langversion:7.3 /define:KOE_POTATO_MODE,POTATO_PNG "/out:$build/SOE.KoeCandidate.Stock.PngPipeline.dll" $core $web "/r:$harmony" $png $startup
    if ($LASTEXITCODE) { throw 'PNG compilation failed' }

    $pqs = @(Get-ChildItem 'src/legacy-components/stock/PqsNoiseFix' -Filter *.cs | Select-Object -ExpandProperty FullName)
    dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /langversion:7.3 /define:KOE_POTATO_MODE,POTATO_PQS "/out:$build/SOE.KoeCandidate.Stock.PqsNoisePreparation.dll" $core "/r:$harmony" $pqs $startup
    if ($LASTEXITCODE) { throw 'PQS compilation failed' }

    $names=@('OptionsWindow','StartupOptions','OptimizationSettings','MultiCorePhysics','PhysicsWorkerPool','RadiantVisibilityGraph','RadiantSpatialIndex','AeroPowerCache','ExactDragPowerCache','ShockConvectionCache','ShockConvectionMath','RealPriorityFuel','CollisionBodyCache','ParallaxStartup','FlightModCompatibility','MethodContract','FarForceKernels',
        'VisualBugfixes','DeferredSsrFix','CloudDdsMappedStream','CloudDdsUpload','CloudCompressedBacking','CloudPayloadBytes','DesktopGraphics',
        'CloudRenderTextureBacking','CloudAlphaNames','CloudTargetLifetime','CloudCurveBake','CloudDensityCurveLength',
        'ScattererMotionMatrices','ScattererMotionKernel','StockPqsTangentNormals','PqsVoronoiOrdered',
        'StockPqsVoronoiCrater','OptionalInteriorPatches','CameraToolsToolbar','PlanetShineLighting',
        'EveCurveKernel','FarForceAtoms','FarMeshMath','FarMeshTransform','FarStressMath','FarStressCheck','FarCrossFlowMath','FarCrossFlow','FarVoxelPublication','FarDebugVoxel','FarVoxelEdges','PotatoAudioBacking','PotatoLauncherSettings')
    $sources=$names | ForEach-Object {"src/settings-and-integrations/$_.cs"}
    $sources += @('src/stock-features/deltav-priority-fuel-withdrawal/PartSetPullMath.cs','src/stock-features/deltav-priority-fuel-withdrawal/FuelPullMath.cs', 'src/rendering/UnixNativeLibrary.cs', 'src/flight-crew/CrewResourceMassOptimization.cs')
    $ui=Get-ChildItem -LiteralPath $managed -File -Filter 'UnityEngine.*Module.dll' |
        Where-Object Name -ne 'UnityEngine.CoreModule.dll' | ForEach-Object {"/r:$($_.FullName)"}
    dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /unsafe /langversion:7.3 /nowarn:0618 /define:SOE_CLOUD_RELEASE "/out:$build/0_SoeSettings.dll" $core $ui "/r:$harmony" "/r:$managed/UnityEngine.UI.dll" $sources
    if ($LASTEXITCODE) { throw 'Options compilation failed' }

    $common = $core + $ui + @("/r:$harmony", "/r:$managed/UnityEngine.UI.dll", "/r:$build/0_SoeSettings.dll")
    $flags = @('/nologo','/noconfig','/nostdlib+','/target:library','/optimize+','/unsafe','/langversion:7.3','/nowarn:0618')
    $portraits = @('src/flight-crew/StockPortraits.cs', 'src/flight-crew/PortraitRenderBudget.cs',
        'src/flight-crew/PortraitTooltipOptimization.cs', 'src/legacy-components/core/Options/LiveOptions.cs')
    dotnet $compiler $flags $common "/out:$build/SOE.KoeCandidate.Stock.PortraitFullRate.dll" $portraits
    if ($LASTEXITCODE) { throw 'Stock portrait compilation failed' }
    dotnet $compiler $flags $common /define:KOE_SCATTERER_NATIVE_MATRIX "/out:$build/KOE.ScattererNativeMotionMode.dll" src/resource-lifetime/ScattererNativeMotionMode.cs
    if ($LASTEXITCODE) { throw 'Scatterer startup compilation failed' }

    dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /unsafe /langversion:7.3 "/out:$build/KOE.VerifiedFontMemory.dll" $core $ui "/r:$build/0_SoeSettings.dll" src/resource-lifetime/VerifiedFontAtlasMemory.cs src/resource-lifetime/PotatoStreamedFontAtlases.cs
    if ($LASTEXITCODE) { throw 'Font backing compilation failed' }

    $sceneSources = Get-ChildItem 'src/potato' -Filter *.cs | Where-Object Name -ne 'StockLoaderSettings.cs' |
        Select-Object -ExpandProperty FullName
    dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /unsafe /langversion:7.3 "/out:$build/KOE.PotatoScene.dll" $core "/r:$managed/UnityEngine.AudioModule.dll" "/r:$managed/KSPAssets.dll" "/r:$managed/UnityEngine.AssetBundleModule.dll" "/r:$managed/UnityEngine.UnityWebRequestModule.dll" "/r:$managed/UnityEngine.UnityWebRequestAssetBundleModule.dll" "/r:$managed/UnityEngine.UI.dll" "/r:$managed/UnityEngine.JSONSerializeModule.dll" "/r:$managed/UnityEngine.ImageConversionModule.dll" "/r:$build/0_SoeSettings.dll" "/r:$harmony" $sceneSources
    if ($LASTEXITCODE) { throw 'Stock scene compilation failed' }
    Copy-Item -LiteralPath 'src/potato/stock-1125-map-ranges.tsv' -Destination $build
    Copy-Item -LiteralPath 'src/potato/stock-1125-lower-mips.json' -Destination $build
    Copy-Item -LiteralPath 'src/potato/stock-1125-mixed-mips.tsv' -Destination $build
    Copy-Item -LiteralPath 'src/potato/stock-1125-half-fonts.tsv' -Destination $build
    Copy-Item -LiteralPath 'src/potato/stock-1125-visible-planet-mips.tsv' -Destination $build

    $catalogSources = Get-ChildItem 'src/potato-parts' -Filter *.cs | Select-Object -ExpandProperty FullName
    dotnet $compiler /nologo /noconfig /nostdlib+ /target:library /optimize+ /langversion:7.3 /nowarn:0649 "/out:$build/KOE.PotatoParts.dll" $core $ui "/r:$managed/UnityEngine.UI.dll" "/r:$build/0_SoeSettings.dll" "/r:$harmony" $catalogSources
    if ($LASTEXITCODE) { throw 'Stock part catalog compilation failed' }
    Copy-Item -LiteralPath 'src/potato-parts/stock-1125-parts.json' -Destination $build

    $vs = & 'C:/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe' -latest -products '*' -property installationPath
    & (Join-Path $vs 'Common7/Tools/Launch-VsDevShell.ps1') -SkipAutomaticLocation -Arch amd64 -HostArch amd64 | Out-Null
    & cl.exe /nologo /O2 /EHsc /LD src/potato/StockAssetRedirect.cpp src/potato/StockShaderCacheResidency.cpp src/potato/StockPngScale.cpp src/potato/StockDetailedTexture.cpp "/Fo$build/" /link "/out:$build/KoeStockAssetRedirect.dll" "/implib:$build/KoeStockAssetRedirect.lib" Psapi.lib Ole32.lib WindowsCodecs.lib
    if ($LASTEXITCODE) { throw 'Stock file redirection compilation failed' }
    & cl.exe /nologo /O2 /fp:strict /MT /EHsc /LD src/settings-and-integrations/KoeHeatProjection.cpp "/Fo$build/" /link "/out:$build/KoeHeatProjection.dll.bin" "/implib:$build/KoeHeatProjection.lib"
    if ($LASTEXITCODE) { throw 'SIMD heat projection compilation failed' }
    & cl.exe /nologo /O2 /fp:strict /MT /EHsc /LD src/settings-and-integrations/KoeFarGeometry.cpp "/Fo$build/" /link "/out:$build/KoeFarGeometry.dll.bin" "/implib:$build/KoeFarGeometry.lib"
    if ($LASTEXITCODE) { throw 'FAR mesh projection compilation failed' }
} finally {
    Pop-Location
}
