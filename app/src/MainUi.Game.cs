using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace ZhubHub
{
    // ================= 游戏联动 =================
    // 前台窗口轮询（2 秒）→ 连续 3 秒命中绑定游戏才切换；切走宽限 10 秒恢复；
    // 游戏进程退出立即恢复；联动期间用户手动改 EQ 视为接管，不再自动恢复。
    internal sealed partial class MainUi
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, System.Text.StringBuilder buf, ref uint size);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

        private DispatcherTimer _gameTimer;
        private string _gameFgLast;
        private DateTime _gameFgSince = DateTime.MinValue;
        private string _gameActiveExe;
        private int _gameActivePid;
        private DateTime _gameLeftSince = DateTime.MinValue;
        private bool _gameUserOverride;
        private bool _gameApplying;
        private string _gameSnapPreset;
        private double[] _gameSnapGains;
        private bool _gameSnapEqOn;
        private bool _gameDebug;
        private DateTime _dbgClock = DateTime.MinValue;
        private Window _toast;
        private bool _bindNonModal;
        private const int GameEnterMs = 3000;
        private const int GameLeaveMs = 10000;

        private static readonly Dictionary<string, ImageSource> _exeIconCache = new Dictionary<string, ImageSource>();

        private void StartGameWatch()
        {
            // 没有开启联动或没有绑定游戏时完全不启动轮询，避免空闲时每 2 秒查一次前台进程
            SyncGameWatch();
        }

        private void SyncGameWatch()
        {
            bool need = _settings != null && _settings.GameLink && _settings.GameBinds.Count > 0 && !_gameDebug;
            if (!need)
            {
                if (_gameTimer != null && _gameTimer.IsEnabled) _gameTimer.Stop();
                return;
            }
            if (_gameTimer == null)
            {
                _gameTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _gameTimer.Tick += delegate
                {
                    if (_gameDebug) return;
                    try
                    {
                        int pid;
                        string fg = ForegroundExe(out pid);
                        GameTick(fg, pid, DateTime.UtcNow);
                        RefreshGameFg(fg);
                    }
                    catch { }
                };
            }
            if (!_gameTimer.IsEnabled) _gameTimer.Start();
        }

        private static string ForegroundExe(out int pid)
        {
            pid = 0;
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return "";
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p == 0) return "";
                pid = (int)p;
                // 1) 普通权限进程：主模块路径
                try
                {
                    using (Process proc = Process.GetProcessById(pid))
                    {
                        string path = proc.MainModule.FileName;
                        if (!string.IsNullOrEmpty(path)) return (Path.GetFileName(path) ?? "").ToLowerInvariant();
                    }
                }
                catch { }
                // 2) 管理员 / 受保护进程（游戏反作弊常见）：有限查询权限拿完整路径
                IntPtr hp = OpenProcess(0x1000, false, pid);
                if (hp != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new System.Text.StringBuilder(1024);
                        uint sz = 1024;
                        if (QueryFullProcessImageNameW(hp, 0, sb, ref sz) && sz > 0)
                            return (Path.GetFileName(sb.ToString()) ?? "").ToLowerInvariant();
                    }
                    finally { CloseHandle(hp); }
                }
                // 3) 兜底：进程名
                try
                {
                    using (Process proc = Process.GetProcessById(pid))
                        return (proc.ProcessName + ".exe").ToLowerInvariant();
                }
                catch { }
                return "";
            }
            catch { return ""; }
        }

        private static bool ProcessAlive(int pid)
        {
            if (pid <= 0) return false;
            try
            {
                using (Process p = Process.GetProcessById(pid)) return !p.HasExited;
            }
            catch { return false; }
        }

        // 绑定值格式：curve\t显示名\t完整路径（后两段可缺省）
        private static string BindField(string value, int index)
        {
            string[] parts = (value ?? "").Split('\t');
            return index < parts.Length ? parts[index] : "";
        }

        private string FindBind(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return null;
            foreach (var kv in _settings.GameBinds)
                if (string.Equals(kv.Key, exe, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            return null;
        }

        private void GameTick(string fg, int fgPid, DateTime now)
        {
            if (!_settings.GameLink || _settings.GameBinds.Count == 0)
            {
                if (_gameActiveExe != null) RestoreGame();
                return;
            }

            if (fg != _gameFgLast) { _gameFgLast = fg; _gameFgSince = now; }
            string match = FindBind(fg);

            if (match != null)
            {
                _gameLeftSince = DateTime.MinValue;
                if (match == _gameActiveExe) return;
                if ((now - _gameFgSince).TotalMilliseconds < GameEnterMs) return;
                if (_gameActiveExe == null) TakeGameSnapshot();
                ApplyBinding(match, fgPid);
            }
            else
            {
                if (_gameActiveExe == null) return;
                if (!_gameDebug && !ProcessAlive(_gameActivePid)) { RestoreGame(); return; }
                if (_gameLeftSince == DateTime.MinValue) { _gameLeftSince = now; return; }
                if ((now - _gameLeftSince).TotalMilliseconds >= GameLeaveMs) RestoreGame();
            }
        }

        private void TakeGameSnapshot()
        {
            _gameSnapPreset = _settings.EqPreset;
            _gameSnapGains = _settings.GetEq();
            _gameSnapEqOn = _eqOn;
        }

        private void ApplyBinding(string exe, int pid)
        {
            string value = null;
            foreach (var kv in _settings.GameBinds)
                if (string.Equals(kv.Key, exe, StringComparison.OrdinalIgnoreCase)) { value = kv.Value; break; }
            if (value == null) return;
            string curve = BindField(value, 0);
            string display = BindField(value, 1);
            if (display.Length == 0) display = Path.GetFileNameWithoutExtension(exe);

            int oi = EqOfficial.IndexOf(curve);
            double[] g;
            if (oi >= 0) g = EqOfficial.GetAt(oi);
            else if (_settings.HasCustom(curve)) g = _settings.GetCustomGains(curve);
            else
            {
                if (_settings.GameNotify) ShowGameToast("绑定的曲线「" + curve + "」已不存在，本次跳过");
                return;
            }

            _gameApplying = true;
            try
            {
                _eqActive = oi >= 0 ? oi : -2;
                _settings.EqPreset = curve;
                if (oi < 0) _settings.EqCustomName = curve;
                UpdateEqChipStyles();
                ApplyEqCurve(g, curve);
                if (!_eqOn) SetEqOn(true);
            }
            finally { _gameApplying = false; }

            _gameActiveExe = exe;
            _gameActivePid = pid;
            _gameUserOverride = false;
            _gameLeftSince = DateTime.MinValue;
            if (_settings.GameNotify) ShowGameToast("已为 " + display + " 切换「" + curve + "」");
            RefreshGameUi();
        }

        private void RestoreGame()
        {
            _gameActiveExe = null;
            _gameActivePid = 0;
            _gameLeftSince = DateTime.MinValue;

            if (_settings.GameRestore && !_gameUserOverride && _gameSnapGains != null)
            {
                _gameApplying = true;
                try
                {
                    int oi = EqOfficial.IndexOf(_gameSnapPreset);
                    if (oi >= 0)
                    {
                        _eqActive = oi;
                        _settings.EqPreset = _gameSnapPreset;
                        UpdateEqChipStyles();
                        ApplyEqCurve(EqOfficial.GetAt(oi), _gameSnapPreset);
                    }
                    else if (_settings.HasCustom(_gameSnapPreset))
                    {
                        LoadEqCustom(_gameSnapPreset);
                    }
                    else
                    {
                        _eqActive = -1;
                        _settings.EqPreset = _gameSnapPreset;
                        ApplyEqCurve(_gameSnapGains, _gameSnapPreset);
                    }
                    if (_eqOn != _gameSnapEqOn) SetEqOn(_gameSnapEqOn);
                }
                finally { _gameApplying = false; }
                if (_settings.GameNotify) ShowGameToast("已恢复「" + _gameSnapPreset + "」");
            }
            _gameSnapGains = null;
            _gameUserOverride = false;
            RefreshGameUi();
        }

        private void ResetGameSession()
        {
            _gameActiveExe = null;
            _gameActivePid = 0;
            _gameFgLast = null;
            _gameFgSince = DateTime.MinValue;
            _gameLeftSince = DateTime.MinValue;
            _gameSnapGains = null;
            _gameUserOverride = false;
        }

        // 联动页实时显示当前前台进程，方便核对"为什么没切换"
        private void RefreshGameFg(string fg)
        {
            FrameworkElement page = GamePage();
            if (page == null) return;
            var t = page.FindName("gameFgText") as TextBlock;
            if (t == null) return;
            t.Text = FgLabel(fg);
        }

        private string FgLabel(string fg)
        {
            if (string.IsNullOrEmpty(fg)) return "当前前台：识别中…";
            string tag = " · 未绑定";
            if (FindBind(fg) != null) tag = string.Equals(fg, _gameActiveExe, StringComparison.OrdinalIgnoreCase) ? " · 切换中" : " · 已绑定";
            return "当前前台：" + fg + tag;
        }

        internal string DebugGameFgText()
        {
            int pid;
            return FgLabel(ForegroundExe(out pid));
        }

        // ================= 联动页 =================
        private void WireGameLink(FrameworkElement page)
        {
            var swLink = page.FindName("switchGameLink") as Border;
            var thLink = page.FindName("thumbGameLink") as Ellipse;
            var swRestore = page.FindName("switchGameRestore") as Border;
            var thRestore = page.FindName("thumbGameRestore") as Ellipse;
            var swNotify = page.FindName("switchGameNotify") as Border;
            var thNotify = page.FindName("thumbGameNotify") as Ellipse;

            if (swLink != null) swLink.MouseLeftButtonUp += delegate
            {
                _settings.GameLink = !_settings.GameLink;
                _settings.Save();
                if (!_settings.GameLink && _gameActiveExe != null) RestoreGame();
                RefreshGameUi();
            };
            if (swRestore != null) swRestore.MouseLeftButtonUp += delegate
            {
                _settings.GameRestore = !_settings.GameRestore;
                _settings.Save();
                RefreshGameUi();
            };
            if (swNotify != null) swNotify.MouseLeftButtonUp += delegate
            {
                _settings.GameNotify = !_settings.GameNotify;
                _settings.Save();
                RefreshGameUi();
            };

            var add = page.FindName("btnGameAdd") as Border;
            if (add != null) add.MouseLeftButtonUp += delegate { OpenBindDialog(-1, null); };

            RefreshGameUi();
        }

        private static void PaintSwitch(Border sw, System.Windows.Shapes.Ellipse thumb, bool on)
        {
            if (sw == null || thumb == null) return;
            sw.Background = Theme.Brush(on ? CAccent : Theme.C(0xD9, 0xDD, 0xE2));
            thumb.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            thumb.Margin = on ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
        }

        private FrameworkElement GamePage()
        {
            // 游戏自动均衡卡已融入均衡器页（index 2）
            if (_currentPage != 2 || _pageHost == null) return null;
            return _pageHost.Content as FrameworkElement;
        }

        private void RefreshGameUi()
        {
            SyncGameWatch();
            RefreshOverviewEqSub();
            FrameworkElement page = GamePage();
            if (page == null) return;

            PaintSwitch(page.FindName("switchGameLink") as Border, page.FindName("thumbGameLink") as Ellipse, _settings.GameLink);
            PaintSwitch(page.FindName("switchGameRestore") as Border, page.FindName("thumbGameRestore") as Ellipse, _settings.GameRestore);
            PaintSwitch(page.FindName("switchGameNotify") as Border, page.FindName("thumbGameNotify") as Ellipse, _settings.GameNotify);

            var state = page.FindName("gameLinkState") as TextBlock;
            if (state != null)
            {
                if (!_settings.GameLink) state.Text = "已关闭";
                else if (_settings.GameBinds.Count == 0) state.Text = "已开启 · 还没有绑定游戏";
                else if (_gameActiveExe != null)
                {
                    string disp = _gameActiveExe, curve = "";
                    foreach (var kv in _settings.GameBinds)
                        if (string.Equals(kv.Key, _gameActiveExe, StringComparison.OrdinalIgnoreCase))
                        {
                            curve = BindField(kv.Value, 0);
                            string d = BindField(kv.Value, 1);
                            if (d.Length > 0) disp = d;
                            break;
                        }
                    state.Text = "自动切换中 · " + disp + " → 「" + curve + "」";
                    state.Foreground = Theme.Brush(CAccent);
                }
                else
                {
                    state.Text = "正在监测前台窗口 · 每 2 秒";
                    state.Foreground = Theme.Brush(CFaint);
                }
                if (!_settings.GameLink || _gameActiveExe == null) state.Foreground = Theme.Brush(CFaint);
            }

            var count = page.FindName("gameBindCount") as TextBlock;
            if (count != null) count.Text = _settings.GameBinds.Count + " 个游戏";
            RebuildGameBinds(page);
            int fgPid;
            RefreshGameFg(ForegroundExe(out fgPid));
        }

        private static ImageSource ExeIcon(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            ImageSource cached;
            if (_exeIconCache.TryGetValue(path, out cached)) return cached;
            ImageSource src = null;
            try
            {
                using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    if (ic != null)
                    {
                        using (System.Drawing.Bitmap bmp = ic.ToBitmap())
                        {
                            IntPtr hb = bmp.GetHbitmap();
                            try
                            {
                                src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                                    hb, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                                src.Freeze();
                            }
                            finally { DeleteObject(hb); }
                        }
                    }
                }
            }
            catch { src = null; }
            _exeIconCache[path] = src;
            return src;
        }

        private void RebuildGameBinds(FrameworkElement page)
        {
            var list = page.FindName("gameBindList") as StackPanel;
            var empty = page.FindName("gameBindEmpty") as Border;
            if (list == null) return;
            list.Children.Clear();
            if (empty != null) empty.Visibility = _settings.GameBinds.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            for (int i = 0; i < _settings.GameBinds.Count; i++)
            {
                var kv = _settings.GameBinds[i];
                string exe = kv.Key;
                string curve = BindField(kv.Value, 0);
                string display = BindField(kv.Value, 1);
                string path = BindField(kv.Value, 2);
                if (display.Length == 0) display = Path.GetFileNameWithoutExtension(exe);
                bool active = string.Equals(_gameActiveExe, exe, StringComparison.OrdinalIgnoreCase);
                bool curveOk = EqOfficial.IndexOf(curve) >= 0 || _settings.HasCustom(curve);

                var row = new Border();
                row.CornerRadius = new CornerRadius(12);
                row.Padding = new Thickness(12, 10, 12, 10);
                row.Margin = new Thickness(0, 0, 0, 8);
                row.Background = Theme.Brush(active ? CAccentSoft : CChip);
                row.Cursor = Cursors.Hand;
                row.Tag = exe;

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // 图标：有真实路径就取 exe 图标，否则用通用手柄线稿
                var iconHost = new Border();
                iconHost.Width = 38; iconHost.Height = 38;
                iconHost.CornerRadius = new CornerRadius(10);
                iconHost.Background = Theme.CardBrush;
                iconHost.BorderBrush = Theme.Brush(CLine);
                iconHost.BorderThickness = new Thickness(1);
                iconHost.VerticalAlignment = VerticalAlignment.Center;
                ImageSource ic = ExeIcon(path);
                if (ic != null)
                {
                    var img = new Image();
                    img.Source = ic;
                    img.Width = 24; img.Height = 24;
                    img.Stretch = Stretch.Uniform;
                    img.HorizontalAlignment = HorizontalAlignment.Center;
                    img.VerticalAlignment = VerticalAlignment.Center;
                    iconHost.Child = img;
                }
                else
                {
                    var glyph = new TextBlock();
                    glyph.Text = "\uE7FC";
                    glyph.FontFamily = new FontFamily("Segoe MDL2 Assets");
                    glyph.FontSize = 16;
                    glyph.Foreground = Theme.Brush(CMuted);
                    glyph.HorizontalAlignment = HorizontalAlignment.Center;
                    glyph.VerticalAlignment = VerticalAlignment.Center;
                    iconHost.Child = glyph;
                }
                Grid.SetColumn(iconHost, 0);
                g.Children.Add(iconHost);

                var names = new StackPanel();
                names.Margin = new Thickness(12, 0, 12, 0);
                names.VerticalAlignment = VerticalAlignment.Center;
                var t1 = new TextBlock();
                t1.Text = display;
                t1.FontSize = 13;
                t1.FontWeight = FontWeights.SemiBold;
                t1.Foreground = Theme.Brush(CFg);
                t1.TextTrimming = TextTrimming.CharacterEllipsis;
                names.Children.Add(t1);
                var t2 = new TextBlock();
                t2.Text = exe;
                t2.FontSize = 10.5;
                t2.Foreground = Theme.Brush(CFaint);
                t2.Margin = new Thickness(0, 2, 0, 0);
                t2.TextTrimming = TextTrimming.CharacterEllipsis;
                names.Children.Add(t2);
                Grid.SetColumn(names, 1);
                g.Children.Add(names);

                var pill = new Border();
                pill.CornerRadius = new CornerRadius(9);
                pill.Padding = new Thickness(10, 4, 10, 4);
                pill.VerticalAlignment = VerticalAlignment.Center;
                pill.Background = curveOk ? Theme.CardBrush : Theme.Brush(CAccentSoft);
                pill.BorderBrush = Theme.Brush(curveOk ? CLine : CAccent);
                pill.BorderThickness = new Thickness(1);
                var pt = new TextBlock();
                pt.Text = curveOk ? curve : "曲线已失效";
                pt.FontSize = 11;
                pt.Foreground = Theme.Brush(curveOk ? CMuted : CAccent);
                pill.Child = pt;
                Grid.SetColumn(pill, 2);
                g.Children.Add(pill);

                var del = new Border();
                del.Width = 30; del.Height = 30;
                del.CornerRadius = new CornerRadius(9);
                del.Background = Brushes.Transparent;
                del.Cursor = Cursors.Hand;
                del.Margin = new Thickness(8, 0, 0, 0);
                del.VerticalAlignment = VerticalAlignment.Center;
                var dg = new TextBlock();
                dg.Text = "\uE74D";
                dg.FontFamily = new FontFamily("Segoe MDL2 Assets");
                dg.FontSize = 12;
                dg.Foreground = Theme.Brush(CFaint);
                dg.HorizontalAlignment = HorizontalAlignment.Center;
                dg.VerticalAlignment = VerticalAlignment.Center;
                del.Child = dg;
                del.MouseEnter += delegate { del.Background = Theme.Brush(CAccentSoft); dg.Foreground = Theme.Brush(CAccent); };
                del.MouseLeave += delegate { del.Background = Brushes.Transparent; dg.Foreground = Theme.Brush(CFaint); };
                string delExe = exe;
                del.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    for (int j = 0; j < _settings.GameBinds.Count; j++)
                        if (string.Equals(_settings.GameBinds[j].Key, delExe, StringComparison.OrdinalIgnoreCase))
                        { _settings.GameBinds.RemoveAt(j); break; }
                    if (string.Equals(_gameActiveExe, delExe, StringComparison.OrdinalIgnoreCase)) RestoreGame();
                    _settings.Save();
                    RefreshGameUi();
                };
                Grid.SetColumn(del, 3);
                g.Children.Add(del);

                row.Child = g;
                string editExe = exe;
                row.MouseLeftButtonUp += delegate { OpenBindDialog(FindBindIndex(editExe), null); };
                list.Children.Add(row);
            }
        }

        private int FindBindIndex(string exe)
        {
            for (int i = 0; i < _settings.GameBinds.Count; i++)
                if (string.Equals(_settings.GameBinds[i].Key, exe, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // ================= 绑定面板 =================
        private void OpenBindDialog(int editIndex, string previewShot)
        {
            FrameworkElement panel;
            try
            {
                using (Stream s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("pages.GameBind.xaml"))
                {
                    if (s == null) { MessageBox.Show("缺少页面资源：pages.GameBind.xaml"); return; }
                    panel = (FrameworkElement)System.Windows.Markup.XamlReader.Load(s);
                }
            }
            catch (Exception ex) { MessageBox.Show("绑定面板打开失败：" + ex.Message); return; }

            Window dlg = GlassDialog(panel, editIndex >= 0 ? "编辑绑定" : "添加绑定", 620, 660);
            WireBindPanel(panel, dlg, editIndex);

            if (previewShot != null)
            {
                dlg.Show();
                var shotTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                shotTimer.Tick += delegate
                {
                    shotTimer.Stop();
                    try { Shots.Capture(dlg, previewShot); } catch { }
                    try { dlg.Close(); } catch { }
                    ForceClose();
                };
                shotTimer.Start();
                return;
            }
            if (_bindNonModal) { dlg.Show(); return; }
            dlg.ShowDialog();
        }

        // 玻璃壳弹窗通用构造（绑定面板 / 配置广场共用）
        private Window GlassDialog(FrameworkElement panel, string title, double w, double h)
        {
            var dlg = new Window();
            Theme.Track(dlg);
            dlg.Title = title;
            dlg.Width = w; dlg.Height = h;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            dlg.Owner = _win;
            dlg.ResizeMode = ResizeMode.NoResize;
            dlg.WindowStyle = WindowStyle.None;
            dlg.AllowsTransparency = true;
            dlg.Background = Brushes.Transparent;
            dlg.ShowInTaskbar = false;

            var shell = new Border();
            shell.CornerRadius = new CornerRadius(16);
            shell.Margin = new Thickness(20);
            shell.BorderThickness = new Thickness(1);
            shell.BorderBrush = Theme.Brush(CLine);
            var bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0, 0);
            bg.EndPoint = new Point(1, 1);
            bg.GradientStops.Add(new GradientStop(Theme.C(0xFB, 0xFF, 0xFF, 0xFF), 0));
            bg.GradientStops.Add(new GradientStop(Theme.C(0xEC, 0xFF, 0xFF, 0xFF), 1));
            shell.Background = bg;
            var shadow = new System.Windows.Media.Effects.DropShadowEffect();
            shadow.Color = Theme.C(0x1F, 0x33, 0x52);
            shadow.BlurRadius = 40; shadow.ShadowDepth = 12; shadow.Direction = 270; shadow.Opacity = 0.30;
            shell.Effect = shadow;
            shell.Child = panel;
            dlg.Content = shell;

            string[] heads = { "bindHead", "panelHead", "plazaHead", "uploadHead" };
            foreach (string hn in heads)
            {
                var head = panel.FindName(hn) as FrameworkElement;
                if (head != null)
                {
                    head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        if (e.ButtonState == MouseButtonState.Pressed) { try { dlg.DragMove(); } catch { } }
                    };
                    break;
                }
            }
            string[] closes = { "btnBindClose", "btnPanelClose", "btnPlazaClose", "btnUploadClose" };
            foreach (string cn in closes)
            {
                var close = panel.FindName(cn) as Border;
                if (close != null)
                {
                    // X 在可拖动标题区内：必须在预览阶段截断，否则按下先触发 DragMove 把点击吞掉
                    close.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        dlg.Close();
                    };
                    break;
                }
            }
            dlg.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; dlg.Close(); }
            };
            return dlg;
        }

        private void WireBindPanel(FrameworkElement panel, Window dlg, int editIndex)
        {
            var title = panel.FindName("bindTitle") as TextBlock;
            var segProc = panel.FindName("segProc") as Border;
            var segFile = panel.FindName("segFile") as Border;
            var segProcText = panel.FindName("segProcText") as TextBlock;
            var segFileText = panel.FindName("segFileText") as TextBlock;
            var procArea = panel.FindName("procArea") as Border;
            var fileArea = panel.FindName("fileArea") as StackPanel;
            var procList = panel.FindName("procList") as StackPanel;
            var procEmpty = panel.FindName("procEmpty") as TextBlock;
            var refresh = panel.FindName("btnProcRefresh") as TextBlock;
            var browse = panel.FindName("btnBrowseExe") as Border;
            var exePathText = panel.FindName("txtExePath") as TextBlock;
            var curveWrap = panel.FindName("curveWrap") as WrapPanel;
            var selectedText = panel.FindName("bindSelected") as TextBlock;
            var hint = panel.FindName("bindHint") as TextBlock;
            var ok = panel.FindName("btnBindOk") as Border;
            var cancel = panel.FindName("btnBindCancel") as Border;
            if (procList == null || curveWrap == null || ok == null) return;

            string selExe = null, selPath = "", selDisplay = "", selCurve = null;
            bool fileMode = false;
            var procRows = new List<Border>();
            var curveChips = new List<KeyValuePair<Border, string>>();

            if (editIndex >= 0 && editIndex < _settings.GameBinds.Count)
            {
                var kv = _settings.GameBinds[editIndex];
                selExe = kv.Key;
                selCurve = BindField(kv.Value, 0);
                selDisplay = BindField(kv.Value, 1);
                selPath = BindField(kv.Value, 2);
                if (title != null) title.Text = "编辑绑定";
                if (exePathText != null && selPath.Length > 0) exePathText.Text = selPath;
            }

            Action paintSeg = delegate
            {
                if (segProc == null || segFile == null) return;
                segProc.Background = fileMode ? Brushes.Transparent : Theme.Brush(CAccent);
                segFile.Background = fileMode ? Theme.Brush(CAccent) : Brushes.Transparent;
                if (segProcText != null) segProcText.Foreground = fileMode ? Theme.Brush(CFg) : Brushes.White;
                if (segFileText != null) segFileText.Foreground = fileMode ? Brushes.White : Theme.Brush(CFg);
                if (procArea != null) procArea.Visibility = fileMode ? Visibility.Collapsed : Visibility.Visible;
                if (fileArea != null) fileArea.Visibility = fileMode ? Visibility.Visible : Visibility.Collapsed;
                if (refresh != null) refresh.Visibility = fileMode ? Visibility.Collapsed : Visibility.Visible;
            };
            Action paintSel = delegate
            {
                if (selectedText != null)
                    selectedText.Text = selExe == null ? "未选择进程" : "已选：" + (selDisplay.Length > 0 ? selDisplay : selExe);
                foreach (var b in procRows)
                {
                    string tag = b.Tag as string;
                    bool on = tag != null && string.Equals(tag, selExe, StringComparison.OrdinalIgnoreCase);
                    b.Background = Theme.Brush(on ? CAccentSoft : Brushes.Transparent.Color);
                }
                foreach (var ck in curveChips)
                {
                    bool on = ck.Value == selCurve;
                    ck.Key.Background = Theme.Brush(on ? CAccent : CChip);
                    var tb = ck.Key.Child as TextBlock;
                    if (tb != null) tb.Foreground = on ? Brushes.White : Theme.Brush(CFg);
                }
            };

            // 运行中的进程（带窗口的用户程序，按 exe 去重）
            Action buildProcs = delegate
            {
                procList.Children.Clear();
                procRows.Clear();
                var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                var items = new List<string[]>();
                try
                {
                    foreach (Process p in Process.GetProcesses())
                    {
                        try
                        {
                            if (p.MainWindowHandle == IntPtr.Zero) continue;
                            string path = p.MainModule.FileName;
                            string exe = Path.GetFileName(path);
                            if (seen.ContainsKey(exe)) continue;
                            seen[exe] = true;
                            string desc = null;
                            try { desc = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch { }
                            if (string.IsNullOrEmpty(desc)) desc = p.ProcessName;
                            items.Add(new string[] { exe, desc, path });
                        }
                        catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
                catch { }
                items.Sort(delegate(string[] a, string[] b) { return string.Compare(a[1], b[1], StringComparison.CurrentCultureIgnoreCase); });

                foreach (string[] it in items)
                {
                    string exe = it[0], desc = it[1], path = it[2];
                    var row = new Border();
                    row.CornerRadius = new CornerRadius(9);
                    row.Padding = new Thickness(10, 7, 10, 7);
                    row.Margin = new Thickness(0, 0, 0, 2);
                    row.Cursor = Cursors.Hand;
                    row.Tag = exe.ToLowerInvariant();
                    var g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var iconHost = new Border();
                    iconHost.Width = 30; iconHost.Height = 30;
                    iconHost.CornerRadius = new CornerRadius(8);
                    iconHost.Background = Theme.CardBrush;
                    iconHost.VerticalAlignment = VerticalAlignment.Center;
                    ImageSource ic = ExeIcon(path);
                    if (ic != null)
                    {
                        var img = new Image();
                        img.Source = ic; img.Width = 20; img.Height = 20;
                        img.HorizontalAlignment = HorizontalAlignment.Center;
                        img.VerticalAlignment = VerticalAlignment.Center;
                        iconHost.Child = img;
                    }
                    else
                    {
                        var gl = new TextBlock();
                        gl.Text = "\uE7FC";
                        gl.FontFamily = new FontFamily("Segoe MDL2 Assets");
                        gl.FontSize = 13;
                        gl.Foreground = Theme.Brush(CMuted);
                        gl.HorizontalAlignment = HorizontalAlignment.Center;
                        gl.VerticalAlignment = VerticalAlignment.Center;
                        iconHost.Child = gl;
                    }
                    Grid.SetColumn(iconHost, 0);
                    g.Children.Add(iconHost);
                    var sp = new StackPanel();
                    sp.Margin = new Thickness(10, 0, 0, 0);
                    sp.VerticalAlignment = VerticalAlignment.Center;
                    var t1 = new TextBlock();
                    t1.Text = desc; t1.FontSize = 12.5;
                    t1.Foreground = Theme.Brush(CFg);
                    t1.TextTrimming = TextTrimming.CharacterEllipsis;
                    sp.Children.Add(t1);
                    var t2 = new TextBlock();
                    t2.Text = exe; t2.FontSize = 10;
                    t2.Foreground = Theme.Brush(CFaint);
                    sp.Children.Add(t2);
                    Grid.SetColumn(sp, 1);
                    g.Children.Add(sp);
                    row.Child = g;
                    row.MouseLeftButtonUp += delegate
                    {
                        selExe = exe.ToLowerInvariant();
                        selPath = path;
                        selDisplay = desc;
                        paintSel();
                    };
                    procRows.Add(row);
                    procList.Children.Add(row);
                }
                if (procEmpty != null) procEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                paintSel();
            };

            // 曲线胶囊：官方 12 预设 + 我的自定义
            var curveNames = new List<string>();
            curveNames.AddRange(EqOfficial.Names);
            curveNames.AddRange(_settings.CustomNames());
            foreach (string cn in curveNames)
            {
                string name = cn;
                var chip = new Border();
                chip.CornerRadius = new CornerRadius(10);
                chip.Padding = new Thickness(12, 6, 12, 6);
                chip.Margin = new Thickness(0, 0, 8, 8);
                chip.Cursor = Cursors.Hand;
                chip.Background = Theme.Brush(CChip);
                var t = new TextBlock();
                t.Text = name;
                t.FontSize = 11.5;
                t.Foreground = Theme.Brush(CFg);
                chip.Child = t;
                chip.MouseLeftButtonUp += delegate { selCurve = name; paintSel(); };
                curveChips.Add(new KeyValuePair<Border, string>(chip, name));
                curveWrap.Children.Add(chip);
            }

            if (segProc != null) segProc.MouseLeftButtonUp += delegate { fileMode = false; paintSeg(); };
            if (segFile != null) segFile.MouseLeftButtonUp += delegate { fileMode = true; paintSeg(); };
            if (refresh != null) refresh.MouseLeftButtonUp += delegate { buildProcs(); };
            if (browse != null) browse.MouseLeftButtonUp += delegate
            {
                var ofd = new Microsoft.Win32.OpenFileDialog();
                ofd.Title = "选择游戏程序";
                ofd.Filter = "程序 (*.exe)|*.exe";
                if (ofd.ShowDialog() == true)
                {
                    selPath = ofd.FileName;
                    selExe = Path.GetFileName(selPath).ToLowerInvariant();
                    selDisplay = Path.GetFileNameWithoutExtension(selPath);
                    try
                    {
                        string desc = FileVersionInfo.GetVersionInfo(selPath).FileDescription;
                        if (!string.IsNullOrEmpty(desc)) selDisplay = desc;
                    }
                    catch { }
                    if (exePathText != null) exePathText.Text = selPath;
                    paintSel();
                }
            };
            if (cancel != null) cancel.MouseLeftButtonUp += delegate { dlg.Close(); };

            ok.MouseLeftButtonUp += delegate
            {
                if (selExe == null) { if (hint != null) hint.Text = "请先选择进程或 exe 文件"; return; }
                if (selCurve == null) { if (hint != null) hint.Text = "请选择要绑定的均衡器曲线"; return; }
                string value = selCurve + "\t" + selDisplay + "\t" + selPath;
                int at = FindBindIndex(selExe);
                if (at >= 0) _settings.GameBinds[at] = new KeyValuePair<string, string>(selExe, value);
                else _settings.GameBinds.Add(new KeyValuePair<string, string>(selExe, value));
                _settings.Save();
                RefreshGameUi();
                dlg.Close();
            };

            buildProcs();
            paintSeg();
            paintSel();
        }

        // ================= 右下角提示 =================
        private void ShowGameToast(string text)
        {
            try
            {
                if (_toast != null) { try { _toast.Close(); } catch { } _toast = null; }
                var t = new Window();
                Theme.Track(t);
                t.WindowStyle = WindowStyle.None;
                t.AllowsTransparency = true;
                t.Background = Brushes.Transparent;
                t.ShowInTaskbar = false;
                t.Topmost = true;
                t.ShowActivated = false;
                t.SizeToContent = SizeToContent.WidthAndHeight;
                t.WindowStartupLocation = WindowStartupLocation.Manual;
                t.ResizeMode = ResizeMode.NoResize;

                var b = new Border();
                b.CornerRadius = new CornerRadius(13);
                b.Padding = new Thickness(16, 11, 18, 11);
                b.BorderThickness = new Thickness(1);
                b.BorderBrush = Theme.Brush(CLine);
                b.Background = Theme.Brush(Theme.C(0xF2, 0xFF, 0xFF, 0xFF));
                var sh = new System.Windows.Media.Effects.DropShadowEffect();
                sh.Color = Theme.C(0x1F, 0x33, 0x52);
                sh.BlurRadius = 24; sh.ShadowDepth = 6; sh.Direction = 270; sh.Opacity = 0.22;
                b.Effect = sh;
                var sp = new StackPanel();
                sp.Orientation = Orientation.Horizontal;
                var dot = new Border();
                dot.Width = 8; dot.Height = 8;
                dot.CornerRadius = new CornerRadius(4);
                dot.Background = Theme.Brush(CAccent);
                dot.VerticalAlignment = VerticalAlignment.Center;
                sp.Children.Add(dot);
                var tb = new TextBlock();
                tb.Text = text;
                tb.FontSize = 12;
                tb.Foreground = Theme.Brush(CFg);
                tb.Margin = new Thickness(10, 0, 0, 0);
                tb.VerticalAlignment = VerticalAlignment.Center;
                sp.Children.Add(tb);
                b.Child = sp;
                t.Content = b;

                Rect wa = SystemParameters.WorkArea;
                t.Left = wa.Right - 460;
                t.Top = wa.Bottom - 86;
                _toast = t;
                t.Show();
                // 尺寸出来后再贴右下角
                t.Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        t.Left = wa.Right - t.ActualWidth - 18;
                        t.Top = wa.Bottom - t.ActualHeight - 18;
                    }
                    catch { }
                }), DispatcherPriority.Loaded);

                var life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
                life.Tick += delegate
                {
                    life.Stop();
                    var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, new Duration(TimeSpan.FromSeconds(0.4)));
                    fade.Completed += delegate { try { t.Close(); } catch { } if (object.ReferenceEquals(_toast, t)) _toast = null; };
                    t.BeginAnimation(UIElement.OpacityProperty, fade);
                };
                life.Start();
            }
            catch { }
        }

        // ================= 自检 / 预览 =================
        public void DebugSelectNav(int i) { SelectNav(i); }

        public void DebugGameSetup(string exe, string curve, string display)
        {
            _gameDebug = true;
            _settings.GameLink = true;
            _settings.GameRestore = true;
            _settings.GameNotify = false;
            _settings.GameBinds.Clear();
            _settings.GameBinds.Add(new KeyValuePair<string, string>(exe, curve + "\t" + display + "\t"));
            ResetGameSession();
            RefreshGameUi();
        }

        public string DebugGameStep(string fg, int advanceMs)
        {
            if (_dbgClock == DateTime.MinValue) _dbgClock = DateTime.UtcNow;
            _dbgClock = _dbgClock.AddMilliseconds(advanceMs);
            GameTick(fg, 0, _dbgClock);
            return "active=" + (_gameActiveExe ?? "-") + " preset=" + _settings.EqPreset + " override=" + _gameUserOverride;
        }

        public void DebugGameEnd()
        {
            _gameDebug = false;
            _dbgClock = DateTime.MinValue;
            ResetGameSession();
            SyncGameWatch();
        }

        // 真实前台端到端自检用：不走模拟时钟，让 2 秒轮询自己跑
        public void DebugGameRealSetup(string exe, string curve, string display)
        {
            _gameDebug = false;
            _settings.GameLink = true;
            _settings.GameRestore = true;
            _settings.GameNotify = false;
            _settings.GameBinds.Clear();
            _settings.GameBinds.Add(new KeyValuePair<string, string>(exe, curve + "\t" + display + "\t"));
            ResetGameSession();
            RefreshGameUi();
        }

        // 概览卡片里当前高亮（朱红底）的曲线名
        public string DebugOvHighlight()
        {
            var host = Find<System.Windows.Controls.Primitives.UniformGrid>("eqQuick");
            if (host == null) return null;
            foreach (UIElement el in host.Children)
            {
                var b = el as Border;
                if (b == null) continue;
                var sb = b.Background as SolidColorBrush;
                if (sb == null || sb.Color != CAccent) continue;
                string name = FirstTileText(b);
                if (name != null) return name;
            }
            return "";
        }

        private static string FirstTileText(DependencyObject root)
        {
            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var ch = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                var t = ch as TextBlock;
                if (t != null && Math.Abs(t.FontSize - 12) < 0.01) return t.Text;
                string deeper = FirstTileText(ch);
                if (deeper != null) return deeper;
            }
            return null;
        }

        // 均衡器页当前高亮的预设 / 自定义曲线名
        public string DebugEqChipHighlight()
        {
            for (int i = 0; i < _eqPresetChips.Count; i++)
            {
                var sb = _eqPresetChips[i].Background as SolidColorBrush;
                if (sb != null && sb.Color == CAccent) return EqOfficial.Names[i];
            }
            if (_eqMyPresets != null)
                foreach (UIElement el in _eqMyPresets.Children)
                {
                    var row = el as Border;
                    if (row == null) continue;
                    var sb = row.Background as SolidColorBrush;
                    if (sb != null && sb.Color == CAccentSoft) return (string)row.Tag;
                }
            return "";
        }

        public void DebugSetBindNonModal(bool on) { _bindNonModal = on; }

        public string DebugEqPreset() { return _settings.EqPreset; }

        public void DebugApplyPreset(string name)
        {
            int oi = EqOfficial.IndexOf(name);
            if (oi >= 0) ApplyEqPreset(oi);
            else if (_settings.HasCustom(name)) LoadEqCustom(name);
        }

        public void DebugSetEqOn(bool on) { SetEqOn(on); }

        // 模拟用户在联动期间手动换曲线（应触发接管，取消自动恢复）
        public void DebugUserEdit() { ApplyEqPreset(0); }

        public void PreviewBindPanel(string path)
        {
            _previewNoSave = true;
            OpenBindDialog(-1, path);
        }
    }
}