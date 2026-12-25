[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ReleaseArchive,
    [Parameter(Mandatory)][string] $StockMenu,
    [Parameter(Mandatory)][string] $StockPorts,
    [Parameter(Mandatory)][string] $StockLoaders,
    [Parameter(Mandatory)][string] $RetooledStable,
    [Parameter(Mandatory)][string] $VulkanLibrary,
    [Parameter(Mandatory)][string] $OpenGlLibrary,
    [Parameter(Mandatory)][string] $OpenGlAudit,
    [Parameter(Mandatory)][string] $OpenGlMacLibrary,
    [Parameter(Mandatory)][string] $WaterfallUnixLibrary,
    [Parameter(Mandatory)][string] $WaterfallMacLibrary,
    [Parameter(Mandatory)][string] $OcclusionLinuxLibrary,
    [Parameter(Mandatory)][string] $OcclusionMacLibrary,
    [Parameter(Mandatory)][string] $Output
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$ReleaseArchive = (Resolve-Path -LiteralPath $ReleaseArchive).Path
$hash = (Get-FileHash -LiteralPath $ReleaseArchive -Algorithm SHA256).Hash
if ($hash -ne 'F65AE7472F445BE9790EDeb89377F52057217312C7A0CBD4A3DD761BBB99627D') {
    throw 'The Unix candidate requires the published KOE 0.18.3 archive.'
}
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Candidate already exists at $Output" }

Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$mod = 'GameData/KerbalOverEngineering'
$runtime = "$mod/PluginData/Runtimes"
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Read-Entry([string] $Name) {
    $entry = $zip.GetEntry($Name)
    if ($null -eq $entry) { throw "Missing entry $Name" }
    $reader = New-Object IO.StreamReader($entry.Open(), $utf8)
    try { $reader.ReadToEnd() } finally { $reader.Dispose() }
}

function Write-Entry([string] $Name, [byte[]] $Bytes) {
    $existing = $zip.GetEntry($Name)
    if ($null -ne $existing) { $existing.Delete() }
    $entry = $zip.CreateEntry($Name, [IO.Compression.CompressionLevel]::Optimal)
    $entry.LastWriteTime = [DateTimeOffset]'2026-12-24T00:00:00+00:00'
    $stream = $entry.Open()
    try { $stream.Write($Bytes, 0, $Bytes.Length) } finally { $stream.Dispose() }
}

function Update-Lane([string] $Lane, [System.Collections.IDictionary] $Changes) {
    $manifest = "$runtime/$Lane/files.tsv"
    $updated = @{}
    $rows = foreach ($row in ((Read-Entry $manifest) -split '\r?\n')) {
        if (!$row) { continue }
        $parts = $row -split "`t", 2
        if ($parts.Count -ne 2) { throw "Invalid runtime index row in $manifest" }
        $relative = $parts[1]
        if (!$Changes.Contains($relative)) { $row; continue }
        $file = (Resolve-Path -LiteralPath $Changes[$relative]).Path
        $digest = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        $name = "$runtime/$Lane/$relative.koefile"
        if ($null -eq $zip.GetEntry($name)) { throw "Missing release entry $name" }
        Write-Entry $name ([IO.File]::ReadAllBytes($file))
        $updated.Add($relative, $true)
        "$digest`t$relative"
    }
    if ($updated.Count -ne $Changes.Count) { throw "A requested replacement was missing in lane $Lane" }
    Write-Entry $manifest ($utf8.GetBytes(($rows -join "`n") + "`n"))
}

$stock = [ordered]@{
    'Plugins/0_SoeSettings.dll' = "$StockMenu/0_SoeSettings.dll"
    'Plugins/KOE.StockTextureResidency.dll' = "$StockPorts/KOE.StockTextureResidency.dll"
    'Plugins/StockOverEngineering.Firefly.dll' = "$StockPorts/StockOverEngineering.Firefly.dll"
    'PluginData/Payloads/StockOverEngineering.ParallaxResidency.dll.bin' = "$StockPorts/StockOverEngineering.ParallaxResidency.dll.bin"
    'PluginData/Payloads/VertexBindingsFeature.dll.bin' = "$StockPorts/VertexBindingsFeature.dll.bin"
    'PluginData/Payloads/OcclusionProjectFeature.dll.bin' = "$StockPorts/OcclusionProjectFeature.dll.bin"
}
$stockDefault = [ordered]@{}
foreach ($name in $stock.Keys) { $stockDefault[$name] = $stock[$name] }
foreach ($name in 'DdsUploadFix', 'PngPipeline', 'PqsNoisePreparation') {
    $file = "SOE.KoeCandidate.Stock.$name.dll"
    $stockDefault["Plugins/$file"] = "$StockLoaders/$file"
}
$stable = [ordered]@{
    'Plugins/KOE.Retooled.dll' = "$RetooledStable/KOE.Retooled.dll"
    'Plugins/KOE.Retooled.Options.dll' = "$RetooledStable/KOE.Retooled.Options.dll"
    'Plugins/KOE.Retooled.Cloud.dll' = "$RetooledStable/KOE.Retooled.Cloud.dll"
    'Plugins/KOE.Retooled.CloudVisual.dll' = "$RetooledStable/KOE.Retooled.CloudVisual.dll"
    'Plugins/KOE.Retooled.StockResidency.dll' = "$RetooledStable/KOE.Retooled.StockResidency.dll"
    'PluginData/Payloads/KOE.Retooled.Parallax.dll.koepayload' = "$RetooledStable/KOE.Retooled.Parallax.dll.koepayload"
    'PluginData/Payloads/KOE.Retooled.Firefly.dll.koepayload' = "$RetooledStable/KOE.Retooled.Firefly.dll.koepayload"
    'PluginData/Payloads/KOE.Retooled.Waterfall.dll.koepayload' = "$RetooledStable/KOE.Retooled.Waterfall.dll.koepayload"
    'PluginData/Payloads/VertexBindingsFeature.dll.koepayload' = "$RetooledStable/VertexBindingsFeature.dll.koepayload"
}

$temp = "$Output.$([Guid]::NewGuid().ToString('N')).tmp"
try {
    Copy-Item -LiteralPath $ReleaseArchive -Destination $temp
    $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Update)
    try {
        Update-Lane '1.12.5' $stockDefault
        foreach ($lane in '1.12.5-Epic', '1.12.5-Legendary') { Update-Lane $lane $stock }
        Update-Lane 'Retooled-1.13-Stable' $stable
        $shared = [ordered]@{
            'Plugins/0_KOE.RuntimeRouter.dll' = "$StockMenu/0_KOE.RuntimeRouter.dll"
            'KoeLinuxLaunch.sh' = "$root/src/rendering/KoeLinuxLaunch.sh"
            'Linux-Launch.md' = "$root/src/rendering/Linux-Launch.md"
            'KoeLinuxVulkanLaunch.sh' = "$root/src/rendering/vulkan/KoeLinuxVulkanLaunch.sh"
            'KoeUnixOpenGlLaunch.sh' = "$root/src/rendering/opengl/KoeUnixOpenGlLaunch.sh"
            'PluginData/Native/Vulkan/Linux-x64/VK_LAYER_KOE_vertex_bindings.json' = "$root/src/rendering/vulkan/VK_LAYER_KOE_vertex_bindings.json"
            'PluginData/Native/Vulkan/Linux-x64/libKoeVertexBindings.so' = $VulkanLibrary
            'PluginData/Native/OpenGL/Linux-x64/libKoeOpenGl.so' = $OpenGlLibrary
            'PluginData/Native/OpenGL/Linux-x64/libKoeGlAudit.so' = $OpenGlAudit
            'PluginData/Native/OpenGL/macOS/libKoeOpenGl.dylib' = $OpenGlMacLibrary
            'PluginData/Native/Waterfall/Linux-x64/libKoeWaterfallBatch.so' = $WaterfallUnixLibrary
            'PluginData/Native/Waterfall/macOS/libKoeWaterfallBatch.dylib' = $WaterfallMacLibrary
            'PluginData/Native/Occlusion/Linux-x64/libKoeOcclusionProject.so' = $OcclusionLinuxLibrary
            'PluginData/Native/Occlusion/macOS/libKoeOcclusionProject.dylib' = $OcclusionMacLibrary
        }
        foreach ($name in $shared.Keys) {
            $file = (Resolve-Path -LiteralPath $shared[$name]).Path
            if ($name.EndsWith('.sh')) {
                Write-Entry "$mod/$name" ($utf8.GetBytes([IO.File]::ReadAllText($file).Replace("`r`n", "`n")))
            } else {
                Write-Entry "$mod/$name" ([IO.File]::ReadAllBytes($file))
            }
        }
    }
    finally { $zip.Dispose() }
    [IO.File]::Move($temp, $Output)
    Get-FileHash -LiteralPath $Output -Algorithm SHA256
}
finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp } }
