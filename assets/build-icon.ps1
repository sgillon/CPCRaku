# Makes CPCRaku's icons from icon_logo.jpg (this folder):
#   CPCRaku.ico      the program's icon on Windows (Explorer, the taskbar,
#                    launchers), built into CPCRaku.exe
#   window-icon.raw  the window's icon on Linux, built into the program and
#                    set through SDL: 128 x 128 pixels, 4 bytes each in the
#                    order B, G, R, A, rows top to bottom
#
# Run it from the repo root after changing the picture:
#     powershell -NoProfile -ExecutionPolicy Bypass -File assets\build-icon.ps1
#
# The picture's rounded square sits on white. It's cut out and its corners
# made transparent. "CPCRaku" can't be read below about 100 pixels, so the
# small sizes (64 and under) show the emblem alone, on the same background.
# The .ico holds each size as a PNG, which Windows reads natively (Vista on).
#
# Needs nothing but System.Drawing, so it runs on Windows only.

Add-Type -AssemblyName System.Drawing

$srcPath = Join-Path $PSScriptRoot 'icon_logo.jpg'
$icoPath = Join-Path $PSScriptRoot 'CPCRaku.ico'
$rawPath = Join-Path $PSScriptRoot 'window-icon.raw'
if (-not (Test-Path $srcPath)) { throw "Source not found: $srcPath" }
$src = [System.Drawing.Bitmap]::FromFile($srcPath)

# Squares in the 2048 x 2048 picture, each 8 pixels inside the rounded
# square's edge so no white shows at the cut.
# Whole: the rounded square (x 162-1885, y 141-1906, corner radius 362).
# Emblem: the emblem (x 486-1560, y 397-1467) with a margin, above the text
# (which starts at y 1580).
$whole  = @{ X = 170; Y = 170; Size = 1708 }
$emblem = @{ X = 384; Y = 293; Size = 1278 }
$radius = 354 / 1708   # the corner radius as a share of the side

function New-Icon([int]$size, $crop) {
    # The crop, scaled.
    $scaled = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($scaled)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode   = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $attributes = New-Object System.Drawing.Imaging.ImageAttributes
    $attributes.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)   # no light fringe at the edges
    $g.DrawImage($src, (New-Object System.Drawing.Rectangle 0, 0, $size, $size),
        $crop.X, $crop.Y, $crop.Size, $crop.Size, [System.Drawing.GraphicsUnit]::Pixel, $attributes)
    $g.Dispose()

    # Painted through a rounded square, smoothed, onto transparency.
    $icon = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($icon)
    $g.SmoothingMode   = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $d = [Math]::Max(2.0, 2 * $radius * $size)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($size - $d, 0, $d, $d, 270, 90)
    $path.AddArc($size - $d, $size - $d, $d, $d, 0, 90)
    $path.AddArc(0, $size - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $brush = New-Object System.Drawing.TextureBrush $scaled
    $g.FillPath($brush, $path)
    $brush.Dispose(); $path.Dispose(); $g.Dispose(); $scaled.Dispose()
    return $icon
}

function Get-Crop([int]$size) { if ($size -le 64) { $emblem } else { $whole } }

# The .ico.
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngs = foreach ($size in $sizes) {
    $icon = New-Icon $size (Get-Crop $size)
    $ms = New-Object System.IO.MemoryStream
    $icon.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $icon.Dispose()
    @{ Size = $size; Data = $ms.ToArray() }
}
$bw = New-Object System.IO.BinaryWriter([System.IO.File]::Create($icoPath))
try {
    $bw.Write([uint16]0)              # reserved
    $bw.Write([uint16]1)              # type: icon
    $bw.Write([uint16]$pngs.Count)
    $offset = 6 + 16 * $pngs.Count
    foreach ($p in $pngs) {
        $w = if ($p.Size -ge 256) { 0 } else { $p.Size }   # 0 means 256
        $bw.Write([byte]$w); $bw.Write([byte]$w)
        $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1)          # planes
        $bw.Write([uint16]32)         # bits per pixel
        $bw.Write([uint32]$p.Data.Length)
        $bw.Write([uint32]$offset)
        $offset += $p.Data.Length
    }
    foreach ($p in $pngs) { $bw.Write($p.Data) }
} finally { $bw.Close() }

# The raw window icon: the emblem, which suits a title bar and a dock.
$size = 128
$icon = New-Icon $size $emblem
$rect = New-Object System.Drawing.Rectangle 0, 0, $size, $size
$data = $icon.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$bytes = New-Object byte[] ($size * $size * 4)
for ($y = 0; $y -lt $size; $y++) {
    [System.Runtime.InteropServices.Marshal]::Copy([IntPtr]($data.Scan0.ToInt64() + $y * $data.Stride), $bytes, $y * $size * 4, $size * 4)
}
$icon.UnlockBits($data); $icon.Dispose()
[System.IO.File]::WriteAllBytes($rawPath, $bytes)

# Previews for checking by eye, when asked: -Preview <folder>.
if ($args.Count -ge 2 -and $args[0] -eq '-Preview') {
    foreach ($size in $sizes) {
        $icon = New-Icon $size (Get-Crop $size)
        $icon.Save((Join-Path $args[1] "icon-$size.png"), [System.Drawing.Imaging.ImageFormat]::Png)
        $icon.Dispose()
    }
}
$src.Dispose()

"Wrote $icoPath ($((Get-Item $icoPath).Length) bytes) and $rawPath ($((Get-Item $rawPath).Length) bytes)"
