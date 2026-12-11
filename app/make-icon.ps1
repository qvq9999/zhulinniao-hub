$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# 应用图标 = 竹林鸟官方图标（原版 SetupIconZG3.ico：黑色圆角底 + 白色鸟形圆标，四角透明）。
# 这里只把它按多尺寸重新封装成 ICO，图形本身完全用官方的，不做任何改画。
$outDir = 'D:\AAAiii\竹林鸟朱雀 Hub\app\assets'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

$candidates = @()
if ($env:ZHUB_ICON_SRC) { $candidates += $env:ZHUB_ICON_SRC }
$candidates += (Join-Path $outDir 'official-logo.ico')
$candidates += 'D:\ZHUAUDIO HUB (CM002X1)\SetupIconZG3.ico'
$candidates += 'D:\ZHUAUDIO HUB (CM002X1)\UI\Resources\Skin\Images\MainWindow\Icon.ico'

$srcIco = $null
foreach ($c in $candidates) { if ($c -and (Test-Path -LiteralPath $c)) { $srcIco = $c; break } }
if (-not $srcIco) { throw '找不到官方图标（SetupIconZG3.ico / Icon.ico），可用 $env:ZHUB_ICON_SRC 指定' }

# 取官方 ICO 里最大的一帧
$ico = New-Object System.Drawing.Icon($srcIco)
$srcBmp = $ico.ToBitmap()
$g0 = [System.Drawing.Graphics]::FromImage($srcBmp)
$g0.Dispose()

$logo = New-Object System.Drawing.Bitmap 256, 256, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g1 = [System.Drawing.Graphics]::FromImage($logo)
$g1.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g1.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g1.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g1.Clear([System.Drawing.Color]::Transparent)
$g1.DrawImage($srcBmp, 0, 0, 256, 256)
$g1.Dispose(); $srcBmp.Dispose(); $ico.Dispose()

# 官方标存一份到 assets，方便以后脱离原版目录重新生成
$logo.Save((Join-Path $outDir 'official-logo.png'), [System.Drawing.Imaging.ImageFormat]::Png)

function New-IconBitmap([int]$s, [System.Drawing.Bitmap]$logoBmp) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($logoBmp, 0, 0, $s, $s)
    $g.Dispose()
    return $bmp
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$blobs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s $logo
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $blobs += ,@($s, $ms.ToArray())
    if ($s -eq 256) {
        $bmp.Save((Join-Path $outDir 'zhub.png'), [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Save((Join-Path $outDir 'zhub-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $bmp.Dispose(); $ms.Dispose()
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
    $bw.Write([byte]$dim); $bw.Write([byte]$dim)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($b in $blobs) { $bw.Write([byte[]]$b[1]) }
$bw.Flush(); $bw.Close(); $fs.Close()
$logo.Dispose()

Write-Output ('官方标来源: ' + $srcIco)
Write-Output ('icon written: ' + $icoPath + ' ' + (Get-Item $icoPath).Length + ' bytes')
