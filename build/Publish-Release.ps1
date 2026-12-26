<#
.SYNOPSIS
    Publishes the files in the build folder as a GitHub release.

.DESCRIPTION
    1. Checks the files, the version and the signing key.
    2. Writes update.json, which installed copies look for every 30 minutes, and signs
       it with the key of the driver certificate. Without that key installed copies do
       not accept an update, so keep a backup of it (docs/RELEASE.md).
    3. Pushes the tag and, on the temporary branch "release-upload", all files. The workflow
       release.yml creates the release, adds the macOS disk images and removes the branch.

.PARAMETER Prepare
    Only create and sign the files, push nothing.
#>
param(
    [string]$BuildDir = 'D:\Windowarrangement\Build',
    [string]$CertSubject = 'CN=ScreenSplitter Driver Signing',
    [switch]$Prepare
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$utf8 = New-Object System.Text.UTF8Encoding $false
function Invoke-Git { & git @args; if ($LASTEXITCODE) { throw "git $($args -join ' ') failed: $LASTEXITCODE" } }

$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Write-Host "Release $version"

# --- source state ----------------------------------------------------------------
if (Invoke-Git -C $root status --porcelain) { throw 'There are uncommitted changes.' }
$commit = Invoke-Git -C $root rev-parse HEAD
if (-not $Prepare) {
    Invoke-Git -C $root fetch -q origin main
    if ((Invoke-Git -C $root rev-parse origin/main) -ne $commit) { throw 'The current commit is not on GitHub yet. Run: git push' }
}

# --- files -----------------------------------------------------------------------
$setup = "ScreenSplitter-Setup-$version.exe"
$platforms = [ordered]@{
    'win-x64'        = $setup
    'linux-x64'      = "ScreenSplitter-$version-linux-x64.tar.gz"
    'linux-arm64'    = "ScreenSplitter-$version-linux-arm64.tar.gz"
    'linux-musl-x64' = "ScreenSplitter-$version-linux-musl-x64.tar.gz"
}
$setupPath = Join-Path $BuildDir $setup
if (-not (Test-Path $setupPath)) { throw "$setupPath is missing. Run build\Build-All.ps1 first." }
if (-not (Get-Item $setupPath).VersionInfo.FileVersion.Trim().StartsWith($version)) { throw "$setup has the wrong version." }

$stage = Join-Path ([IO.Path]::GetTempPath()) "ss-release-$([Guid]::NewGuid().ToString('N'))"
$assets = Join-Path $stage 'assets'
New-Item -ItemType Directory -Path $assets | Out-Null
$files = @()
foreach ($p in $platforms.GetEnumerator()) {
    $path = Join-Path $BuildDir $p.Value
    if (-not (Test-Path $path)) { Write-Warning "$($p.Value) is missing, $($p.Key) gets no automatic update."; continue }
    Copy-Item $path $assets
    $files += [ordered]@{ platform = $p.Key; name = $p.Value; size = (Get-Item $path).Length; sha256 = (Get-FileHash $path -Algorithm SHA256).Hash }
}
$portable = Join-Path $BuildDir "ScreenSplitter-$version-portable-x64.zip"
if (Test-Path $portable) { Copy-Item $portable $assets }

# --- signature ------------------------------------------------------------------
$expected = [regex]::Match((Get-Content (Join-Path $root 'src\ScreenSplitter.Core\Updates\UpdateManifest.cs') -Raw), 'PublicKey =\s*"([^"]+)"').Groups[1].Value
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $CertSubject -and $_.HasPrivateKey -and [Convert]::ToBase64String($_.GetPublicKey()) -eq $expected } | Select-Object -First 1
if (-not $cert) { throw "The private key that belongs to the public key in UpdateManifest.cs is not on this computer. Restore the backup (docs/RELEASE.md). Installed copies would reject any other key." }
$payload = $utf8.GetBytes(([ordered]@{ product = 'ScreenSplitter'; version = $version; files = $files } | ConvertTo-Json -Depth 5 -Compress))
$rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
$signature = $rsa.SignData($payload, [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pss)
$json = [ordered]@{ payload = [Convert]::ToBase64String($payload); signature = [Convert]::ToBase64String($signature) } | ConvertTo-Json
[IO.File]::WriteAllText((Join-Path $assets 'update.json'), $json, $utf8)

$sums = Get-ChildItem $assets -File | Sort-Object Name | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" }
[IO.File]::WriteAllText((Join-Path $assets 'SHA256SUMS.txt'), ($sums -join "`n") + "`n", $utf8)

# --- notes = section of the changelog ---------------------------------------------
$changelog = [IO.File]::ReadAllText((Join-Path $root 'CHANGELOG.md')) -replace "`r", ''
$notes = [regex]::Match($changelog, "(?ms)^## \[$([regex]::Escape($version))\][^\n]*\n(.*?)(?=^## \[|\z)").Groups[1].Value.Trim()
if (-not $notes) { throw "CHANGELOG.md has no section for $version." }
[IO.File]::WriteAllText((Join-Path $stage 'notes.md'), $notes + "`n", $utf8)
[IO.File]::WriteAllText((Join-Path $stage 'release.json'), ([ordered]@{ version = $version; commit = $commit } | ConvertTo-Json), $utf8)
Get-ChildItem $assets | Format-Table Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize | Out-String | Write-Host
if ($Prepare) { Write-Host "Prepared: $stage"; return }

# --- upload ---------------------------------------------------------------------
$url = Invoke-Git -C $root remote get-url origin
Invoke-Git -C $root push -q origin "${commit}:refs/tags/v$version" # fails if the version was already released from another commit
New-Item -ItemType Directory -Path (Join-Path $stage '.github\workflows') | Out-Null
Copy-Item (Join-Path $root '.github\workflows\release.yml') (Join-Path $stage '.github\workflows')
[IO.File]::WriteAllText((Join-Path $stage '.gitattributes'), "* -text`n", $utf8)
Invoke-Git -C $stage init -q -b release-upload
Invoke-Git -C $stage add -A
Invoke-Git -C $stage -c user.name=AkiraDev7004 -c user.email=309437939+AkiraDev7004@users.noreply.github.com commit -q -m "Files of release $version"
Invoke-Git -C $stage push -q -f $url release-upload
Remove-Item $stage -Recurse -Force
Write-Host "Uploaded. GitHub publishes the release in a few minutes: https://github.com/AkiraDev7004/ScreenSplitter/actions"
