# Generates app.ico (16/20/24/32/40/48/64/128/256) with GDI+.
# No external tools: uses System.Drawing from the .NET Framework.
#
#   powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
#
# ASCII-only on purpose (Windows PowerShell 5.1 needs a BOM for UTF-8 scripts).

param(
    [string]$OutFile = "",
    [string]$PreviewFile = ""
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
if ([string]::IsNullOrEmpty($OutFile)) { $OutFile = Join-Path $root "app.ico" }

function Color([int]$r, [int]$g, [int]$b, [int]$a = 255) {
    return [System.Drawing.Color]::FromArgb($a, $r, $g, $b)
}

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]($r * 2.0)
    if ($d -le 0.01) {
        $path.AddRectangle((New-Object System.Drawing.RectangleF($x, $y, $w, $h)))
        return $path
    }
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconBitmap([int]$S) {
    $bmp = New-Object System.Drawing.Bitmap($S, $S, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $hair = [float][Math]::Max(0.9, $S * 0.010)
    $pad = [float]($S * 0.030)

    # ---- rounded background ----
    $bgRect = New-Object System.Drawing.RectangleF($pad, $pad, ($S - 2 * $pad), ($S - 2 * $pad))
    $bgPath = New-RoundedPath $pad $pad ($S - 2 * $pad) ($S - 2 * $pad) ([float]($S * 0.175))

    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($bgRect, (Color 62 75 94), (Color 27 32 41), 90.0)
    $g.FillPath($bgBrush, $bgPath)

    $edgePen = New-Object System.Drawing.Pen((Color 14 18 24), $hair)
    $g.DrawPath($edgePen, $bgPath)

    # very subtle top highlight inside the background
    $glowPen = New-Object System.Drawing.Pen((Color 255 255 255 22), [float][Math]::Max(0.9, $S * 0.008))
    $glowPath = New-RoundedPath ($pad + $hair) ($pad + $hair) ($S - 2 * $pad - 2 * $hair) ($S - 2 * $pad - 2 * $hair) ([float]($S * 0.16))
    $g.DrawPath($glowPen, $glowPath)

    # ---- block geometry ----
    $side = [float]($S * 0.660)
    $cx = [float]($S / 2.0)
    $cy = [float]($S * 0.525)
    $left = $cx - $side / 2.0
    $top = $cy - $side / 2.0
    $radius = [float]($side * 0.055)

    # drop shadow
    $shadowBrush = New-Object System.Drawing.SolidBrush((Color 0 0 0 70))
    $shadowPath = New-RoundedPath ($left + $S * 0.012) ($top + $S * 0.022) $side $side $radius
    $g.FillPath($shadowBrush, $shadowPath)

    $blockPath = New-RoundedPath $left $top $side $side $radius

    # dirt body
    $dirtBrush = New-Object System.Drawing.SolidBrush((Color 156 107 63))
    $g.FillPath($dirtBrush, $blockPath)

    # grass band (clipped to block)
    $g.SetClip($blockPath)
    $grassH = [float]($side * 0.340)
    $grassBrush = New-Object System.Drawing.SolidBrush((Color 111 191 74))
    $g.FillRectangle($grassBrush, $left, $top, $side, $grassH)

    # grass highlight + dirt line
    $hiBrush = New-Object System.Drawing.SolidBrush((Color 147 217 107))
    $g.FillRectangle($hiBrush, $left, $top, $side, [float][Math]::Max(0.8, $side * 0.045))

    $linePen = New-Object System.Drawing.Pen((Color 79 148 51), [float][Math]::Max(0.8, $side * 0.035))
    $g.DrawLine($linePen, $left, ($top + $grassH), ($left + $side), ($top + $grassH))

    # grass tufts hanging over the dirt (irregular pixel-art fringe)
    $drips = @(
        @(0.05, 0.100, 0.045), @(0.21, 0.060, 0.030), @(0.39, 0.090, 0.055),
        @(0.57, 0.050, 0.028), @(0.69, 0.110, 0.040), @(0.85, 0.070, 0.050)
    )
    foreach ($drip in $drips) {
        $dw = [float]($side * $drip[1])
        $dh = [float]($side * $drip[2])
        $dx = [float]($left + $side * $drip[0])
        $dy = [float]($top + $grassH - $dh * 0.55)
        $g.FillRectangle($grassBrush, $dx, $dy, $dw, $dh)
    }

    # dirt speckles (fixed positions, pixel-art feel)
    $speckDark = New-Object System.Drawing.SolidBrush((Color 126 80 40))
    $speckLight = New-Object System.Drawing.SolidBrush((Color 176 126 78))
    $speck = [float][Math]::Max(0.8, $side * 0.055)
    $spots = @(
        @(0.17, 0.50, 0), @(0.37, 0.66, 1), @(0.60, 0.52, 0),
        @(0.78, 0.71, 1), @(0.27, 0.84, 0), @(0.55, 0.90, 1),
        @(0.70, 0.86, 0), @(0.46, 0.78, 0)
    )
    foreach ($spot in $spots) {
        $sx = [float]($left + $side * $spot[0])
        $sy = [float]($top + $side * $spot[1])
        $brush = $speckDark
        if ($spot[2] -eq 1) { $brush = $speckLight }
        $g.FillRectangle($brush, $sx, $sy, $speck, $speck)
    }
    $g.ResetClip()

    # block outline
    $blockPen = New-Object System.Drawing.Pen((Color 20 24 30), [float][Math]::Max(1.0, $side * 0.024))
    $g.DrawPath($blockPen, $blockPath)

    # ---- download arrow ----
    $shaftHalf = [float]($side * 0.075)
    $headHalf = [float]($side * 0.215)
    $y0 = [float]($top + $side * 0.405)
    $y1 = [float]($top + $side * 0.600)
    $y2 = [float]($top + $side * 0.865)

    $arrow = New-Object System.Drawing.Drawing2D.GraphicsPath
    $arrow.AddPolygon([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF(($cx - $shaftHalf), $y0)),
        (New-Object System.Drawing.PointF(($cx + $shaftHalf), $y0)),
        (New-Object System.Drawing.PointF(($cx + $shaftHalf), $y1)),
        (New-Object System.Drawing.PointF(($cx + $headHalf), $y1)),
        (New-Object System.Drawing.PointF($cx, $y2)),
        (New-Object System.Drawing.PointF(($cx - $headHalf), $y1)),
        (New-Object System.Drawing.PointF(($cx - $shaftHalf), $y1))
    ))

    # shadow under the arrow
    $arrowShadow = $arrow.Clone()
    $offset = [float][Math]::Max(0.7, $side * 0.030)
    $arrowShadow.Transform((New-Object System.Drawing.Drawing2D.Matrix(1, 0, 0, 1, 0, $offset)))
    $g.FillPath((New-Object System.Drawing.SolidBrush((Color 35 25 12 90))), $arrowShadow)

    $g.FillPath([System.Drawing.Brushes]::White, $arrow)

    $arrowPen = New-Object System.Drawing.Pen((Color 255 255 255), [float][Math]::Max(0.7, $side * 0.012))
    $g.DrawPath($arrowPen, $arrow)

    $g.Dispose()
    return $bmp
}

function ConvertTo-PngBytes([System.Drawing.Bitmap]$bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    $ms.Dispose()
    return $bytes
}

function ConvertTo-DibBytes([System.Drawing.Bitmap]$bmp) {
    $S = $bmp.Width
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)

    # BITMAPINFOHEADER
    $bw.Write([UInt32]40)
    $bw.Write([Int32]$S)
    $bw.Write([Int32]($S * 2))     # height doubled: XOR + AND
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]0)           # BI_RGB
    $bw.Write([UInt32]($S * $S * 4))
    $bw.Write([Int32]0)
    $bw.Write([Int32]0)
    $bw.Write([UInt32]0)
    $bw.Write([UInt32]0)

    # bottom-up BGRA
    for ($y = $S - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $S; $x++) {
            $c = $bmp.GetPixel($x, $y)
            $bw.Write([byte]$c.B)
            $bw.Write([byte]$c.G)
            $bw.Write([byte]$c.R)
            $bw.Write([byte]$c.A)
        }
    }

    # AND mask, rows padded to 4 bytes
    $maskRow = [int]([Math]::Floor(($S + 31) / 32) * 4)
    $mask = New-Object byte[] ($maskRow * $S)
    $bw.Write($mask)

    $bw.Flush()
    $bytes = $ms.ToArray()
    $bw.Dispose()
    $ms.Dispose()
    return $bytes
}

function Write-Ico([int[]]$sizes, [string]$path) {
    $bitmaps = @()
    $blobs = New-Object 'System.Collections.Generic.List[byte[]]'

    foreach ($s in $sizes) {
        $bmp = New-IconBitmap $s
        $bitmaps += $bmp
        if ($s -ge 256) { $blobs.Add([byte[]](ConvertTo-PngBytes $bmp)) }
        else { $blobs.Add([byte[]](ConvertTo-DibBytes $bmp)) }
    }

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)

    $bw.Write([UInt16]0)          # reserved
    $bw.Write([UInt16]1)          # type: icon
    $bw.Write([UInt16]$sizes.Count)

    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $dim = 0
        if ($s -lt 256) { $dim = $s }
        $blob = $blobs[$i]
        $bw.Write([byte]$dim)
        $bw.Write([byte]$dim)
        $bw.Write([byte]0)        # palette
        $bw.Write([byte]0)        # reserved
        $bw.Write([UInt16]1)      # planes
        $bw.Write([UInt16]32)     # bpp
        $bw.Write([UInt32]$blob.Length)
        $bw.Write([UInt32]$offset)
        $offset += $blob.Length
    }

    foreach ($blob in $blobs) { $bw.Write([byte[]]$blob, 0, $blob.Length) }

    $bw.Flush()
    [System.IO.File]::WriteAllBytes($path, $ms.ToArray())
    $bw.Dispose()
    $ms.Dispose()

    foreach ($bmp in $bitmaps) { $bmp.Dispose() }
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
Write-Ico $sizes $OutFile
Write-Host ("icon written: {0}  ({1:N0} bytes)" -f $OutFile, (Get-Item $OutFile).Length)

if (-not [string]::IsNullOrEmpty($PreviewFile)) {
    $preview = New-IconBitmap 256
    $preview.Save($PreviewFile, [System.Drawing.Imaging.ImageFormat]::Png)
    $preview.Dispose()
    Write-Host ("preview written: " + $PreviewFile)
}
