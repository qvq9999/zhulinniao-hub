$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# 把生成的黑线白底线稿图标转成「白色线条 + 透明底」的蒙版 PNG。
# 运行时用 OpacityMask 着色：选中态反白、未选中态灰色，图标形状完全来自线稿。
$raw = $env:ZHUB_ICON_RAW
if (-not $raw) { $raw = Join-Path $PSScriptRoot 'assets\icons-raw' }
$out = Join-Path $PSScriptRoot 'assets\icons'
if (-not (Test-Path $raw)) { throw "找不到线稿源目录：$raw（可用 `$env:ZHUB_ICON_RAW 指定）" }
New-Item -ItemType Directory -Path $out -Force | Out-Null

$SIZE = 128

function Convert-Mask([string]$srcPath, [string]$dstPath) {
    $src = [System.Drawing.Bitmap]::FromFile($srcPath)
    $sw = $src.Width; $sh = $src.Height

    # 先在 256 预览上找内容包围盒
    $P = 256
    $prev = New-Object System.Drawing.Bitmap $P, $P, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($prev)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::White)
    $g.DrawImage($src, 0, 0, $P, $P)
    $g.Dispose()

    $rect = New-Object System.Drawing.Rectangle 0, 0, $P, $P
    $data = $prev.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $bytes = New-Object byte[] ($stride * $P)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $prev.UnlockBits($data)
    $prev.Dispose()

    $minX = $P; $minY = $P; $maxX = -1; $maxY = -1
    for ($y = 0; $y -lt $P; $y++) {
        $row = $y * $stride
        for ($x = 0; $x -lt $P; $x++) {
            $i = $row + $x * 4
            $lum = ($bytes[$i] + $bytes[$i + 1] + $bytes[$i + 2]) / 3.0
            if ($lum -lt 200) {
                if ($x -lt $minX) { $minX = $x }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    if ($maxX -lt 0) { $src.Dispose(); throw "空白图标：$srcPath" }

    # 映射回原图坐标，四周留 4% 边距
    $sx = $sw / [double]$P; $sy = $sh / [double]$P
    $cx = [double]$minX * $sx; $cy = [double]$minY * $sy
    $cw = [double]($maxX - $minX + 1) * $sx; $ch = [double]($maxY - $minY + 1) * $sy
    $pad = [Math]::Max($cw, $ch) * 0.04
    $cx -= $pad; $cy -= $pad; $cw += 2 * $pad; $ch += 2 * $pad
    $crop = New-Object System.Drawing.RectangleF ([single]$cx), ([single]$cy), ([single]$cw), ([single]$ch)

    # 等比放进 SIZE×SIZE
    $scale = [Math]::Min($SIZE / $cw, $SIZE / $ch)
    $dw = $cw * $scale; $dh = $ch * $scale
    $dx = ($SIZE - $dw) / 2.0; $dy = ($SIZE - $dh) / 2.0

    $bmp = New-Object System.Drawing.Bitmap $SIZE, $SIZE, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g2 = [System.Drawing.Graphics]::FromImage($bmp)
    $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g2.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g2.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g2.Clear([System.Drawing.Color]::White)
    $dest = New-Object System.Drawing.RectangleF ([single]$dx), ([single]$dy), ([single]$dw), ([single]$dh)
    $g2.DrawImage($src, $dest, $crop, [System.Drawing.GraphicsUnit]::Pixel)
    $g2.Dispose()
    $src.Dispose()

    # 白底黑线 -> 白色线条 + 透明底（alpha = 255 - 亮度）
    $r2 = New-Object System.Drawing.Rectangle 0, 0, $SIZE, $SIZE
    $d2 = $bmp.LockBits($r2, [System.Drawing.Imaging.ImageLockMode]::ReadWrite, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $st2 = $d2.Stride
    $b2 = New-Object byte[] ($st2 * $SIZE)
    [System.Runtime.InteropServices.Marshal]::Copy($d2.Scan0, $b2, 0, $b2.Length)
    for ($y = 0; $y -lt $SIZE; $y++) {
        $row = $y * $st2
        for ($x = 0; $x -lt $SIZE; $x++) {
            $i = $row + $x * 4
            $lum = ($b2[$i] + $b2[$i + 1] + $b2[$i + 2]) / 3.0
            $a = 255 - $lum
            if ($a -lt 12) { $a = 0 }
            $b2[$i] = 255; $b2[$i + 1] = 255; $b2[$i + 2] = 255
            $b2[$i + 3] = [byte]$a
        }
    }
    [System.Runtime.InteropServices.Marshal]::Copy($b2, 0, $d2.Scan0, $b2.Length)
    $bmp.UnlockBits($d2)
    $bmp.Save($dstPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

$n = 0
Get-ChildItem -LiteralPath $raw -Filter *.png | ForEach-Object {
    $dst = Join-Path $out $_.Name
    Convert-Mask $_.FullName $dst
    $n++
}

# 拼一张预览图，方便一眼检查整套图标
$files = Get-ChildItem -LiteralPath $out -Filter *.png | Sort-Object Name
$cols = 5; $cell = 96; $pad = 14
$rows = [Math]::Ceiling($files.Count / $cols)
$sheet = New-Object System.Drawing.Bitmap ($cols * ($cell + $pad) + $pad), ($rows * ($cell + $pad) + $pad)
$gs = [System.Drawing.Graphics]::FromImage($sheet)
$gs.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$gs.Clear([System.Drawing.Color]::FromArgb(255, 244, 246, 249))
$font = New-Object System.Drawing.Font('Microsoft YaHei UI', 8)
$brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 91, 99, 107))
for ($i = 0; $i -lt $files.Count; $i++) {
    $r = [Math]::Floor($i / $cols); $c = $i % $cols
    $x = $pad + $c * ($cell + $pad); $y = $pad + $r * ($cell + $pad)
    $tile = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $gs.FillRectangle($tile, $x, $y, $cell, $cell)
    $icon = [System.Drawing.Bitmap]::FromFile($files[$i].FullName)
    $gs.DrawImage($icon, $x + 18, $y + 10, $cell - 36, $cell - 36)
    $icon.Dispose()
    $name = [System.IO.Path]::GetFileNameWithoutExtension($files[$i].Name)
    $gs.DrawString($name, $font, $brush, [single]($x + 6), [single]($y + $cell - 20))
    $tile.Dispose()
}
$sheetPath = Join-Path $env:TEMP 'zhub-icons-sheet.png'
$sheet.Save($sheetPath, [System.Drawing.Imaging.ImageFormat]::Png)
$gs.Dispose(); $sheet.Dispose()

Write-Output ("converted: " + $n + " -> " + $out)
Write-Output ("preview: " + $sheetPath)
