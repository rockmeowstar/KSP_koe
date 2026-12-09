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
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$references = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'netstandard.dll',
    'Assembly-CSharp.dll', 'UnityEngine.CoreModule.dll') | ForEach-Object { '/reference:' + (Join-Path $Managed $_) }
$references += '/reference:' + $Harmony
$sources = @(
    (Join-Path $PSScriptRoot 'RetooledReStock.cs'),
    (Join-Path $PSScriptRoot '../RetooledRuntime.cs')
)

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Output) | Out-Null
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ "/out:$Output" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Retooled ReStock compilation failed ($LASTEXITCODE)" }
