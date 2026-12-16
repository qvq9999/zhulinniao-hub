using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ZhubHub
{
    /// <summary>验证标题栏按钮的事件确实能触发（不依赖鼠标坐标）。</summary>
    internal static class ClickTest
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr FindWindowW(string cls, string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rc);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wp, IntPtr lp);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        // 后台进程抢前台的标准做法：挂到当前前台线程的输入队列再 SetForegroundWindow
        private static void ForceForeground(IntPtr hWnd)
        {
            IntPtr fg = GetForegroundWindow();
            uint fpid;
            uint fgThread = GetWindowThreadProcessId(fg, out fpid);
            uint cur = GetCurrentThreadId();
            bool attached = fgThread != cur && AttachThreadInput(cur, fgThread, true);
            try { SetForegroundWindow(hWnd); }
            finally { if (attached) AttachThreadInput(cur, fgThread, false); }
        }

        private static FrameworkElement FindNamed(DependencyObject root, string name)
        {
            if (root == null) return null;
            FrameworkElement fe = root as FrameworkElement;
            if (fe != null && fe.Name == name) return fe;
            int n = 0;
            try { n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); } catch { n = 0; }
            for (int i = 0; i < n; i++)
            {
                DependencyObject ch = null;
                try { ch = System.Windows.Media.VisualTreeHelper.GetChild(root, i); } catch { }
                FrameworkElement r = FindNamed(ch, name);
                if (r != null) return r;
            }
            return null;
        }

        public static void Run(Window win, MainUi ui, string mode, string outPath)
        {
            win.Loaded += delegate
            {
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (mode == "fbadmin")
                    {
                        var entry = FindNamed(win, "fbAdminEntry") as Border;
                        var mask = FindNamed(win, "fbAdminMask") as FrameworkElement;
                        var close = FindNamed(win, "fbAdminClose") as Border;
                        if (entry == null || mask == null || close == null)
                        {
                            File.WriteAllText(outPath, "not_found");
                            ui.ForceClose();
                            return;
                        }
                        var e1 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        e1.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                        entry.RaiseEvent(e1);
                        bool shown = mask.Visibility == Visibility.Visible;
                        var e2 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        e2.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                        close.RaiseEvent(e2);
                        bool hidden = mask.Visibility == Visibility.Collapsed;
                        File.WriteAllText(outPath, "shown=" + shown + " hidden=" + hidden);
                        ui.ForceClose();
                        return;
                    }

                    if (mode == "motion")
                    {
                        var nav2 = FindNamed(win, "nav2") as Border;
                        var host = FindNamed(win, "pageHost") as ContentControl;
                        if (nav2 == null || host == null)
                        {
                            File.WriteAllText(outPath, "not_found");
                            ui.ForceClose();
                            return;
                        }
                        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        down.RoutedEvent = UIElement.PreviewMouseDownEvent;
                        nav2.RaiseEvent(down);
                        bool pressed = nav2.RenderTransform is System.Windows.Media.ScaleTransform;
                        var upPrev = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        upPrev.RoutedEvent = UIElement.PreviewMouseUpEvent;
                        nav2.RaiseEvent(upPrev);
                        string dbg = "";
                        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        click.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                        nav2.RaiseEvent(click);

                        var t1 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
                        t1.Tick += delegate
                        {
                            t1.Stop();
                            FrameworkElement page = host.Content as FrameworkElement;
                            bool animating = page != null && (page.Opacity < 0.99 || page.RenderTransform is System.Windows.Media.TranslateTransform);
                            try { if (page != null) Shots.Capture(page, outPath + "-mid.png"); } catch { }
                            var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
                            t2.Tick += delegate
                            {
                                t2.Stop();
                                FrameworkElement pg = host.Content as FrameworkElement;
                                bool settled = pg != null && pg.Opacity > 0.99 && pg.RenderTransform == null;
                                File.WriteAllText(outPath, "pressed=" + pressed + " page=" + (pg != null) + " animating=" + animating + " settled=" + settled + dbg);
                                ui.ForceClose();
                            };
                            t2.Start();
                        };
                        t1.Start();
                        return;
                    }

                    if (mode == "eqview")
                    {
                        AppSettings.SuppressSave = true;
                        var t0 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                        t0.Tick += delegate
                        {
                            t0.Stop();
                            string r = "page=" + (ui.DebugFind("eqTabCustom") != null) + "," + (ui.DebugFind("eqTabOfficial") != null);
                            try { Shots.Capture((FrameworkElement)win.Content, outPath + "-default.png"); } catch { }
                            var guide = ui.DebugFind("eqGuide") as Grid;
                            var btnGuide = ui.DebugFind("btnEqGuide") as Border;
                            if (btnGuide != null) { var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left); e.RoutedEvent = UIElement.MouseLeftButtonUpEvent; btnGuide.RaiseEvent(e); }
                            r += " guide=" + (guide != null && guide.Visibility == Visibility.Visible);
                            var tg = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                            tg.Tick += delegate
                            {
                                tg.Stop();
                                try { Shots.Capture((FrameworkElement)win.Content, outPath + "-guide.png"); } catch { }
                                var btnClose = ui.DebugFind("btnEqGuideClose") as Border;
                                if (btnClose != null) { var e2 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left); e2.RoutedEvent = UIElement.MouseLeftButtonUpEvent; btnClose.RaiseEvent(e2); }
                                var tabC = ui.DebugFind("eqTabCustom") as Border;
                                if (tabC != null) { var e3 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left); e3.RoutedEvent = UIElement.MouseLeftButtonUpEvent; tabC.RaiseEvent(e3); }
                                var myPanel = ui.DebugFind("eqMyPanel") as StackPanel;
                                r += " customTab=" + (myPanel != null && myPanel.Visibility == Visibility.Visible);
                                var t1 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                                t1.Tick += delegate
                                {
                                    t1.Stop();
                                    try { Shots.Capture((FrameworkElement)win.Content, outPath + "-custom2.png"); } catch { }
                                    AppSettings.SuppressSave = false;
                                    File.WriteAllText(outPath, r);
                                    ui.ForceClose();
                                };
                                t1.Start();
                            };
                            tg.Start();
                        };
                        t0.Start();
                        return;
                    }

                    if (mode == "idle")
                    {
                        AppSettings.SuppressSave = true;
                        string r0 = "", r1 = "", r2 = "";
                        var t0 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                        t0.Tick += delegate
                        {
                            t0.Stop();
                            r0 = ui.DebugIdleReport();
                            ui.DebugSelectNav(2);
                            var t1 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                            t1.Tick += delegate
                            {
                                t1.Stop();
                                r1 = ui.DebugIdleReport();
                                ui.DebugSelectNav(0);
                                var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                                t2.Tick += delegate
                                {
                                    t2.Stop();
                                    r2 = ui.DebugIdleReport();
                                    AppSettings.SuppressSave = false;
                                    File.WriteAllText(outPath, "startup=" + r0 + " | eq=" + r1 + " | overview=" + r2);
                                    ui.ForceClose();
                                };
                                t2.Start();
                            };
                            t1.Start();
                        };
                        t0.Start();
                        return;
                    }

                    if (mode == "darknav")
                    {
                        var n4 = FindNamed(win, "nav4") as FrameworkElement;
                        var n3 = FindNamed(win, "nav3") as FrameworkElement;
                        if (n4 == null || n3 == null) { File.WriteAllText(outPath, "not_found"); ui.ForceClose(); return; }
                        var c4 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        c4.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                        n4.RaiseEvent(c4);
                        var tt = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                        tt.Tick += delegate
                        {
                            tt.Stop();
                            try { Shots.Capture((FrameworkElement)win.Content, outPath + "-set.png"); } catch { }
                            var c3 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                            c3.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                            n3.RaiseEvent(c3);
                            var tt2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                            tt2.Tick += delegate
                            {
                                tt2.Stop();
                                try { Shots.Capture((FrameworkElement)win.Content, outPath + "-mic.png"); } catch { }
                                File.WriteAllText(outPath, "done dark=" + Theme.IsDark);
                                ui.ForceClose();
                            };
                            tt2.Start();
                        };
                        tt.Start();
                        return;
                    }

                    if (mode == "theme")
                    {
                        var segDark = FindNamed(win, "segThemeDark");
                        var segLight = FindNamed(win, "segThemeLight");
                        if (segDark == null || segLight == null)
                        {
                            File.WriteAllText(outPath, "not_found");
                            ui.ForceClose();
                            return;
                        }
                        bool before = Theme.IsDark;
                        var a1 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        a1.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                        segDark.RaiseEvent(a1);
                        var t = new DispatcherTimer();
                        t.Interval = TimeSpan.FromMilliseconds(450);
                        t.Tick += delegate
                        {
                            t.Stop();
                            bool afterDark = Theme.IsDark;
                            string ini = File.Exists(AppSettings.SettingsPath) ? File.ReadAllText(AppSettings.SettingsPath) : "";
                            bool iniDark = ini.IndexOf("theme=dark", StringComparison.Ordinal) >= 0;
                            if (!string.IsNullOrEmpty(outPath))
                            {
                                try { Shots.Capture((FrameworkElement)win.Content, outPath + ".png"); } catch { }
                            }
                            var a2 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                            a2.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                            segLight.RaiseEvent(a2);
                            var t2 = new DispatcherTimer();
                            t2.Interval = TimeSpan.FromMilliseconds(450);
                            t2.Tick += delegate
                            {
                                t2.Stop();
                                File.WriteAllText(outPath,
                                    "before=" + before + " dark=" + afterDark + " iniDark=" + iniDark + " light=" + (!Theme.IsDark));
                                ui.ForceClose();
                            };
                            t2.Start();
                        };
                        t.Start();
                        return;
                    }

                    if (mode == "eqon")
                    {
                        // 概览页均衡器总开关：点一下看界面状态和驱动里的值是否一起翻转，然后点回去复原
                        var sw = win.FindName("ovEqOnSwitch") as System.Windows.Controls.Border;
                        if (sw == null)
                        {
                            File.WriteAllText(outPath, "not_found");
                            ui.ForceClose();
                            return;
                        }
                        bool before = ui.DebugEqOnState();
                        bool drvBefore = ui.DebugDriverEqOn();
                        var a1 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        a1.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                        sw.RaiseEvent(a1);

                        var t = new DispatcherTimer();
                        t.Interval = TimeSpan.FromMilliseconds(900);
                        t.Tick += delegate
                        {
                            t.Stop();
                            bool after = ui.DebugEqOnState();
                            bool drvAfter = ui.DebugDriverEqOn();
                            var sb = sw.Background as System.Windows.Media.SolidColorBrush;
                            string color = sb == null ? "?" : sb.Color.ToString();
                            var a2 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                            a2.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                            sw.RaiseEvent(a2);   // 复原，不改动用户的实际设置
                            File.WriteAllText(outPath,
                                "before ui=" + before + " driver=" + drvBefore +
                                " | after ui=" + after + " driver=" + drvAfter +
                                " | switch=" + color);
                            ui.ForceClose();
                        };
                        t.Start();
                        return;
                    }

                    if (mode == "updnow" || mode == "uptodate" || mode == "autonew" || mode == "autoupto")
                    {
                        // 更新弹窗真实渲染截图：WPF 弹窗截元素；原生 MessageBox 截屏幕区域后关掉
                        // 先起捕获线程再排队触发：MessageBox 会模态阻塞 UI 线程
                        var th = new System.Threading.Thread(new System.Threading.ThreadStart(delegate
                        {
                            System.Threading.Thread.Sleep(1600);
                            IntPtr hb = IntPtr.Zero;
                            RECT rc = new RECT();
                            for (int i = 0; i < 20; i++)
                            {
                                hb = FindWindowW("#32770", "检查更新");
                                if (hb != IntPtr.Zero && GetWindowRect(hb, out rc)
                                    && rc.Right - rc.Left > 150 && rc.Bottom - rc.Top > 80) break;
                                System.Threading.Thread.Sleep(300);
                            }
                            if (hb != IntPtr.Zero)
                            {
                                SetForegroundWindow(hb);
                                System.Threading.Thread.Sleep(400);
                                GetWindowRect(hb, out rc);
                                int w = rc.Right - rc.Left, h = rc.Bottom - rc.Top;
                                if (w > 0 && h > 0)
                                {
                                    // PrintWindow 直接取窗口自身渲染：锁屏/异桌面时屏幕裁剪不可靠
                                    using (var bmp = new System.Drawing.Bitmap(w, h))
                                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                                    {
                                        IntPtr hdc = g.GetHdc();
                                        bool pw = PrintWindow(hb, hdc, 2);
                                        g.ReleaseHdc(hdc);
                                        if (!pw) g.CopyFromScreen(rc.Left, rc.Top, 0, 0, bmp.Size);
                                        bmp.Save(outPath + ".png", System.Drawing.Imaging.ImageFormat.Png);
                                    }
                                }
                                PostMessageW(hb, 0x0010, IntPtr.Zero, IntPtr.Zero);
                                File.WriteAllText(outPath, "native messagebox captured rect=" + rc.Left + "," + rc.Top + "," + rc.Right + "," + rc.Bottom);
                                Application.Current.Dispatcher.BeginInvoke(new Action(delegate { ui.ForceClose(); }));
                                return;
                            }
                            Application.Current.Dispatcher.BeginInvoke(new Action(delegate
                            {
                                Window dlg = null;
                                foreach (Window w in Application.Current.Windows)
                                    if (!object.ReferenceEquals(w, win)) { dlg = w; break; }
                                if (dlg != null)
                                {
                                    try { Shots.Capture((FrameworkElement)dlg.Content, outPath + ".png"); } catch { }
                                    File.WriteAllText(outPath, "wpf dialog captured");
                                    try { dlg.Close(); } catch { }
                                }
                                else File.WriteAllText(outPath, "no dialog found");
                                ui.ForceClose();
                            }));
                        }));
                        th.IsBackground = true;
                        th.Start();
                        win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (mode == "updnow") ui.DebugShowUpdateFake();
                            else if (mode == "autonew") ui.DebugAutoNew();
                            else if (mode == "autoupto") ui.DebugAutoUpToDate();
                            else ui.DebugShowUpToDate();
                        }));
                        return;
                    }

                    if (mode == "nodecard")
                    {
                        // 设置页的紧凑卡片：点一下应该弹出「下载节点」面板
                        var card = ui.DebugFind("mirrorCard");
                        File.WriteAllText(outPath, "found=" + (card != null));
                        if (card == null)
                        {
                            ui.ForceClose();
                            return;
                        }
                        ui.DebugSetNodePanelNonModal(true);
                        var a = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                        a.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                        card.RaiseEvent(a);
                        File.AppendAllText(outPath, " | raised");

                        var t = new DispatcherTimer();
                        t.Interval = TimeSpan.FromMilliseconds(900);
                        t.Tick += delegate
                        {
                            t.Stop();
                            Window dlg = null;
                            int winCount = Application.Current.Windows.Count;
                            foreach (Window w in Application.Current.Windows)
                            {
                                if (!object.ReferenceEquals(w, win)) { dlg = w; break; }
                            }
                            int rows = -1;
                            string seg = "?";
                            if (dlg != null)
                            {
                                var shellB = dlg.Content as System.Windows.Controls.Border;
                                var panelEl = shellB == null ? null : shellB.Child as FrameworkElement;
                                var listEl = panelEl == null ? null : panelEl.FindName("mirrorList") as System.Windows.Controls.StackPanel;
                                if (listEl != null) rows = listEl.Children.Count;
                                var cur = panelEl == null ? null : panelEl.FindName("mirrorCurrent") as System.Windows.Controls.TextBlock;
                                if (cur != null) seg = cur.Text;
                            }
                            File.AppendAllText(outPath, " | windows=" + winCount + " "
                                + (dlg == null ? "no_dialog" : "dialog_open:" + dlg.Title)
                                + " rows=" + rows + " current=" + seg);
                            if (dlg != null) { try { dlg.Close(); } catch { } }
                            ui.ForceClose();
                        };
                        t.Start();
                        return;
                    }

                    if (mode == "closemem")
                    {
                        // 退出弹窗「记住选择」链路：勾选→收进托盘→设置记住→点X直接进托盘，最后复原用户设置
                        string orig = ui.DebugCloseAction();
                        Window d = ui.DebugBuildExitDialog();
                        d.Show();
                        var t = new DispatcherTimer();
                        t.Interval = TimeSpan.FromMilliseconds(700);
                        t.Tick += delegate
                        {
                            t.Stop();
                            string r1 = "?", r2 = "?", r3 = "?";
                            try
                            {
                                var layer = d.Content as System.Windows.Controls.Grid;
                                var cardB = layer == null ? null : layer.Children[1] as System.Windows.Controls.Border;
                                var spEl = cardB == null ? null : cardB.Child as System.Windows.Controls.StackPanel;
                                var rememberRow = spEl == null ? null : spEl.Children[3] as System.Windows.Controls.StackPanel;
                                var btnRow = spEl == null ? null : spEl.Children[4] as System.Windows.Controls.Grid;
                                var bTray = btnRow == null ? null : btnRow.Children[0] as System.Windows.Controls.Border;
                                if (rememberRow == null || bTray == null)
                                {
                                    File.WriteAllText(outPath, "tree_not_found");
                                    try { d.Close(); } catch { }
                                    ui.ForceClose();
                                    return;
                                }
                                var a1 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                                a1.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                                rememberRow.RaiseEvent(a1);
                                var a2 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                                a2.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                                bTray.RaiseEvent(a2);
                                r1 = "action=" + ui.DebugCloseAction();   // 应为 tray

                                ui.DebugRaiseClose();                     // 点 X：应直接进托盘不弹窗
                                r2 = "hidden=" + !ui.DebugMainVisible();
                                int wins = Application.Current.Windows.Count;
                                r3 = "windows=" + wins;                   // 应只剩主窗口
                            }
                            catch (Exception ex) { r1 = "err:" + ex.Message; }
                            ui.DebugSetCloseAction(orig, true);           // 复原用户设置
                            ui.DebugShowMain();
                            File.WriteAllText(outPath, r1 + " | " + r2 + " | " + r3 + " | restored=" + ui.DebugCloseAction());
                            ui.ForceClose();
                        };
                        t.Start();
                        return;
                    }

                    if (mode == "gamereal")
                    {
                        // 真实前台进程端到端：改名副本实例占前台→自动切 APEX→概览/均衡器高亮同步→杀进程→宽限后恢复原曲线
                        AppSettings.SuppressSave = true;
                        File.WriteAllText(outPath, "begin");
                        ui.DebugSelectNav(2);
                        string orig = ui.DebugEqPreset();
                        ui.DebugGameRealSetup("zhubgame.exe", "APEX", "朱雀游戏模拟进程");
                        System.Diagnostics.Process np = null;
                        try
                        {
                            string fake = Path.Combine(Path.GetTempPath(), "zhubgame.exe");
                            File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location, fake, true);
                            var psi = new System.Diagnostics.ProcessStartInfo();
                            psi.FileName = fake;
                            psi.Arguments = "--page 2 --stayopen";
                            np = System.Diagnostics.Process.Start(psi);
                        }
                        catch { }
                        // 测试期间每 0.5 秒把前台抢回被测进程，模拟游戏持续占前台
                        var hold = new DispatcherTimer();
                        hold.Interval = TimeSpan.FromMilliseconds(500);
                        hold.Tick += delegate
                        {
                            try { if (np != null && !np.HasExited && np.MainWindowHandle != IntPtr.Zero) ForceForeground(np.MainWindowHandle); } catch { }
                            try { File.AppendAllText(outPath, "h"); } catch { }
                        };
                        hold.Start();
                        var t1 = new DispatcherTimer();
                        t1.Interval = TimeSpan.FromMilliseconds(10000);
                        t1.Tick += delegate
                        {
                            t1.Stop();
                            hold.Stop();
                            File.AppendAllText(outPath, " | t1");
                            string p1 = ui.DebugEqPreset();
                            string ov1 = ui.DebugOvHighlight();
                            string eq1 = ui.DebugEqChipHighlight();
                            string fg1 = ui.DebugGameFgText();
                            var t2 = new DispatcherTimer();
                            t2.Interval = TimeSpan.FromMilliseconds(13000);
                            t2.Tick += delegate
                            {
                                t2.Stop();
                                string p2 = ui.DebugEqPreset();
                                string ov2 = ui.DebugOvHighlight();
                                string eq2 = ui.DebugEqChipHighlight();
                                ui.DebugGameEnd();
                                ui.DebugApplyPreset(orig);
                                File.WriteAllText(outPath,
                                    "started=" + (np != null) +
                                    " active=" + p1 + " ov=" + ov1 + " eq=" + eq1 + " fg=" + fg1 +
                                    " | restored=" + p2 + " ov2=" + ov2 + " eq2=" + eq2 +
                                    " | ok=" + (p1 == "APEX" && ov1 == "APEX" && eq1 == "APEX" && p2 == orig && ov2 == orig && eq2 == orig));
                                ui.ForceClose();
                            };
                            // 自动切换生效期间截三张实机图：游戏自动均衡卡 / 概览高亮 / 均衡器页高亮
                            ui.DebugSelectNav(2);
                            var s1 = new DispatcherTimer();
                            s1.Interval = TimeSpan.FromMilliseconds(600);
                            s1.Tick += delegate
                            {
                                s1.Stop();
                                var card = ui.DebugFind("cardGameAuto") as FrameworkElement;
                                Shots.Capture(card != null ? card : (FrameworkElement)win.Content, outPath + ".link.png");
                                ui.DebugSelectNav(0);
                                var s2 = new DispatcherTimer();
                                s2.Interval = TimeSpan.FromMilliseconds(600);
                                s2.Tick += delegate
                                {
                                    s2.Stop();
                                    Shots.Capture((FrameworkElement)win.Content, outPath + ".ov.png");
                                    ui.DebugSelectNav(2);
                                    var s3 = new DispatcherTimer();
                                    s3.Interval = TimeSpan.FromMilliseconds(600);
                                    s3.Tick += delegate
                                    {
                                        s3.Stop();
                                        Shots.Capture((FrameworkElement)win.Content, outPath + ".eq.png");
                                        if (np != null) { try { np.Kill(); np.WaitForExit(3000); } catch { } }
                                        t2.Start();
                                    };
                                    s3.Start();
                                };
                                s2.Start();
                            };
                            s1.Start();
                        };
                        t1.Start();
                        return;
                    }

                    if (mode == "ovcards")
                    {
                        // 概览卡片管理：默认12 → 管理态13格 → 移除/添加/上限/换序/拖拽
                        AppSettings.SuppressSave = true;
                        ui.DebugSelectNav(0);
                        ui.DebugTempCustom();
                        var t0 = new DispatcherTimer();
                        t0.Interval = TimeSpan.FromMilliseconds(600);
                        t0.Tick += delegate
                        {
                            t0.Stop();
                            int n0 = ui.DebugOvCount();
                            ui.DebugSetOvManage(true);
                            int mt = ui.DebugOvTiles();
                            bool rem = ui.DebugOvRemove(0);
                            int afterRem = ui.DebugOvCount();
                            string cname = ui.DebugFirstCustom();
                            bool add = cname != null && ui.DebugOvAdd("custom", cname);
                            int afterAdd = ui.DebugOvCount();
                            int fullTiles = ui.DebugOvTiles();
                            bool capBlocked = !ui.DebugOvAdd("official", "3A通用");
                            string before = ui.DebugOvNames();
                            bool mv = ui.DebugOvMove(0, 5);
                            bool dg = ui.DebugOvDragSim(0, 8);
                            string after = ui.DebugOvNames();
                            ui.DebugSetOvManage(false);
                            int nt = ui.DebugOvTiles();
                            ui.DebugOvReset();
                            File.WriteAllText(outPath,
                                "n0=" + n0 + " manage_tiles=" + mt +
                                " remove=" + rem + " after_remove=" + afterRem +
                                " add=" + add + " after_add=" + afterAdd +
                                " full_tiles=" + fullTiles + " cap_blocked=" + capBlocked +
                                " move=" + mv + " drag=" + dg +
                                " normal_tiles=" + nt + " order_changed=" + (before != after));
                            ui.ForceClose();
                        };
                        t0.Start();
                        return;
                    }

                    if (mode == "dialogx")
                    {
                        // 弹窗右上角 X：预览按下即关闭（不能被标题区 DragMove 吞掉）
                        ui.DebugOpenPlazaDemo();
                        var tx = new DispatcherTimer();
                        tx.Interval = TimeSpan.FromMilliseconds(800);
                        tx.Tick += delegate
                        {
                            tx.Stop();
                            Window dlg = null;
                            foreach (Window w in Application.Current.Windows)
                                if (!object.ReferenceEquals(w, win) && w.Title == "配置广场") { dlg = w; break; }
                            bool raised = false;
                            if (dlg != null)
                            {
                                var shellB = dlg.Content as System.Windows.Controls.Border;
                                var panelEl = shellB == null ? null : shellB.Child as FrameworkElement;
                                var x = panelEl == null ? null : panelEl.FindName("btnPlazaClose") as System.Windows.Controls.Border;
                                if (x != null)
                                {
                                    var a = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                                    a.RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent;
                                    x.RaiseEvent(a);
                                    raised = true;
                                }
                            }
                            var tx2 = new DispatcherTimer();
                            tx2.Interval = TimeSpan.FromMilliseconds(500);
                            tx2.Tick += delegate
                            {
                                tx2.Stop();
                                int left = 0;
                                foreach (Window w in Application.Current.Windows)
                                    if (!object.ReferenceEquals(w, win) && w.Title == "配置广场") left++;
                                File.WriteAllText(outPath, "raised=" + raised + " closed=" + (left == 0));
                                ui.ForceClose();
                            };
                            tx2.Start();
                        };
                        tx.Start();
                        return;
                    }

                    if (mode == "plazareal")
                    {
                        // 真实索引拉取：走直连+镜像通道，断言能拉到仓库里的配置
                        ui.DebugOpenPlazaReal();
                        var tr = new DispatcherTimer();
                        tr.Interval = TimeSpan.FromMilliseconds(9000);
                        tr.Tick += delegate
                        {
                            tr.Stop();
                            Window dlg = null;
                            foreach (Window w in Application.Current.Windows)
                                if (!object.ReferenceEquals(w, win) && w.Title == "配置广场") { dlg = w; break; }
                            int cards = -1;
                            string names = "";
                            string status = "?";
                            if (dlg != null)
                            {
                                var shellB = dlg.Content as System.Windows.Controls.Border;
                                var panelEl = shellB == null ? null : shellB.Child as FrameworkElement;
                                var host = panelEl == null ? null : panelEl.FindName("plazaCards") as System.Windows.Controls.WrapPanel;
                                var st = panelEl == null ? null : panelEl.FindName("plazaStatus") as System.Windows.Controls.TextBlock;
                                if (st != null) status = st.Text;
                                if (host != null)
                                {
                                    cards = host.Children.Count;
                                    foreach (UIElement el in host.Children)
                                    {
                                        var cb = el as System.Windows.Controls.Border;
                                        var sp = cb == null ? null : cb.Child as System.Windows.Controls.StackPanel;
                                        var tb = sp == null ? null : sp.Children[0] as System.Windows.Controls.TextBlock;
                                        if (tb != null) names += tb.Text + ";";
                                    }
                                }
                            }
                            if (dlg != null) { try { dlg.Close(); } catch { } }
                            File.WriteAllText(outPath, "cards=" + cards + " names=" + names + " | status=" + status);
                            ui.ForceClose();
                        };
                        tr.Start();
                        return;
                    }

                    if (mode == "plaza")
                    {
                        // 配置广场：示例索引渲染卡片 → 点第一张卡「添加到我的曲线」→ 断言已入库
                        AppSettings.SuppressSave = true;
                        ui.DebugOpenPlazaDemo();
                        var tp = new DispatcherTimer();
                        tp.Interval = TimeSpan.FromMilliseconds(900);
                        tp.Tick += delegate
                        {
                            tp.Stop();
                            Window dlg = null;
                            foreach (Window w in Application.Current.Windows)
                                if (!object.ReferenceEquals(w, win) && w.Title == "配置广场") { dlg = w; break; }
                            int cards = -1;
                            string add = "?";
                            string first = "?";
                            double offset = -1;
                            if (dlg != null)
                            {
                                var shellB = dlg.Content as System.Windows.Controls.Border;
                                var panelEl = shellB == null ? null : shellB.Child as FrameworkElement;
                                var host = panelEl == null ? null : panelEl.FindName("plazaCards") as System.Windows.Controls.WrapPanel;
                                var sv = panelEl == null ? null : panelEl.FindName("plazaScroll") as System.Windows.Controls.ScrollViewer;
                                if (sv != null) offset = sv.VerticalOffset;
                                if (host != null)
                                {
                                    cards = host.Children.Count;
                                    if (cards > 0)
                                    {
                                        var card0 = host.Children[0] as System.Windows.Controls.Border;
                                        var sp0 = card0 == null ? null : card0.Child as System.Windows.Controls.StackPanel;
                                        var t0 = sp0 == null ? null : sp0.Children[0] as System.Windows.Controls.TextBlock;
                                        if (t0 != null) first = t0.Text;
                                        var card = host.Children[0] as System.Windows.Controls.Border;
                                        var sp = card == null ? null : card.Child as System.Windows.Controls.StackPanel;
                                        var rowEl = sp == null || sp.Children.Count < 5 ? null : sp.Children[4] as System.Windows.Controls.StackPanel;
                                        var bAdd = rowEl == null ? null : rowEl.Children[0] as System.Windows.Controls.Border;
                                        if (bAdd != null)
                                        {
                                            var a = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                                            a.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                                            bAdd.RaiseEvent(a);
                                            add = "has=" + ui.DebugHasCustom("三角洲听声辨位");
                                        }
                                    }
                                }
                            }
                            if (dlg != null) { try { dlg.Close(); } catch { } }
                            AppSettings.SuppressSave = false;
                            File.WriteAllText(outPath, "dialog=" + (dlg != null) + " cards=" + cards + " first=" + first + " offset=" + offset + " | add " + add);
                            ui.ForceClose();
                        };
                        tp.Start();
                        return;
                    }

                    if (mode == "gamelink")
                    {
                        // 游戏联动全链路：页面元素→命中切换→宽限→恢复→用户接管→绑定面板
                        // SuppressSave：全程不写用户 settings.ini；驱动曲线测完复原
                        AppSettings.SuppressSave = true;
                        string origPreset = ui.DebugEqPreset();
                        bool origEqOn = ui.DebugEqOnState();
                        var sb = new System.Text.StringBuilder();
                        try
                        {
                            ui.DebugSelectNav(2);
                            var sw = ui.DebugFind("switchGameLink");
                            var list = ui.DebugFind("gameBindList");
                            sb.Append("page=" + (sw != null && list != null));

                            ui.DebugGameSetup("testgame.exe", "CS2", "测试游戏");
                            sb.Append(" | t0=" + ui.DebugGameStep("testgame.exe", 0));
                            sb.Append(" | t3.5=" + ui.DebugGameStep("testgame.exe", 3500));   // 应切到 CS2
                            sb.Append(" | leave2=" + ui.DebugGameStep("desktop.exe", 2000)); // 宽限内不恢复
                            sb.Append(" | leave13=" + ui.DebugGameStep("desktop.exe", 11000));// 距发现离开已 11 秒，应恢复

                            ui.DebugGameStep("testgame.exe", 0);
                            ui.DebugGameStep("testgame.exe", 3500);                          // 再次联动
                            ui.DebugUserEdit();                                              // 用户手动改 → 接管
                            ui.DebugGameStep("desktop.exe", 0);                              // 开始计时离开
                            sb.Append(" | override=" + ui.DebugGameStep("desktop.exe", 12000)); // 不应自动恢复原曲线
                        }
                        catch (Exception ex) { sb.Append(" | err:" + ex.Message); }

                        // 绑定面板能否弹出
                        ui.DebugGameEnd();
                        ui.DebugSetBindNonModal(true);
                        var add = ui.DebugFind("btnGameAdd");
                        if (add != null)
                        {
                            var a = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                            a.RoutedEvent = UIElement.MouseLeftButtonUpEvent;
                            add.RaiseEvent(a);
                        }
                        var t = new DispatcherTimer();
                        t.Interval = TimeSpan.FromMilliseconds(900);
                        t.Tick += delegate
                        {
                            t.Stop();
                            Window dlg = null;
                            foreach (Window w in Application.Current.Windows)
                                if (!object.ReferenceEquals(w, win)) { dlg = w; break; }
                            int chips = -1;
                            if (dlg != null)
                            {
                                var shellB = dlg.Content as System.Windows.Controls.Border;
                                var panelEl = shellB == null ? null : shellB.Child as FrameworkElement;
                                var wrap = panelEl == null ? null : panelEl.FindName("curveWrap") as System.Windows.Controls.WrapPanel;
                                if (wrap != null) chips = wrap.Children.Count;
                            }
                            sb.Append(" | bind_dialog=" + (dlg == null ? "none" : dlg.Title) + " chips=" + chips);
                            if (dlg != null) { try { dlg.Close(); } catch { } }

                            // 复原驱动里的曲线与开关（内存设置不落盘）
                            try
                            {
                                ui.DebugApplyPreset(origPreset);
                                if (ui.DebugEqOnState() != origEqOn) ui.DebugSetEqOn(origEqOn);
                            }
                            catch { }
                            AppSettings.SuppressSave = false;
                            sb.Append(" | restored=" + ui.DebugEqPreset());
                            File.WriteAllText(outPath, sb.ToString());
                            ui.ForceClose();
                        };
                        t.Start();
                        return;
                    }

                    string name = mode == "close" ? "btnClose" : "btnMin";
                    var target = win.FindName(name) as UIElement;
                    if (target == null)
                    {
                        File.WriteAllText(outPath, "not_found");
                        ui.ForceClose();
                        return;
                    }

                    if (mode == "close")
                    {
                        // 关闭按钮现在会弹出确认框：验证是否真的弹出了第二个窗口
                        var timer2 = new DispatcherTimer();
                        timer2.Interval = TimeSpan.FromMilliseconds(700);
                        timer2.Tick += delegate
                        {
                            timer2.Stop();
                            Window dlg = null;
                            foreach (Window w in Application.Current.Windows)
                            {
                                if (!object.ReferenceEquals(w, win)) { dlg = w; break; }
                            }
                            File.WriteAllText(outPath, dlg == null ? "no_dialog" : "dialog_open");
                            if (dlg != null) dlg.Close();
                            Environment.Exit(dlg == null ? 3 : 0);
                        };
                        timer2.Start();
                    }

                    var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
                    args.RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent;
                    target.RaiseEvent(args);

                    if (mode == "close") return;

                    var timer = new DispatcherTimer();
                    timer.Interval = TimeSpan.FromMilliseconds(700);
                    timer.Tick += delegate
                    {
                        timer.Stop();
                        File.WriteAllText(outPath, win.WindowState.ToString());
                        ui.ForceClose();
                    };
                    timer.Start();
                }), DispatcherPriority.ContextIdle);
            };
        }
    }
}
