[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Managed,
    [Parameter(Mandatory)][string] $Firefly,
    [Parameter(Mandatory)][string] $FireflyAPI,
    [Parameter(Mandatory)][string] $Harmony,
    [Parameter(Mandatory)][string] $Output
)

$ErrorActionPreference = 'Stop'
$Managed = (Resolve-Path -LiteralPath $Managed).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$references = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll', 'Assembly-CSharp.dll',
    'UnityEngine.CoreModule.dll', 'UnityEngine.MathematicsModule.dll', 'UnityEngine.ParticleSystemModule.dll',
    'UnityEngine.AssetBundleModule.dll'
) | ForEach-Object { '/reference:' + (Join-Path $Managed $_) }
$references += @($Firefly, $FireflyAPI, $Harmony) | ForEach-Object {
    '/reference:' + (Resolve-Path -LiteralPath $_).Path
}

$sources = @('FireflyIdleFix', 'FireflyBoundsMeshes', 'EnvelopeCommands', 'GlobalCommandCache', 'StockTrailGate',
    'NativeDepth', 'DepthLighting', 'TufxDepthShader') |
    ForEach-Object { Join-Path $repository "src/firefly/$_.cs" }
$sources += Join-Path $PSScriptRoot 'FireflyIntegration.cs'
$sources += Join-Path $PSScriptRoot '../RetooledOptions.cs'
$sources += Join-Path $PSScriptRoot '../RetooledRuntime.cs'
$sources += Join-Path $repository 'src/resource-lifetime/FireflyPartialUnloadLifetime.cs'
$sources += Join-Path $repository 'src/settings-and-integrations/MethodContract.cs'
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Output) | Out-Null
$compilerOptions = @('/nologo', '/noconfig', '/nostdlib', '/target:library', '/optimize+', '/define:KOE_RETOOLED')
& $compiler $compilerOptions "/out:$Output" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Retooled Firefly compilation failed ($LASTEXITCODE)" }
