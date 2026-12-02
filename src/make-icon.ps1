param(
    [Parameter(Mandatory=$true)][string]$OutputPath,
    [string]$PngOutputPath = ""
)

Add-Type -AssemblyName System.Drawing
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = @()

foreach ($size in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear([System.Drawing.Color]::Transparent)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        try {
            $d = [single]($size * 0.44)
            $edge = [single]($size - 1)
            $path.AddArc(0, 0, $d, $d, 180, 90)
            $path.AddArc($edge - $d, 0, $d, $d, 270, 90)
            $path.AddArc($edge - $d, $edge - $d, $d, $d, 0, 90)
            $path.AddArc(0, $edge - $d, $d, $d, 90, 90)
            $path.CloseFigure()
            $accent = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 45, 212, 191))
            try { $g.FillPath($accent, $path) } finally { $accent.Dispose() }
        } finally { $path.Dispose() }

        $dark = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 14, 19, 22))
        try {
            $w = [single]($size * 0.14); $gap = [single]($size * 0.07)
            $x = [single]($size * 0.20); $bottom = [single]($size * 0.80)
            $heights = @(0.30, 0.50, 0.42)
            for ($i = 0; $i -lt 3; $i++) {
                $h = [single]($size * $heights[$i])
                $g.FillRectangle($dark, [single]($x + $i * ($w + $gap)), [single]($bottom - $h), $w, $h)
            }
        } finally { $dark.Dispose() }

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $images += ,$ms.ToArray()
        $ms.Dispose()
    } finally {
        $g.Dispose(); $bmp.Dispose()
    }
}

$full = [System.IO.Path]::GetFullPath($OutputPath)
$dir = [System.IO.Path]::GetDirectoryName($full)
if ($dir -and -not [System.IO.Directory]::Exists($dir)) { [System.IO.Directory]::CreateDirectory($dir) | Out-Null }
$stream = [System.IO.File]::Open($full, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$writer = New-Object System.IO.BinaryWriter($stream)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $writer.Write([byte]$(if ($s -eq 256) { 0 } else { $s }))
        $writer.Write([byte]$(if ($s -eq 256) { 0 } else { $s }))
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write($image) }
} finally {
    $writer.Dispose(); $stream.Dispose()
}

if ($PngOutputPath) {
    $pngFull = [System.IO.Path]::GetFullPath($PngOutputPath)
    $pngDir = [System.IO.Path]::GetDirectoryName($pngFull)
    if ($pngDir -and -not [System.IO.Directory]::Exists($pngDir)) { [System.IO.Directory]::CreateDirectory($pngDir) | Out-Null }
    [System.IO.File]::WriteAllBytes($pngFull, $images[$images.Count - 1])
}
