<#
.SYNOPSIS
    Builds ScreenSplitter completely and creates the release artifacts.

.DESCRIPTION
    1. Restores the WDK NuGet packages (no WDK installation required)
    2. Builds + signs the driver package, sstool and the compositor (C++, x64 Release)
    3. Runs the unit tests
    4. Publishes GUI and service (self-contained .NET 8, win-x64)
    5. Stages everything and builds the Inno Setup installer + a portable ZIP

    Output (default): D:\Windowarrangement\Build  (override with -OutputDir)

.PARAMETER OutputDir
    Release output folder.
.PARAMETER SkipTests
    Do not run unit tests.
.PARAMETER SkipInstaller
    Do not build the installer (ISCC not required then).
#>
[CmdletBinding()]
param(
    [string]$OutputDir = 'D:\Windowarrangement\Build',
    [string]$Version = '1.3.2',
    [int]$BuildNumber = 0,
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$staging = Join-Path $root 'artifacts\staging'
$sw = [Diagnostics.Stopwatch]::StartNew()

function Step($text) { Write-Host "`n=== $text ===" -ForegroundColor Cyan }
function Check($what) { if ($LASTEXITCODE) { throw "$what failed (exit code $LASTEXITCODE)" } }

# Development instances started from the repository lock build outputs.
Get-Process ScreenSplitter, ScreenSplitter.Service, ScreenSplitterCompositor -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase) } |
    ForEach-Object { Write-Host "Stopping development instance $($_.Name) ($($_.Id))"; Stop-Process -Id $_.Id -Force }

# ---------------------------------------------------------------- 1. WDK
Step 'Restoring WDK NuGet packages'
dotnet restore (Join-Path $PSScriptRoot 'wdk\WdkRestore.csproj') --nologo -v q
Check 'WDK restore'

# ---------------------------------------------------------------- 2. native
Step 'Building native components'
$msbuild = & (Join-Path $PSScriptRoot 'Find-MSBuild.ps1')
foreach ($proj in 'src\DriverTool\DriverTool.vcxproj', 'src\Compositor\Compositor.vcxproj', 'tests\CompositorTests\CompositorTests.vcxproj') {
    & $msbuild (Join-Path $root $proj) -t:Rebuild -nologo -v:minimal -m -p:Configuration=Release -p:Platform=x64 "-p:SolutionDir=$root\"
    Check $proj
}

$pkgArgs = @{ Configuration = 'Release' }
if ($BuildNumber -gt 0) { $pkgArgs.BuildNumber = $BuildNumber }
& (Join-Path $PSScriptRoot 'Package-Driver.ps1') @pkgArgs

# ---------------------------------------------------------------- 3. tests
if (-not $SkipTests) {
    Step 'Running unit tests'
    dotnet test (Join-Path $root 'tests\ScreenSplitter.Tests\ScreenSplitter.Tests.csproj') -c Release --nologo
    Check 'Unit tests'
    & (Join-Path $root 'bin\x64\Release\CompositorTests.exe')
    Check 'Compositor tests'
}

# ---------------------------------------------------------------- 4. managed
Step 'Publishing GUI and service'
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging | Out-Null
foreach ($proj in 'src\ScreenSplitter.App\ScreenSplitter.App.csproj', 'src\ScreenSplitter.Service\ScreenSplitter.Service.csproj') {
    # Separate output path: a self-contained build must not leave runtime files
    # (hostfxr.dll ...) in the normal framework-dependent bin folder.
    $publishBuild = Join-Path $root ('obj\publish-build\' + [IO.Path]::GetFileNameWithoutExtension($proj) + '\')
    dotnet publish (Join-Path $root $proj) -c Release -r win-x64 --self-contained true -o $staging --nologo -v q `
        "-p:OutputPath=$publishBuild" `
        -p:Version=$Version -p:DebugType=none -p:GenerateDocumentationFile=false
    Check "publish $proj"
}

# ---------------------------------------------------------------- 5. stage
Step 'Staging files'
$bin = Join-Path $root 'bin\x64\Release'
Copy-Item (Join-Path $bin 'ScreenSplitterCompositor.exe') $staging
Copy-Item (Join-Path $bin 'sstool.exe') $staging
New-Item -ItemType Directory -Path (Join-Path $staging 'Driver') | Out-Null
Copy-Item (Join-Path $bin 'DriverPackage\*') (Join-Path $staging 'Driver')
New-Item -ItemType Directory -Path (Join-Path $staging 'scripts') | Out-Null
Copy-Item (Join-Path $root 'scripts\*.ps1') (Join-Path $staging 'scripts')
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $staging 'LICENSE.txt')
Copy-Item (Join-Path $root 'NOTICE.md') $staging
Copy-Item (Join-Path $root 'README.md') $staging
Copy-Item (Join-Path $root 'CHANGELOG.md') $staging
New-Item -ItemType Directory -Path (Join-Path $staging 'docs\screenshots') -Force | Out-Null
Copy-Item (Join-Path $root 'docs\USAGE.md') (Join-Path $staging 'docs')
Copy-Item (Join-Path $root 'docs\screenshots\*.png') (Join-Path $staging 'docs\screenshots')
Copy-Item (Join-Path $root 'src\ScreenSplitter.App\Assets\ScreenSplitter.ico') $staging
Get-ChildItem $staging -Filter *.pdb -Recurse | Remove-Item -Force

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

# Portable ZIP (requires running scripts\Install-Driver.ps1 + service registration manually)
$zip = Join-Path $OutputDir "ScreenSplitter-$Version-portable-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip -CompressionLevel Optimal
Write-Host "Portable ZIP: $zip"

# ---------------------------------------------------------------- 6. installer
if (-not $SkipInstaller) {
    Step 'Building installer'
    $iscc = @(
        "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) not found. Install it with: winget install JRSoftware.InnoSetup' }
    $thumb = (New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 (Join-Path $staging 'Driver\ScreenSplitter.cer')).Thumbprint
    & $iscc /Q "/DStagingDir=$staging" "/DOutputDir=$OutputDir" "/DAppVersion=$Version" "/DCertThumbprint=$thumb" (Join-Path $root 'installer\ScreenSplitter.iss')
    Check 'ISCC'
}

# Checksums
Get-ChildItem $OutputDir -File | Where-Object { $_.Extension -in '.exe', '.zip' } | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name
} | Set-Content (Join-Path $OutputDir 'SHA256SUMS.txt') -Encoding ascii

Write-Host "`nDone in $([int]$sw.Elapsed.TotalSeconds) s. Output: $OutputDir" -ForegroundColor Green
Get-ChildItem $OutputDir | Format-Table Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize
