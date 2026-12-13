# Builds the app and the tests, then runs the tests.
#   powershell -ExecutionPolicy Bypass -File .\test.ps1             # unit + integration tests
#   powershell -ExecutionPolicy Bypass -File .\test.ps1 -UnitOnly   # pure logic only (CI)
param([switch]$UnitOnly)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

& (Join-Path $root 'build.ps1')

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }

$dist = Join-Path $root 'dist'
$testExe = Join-Path $dist 'BatteryWatts.Tests.exe'
& $csc /nologo /target:exe /codepage:65001 `
    "/r:$(Join-Path $dist 'BatteryWatts.exe')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/out:$testExe" (Join-Path $root 'tests\BatteryWatts.Tests.cs')
if ($LASTEXITCODE -ne 0) { throw "Test build failed (csc exit code $LASTEXITCODE)." }

Write-Host ''
if ($UnitOnly) { & $testExe --unit-only } else { & $testExe }
exit $LASTEXITCODE
