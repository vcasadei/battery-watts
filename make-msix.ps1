# Builds dist\BatteryWatts.msix, the package uploaded to the Microsoft Store.
#   powershell -ExecutionPolicy Bypass -File .\make-msix.ps1
#
# The package is NOT signed here: the Store signs it with Microsoft's certificate when the
# submission is certified. To try the packaged app locally, turn on Developer Mode and run
#   Add-AppxPackage -Register dist\msix\AppxManifest.xml
# (remove it again with: Get-AppxPackage *BatteryWatts* | Remove-AppxPackage).
#
# makeappx.exe comes from the Windows SDK if installed, else from the Microsoft.Windows.SDK.BuildTools
# NuGet package, downloaded once into tools\ (git-ignored). No install, no admin rights.
param([switch]$NoBuild)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'

if (-not $NoBuild) { & (Join-Path $root 'build.ps1') }
$exe = Join-Path $dist 'BatteryWatts.exe'
$version = (Get-Item $exe).VersionInfo.FileVersion   # e.g. 1.0.4.0 (the Store needs the 4th part to be 0)
if ($version -notmatch '^\d+\.\d+\.\d+\.0$') { throw "Version '$version' must look like 1.2.3.0." }

# ---- makeappx.exe -------------------------------------------------------------------------
function Find-MakeAppx {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $found = Get-ChildItem $kits -Filter makeappx.exe -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Name -eq 'x64' } | Sort-Object FullName | Select-Object -Last 1
    if ($found) { return $found.FullName }

    $sdkVersion = '10.0.28000.3231'
    $pkgDir = Join-Path $root "tools\Microsoft.Windows.SDK.BuildTools.$sdkVersion"
    if (-not (Test-Path $pkgDir)) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        New-Item -ItemType Directory -Force $pkgDir | Out-Null
        $zip = Join-Path $pkgDir 'buildtools.zip'
        Write-Host "Downloading Microsoft.Windows.SDK.BuildTools $sdkVersion from nuget.org..."
        Invoke-WebRequest "https://www.nuget.org/api/v2/package/Microsoft.Windows.SDK.BuildTools/$sdkVersion" -OutFile $zip -UseBasicParsing
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $pkgDir)
        Remove-Item $zip
    }
    $found = Get-ChildItem $pkgDir -Filter makeappx.exe -Recurse | Where-Object { $_.Directory.Name -eq 'x64' } | Select-Object -First 1
    if (-not $found) { throw "makeappx.exe not found in $pkgDir." }
    $found.FullName
}

# ---- layout: exe + manifest (with the version) + tile images ----------------------------
$stage = Join-Path $dist 'msix'
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $exe $stage
Copy-Item (Join-Path $root 'packaging\images') $stage -Recurse
$manifest = [IO.File]::ReadAllText((Join-Path $root 'packaging\AppxManifest.xml')).Replace('$VERSION$', $version)
[IO.File]::WriteAllText((Join-Path $stage 'AppxManifest.xml'), $manifest, (New-Object System.Text.UTF8Encoding $false))

$msix = Join-Path $dist 'BatteryWatts.msix'
& (Find-MakeAppx) pack /o /h SHA256 /d $stage /p $msix | Out-Host
if ($LASTEXITCODE -ne 0) { throw "makeappx failed (exit code $LASTEXITCODE)." }
Write-Host "Built $msix (version $version)"
