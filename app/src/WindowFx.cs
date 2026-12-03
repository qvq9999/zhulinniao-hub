using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ZhubHub
{
    /// <summary>Win11 优先用 DWM 圆角，其余情况用圆角窗口区域裁剪。</summary>
    internal static class WindowFx
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int L, T, R, B; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr hwnd, IntPtr hRgn, bool redraw);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

        private static bool _dwmOk;

        public static void ApplyRoundCorners(Window win)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int pref = 2; // DWMWCP_ROUND
                    if (DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int)) == 0) _dwmOk = true;
                }
            }
            catch { }

            if (_dwmOk) return;

            win.SizeChanged += delegate { ApplyRegion(win); };
            win.StateChanged += delegate { ApplyRegion(win); };
            ApplyRegion(win);
        }

        private static void ApplyRegion(Window win)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;

                if (win.WindowState == WindowState.Maximized)
                {
                    SetWindowRgn(hwnd, IntPtr.Zero, true);
                    return;
                }

                RECT r;
                if (!GetWindowRect(hwnd, out r)) return;
                int w = r.R - r.L;
                int h = r.B - r.T;
                if (w <= 0 || h <= 0) return;

                IntPtr rgn = CreateRoundRectRgn(0, 0, w + 1, h + 1, 16, 16);
                if (rgn != IntPtr.Zero) SetWindowRgn(hwnd, rgn, true);
            }
            catch { }
        }
    }
}
