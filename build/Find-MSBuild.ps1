<#
.SYNOPSIS
    Returns the path of an MSBuild.exe that has the v143 C++ toolset (VS 2022 / Build Tools 2022).
    The v143 toolset is required for the C++ projects (driver, compositor, sstool).
#>
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw 'vswhere.exe not found - install Visual Studio 2022 or Build Tools 2022 with the C++ workload.' }

foreach ($range in '[17.0,18.0)', '[17.0,)') {
    $paths = & $vswhere -products * -version $range -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 `
        -find 'MSBuild\**\Bin\MSBuild.exe'
    foreach ($p in $paths) {
        $vsRoot = (Resolve-Path (Join-Path (Split-Path $p) '..\..\..')).Path
        if (Test-Path (Join-Path $vsRoot 'MSBuild\Microsoft\VC\v170\Platforms\x64\PlatformToolsets\v143')) { return $p }
    }
}
throw 'No MSBuild with the v143 C++ toolset found.'
