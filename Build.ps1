param([string]$GamePath = $env:KSP_ROOT,[string]$ReleaseVersion = '0.16.4',[switch]$ManagedOnly)
$ErrorActionPreference = 'Stop'
if ($ReleaseVersion -notmatch '^\d+\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?$') {
    throw 'Invalid release version'
}
if (-not $GamePath -or -not (Test-Path -LiteralPath (Join-Path $GamePath 'KSP_x64.exe'))) {
    throw 'Specify -GamePath pointing to KSP, or set KSP_ROOT'
}
$projectRoot = $PSScriptRoot
$csharpCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$managedDirectory = Join-Path $GamePath 'KSP_x64_Data\Managed'
$packageRoot = if ($ManagedOnly) { Join-Path $projectRoot 'build\managed' } else { Join-Path $projectRoot 'dist' }
$packageDirectory = Join-Path $packageRoot 'GameData\KerbalOverEngineering'
$buildDirectory = if ($ManagedOnly) { Join-Path $projectRoot 'build\managed-compile' } else { Join-Path $projectRoot 'artifacts\package38-build' }
New-Item -ItemType Directory -Force $packageDirectory,$buildDirectory | Out-Null
$optionsAssembly = Join-Path $packageDirectory 'Plugins\KerbalOverEngineering.Options.dll'
New-Item -ItemType Directory -Force (Split-Path $optionsAssembly) | Out-Null
$compilerReferences = @('/nologo','/optimize+','/unsafe','/target:library',"/reference:$managedDirectory\Assembly-CSharp.dll")
$compilerReferences += Get-ChildItem -LiteralPath $managedDirectory -Filter 'UnityEngine*.dll' | ForEach-Object {
    "/reference:$($_.FullName)"
}
$optionsSources = Get-ChildItem -LiteralPath "$projectRoot\core\Options" -Filter '*.cs' | ForEach-Object {
    $_.FullName
}
$optionsArguments = @()
if ($ManagedOnly) {
    $optionsArguments += '/define:KOE_MANAGED_ONLY'
}
else {
    & "$projectRoot\core\Options\Build-HardwareProbe.ps1" -OutputDirectory "$buildDirectory\hardware"
    $hardwareProbe = "$buildDirectory\hardware\KoeHardwareProbe.dll"
    [IO.File]::WriteAllText("$buildDirectory\hardware\native.manifest",'KoeHardwareProbe.dll '+(Get-FileHash -LiteralPath $hardwareProbe).Hash,[Text.UTF8Encoding]::new($false))
    $optionsArguments += @("/resource:$hardwareProbe,native.file.KoeHardwareProbe.dll", "/resource:$buildDirectory\hardware\native.manifest,native.manifest")
}
& $csharpCompiler @compilerReferences @optionsArguments "/out:$optionsAssembly" @optionsSources
if ($LASTEXITCODE -ne 0) {
    throw 'Options/core compilation failed'
}
$compilerReferences += "/reference:$optionsAssembly"
$compilerReferences += "/reference:$GamePath\GameData\000_Harmony\0Harmony.dll"
if (!$ManagedOnly) {
    $compilerReferences += "/reference:$GamePath\GameData\Firefly\Plugins\Firefly.dll"
    $compilerReferences += "/reference:$GamePath\GameData\FireflyAPI\Plugins\FireflyAPI.dll"
}
# Each payload is resolved only after its options/dependencies pass. Canonical wrapper
# paths overwrite previous module DLLs on an ordinary GameData copy/upgrade.
$modules = @(
    @{
        Path = 'stock/PhysicsWarpPrecisionFix'
        Name = 'KoePhysicsWarpPrecision'
        Keys = 'Stock.PhysicsWarpPrecision'
        Types = 'KoePhysicsWarpPrecision.Bootstrap'
        SharedSources = @('mod/FAR/PhysicsPrecisionFix/PhysicsPrecisionFix.cs')
    },
    @{
        Path = 'stock/ParallelThermalOcclusion'
        Name = 'KoeParallelThermalOcclusion'
        Keys = 'Stock.ParallelThermalOcclusion'
        Types = 'KoeParallelThermalOcclusion.Bootstrap'
    },
    @{
        Path = 'stock/ExhaustSyncFix'
        Name = 'ExhaustSyncFix'
        Keys = 'Stock.ExhaustSync'
        Types = 'ExhaustSyncFix.Bootstrap'
    },
    @{
        Path = 'stock/PropellantRequestFix'
        Name = 'PropellantRequestFix'
        Keys = 'Stock.PropellantMessageCache,Stock.PropellantArgumentReuse,Stock.DeltaVLookup,Stock.SimulatedTransfer'
        Types = 'PropellantRequestFix.Bootstrap'
    },
    @{
        Path = 'stock/ExpansionBufferFix'
        Name = 'ExpansionBufferFix'
        Keys = 'Stock.ExpansionBufferReuse'
        Types = 'ExpansionBufferFix.Bootstrap'
    },
    @{
        Path = 'stock/DdsUploadFix'
        Name = 'DdsUploadFix'
        Keys = 'Stock.DdsDirectUpload,Stock.DdsPrefetch'
        Types = 'DdsUploadFix.Bootstrap'
    },
    @{
        Path = 'stock/CraftLinkFix'
        Name = 'CraftLinkFix'
        Keys = 'Stock.CraftLinkIndex'
        Types = 'CraftLinkFix.Bootstrap'
    },
    @{
        Path = 'stock/DlcCacheFix'
        Name = 'DlcCacheFix'
        Keys = 'Stock.DlcLz4Cache,Stock.DlcEarlyPreparation'
        Types = "DlcCacheFix.Bootstrap`nDlcCacheFix.CacheBuilder"
    },
    @{
        Path = 'stock/PngPipelineFix'
        Name = 'PngPipelineFix'
        Keys = 'Stock.PngPipeline'
        Types = 'PngPipelineFix.Bootstrap'
    },
    @{
        Path = 'stock/LoadingScreenFix'
        Name = 'LoadingScreenFix'
        Keys = 'Stock.ReadySceneReveal'
        Types = 'LoadingScreenFix.Bootstrap'
    },
    @{
        Path = 'stock/DatabaseSchedulerFix'
        Name = 'DatabaseSchedulerFix'
        Keys = 'Stock.DatabaseChildWaitDrain,Stock.DatabaseReadyAsyncDrain,Stock.DatabaseFrameBudget'
        Types = 'DatabaseSchedulerFix.Bootstrap'
    },
    @{
        Path = 'stock/OverlayCameraFix'
        Name = 'KoeOverlayLifetime'
        Keys = 'Stock.OverlayCameraCleanup'
        Types = 'KoeOverlayLifetime.Bootstrap'
    },
    @{
        Path = 'mod/Deferred/SsrLifetimeFix'
        Name = 'KoeSsrLifetime'
        Keys = 'Deferred.SsrResourceCleanup'
        Types = 'KoeSsrLifetime.Bootstrap'
    },
    @{
        Path = 'mod/CameraTools/ToolbarLifetimeFix'
        Name = 'KoeCameraToolsLifetime'
        Keys = 'CameraTools.ToolbarLifetime'
        Types = 'KoeCameraToolsLifetime.Bootstrap'
    },
    @{
        Path = 'mod/Scatterer/ShadowCopyLifetimeFix'
        Name = 'KoeScattererShadowLifetime'
        Keys = 'Scatterer.ShadowCopyLifetime'
        Types = 'KoeScattererShadowLifetime.Bootstrap'
    },
    @{
        Path = 'mod/Scatterer/ScreenCopyFix'
        Name = 'KoeScattererScreenCopy'
        Keys = 'Scatterer.ScreenCopyReuse'
        Types = 'KoeScattererScreenCopy.Bootstrap'
    },
    @{
        Path = 'stock/NativeTextureFix'
        Name = 'NativeTextureFix'
        Keys = 'Stock.NativeTextureEncoder'
        Types = 'NativeTextureFix.Bootstrap'
        EmbeddedEncoder = $true
    },
    @{
        Path = 'stock/PqsNoiseFix'
        Name = 'PqsNoiseFix'
        Keys = 'Stock.PqsNoisePreparation,Stock.PqsPatchStateMemo'
        Types = 'PqsNoiseFix.Bootstrap'
    },
    @{
        Path = 'stock/PortraitFrameFix'
        Name = 'PortraitFrameFix'
        Keys = 'Stock.PortraitFullRate,Stock.PortraitHiddenCull'
        Types = 'KerbalOverEngineering.Portraits.PortraitFrameFix'
    },
    @{
        Path = 'stock/EventPathFix'
        Name = 'KoeEventPathFix'
        Keys = 'Stock.StageListReuse,Stock.EvaTriggerListReuse,Stock.PropellantGaugeLookup'
        Types = 'KoeEventPathFix.Bootstrap'
    },
    @{
        Path = 'stock/FlightUiLifetimeFix'
        Name = 'KoeFlightUiLifetime'
        Keys = 'Stock.FlightUiLifecycle'
        Types = 'KoeFlightUiLifetime.Bootstrap'
    },
    @{
        Path = 'stock/PlanetLaunchReadinessFix'
        Name = 'KoePlanetLaunchReadiness'
        Keys = 'Stock.PlanetLaunchReadiness'
        Types = 'KoePlanetLaunchReadiness.Bootstrap'
    },
    @{
        Path = 'stock/DeltaVReadBatchFix'
        Name = 'KoeDeltaVReadBatchFix'
        Keys = 'Stock.DeltaVReadBatch'
        Types = 'KoeDeltaVReadBatchFix.Bootstrap'
    },
    @{
        Path = 'stock/StageDeltaVFix'
        Name = 'KoeStageDeltaVFix'
        Keys = 'Stock.DeltaVResetIndex'
        Types = 'KoeStageDeltaV.Bootstrap'
    },
    @{
        Path = 'mod/FerramAerospaceResearch/EventPathFix'
        Name = 'KoeFarEventPath'
        Keys = 'FAR.RendererInitDispatch,FAR.HitSortBuffers,FAR.FairingLifecycle,FAR.ColliderOwnerIndex,FAR.RustRendererFilter,FAR.RustRendererSetup,FAR.ExposurePoolReset'
        Types = 'KoeFarEventPath.Bootstrap'
        Native = 'FarFilter'
    },
    @{
        Path = 'mod/FreeIva/RefreshFix'
        Name = 'KoeFreeIvaRefresh'
        Keys = 'FreeIva.HatchConnectionDedup,FreeIva.ForeignVesselRefresh,FreeIva.RendererVisitBuffers'
        Types = 'KoeFreeIvaRefresh.Bootstrap'
    },
    @{
        Path = 'mod/KSPCommunityFixes/CollisionStateFix'
        Name = 'KoeCollisionStateFix'
        Keys = 'KSPCommunityFixes.CollisionStateDedup'
        Types = 'KoeCollisionStateFix.Bootstrap'
    },
    @{
        Path = 'mod/Waterfall/RendererIndexFix'
        Name = 'KoeWaterfallRendererIndex'
        Keys = 'Waterfall.RendererMembershipIndex'
        Types = 'KoeWaterfallRendererIndex.Bootstrap'
    },
    @{
        Path = 'mod/KSPCommunityFixes/DragReductionFix'
        Name = 'KoeDragReduction'
        Keys = 'KSPCommunityFixes.DragGpuReduction'
        Types = 'KoeDragReduction.Bootstrap'
        Native = 'Drag'
    },
    @{
        Path = 'mod/KSPCommunityFixes/EarlyDlcCacheFix'
        Name = 'KoeCfDlcCache'
        Keys = 'KSPCommunityFixes.EarlyDlcCache'
        Types = 'KoeCfDlcCache.Bootstrap'
    },
    @{
        Path = 'mod/EnvironmentalVisualEnhancements/CloudLoopFix'
        Name = 'CloudLoopFix'
        Native = 'Coverage'
        Keys = 'EVE.IntervalGeometryMemo,EVE.LayerOrderMemo,EVE.MaterialSetupDedup,EVE.TexturePrefetch,EVE.DdsDirectUpload,EVE.MenuInitScheduler,EVE.CoverageZeroCull'
        Types = "CloudLoopFix.Bootstrap`nCloudLoopFix.EveTextureBootstrap`nCloudLoopFix.MenuCloudScheduler`nCloudLoopFix.CoverageCull"
    },
    @{
        Path = 'mod/EnvironmentalVisualEnhancements/CurveBakeFix'
        Name = 'EveCurveBakeFix'
        Keys = 'EVE.CurveBakeHoist'
        Types = 'EveCurveBakeFix.Bootstrap'
    },
    @{
        Path = 'mod/ParallaxContinued/TopologyReuseFix'
        Name = 'KoeParallaxTopology'
        Keys = 'ParallaxContinued.CertifiedMeshReuse'
        Types = 'KerbalOverEngineering.ParallaxTopology.Bootstrap'
        Native = 'ParallaxTopology'
    },
    @{
        Path = 'mod/ParallaxContinued/MenuSkyboxFix'
        Name = 'MenuSkyboxFix'
        Keys = 'ParallaxContinued.GpuSkyboxCopy,ParallaxContinued.DdsDirectUpload,ParallaxContinued.BiomeRgbPreparation,ParallaxContinued.LaunchTextureRetention'
        Types = "MenuSkyboxFix.Bootstrap`nMenuSkyboxFix.DdsUploadBootstrap`nMenuSkyboxFix.LaunchBiomePipeline`nMenuSkyboxFix.LaunchTextureRetention"
    },
    @{
        Path = 'mod/Firefly/IdleFix'
        Name = 'FireflyIdleFix'
        Keys = 'Firefly.ZeroStrengthGate,Firefly.DepthLighting,Firefly.GlobalCommandDedup'
        Types = 'FireflyIdleFix.Bootstrap'
    },
    @{
        Path = 'mod/EnvironmentalVisualEnhancements/ShaderCorrectionGuards'
        Name = 'KoeCloudGuards'
        Keys = 'EVE.ShaderCorrectionGuards,EVE.CloudShaderPacking,EVE.CloudMapPacking,EVE.CloudPassFusion,EVE.WetSurfaceSlope,Scatterer.AtmosphereHorizonSeam'
        Types = 'KerbalOverEngineering.CloudGuards.Bootstrap'
        Native = 'Cloud'
    },
    @{
        Path = 'stock/InstancedPointLights'
        Name = 'KoeInstancedPointLights'
        Keys = 'Rendering.InstancedPointLights,Rendering.BlendFactorNormalization'
        Types = 'KerbalOverEngineering.InstancedPointLights.Bootstrap'
        Native = 'Lights'
    },
    @{
        Path = 'stock/ShadowDrawBatching'
        Name = 'KoeShadowDrawBatching'
        Keys = 'Rendering.ShadowDrawBatching'
        Types = 'KerbalOverEngineering.ShadowDrawBatching.Bootstrap'
        Native = 'Shadows'
    },
    @{
        Path = 'stock/FrameGeneration'
        Name = 'KoeFrameGenerationBridge'
        Keys = 'Rendering.FrameGeneration,Rendering.AdaptiveFrameCadence'
        Types = 'KoeFrameGeneration.Bridge'
        Native = 'Frame'
    },
    @{
        Path = 'stock/ShaderConstantUpdates'
        Name = 'KoeShaderConstantUpdates'
        Keys = 'Rendering.ShaderConstantUpdates'
        Types = 'KerbalOverEngineering.ShaderConstants.Bootstrap'
        Native = 'Uniforms'
    },
    @{
        Path = 'stock/RustShaderSubmission'
        Name = 'KoeRustShaderSubmission'
        Keys = 'Rendering.RustShaderSubmission'
        Types = 'KerbalOverEngineering.ShaderSubmission.Bootstrap'
        Native = 'Submission'
    }
)
if ($ManagedOnly) {
    $modules = @($modules | Where-Object { $_.Path.StartsWith('stock/') -and !$_.Native -and !$_.EmbeddedEncoder })
}
else {
    & "$projectRoot/mod/KSPCommunityFixes/DragReductionFix/Build-Native.ps1"
    & "$projectRoot/stock/ShaderConstantUpdates/Build-Native.ps1"
    $farFilterPath = "$projectRoot/mod/FerramAerospaceResearch/EventPathFix"
    $farFilterBuild = Get-Content -LiteralPath "$farFilterPath/native-assets/KoeFarRendererFilter.build.json" -Raw | ConvertFrom-Json
    foreach ($source in $farFilterBuild.sources.PSObject.Properties) {
        if ((Get-FileHash -LiteralPath (Join-Path $farFilterPath $source.Name)).Hash.ToLowerInvariant() -ne $source.Value) {
            throw "FAR Rust filter source changed: $($source.Name); rebuild and validate the native asset"
        }
    }
    if ((Get-FileHash -LiteralPath "$farFilterPath/native-assets/KoeFarRendererFilter.dll").Hash.ToLowerInvariant() -ne $farFilterBuild.binarySha256) {
        throw 'FAR Rust filter native asset differs from its build manifest'
    }
    $coveragePath = "$projectRoot/mod/EnvironmentalVisualEnhancements/CloudLoopFix"
    $coverageBuild = Get-Content -LiteralPath "$coveragePath/native-assets/KoeCoverageKernel.build.json" -Raw | ConvertFrom-Json
    if ((Get-FileHash -LiteralPath "$coveragePath/CoverageKernel.rs" -Algorithm SHA256).Hash.ToLowerInvariant() -ne $coverageBuild.sourceSha256) {
        throw 'Coverage Rust source changed; rebuild and validate the native coverage asset'
    }
    $submissionPath = "$projectRoot/stock/RustShaderSubmission"
    $submissionBuild = Get-Content -LiteralPath "$submissionPath/native-assets/KoeShaderSubmission.build.json" -Raw | ConvertFrom-Json
    foreach ($source in $submissionBuild.sources.PSObject.Properties) {
        if ((Get-FileHash -LiteralPath (Join-Path $submissionPath $source.Name)).Hash.ToLowerInvariant() -ne $source.Value) {
            throw 'Rust submission source changed; rebuild and validate the native submission asset'
        }
    }
    if ((Get-FileHash -LiteralPath "$submissionPath/native-assets/KoeShaderSubmission.dll").Hash.ToLowerInvariant() -ne $submissionBuild.binarySha256) {
        throw 'Rust submission native asset differs from its build manifest'
    }
    $topologyPath = "$projectRoot/mod/ParallaxContinued/TopologyReuseFix"
    $topologyBuild = Get-Content -LiteralPath "$topologyPath/native-assets/KoeParallaxTopology.build.json" -Raw | ConvertFrom-Json
    foreach ($source in $topologyBuild.sources.PSObject.Properties) {
        if ((Get-FileHash -LiteralPath (Join-Path $topologyPath $source.Name)).Hash.ToLowerInvariant() -ne $source.Value) {
            throw 'Parallax topology source changed; rebuild and validate its native asset'
        }
    }
    $nativeFiles = @{
        ParallaxTopology = ,@('KoeParallaxTopology.dll',$topologyBuild.binarySha256)
        Submission = ,@('KoeShaderSubmission.dll',$null)
        Shadows = @(@('KoeShadowBatches.dll','f83d2fd4e151871e38f492308ce92f7a1c50b8b2904d859c9dd4fe8f08483f43'),@('banked-vs.dxbc','074eb3efe15f163e611dda2a3000c7626f0db4eed1ec8f892d054d4688900ca9'))
        Coverage = ,@('KoeCoverageKernel.dll',$coverageBuild.binarySha256)
        Uniforms = ,@('KoeUniformKernel.dll',$null)
        Drag = ,@('KoeDragReduction.dll',$null)
        Cloud = @(
            @('KoeCloudGuard.dll',$null),
            @('base-guarded.koepatch','3bb81eaf2399b844bcab75934f033342ce34db59e3cc0c70838228c204bfd63c'),
            @('top-guarded.koepatch','f80396dea6d9351683a0d2f0e1dd47f6a9e8783d49730e701041a79338ef7290'),
            @('WetSurfaceSlopeFix.koepatch','460f23f44f3e18df3fe2d66ec19327d250cb4d68bcf11d6305ba6d6b75a694e9','mod/EnvironmentalVisualEnhancements/WetSurfaceSlopeFix/native-assets/WetSurfaceSlopeFix.koepatch'),
            @('AtmosphereHorizonFix.koepatch','dbf71fa8dec28c3e4796f3a159c6afcad8533b8781365724d238bfff8c4a5103','mod/Scatterer/AtmosphereHorizonFix/native-assets/AtmosphereHorizonFix.koepatch'))
        Lights = @(@('KSP_x64_Data/Plugins/KoeInstancedLights.dll','b2ebf60be7eb0ea8add7047d3a441cdbad6d69a01c630ca21f96a155859fc3e5'),@('GameData/KerbalOverEngineeringExperiments/InstancedLights/light0-ps.shdr','52f0befe1d3fa291a4bebef94502ef14c162f4a3d86cd579a87da9664249bef7'),@('GameData/KerbalOverEngineeringExperiments/InstancedLights/light0-vs.shdr','18f304a7ebaf6499cde707116f7cda855078b930ae59b750ed6b5b8a0c46e496'),@('GameData/KerbalOverEngineeringExperiments/InstancedLights/light1-ps.shdr','bddc54bcdf16b256e3fdc3eabf6ea7675717597293d40bbfc2deb397878e81c8'),@('GameData/KerbalOverEngineeringExperiments/InstancedLights/light1-vs.shdr','18f304a7ebaf6499cde707116f7cda855078b930ae59b750ed6b5b8a0c46e496'))
        Frame = ,@('KSP_x64_Data/Plugins/KoeFrameGeneration.dll','732fbe935aaef00f1fa4debcec73ea37b45b74921402c7d546c3e520f28155af')
        FarFilter = ,@('KoeFarRendererFilter.dll',$farFilterBuild.binarySha256)
    }
    foreach ($modulePath in @('mod/EnvironmentalVisualEnhancements/ShaderCorrectionGuards')) {
        $assetBuild = Get-Content -LiteralPath "$projectRoot/$modulePath/native-assets/KoeCloudGuard.build.json" -Raw | ConvertFrom-Json
        foreach ($source in $assetBuild.sources.PSObject.Properties) {
            if ((Get-FileHash -LiteralPath (Join-Path "$projectRoot/$modulePath" $source.Name)).Hash.ToLowerInvariant() -ne $source.Value) {
                throw 'Visual shader integration source changed; rebuild its native asset'
            }
        }
        $nativeFiles.Cloud[0][1] = $assetBuild.binarySha256
    }
}
foreach ($module in $modules) {
    $moduleName = $module.Name
    $moduleDirectory = Join-Path $buildDirectory $moduleName
    New-Item -ItemType Directory -Force $moduleDirectory | Out-Null
    $payloadAssembly = Join-Path $moduleDirectory "$moduleName.Runtime.dll"
    $sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot $module.Path) -Filter '*.cs' | ForEach-Object {
            $_.FullName
        })
    $embeddedResources = @()
    foreach ($sharedSource in $module.SharedSources) {
        $sourceFiles += Join-Path $projectRoot $sharedSource
    }
    if ($moduleName -eq 'KoeCfDlcCache') {
        $sourceFiles += @("$projectRoot\stock\DlcCacheFix\CacheStore.cs", "$projectRoot\stock\DlcCacheFix\ModFingerprint.cs")
    }
    if ($module.EmbeddedEncoder) {
        $embeddedResources += "/resource:$projectRoot\artifacts\native-texture-production\NativeTextureEncoder.bin,encoder.bin"
    }
    if ($module.Native) {
        $nativeManifest = @()
        foreach ($nativeEntry in $nativeFiles[$module.Native]) {
            $nativeAsset = Join-Path $projectRoot ($module.Path+'/native-assets/'+(Split-Path $nativeEntry[0] -Leaf))
            if ($nativeEntry.Count -gt 2) { $nativeAsset = Join-Path $projectRoot $nativeEntry[2] }
            $assetHash = (Get-FileHash -LiteralPath $nativeAsset -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($nativeEntry[1] -and $assetHash -ne $nativeEntry[1]) {
                throw "Accepted native identity changed: $nativeAsset"
            }
            $assetName = Split-Path $nativeAsset -Leaf
            $embeddedResources += "/resource:$nativeAsset,native.file.$assetName"
            $nativeManifest += "$assetName $assetHash"
        }
        $manifestPath = Join-Path $moduleDirectory 'native.manifest'
        [IO.File]::WriteAllLines($manifestPath,$nativeManifest,[Text.UTF8Encoding]::new($false))
        $embeddedResources += "/resource:$manifestPath,native.manifest"
    }
    $moduleCompiler = $csharpCompiler
    $moduleReferences = @()
    if ($moduleName -eq 'KoeParallaxTopology') {
        $vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -property installationPath
        $moduleCompiler = Join-Path $vs 'MSBuild/Current/Bin/Roslyn/csc.exe'
        $moduleReferences += "/reference:$GamePath/GameData/ParallaxContinued/Plugins/ParallaxContinued.dll"
        foreach ($name in @('Unity.Mathematics','Unity.Jobs','Unity.Collections')) {
            $moduleReferences += "/reference:$GamePath/GameData/000_KSPBurst/Plugins/$name.dll"
        }
    }
    & $moduleCompiler @compilerReferences @moduleReferences /define:KOE_COVERAGE_PRODUCTION "/out:$payloadAssembly" @embeddedResources @sourceFiles
    if ($LASTEXITCODE -ne 0) {
        throw "Payload build failed: $moduleName"
    }
    $moduleInfo = Join-Path $moduleDirectory 'module.info'
    [IO.File]::WriteAllText($moduleInfo,$module.Keys+"`n"+$module.Types,[Text.UTF8Encoding]::new($false))
    $moduleWrapper = Join-Path $moduleDirectory 'Bootstrap.cs'
    Copy-Item -LiteralPath "$projectRoot\core\Options\ModuleBootstrap.cs.template" -Destination $moduleWrapper
    $outputDirectory = Join-Path $packageDirectory ($module.Path+"/Plugins/$moduleName.dll")
    New-Item -ItemType Directory -Force (Split-Path $outputDirectory) | Out-Null
    & $csharpCompiler @compilerReferences "/out:$outputDirectory" "/resource:$payloadAssembly,module.bin" "/resource:$moduleInfo,module.info" $moduleWrapper
    if ($LASTEXITCODE -ne 0) {
        throw "Wrapper build failed: $moduleName"
    }
}
Copy-Item -LiteralPath "$projectRoot\LICENSE","$projectRoot\LICENSES.md" -Destination $packageDirectory
Copy-Item -LiteralPath "$projectRoot\KerbalOverEngineering.version" -Destination $packageDirectory
New-Item -ItemType Directory -Force "$packageDirectory\licenses" | Out-Null
Copy-Item -Path "$projectRoot\licenses\*" -Destination "$packageDirectory\licenses" -Force
Copy-Item -LiteralPath "$projectRoot\third_party\reshade-api\LICENSE" -Destination "$packageDirectory\licenses\ReShade-API.txt" -Force
. "$projectRoot\core\Packaging.ps1"
if ($ManagedOnly) {
    $zipPath = Join-Path $projectRoot 'dist\KerbalOverEngineering-managed-dev.zip'
    New-Item -ItemType Directory -Force (Split-Path $zipPath) | Out-Null
    $root = 'GameData/KerbalOverEngineering'
    $paths = @("$root/Plugins/KerbalOverEngineering.Options.dll", "$root/LICENSE", "$root/LICENSES.md", "$root/KerbalOverEngineering.version", "$root/licenses")
    $paths += @($modules | ForEach-Object { "$root/$($_.Path)/Plugins/$($_.Name).dll" })
    Write-KoeZip -SourceDirectory $packageRoot -Destination $zipPath -Paths $paths
    Write-Output "Managed build complete: core and $($modules.Count) stock modules. $zipPath"
    return
}
Write-KoeZip -SourceDirectory "$projectRoot\dist" -Destination "$projectRoot\dist\KerbalOverEngineering-$ReleaseVersion.zip" -ExcludePaths @('GameData/KerbalOverEngineering/Options.cfg')
Write-KoeZip -SourceDirectory $projectRoot -Destination "$projectRoot\dist\KerbalOverEngineering-$ReleaseVersion-source.zip" -Paths @(
    'core'
    'stock'
    'mod'
    'third_party/Deferred'
    'third_party/DxbcHash'
    'third_party/minhook'
    'third_party/nvidia-optical-flow-headers'
    'third_party/reshade-api'
    'tests'
    'licenses'
    'LICENSE'
    'LICENSES.md'
    'README.md'
    'RELEASE_NOTES.md'
    'KerbalOverEngineering.version'
    'docs'
    'Build.ps1'
    'Build-PointLights.ps1'
    'artifacts/native-texture-production/NativeTextureEncoder.bin'
    '.gitignore'
    '.gitattributes'
    '.editorconfig'
    '.clang-format'
)
Write-Output "Build complete: core and $($modules.Count) modules; GameData and source ZIPs created."
