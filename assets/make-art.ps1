# Draws the Battery Watts logo and writes every image made from it:
#   assets\BatteryWatts.ico            app icon (exe, taskbar, settings window, shortcuts)
#   docs\images\logo.png               256 px logo for the README
#   docs\images\social-preview.png     1280x640 image for GitHub's "Social preview" setting
#   packaging\images\*.png             tiles for the Microsoft Store (MSIX) package
#   packaging\store\logos\*.png        Store listing art: 9:16 poster, 1:1 box art, 300/150/71 px tiles
# assets\logo.svg is the same drawing as a vector (keep the two in step).
#   powershell -ExecutionPolicy Bypass -File .\assets\make-art.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot

# Geometry on a 32-unit grid; the same numbers are in logo.svg.
$TileTop = [System.Drawing.Color]::FromArgb(52, 211, 153)     # #34D399
$TileBottom = [System.Drawing.Color]::FromArgb(5, 150, 105)   # #059669
$BoltColor = [System.Drawing.Color]::FromArgb(4, 120, 87)     # #047857

function New-RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

# Draws the logo into a square of $size pixels at ($ox, $oy).
function Draw-Logo([System.Drawing.Graphics]$g, [single]$ox, [single]$oy, [single]$size) {
    $u = $size / 32.0
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    # tile
    $tile = New-RoundRect ($ox + 1 * $u) ($oy + 1 * $u) (30 * $u) (30 * $u) (7 * $u)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF $ox, $oy), (New-Object System.Drawing.PointF $ox, ($oy + $size)), $TileTop, $TileBottom
    $g.FillPath($grad, $tile)
    # battery body and terminal (white)
    $body = New-RoundRect ($ox + 5 * $u) ($oy + 10 * $u) (19 * $u) (12 * $u) (2.5 * $u)
    $g.FillPath([System.Drawing.Brushes]::White, $body)
    $term = New-RoundRect ($ox + 24.5 * $u) ($oy + 13.5 * $u) (2.5 * $u) (5 * $u) (1 * $u)
    $g.FillPath([System.Drawing.Brushes]::White, $term)
    # lightning bolt
    $pts = @(@(16.5, 11.5), @(10.5, 17), @(14, 17), @(12.5, 20.5), @(18.5, 15), @(15, 15), @(16.5, 11.5)) |
        ForEach-Object { New-Object System.Drawing.PointF ($ox + $_[0] * $u), ($oy + $_[1] * $u) }
    $g.FillPolygon((New-Object System.Drawing.SolidBrush $BoltColor), [System.Drawing.PointF[]]$pts)
    $grad.Dispose(); $tile.Dispose(); $body.Dispose(); $term.Dispose()
}

function New-LogoBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    Draw-Logo $g 0 0 $s
    $g.Dispose()
    $bmp
}

# ---- .ico: BMP entries for small sizes (readable by every Windows API), PNG for 256 ----
function Write-Icon([string]$path) {
    $sizes = 16, 20, 24, 32, 40, 48, 64, 256
    $images = foreach ($s in $sizes) {
        $bmp = New-LogoBitmap $s
        $ms = New-Object System.IO.MemoryStream
        if ($s -ge 256) {
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        } else {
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
        $s = $sizes[$i]; $len = $images[$i].Length
        $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256))   # 256 is stored as 0
        $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32)
        $w.Write([uint32]$len); $w.Write([uint32]$offset)
        $offset += $len
    }
    foreach ($b in $images) { $w.Write($b) }
    $w.Flush()
    [IO.File]::WriteAllBytes($path, $out.ToArray())
}

# ---- social preview: 1280x640, logo + name + one line ----
function Write-SocialPreview([string]$path) {
    $W = 1280; $H = 640
    $bmp = New-Object System.Drawing.Bitmap $W, $H
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point $W, $H), ([System.Drawing.Color]::FromArgb(15, 23, 42)), ([System.Drawing.Color]::FromArgb(30, 41, 59))
    $g.FillRectangle($bg, 0, 0, $W, $H)
    Draw-Logo $g 120 176 288
    $title = New-Object System.Drawing.Font 'Segoe UI Semibold', 76, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $sub = New-Object System.Drawing.Font 'Segoe UI', 34, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $small = New-Object System.Drawing.Font 'Segoe UI', 26, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawString('Battery Watts', $title, [System.Drawing.Brushes]::White, 470, 200)
    $g.DrawString('Charging and power draw, live', $sub, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(203, 213, 225))), 474, 310)
    $g.DrawString('in the Windows taskbar', $sub, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(203, 213, 225))), 474, 356)
    # the two tray numbers, as on the icon
    $num = New-Object System.Drawing.Font 'Segoe UI Semibold', 40, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawString('45.2 W', $num, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(60, 220, 90))), 474, 430)
    $g.DrawString('12.8 W', $num, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 80, 80))), 680, 430)
    $g.DrawString(('Free and open source  ' + [char]0x00B7 + '  Windows 10 / 11'), $small, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(148, 163, 184))), 476, 510)
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# ---- MSIX (Microsoft Store) tiles: transparent canvas, logo centered at $scale of the height ----
function Write-Tile([string]$path, [int]$w, [int]$h, [double]$scale) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = [single]([math]::Round($h * $scale))
    Draw-Logo $g (($w - $s) / 2) (($h - $s) / 2) $s
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# ---- Store listing art (Partner Center > Store logos): dark background, logo, name ----
# Text is the app name only, so one image serves every listing language.
function Write-StoreArt([string]$path, [int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point $w, $h), ([System.Drawing.Color]::FromArgb(15, 23, 42)), ([System.Drawing.Color]::FromArgb(30, 41, 59))
    $g.FillRectangle($bg, 0, 0, $w, $h)
    $logoSize = [single]([math]::Min($w, $h) * 0.5)
    $nameFont = New-Object System.Drawing.Font 'Segoe UI Semibold', ([single]($w * 0.085)), ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $nameSize = $g.MeasureString('Battery Watts', $nameFont)
    $gap = $logoSize * 0.12
    $top = ($h - ($logoSize + $gap + $nameSize.Height)) / 2
    Draw-Logo $g (($w - $logoSize) / 2) $top $logoSize
    $g.DrawString('Battery Watts', $nameFont, [System.Drawing.Brushes]::White, (($w - $nameSize.Width) / 2), ($top + $logoSize + $gap))
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# 16:9 "super hero" art: no product name allowed, and the Store lays its title and Install
# button over the left side, so the logo sits on the right.
function Write-HeroArt([string]$path, [int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point $w, $h), ([System.Drawing.Color]::FromArgb(15, 23, 42)), ([System.Drawing.Color]::FromArgb(30, 41, 59))
    $g.FillRectangle($bg, 0, 0, $w, $h)
    $logoSize = [single]($h * 0.5)
    Draw-Logo $g ($w * 0.72 - $logoSize / 2) (($h - $logoSize) / 2) $logoSize
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

$images = Join-Path $root 'docs\images'
New-Item -ItemType Directory -Force $images | Out-Null
Write-Icon (Join-Path $root 'assets\BatteryWatts.ico')
$logo = New-LogoBitmap 256; $logo.Save((Join-Path $images 'logo.png'), [System.Drawing.Imaging.ImageFormat]::Png); $logo.Dispose()
Write-SocialPreview (Join-Path $images 'social-preview.png')

$tiles = Join-Path $root 'packaging\images'
New-Item -ItemType Directory -Force $tiles | Out-Null
Write-Tile (Join-Path $tiles 'Square44x44Logo.png') 44 44 1.0
Write-Tile (Join-Path $tiles 'StoreLogo.png') 50 50 1.0
Write-Tile (Join-Path $tiles 'Square150x150Logo.png') 150 150 0.6
Write-Tile (Join-Path $tiles 'Wide310x150Logo.png') 310 150 0.6
$storeArt = Join-Path $root 'packaging\store\logos'
New-Item -ItemType Directory -Force $storeArt | Out-Null
Write-StoreArt (Join-Path $storeArt 'poster-1440x2160.png') 1440 2160
Write-StoreArt (Join-Path $storeArt 'box-2160x2160.png') 2160 2160
Write-HeroArt (Join-Path $storeArt 'hero-3840x2160.png') 3840 2160
foreach ($s in 300, 150, 71) {
    $logo = New-LogoBitmap $s; $logo.Save((Join-Path $storeArt "tile-${s}x${s}.png"), [System.Drawing.Imaging.ImageFormat]::Png); $logo.Dispose()
}
Write-Host 'Wrote assets\BatteryWatts.ico, docs\images\logo.png, docs\images\social-preview.png, packaging\images\*.png, packaging\store\logos\*.png'
