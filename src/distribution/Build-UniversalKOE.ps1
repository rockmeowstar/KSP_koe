[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Stock,
    [Parameter(Mandatory)][string] $Retooled,
    [Parameter(Mandatory)][string] $StockManaged,
    [Parameter(Mandatory)][string] $Output
)

$ErrorActionPreference = 'Stop'
$Stock = (Resolve-Path -LiteralPath $Stock).Path
$Retooled = (Resolve-Path -LiteralPath $Retooled).Path
$StockManaged = (Resolve-Path -LiteralPath $StockManaged).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Output already exists: $Output" }

$mod = Join-Path $Output 'GameData/KerbalOverEngineering'
$plugins = Join-Path $mod 'Plugins'
$data = Join-Path $mod 'PluginData'
New-Item -ItemType Directory -Path $plugins,$data | Out-Null

$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$references = @('mscorlib.dll', 'System.dll', 'System.Core.dll',
    'Assembly-CSharp.dll', 'UnityEngine.CoreModule.dll') | ForEach-Object {
    '/reference:' + (Join-Path $StockManaged $_)
}
$sources = @((Join-Path $PSScriptRoot 'RuntimeRouter.cs'), (Join-Path $PSScriptRoot 'RuntimeFiles.cs'),
    (Join-Path $PSScriptRoot '../retooled/RetooledRuntime.cs'))
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ "/out:$plugins/0_KOE.RuntimeRouter.dll" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Runtime router compilation failed ($LASTEXITCODE)." }

function Add-RuntimeFiles([string] $Source, [string] $Name) {
    $target = Join-Path $data "Runtimes/$Name"
    New-Item -ItemType Directory -Path $target | Out-Null
    $list = foreach ($file in (Get-ChildItem -LiteralPath $Source -File -Recurse | Sort-Object FullName)) {
        $relative = $file.FullName.Substring($Source.Length + 1).Replace('\','/')
        $path = Join-Path $target ($relative + '.koefile')
        New-Item -ItemType Directory -Path (Split-Path $path -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $path
        $digest = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$digest`t$relative"
    }
    [IO.File]::WriteAllLines((Join-Path $target 'files.tsv'), [string[]] $list)
}

Add-RuntimeFiles $Stock '1.12.5'
Add-RuntimeFiles $Retooled 'Retooled-1.13'

# GameDatabase and other mods discover these compatibility files by their original URLs.
foreach ($folder in 'Compatibility', 'mod', 'licenses') {
    $source = Join-Path $Stock $folder
    if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination $mod -Recurse }
}
foreach ($file in (Get-ChildItem -LiteralPath $Retooled -File -Recurse -Filter '*.cfg')) {
    $relative = $file.FullName.Substring($Retooled.Length + 1).Replace('\','/')
    if ($relative.StartsWith('PluginData/')) { continue }
    $shared = Join-Path $mod $relative
    if (!(Test-Path -LiteralPath $shared) -or
        (Get-FileHash -LiteralPath $shared).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
        throw "A shared GameData config differs between runtimes: $relative"
    }
}
foreach ($folder in 'Parallax', 'RingTiles') {
    $source = Join-Path $Stock "PluginData/$folder"
    if (!(Test-Path -LiteralPath $source)) { continue }
    foreach ($file in (Get-ChildItem -LiteralPath $source -File -Recurse |
        Where-Object Extension -ne '.bin')) {
        $relative = $file.FullName.Substring($source.Length + 1)
        $target = Join-Path (Join-Path $data $folder) $relative
        New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
}
foreach ($file in 'LICENSE', 'LICENSES.md') {
    $source = Join-Path $Stock $file
    if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination $mod }
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'INSTALL.md') -Destination $mod

$version = Get-Content -LiteralPath (Join-Path $Stock 'KerbalOverEngineering.version') -Raw | ConvertFrom-Json
$version.PSObject.Properties.Remove('KSP_VERSION')
$version | Add-Member -NotePropertyName KSP_VERSION_MIN -NotePropertyValue @{ MAJOR=1; MINOR=12; PATCH=5 }
$version | Add-Member -NotePropertyName KSP_VERSION_MAX -NotePropertyValue @{ MAJOR=1; MINOR=13; PATCH=99 }
$version | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $mod 'KerbalOverEngineering.version') -Encoding ASCII
