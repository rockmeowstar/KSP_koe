[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Managed,
    [Parameter(Mandatory)][string] $ModdedGameData,
    [Parameter(Mandatory)][string] $Harmony,
    [Parameter(Mandatory)][string] $Options,
    [Parameter(Mandatory)][string] $Output
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$paths = @($Managed, $ModdedGameData, $Harmony, $Options) | ForEach-Object { (Resolve-Path -LiteralPath $_).Path }
$Managed, $ModdedGameData, $Harmony, $Options = $paths
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([^ ]+) \[(.+)\]$') { throw 'A .NET SDK is required.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$refs = @('mscorlib.dll','System.dll','System.Core.dll','Assembly-CSharp.dll',
    'UnityEngine.UI.dll','KSPAssets.dll') | ForEach-Object { "/r:$Managed/$_" }
$refs += Get-ChildItem -LiteralPath $Managed -File -Filter 'UnityEngine.*Module.dll' |
    ForEach-Object { "/r:$($_.FullName)" }
$refs += "/r:$Harmony"
$flags = @('/nologo','/noconfig','/nostdlib+','/target:library','/unsafe','/optimize+','/langversion:7.3','/nowarn:0618')

function Sources([string] $Directory, [string[]] $Names) {
    $Names | ForEach-Object { "$root/src/$Directory/$_.cs" }
}

function Build([string] $Name, [string[]] $Files, [string] $Defines = 'TRACE', [string[]] $Extra = @()) {
    $assemblyName = $Name -replace '\.bin$', ''
    & dotnet $compiler $flags $refs $Extra "/define:$Defines" "/out:$Output/$assemblyName" $Files
    if ($LASTEXITCODE) { throw "Build failed for $Name" }
    if ($Name -ne $assemblyName) { Move-Item "$Output/$assemblyName" "$Output/$Name" -Force }
}

$settings = 'settings-and-integrations'
$files = (Sources $settings @('KoeStockTextureStartup','StockTextureSlotOwnership','KoeTextureReplacement',
    'StockScaledTextureResidency','StockScaledTextureDefinition','StockScaledTextureSource','StockPqsFarBuildBudget',
    'StockPqsFixedPoint','StockPqsMapPrewarm','StockDormantPartTextures','StockFallbackAtlasResidency',
    'StockSceneryRenderers','DesktopGraphics')) + @("$root/src/gpu/StockTextureCatalogAdmission.cs")
Build 'KOE.StockTextureResidency.dll' $files 'KOE_STOCK_RESIDENCY'

$files = Sources $settings @('ParallaxBundleSource','ParallaxDistantMips','ParallaxFarTextureResidency','ParallaxRelease',
    'ParallaxReleasedTextureBindings','ParallaxScatterResidency','ParallaxScatterShaderPrewarm','ParallaxSettings',
    'ParallaxSharedScatterMeshes','ParallaxStockTextureAudit','ParallaxStockTextureIntegration','ParallaxUvPoolLimit',
    'ScatterResidencyPolicy','StockGasGiantMaterialSlots','StockGalaxyCubemap','StockScaledTextureDefinition',
    'StockScaledTextureSource')
$parallax = Join-Path $ModdedGameData 'ParallaxContinued/Plugins/ParallaxContinued.dll'
$textureLoader = Join-Path $ModdedGameData 'KSPTextureLoader/Plugins/KSPTextureLoader.dll'
Build 'StockOverEngineering.ParallaxResidency.dll.bin' $files 'SOE_PARALLAX_RELEASE,KOE_SHARED_STOCK' `
    @("/r:$parallax", "/r:$textureLoader", "/r:$Output/KOE.StockTextureResidency.dll")

$occlusion = 'stock-features/thermal-corner-projection-avx2'
Build 'OcclusionProjectFeature.dll.bin' @("$root/src/$occlusion/OcclusionProjectFeature.cs",
    "$root/src/$occlusion/NativeOcclusionProject.cs", "$root/src/$occlusion/OcclusionRotationPlane.cs",
    "$root/src/rendering/UnixNativeLibrary.cs")
Build 'VertexBindingsFeature.dll.bin' @("$root/src/stock-features/validated/VertexBindingsFeature.cs",
    "$root/src/rendering/UnixNativeLibrary.cs")

$files = Sources 'firefly' @('AtomicCalls','DepthLighting','EnvelopeCommands','EnvelopeGlobalDedup','EnvelopePassOracle',
    'FireflyBoundsMeshes','FireflyIdleFix','GlobalCommandCache','NativeDepth','StockTrailGate','TufxDepthShader')
$firefly = Join-Path $ModdedGameData 'Firefly/Plugins/Firefly.dll'
$fireflyApi = Join-Path $ModdedGameData 'FireflyAPI/Plugins/FireflyAPI.dll'
Build 'StockOverEngineering.Firefly.Runtime.dll' $files 'KOE_FIREFLY_106_OPTIMIZED' `
    @("/r:$firefly", "/r:$fireflyApi", "/r:$Options")
Build 'StockOverEngineering.Firefly.dll' (Sources 'firefly' @('FireflyPortLoader')) 'TRACE' `
    @("/r:$Options", "/resource:$Output/StockOverEngineering.Firefly.Runtime.dll,FireflyRuntime")
