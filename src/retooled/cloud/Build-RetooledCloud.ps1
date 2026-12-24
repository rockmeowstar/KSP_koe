[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Managed,
    [Parameter(Mandatory)][string] $Harmony,
    [Parameter(Mandatory)][string] $Output
)

$ErrorActionPreference = 'Stop'
$Managed = (Resolve-Path -LiteralPath $Managed).Path
$Harmony = (Resolve-Path -LiteralPath $Harmony).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$references = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll', 'Assembly-CSharp.dll',
    'UnityEngine.CoreModule.dll', 'UnityEngine.ManagedKernelModule.dll', 'UnityEngine.AnimationModule.dll',
    'Unity.Collections.dll', 'UnityEngine.MathematicsModule.dll', 'UnityEngine.UI.dll'
) | ForEach-Object { '/reference:' + (Join-Path $Managed $_) }
$references += '/reference:' + $Harmony

$integration = Join-Path $repository 'src/settings-and-integrations'
$sources = @(
    'CloudAlphaNames', 'CloudCompressedBacking', 'CloudPayloadBytes', 'CloudCurveBake', 'CloudDdsMappedStream', 'CloudDdsUpload', 'DesktopGraphics',
    'CloudDensityCurveLength', 'CloudRenderTextureBacking', 'CloudTargetLifetime', 'DeferredSsrFix',
    'EveCurveKernel', 'MethodContract', 'ScattererMotionKernel', 'ScattererMotionMatrices'
) | ForEach-Object { Join-Path $integration "$_.cs" }
$lifetime = Join-Path $repository 'src/resource-lifetime'
$sources += @(
    'CloudMainMenuResidency', 'EveMappedSdfUpload', 'EveParticleCameraLifetime', 'EveParticleHolderLifetime',
    'EveParticleMeshUpload', 'ScattererMappedAtlasUpload', 'ScattererSunflareReloadLifetime'
) | ForEach-Object { Join-Path $lifetime "$_.cs" }
$sources += Join-Path $PSScriptRoot 'CloudStartupOptions.cs'
$sources += Join-Path $PSScriptRoot '../RetooledOptions.cs'
$sources += Join-Path $PSScriptRoot '../RetooledRuntime.cs'

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Output) | Out-Null
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /unsafe `
    '/define:KOE_RETOOLED,SOE_CLOUD_RELEASE' "/out:$Output" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Retooled Cloud Pack compilation failed ($LASTEXITCODE)" }
