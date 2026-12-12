# 朱雀 ZG3 耳机产品图去白底：app\assets\headset-src.png -> app\assets\headset.png
# 原图是白底商品图（黑机身 + 红色耳罩支架 + RGB 灯环），这里按连通域把白底抠掉，
# 边缘做软过渡，再裁到内容包围盒，输出透明底 PNG。
param(
    [string]$Src = '',
    [string]$Dst = '',
    [int]$Pad = 12
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not $Src) { $Src = Join-Path $root 'assets\headset-src.png' }
if (-not $Dst) { $Dst = Join-Path $root 'assets\headset.png' }

Add-Type -AssemblyName System.Drawing

$code = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class HeadsetCut
{
    // 白底判定：RGB 最小通道 >= WhiteMin 视为白
    private const int WhiteMin = 236;

    public static string Cut(string src, string dst, int pad)
    {
        using (Bitmap bmp = new Bitmap(src))
        {
            int w = bmp.Width, h = bmp.Height;
            Rectangle rect = new Rectangle(0, 0, w, h);

            byte[] sb = new byte[w * h * 4];
            BitmapData sd = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int stride = sd.Stride;
            byte[] raw = new byte[stride * h];
            Marshal.Copy(sd.Scan0, raw, 0, raw.Length);
            bmp.UnlockBits(sd);

            int n = w * h;
            byte[] minc = new byte[n];
            for (int i = 0; i < n; i++)
            {
                int o = (i / w) * stride + (i % w) * 4;
                int b = raw[o], g = raw[o + 1], r = raw[o + 2];
                minc[i] = (byte)Math.Min(Math.Min(r, g), b);
            }

            // 白像素连通域
            int[] comp = new int[n];
            for (int i = 0; i < n; i++) comp[i] = -1;
            List<int> sizes = new List<int>();
            List<bool> border = new List<bool>();
            List<double> means = new List<double>();
            int[] stack = new int[n];
            int cid = 0;
            for (int i = 0; i < n; i++)
            {
                if (comp[i] != -1 || minc[i] < WhiteMin) continue;
                int sp = 0;
                stack[sp++] = i;
                comp[i] = cid;
                int size = 0;
                bool tb = false;
                double sum = 0;
                while (sp > 0)
                {
                    int p = stack[--sp];
                    size++;
                    sum += minc[p];
                    int x = p % w, y = p / w;
                    if (x == 0 || y == 0 || x == w - 1 || y == h - 1) tb = true;
                    if (x > 0)      { int q = p - 1; if (comp[q] == -1 && minc[q] >= WhiteMin) { comp[q] = cid; stack[sp++] = q; } }
                    if (x < w - 1)  { int q = p + 1; if (comp[q] == -1 && minc[q] >= WhiteMin) { comp[q] = cid; stack[sp++] = q; } }
                    if (y > 0)      { int q = p - w; if (comp[q] == -1 && minc[q] >= WhiteMin) { comp[q] = cid; stack[sp++] = q; } }
                    if (y < h - 1)  { int q = p + w; if (comp[q] == -1 && minc[q] >= WhiteMin) { comp[q] = cid; stack[sp++] = q; } }
                }
                sizes.Add(size);
                border.Add(tb);
                means.Add(sum / size);
                cid++;
            }

            // 背景 = 碰到图片边缘的白色连通域 + 内部大块纯白（头梁与耳罩之间的镂空）
            bool[] isBg = new bool[cid];
            for (int c = 0; c < cid; c++)
                isBg[c] = border[c] || (sizes[c] >= 300 && means[c] >= 243);

            byte[] ob = new byte[n * 4];
            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int i = 0; i < n; i++)
            {
                int o = (i / w) * stride + (i % w) * 4;
                int a = 255;
                if (comp[i] >= 0 && isBg[comp[i]])
                {
                    int m = minc[i];
                    a = (250 - m) * 20;      // 越白越透明，边缘留一点软过渡
                    if (a < 0) a = 0;
                    if (a > 255) a = 255;
                }
                ob[i * 4] = raw[o];
                ob[i * 4 + 1] = raw[o + 1];
                ob[i * 4 + 2] = raw[o + 2];
                ob[i * 4 + 3] = (byte)a;
                if (a > 8)
                {
                    int x = i % w, y = i / w;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (maxX < 0) throw new Exception("没有找到可保留的像素");

            int cw = maxX - minX + 1, ch = maxY - minY + 1;
            int ox = minX - pad, oy = minY - pad;
            int ow = cw + pad * 2, oh = ch + pad * 2;

            using (Bitmap full = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                BitmapData fd = full.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                for (int y = 0; y < h; y++)
                    Marshal.Copy(ob, y * w * 4, fd.Scan0 + y * fd.Stride, w * 4);
                full.UnlockBits(fd);

                using (Bitmap cropped = new Bitmap(ow, oh, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(cropped))
                {
                    g.Clear(Color.Transparent);
                    g.DrawImage(full, new Rectangle(0, 0, ow, oh), new Rectangle(ox, oy, ow, oh), GraphicsUnit.Pixel);
                    cropped.Save(dst, ImageFormat.Png);
                }
            }
            return "cut ok: " + ow + "x" + oh + " (from " + w + "x" + h + ")";
        }
    }
}
'@

Add-Type -TypeDefinition $code -ReferencedAssemblies 'System.Drawing'
$r = [HeadsetCut]::Cut($Src, $Dst, $Pad)
Write-Output $r
$f = Get-Item -LiteralPath $Dst
Write-Output ("saved: " + $f.FullName + "  " + $f.Length + " bytes")
