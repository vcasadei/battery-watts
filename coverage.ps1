# Measures test coverage of BatteryWatts.exe with OpenCover (no install, no admin rights).
#   powershell -ExecutionPolicy Bypass -File .\coverage.ps1             # all tests
#   powershell -ExecutionPolicy Bypass -File .\coverage.ps1 -UnitOnly   # pure logic only (what CI measures)
#
# Outputs, in dist\:
#   coverage.xml   full OpenCover report
#   coverage.json  shields.io endpoint badge ({"schemaVersion":1,"label":"coverage",...})
# Methods marked [ExcludeFromCodeCoverage] are left out (see docs/TECHNICAL.md, Coverage).
# Exits with the test runner's exit code, so it also fails when a test fails.
param([switch]$UnitOnly)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'

& (Join-Path $root 'test.ps1') -BuildOnly
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# ---- OpenCover, downloaded once from nuget.org into tools\ (git-ignored) ---------------
$version = '4.7.1221'
$ocDir = Join-Path $root "tools\OpenCover.$version"
$oc = Join-Path $ocDir 'tools\OpenCover.Console.exe'
if (-not (Test-Path $oc)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    New-Item -ItemType Directory -Force $ocDir | Out-Null
    $zip = Join-Path $ocDir 'opencover.zip'
    Write-Host "Downloading OpenCover $version from nuget.org..."
    Invoke-WebRequest "https://www.nuget.org/api/v2/package/OpenCover/$version" -OutFile $zip -UseBasicParsing
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $ocDir)
    Remove-Item $zip
}

# ---- run the tests under OpenCover --------------------------------------------------
$xml = Join-Path $dist 'coverage.xml'
$targetArgs = if ($UnitOnly) { '--unit-only' } else { '' }
& $oc "-target:$(Join-Path $dist 'BatteryWatts.Tests.exe')" "-targetargs:$targetArgs" `
    "-targetdir:$dist" -register:user -returntargetcode -mergebyhash `
    '-filter:+[BatteryWatts]* -[BatteryWatts.Tests]*' '-excludebyattribute:*.ExcludeFromCodeCoverage*' "-output:$xml"
$testExit = $LASTEXITCODE

# ---- summary + badge ------------------------------------------------------------------
$summary = ([xml](Get-Content $xml -Raw)).CoverageSession.Summary
$lines = [double]$summary.sequenceCoverage
$branches = [double]$summary.branchCoverage
$pct = [math]::Floor($lines)
$color = if ($pct -ge 80) { 'brightgreen' } elseif ($pct -ge 60) { 'green' } elseif ($pct -ge 40) { 'yellow' } else { 'orange' }
$badge = [ordered]@{ schemaVersion = 1; label = 'coverage'; message = "$pct%"; color = $color }
[IO.File]::WriteAllText((Join-Path $dist 'coverage.json'), ($badge | ConvertTo-Json -Compress))

Write-Host ''
Write-Host ("Coverage: {0}% of lines ({1}/{2} sequence points), {3}% of branches" -f `
    $lines, $summary.visitedSequencePoints, $summary.numSequencePoints, $branches)
exit $testExit
