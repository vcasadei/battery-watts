# Builds dist\BatteryWatts.exe using the C# compiler that ships with Windows.
# No SDK or Visual Studio needed.
#   powershell -ExecutionPolicy Bypass -File .\build.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'C# compiler not found (.NET Framework 4.x is required).' }

# ---- app icon (multi-size, PNG-compressed .ico), created once -------------------
function New-AppIcon([string]$path) {
    $sizes = 16, 24, 32, 48, 256
    $pngs = foreach ($s in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap $s, $s
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'
        $g.Clear([System.Drawing.Color]::Transparent)
        $u = $s / 32.0
        # battery body
        $body = New-Object System.Drawing.RectangleF (2 * $u), (8 * $u), (25 * $u), (16 * $u)
        $r = 3 * $u
        $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
        $gp.AddArc($body.X, $body.Y, 2 * $r, 2 * $r, 180, 90)
        $gp.AddArc($body.Right - 2 * $r, $body.Y, 2 * $r, 2 * $r, 270, 90)
        $gp.AddArc($body.Right - 2 * $r, $body.Bottom - 2 * $r, 2 * $r, 2 * $r, 0, 90)
        $gp.AddArc($body.X, $body.Bottom - 2 * $r, 2 * $r, 2 * $r, 90, 90)
        $gp.CloseFigure()
        $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(60, 200, 90))), $gp)
        $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(25, 100, 45)), ([math]::Max(1, 1.5 * $u))), $gp)
        # terminal
        $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(25, 100, 45))), (27 * $u), (13 * $u), (3 * $u), (6 * $u))
        # lightning bolt
        $pts = @(@(16, 9), @(9, 17), @(14, 17), @(12, 23), @(20, 14), @(15, 14), @(17, 9)) |
            ForEach-Object { New-Object System.Drawing.PointF ($_[0] * $u), ($_[1] * $u) }
        $g.FillPolygon([System.Drawing.Brushes]::White, [System.Drawing.PointF[]]$pts)
        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        if ($s -ge 256) {
            # large size: PNG-compressed
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        } else {
            # small sizes: classic 32-bit BMP (DIB) entry, readable by every Windows API
            $bw = New-Object System.IO.BinaryWriter $ms
            $bw.Write([uint32]40); $bw.Write([int32]$s); $bw.Write([int32]($s * 2))
            $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]0)
            $maskStride = [int]([math]::Ceiling($s / 32.0) * 4)
            $bw.Write([uint32]($s * $s * 4 + $maskStride * $s))
            $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
            for ($y = $s - 1; $y -ge 0; $y--) {          # bottom-up rows, BGRA
                for ($x = 0; $x -lt $s; $x++) {
                    $c = $bmp.GetPixel($x, $y)
                    $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
                }
            }
            $bw.Write((New-Object byte[] ($maskStride * $s)))   # AND mask (alpha channel is used instead)
            $bw.Flush()
        }
        $bmp.Dispose()
        , $ms.ToArray()
    }
    $out = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter $out
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $len = $pngs[$i].Length
        $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256))   # 256 is stored as 0
        $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32)
        $w.Write([uint32]$len); $w.Write([uint32]$offset)
        $offset += $len
    }
    foreach ($p in $pngs) { $w.Write($p) }
    $w.Flush()
    [IO.File]::WriteAllBytes($path, $out.ToArray())
}

$icon = Join-Path $root 'assets\BatteryWatts.ico'
if (-not (Test-Path $icon)) { & (Join-Path $root 'assets\make-art.ps1') }   # draws the logo and the icon

# ---- compile ----------------------------------------------------------------------
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$exe = Join-Path $dist 'BatteryWatts.exe'

# WinRT (StartupTask, used only by the Microsoft Store build): the metadata that ships with
# Windows 10/11 plus the System.Runtime facade from the .NET Framework GAC.
$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
$facade = Get-ChildItem (Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Runtime\v4.0_4.0.0.0__*\System.Runtime.dll') |
    Select-Object -First 1 -ExpandProperty FullName
if (-not $facade) { throw 'System.Runtime.dll facade not found (.NET Framework 4.5+ is required).' }

# /debug:pdbonly writes dist\BatteryWatts.pdb (needed by coverage.ps1); the exe is unchanged in behavior.
& $csc /nologo /target:winexe /optimize+ /debug:pdbonly /codepage:65001 `
    "/win32icon:$icon" "/win32manifest:$(Join-Path $root 'src\app.manifest')" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "/r:$facade" "/r:$winmd\Windows.Foundation.winmd" "/r:$winmd\Windows.ApplicationModel.winmd" `
    "/out:$exe" (Join-Path $root 'src\BatteryWatts.cs')
if ($LASTEXITCODE -ne 0) { throw "Build failed (csc exit code $LASTEXITCODE)." }
Write-Host "Built $exe ($([math]::Round((Get-Item $exe).Length / 1KB)) KB)"
