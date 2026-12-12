$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Z 字标志（方案 D 效果图左上角那种红色 Z）。
#   - zhub.png      : 红色 Z，透明底 —— 软件内左上角标志
#   - zhub.ico      : 朱红圆角方块 + 白色 Z —— 应用 / 窗口 / 任务栏 / 安装包图标
#   - logo-z.png    : 与 zhub.png 相同，留一份方便单独引用
#   - logo-z-icon.png / logo-z-white.png : 备用配色（红底白 Z / 白底红 Z）
# 全部用 GDI+ 矢量绘制，不依赖任何外部图片。
# 用法： pwsh -File make-logo.ps1
#        $env:ZHUB_LOGO_VARIANT='white'  → 图标改用「白底红 Z」

$outDir = 'D:\AAAiii\竹林鸟朱雀 Hub\app\assets'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

$accent = [System.Drawing.Color]::FromArgb(255, 0xD8, 0x3A, 0x2E)
$accentDeep = [System.Drawing.Color]::FromArgb(255, 0xC0, 0x2D, 0x22)
$white = [System.Drawing.Color]::White

$S = 256

function New-ZPath([double]$scale, [double]$cx, [double]$cy) {
    # 基准 256 画布上的 Z：上下横条 + 一条斜带
    $barT = 38.0; $top = 58.0; $bot = 198.0; $left = 58.0; $right = 198.0; $diagW = 46.0
    # 用「上横条 + 斜带 + 下横条」三个图形并集，尖角更干净
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.FillMode = [System.Drawing.Drawing2D.FillMode]::Winding
    $map = { param($x, $y) New-Object System.Drawing.PointF ([single]($cx + ($x - 128) * $scale)), ([single]($cy + ($y - 128) * $scale)) }

    $topRect = @(
        (& $map $left $top), (& $map $right $top), (& $map $right ($top + $barT)), (& $map $left ($top + $barT))
    )
    $botRect = @(
        (& $map $left ($bot - $barT)), (& $map $right ($bot - $barT)), (& $map $right $bot), (& $map $left $bot)
    )
    $diag = @(
        (& $map ($right - $diagW) $top), (& $map $right $top), (& $map ($left + $diagW) $bot), (& $map $left $bot)
    )
    $path.AddPolygon([System.Drawing.PointF[]]$topRect)
    $path.AddPolygon([System.Drawing.PointF[]]$botRect)
    $path.AddPolygon([System.Drawing.PointF[]]$diag)
    return $path
}

function New-RoundRectPath([double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc([single]$x, [single]$y, [single]$d, [single]$d, 180, 90)
    $p.AddArc([single]($x + $w - $d), [single]$y, [single]$d, [single]$d, 270, 90)
    $p.AddArc([single]($x + $w - $d), [single]($y + $h - $d), [single]$d, [single]$d, 0, 90)
    $p.AddArc([single]$x, [single]($y + $h - $d), [single]$d, [single]$d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-MarkBitmap([int]$size, [bool]$withTile, [System.Drawing.Color]$tileColor, [System.Drawing.Color]$zColor, [bool]$tileBorder) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $k = $size / 256.0
    if ($withTile) {
        $tile = New-RoundRectPath (8 * $k) (8 * $k) (240 * $k) (240 * $k) (56 * $k)
        $g.FillPath((New-Object System.Drawing.SolidBrush $tileColor), $tile)
        if ($tileBorder) {
            $pen = New-Object System.Drawing.Pen $accentDeep, ([single](7 * $k))
            $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
            $g.DrawPath($pen, $tile)
        }
        $tile.Dispose()
    }

    $scale = if ($withTile) { 0.74 * $k } else { 1.0 * $k }
    $z = New-ZPath $scale 128 128
    $brush = New-Object System.Drawing.SolidBrush $zColor
    $g.FillPath($brush, $z)
    # 同色描边把外凸尖角磨圆一点，更像字体而不是几何拼块
    $pen2 = New-Object System.Drawing.Pen $zColor, ([single](9 * $scale))
    $pen2.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPath($pen2, $z)
    $z.Dispose(); $brush.Dispose(); $pen2.Dispose(); $g.Dispose()
    return $bmp
}

# ---------- 产出 ----------
$markRed = New-MarkBitmap 256 $false $accent $accent $false          # 纯红 Z（软件内）
$iconRed = New-MarkBitmap 256 $true $accent $white $false            # 红底白 Z（图标）
$iconWhite = New-MarkBitmap 256 $true $white $accent $true           # 白底红 Z（备用）

$markRed.Save((Join-Path $outDir 'logo-z.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$iconRed.Save((Join-Path $outDir 'logo-z-icon.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$iconWhite.Save((Join-Path $outDir 'logo-z-white.png'), [System.Drawing.Imaging.ImageFormat]::Png)

# 软件内标志
$markRed.Save((Join-Path $outDir 'zhub.png'), [System.Drawing.Imaging.ImageFormat]::Png)

$variant = $env:ZHUB_LOGO_VARIANT
$iconSrc = if ($variant -eq 'white') { $iconWhite } else { $iconRed }

# ---------- 多尺寸 ICO ----------
function New-IconBitmap([int]$s, [System.Drawing.Bitmap]$src) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($src, 0, 0, $s, $s)
    $g.Dispose()
    return $bmp
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$blobs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s $iconSrc
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $blobs += ,@($s, $ms.ToArray())
    if ($s -eq 256) { $bmp.Save((Join-Path $outDir 'zhub-256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose(); $ms.Dispose()
}

$icoPath = Join-Path $outDir 'zhub.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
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

# ---------- 预览拼图 ----------
$W = 1180; $H = 420
$sheet = New-Object System.Drawing.Bitmap $W, $H, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
$light = [System.Drawing.Color]::FromArgb(255, 0xF4, 0xF6, 0xF9)
$dark = [System.Drawing.Color]::FromArgb(255, 0x15, 0x18, 0x1C)
$g.Clear($light)
$g.FillRectangle((New-Object System.Drawing.SolidBrush $dark), 0, 210, $W, 210)

$font = New-Object System.Drawing.Font('Microsoft YaHei UI', 12, [System.Drawing.FontStyle]::Regular)
$fontB = New-Object System.Drawing.Font('Microsoft YaHei UI', 12, [System.Drawing.FontStyle]::Bold)
$brushL = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0x5B, 0x63, 0x6B))
$brushD = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xC8, 0xCE, 0xD6))
$labels = @('软件内标志（红 Z）', '应用图标（红底白 Z）', '备用（白底红 Z）')
$imgs = @($markRed, $iconRed, $iconWhite)
$drawSizes = @(128, 64, 48, 32, 16)
for ($i = 0; $i -lt 3; $i++) {
    $x0 = 20 + $i * 390
    foreach ($half in 0..1) {
        $y0 = $half * 210
        $br = if ($half -eq 0) { $brushL } else { $brushD }
        $g.DrawString($labels[$i], $fontB, $br, $x0, ($y0 + 10))
        $x = $x0
        foreach ($s in $drawSizes) {
            $g.DrawImage($imgs[$i], $x, ($y0 + 40 + [int]((128 - $s) / 2)), $s, $s)
            $g.DrawString("$s", $font, $br, ($x + $s / 2 - 8), ($y0 + 172))
            $x += [Math]::Max($s, 44) + 22
        }
    }
}
$g.Dispose()
$preview = Join-Path $env:TEMP 'zhub-logo-sheet.png'
$sheet.Save($preview, [System.Drawing.Imaging.ImageFormat]::Png)
$sheet.Dispose()

$markRed.Dispose(); $iconRed.Dispose(); $iconWhite.Dispose()

Write-Output ('variant: ' + $(if ($variant) { $variant } else { 'red' }))
Write-Output ('icon written: ' + $icoPath + ' ' + (Get-Item $icoPath).Length + ' bytes')
Write-Output ('preview: ' + $preview)
