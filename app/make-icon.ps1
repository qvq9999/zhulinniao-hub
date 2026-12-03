$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$outDir = 'D:\AAAiii\竹林鸟朱雀 Hub\app\assets'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

function New-IconBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [double]$s * 0.03
    $w = [double]$s - 2 * $pad
    $r = $w * 0.235
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($pad + $w - 2 * $r, $pad, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($pad + $w - 2 * $r, $pad + $w - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($pad, $pad + $w - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 195, 59, 46))
    $g.FillPath($brush, $path)

    # headphones: headband arc + two cups
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single]($s * 0.085))
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $cx = $s / 2.0
    $bandR = $s * 0.235
    $bandY = $s * 0.44
    $rect = New-Object System.Drawing.RectangleF ($cx - $bandR), ($bandY - $bandR), (2 * $bandR), (2 * $bandR)
    $g.DrawArc($pen, $rect, 190, 160)

    $cupW = $s * 0.155
    $cupH = $s * 0.30
    $cupY = $s * 0.50
    $rr = $cupW * 0.42
    foreach ($leftX in @(($cx - $bandR - $cupW * 0.30), ($cx + $bandR - $cupW * 0.70))) {
        $cp = New-Object System.Drawing.Drawing2D.GraphicsPath
        $cp.AddArc([single]$leftX, [single]$cupY, [single](2 * $rr), [single](2 * $rr), 180, 90)
        $cp.AddArc([single]($leftX + $cupW - 2 * $rr), [single]$cupY, [single](2 * $rr), [single](2 * $rr), 270, 90)
        $cp.AddArc([single]($leftX + $cupW - 2 * $rr), [single]($cupY + $cupH - 2 * $rr), [single](2 * $rr), [single](2 * $rr), 0, 90)
        $cp.AddArc([single]$leftX, [single]($cupY + $cupH - 2 * $rr), [single](2 * $rr), [single](2 * $rr), 90, 90)
        $cp.CloseFigure()
        $g.FillPath($white, $cp)
        $cp.Dispose()
    }

    $pen.Dispose()
    $brush.Dispose()
    $white.Dispose()
    $path.Dispose()
    $g.Dispose()
    return $bmp
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$blobs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $blobs += ,@($s, $ms.ToArray())
    if ($s -eq 256) { $bmp.Save((Join-Path $outDir 'zhub-256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    $ms.Dispose()
}

$icoPath = Join-Path $outDir 'zhub.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$blobs.Count)
$offset = 6 + 16 * $blobs.Count
foreach ($b in $blobs) {
    $s = $b[0]; $data = $b[1]
    $dim = 0
    if ($s -lt 256) { $dim = $s }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($b in $blobs) { $bw.Write([byte[]]$b[1]) }
$bw.Flush(); $bw.Close(); $fs.Close()

Write-Output ('icon written: ' + $icoPath + ' ' + (Get-Item $icoPath).Length + ' bytes')
