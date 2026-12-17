# Makes the Microsoft Store screenshots (1920x1080 PNG) in packaging\store\screenshots\<language>\.
#   powershell -ExecutionPolicy Bypass -File .\packaging\make-screenshots.ps1
# Slide 3 frames a screenshot of the Store build's settings window, taken by hand (e.g. ShareX,
# window capture) and saved as packaging\store\settings-<language>.png; it is skipped if missing.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path $PSScriptRoot
$outRoot = Join-Path $PSScriptRoot 'store\screenshots'
$SlideW = 1920; $SlideH = 1080

# ---- drawing helpers -----------------------------------------------------------------------
function New-Font([string]$name, [single]$px) {
    New-Object System.Drawing.Font $name, $px, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
}
function Brush([int]$r, [int]$g, [int]$b) { New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb($r, $g, $b)) }

# Background, logo + name, headline and subtitle. Returns the Graphics to draw the picture on.
function New-Slide([string]$headline, [string]$subtitle) {
    $bmp = New-Object System.Drawing.Bitmap $SlideW, $SlideH
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point $SlideW, $SlideH), ([System.Drawing.Color]::FromArgb(15, 23, 42)), ([System.Drawing.Color]::FromArgb(30, 41, 59))
    $g.FillRectangle($bg, 0, 0, $SlideW, $SlideH)
    $logo = [System.Drawing.Image]::FromFile((Join-Path $root 'docs\images\logo.png'))
    $g.DrawImage($logo, 110, 70, 64, 64); $logo.Dispose()
    $g.DrawString('Battery Watts', (New-Font 'Segoe UI Semibold' 34), (Brush 203 213 225), 186, 80)
    $hFont = New-Font 'Segoe UI Semibold' 66
    $g.DrawString($headline, $hFont, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF 104, 170, 1700, 190))
    $hHeight = $g.MeasureString($headline, $hFont, 1700).Height   # one or two lines
    $g.DrawString($subtitle, (New-Font 'Segoe UI' 34), (Brush 148 163 184), (New-Object System.Drawing.RectangleF 110, (180 + $hHeight), 1700, 100))
    @{ Bitmap = $bmp; Graphics = $g }
}

# Draws an image centered in the lower area, with a soft shadow.
function Draw-Picture($slide, [System.Drawing.Image]$img, [double]$scale) {
    $g = $slide.Graphics
    $w = [int]($img.Width * $scale); $h = [int]($img.Height * $scale)
    $x = [int](($SlideW - $w) / 2); $y = [int](480 + (540 - $h) / 2)
    for ($i = 12; $i -ge 1; $i--) {
        $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(6, 0, 0, 0))), $x - $i, $y - $i + 8, $w + 2 * $i, $h + 2 * $i)
    }
    $g.DrawImage($img, $x, $y, $w, $h)
}

function Save-Slide($slide, [string]$path) {
    $slide.Graphics.Dispose()
    $slide.Bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $slide.Bitmap.Dispose()
}

# ---- texts ---------------------------------------------------------------------------------
$texts = [ordered]@{
    "pt-BR" = @{ sep = ","
        h1 = 'Quantos watts entram na bateria e quantos o notebook gasta'
        s1 = 'Ao vivo na barra de tarefas do Windows, atualizado a cada 2 segundos.'
        h2 = 'Verde carrega, vermelho consome'
        s2 = 'Na bateria, o consumo do PC inteiro. Na tomada, processador mais placa de vídeo NVIDIA.'
        inL = 'entrando na bateria'; outL = 'sendo gasto'
        h3 = 'Leve, simples e sem coleta de dados'
        s3 = 'Português, English e Español. Inicia com o Windows, se você quiser.' }
    "en-US" = @{ sep = "."
        h1 = 'How many watts go into your battery and how many your laptop uses'
        s1 = 'Live in the Windows taskbar, updated every 2 seconds.'
        h2 = 'Green charges, red uses'
        s2 = 'On battery, the whole PC''s draw. Plugged in, the CPU plus the NVIDIA graphics card.'
        inL = 'going into the battery'; outL = 'being used'
        h3 = 'Light, simple, no data collection'
        s3 = 'English, Português and Español. Starts with Windows if you want it to.' }
}

$tray = [System.Drawing.Image]::FromFile((Join-Path $root 'docs\images\tray.png'))
try {
    foreach ($code in $texts.Keys) {
        $t = $texts[$code]
        $dir = Join-Path $outRoot $code
        New-Item -ItemType Directory -Force $dir | Out-Null

        # 1. the real taskbar
        $s = New-Slide $t.h1 $t.s1
        Draw-Picture $s $tray 2.8
        Save-Slide $s (Join-Path $dir '1-taskbar.png')

        # 2. the two numbers, large, in the icon's font and colors
        $s = New-Slide $t.h2 $t.s2
        $g = $s.Graphics
        $big = New-Object System.Drawing.Font 'Segoe UI', 150, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
        $label = New-Font 'Segoe UI' 46
        $g.DrawString(('30' + $t.sep + '9 W'), $big, (Brush 60 220 90), 380, 500)
        $g.DrawString(('17' + $t.sep + '6 W'), $big, (Brush 255 80 80), 380, 720)
        $g.DrawString($t.inL, $label, (Brush 203 213 225), 960, 570)
        $g.DrawString($t.outL, $label, (Brush 203 213 225), 960, 790)
        Save-Slide $s (Join-Path $dir '2-colors.png')

        # 3. the settings window (Store build)
        $shotPath = Join-Path $PSScriptRoot "store\settings-$code.png"
        if (Test-Path $shotPath) {
            $shot = [System.Drawing.Image]::FromFile($shotPath)
            $s = New-Slide $t.h3 $t.s3
            Draw-Picture $s $shot ([math]::Min(1.6, 520.0 / $shot.Height))
            Save-Slide $s (Join-Path $dir '3-settings.png')
            $shot.Dispose()
        } else { Write-Host "Skipped $code 3-settings.png: $shotPath not found." }
    }
} finally {
    $tray.Dispose()
}
Write-Host "Wrote $outRoot\<language>\1-taskbar.png, 2-colors.png, 3-settings.png"
