[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Managed,
    [Parameter(Mandatory)][string] $Output,
    [string[]] $StockModules = @(),
    [string] $StockTextureCatalog,
    [string] $Waterfall,
    [string] $WaterfallNativeBatchPilot,
    [string] $Firefly,
    [string] $FireflyAPI,
    [string] $RetooledD3D11Pilot,
    [switch] $RetooledPointLightsPilot,
    [switch] $RetooledUniformAudit,
    [string] $RetooledShadowPilot,
    [string] $Parallax,
    [string] $TextureLoader,
    [string] $Harmony,
    [switch] $Far,
    [switch] $Cloud,
    [switch] $CloudVisualPilot,
    [switch] $CompanionMods,
    [switch] $Menu,
    [switch] $ReStock,
    [switch] $D3D11VertexBindings,
    [string] $D3D11TextureCachePilot,
    [switch] $OptInD3D11TextureCache,
    [switch] $StockUploadLifetimePilot,
    [switch] $VerifiedFontBackingPilot,
    [switch] $CraftLinkIndex,
    [switch] $FlightPassesPilot,
    [switch] $StockLifecycle
)

$ErrorActionPreference = 'Stop'
$Managed = (Resolve-Path -LiteralPath $Managed).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $Output) {
    throw "Candidate output already exists: $Output"
}

$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$original = Join-Path $repository 'GameData/KerbalOverEngineering/PluginData'
if ($D3D11VertexBindings -and $StockModules -notcontains 'vertex-bindings') {
    $StockModules += 'vertex-bindings'
}
$modules = @{}
foreach ($line in [IO.File]::ReadAllLines((Join-Path $original 'modules.tsv'))) {
    $fields = $line.Split([char]9)
    if ($fields.Length -ge 5) { $modules.Add($fields[0], $fields) }
}
foreach ($module in $StockModules) {
    if (!$modules.ContainsKey($module)) { throw "Unknown stock module: $module" }
    if ($module -eq 'vertex-bindings' -and !$D3D11VertexBindings) {
        throw 'Vertex bindings require the explicit D3D11 adapter switch.'
    }
    $fields = $modules[$module]
    if ($fields[3] -or ($fields.Length -gt 5 -and $fields[5])) {
        throw "Module needs a dedicated Retooled adapter: $module"
    }
}
if ($StockTextureCatalog) {
    $StockTextureCatalog = (Resolve-Path -LiteralPath $StockTextureCatalog).Path
}
if ($WaterfallNativeBatchPilot -and !$Waterfall) { throw 'The Unity 6 batch pilot needs Waterfall.dll.' }
if ([bool]$Firefly -ne [bool]$FireflyAPI) { throw 'Pass both Firefly.dll and FireflyAPI.dll.' }
if ($RetooledD3D11Pilot -and !$Firefly -and !$RetooledPointLightsPilot -and !$RetooledUniformAudit) { throw 'Select a Direct3D 11 pilot feature.' }
if (($RetooledPointLightsPilot -or $RetooledUniformAudit) -and !$RetooledD3D11Pilot) { throw 'Build and pass the Retooled Direct3D 11 pilot first.' }
if ([bool]$Parallax -ne [bool]$TextureLoader -or ($Parallax -and !$StockTextureCatalog)) {
    throw 'The Parallax adapter needs Parallax, Retooled KSPTextureLoader and the rebuilt stock catalog.'
}
$stockMath = @{
    'buoyancy-pose' = 'buoyancy-local-pose/BuoyancyPoseFeature.cs'
    'resource-mass' = 'resource-mass-ordered-list/ResourceMassFeature.cs'
}
$selectedMath = @($StockModules | Where-Object { $stockMath.ContainsKey($_) })
if ($StockTextureCatalog -or $StockLifecycle -or $Waterfall -or $Far -or $Firefly -or $Parallax -or $Cloud -or
    $CompanionMods -or $FlightPassesPilot -or $ReStock -or $CraftLinkIndex -or $selectedMath.Count) {
    if (!$Harmony) { throw 'Pass the installed 0Harmony.dll to build the selected adapters.' }
}
if ($Harmony) {
    $Harmony = (Resolve-Path -LiteralPath $Harmony).Path
}

$dataRoot = Join-Path $Output 'GameData/KerbalOverEngineering'
$plugins = Join-Path $dataRoot 'Plugins'
$data = Join-Path $dataRoot 'PluginData'
$payloads = Join-Path $data 'Payloads'
New-Item -ItemType Directory -Path $plugins,$payloads | Out-Null

$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$references = @('mscorlib.dll', 'netstandard.dll', 'Assembly-CSharp.dll', 'UnityEngine.CoreModule.dll') |
    ForEach-Object { '/reference:' + (Join-Path $Managed $_) }
$sources = @('RetooledRuntime.cs', 'RetooledBootstrap.cs', 'RetooledStockModules.cs', 'RetooledOptionalModules.cs',
    'RetooledOptions.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$sources += Join-Path $repository 'src/settings-and-integrations/OptimizationSettings.cs'
if ($Parallax) {
    $sources += Join-Path $PSScriptRoot 'parallax/RetooledParallaxStartup.cs'
    $sources += Join-Path $repository 'src/settings-and-integrations/DesktopGraphics.cs'
}
if ($StockUploadLifetimePilot) {
    $sources += Join-Path $repository 'src/core/StockAssetCpuLifetime.cs'
}
if ($D3D11TextureCachePilot) {
    $gpu = Join-Path $data 'StockD3D11'
    New-Item -ItemType Directory -Path $gpu | Out-Null
    Copy-Item -LiteralPath (Resolve-Path -LiteralPath $D3D11TextureCachePilot).Path `
        -Destination (Join-Path $gpu 'SoeTextureCacheD3D11.dll')
    foreach ($catalog in @('stock-render-texture-catalog.tsv', 'stock-worker-texture-catalog.tsv')) {
        Copy-Item -LiteralPath (Join-Path $original $catalog) -Destination $gpu
    }
    Copy-Item -LiteralPath (Join-Path $original 'VisualBugfixes/LICENSE-MinHook.txt') `
        -Destination (Join-Path $gpu 'LICENSE-MinHook.txt')
    $sources += Join-Path $PSScriptRoot 'gpu/RetooledTextureCache.cs'
}
$bridgeDefines = if ($D3D11TextureCachePilot) { '/define:KOE_RETOOLED,KOE_RETOOLED_D3D11_CACHE' } else { '/define:KOE_RETOOLED' }
if ($D3D11TextureCachePilot -and $OptInD3D11TextureCache) { $bridgeDefines += ',KOE_RETOOLED_D3D11_OPT_IN' }
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ $bridgeDefines "/out:$plugins/KOE.Retooled.dll" $references "/reference:$(Join-Path $Managed 'System.Core.dll')" $sources
if ($LASTEXITCODE -ne 0) { throw "Retooled bridge compilation failed ($LASTEXITCODE)" }

$manifest = foreach ($module in $StockModules) {
    $fields = $modules[$module]
    # Keep private assemblies out of the Kopernicus *.bin asset scanner.
    $payloadName = [IO.Path]::ChangeExtension($fields[1], '.koepayload')
    if ($stockMath.ContainsKey($module)) {
        $mathReferences = $references + @('System.dll', 'System.Core.dll', 'UnityEngine.PhysicsModule.dll',
            'UnityEngine.UI.dll', 'UnityEngine.MathematicsModule.dll').
            ForEach({ '/reference:' + (Join-Path $Managed $_) })
        $mathSource = Join-Path $repository "src/stock-features/$($stockMath[$module])"
        & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ '/define:KOE_RETOOLED' `
            "/out:$payloads/$payloadName" "/reference:$Harmony" $mathReferences $mathSource | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Retooled stock mathematics compilation failed for $module ($LASTEXITCODE)" }
    } else {
        Copy-Item -LiteralPath (Join-Path $original "Payloads/$($fields[1])") -Destination (Join-Path $payloads $payloadName)
    }
    @($fields[0], $payloadName, $fields[2], $fields[4]) -join "`t"
}
[IO.File]::WriteAllLines((Join-Path $data 'retooled-modules.tsv'), [string[]]@($manifest))
if ($CraftLinkIndex) {
    $craftReferences = $references + @('System.dll', 'System.Core.dll', 'UnityEngine.UI.dll').
        ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $craftSources = @((Join-Path $repository 'src/legacy-components/stock/CraftLinkFix/CraftLinkFix.cs'),
        (Join-Path $PSScriptRoot 'RetooledRuntime.cs'), (Join-Path $PSScriptRoot 'RetooledOptions.cs'))
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /define:KOE_RETOOLED `
        "/out:$plugins/KOE.Retooled.CraftLinks.dll" "/reference:$Harmony" $craftReferences $craftSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled craft linking compilation failed ($LASTEXITCODE)" }
}
if ($D3D11VertexBindings) {
    Copy-Item -LiteralPath (Join-Path $original 'Payloads/SoeVertexBindings.dll') -Destination $payloads
}
if ($FlightPassesPilot) {
    & (Join-Path $PSScriptRoot 'flight-passes/Build-RetooledFlightPasses.ps1') -Managed $Managed -Harmony $Harmony `
        -Output (Join-Path $payloads 'KOE.Retooled.FlightPasses.dll.koepayload')
    $entry = @('flight-shock-tangent', 'KOE.Retooled.FlightPasses.dll.koepayload',
        'Koe.Retooled.RetooledShockTangent', 'options.cfg') -join "`t"
    [IO.File]::AppendAllLines((Join-Path $data 'retooled-modules.tsv'), [string[]]@($entry))
}

if ($StockTextureCatalog) {
    $textureReferences = $references + @(
        'System.dll', 'System.Core.dll', 'UnityEngine.UI.dll',
        'UnityEngine.TextRenderingModule.dll', 'Unity.Collections.dll',
        'UnityEngine.ImageConversionModule.dll', 'UnityEngine.ManagedKernelModule.dll',
        'UnityEngine.MathematicsModule.dll'
    ).ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $integration = Join-Path $repository 'src/settings-and-integrations'
    $textureSources = @(
        'KoeStockTextureStartup', 'StockTextureSlotOwnership', 'KoeTextureReplacement', 'DesktopGraphics',
        'StockScaledTextureResidency', 'StockScaledTextureDefinition', 'StockScaledTextureSource',
        'StockPqsFarBuildBudget', 'StockPqsFixedPoint', 'StockPqsMapPrewarm',
        'StockDormantPartTextures', 'StockFallbackAtlasResidency', 'StockSceneryRenderers'
    ).ForEach({ Join-Path $integration "$_.cs" })
    $textureSources += Join-Path $repository 'src/gpu/StockTextureCatalogAdmission.cs'
    $textureSources += Join-Path $PSScriptRoot 'RetooledRuntime.cs'
    $textureSources += Join-Path $PSScriptRoot 'RetooledOptions.cs'
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /nowarn:0618 `
        '/define:KOE_STOCK_RESIDENCY,KOE_RETOOLED' "/out:$plugins/KOE.Retooled.StockResidency.dll" `
        "/reference:$Harmony" $textureReferences $textureSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled texture residency compilation failed ($LASTEXITCODE)" }
    $catalogDir = Join-Path $data 'Parallax'
    New-Item -ItemType Directory -Path $catalogDir | Out-Null
    Copy-Item -LiteralPath $StockTextureCatalog -Destination (Join-Path $catalogDir 'stock-textures.tsv')
}

if ($VerifiedFontBackingPilot) {
    $fontReferences = $references + @('System.dll', 'System.Core.dll', 'UnityEngine.ManagedKernelModule.dll',
        'Unity.Collections.dll', 'UnityEngine.UI.dll', 'UnityEngine.TextCoreTextEngineModule.dll').
        ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $fontReferences += "/reference:retooledTmp=$Managed/Unity.TextMeshPro.dll"
    $fontSources = @((Join-Path $repository 'src/resource-lifetime/VerifiedFontAtlasMemory.cs'),
        (Join-Path $PSScriptRoot 'RetooledRuntime.cs'), (Join-Path $PSScriptRoot 'RetooledOptions.cs'))
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /unsafe /define:KOE_RETOOLED `
        "/out:$plugins/KOE.Retooled.VerifiedFontBacking.dll" $fontReferences $fontSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled font backing compilation failed ($LASTEXITCODE)" }
    Copy-Item -LiteralPath (Join-Path $original 'font-atlases.tsv') -Destination $data
}

if ($StockLifecycle) {
    $lifecycleReferences = $references + @('System.dll', 'System.Core.dll',
        'UnityEngine.UIModule.dll', 'UnityEngine.UI.dll', 'UnityEngine.PhysicsModule.dll',
        'UnityEngine.AudioModule.dll').ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $core = Join-Path $repository 'src/core'
    $lifecycleSources = @('FlightUiLifecycle.cs', 'SaveLoad.cs', 'SaveText.cs', 'FlightResourceLifetime.cs',
        'FlightManagedLifetime.cs', 'FlightAuxiliaryLifetime.cs', 'FlightPatchOwnership.cs').
        ForEach({ Join-Path $core $_ })
    $lifecycleSources += Join-Path $PSScriptRoot 'RetooledRuntime.cs'
    $lifecycleSources += Join-Path $PSScriptRoot 'RetooledOptions.cs'
    $lifecycleSources += Join-Path $PSScriptRoot 'RetooledStableContract.cs'
    $lifecycleSources += Join-Path $repository 'src/settings-and-integrations/MethodContract.cs'
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ '/define:KOE_RETOOLED' `
        "/out:$plugins/KOE.Retooled.StockLifecycle.dll" "/reference:$Harmony" $lifecycleReferences $lifecycleSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled stock lifecycle compilation failed ($LASTEXITCODE)" }
}

if ($Harmony) {
    $portraitReferences = $references + @('System.Core.dll', 'UnityEngine.UIModule.dll', 'UnityEngine.UI.dll').
        ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $portraitSources = @('RetooledRuntime.cs', 'RetooledOptions.cs', 'RetooledPortraits.cs').
        ForEach({ Join-Path $PSScriptRoot $_ })
    $portraitSources += Join-Path $repository 'src/flight-crew/PortraitFirstFrame.cs'
    $portraitSources += Join-Path $PSScriptRoot 'RetooledStableContract.cs'
    $portraitSources += Join-Path $repository 'src/settings-and-integrations/MethodContract.cs'
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ '/define:KOE_RETOOLED' `
        "/out:$plugins/KOE.Retooled.Portraits.dll" "/reference:$Harmony" $portraitReferences $portraitSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled portrait compilation failed ($LASTEXITCODE)" }
}

if ($Waterfall) {
    $Waterfall = (Resolve-Path -LiteralPath $Waterfall).Path
    $waterfallReferences = $references + @('System.dll', 'System.Core.dll', 'UnityEngine.UI.dll').
        ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $waterfallRoot = Join-Path $repository 'src/waterfall'
    $waterfallSources = @('WaterfallCompatibility', 'WaterfallMaterialLifetime', 'WaterfallNumericKernels',
        'WaterfallLoopKernels', 'MaterialBatchRuntime', 'MaterialBatchBridge').
        ForEach({ Join-Path $waterfallRoot "$_.cs" })
    $waterfallSources += Join-Path $PSScriptRoot 'RetooledOptions.cs'
    $waterfallSources += Join-Path $repository 'src/rendering/UnixNativeLibrary.cs'
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /unsafe `
        '/define:KOE_RETOOLED,KOE_WATERFALL_COMPAT' "/out:$payloads/KOE.Retooled.Waterfall.dll.koepayload" `
        "/reference:$Harmony" "/reference:$Waterfall" $waterfallReferences $waterfallSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled Waterfall compilation failed ($LASTEXITCODE)" }
    if ($WaterfallNativeBatchPilot) {
        Copy-Item -LiteralPath $WaterfallNativeBatchPilot -Destination (Join-Path $payloads 'WaterfallMaterialBatch.Unity6.koedata')
    }
}

if ($Far) {
    $farReferences = $references + @('System.dll', 'System.Core.dll', 'UnityEngine.UI.dll',
        'UnityEngine.MathematicsModule.dll').
        ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $integration = Join-Path $repository 'src/settings-and-integrations'
    $farSources = @('FlightModCompatibility', 'FarForceAtoms', 'FarForceKernels', 'MethodContract').
        ForEach({ Join-Path $integration "$_.cs" })
    $farSources += Join-Path $repository 'src/resource-lifetime/FarWorkerLifetime.cs'
    $farSources += Join-Path $PSScriptRoot 'RetooledFarVoxelPool.cs'
    $farSources += Join-Path $PSScriptRoot 'RetooledOptions.cs'
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /nowarn:0618 '/define:KOE_RETOOLED' `
        "/out:$payloads/KOE.Retooled.Far.dll.koepayload" "/reference:$Harmony" $farReferences $farSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled FAR compilation failed ($LASTEXITCODE)" }
}

if ($Firefly) {
    & (Join-Path $PSScriptRoot 'firefly/Build-RetooledFirefly.ps1') -Managed $Managed `
        -Firefly $Firefly -FireflyAPI $FireflyAPI -Harmony $Harmony `
        -Output (Join-Path $payloads 'KOE.Retooled.Firefly.dll.koepayload')
}
if ($RetooledD3D11Pilot) {
    Copy-Item -LiteralPath $RetooledD3D11Pilot -Destination (Join-Path $payloads 'KoeRetooledD3D11.koedata')
}
if ($RetooledPointLightsPilot -or $RetooledUniformAudit) {
    $lights = Join-Path $repository 'src/legacy-components/stock/InstancedPointLights'
    $sources = @((Join-Path $lights 'InstancedPointLights.cs'),
        (Join-Path $PSScriptRoot 'RetooledRuntime.cs'), (Join-Path $PSScriptRoot 'RetooledOptions.cs'))
    $renderReferences = @('System.dll', 'System.Core.dll') | ForEach-Object { '/reference:' + (Join-Path $Managed $_) }
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ '/define:KOE_RETOOLED' "/out:$plugins/KOE.Retooled.PointLights.dll" @references @renderReferences @sources
    if ($LASTEXITCODE -ne 0) { throw "Retooled point-light pilot compilation failed ($LASTEXITCODE)." }
    if ($RetooledPointLightsPilot) {
        foreach ($name in @('light0-vs.shdr','light0-ps.shdr','light1-vs.shdr','light1-ps.shdr')) {
            Copy-Item -LiteralPath (Join-Path $lights "native-assets/$name") -Destination $payloads
        }
    }
}
if ($RetooledShadowPilot) {
    $shadows = Join-Path $repository 'src/legacy-components/stock/ShadowDrawBatching'
    $sources = @((Join-Path $shadows 'ShadowDrawBatching.cs'),
        (Join-Path $PSScriptRoot 'RetooledRuntime.cs'), (Join-Path $PSScriptRoot 'RetooledOptions.cs'))
    $renderReferences = @('System.dll', 'System.Core.dll') | ForEach-Object { '/reference:' + (Join-Path $Managed $_) }
    & $compiler /nologo /noconfig /nostdlib /target:library /optimize+ '/define:KOE_RETOOLED' "/out:$plugins/KOE.Retooled.Shadow.dll" @references @renderReferences @sources
    if ($LASTEXITCODE -ne 0) { throw "Retooled shadow pilot compilation failed ($LASTEXITCODE)." }
    Copy-Item -LiteralPath $RetooledShadowPilot -Destination (Join-Path $payloads 'KoeRetooledShadows.koedata')
    Copy-Item -LiteralPath (Join-Path $shadows 'native-assets/banked-vs.dxbc') -Destination $payloads
}

if ($Parallax) {
    & (Join-Path $PSScriptRoot 'parallax/Build-RetooledParallax.ps1') -Managed $Managed -Output $Output `
        -Harmony $Harmony -Parallax $Parallax -TextureLoader $TextureLoader
}

if ($Cloud) {
    & (Join-Path $PSScriptRoot 'cloud/Build-RetooledCloud.ps1') -Managed $Managed -Harmony $Harmony `
        -Output (Join-Path $plugins 'KOE.Retooled.Cloud.dll')
}
if ($CloudVisualPilot) {
    $visualStage = $Output + '-cloud-visual'
    & (Join-Path $PSScriptRoot 'cloud/Build-RetooledCloudVisual.ps1') -Managed $Managed -Output $visualStage
    $visual = Join-Path $visualStage 'GameData/KerbalOverEngineering'
    Copy-Item -LiteralPath (Join-Path $visual 'Plugins/KOE.Retooled.CloudVisual.dll') -Destination $plugins
    Copy-Item -LiteralPath (Join-Path $visual 'PluginData/VisualBugfixes') -Destination $data -Recurse
}

if ($CompanionMods -or $Menu) {
    $sdk = dotnet --list-sdks | Select-Object -Last 1
    if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'No .NET SDK found' }
    $roslyn = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
}

if ($CompanionMods) {
    $companionReferences = $references + @('System.dll', 'System.Core.dll', 'System.Xml.dll', 'UnityEngine.UI.dll',
        'UnityEngine.UIModule.dll', 'UnityEngine.MathematicsModule.dll').
        ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $integration = Join-Path $repository 'src/settings-and-integrations'
    $companionSources = @('OptionalInteriorPatches.cs', 'FreeIvaInteriorBlock.cs', 'FreeIvaHatchGraph.cs', 'FreeIvaPortalView.cs', 'FreeIvaSpeedReadout.cs', 'CameraToolsToolbar.cs', 'PlanetShineLighting.cs',
        'MethodContract.cs').ForEach({ Join-Path $integration $_ })
    $lifetime = Join-Path $repository 'src/resource-lifetime'
    $companionSources += @('KerbalEngineerReloadLifetime.cs', 'KerbalEngineerSettingsLifetime.cs',
        'ShineFixInteriorLifetime.cs').ForEach({ Join-Path $lifetime $_ })
    $companionSources += @('RetooledRuntime.cs', 'RetooledOptions.cs', 'RetooledCompanionOptions.cs').
        ForEach({ Join-Path $PSScriptRoot $_ })
    dotnet $roslyn /langversion:7.3 /nologo /noconfig /nostdlib /target:library /optimize+ '/define:KOE_RETOOLED' `
        "/out:$plugins/KOE.Retooled.Companions.dll" "/reference:$Harmony" $companionReferences $companionSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled companion mod compilation failed ($LASTEXITCODE)" }
}

if ($Menu) {
    $menuReferences = $references + @('System.dll', 'System.Core.dll', 'UnityEngine.UI.dll').
        ForEach({ '/reference:' + (Join-Path $Managed $_) })
    $menuReferences += Get-ChildItem -LiteralPath $Managed -File -Filter 'UnityEngine.*Module.dll' |
        Where-Object Name -ne 'UnityEngine.CoreModule.dll' | ForEach-Object { '/reference:' + $_.FullName }
    $integration = Join-Path $repository 'src/settings-and-integrations'
    $menuSources = @('OptionsWindow.cs', 'StartupOptions.cs', 'OptimizationSettings.cs', 'MultiCorePhysics.cs', 'RadiantVisibilityGraph.cs', 'AeroPowerCache.cs',
        'ShockConvectionCache.cs', 'RealPriorityFuel.cs', 'CollisionBodyCache.cs', 'FarMeshTransform.cs', 'FarStressCheck.cs',
        'FarCrossFlow.cs', 'FarVoxelPublication.cs', 'FarDebugVoxel.cs', 'FarVoxelEdges.cs').ForEach({ Join-Path $integration $_ })
    $menuSources += Join-Path $integration 'DesktopGraphics.cs'
    $menuSources += Join-Path $PSScriptRoot 'RetooledRuntime.cs'
    $menuSources += Join-Path $PSScriptRoot 'RetooledOptions.cs'
    dotnet $roslyn /langversion:7.3 /nologo /noconfig /nostdlib /target:library /optimize+ /nowarn:0618 '/define:KOE_RETOOLED,SOE_CLOUD_RELEASE' `
        "/out:$plugins/KOE.Retooled.Options.dll" $menuReferences $menuSources
    if ($LASTEXITCODE -ne 0) { throw "Retooled settings menu compilation failed ($LASTEXITCODE)" }
    foreach ($image in @('Close', 'KOE', 'MenuArtwork', 'OptionIcons', 'OptionRow', 'OptionTileGray',
        'OptionTileGreen', 'ScrollbarThumb', 'ScrollbarTrack', 'Sidebar', 'TitlePlate')) {
        Copy-Item -LiteralPath (Join-Path $original "$image.png") -Destination $data
    }
}

Copy-Item -LiteralPath (Join-Path $repository 'LICENSE') -Destination $dataRoot
if ($ReStock) {
    & (Join-Path $PSScriptRoot 'restock/Build-RetooledReStock.ps1') -Managed $Managed -Harmony $Harmony `
        -Output (Join-Path $plugins 'KOE.Retooled.ReStock.dll')
    $restockDirectory = Join-Path $dataRoot 'mod/ReStock'
    New-Item -ItemType Directory -Path $restockDirectory | Out-Null
    foreach ($list in @('KOE.StockModels.restockblacklist', 'KOE.StockTextures.restockblacklist')) {
        Copy-Item -LiteralPath (Join-Path $repository "GameData/KerbalOverEngineering/mod/ReStock/$list") -Destination $restockDirectory
    }
}
if ($Waterfall) {
    $waterfallConfig = Join-Path $dataRoot 'Compatibility/Waterfall'
    New-Item -ItemType Directory -Path $waterfallConfig | Out-Null
    $plumePatch = Join-Path $repository 'GameData/KerbalOverEngineering/Compatibility/Waterfall/WaterfallPlumeTransitions.cfg'
    Copy-Item -LiteralPath $plumePatch -Destination $waterfallConfig
}
$version = [ordered]@{
    NAME = 'KerbalOverEngineering'
    VERSION = [ordered]@{ MAJOR = 0; MINOR = 17; PATCH = 3; BUILD = 0 }
    KSP_VERSION = [ordered]@{ MAJOR = 1; MINOR = 13; PATCH = 0 }
}
$version | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $dataRoot 'KerbalOverEngineering.version') -Encoding ASCII
