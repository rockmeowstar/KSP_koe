[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Managed,
    [Parameter(Mandatory)][string] $Output
)

$ErrorActionPreference = 'Stop'
$Managed = (Resolve-Path -LiteralPath $Managed).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Visual experiment output already exists: $Output" }
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$original = Join-Path $repository 'GameData/KerbalOverEngineering/PluginData/VisualBugfixes'
$releaseHashes = @{
    'SoeVisualBugfixes.bin' = '22A64C89BE9900DA0547F21F99625D5E67D3C61E50B62BA219B834F8D9F779D5'
    'WetSurfaceSlopeFix.koepatch' = '460F23F44F3E18DF3FE2D66EC19327D250CB4D68BCF11D6305BA6D6B75A694E9'
    'AtmosphereHorizonFix.koepatch' = 'DBF71FA8DEC28C3E4796F3A159C6AFCAD8533B8781365724D238BFFF8C4A5103'
}
foreach ($name in $releaseHashes.Keys) {
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $original $name)).Hash
    if ($hash -ne $releaseHashes[$name]) { throw "Visual experiment requires the 0.17.3 artifact: $name" }
}

$candidate = Join-Path $Output 'GameData/KerbalOverEngineering'
$plugins = Join-Path $candidate 'Plugins'
$visual = Join-Path $candidate 'PluginData/VisualBugfixes'
New-Item -ItemType Directory -Path $plugins,$visual | Out-Null

$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$references = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll',
    'Assembly-CSharp.dll', 'UnityEngine.CoreModule.dll') | ForEach-Object { '/reference:' + (Join-Path $Managed $_) }
$sources = @(
    (Join-Path $repository 'src/settings-and-integrations/VisualBugfixes.cs'),
    (Join-Path $repository 'src/rendering/UnixNativeLibrary.cs'),
    (Join-Path $PSScriptRoot 'CloudStartupOptions.cs'),
    (Join-Path $PSScriptRoot '../RetooledOptions.cs'),
    (Join-Path $PSScriptRoot '../RetooledRuntime.cs')
)
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ '/define:KOE_RETOOLED_CLOUD_VISUAL' `
    "/out:$plugins/KOE.Retooled.CloudVisual.dll" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Retooled Cloud Visual compilation failed ($LASTEXITCODE)" }

foreach ($name in @($releaseHashes.Keys) + @('LICENSE-KOE.txt', 'LICENSE-DxbcHash.txt', 'LICENSE-MinHook.txt')) {
    $target = if ($name -eq 'SoeVisualBugfixes.bin') { 'SoeVisualBugfixes.koepayload' } else { $name }
    Copy-Item -LiteralPath (Join-Path $original $name) -Destination (Join-Path $visual $target)
}
