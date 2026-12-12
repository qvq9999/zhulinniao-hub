$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# 线稿图标加粗：把 assets\icons-src 里的「白色线条 + 透明底」蒙版做膨胀（dilate）后写回 assets\icons。
# 运行时用 OpacityMask 着色，线条粗细完全由这里的膨胀半径决定。
#   R = 膨胀半径（像素，128px 画布）。3 ≈ 线条加粗 6px；想更粗就调大，脚本可重复执行。
# 用法： pwsh -File make-icons-bold.ps1
#        $env:ZHUB_ICON_BOLD=4; pwsh -File make-icons-bold.ps1

$here = $PSScriptRoot
$src = Join-Path $here 'assets\icons-src'
$out = Join-Path $here 'assets\icons'
if (-not (Test-Path $src)) { throw "找不到细线稿源目录：$src" }
New-Item -ItemType Directory -Path $out -Force | Out-Null

$R = 3
if ($env:ZHUB_ICON_BOLD) { [int]::TryParse($env:ZHUB_ICON_BOLD, [ref]$R) | Out-Null }
if ($R -lt 0) { $R = 0 }
if ($R -gt 8) { $R = 8 }

$code = @'
using System;
using System.Drawing;
using System.Drawing.Imaging;

public static class IconBold
{
    public static void Bolden(string srcPath, string dstPath, int r)
    {
        Bitmap b = new Bitmap(srcPath);
        int w = b.Width, h = b.Height;
            byte[,] a = new byte[w, h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    a[x, y] = b.GetPixel(x, y).A;

            // 膨胀：取邻域最大 alpha，线条整体变粗
            byte[,] d = new byte[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    byte m = 0;
                    for (int dy = -r; dy <= r; dy++)
                    {
                        int ny = y + dy;
                        if (ny < 0 || ny >= h) continue;
                        for (int dx = -r; dx <= r; dx++)
                        {
                            int nx = x + dx;
                            if (nx < 0 || nx >= w) continue;
                            if (dx * dx + dy * dy > r * r + 1) continue;   // 圆形邻域，拐角更自然
                            byte v = a[nx, ny];
                            if (v > m) m = v;
                        }
                    }
                    d[x, y] = m;
                }
            }

            // 3x3 均值把膨胀后的硬边磨回抗锯齿
            byte[,] s = new byte[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int sum = 0, cnt = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = y + dy;
                        if (ny < 0 || ny >= h) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            if (nx < 0 || nx >= w) continue;
                            sum += d[nx, ny]; cnt++;
                        }
                    }
                    int v = sum / cnt;
                    if (v > 235) v = 255;
                    if (v < 10) v = 0;
                    s[x, y] = (byte)v;
                }
            }

            Bitmap o = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    o.SetPixel(x, y, Color.FromArgb(s[x, y], 255, 255, 255));
            o.Save(dstPath, ImageFormat.Png);
            o.Dispose();
            b.Dispose();
    }
}
'@
Add-Type -TypeDefinition $code -ReferencedAssemblies @(
    [System.Drawing.Bitmap].Assembly.Location
    [System.Drawing.Color].Assembly.Location
    [System.Drawing.Imaging.PixelFormat].Assembly.Location
)

$n = 0
Get-ChildItem -LiteralPath $src -Filter *.png | ForEach-Object {
    [IconBold]::Bolden($_.FullName, (Join-Path $out $_.Name), $R)
    $n++
}

# 预览：深色底 + 白线，同时画一份细线稿做对比
$files = Get-ChildItem -LiteralPath $out -Filter *.png | Sort-Object Name
$cols = 5; $cell = 96; $pad = 14
$rows = [Math]::Ceiling($files.Count / $cols)
$sheet = New-Object System.Drawing.Bitmap ($cols * ($cell + $pad) + $pad), ($rows * ($cell + $pad) + $pad)
$gs = [System.Drawing.Graphics]::FromImage($sheet)
$gs.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$gs.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$gs.Clear([System.Drawing.Color]::FromArgb(255, 0x1B, 0x1F, 0x24))
$font = New-Object System.Drawing.Font('Microsoft YaHei UI', 8)
$brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xC8, 0xCE, 0xD6))
for ($i = 0; $i -lt $files.Count; $i++) {
    $r = [Math]::Floor($i / $cols); $c = $i % $cols
    $x = $pad + $c * ($cell + $pad); $y = $pad + $r * ($cell + $pad)
    $icon = [System.Drawing.Bitmap]::FromFile($files[$i].FullName)
    $gs.DrawImage($icon, $x + 10, $y + 8, $cell - 20, $cell - 20)
    $icon.Dispose()
    $thin = [System.Drawing.Bitmap]::FromFile((Join-Path $src $files[$i].Name))
    $gs.DrawImage($thin, $x + $cell - 30, $y + $cell - 30, 26, 26)
    $thin.Dispose()
    $name = [System.IO.Path]::GetFileNameWithoutExtension($files[$i].Name)
    $gs.DrawString($name, $font, $brush, [single]($x + 6), [single]($y + $cell - 16))
}
$sheetPath = Join-Path $env:TEMP 'zhub-icons-bold-sheet.png'
$sheet.Save($sheetPath, [System.Drawing.Imaging.ImageFormat]::Png)
$gs.Dispose(); $sheet.Dispose()

Write-Output ("bolden: " + $n + " icons, radius=" + $R + " -> " + $out)
Write-Output ("preview: " + $sheetPath + "（大图=加粗后，右下小图=原始细线）")
