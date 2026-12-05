param([string]$GamePath = $env:KSP_ROOT)
$ErrorActionPreference = 'Stop'
if (!$GamePath) { throw 'Specify -GamePath or KSP_ROOT' }
$root = Split-Path $PSScriptRoot
$output = Join-Path $root 'build/parallel-thermal-tests/ParallelThermalOcclusionTests.exe'
New-Item -ItemType Directory -Force (Split-Path $output) | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$managed = Join-Path $GamePath 'KSP_x64_Data/Managed'
$references = @("/reference:$managed/Assembly-CSharp.dll", "/reference:$GamePath/GameData/000_Harmony/0Harmony.dll")
$references += Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine*.dll' | ForEach-Object { "/reference:$($_.FullName)" }
$sources = Get-ChildItem -LiteralPath "$root/stock/ParallelThermalOcclusion" -Filter '*.cs' | ForEach-Object { $_.FullName }
& $compiler /nologo /optimize+ "/out:$output" @references @sources "$PSScriptRoot\ParallelThermalOcclusionTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Parallel thermal tests did not compile' }
& $output $GamePath
if ($LASTEXITCODE -ne 0) { throw 'Parallel thermal tests failed' }
