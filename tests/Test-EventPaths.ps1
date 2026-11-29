param(
    [string]$GamePath = 'D:/SteamLibrary/steamapps/common/Kerbal Space Program',
    [string]$OptionsAssembly,
    [switch]$StockOnly
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot
$outputDirectory = Join-Path $projectRoot 'artifacts/event-path-tests'
New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
$managedDirectory = (Join-Path $GamePath 'KSP_x64_Data\Managed').Replace('/','\')
$harmonyAssembly = (Join-Path $GamePath 'GameData\000_Harmony\0Harmony.dll').Replace('/','\')
if (-not $OptionsAssembly) {
    $OptionsAssembly = Join-Path $projectRoot 'dist\GameData\KerbalOverEngineering\Plugins\KerbalOverEngineering.Options.dll'
}
$OptionsAssembly = (Resolve-Path -LiteralPath $OptionsAssembly).Path
$compilerReferences = @('/nologo','/optimize+','/unsafe',"/reference:$managedDirectory\Assembly-CSharp.dll","/reference:$harmonyAssembly","/reference:$OptionsAssembly")
$compilerReferences += Get-ChildItem -LiteralPath $managedDirectory -Filter 'UnityEngine*.dll' | ForEach-Object {
    "/reference:$($_.FullName)"
}
$sourceFiles = @((Join-Path $PSScriptRoot 'EventPathTests.cs'), (Join-Path $projectRoot 'stock/PortraitFrameFix/PortraitFieldReader.cs'))
foreach ($sourceDirectory in @('stock/EventPathFix','stock/PropellantRequestFix','mod/KSPCommunityFixes/CollisionStateFix','mod/FreeIva/RefreshFix','mod/Waterfall/RendererIndexFix','mod/FerramAerospaceResearch/EventPathFix')) {
    $sourceFiles += Get-ChildItem -LiteralPath (Join-Path $projectRoot $sourceDirectory) -Filter '*.cs' | ForEach-Object {
        $_.FullName
    }
}
& "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" @compilerReferences "/out:$(Join-Path $outputDirectory 'EventPathTests.exe')" @sourceFiles
if ($LASTEXITCODE -ne 0) {
    throw 'Event path test compilation failed'
}
$testArguments = @($GamePath, $OptionsAssembly)
if ($StockOnly) {
    $testArguments += '--stock-only'
}
& "$outputDirectory/EventPathTests.exe" @testArguments
if ($LASTEXITCODE -ne 0) {
    throw 'Event path static tests failed'
}
