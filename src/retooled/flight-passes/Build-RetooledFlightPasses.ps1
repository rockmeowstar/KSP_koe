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
$references = @('mscorlib.dll', 'netstandard.dll', 'System.dll', 'System.Core.dll', 'Assembly-CSharp.dll',
    'UnityEngine.CoreModule.dll').ForEach({ '/reference:' + (Join-Path $Managed $_) })
$sources = @('RetooledShockTangent.cs', 'ShockTangentCache.cs', '../RetooledRuntime.cs').
    ForEach({ Join-Path $PSScriptRoot $_ })
& $compiler /nologo /noconfig /nostdlib /target:library /optimize+ "/out:$Output" "/reference:$Harmony" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Retooled flight passes compilation failed ($LASTEXITCODE)" }
