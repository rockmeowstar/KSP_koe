[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [switch] $Verify
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null

$programFilesX86 = [Environment]::GetFolderPath('ProgramFilesX86')
$vswhere = Join-Path $programFilesX86 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 `
    -property installationPath
if ($LASTEXITCODE -ne 0 -or !$vs) { throw 'The Visual Studio C++ build tools were unavailable.' }
$compiler = Get-ChildItem -LiteralPath (Join-Path $vs 'VC/Tools/MSVC') -Directory |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$sdk = Join-Path $programFilesX86 'Windows Kits/10'
$version = Get-ChildItem -LiteralPath (Join-Path $sdk 'Include') -Directory |
    Where-Object { Test-Path -LiteralPath (Join-Path $sdk "Lib/$($_.Name)/um/x64/d3d11.lib") } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty Name
if (!$compiler -or !$version) { throw 'The x64 compiler or Direct3D 11 SDK was unavailable.' }

$minhook = Join-Path $repo 'src/legacy-components/third_party/minhook'
$includes = @("$($compiler.FullName)/include", "$sdk/Include/$version/ucrt",
    "$sdk/Include/$version/shared", "$sdk/Include/$version/um", "$sdk/Include/$version/winrt",
    "$minhook/include").ForEach({ "/I$_" })
$libs = @("$($compiler.FullName)/lib/x64", "$sdk/Lib/$version/ucrt/x64",
    "$sdk/Lib/$version/um/x64").ForEach({ "/LIBPATH:$_" })
$hooks = @('buffer.c', 'hook.c', 'trampoline.c', 'hde/hde64.c').ForEach({ "$minhook/src/$_" })
$source = Join-Path $repo 'src/gpu/SoeTextureCacheD3D11.cpp'

Push-Location $output
try {
    # Retooled uses the export that requires full texture digests for both admission routes.
    & "$($compiler.FullName)/bin/Hostx64/x64/cl.exe" /nologo /O2 /MT /LD /EHsc /std:c++17 /DKOE_RETOOLED_TEXTURE_CACHE `
        @includes $source @hooks /link @libs d3d11.lib dxgi.lib bcrypt.lib `
        /OUT:SoeTextureCacheD3D11.dll /MAP:SoeTextureCacheD3D11.map
    if ($LASTEXITCODE -ne 0) { throw "Retooled Direct3D 11 texture cache build failed ($LASTEXITCODE)." }
    if ($Verify) {
        & "$($compiler.FullName)/bin/Hostx64/x64/cl.exe" /nologo /O2 /MT /EHsc /std:c++17 /DKOE_RETOOLED_TEXTURE_CACHE `
            @includes "/I$repo/src/gpu" "$PSScriptRoot/Verify-RetooledTextureStartup.cpp" `
            /link @libs d3d11.lib dxgi.lib bcrypt.lib /OUT:Verify-RetooledTextureStartup.exe
        if ($LASTEXITCODE -ne 0) { throw "Texture startup fixture build failed ($LASTEXITCODE)." }
        $scratch = Join-Path $output ("texture-parity-" + [Guid]::NewGuid().ToString("N") + ".tmp")
        & (Join-Path $output 'Verify-RetooledTextureStartup.exe') $scratch
        if ($LASTEXITCODE -ne 0) { throw "Texture startup fixture failed ($LASTEXITCODE)." }
    }
}
finally { Pop-Location }
