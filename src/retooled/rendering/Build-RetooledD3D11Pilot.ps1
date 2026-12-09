[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [switch] $Shadow,
    [string] $Rustc = 'rustc'
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
New-Item -ItemType Directory -Path $out -Force | Out-Null
$programFilesX86 = [Environment]::GetFolderPath('ProgramFilesX86')
$vswhere = Join-Path $programFilesX86 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if ($LASTEXITCODE -ne 0 -or !$vs) { throw 'Visual Studio x64 build tools were not found.' }
$compiler = Get-ChildItem -LiteralPath (Join-Path $vs 'VC/Tools/MSVC') -Directory |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
$sdk = Join-Path $programFilesX86 'Windows Kits/10'
$version = Get-ChildItem -LiteralPath (Join-Path $sdk 'Include') -Directory |
    Where-Object { Test-Path -LiteralPath "$sdk/Lib/$($_.Name)/um/x64/d3d11.lib" } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty Name
if (!$compiler -or !$version) { throw 'The x64 compiler or D3D11 SDK was not found.' }

$lights = Join-Path $repo 'src/legacy-components/stock/InstancedPointLights'
$shadows = Join-Path $repo 'src/legacy-components/stock/ShadowDrawBatching'
$minhook = Join-Path $repo 'src/legacy-components/third_party/minhook'
$includes = @("$compiler/include", "$sdk/Include/$version/ucrt", "$sdk/Include/$version/shared",
    "$sdk/Include/$version/um", "$sdk/Include/$version/winrt", "$minhook/include") |
    ForEach-Object { "/I$_" }
$libs = @("$compiler/lib/x64", "$sdk/Lib/$version/ucrt/x64", "$sdk/Lib/$version/um/x64") |
    ForEach-Object { "/LIBPATH:$_" }
$hooks = @('buffer.c','hook.c','trampoline.c','hde/hde64.c') | ForEach-Object { "$minhook/src/$_" }
Push-Location $out
try {
    $args = @('/nologo','/O2','/MT','/LD','/EHsc','/std:c++17') + $includes
    if ($Shadow) {
        $previous = $env:LIB
        try {
            $env:LIB = "$compiler/lib/x64;$sdk/Lib/$version/ucrt/x64;$sdk/Lib/$version/um/x64"
            & $Rustc --edition=2021 --crate-type staticlib --crate-name koe_shadow_queue -C opt-level=3 -C panic=abort -C target-feature=+crt-static "$shadows/ShadowQueue.rs" -o ShadowQueue.lib
            if ($LASTEXITCODE -ne 0) { throw 'Retooled shadow queue compilation failed.' }
        } finally { $env:LIB = $previous }
        python "$shadows/Generate-ShadowHooks.py" --sdk "$sdk/Include/$version/um" --output ShadowContextHooks.generated.h
        if ($LASTEXITCODE -ne 0) { throw 'Retooled shadow context generation failed.' }
        $args += @('/DKOE_RETOOLED_SHADOW', "/I$out", "$shadows/NativeShadowBatches.cpp") + $hooks + @('ShadowQueue.lib','/link') +
            $libs + @('d3d11.lib','dxgi.lib','bcrypt.lib','advapi32.lib','userenv.lib','ws2_32.lib','ntdll.lib',
                '/OUT:KoeRetooledShadows.koedata')
    } else {
        $args += @('/DKOE_RETOOLED_DEPTH', "$lights/NativeInstancedLights.cpp","$lights/InstancedLightBatch.cpp") +
            $hooks + @('/link') + $libs + @('d3d11.lib','dxgi.lib','bcrypt.lib','/OUT:KoeRetooledD3D11.koedata')
    }
    & "$compiler/bin/Hostx64/x64/cl.exe" @args
    if ($LASTEXITCODE -ne 0) { throw "Retooled Direct3D 11 pilot build failed ($LASTEXITCODE)." }
}
finally { Pop-Location }
