<#
.SYNOPSIS
    Creates a signed driver package (INF + DLL + CAT) for the ScreenSplitter IddCx driver.

.DESCRIPTION
    * Creates (or reuses) a self-signed code signing certificate
      "CN=ScreenSplitter Driver Signing" in Cert:\CurrentUser\My (no admin needed).
    * Generates the catalog with Inf2Cat from the WDK NuGet package.
    * Signs DLL and catalog with signtool (SHA256).
    * Exports the public certificate as ScreenSplitter.cer next to the package.

    The certificate's private key never leaves the build machine. End users only
    receive the public .cer which the installer imports into the LocalMachine
    "Root" and "TrustedPublisher" stores.

.PARAMETER Configuration
    Release (default) or Debug.
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [string]$CertSubject = 'CN=ScreenSplitter Driver Signing',
    # 4th field of DriverVer. Must increase with every package so Windows
    # reliably replaces an installed driver. Default: derived from the clock.
    [int]$BuildNumber = [int](((Get-Date).ToUniversalTime() - [datetime]'2026-11-01').TotalMinutes / 4) % 65000 + 1,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$binDir = Join-Path $root "bin\x64\$Configuration\Driver"
$pkgDir = Join-Path $root "bin\x64\$Configuration\DriverPackage"

# --- Locate tools -----------------------------------------------------------
[xml]$props = Get-Content (Join-Path $PSScriptRoot 'WdkPaths.props')
$wdkVersion = $props.Project.PropertyGroup.SsWdkVersion
$nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$wdkBin = Join-Path $nugetRoot "microsoft.windows.wdk.x64\$wdkVersion\c\bin\10.0.26100.0"
$inf2cat = Join-Path $wdkBin 'x86\Inf2Cat.exe'
if (-not (Test-Path $inf2cat)) { throw "Inf2Cat not found at $inf2cat. Run 'dotnet restore build\wdk\WdkRestore.csproj' first." }

$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $signtool) {
    $sdkCpp = Join-Path $nugetRoot "microsoft.windows.sdk.cpp\$wdkVersion\c\bin"
    $signtool = Get-ChildItem "$sdkCpp\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $signtool) { throw 'signtool.exe not found (Windows SDK).' }

# --- Build the driver with the build number ------------------------------------
if (-not $NoBuild) {
    $msbuild = & (Join-Path $PSScriptRoot 'Find-MSBuild.ps1')
    if (-not $msbuild) { throw 'MSBuild with C++ tools not found.' }
    & $msbuild (Join-Path $root 'src\Driver\ScreenSplitterIdd\ScreenSplitterIdd.vcxproj') -t:Rebuild -nologo -v:minimal `
        "-p:Configuration=$Configuration" -p:Platform=x64 "-p:SolutionDir=$root\" "-p:SsDriverBuild=$BuildNumber"
    if ($LASTEXITCODE) { throw "Driver build failed: $LASTEXITCODE" }
}

# --- Stage files --------------------------------------------------------------
if (-not (Test-Path (Join-Path $binDir 'ScreenSplitterIdd.dll'))) { throw "Driver not built: $binDir" }
if (Test-Path $pkgDir) { Remove-Item $pkgDir -Recurse -Force }
New-Item -ItemType Directory -Path $pkgDir | Out-Null
Copy-Item (Join-Path $binDir 'ScreenSplitterIdd.dll') $pkgDir
# Stamp DriverVer (date + 1.0.0.<build>) into the staged INF.
$infText = Get-Content (Join-Path $binDir 'ScreenSplitterIdd.inf') -Raw
$driverVer = 'DriverVer={0},1.0.0.{1}' -f (Get-Date).ToString('MM/dd/yyyy', [Globalization.CultureInfo]::InvariantCulture), $BuildNumber
$infText = $infText -replace '(?m)^DriverVer=.*$', $driverVer
Set-Content -Path (Join-Path $pkgDir 'ScreenSplitterIdd.inf') -Value $infText -Encoding Unicode -NoNewline
Write-Host "Driver build number: $BuildNumber ($driverVer)"

# --- Certificate ----------------------------------------------------------------
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $CertSubject -and $_.NotAfter -gt (Get-Date).AddDays(30) -and $_.HasPrivateKey } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) {
    Write-Host "Creating self-signed code signing certificate '$CertSubject' ..."
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $CertSubject `
        -CertStoreLocation Cert:\CurrentUser\My -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
        -NotAfter (Get-Date).AddYears(10) -KeyExportPolicy Exportable
}
Write-Host "Signing certificate: $($cert.Thumbprint)"
Export-Certificate -Cert $cert -FilePath (Join-Path $pkgDir 'ScreenSplitter.cer') -Type CERT | Out-Null

# --- Sign DLL, create + sign catalog ----------------------------------------------
& $signtool sign /q /fd SHA256 /sha1 $cert.Thumbprint /s My (Join-Path $pkgDir 'ScreenSplitterIdd.dll')
if ($LASTEXITCODE) { throw "signtool (dll) failed: $LASTEXITCODE" }

& $inf2cat /driver:$pkgDir /os:10_X64 /uselocaltime | Out-Host
if ($LASTEXITCODE) { throw "Inf2Cat failed: $LASTEXITCODE" }

& $signtool sign /q /fd SHA256 /sha1 $cert.Thumbprint /s My (Join-Path $pkgDir 'ScreenSplitterIdd.cat')
if ($LASTEXITCODE) { throw "signtool (cat) failed: $LASTEXITCODE" }

Write-Host "Driver package ready: $pkgDir" -ForegroundColor Green
