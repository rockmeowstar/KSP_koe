[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Managed,
    [Parameter(Mandatory)][string] $ModdedGameData,
    [Parameter(Mandatory)][string] $Harmony,
    [Parameter(Mandatory)][string] $Output,
    [switch] $BuildNative
)

$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$Managed = (Resolve-Path -LiteralPath $Managed).Path
$ModdedGameData = (Resolve-Path -LiteralPath $ModdedGameData).Path
$Harmony = (Resolve-Path -LiteralPath $Harmony).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'No .NET SDK found' }
$compiler = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$references = @('mscorlib.dll', 'netstandard.dll', 'System.dll', 'System.Core.dll',
    'System.Xml.dll', 'Assembly-CSharp.dll', 'UnityEngine.UI.dll', 'Unity.Collections.dll',
    'Unity.Mathematics.dll', 'KSPAssets.dll') | ForEach-Object { "/r:$Managed/$_" }
$references += Get-ChildItem -LiteralPath $Managed -File -Filter 'UnityEngine.*Module.dll' |
    ForEach-Object { "/r:$($_.FullName)" }
$references += "/r:$Harmony"
$runtime = 'src/retooled/RetooledRuntime.cs'
$options = 'src/retooled/RetooledOptions.cs'
$integration = 'src/settings-and-integrations'
$lifetime = 'src/resource-lifetime'
$stableContract = @('src/retooled/RetooledStableContract.cs', "$integration/MethodContract.cs")
$flags = @('/nologo', '/noconfig', '/nostdlib+', '/target:library', '/optimize+',
    '/unsafe', '/langversion:7.3', '/nowarn:0618')

function SourceFiles([string] $base, [string[]] $names) {
    $names | ForEach-Object { "$base/$_.cs" }
}

function Build([string] $name, [string[]] $sources, [string] $defines = 'KOE_RETOOLED',
    [string[]] $extra = @()) {
    $files = $sources | ForEach-Object { Join-Path $repository $_ }
    $assemblyFile = $name
    if ($name -in @('KOE.Retooled.Waterfall.dll.koepayload', 'VertexBindingsFeature.dll.koepayload')) {
        $assemblyFile = $name.Substring(0, $name.Length - '.koepayload'.Length)
    }
    & dotnet $compiler $flags $references $extra "/define:$defines" "/out:$Output/$assemblyFile" $files
    if ($LASTEXITCODE -ne 0) { throw "Retooled compilation failed: $name" }
    if ($assemblyFile -ne $name) {
        Move-Item -LiteralPath (Join-Path $Output $assemblyFile) -Destination (Join-Path $Output $name) -Force
    }
    Write-Host "Built $name"
}

$files = (SourceFiles 'src/retooled' @('RetooledRuntime', 'RetooledBootstrap', 'RetooledStockModules',
    'RetooledOptionalModules', 'RetooledOptions')) + @("$integration/OptimizationSettings.cs",
    "$integration/BurstPqsStartupGuard.cs",
    "$integration/MethodContract.cs", 'src/retooled/RetooledShineFixMasks.cs',
    "$integration/DesktopGraphics.cs",
    'src/retooled/parallax/RetooledParallaxStartup.cs', 'src/core/StockAssetCpuLifetime.cs',
    'src/retooled/gpu/RetooledTextureCache.cs')
Build 'KOE.Retooled.dll' $files 'KOE_RETOOLED,KOE_RETOOLED_D3D11_CACHE,KOE_RETOOLED_D3D11_OPT_IN'

$files = (SourceFiles $integration @('OptionsWindow', 'StartupOptions', 'OptimizationSettings',
    'MultiCorePhysics', 'RadiantVisibilityGraph', 'AeroPowerCache', 'ShockConvectionCache',
    'RealPriorityFuel', 'CollisionBodyCache', 'FarMeshTransform', 'FarStressCheck', 'FarCrossFlow',
    'FarVoxelPublication', 'FarDebugVoxel', 'FarVoxelEdges', 'FarMeshMath', 'FarStressMath',
    'FarCrossFlowMath', 'MethodContract', 'ExactDragPowerCache', 'PhysicsWorkerPool', 'RadiantSpatialIndex', 'DesktopGraphics')) + @($runtime, $options,
    'src/retooled/flight-passes/RetooledDragCubeIntegration.cs',
    'src/retooled/flight-passes/RetooledHeatProjection.cs',
    'src/retooled/flight-passes/RetooledProjectionKernel.cs',
    'src/retooled/flight-passes/RetooledRadiantGraph.cs',
    'src/retooled/RetooledFarTextureRoute.cs',
    'src/stock-features/deltav-priority-fuel-withdrawal/PartSetPullMath.cs',
    'src/stock-features/deltav-priority-fuel-withdrawal/FuelPullMath.cs')
Build 'KOE.Retooled.Options.dll' $files 'KOE_RETOOLED,SOE_CLOUD_RELEASE,KOE_RETOOLED_STABLE_FAR'

$files = (SourceFiles $integration @('KoeStockTextureStartup', 'StockTextureSlotOwnership',
    'KoeTextureReplacement', 'StockScaledTextureResidency', 'StockScaledTextureDefinition',
    'StockScaledTextureSource', 'StockPqsFarBuildBudget', 'StockPqsFixedPoint', 'StockPqsMapPrewarm',
    'StockDormantPartTextures', 'StockFallbackAtlasResidency', 'StockSceneryRenderers', 'DesktopGraphics')) +
    @('src/gpu/StockTextureCatalogAdmission.cs', $runtime, $options)
Build 'KOE.Retooled.StockResidency.dll' $files 'KOE_RETOOLED,KOE_STOCK_RESIDENCY'

$files = (SourceFiles 'src/core' @('FlightUiLifecycle', 'SaveLoad', 'SaveText', 'FlightResourceLifetime',
    'FlightManagedLifetime', 'FlightAuxiliaryLifetime', 'FlightPatchOwnership')) + @($runtime, $options,
    'src/retooled/RetooledAtomicSaveRetry.cs') + $stableContract
Build 'KOE.Retooled.StockLifecycle.dll' $files
Build 'KOE.Retooled.Portraits.dll' (@($runtime, $options, 'src/retooled/RetooledPortraits.cs',
    'src/flight-crew/PortraitFirstFrame.cs') + $stableContract)
Build 'KOE.Retooled.CraftLinks.dll' @($runtime, $options,
    'src/legacy-components/stock/CraftLinkFix/CraftLinkFix.cs')
Build 'KOE.Retooled.ReStock.dll' (@($runtime, 'src/retooled/restock/RetooledReStock.cs') + $stableContract)
Build 'KOE.Retooled.VerifiedFontBacking.dll' @($runtime, $options,
    "$lifetime/VerifiedFontAtlasMemory.cs") 'KOE_RETOOLED' @("/r:retooledTmp=$Managed/Unity.TextMeshPro.dll")

$files = (SourceFiles $integration @('CloudAlphaNames', 'CloudCompressedBacking', 'CloudPayloadBytes', 'CloudCurveBake',
    'CloudDdsMappedStream', 'CloudDdsUpload', 'CloudDensityCurveLength', 'CloudRenderTextureBacking',
    'CloudTargetLifetime', 'DeferredSsrFix', 'EveCurveKernel', 'MethodContract', 'ScattererMotionKernel',
    'ScattererMotionMatrices', 'DesktopGraphics')) + (SourceFiles $lifetime @('CloudMainMenuResidency', 'EveMappedSdfUpload',
    'EveParticleCameraLifetime', 'EveParticleHolderLifetime', 'EveParticleMeshUpload',
    'ScattererMappedAtlasUpload', 'ScattererSunflareReloadLifetime', 'EveCloudNormalMapResidency',
    'PlanetRingMemory')) +
    @($runtime, $options, 'src/retooled/cloud/CloudStartupOptions.cs')
Build 'KOE.Retooled.Cloud.dll' $files 'KOE_RETOOLED,SOE_CLOUD_RELEASE'
Build 'KOE.Retooled.CloudVisual.dll' @($runtime, $options, "$integration/VisualBugfixes.cs",
    'src/rendering/UnixNativeLibrary.cs',
    "$integration/ScattererEvaPortrait.cs",
    'src/retooled/cloud/CloudStartupOptions.cs') 'KOE_RETOOLED_CLOUD_VISUAL'

$files = (SourceFiles $integration @('OptionalInteriorPatches', 'FreeIvaInteriorBlock', 'FreeIvaHatchGraph', 'FreeIvaPortalView', 'FreeIvaSpeedReadout', 'CameraToolsToolbar', 'PlanetShineLighting',
    'MethodContract')) + (SourceFiles $lifetime @('KerbalEngineerReloadLifetime',
    'KerbalEngineerSettingsLifetime', 'ShineFixInteriorLifetime')) + @($runtime, $options,
    'src/retooled/RetooledCompanionOptions.cs', 'src/retooled/RetooledImpactPuffLifetime.cs')
Build 'KOE.Retooled.Companions.dll' $files

Build 'KOE.Retooled.PointLights.dll' @($runtime, $options,
    'src/legacy-components/stock/InstancedPointLights/InstancedPointLights.cs')
Build 'KOE.Retooled.Shadow.dll' @($runtime, $options,
    'src/legacy-components/stock/ShadowDrawBatching/ShadowDrawBatching.cs')

Build 'KOE.Retooled.FlightPasses.dll.koepayload' (@($runtime,
    'src/retooled/flight-passes/RetooledShockTangent.cs', 'src/retooled/flight-passes/ShockTangentCache.cs') + $stableContract) 'KOE_RETOOLED,KOE_RETOOLED_STABLE_SHOCK'
Build 'ResourceMassFeature.dll.koepayload' @('src/stock-features/resource-mass-ordered-list/ResourceMassFeature.cs')
Build 'BuoyancyPoseFeature.dll.koepayload' @('src/stock-features/buoyancy-local-pose/BuoyancyPoseFeature.cs')
Build 'VertexBindingsFeature.dll.koepayload' @('src/stock-features/validated/VertexBindingsFeature.cs',
    'src/rendering/UnixNativeLibrary.cs')
Build 'AtlasBlendFeature.dll.koepayload' @('src/stock-features/terrain-atlas-blend/AtlasBlend.cs',
    'src/stock-features/terrain-atlas-blend/AtlasBlendFeature.cs', "$integration/MethodContract.cs")
Build 'RetooledDormantQuads.dll.koepayload' @('src/retooled/terrain/RetooledDormantQuads.cs',
    'src/stock-features/pqs-dormant-buffers/PqsDormantBuffers.cs', "$integration/MethodContract.cs")
Build 'GreyMapFeature.dll.koepayload' ((SourceFiles 'src/stock-features/packed-map-rgb-read-reuse' @(
    'MapStorageCacheFeature', 'PackedGreyMap', 'PackedMapStorage', 'BiomePalette', 'IPackedRgbMap')) + @("$integration/MethodContract.cs"))
Build 'PartSetPullFeature.dll.koepayload' ((SourceFiles 'src/stock-features/deltav-priority-fuel-withdrawal' @(
    'PartSetPullFeature', 'PartSetPullMath', 'FuelPullMath')) + @("$integration/MethodContract.cs"))
Build 'ModuleSlotFeature.dll.koepayload' @('src/stock-features/validated/ModuleSlotFeature.cs', "$integration/MethodContract.cs")
Build 'FuelTotalsFeature.dll.koepayload' @('src/stock-features/validated/FuelTotalsFeature.cs',
    'src/stock-features/validated/FuelTotalsMath.cs', "$integration/MethodContract.cs")
Build 'ConfigStorageCompactionFeature.dll.koepayload' @('src/stock-features/config-list-capacity/ConfigStorageCompactionFeature.cs')
Build 'RetooledEnginePose.dll.koepayload' @('src/retooled/flight-passes/RetooledEnginePose.cs', "$integration/MethodContract.cs")
Build 'RetooledEventPaths.dll.koepayload' @('src/retooled/flight-passes/RetooledEventPaths.cs', "$integration/MethodContract.cs")
Build 'RetooledPrefabFx.dll.koepayload' @('src/retooled/RetooledPrefabFx.cs', "$integration/MethodContract.cs")
Build 'CrewPauseFeature.dll.koepayload' ((SourceFiles 'src/flight-crew' @('CrewPauseFeature',
    'CrewSpawnPreparation', 'CrewTransferRefresh', 'PortraitFirstFrame')) + @($options))
Build 'DragCubeFastFeature.dll.koepayload' ((SourceFiles 'src/stock-features/drag-cube-fused' @(
    'DragCubeFastFeature', 'DragCubeFastMath', 'DragSurfaceMath', 'DragPowCache')) + @("$integration/MethodContract.cs"))

$waterfall = Join-Path $ModdedGameData 'Waterfall/Plugins/Waterfall.dll'
$files = (SourceFiles 'src/waterfall' @('WaterfallCompatibility', 'WaterfallMaterialLifetime',
    'WaterfallNumericKernels', 'WaterfallLoopKernels', 'MaterialBatchRuntime', 'MaterialBatchBridge')) +
    @($options, 'src/rendering/UnixNativeLibrary.cs')
Build 'KOE.Retooled.Waterfall.dll.koepayload' $files 'KOE_RETOOLED,KOE_WATERFALL_COMPAT' @("/r:$waterfall")

$files = (SourceFiles $integration @('FlightModCompatibility', 'FarForceAtoms', 'FarForceKernels',
    'MethodContract')) + @("$lifetime/FarWorkerLifetime.cs", 'src/retooled/RetooledFarVoxelPool.cs', $options)
Build 'KOE.Retooled.Far.dll.koepayload' $files 'KOE_RETOOLED,KOE_RETOOLED_STABLE_FAR'

$firefly = Join-Path $ModdedGameData 'Firefly/Plugins/Firefly.dll'
$fireflyApi = Join-Path $ModdedGameData 'FireflyAPI/Plugins/FireflyAPI.dll'
$files = (SourceFiles 'src/firefly' @('FireflyIdleFix', 'FireflyBoundsMeshes', 'EnvelopeCommands',
    'GlobalCommandCache', 'StockTrailGate', 'NativeDepth', 'DepthLighting', 'TufxDepthShader')) + @($runtime, $options,
    'src/retooled/firefly/FireflyIntegration.cs', "$lifetime/FireflyPartialUnloadLifetime.cs",
    "$integration/MethodContract.cs")
Build 'KOE.Retooled.Firefly.dll.koepayload' $files 'KOE_RETOOLED,KOE_RETOOLED_STABLE_FIREFLY' @("/r:$firefly", "/r:$fireflyApi")

$parallax = Join-Path $ModdedGameData 'ParallaxContinued/Plugins/ParallaxContinued.dll'
$loader = Join-Path $ModdedGameData 'KSPTextureLoader/Plugins/KSPTextureLoader.dll'
$files = SourceFiles $integration @('ParallaxBundleSource', 'ParallaxDistantMips',
    'ParallaxFarTextureResidency', 'ParallaxRelease', 'ParallaxReleasedTextureBindings',
    'ParallaxScatterResidency', 'ParallaxScatterShaderPrewarm', 'ParallaxSettings',
    'ParallaxSharedScatterMeshes', 'ParallaxStockTextureAudit', 'ParallaxStockTextureIntegration',
    'ParallaxUvPoolLimit', 'ScatterResidencyPolicy', 'StockGasGiantMaterialSlots',
    'StockGalaxyCubemap', 'StockScaledTextureDefinition', 'StockScaledTextureSource')
Build 'KOE.Retooled.Parallax.dll.koepayload' $files 'KOE_RETOOLED,SOE_PARALLAX_RELEASE,KOE_SHARED_STOCK,KOE_RETOOLED_STABLE_SKYBOX,KOE_RETOOLED_STABLE_SCATTER' `
    @("/r:$parallax", "/r:$loader", "/r:$Output/KOE.Retooled.StockResidency.dll")

if ($BuildNative) {
    $vs = & 'C:/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe' -latest -products '*' `
        -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { throw 'Visual C++ x64 tools are required for the optional native projection build' }
    & (Join-Path $vs 'Common7/Tools/Launch-VsDevShell.ps1') -SkipAutomaticLocation -Arch amd64 -HostArch amd64 | Out-Null
    $nativeSource = Join-Path $repository 'src/settings-and-integrations/KoeHeatProjection.cpp'
    & cl.exe /nologo /O2 /fp:strict /MT /EHsc /LD /DKOE_RETOOLED_PROJECTION $nativeSource "/Fo$Output/" `
        /link "/out:$Output/KoeRetooledHeatProjection.dll.bin" "/implib:$Output/KoeRetooledHeatProjection.lib"
    if ($LASTEXITCODE -ne 0) { throw 'Retooled native projection compilation failed' }
}
