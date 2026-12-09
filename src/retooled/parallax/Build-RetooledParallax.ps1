[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Managed,
    [Parameter(Mandatory)][string] $Output,
    [Parameter(Mandatory)][string] $Harmony,
    [Parameter(Mandatory)][string] $Parallax,
    [Parameter(Mandatory)][string] $TextureLoader
)

$ErrorActionPreference = 'Stop'
$Managed = (Resolve-Path -LiteralPath $Managed).Path
$Parallax = (Resolve-Path -LiteralPath $Parallax).Path
$TextureLoader = (Resolve-Path -LiteralPath $TextureLoader).Path
$Harmony = (Resolve-Path -LiteralPath $Harmony).Path
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$original = Join-Path $repository 'GameData/KerbalOverEngineering/PluginData/Parallax'
$candidate = Join-Path $Output 'GameData/KerbalOverEngineering'
$stock = (Resolve-Path -LiteralPath (Join-Path $candidate 'Plugins/KOE.Retooled.StockResidency.dll')).Path
$profile = Join-Path $candidate 'PluginData/Parallax'
$payload = Join-Path $candidate 'PluginData/Payloads/KOE.Retooled.Parallax.dll.koepayload'
$gameAssembly = [Reflection.Assembly]::ReflectionOnlyLoad(
    [IO.File]::ReadAllBytes((Join-Path $Managed 'Assembly-CSharp.dll')))
$gameMvid = $gameAssembly.ManifestModule.ModuleVersionId.ToString()
[IO.File]::WriteAllText((Join-Path $profile 'runtime-mvid.txt'), $gameMvid)
$defines = 'KOE_RETOOLED,SOE_PARALLAX_RELEASE,KOE_SHARED_STOCK'
$galaxyCatalog = 'stock-galaxy-rc41.tsv'
if ($gameMvid -eq '9e7f7a5c-1656-4821-af82-5f418479932b') {
    $defines += ',KOE_RETOOLED_SKYBOX_BC7'
    $galaxyCatalog = 'stock-galaxy-rc38.tsv'
}

$legacyJool = [IO.File]::ReadAllText((Join-Path $original 'jool.tsv')).Trim().Split([char]9)
$relocatedJool = @(
    foreach ($line in [IO.File]::ReadLines((Join-Path $profile 'stock-textures.tsv'))) {
        $row = $line.Split([char]9)
        if ($row.Length -eq 10 -and $row[0] -eq 'swirlsMap' -and $row[4] -eq $legacyJool[3] -and
            $row[9] -eq 'Jool._SwirlRotationControlTexture') { $row -join "`t" }
    }
)
if ($relocatedJool.Length -gt 1) { throw 'Retooled Jool texture catalog is ambiguous.' }

$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$references = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll', 'Assembly-CSharp.dll',
    'UnityEngine.CoreModule.dll', 'UnityEngine.AssetBundleModule.dll', 'UnityEngine.UIModule.dll',
    'UnityEngine.UI.dll', 'UnityEngine.IMGUIModule.dll', 'Unity.Collections.dll',
    'UnityEngine.MathematicsModule.dll', 'UnityEngine.ManagedKernelModule.dll'
) | ForEach-Object { '/reference:' + (Join-Path $Managed $_) }
$references += @($Harmony, $Parallax, $TextureLoader, $stock).ForEach({ '/reference:' + $_ })
$integration = Join-Path $repository 'src/settings-and-integrations'
$sources = @(
    'ParallaxBundleSource', 'ParallaxDistantMips', 'ParallaxFarTextureResidency', 'ParallaxRelease',
    'ParallaxReleasedTextureBindings', 'ParallaxScatterResidency', 'ParallaxScatterShaderPrewarm',
    'ParallaxSettings', 'ParallaxSharedScatterMeshes', 'ParallaxStockTextureAudit',
    'ParallaxStockTextureIntegration', 'ParallaxUvPoolLimit', 'ScatterResidencyPolicy',
    'StockGasGiantMaterialSlots', 'StockGalaxyCubemap', 'StockScaledTextureDefinition', 'StockScaledTextureSource'
) | ForEach-Object { Join-Path $integration "$_.cs" }
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ /nowarn:0618 `
    "/define:$defines" "/out:$payload" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Retooled Parallax compilation failed ($LASTEXITCODE)" }

$indexes = @('bundles.tsv', 'bundle-0.bin', 'bundle-1.bin', 'bundle-2.bin',
             'mip-ranges.tsv', 'distant-mips.tsv', 'Profiles')
foreach ($index in $indexes) {
    Copy-Item -LiteralPath (Join-Path $original $index) -Destination $profile -Recurse
}
# Kopernicus recursively attempts to open GameData *.bin files as Unity bundles.
Get-ChildItem -LiteralPath $profile -Recurse -File -Filter 'bundle-*.bin' | ForEach-Object {
    Rename-Item -LiteralPath $_.FullName -NewName ([IO.Path]::ChangeExtension($_.Name, '.koedata'))
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot $galaxyCatalog) `
    -Destination (Join-Path $profile 'stock-galaxy.tsv')
if ($relocatedJool.Length -eq 1) {
    $row = $relocatedJool[0].Split([char]9)
    $manifest = @($row[1], $row[2], $row[3], $row[4], $legacyJool[4]) -join "`t"
    [IO.File]::WriteAllText((Join-Path $profile 'jool.tsv'), $manifest)
}
