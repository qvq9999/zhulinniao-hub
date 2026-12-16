using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using IOPath = System.IO.Path;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ZhubHub
{
    internal sealed partial class MainUi
    {
        private readonly Window _win;
        private AudioSession _audio;
        private AudioSession _mic;
        private DeviceSnapshot _device;
        private AppSettings _settings;
        private FxStore _fx;
        private FxStore _fxCap;
        private Dictionary<string, int> _fxValues = new Dictionary<string, int>();
        private List<FxEffect> _effects = new List<FxEffect>();
        private List<FxEffect> _micEffects = new List<FxEffect>();
        private bool _reallyExit;
        private bool _exitDialogOpen;
        private System.Windows.Forms.NotifyIcon _tray;

        private Border _pillApo, _switchMute, _pageOverlay;
        private Border _btnRepair;
        private Border _pillUpdate;
        private TextBlock _txtUpdate, _btnCheckUpdateText, _setUpdateTip;
        private ContentControl _pageHost;
        private ScrollViewer _overviewScroll;
        private TextBlock _icoApo, _icoMute, _icoMicMute, _txtRailDriver;
        private Ellipse _dotApo, _dotDevice, _volumeThumb, _switchMuteThumb;
        private TextBlock _txtApo, _txtDeviceName, _txtDeviceStatus, _txtVolume, _txtMuteSub,
                          _txtDeviceId, _txtDriver, _txtFormat,
                          _txtHeaderSub, _txtVersion, _txtPageTitle;
        private Grid _volumeTrack;
        private Border _volumeFill;
        private readonly Border[] _nav = new Border[5];
        private readonly Border[] _navTint = new Border[5];
        private readonly TextBlock[] _navText = new TextBlock[5];
        private readonly TextBlock[] _navIcon = new TextBlock[5];

        private float _volume = 0.5f;
        private bool _mute;
        private bool _draggingVolume;
        private bool _hasAudio;

        // 概览页的麦克风快捷控制
        private AudioSession _ovMic;
        private float _ovMicVol;
        private bool _ovMicMuted;
        private bool _draggingOvMic;
        private bool _ovMicVolKnown = true;
        private Grid _ovMicTrack;
        private Border _ovMicFill, _ovMicMuteSwitch;
        private Ellipse _ovMicThumb, _ovMicMuteThumb;
        private TextBlock _ovMicVolume, _ovMicMuteText;

        // 概览页麦克风语音波纹
        private Canvas _waveCanvas;
        private TextBlock _txtWaveState, _txtWavePeak;
        private Border _pillBattery, _pillFxQuick;
        private System.Windows.Controls.Primitives.UniformGrid _fxQuickHost;
        private TextBlock _txtFxQuick, _txtFxQuickSub;
        private TextBlock _txtBattery, _txtLinkKind, _txtOvBattery;
        private DispatcherTimer _batTimer;
        private bool _waveManualBt;
        private MicMeter _meter;
        private DispatcherTimer _meterTimer;
        private readonly List<Border> _waveBars = new List<Border>();
        private readonly List<float> _waveHist = new List<float>();
        private int _currentPage;
        private int _waveBarCount;
        private int _waveSilentTicks;

        private static Color CAccent { get { return Theme.C(0xD8, 0x3A, 0x2E); } }
        private static Color CAccentSoft { get { return Theme.C(0xFD, 0xEC, 0xEA); } }
        private static Color CFg { get { return Theme.C(0x15, 0x18, 0x1C); } }
        private static Color CMuted { get { return Theme.C(0x5B, 0x63, 0x6B); } }
        private static Color CFaint { get { return Theme.C(0x8E, 0x95, 0x9D); } }
        private static Color CGreen { get { return Theme.C(0x2E, 0x9E, 0x6E); } }
        private static Color CLine { get { return Theme.C(0xE2, 0xE7, 0xED); } }
        private static Color CChip { get { return Theme.C(0xF4, 0xF6, 0xF9); } }

        private static readonly string[] PageTitles = { "概览", "音效", "均衡器", "麦克风", "设置", "反馈" };

        // 线稿图标（资源名 icons.<key>.png）：形状来自蒙版，颜色由调用方给
        private static readonly Dictionary<string, ImageSource> _iconCache = new Dictionary<string, ImageSource>();

        // 12 个官方 EQ 预设一一对应的游戏线稿图标
        private static readonly string[] EqIconKeys =
        {
            "g_3a", "g_valorant", "g_deltafire", "g_deltafull", "g_pubg", "g_cs2",
            "g_cf", "g_apex", "g_peace", "g_breakout", "g_naraka", "g_ow"
        };

        private static string FxIconKey(string id)
        {
            switch (id)
            {
                case "surround": return "fx_surround";
                case "brilliant": return "fx_bright";
                case "bass": return "fx_bass";
                case "smartvol": return "fx_smartvol";
                case "clarity": return "fx_voice";
                case "surroundmax": return "fx_expand";
                case "micnr": return "mfx_denoise";
                case "magicvoice": return "mfx_magic";
                default: return null;
            }
        }

        // 概览页快捷行空间窄，去掉 "Xear " 前缀，完整名称在音效页保留
        private static string ShortFxName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            return name.StartsWith("Xear ", StringComparison.Ordinal) ? name.Substring(5) : name;
        }

        private static ImageSource IconSource(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            ImageSource cached;
            if (_iconCache.TryGetValue(key, out cached)) return cached;

            ImageSource src = null;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icons." + key + ".png"))
                {
                    if (s != null)
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.StreamSource = s;
                        bi.EndInit();
                        bi.Freeze();
                        src = bi;
                    }
                }
            }
            catch { src = null; }

            _iconCache[key] = src;
            return src;
        }

        // 用蒙版给线稿上色：选中态反白、未选中态灰，形状不变
        private static FrameworkElement Icon(string key, double size, Color color)
        {
            var b = new Border();
            b.Width = size;
            b.Height = size;
            b.IsHitTestVisible = false;
            ImageSource src = IconSource(key);
            if (src == null)
            {
                b.Background = Brushes.Transparent;
                return b;
            }
            b.Background = Theme.Brush(color);
            var brush = new ImageBrush(src);
            brush.Stretch = Stretch.Uniform;
            b.OpacityMask = brush;
            return b;
        }

        // 均衡器状态
        private Canvas _eqAxis, _eqRules;
        private System.Windows.Controls.Primitives.UniformGrid _eqBands, _eqFreqs;
        private readonly List<Canvas> _eqTrackCanvas = new List<Canvas>();
        private readonly List<Border> _eqFillBars = new List<Border>();
        private readonly List<Border> _eqThumbs = new List<Border>();
        private readonly List<TextBlock> _eqGainLabels = new List<TextBlock>();
        private TextBlock _eqValue, _eqState;
        private double[] _gains = new double[10];
        private readonly List<Border> _eqPresetChips = new List<Border>();
        private readonly List<FrameworkElement> _eqPresetIcons = new List<FrameworkElement>();
        private StackPanel _eqMyPresets;
        private TextBlock _eqMyEmpty;
        private Border _eqTabCustom, _eqTabOfficial;
        private TextBlock _eqTabCustomText, _eqTabOfficialText;
        private StackPanel _eqMyPanel, _eqOfficialPanel;
        private bool _eqShowCustom;
        private Border _eqOnSwitch;
        private Ellipse _eqOnDot;
        private TextBlock _eqOnText;
        private Border _ovEqOnSwitch;
        private Ellipse _ovEqOnThumb;
        private bool _eqOn = true;
        private int _eqActive = -1;
        private int _eqDragBand = -1;
        private static readonly int[] Freqs = EqOfficial.Freqs;

        public MainUi(Window win, int initialPage)
        {
            _win = win;
            _settings = AppSettings.Load();
            Theme.Install();
            Motion.Install();
            Motion.Attach(_win);
            string initTheme = Theme.PreviewOverride ?? _settings.Theme;
            Theme.SetDark(initTheme == "dark", false);
            AppUpdate.MirrorMode = _settings.MirrorMode;
            AppUpdate.MirrorManual = _settings.MirrorManual;
            AppUpdate.MirrorCustom = "";
            // 旧版遗留的自定义模式 / 镜像手动值收敛到两节点体系
            if (_settings.MirrorMode == "custom") _settings.MirrorMode = "auto";
            if (_settings.MirrorMode == "manual" && _settings.MirrorManual != "direct"
                && _settings.MirrorManual.Length > 0 && _settings.MirrorManual != AppUpdate.GiteeNode)
            { _settings.MirrorMode = "auto"; _settings.MirrorManual = ""; }
            AppUpdate.MirrorMode = _settings.MirrorMode;
            AppUpdate.MirrorManual = _settings.MirrorManual;
            AppUpdate.Fallback = _settings.MirrorFallback;
            AppUpdate.RestoreStats(_settings.MirrorStats);
            StartLaunchProbe();
            _effects = FxCatalog.Create();
            _micEffects = FxCatalog.CreateMic();
            Resolve();
            Wire();
            ApplyShellClip();
            InstallWindowDrag();
            InstallWindowResize();
            InstallNoFocusVisual();
            Refresh();
            StartUpdateWatch();
            StartGameWatch();
            if (initialPage > 0) SelectNav(initialPage);
            _win.Activated += delegate
            {
                Refresh();
                if (_currentPage == 0) StartWave();
                RefreshUpdateUi();
                EnsureUpdateUiPulse();
            };
            _win.Deactivated += delegate { if (_currentPage == 0) StopWave(); };
            // 反馈页作者入口快捷键：Ctrl+Shift+L 打开隐藏的作者登录 / 处理台入口
            _win.PreviewKeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.L &&
                    System.Windows.Input.Keyboard.Modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift))
                {
                    OpenAdminEntry();
                    e.Handled = true;
                }
            };
            _win.Loaded += delegate { if (Theme.IsDark) Theme.ApplyTree(_win, true); ApplyWindowIcon(); };
            _win.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (_reallyExit) { DisposeTray(); return; }
                e.Cancel = true;
                if (_exitDialogOpen) return;
                ShowExitDialog();
            };
            _win.Closed += delegate
            {
                DisposeTray();
                StopWave();
                if (_audio != null) { _audio.Dispose(); _audio = null; }
                if (_mic != null) { _mic.Dispose(); _mic = null; }
            };

            StartSecondInstanceListener();
        }

        // 再次双击图标启动时，由新进程发信号，这里把已隐藏的主界面拉回前台
        private void StartSecondInstanceListener()
        {
            try
            {
                System.Threading.Thread th = new System.Threading.Thread(delegate()
                {
                    try
                    {
                        var ev = new System.Threading.EventWaitHandle(false,
                            System.Threading.EventResetMode.AutoReset, "ZhubHub.ShowMain");
                        while (true)
                        {
                            ev.WaitOne();
                            _win.Dispatcher.BeginInvoke(new Action(ShowMainFromTray));
                        }
                    }
                    catch { }
                });
                th.IsBackground = true;
                th.Start();
            }
            catch { }
        }

        private T Find<T>(string name) where T : class
        {
            return _win.FindName(name) as T;
        }

        private void Resolve()
        {
            var logo = Find<Image>("appLogo");
            if (logo != null)
            {
                try
                {
                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("zhub.png"))
                    {
                        if (s != null)
                        {
                            var bi = new BitmapImage();
                            bi.BeginInit();
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.StreamSource = s;
                            bi.EndInit();
                            logo.Source = bi;
                        }
                    }
                }
                catch { }
            }

            // 概览页设备卡里的耳机实拍图（竹林鸟朱雀 ZG3 黑红，透明底）
            var headset = Find<Image>("imgHeadset");
            if (headset != null)
            {
                try
                {
                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("headset.png"))
                    {
                        if (s != null)
                        {
                            var bi = new BitmapImage();
                            bi.BeginInit();
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.StreamSource = s;
                            bi.EndInit();
                            headset.Source = bi;
                        }
                    }
                }
                catch { }
            }

            _pillApo = Find<Border>("pillApo");
            _pillUpdate = Find<Border>("pillUpdate");
            _txtUpdate = Find<TextBlock>("txtUpdate");
            if (_pillUpdate != null)
            {
                _pillUpdate.MouseLeftButtonUp += delegate { OnUpdatePillClick(); };
            }
            _dotApo = Find<Ellipse>("dotApo");
            _dotDevice = Find<Ellipse>("dotDevice");
            _txtApo = Find<TextBlock>("txtApo");
            _txtDeviceName = Find<TextBlock>("txtDeviceName");
            _txtDeviceStatus = Find<TextBlock>("txtDeviceStatus");
            _txtVolume = Find<TextBlock>("txtVolume");
            _txtMuteSub = Find<TextBlock>("txtMuteSub");
            _txtDeviceId = Find<TextBlock>("txtDeviceId");
            _txtDriver = Find<TextBlock>("txtDriver");
            _txtFormat = Find<TextBlock>("txtFormat");
            _txtHeaderSub = Find<TextBlock>("txtHeaderSub");
            _txtVersion = Find<TextBlock>("txtVersion");
            _txtPageTitle = Find<TextBlock>("txtPageTitle");
            _pageOverlay = Find<Border>("pageOverlay");
            _pageHost = Find<ContentControl>("pageHost");
            _overviewScroll = Find<ScrollViewer>("overviewScroll");
            _icoApo = Find<TextBlock>("icoApo");
            _icoMute = Find<TextBlock>("icoMute");
            _icoMicMute = Find<TextBlock>("icoMicMute");
            _txtRailDriver = Find<TextBlock>("txtRailDriver");
            // 左下角显示本程序当前版本号（驱动版本在概览页与设置页里看）
            if (_txtRailDriver != null)
                _txtRailDriver.Text = "v" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            var btnFb = Find<Border>("btnFeedback");
            if (btnFb != null)
            {
                _btnFeedback = btnFb;
                btnFb.MouseLeftButtonUp += delegate { SelectNav(5); };
            }
            _fbNavIcon = Find<TextBlock>("fbIcon");
            _fbNavLabel = Find<TextBlock>("fbLabel");
            _fbDot = Find<Ellipse>("fbDot");
            TextBlock lnkDevMore = Find<TextBlock>("lnkDevMore");
            if (lnkDevMore != null) lnkDevMore.MouseLeftButtonUp += delegate { SelectNav(4); };

            _volumeTrack = Find<Grid>("volumeTrack");
            _volumeFill = Find<Border>("volumeFill");
            _volumeThumb = Find<Ellipse>("volumeThumb");
            _switchMute = Find<Border>("switchMute");
            _switchMuteThumb = Find<Ellipse>("switchMuteThumb");

            _ovMicTrack = Find<Grid>("ovMicTrack");
            _ovMicFill = Find<Border>("ovMicFill");
            _ovMicThumb = Find<Ellipse>("ovMicThumb");
            _ovMicMuteSwitch = Find<Border>("ovMicMuteSwitch");
            _ovMicMuteThumb = Find<Ellipse>("ovMicMuteThumb");
            _ovMicVolume = Find<TextBlock>("ovMicVolume");
            _ovMicMuteText = Find<TextBlock>("ovMicMuteText");
            _waveCanvas = Find<Canvas>("waveCanvas");
            _txtWaveState = Find<TextBlock>("txtWaveState");
            _txtWavePeak = Find<TextBlock>("txtWavePeak");
            _pillBattery = Find<Border>("pillBattery");
            _pillFxQuick = Find<Border>("pillFxQuick");
            _fxQuickHost = Find<System.Windows.Controls.Primitives.UniformGrid>("fxQuick");
            _txtFxQuick = Find<TextBlock>("txtFxQuick");
            _txtFxQuickSub = Find<TextBlock>("txtFxQuickSub");
            TextBlock lnkFxMore = Find<TextBlock>("lnkFxMore");
            if (lnkFxMore != null) lnkFxMore.MouseLeftButtonUp += delegate { SelectNav(1); };
            _txtBattery = Find<TextBlock>("txtBattery");
            _txtLinkKind = Find<TextBlock>("txtLinkKind");
            _txtOvBattery = Find<TextBlock>("txtOvBattery");
            if (_waveCanvas != null) _waveCanvas.SizeChanged += delegate { BuildWaveBars(); DrawWave(); };
            if (_waveCanvas != null) _waveCanvas.MouseLeftButtonUp += delegate { ToggleBtMic(); };

            for (int i = 0; i < 5; i++)
            {
                _nav[i] = Find<Border>("nav" + i);
                _navTint[i] = Find<Border>("nav" + i + "Tint");
                _navText[i] = Find<TextBlock>("nav" + i + "Text");
                _navIcon[i] = Find<TextBlock>("nav" + i + "Icon");
            }
        }

        // ===== 窗口拖动 / 缩放 =====
        private bool _dragPending;
        private Point _dragStart;

        // 任意非交互区域按住即拖动；4px 起拖，避免吞掉普通点击
        private void InstallWindowDrag()
        {
            _win.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount >= 2) return;
                if (IsInteractive(e.OriginalSource as DependencyObject)) return;
                _dragPending = true;
                _dragStart = ScreenPoint(e);
            };
            _win.PreviewMouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_dragPending) return;
                if (e.LeftButton != MouseButtonState.Pressed) { _dragPending = false; return; }
                Point p = ScreenPoint(e);
                if (Math.Abs(p.X - _dragStart.X) < 4 && Math.Abs(p.Y - _dragStart.Y) < 4) return;
                _dragPending = false;
                if (_win.WindowState != WindowState.Normal) return;
                try { _win.DragMove(); } catch { }
            };
            _win.PreviewMouseLeftButtonUp += delegate { _dragPending = false; };
        }

        private Point ScreenPoint(MouseEventArgs e)
        {
            Point p;
            try { p = _win.PointToScreen(e.GetPosition(_win)); }
            catch { return new Point(0, 0); }

            double sx = 1, sy = 1;
            try
            {
                var src = PresentationSource.FromVisual(_win);
                if (src != null && src.CompositionTarget != null)
                {
                    sx = src.CompositionTarget.TransformToDevice.M11;
                    sy = src.CompositionTarget.TransformToDevice.M22;
                }
            }
            catch { }
            if (sx <= 0.01) sx = 1;
            if (sy <= 0.01) sy = 1;
            return new Point(p.X / sx, p.Y / sy);
        }

        // 按钮、输入框、滑杆、滚动条、带手型光标的可点元素都不触发拖动
        private static bool IsInteractive(DependencyObject src)
        {
            if (src == null) return true;
            try
            {
                for (DependencyObject d = src; d != null; d = VisualTreeHelper.GetParent(d))
                {
                    if (d is System.Windows.Controls.Primitives.ButtonBase) return true;
                    if (d is TextBox) return true;
                    if (d is System.Windows.Controls.Primitives.ScrollBar) return true;
                    if (d is System.Windows.Controls.Primitives.Thumb) return true;
                    if (d is Slider || d is ComboBox) return true;
                    if (d is System.Windows.Controls.Primitives.Selector) return true;

                    var fe = d as FrameworkElement;
                    if (fe != null && fe.Cursor != null && fe.Cursor != Cursors.Arrow) return true;
                    if (d is Window) break;
                }
            }
            catch { }
            return false;
        }

        private void InstallWindowResize()
        {
            var content = _win.Content as UIElement;
            if (content == null) return;

            _win.Content = null;
            var root = new Grid();
            root.Background = Brushes.Transparent;
            root.Children.Add(content);
            var grips = new Grid();
            root.Children.Add(grips);
            _win.Content = root;

            AddGrip(grips, 6, double.NaN, HorizontalAlignment.Left, VerticalAlignment.Stretch, 1, Cursors.SizeWE);
            AddGrip(grips, 6, double.NaN, HorizontalAlignment.Right, VerticalAlignment.Stretch, 2, Cursors.SizeWE);
            AddGrip(grips, double.NaN, 6, HorizontalAlignment.Stretch, VerticalAlignment.Top, 4, Cursors.SizeNS);
            AddGrip(grips, double.NaN, 6, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, 8, Cursors.SizeNS);
            AddGrip(grips, 12, 12, HorizontalAlignment.Left, VerticalAlignment.Top, 5, Cursors.SizeNWSE);
            AddGrip(grips, 12, 12, HorizontalAlignment.Right, VerticalAlignment.Top, 6, Cursors.SizeNESW);
            AddGrip(grips, 12, 12, HorizontalAlignment.Left, VerticalAlignment.Bottom, 9, Cursors.SizeNESW);
            AddGrip(grips, 12, 12, HorizontalAlignment.Right, VerticalAlignment.Bottom, 10, Cursors.SizeNWSE);
        }

        private void AddGrip(Grid host, double w, double h, HorizontalAlignment ha, VerticalAlignment va, int edge, Cursor cursor)
        {
            var b = new Border();
            b.Background = Brushes.Transparent;
            if (!double.IsNaN(w)) b.Width = w;
            if (!double.IsNaN(h)) b.Height = h;
            b.HorizontalAlignment = ha;
            b.VerticalAlignment = va;
            b.Cursor = cursor;
            b.Tag = edge;
            b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Border grip = s as Border;
                if (grip != null) BeginResize(grip, (int)grip.Tag, e);
            };
            host.Children.Add(b);
        }

        private void BeginResize(Border grip, int edge, MouseButtonEventArgs e)
        {
            grip.CaptureMouse();
            Point start = ScreenPoint(e);
            double l = _win.Left, t = _win.Top, wd = _win.Width, ht = _win.Height;
            double minW = _win.MinWidth, minH = _win.MinHeight;

            MouseEventHandler move = null;
            MouseButtonEventHandler up = null;

            move = delegate(object s2, MouseEventArgs e2)
            {
                if (e2.LeftButton != MouseButtonState.Pressed) return;
                Point p = ScreenPoint(e2);
                double dx = p.X - start.X;
                double dy = p.Y - start.Y;

                double nl = l, nt = t, nw = wd, nh = ht;
                if ((edge & 1) != 0)
                {
                    nl = l + dx; nw = wd - dx;
                    if (nw < minW) { nl = l + wd - minW; nw = minW; }
                }
                if ((edge & 2) != 0)
                {
                    nw = wd + dx;
                    if (nw < minW) nw = minW;
                }
                if ((edge & 4) != 0)
                {
                    nt = t + dy; nh = ht - dy;
                    if (nh < minH) { nt = t + ht - minH; nh = minH; }
                }
                if ((edge & 8) != 0)
                {
                    nh = ht + dy;
                    if (nh < minH) nh = minH;
                }

                if (nl < SystemParameters.VirtualScreenLeft) nl = SystemParameters.VirtualScreenLeft;
                if (nt < SystemParameters.VirtualScreenTop) nt = SystemParameters.VirtualScreenTop;

                _win.Left = nl;
                _win.Top = nt;
                _win.Width = nw;
                _win.Height = nh;
            };
            up = delegate(object s2, MouseButtonEventArgs e2)
            {
                try { grip.ReleaseMouseCapture(); } catch { }
                grip.MouseMove -= move;
                grip.MouseLeftButtonUp -= up;
            };
            grip.MouseMove += move;
            grip.MouseLeftButtonUp += up;
        }
        private void ApplyShellClip()
        {
            var shell = Find<Border>("shellRoot");
            if (shell == null) return;
            Action clip = delegate
            {
                shell.Clip = new RectangleGeometry(new Rect(0, 0, shell.ActualWidth, shell.ActualHeight), 12, 12);
            };
            shell.SizeChanged += delegate { clip(); };
            shell.Loaded += delegate { clip(); };
        }

        private void Wire()
        {
            Border close = Find<Border>("btnClose");
            if (close != null) close.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowExitDialog(); };

            Border min = Find<Border>("btnMin");
            if (min != null) min.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; MinimizeToTray(); };

            // 无论从哪儿被最小化（系统菜单、Win+D 等）都收进托盘，避免任务栏留下点不开的幽灵按钮
            _win.StateChanged += delegate
            {
                if (_win.WindowState == WindowState.Minimized) MinimizeToTray();
            };

            // 窗口拖动改由 InstallWindowDrag 统一处理（任意空白处按住即可拖）

            // 窗口收起/最小化时停掉麦克风采集，避免后台常驻占用与耗电
            _win.IsVisibleChanged += delegate
            {
                if (_win.IsVisible)
                {
                    if (_currentPage == 0 && _win.IsActive) StartWave();
                    RefreshUpdateUi();
                    EnsureUpdateUiPulse();
                }
                else
                {
                    StopWave();
                    StopUpdateUiPulse();
                }
            };

            for (int i = 0; i < 5; i++)
            {
                int index = i;
                if (_nav[i] != null) _nav[i].MouseLeftButtonUp += delegate { SelectNav(index); };
            }

            _volumeTrack.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                _draggingVolume = true;
                _volumeTrack.CaptureMouse();
                SetVolumeFromX(e.GetPosition(_volumeTrack).X);
            };
            _volumeTrack.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_draggingVolume) SetVolumeFromX(e.GetPosition(_volumeTrack).X);
            };
            _volumeTrack.MouseLeftButtonUp += delegate
            {
                _draggingVolume = false;
                _volumeTrack.ReleaseMouseCapture();
            };

            _switchMute.MouseLeftButtonUp += delegate
            {
                _mute = !_mute;
                if (_audio != null && _audio.IsAlive) _audio.SetMute(_mute);
                DrawMute();
            };

            Border btnDefault = Find<Border>("btnDefaultDevice");
            if (btnDefault != null) btnDefault.MouseLeftButtonUp += delegate { SetDefaultDevice(); };

            Border btnSound = Find<Border>("btnSoundSettings");
            if (btnSound != null) btnSound.MouseLeftButtonUp += delegate { OpenSoundPanel(); };

            Border btnRepair = Find<Border>("btnRepair");
            _btnRepair = btnRepair;
            if (btnRepair != null) btnRepair.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; RunRepair(); };

            Border btnPlaza = Find<Border>("btnPlaza");
            if (btnPlaza != null) btnPlaza.MouseLeftButtonUp += delegate { OpenPlaza(null, false); };

            TextBlock lnkEq = Find<TextBlock>("lnkEqMore");
            if (lnkEq != null) lnkEq.MouseLeftButtonUp += delegate { SelectNav(2); };

            _ovEqOnSwitch = Find<Border>("ovEqOnSwitch");
            _ovEqOnThumb = Find<Ellipse>("ovEqOnThumb");
            if (_ovEqOnSwitch != null) _ovEqOnSwitch.MouseLeftButtonUp += delegate { ToggleEqOn(); };
            _ovManageBtn = Find<TextBlock>("btnOvEqManage");
            _ovEqHint = Find<TextBlock>("ovEqHint");
            if (_ovManageBtn != null) _ovManageBtn.MouseLeftButtonUp += delegate { ToggleOvManage(); };
            UpdateEqOnUi();

            TextBlock lnkUpdate = Find<TextBlock>("lnkUpdate");
            if (lnkUpdate != null)
            {
                lnkUpdate.MouseLeftButtonUp += delegate { ShowAboutVersion(); };
            }

            _volumeTrack.SizeChanged += delegate { DrawVolume(); };

            if (_ovMicTrack != null)
            {
                _ovMicTrack.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    _draggingOvMic = true;
                    _ovMicTrack.CaptureMouse();
                    SetOverviewMicFromX(e.GetPosition(_ovMicTrack).X);
                };
                _ovMicTrack.MouseMove += delegate(object s, MouseEventArgs e)
                {
                    if (_draggingOvMic) SetOverviewMicFromX(e.GetPosition(_ovMicTrack).X);
                };
                _ovMicTrack.MouseLeftButtonUp += delegate
                {
                    _draggingOvMic = false;
                    _ovMicTrack.ReleaseMouseCapture();
                };
                _ovMicTrack.SizeChanged += delegate { DrawOverviewMic(); };
            }
            if (_ovMicMuteSwitch != null)
            {
                _ovMicMuteSwitch.MouseLeftButtonUp += delegate
                {
                    if (_ovMic == null || !_ovMic.IsAlive) return;
                    _ovMicMuted = !_ovMicMuted;
                    _ovMic.SetMute(_ovMicMuted);
                    DrawOverviewMic();
                };
            }
        }

        private void ReloadOverviewMic()
        {
            if (_ovMic != null) { _ovMic.Dispose(); _ovMic = null; }
            if (_device != null && _device.Link == LinkKind.Bluetooth && !string.IsNullOrEmpty(_device.CaptureId))
            {
                _ovMic = AudioSession.OpenById(_device.CaptureId);
            }
            else
            {
                FxStore cap = FxStore.Open(true);
                _ovMic = cap.Bound ? AudioSession.OpenById(cap.EndpointId) : null;
            }
            _ovMicVol = 0f;
            _ovMicMuted = false;
            _ovMicVolKnown = true;
            if (_ovMic != null && _ovMic.IsAlive)
            {
                float v = _ovMic.GetVolume();
                if (v >= 0f) _ovMicVol = v; else _ovMicVolKnown = false;
                _ovMicMuted = _ovMic.GetMute();
            }
            DrawOverviewMic();
            // 端点可能已更换（插拔/重启音频服务），采集句柄跟着重建
            if (_meter != null)
            {
                StopWave();
                if (_currentPage == 0 && _win.IsVisible && _win.IsActive && _win.WindowState != WindowState.Minimized) StartWave();
            }
        }

        private void DrawOverviewMic()
        {
            if (_ovMicTrack == null || _ovMicFill == null) return;
            bool alive = _ovMic != null && _ovMic.IsAlive;
            double w = _ovMicTrack.ActualWidth;
            double tw = _ovMicThumb != null ? _ovMicThumb.Width : 0;
            double travel = Math.Max(0, w - tw - 4);
            double left = 2 + travel * _ovMicVol;
            _ovMicThumb.Margin = new Thickness(left, 0, 0, 0);
            _ovMicFill.Width = Math.Max(0, left + tw / 2);
            if (_ovMicVolume != null)
                _ovMicVolume.Text = alive && _ovMicVolKnown ? ((int)Math.Round(_ovMicVol * 100)).ToString() : "—";
            if (_ovMicMuteSwitch != null)
                _ovMicMuteSwitch.Background = _ovMicMuted
                    ? Theme.Brush(CAccent)
                    : Theme.Brush(Theme.C(0xD9, 0xDD, 0xE2));
            if (_ovMicMuteThumb != null)
            {
                _ovMicMuteThumb.HorizontalAlignment = _ovMicMuted ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                _ovMicMuteThumb.Margin = _ovMicMuted ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
            }
            if (_ovMicMuteText != null)
                _ovMicMuteText.Text = !alive ? "未连接" : (_ovMicMuted ? "已静音" : "未静音");
            if (_ovMicMuteText != null) _ovMicMuteText.Foreground = Theme.Brush(_ovMicMuted ? CAccent : CMuted);
            if (_icoMicMute != null)
            {
                _icoMicMute.Text = _ovMicMuted ? "\uE74F" : "\uE720";
                _icoMicMute.Foreground = Theme.Brush(_ovMicMuted ? CAccent : CMuted);
            }
        }

        private void SetOverviewMicFromX(double x)
        {
            if (_ovMicTrack == null || _ovMic == null || !_ovMic.IsAlive) return;
            double w = _ovMicTrack.ActualWidth;
            if (w <= 0) return;
            double tw = _ovMicThumb != null ? _ovMicThumb.Width : 0;
            double travel = Math.Max(1, w - tw - 4);
            float v = (float)((x - 2 - tw / 2) / travel);
            if (v < 0f) v = 0f;
            if (v > 1f) v = 1f;
            _ovMicVol = v;
            _ovMic.SetVolume(v);
            DrawOverviewMic();
        }

        // ===== 概览页：麦克风语音波纹 =====

        private void BuildWaveBars()
        {
            if (_waveCanvas == null) return;
            double w = _waveCanvas.ActualWidth;
            if (w <= 8) return;
            const double bw = 5;
            const double gap = 4;
            int count = (int)Math.Floor((w + gap) / (bw + gap));
            if (count < 8) count = 8;
            if (count == _waveBarCount && _waveBars.Count == count) return;
            _waveBarCount = count;
            _waveCanvas.Children.Clear();
            _waveBars.Clear();
            var brush = Theme.Brush(CAccent);
            for (int i = 0; i < count; i++)
            {
                var b = new Border();
                b.Width = bw;
                b.CornerRadius = new CornerRadius(2.5);
                b.Background = brush;
                b.Height = 2;
                b.Opacity = 0.2 + 0.8 * (i / (double)(count - 1));
                Canvas.SetLeft(b, i * (bw + gap));
                Canvas.SetBottom(b, 0);
                _waveCanvas.Children.Add(b);
                _waveBars.Add(b);
            }
            while (_waveHist.Count > count) _waveHist.RemoveAt(0);
        }

        private void DrawWave()
        {
            if (_waveCanvas == null) return;
            if (_waveBars.Count == 0) BuildWaveBars();
            double h = _waveCanvas.ActualHeight;
            if (h <= 4) h = 58;
            int offset = _waveBars.Count - _waveHist.Count;
            for (int i = 0; i < _waveBars.Count; i++)
            {
                float v = i < offset ? 0f : _waveHist[i - offset];
                _waveBars[i].Height = Math.Max(2, v * (h - 2));
            }
        }

        private void SetWaveState(string text, bool live)
        {
            if (_txtWaveState == null) return;
            _txtWaveState.Text = text;
            _txtWaveState.Foreground = Theme.Brush(live ? CGreen : CFaint);
        }

        private void StartWave()
        {
            if (_waveCanvas == null) return;
            // 只在前台可见时采集；窗口被其他程序遮挡/失焦或最小化时由调用方停掉，避免后台常驻录音与轮询
            if (!_win.IsVisible || _win.WindowState == WindowState.Minimized) return;
            bool present = _device != null && _device.Present;
            if (_meter == null)
            {
                if (!present)
                {
                    SetWaveState("耳机未连接", false);
                }
                else
                {
                    if (_device.Link == LinkKind.Bluetooth && !string.IsNullOrEmpty(_device.CaptureId))
                    {
                        // 蓝牙下持续开麦克风会把耳机从 A2DP 拉到免提单声道，默认不开，点了才检测
                        if (!_waveManualBt)
                        {
                            SetWaveState("点此检测麦克风", false);
                            if (_txtWavePeak != null) _txtWavePeak.Text = "—";
                            if (_waveCanvas != null) _waveCanvas.Cursor = Cursors.Hand;
                            if (_meterTimer != null) _meterTimer.Stop();
                            return;
                        }
                        _meter = MicMeter.Start(_device.CaptureId);
                    }
                    else
                    {
                        FxStore cap = FxStore.Open(true);
                        if (cap.Bound && cap.EndpointId != null) _meter = MicMeter.Start(cap.EndpointId);
                    }
                    if (_meter == null) SetWaveState("麦克风不可用，点顶栏修复", false);
                    else if (!_meter.Active) SetWaveState(_meter.Error != null ? _meter.Error : "麦克风不可用", false);
                    else SetWaveState((_meter.SampleRate > 0 ? (_meter.SampleRate / 1000) + " kHz · 正在拾音" : "正在拾音"), true);
                }
            }
            if (_meterTimer == null)
            {
                _meterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
                _meterTimer.Tick += delegate { TickWave(); };
            }
            if (!_meterTimer.IsEnabled) _meterTimer.Start();
        }

        private void TickWave()
        {
            if (_waveCanvas == null) { StopWave(); return; }
            float level = 0f;
            if (_meter != null && _meter.Active) level = _meter.Take();
            // 开方压缩，弱信号也能看出起伏
            float norm = (float)Math.Min(1.0, Math.Sqrt(level) * 2.2);
            _waveHist.Add(norm);            if (_waveHist.Count > _waveBars.Count && _waveBars.Count > 0) _waveHist.RemoveAt(0);
            DrawWave();
            if (_txtWavePeak != null)
                _txtWavePeak.Text = level < 0.0005f ? "—" : Math.Round(20 * Math.Log10(level)).ToString("0") + " dB";

            // 连续约 2.5 秒没有任何输入时给出提示，方便判断是麦克风开关/占用问题
            if (level < 0.0008f) _waveSilentTicks++; else _waveSilentTicks = 0;
            if (_txtWaveState != null && _meter != null && _meter.Active)
            {
                string want;
                if (_ovMicMuted) want = "麦克风已静音";
                else if (_waveSilentTicks > 55) want = "无输入 · 检查麦克风开关";
                else want = (_meter.SampleRate > 0 ? (_meter.SampleRate / 1000) + " kHz · 正在拾音" : "正在拾音");
                if (_txtWaveState.Text != want)
                {
                    _txtWaveState.Text = want;
                    _txtWaveState.Foreground = Theme.Brush(want.IndexOf("正在拾音") >= 0 ? CGreen : CFaint);
                }
            }
        }

        private void StopWave()
        {
            if (_meterTimer != null) _meterTimer.Stop();
            if (_meter != null) { try { _meter.Dispose(); } catch { } _meter = null; }
            _waveManualBt = false;
            _waveHist.Clear();
            _waveSilentTicks = 0;
            DrawWave();
            if (_txtWavePeak != null) _txtWavePeak.Text = "—";
            SetWaveState(_device != null && _device.Present ? "待检测" : "耳机未连接", false);
        }

        // 蓝牙下按需检测麦克风：只在用户点击时开 HFP 采集，避免一直占着麦克风把耳机压成免提音质
        private void ToggleBtMic()
        {
            if (!IsBluetooth() || _waveCanvas == null) return;
            bool running = _meter != null && _meter.Active;
            if (_waveManualBt || running)
            {
                if (_meter != null) { try { _meter.Dispose(); } catch { } _meter = null; }
                _waveManualBt = false;
                _waveHist.Clear();
                _waveSilentTicks = 0;
                DrawWave();
                if (_txtWavePeak != null) _txtWavePeak.Text = "—";
                SetWaveState("点此检测麦克风", false);
                // 关掉采集后耳机会切回 A2DP，端点音量会重新协商，稍后重读一次
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                t.Tick += delegate { t.Stop(); ReloadAudio(); };
                t.Start();
                return;
            }

            if (string.IsNullOrEmpty(_device.CaptureId)) { SetWaveState("没有可用的蓝牙麦克风", false); return; }
            _waveManualBt = true;
            _meter = MicMeter.Start(_device.CaptureId);
            if (_meter == null || !_meter.Active)
            {
                _waveManualBt = false;
                SetWaveState(_meter != null && _meter.Error != null ? _meter.Error : "麦克风不可用", false);
                return;
            }
            SetWaveState((_meter.SampleRate > 0 ? (_meter.SampleRate / 1000) + " kHz · 免提拾音" : "免提拾音"), true);
            if (_meterTimer != null && !_meterTimer.IsEnabled) _meterTimer.Start();
        }

        private void Refresh()
        {
            DeviceSnapshot snap = DeviceProbe.Scan();
            // 探测失败时沿用上次状态，避免偶发 WMI 异常把界面误刷成「未连接」
            if (snap.Unknown && _device != null && _device.Present)
            {
                snap = _device;
                snap.Unknown = false;
            }
            _device = snap;
            ApplyDevice();
            ApplyApo();
            ReloadAudio();
            ReloadFx();
        }

        private bool _audioRetryPending;

        // 端点短暂消失时延迟重挂，最多重试若干次，避免刷出「未连接」后再不恢复
        private void ScheduleAudioRetry()
        {
            _audioRetryPending = true;
            int tries = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            timer.Tick += delegate
            {
                tries++;
                if (_audio != null && _audio.IsAlive) { timer.Stop(); _audioRetryPending = false; return; }
                if (_device == null || !_device.Present) { timer.Stop(); _audioRetryPending = false; return; }
                if (tries > 4) { timer.Stop(); _audioRetryPending = false; return; }
                ReloadAudio();
                if (_hasAudio) { timer.Stop(); _audioRetryPending = false; }
            };
            timer.Start();
        }

        private void ReloadAudio()
        {
            if (_audio != null) { _audio.Dispose(); _audio = null; }
            bool present = _device != null && _device.Present;
            bool bluetooth = present && _device.Link == LinkKind.Bluetooth;

            if (bluetooth)
            {
                // 蓝牙模式：直接挂到当前出声的 A2DP 端点，音量/静音走它自己的端点音量
                if (!string.IsNullOrEmpty(_device.RenderId)) _audio = AudioSession.OpenById(_device.RenderId);
            }
            else
            {
                // USB / 2.4G：只认挂在 C-Media 音效上的那只耳机端点，绝不回退到系统默认设备，
                // 否则会去改扬声器/HDMI 的音量。
                FxStore renderFx = FxStore.Open(false);
                _audio = (present && renderFx.Bound && renderFx.EndpointId != null)
                    ? AudioSession.OpenById(renderFx.EndpointId)
                    : null;
            }
            _hasAudio = _audio != null && _audio.IsAlive;

            if (_hasAudio)
            {
                float v = _audio.GetVolume();
                if (v >= 0f) _volume = v;
                _mute = _audio.GetMute();
                if (_txtFormat != null)
                    _txtFormat.Text = _audio.ChannelCount + " 声道 · " + (bluetooth ? "蓝牙 A2DP" : "耳机端点");
            }
            else if (_txtFormat != null)
            {
                if (!present) _txtFormat.Text = "耳机未连接";
                else if (bluetooth) _txtFormat.Text = "蓝牙端点未就绪";
                else _txtFormat.Text = "音效通道未就绪";
                // 设备在位但端点暂时取不到（多为切换音效重启音频服务的瞬间），稍后重挂一次
                if (present && !_audioRetryPending) ScheduleAudioRetry();
            }

            DrawVolume();
            DrawMute();
            ReloadOverviewMic();
        }

        private void ReloadFx()
        {
            _fx = FxStore.Open(false);
            _fxCap = FxStore.Open(true);
            _fxValues = _fx.ReadAll();
            foreach (KeyValuePair<string, int> kv in _fxCap.ReadAll()) _fxValues[kv.Key] = kv.Value;

            foreach (FxEffect fx in AllEffects())
            {
                int v;
                if (_fxValues.TryGetValue(fx.EnabledKey, out v)) fx.Enabled = v != 0;
                foreach (FxParam p in fx.Params)
                {
                    if (_fxValues.TryGetValue(p.Key, out v))
                    {
                        if (v < p.Min) v = p.Min;
                        if (v > p.Max) v = p.Max;
                        p.Value = v;
                    }
                }
            }

            DrawFxQuick();
        }

        // 概览页的音效快捷卡：每个音效一个按钮，点一下开、再点关
        private void DrawFxQuick()
        {
            bool usable = !IsBluetooth();
            int on = 0;
            for (int i = 0; i < _effects.Count; i++) if (_effects[i].Enabled) on++;

            if (_txtFxQuick != null)
            {
                _txtFxQuick.Text = usable ? (on + " / " + _effects.Count + " 开启") : "蓝牙下不可用";
                _txtFxQuick.Foreground = Theme.Brush(!usable ? CMuted : (on > 0 ? CAccent : CMuted));
            }
            if (_pillFxQuick != null)
                _pillFxQuick.Background = Theme.Brush(usable && on > 0 ? CAccentSoft : CChip);
            if (_txtFxQuickSub != null)
                _txtFxQuickSub.Text = usable
                    ? (on > 0 ? "已开启 " + on + " 项 · 点亮的按钮再点一下关闭" : "点一下开启，再点关闭")
                    : "蓝牙链路没有电脑端音效，接回 2.4G 接收器后可用";

            if (_fxQuickHost == null) return;
            _fxQuickHost.Children.Clear();
            for (int i = 0; i < _effects.Count; i++)
            {
                FxEffect fx = _effects[i];
                bool active = fx.Enabled;

                var b = new Border();
                b.CornerRadius = new CornerRadius(12);
                b.Padding = new Thickness(10, 9, 10, 9);
                b.Margin = new Thickness(0, 0, 8, 8);
                b.Cursor = usable ? Cursors.Hand : Cursors.Arrow;
                b.Background = Theme.Brush(active ? CAccentSoft : Theme.C(0xF7, 0xF9, 0xFC));
                b.BorderThickness = new Thickness(1);
                b.BorderBrush = Theme.Brush(active ? Theme.C(0xF3, 0xC9, 0xC4) : CLine);

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                FrameworkElement icon = Icon(FxIconKey(fx.Id), 20, active ? CAccent : CMuted);
                icon.VerticalAlignment = VerticalAlignment.Center;
                icon.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(icon, 0);
                row.Children.Add(icon);

                var t = new TextBlock();
                t.Text = ShortFxName(fx.Name);
                t.FontSize = 12;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.VerticalAlignment = VerticalAlignment.Center;
                t.Margin = new Thickness(0, 0, 6, 0);
                t.Foreground = Theme.Brush(active ? CAccent : CFg);
                if (active) t.FontWeight = FontWeights.SemiBold;
                Grid.SetColumn(t, 1);
                row.Children.Add(t);

                // 迷你开关：一眼看出开没开
                var sw = new Border();
                sw.Width = 30;
                sw.Height = 17;
                sw.CornerRadius = new CornerRadius(8.5);
                sw.VerticalAlignment = VerticalAlignment.Center;
                sw.Background = Theme.Brush(active ? CAccent : Theme.C(0xD9, 0xDD, 0xE2));
                var dot = new Ellipse();
                dot.Width = 13;
                dot.Height = 13;
                dot.Fill = Brushes.White;
                dot.HorizontalAlignment = active ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                dot.Margin = new Thickness(2, 0, 2, 0);
                sw.Child = dot;
                Grid.SetColumn(sw, 2);
                row.Children.Add(sw);

                b.Child = row;

                FxEffect cur = fx;
                b.MouseLeftButtonUp += delegate { ToggleFxOne(cur); };
                if (!usable) b.Opacity = 0.45;
                _fxQuickHost.Children.Add(b);
            }
        }

        // 单个音效开关：写入驱动后刷新概览卡片与音效页，两边保持同步
        private void ToggleFxOne(FxEffect fx)
        {
            if (fx == null || IsBluetooth()) return;
            if (_fx == null || !_fx.Bound)
            {
                MessageBox.Show("音效通道还没绑定，先在顶栏点「修复音效」，修好后再开。",
                    "竹林鸟朱雀 Hub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool want = !fx.Enabled;
            if (!WriteFx(fx, fx.EnabledKey, want ? 1 : 0)) return;
            fx.Enabled = want;

            ReloadFx();
            RefreshFxRows();
        }

        private void SetVolumeFromX(double x)
        {
            double w = _volumeTrack.ActualWidth;
            if (w <= 0) return;
            double tw = _volumeThumb != null ? _volumeThumb.Width : 0;
            double travel = Math.Max(1, w - tw - 4);
            float v = (float)((x - 2 - tw / 2) / travel);
            if (v < 0f) v = 0f;
            if (v > 1f) v = 1f;
            _volume = v;
            if (_audio != null)
            {
                bool ok = false;
                try { if (_audio.IsAlive) ok = _audio.SetVolume(v); }
                catch { ok = false; }
                if (!ok)
                {
                    // 端点失效（多由刚才重启音频服务导致）：重新挂接后再试一次
                    try { ReloadAudio(); if (_audio != null && _audio.IsAlive) _audio.SetVolume(v); } catch { }
                }
            }
            _settings.Volume = ((int)Math.Round(v * 100)).ToString(CultureInfo.InvariantCulture);
            _settings.Save();
            DrawVolume();
        }

        private bool IsBluetooth()
        {
            return _device != null && _device.Present && _device.Link == LinkKind.Bluetooth;
        }

        private string LinkText()
        {
            if (_device == null || !_device.Present) return "未连接";
            if (_device.Link == LinkKind.Bluetooth) return "蓝牙";
            return "2.4G";
        }

        private void DrawBattery()
        {
            if (_pillBattery == null || _txtBattery == null) return;
            if (!IsBluetooth())
            {
                _pillBattery.Visibility = Visibility.Collapsed;
                if (_txtOvBattery != null) _txtOvBattery.Text = "—";
                return;
            }
            _pillBattery.Visibility = Visibility.Visible;
            int b = _device.Battery;
            if (b < 0)
            {
                _pillBattery.Background = Theme.Brush(CChip);
                _txtBattery.Text = "电量 —";
                if (_txtOvBattery != null) _txtOvBattery.Text = "未读取";
                _txtBattery.Foreground = Theme.Brush(CFaint);
                return;
            }
            bool low = b <= 20;
            _pillBattery.Background = Theme.Brush(low ? CAccentSoft : Theme.C(0xE6, 0xF5, 0xEE));
            _txtBattery.Text = "电量 " + b + "%";
            if (_txtOvBattery != null) _txtOvBattery.Text = b + "%";
            _txtBattery.Foreground = Theme.Brush(low ? CAccent : CGreen);
        }

        private void StartBatteryWatch()
        {
            if (_batTimer == null)
            {
                _batTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
                _batTimer.Tick += delegate
                {
                    if (!IsBluetooth())
                    {
                        if (_batTimer != null) _batTimer.Stop();
                        return;
                    }
                    int b = LinkProbe.ReadBattery(_device.BtAddress);
                    if (b >= 0 && b != _device.Battery)
                    {
                        _device.Battery = b;
                        DrawBattery();
                    }
                };
            }
            if (!_batTimer.IsEnabled) _batTimer.Start();
        }

        private void ApplyDevice()
        {
            bool present = _device != null && _device.Present;
            bool bt = IsBluetooth();
            if (present)
            {
                _txtDeviceName.Text = _device.Name;
                _txtDeviceStatus.Text = bt ? "蓝牙连接 · 音频走 A2DP"
                    : "2.4G 连接 · 接收器音频端点就绪";
                _dotDevice.Fill = Theme.Brush(CGreen);
                _txtHeaderSub.Text = _device.Name + " · " + LinkText() + " 连接";
                _txtDeviceId.Text = ShortId(_device.InstanceId);
            }
            else
            {
                _txtDeviceName.Text = "未检测到耳机";
                _txtDeviceStatus.Text = "请连接耳机后重试";
                _dotDevice.Fill = Theme.Brush(Theme.C(0xC4, 0xC8, 0xCC));
                _txtHeaderSub.Text = "未检测到竹林鸟设备";
                _txtDeviceId.Text = "—";
            }
            _txtDriver.Text = _device != null ? _device.DriverVersion : "—";
            if (_txtLinkKind != null) _txtLinkKind.Text = !present ? "—" : (bt ? "蓝牙" : "2.4G 接收器");

            DrawBattery();
            if (bt) StartBatteryWatch();
            // 蓝牙链路没有 C-Media 音效可修，隐藏顶栏修复入口避免误点
            if (_btnRepair != null) _btnRepair.Visibility = bt ? Visibility.Collapsed : Visibility.Visible;

            BuildOverviewEq();
        }

        private void RefreshOverviewEqSub()
        {
            TextBlock eqSub = Find<TextBlock>("txtEqSub");
            if (eqSub == null) return;
            eqSub.Text = IsBluetooth()
                ? "蓝牙模式 · 不可用"
                : "10 段 · " + _settings.EqPreset + (_eqOn ? "" : " · 已关闭");
            RefreshOvHint();
        }

        private void BuildOverviewEq()
        {
            // 概览页也能看到均衡器总开关的真实状态：以驱动里的值为准
            if (_fx != null && _fx.Bound) { try { _eqOn = _fx.ReadEqOn(); } catch { } }
            UpdateEqOnUi();
            RefreshOverviewEqSub();
            System.Windows.Controls.Primitives.UniformGrid host = Find<System.Windows.Controls.Primitives.UniformGrid>("eqQuick");
            if (host == null) return;
            host.Children.Clear();
            bool bt = IsBluetooth();
            BuildOvTiles(host, bt);
        }

        private void ApplyApo()
        {
            bool present = _device != null && _device.Present;
            bool bound = _device != null && _device.ApoBound;
            bool installed = _device != null && _device.ApoInstalled;

            if (!present)
            {
                _pillApo.Background = Theme.Brush(CChip);
                _dotApo.Fill = Theme.Brush(Theme.C(0xC4, 0xC8, 0xCC));
                SetApoIcon(Theme.C(0xC4, 0xC8, 0xCC), "等待设备连接", CMuted);
                return;
            }

            if (IsBluetooth())
            {
                // 蓝牙链路走系统 A2DP，C-Media 的电脑端音效/均衡器接不上去
                _pillApo.Background = Theme.Brush(CChip);
                _dotApo.Fill = Theme.Brush(Theme.C(0xC4, 0xC8, 0xCC));
                SetApoIcon(Theme.C(0xC4, 0xC8, 0xCC), "蓝牙模式 · 音效不可用", CMuted);
                return;
            }

            if (bound)
            {
                _pillApo.Background = Theme.Brush(Theme.C(0xE6, 0xF5, 0xEE));
                _dotApo.Fill = Theme.Brush(CGreen);
                SetApoIcon(CGreen, "音效已生效", CGreen);
                return;
            }

            _pillApo.Background = Theme.Brush(Theme.C(0xFD, 0xF1, 0xE3));
            _dotApo.Fill = Theme.Brush(Theme.C(0xC9, 0x8A, 0x16));
            SetApoIcon(Theme.C(0xC9, 0x8A, 0x16), installed ? "音效未生效" : "音效未安装", Theme.C(0x9A, 0x6A, 0x10));
        }

        // 顶栏状态胶囊：勾选图标 + 文案一起变色（未生效时换成感叹号）
        private void SetApoIcon(Color iconColor, string text, Color textColor)
        {
            if (_icoApo != null)
            {
                _icoApo.Foreground = Theme.Brush(iconColor);
                _icoApo.Text = (text == "音效已生效") ? "\uE73E" : "\uE7BA";
            }
            _txtApo.Text = text;
            _txtApo.Foreground = Theme.Brush(textColor);
        }

        private static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "—";
            if (id.StartsWith("蓝牙", StringComparison.Ordinal)) return id;
            int v = id.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
            int p = id.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
            if (v >= 0)
            {
                string vid = Token(id, v + 4);
                string pid = p > v ? Token(id, p + 4) : "";
                if (vid.Length > 0 && pid.Length > 0) return "VID_" + vid + " · PID_" + pid;
                if (vid.Length > 0) return "VID_" + vid;
            }
            return id.Length > 24 ? id.Substring(0, 24) : id;
        }

        // 取 "VID_" / "PID_" 后面直到 & 或 \ 的部分（同款不同批次 PID 也能正常显示）
        private static string Token(string s, int start)
        {
            if (start >= s.Length) return "";
            int end = start;
            while (end < s.Length && s[end] != '&' && s[end] != '\\') end++;
            string v = s.Substring(start, end - start);
            return v.Length > 8 ? v.Substring(0, 8) : v;
        }

        private void DrawVolume()
        {
            if (_volumeTrack == null || _volumeThumb == null || _volumeFill == null) return;
            double w = _volumeTrack.ActualWidth;
            double tw = _volumeThumb.Width;
            double travel = Math.Max(0, w - tw - 4);
            double left = 2 + travel * _volume;
            _volumeThumb.Margin = new Thickness(left, 0, 0, 0);
            _volumeFill.Width = Math.Max(0, left + tw / 2);
            if (_txtVolume != null) _txtVolume.Text = _hasAudio ? ((int)Math.Round(_volume * 100)).ToString() : "—";
        }

        private void DrawMute()
        {
            _switchMute.Background = _mute
                ? Theme.Brush(CAccent)
                : Theme.Brush(Theme.C(0xD9, 0xDD, 0xE2));
            _switchMuteThumb.HorizontalAlignment = _mute ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _switchMuteThumb.Margin = _mute ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
            _txtMuteSub.Text = _mute ? "已静音" : "未静音";
            if (_icoMute != null)
            {
                _icoMute.Text = _mute ? "\uE74F" : "\uE767";
                _icoMute.Foreground = Theme.Brush(_mute ? CAccent : CMuted);
            }
            if (_txtMuteSub != null) _txtMuteSub.Foreground = Theme.Brush(_mute ? CAccent : CMuted);
        }

        private void SetDefaultDevice()
        {
            if (_audio == null || !_audio.IsAlive)
            {
                MessageBox.Show("当前没有可用的播放端点，已为你打开系统声音设置。", "竹林鸟朱雀 Hub");
                OpenSoundPanel();
                return;
            }
            if (_audio.SetAsDefault())
            {
                string name = _device != null && _device.Present ? _device.Name : "耳机";
                MessageBox.Show("已把「" + name + "」设为系统默认播放设备。", "竹林鸟朱雀 Hub");
                Refresh();
            }
            else
            {
                MessageBox.Show("系统拒绝了设置默认设备（可能需要管理员权限），已为你打开声音设置面板。", "竹林鸟朱雀 Hub");
                OpenSoundPanel();
            }
        }

        private void OpenSoundPanel()
        {
            try { Process.Start("control.exe", "mmsys.cpl"); }
            catch { }
        }

        private void SelectNav(int index)
        {
            if (index < 0 || index >= PageTitles.Length) return;
            int prevPage = _currentPage;
            for (int i = 0; i < 5; i++)
            {
                bool active = i == index;
                _nav[i].Background = Brushes.Transparent;
                if (_navTint[i] != null)
                {
                    // 选中：朱红实心图标块 + 白色图标；未选中：白底图标块 + 灰图标
                    _navTint[i].Background = Theme.Brush(active ? CAccent : Theme.C(0xE6, 0xFF, 0xFF, 0xFF));
                    _navTint[i].BorderBrush = Theme.Brush(active ? CAccent : CLine);
                }
                _navText[i].Foreground = Theme.Brush(active ? CAccent : CMuted);
                _navIcon[i].Foreground = active ? Brushes.White : Theme.Brush(CMuted);
                _navText[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }

            _txtPageTitle.Text = PageTitles[index];
            _currentPage = index;
            PaintFbNav(index == 5);

            if (index == 0)
            {
                _pageOverlay.Visibility = Visibility.Collapsed;
                DropPageReferences();
                _pageHost.Content = null;
                if (_overviewScroll != null) _overviewScroll.Visibility = Visibility.Visible;
                bool present = _device != null && _device.Present;
                _txtHeaderSub.Text = present ? _device.Name + " · " + LinkText() + " 连接" : "未检测到竹林鸟设备";
                if (_overviewScroll != null && prevPage != 0)
                    Motion.PageIn(_overviewScroll, index > prevPage ? 1 : -1);
                if (_win.IsVisible && _win.IsActive) StartWave();
                return;
            }

            // 概览内容必须收起来，否则会从半透明的页面底下透出来
            if (_overviewScroll != null) _overviewScroll.Visibility = Visibility.Collapsed;
            StopWave();
            LoadPage(index, prevPage);
        }

        // 离开页面时断开对旧页面控件的引用，避免主界面字段把已卸载页面的整棵可视化树留在内存里
        private void DropPageReferences()
        {
            try { if (_fxRefreshTimer != null) { _fxRefreshTimer.Stop(); _fxRefreshTimer = null; } } catch { }
            _fxListHost = null;
            _fxCountText = null;
            _fxPageRoot = null;

            _eqAxis = null;
            _eqRules = null;
            _eqBands = null;
            _eqFreqs = null;
            _eqValue = null;
            _eqState = null;
            _eqMyPresets = null;
            _eqMyEmpty = null;
            _eqTabCustom = null;
            _eqTabOfficial = null;
            _eqTabCustomText = null;
            _eqTabOfficialText = null;
            _eqMyPanel = null;
            _eqOfficialPanel = null;
            _eqOnSwitch = null;
            _eqOnDot = null;
            _eqOnText = null;
            _eqTrackCanvas.Clear();
            _eqFillBars.Clear();
            _eqThumbs.Clear();
            _eqGainLabels.Clear();
            _eqPresetChips.Clear();
            _eqPresetIcons.Clear();

            _mirrorCard = null;
            _mirrorCardModeText = null;
            _mirrorCardSub = null;
            _mirrorCardBtn = null;
            _mirrorCardBtnText = null;
            _mirrorCardBtnArrow = null;
            _btnCheckUpdateText = null;
            _setUpdateTip = null;

            try { if (_fbTipTimer != null) { _fbTipTimer.Stop(); _fbTipTimer = null; } } catch { }
            _fbHost = null;
            _fbScroll = null;
            _fbTitle = null;
            _fbSub = null;
            _fbTipText = null;
            _fbTip = null;
            _fbNew = null;
            _fbRefresh = null;
            _fbBackList = null;
            _fbAdminState = null;
            _fbAdminEmail = null;
            _fbLoginBox = null;
            _fbAdminBox = null;
            _fbMail = null;
            _fbPwd = null;
            _fbLoginBtn = null;
            _fbEnterAdmin = null;
            _fbLogout = null;
            _fbAdminMask = null;
            _fbAdminClose = null;
            _fbAdminEntry = null;
            _fbAdminEntryIcon = null;
            _fbAdminErr = null;
        }

        private void LoadPage(int index, int fromIndex)
        {
            string[] files = { null, "pages.Fx.xaml", "pages.Eq.xaml", "pages.Mic.xaml", "pages.Settings.xaml", "pages.Feedback.xaml" };
            try
            {
                DropPageReferences();
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(files[index]))
                {
                    if (s == null) { MessageBox.Show("缺少页面资源：" + files[index]); return; }
                    var page = (FrameworkElement)XamlReader.Load(s);
                    _pageHost.Content = page;
                    if (Theme.IsDark)
                    {
                        // XamlReader.Load 刚创建的页面还没有完成样式应用和布局，
                        // 此时直接遍历只能命中文字色，GlassCard 等 Style 背景仍是浅色。
                        // 在布局完成后再应用一次，确保深色模式下动态打开页面不会残留浅色玻璃卡片。
                        Theme.ApplyTree(page, true);
                        page.Loaded += delegate { if (Theme.IsDark) Theme.ApplyTree(page, true); };
                        _win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (Theme.IsDark && ReferenceEquals(_pageHost.Content, page))
                                Theme.ApplyTree(page, true);
                        }), DispatcherPriority.Loaded);
                        _win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (Theme.IsDark && ReferenceEquals(_pageHost.Content, page))
                                Theme.ApplyTree(page, true);
                        }), DispatcherPriority.ContextIdle);
                    }
                    _pageOverlay.Visibility = Visibility.Visible;
                    KillFocusVisuals(page);

                    switch (index)
                    {
                        case 1: WireFx(page); break;
                        case 2: WireEq(page); WireGameLink(page); break;
                        case 3: WireMic(page); break;
                        case 4: WireDevice(page); WireSettings(page); break;
                        case 5: WireFeedbackPage(page); break;

                    }
                }
                _txtHeaderSub.Text = index == 5
                    ? "反馈与建议 · 作者回复会显示在这里"
                    : PageTitles[index];
                FrameworkElement shown = _pageHost.Content as FrameworkElement;
                if (shown != null)
                {
                    int dir = fromIndex < 0 || fromIndex == index ? 0 : (index > fromIndex ? 1 : -1);
                    Motion.PageIn(shown, dir);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("页面加载失败：" + ex.Message);
            }
        }

        // 蓝牙模式下把整页替换成一张说明卡（这些页面的写入通道在蓝牙链路下走不通）
        private void ShowBluetoothOnlyCard(Grid root, string title, string body)
        {
            if (root == null) return;
            root.Children.Clear();
            root.ColumnDefinitions.Clear();

            var card = new Border();
            card.Background = Theme.CardBrush;
            card.CornerRadius = new CornerRadius(14);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = Theme.Brush(CLine);
            card.Padding = new Thickness(26, 24, 26, 24);
            card.VerticalAlignment = VerticalAlignment.Top;

            var sp = new StackPanel();
            var t = new TextBlock();
            t.Text = title;
            t.FontSize = 15;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Theme.Brush(CFg);
            sp.Children.Add(t);

            var tag = new Border();
            tag.Background = Theme.Brush(CAccentSoft);
            tag.CornerRadius = new CornerRadius(8);
            tag.Padding = new Thickness(7, 2, 7, 2);
            tag.HorizontalAlignment = HorizontalAlignment.Left;
            tag.Margin = new Thickness(0, 10, 0, 0);
            var tagText = new TextBlock();
            tagText.Text = "蓝牙模式";
            tagText.FontSize = 10.5;
            tagText.Foreground = Theme.Brush(CAccent);
            tag.Child = tagText;
            sp.Children.Add(tag);

            var b = new TextBlock();
            b.Text = body;
            b.FontSize = 12;
            b.Foreground = Theme.Brush(CMuted);
            b.TextWrapping = TextWrapping.Wrap;
            b.LineHeight = 20;
            b.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(b);

            card.Child = sp;
            root.Children.Add(card);
        }

        // 页面载入后统一去掉焦点虚线框：滚动区不可聚焦，所有元素不画 FocusVisual
        // 彻底关掉键盘焦点的虚线框：WPF 默认会给获得键盘焦点的控件套一层虚线 FocusVisual，
        // 在自绘扁平界面上非常突兀。这里在焦点生效前把 FocusVisualStyle 清空，
        // 页面里后续动态创建的控件同样覆盖。
        private void InstallNoFocusVisual()
        {
            InstallNoFocusVisual(_win);
        }

        private static void InstallNoFocusVisual(Window w)
        {
            if (w == null) return;
            w.AddHandler(Keyboard.PreviewGotKeyboardFocusEvent,
                new KeyboardFocusChangedEventHandler(delegate(object s, KeyboardFocusChangedEventArgs e)
                {
                    var fe = e.NewFocus as FrameworkElement;
                    if (fe != null && fe.FocusVisualStyle != null) fe.FocusVisualStyle = null;
                }), true);
        }

        private static void KillFocusVisuals(DependencyObject root)
        {
            if (root == null) return;
            var sc = root as ScrollViewer;
            if (sc != null) { sc.Focusable = false; sc.IsTabStop = false; }
            var fe = root as FrameworkElement;
            if (fe != null) fe.FocusVisualStyle = null;
            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
                KillFocusVisuals(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
        }

        // ================= 音效页 =================
        private void WireFx(FrameworkElement page)
        {
            if (IsBluetooth())
            {
                ShowBluetoothOnlyCard(page as Grid,
                    "音效在蓝牙模式下不可用",
                    "蓝牙音频走系统 A2DP，电脑端的 C-Media 音效没法作用到耳机上。\n接回 2.4G 接收器时会自动恢复，原来的音效设置不会丢。");
                return;
            }
            var list = page.FindName("fxList") as System.Windows.Controls.Primitives.UniformGrid;
            var banner = page.FindName("fxBanner") as Border;
            var bannerTitle = page.FindName("fxBannerTitle") as TextBlock;
            var bannerText = page.FindName("fxBannerText") as TextBlock;
            var btnFix = page.FindName("btnFix") as Border;
            var count = page.FindName("fxCount") as TextBlock;

            ReloadFx();
            bool bound = _fxValues.Count > 0;

            if (banner != null)
            {
                banner.Visibility = bound ? Visibility.Collapsed : Visibility.Visible;
                if (!bound)
                {
                    if (IsBluetooth())
                    {
                        if (bannerTitle != null) bannerTitle.Text = "蓝牙模式不支持音效";
                        if (bannerText != null)
                            bannerText.Text = "蓝牙链路走系统 A2DP，C-Media 的电脑端音效接不上去。接回 2.4G 接收器时会自动恢复。";
                    }
                    else
                    {
                        bool installed = _device != null && _device.ApoInstalled;
                        if (bannerTitle != null) bannerTitle.Text = installed ? "音效通道未绑定" : "音效组件未安装";
                        if (bannerText != null)
                            bannerText.Text = installed
                                ? "驱动组件在本机，但当前播放端点没挂载音效。点右侧修复，注册后这里会变成可调。"
                                : "本机没有找到 C-Media 音效组件，需要先安装驱动包。";
                    }
                }
            }
            if (btnFix != null)
            {
                btnFix.Visibility = IsBluetooth() ? Visibility.Collapsed : Visibility.Visible;
                btnFix.MouseLeftButtonUp += delegate { RunRepair(); };
            }

            if (count != null)
            {
                int on = 0;
                foreach (FxEffect e in _effects) if (e.Enabled) on++;
                count.Text = bound ? (on + " / " + _effects.Count + " 已启用") : "未绑定";
            }

            if (list != null)
            {
                _fxListHost = list;
                _fxCountText = count;
                _fxPageIndex = 1;
                _fxPageRoot = page;
                list.Children.Clear();
                foreach (FxEffect fx in _effects) list.Children.Add(BuildFxRow(fx, bound, 1));
            }
        }

        // 音效页/麦克风页列表原地刷新：重建行内容但保持滚动位置，避免整页重载把页面弹回顶部
        private System.Windows.Controls.Primitives.UniformGrid _fxListHost;
        private TextBlock _fxCountText;
        private FrameworkElement _fxPageRoot;
        private int _fxPageIndex = 1;

        private void RefreshFxRows()
        {
            if (_fxListHost == null) return;
            var sc = FindScrollAncestor(_fxPageRoot);
            double off = sc != null ? sc.VerticalOffset : 0;

            bool bound = _fxPageIndex == 3
                ? (_fxCap != null && _fxCap.Bound)
                : _fxValues.Count > 0;
            var src = _fxPageIndex == 3 ? _micEffects : _effects;

            _fxListHost.Children.Clear();
            foreach (FxEffect fx in src) _fxListHost.Children.Add(BuildFxRow(fx, bound, _fxPageIndex));

            if (_fxCountText != null)
            {
                int on = 0;
                foreach (FxEffect fx in src) if (fx.Enabled) on++;
                _fxCountText.Text = bound ? (on + " / " + src.Count + " 已启用") : "未绑定";
                if (_fxPageIndex == 3) _fxCountText.Text = bound ? (on + " / " + src.Count + " 已启用") : "未绑定";
            }

            DrawFxQuick();

            if (sc != null && _fxPageRoot != null)
            {
                _fxPageRoot.Dispatcher.BeginInvoke(new Action(delegate
                {
                    try { _fxPageRoot.UpdateLayout(); sc.ScrollToVerticalOffset(off); } catch { }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        private static ScrollViewer FindScrollAncestor(DependencyObject d)
        {
            while (d != null)
            {
                var sv = d as ScrollViewer;
                if (sv != null) return sv;
                d = System.Windows.Media.VisualTreeHelper.GetParent(d);
            }
            return null;
        }

        private Border BuildFxRow(FxEffect fx, bool bound, int pageIndex)
        {
            var row = new Border();
            row.Background = Theme.Brush(fx.Enabled ? CAccentSoft : CChip);
            row.CornerRadius = new CornerRadius(14);
            row.BorderThickness = new Thickness(1);
            row.BorderBrush = Theme.Brush(fx.Enabled ? Theme.C(0xF3, 0xC9, 0xC4) : CLine);
            row.Padding = new Thickness(16, 13, 16, 15);
            row.Margin = new Thickness(0, 0, 10, 10);

            var root = new StackPanel();

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 图标块：白色小方块 + 线稿图标，开启时描边跟着变朱红
            var tile = new Border();
            tile.Width = 38;
            tile.Height = 38;
            tile.CornerRadius = new CornerRadius(12);
            tile.Background = Theme.CardBrush;
            tile.BorderThickness = new Thickness(1);
            tile.BorderBrush = Theme.Brush(fx.Enabled ? Theme.C(0xF3, 0xC9, 0xC4) : CLine);
            tile.VerticalAlignment = VerticalAlignment.Center;
            tile.Margin = new Thickness(0, 0, 12, 0);
            FrameworkElement ic = Icon(FxIconKey(fx.Id), 21, fx.Enabled ? CAccent : CMuted);
            ic.HorizontalAlignment = HorizontalAlignment.Center;
            ic.VerticalAlignment = VerticalAlignment.Center;
            tile.Child = ic;
            Grid.SetColumn(tile, 0);
            head.Children.Add(tile);

            var texts = new StackPanel();
            texts.VerticalAlignment = VerticalAlignment.Center;
            var name = new TextBlock();
            name.Text = fx.Name;
            name.FontSize = 13.5;
            name.Foreground = Theme.Brush(fx.Enabled ? CFg : CMuted);
            var desc = new TextBlock();
            desc.Text = fx.Desc;
            desc.FontSize = 10.5;
            desc.Foreground = Theme.Brush(CFaint);
            desc.Margin = new Thickness(0, 3, 0, 0);
            texts.Children.Add(name);
            texts.Children.Add(desc);
            Grid.SetColumn(texts, 1);
            head.Children.Add(texts);

            Border toggle = Switch(fx.Enabled);
            toggle.VerticalAlignment = VerticalAlignment.Center;
            toggle.MouseLeftButtonUp += delegate
            {
                fx.Enabled = !fx.Enabled;
                bool ok = WriteFx(fx, fx.EnabledKey, fx.Enabled ? 1 : 0);
                if (!ok) fx.Enabled = !fx.Enabled;
                RefreshFxRows();
            };
            Grid.SetColumn(toggle, 2);
            head.Children.Add(toggle);
            root.Children.Add(head);

            foreach (FxParam p in fx.Params)
            {
                bool editable = bound && fx.Enabled;
                if (p.IsMode) root.Children.Add(BuildModeRow(fx, p, pageIndex, editable));
                else root.Children.Add(BuildSliderRow(fx, p, editable));
            }

            row.Child = root;
            return row;
        }

        private FrameworkElement BuildModeRow(FxEffect fx, FxParam p, int pageIndex, bool editable)
        {
            var g = new Grid();
            g.Margin = new Thickness(0, 9, 0, 0);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var label = new TextBlock();
            label.Text = p.Label;
            label.FontSize = 11;
            label.Foreground = Theme.Brush(CMuted);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(label, 0);
            g.Children.Add(label);

            var segs = new StackPanel();
            segs.Orientation = Orientation.Horizontal;
            for (int i = 0; i < p.ModeNames.Length; i++)
            {
                int idx = i;
                Border seg = Pill(p.ModeNames[i], p.Value == i);
                var st = seg.Child as TextBlock;
                if (st != null) st.FontSize = 10.5;
                seg.Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0);
                seg.Opacity = editable ? 1 : 0.42;
                if (!editable) seg.Cursor = Cursors.Arrow;
                seg.MouseLeftButtonUp += delegate
                {
                    if (!editable || !p.IsMode) return;
                    p.Value = idx;
                    WriteFx(fx, p.Key, idx);
                    RefreshFxRows();
                };
                segs.Children.Add(seg);
            }
            Grid.SetColumn(segs, 1);
            g.Children.Add(segs);
            return g;
        }

        private FrameworkElement BuildSliderRow(FxEffect fx, FxParam p, bool editable)
        {
            var g = new Grid();
            g.Margin = new Thickness(0, 9, 0, 0);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

            var label = new TextBlock();
            label.Text = p.Label;
            label.FontSize = 11;
            label.Foreground = Theme.Brush(CMuted);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(label, 0);
            g.Children.Add(label);

            var canvas = new Canvas();
            canvas.Height = 18;
            canvas.Background = Brushes.Transparent;
            canvas.Cursor = Cursors.Hand;
            canvas.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(canvas, 1);

            var track = new Border();
            track.Height = 6;
            track.CornerRadius = new CornerRadius(3);
            track.Background = Theme.Brush(Theme.C(0xE7, 0xEA, 0xEF));
            Canvas.SetTop(track, 6);

            var fill = new Border();
            fill.Height = 6;
            fill.CornerRadius = new CornerRadius(3);
            fill.Background = Theme.Brush(CAccent);
            Canvas.SetTop(fill, 6);

            var thumb = new Border();
            thumb.Width = 16;
            thumb.Height = 16;
            thumb.CornerRadius = new CornerRadius(8);
            thumb.Background = Brushes.White;
            thumb.BorderBrush = Theme.Brush(CAccent);
            thumb.BorderThickness = new Thickness(2);
            Canvas.SetTop(thumb, 1);

            canvas.Children.Add(track);
            canvas.Children.Add(fill);
            canvas.Children.Add(thumb);

            var valueText = new TextBlock();
            valueText.Text = p.Value + p.Unit;
            valueText.FontSize = 12;
            valueText.FontWeight = FontWeights.SemiBold;
            valueText.Foreground = Theme.Brush(CFg);
            valueText.HorizontalAlignment = HorizontalAlignment.Right;
            valueText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(valueText, 2);
            g.Children.Add(valueText);

            double travel = 1;
            Action draw = delegate
            {
                double w = canvas.ActualWidth;
                if (w <= 2) return;
                travel = Math.Max(1, w - 20);
                double pct = (p.Value - p.Min) / (double)Math.Max(1, p.Max - p.Min);
                double left = 2 + travel * pct;
                track.Width = w;
                fill.Width = Math.Max(0, left + 8);
                Canvas.SetLeft(thumb, left);
                valueText.Text = p.Value + p.Unit;
            };
            canvas.SizeChanged += delegate { draw(); };

            bool dragging = false;
            Action<double> apply = delegate(double x)
            {
                double v = p.Min + (x - 2 - 8) / travel * (p.Max - p.Min);
                int iv = (int)Math.Round(v);
                if (iv < p.Min) iv = p.Min;
                if (iv > p.Max) iv = p.Max;
                if (iv == p.Value) return;
                p.Value = iv;
                draw();
                WriteFx(fx, p.Key, iv);
            };
            canvas.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!editable) return;
                dragging = true;
                canvas.CaptureMouse();
                apply(e.GetPosition(canvas).X);
            };
            canvas.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (dragging) apply(e.GetPosition(canvas).X);
            };
            canvas.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                dragging = false;
                canvas.ReleaseMouseCapture();
            };

            if (!editable)
            {
                canvas.Opacity = 0.42;
                canvas.Cursor = Cursors.Arrow;
                valueText.Opacity = 0.55;
            }

            g.Children.Add(canvas);
            canvas.Loaded += delegate { draw(); };
            return g;
        }

        private bool WriteFx(FxEffect fx, string key, int value)
        {
            FxStore store = (fx != null && fx.Capture) ? _fxCap : _fx;
            string err = null;
            bool ok = false;
            if (store != null) ok = store.Write(key, value, out err);
            else err = "音效通道未读取";
            if (!ok)
            {
                if (err == "需要管理员权限")
                {
                    MessageBoxResult r = MessageBox.Show(
                        "修改音效参数需要管理员权限。\n\n是否以管理员身份重新启动程序？",
                        "竹林鸟朱雀 Hub", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (r == MessageBoxResult.Yes) RelaunchElevated();
                }
                else
                {
                    MessageBox.Show("写入未生效：" + err + "\n\n通常是音效通道未绑定，先点「一键修复音效」。",
                        "竹林鸟朱雀 Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return false;
            }
            QueueFxRefresh();
            return true;
        }

        // 音效参数通过原版 SDK 下发，写完即生效，不需要重启音频服务或播放器。
        // 依据：原版 XearONE 点击开关时唯一做的事就是 CmSetProperty(端点UID, 属性名, 值)，
        // 实测 audiodg 进程与 Audiosrv 服务都没有重启。这里只做一次回读和界面刷新。
        private DispatcherTimer _fxRefreshTimer;

        private void QueueFxRefresh()
        {
            if (_fxRefreshTimer == null)
            {
                _fxRefreshTimer = new DispatcherTimer();
                _fxRefreshTimer.Interval = TimeSpan.FromMilliseconds(180);
                _fxRefreshTimer.Tick += delegate { _fxRefreshTimer.Stop(); ApplyFxRefresh(); };
            }
            _fxRefreshTimer.Stop();
            _fxRefreshTimer.Start();
        }

        private void ApplyFxRefresh()
        {
            try { ReloadFx(); } catch { }
            try { RefreshOverviewEqSub(); } catch { }
        }

        // ================= 均衡器页 =================

        private void WireEq(FrameworkElement page)
        {
            // 蓝牙链路没有 C-Media 音效通道，整页换成说明，避免拖动推子后弹“写入未生效”
            if (IsBluetooth())
            {
                ShowBluetoothOnlyCard(page as Grid,
                    "均衡器在蓝牙模式下不可用",
                    "蓝牙音频走系统 A2DP，Windows 不允许第三方写入耳机端的 EQ。\n接回 2.4G 接收器时会自动恢复，曲线和预设都还保存在本机。");
                return;
            }

            _eqAxis = page.FindName("eqAxis") as Canvas;
            _eqRules = page.FindName("eqRules") as Canvas;
            _eqBands = page.FindName("eqBands") as System.Windows.Controls.Primitives.UniformGrid;
            _eqFreqs = page.FindName("eqFreqs") as System.Windows.Controls.Primitives.UniformGrid;
            _eqValue = page.FindName("eqValue") as TextBlock;
            _eqState = page.FindName("eqState") as TextBlock;
            var presets = page.FindName("eqPresets") as StackPanel;
            var nameBox = page.FindName("eqCustomName") as TextBox;
            var save = page.FindName("btnEqSave") as Border;
            _eqMyPresets = page.FindName("eqMyPresets") as StackPanel;
            _eqMyEmpty = page.FindName("eqMyEmpty") as TextBlock;
            _eqTabCustom = page.FindName("eqTabCustom") as Border;
            _eqTabOfficial = page.FindName("eqTabOfficial") as Border;
            _eqTabCustomText = page.FindName("eqTabCustomText") as TextBlock;
            _eqTabOfficialText = page.FindName("eqTabOfficialText") as TextBlock;
            _eqMyPanel = page.FindName("eqMyPanel") as StackPanel;
            _eqOfficialPanel = page.FindName("eqOfficialPanel") as StackPanel;
            _eqOnSwitch = page.FindName("eqOnSwitch") as Border;
            _eqOnDot = page.FindName("eqOnDot") as Ellipse;
            _eqOnText = page.FindName("eqOnText") as TextBlock;

            _gains = _fx != null && _fx.Bound ? _fx.ReadEq() : _settings.GetEq();
            _eqOn = _fx != null && _fx.Bound ? _fx.ReadEqOn() : _settings.EqOn;
            _settings.EqOn = _eqOn;
            _eqActive = EqOfficial.IndexOf(_settings.EqPreset);
            if (_eqActive < 0 && _settings.HasCustom(_settings.EqPreset)) _eqActive = -2;
            int live = EqOfficial.Match(_gains);
            if (live >= 0)
            {
                _eqActive = live;
                if (_settings.EqPreset != EqOfficial.Names[live])
                {
                    _settings.EqPreset = EqOfficial.Names[live];
                    _settings.Save();
                }
            }

            if (_eqAxis != null) _eqAxis.SizeChanged += delegate { RedrawEq(); };
            if (_eqRules != null) _eqRules.SizeChanged += delegate { RedrawEq(); };

            if (nameBox != null) nameBox.Text = _settings.EqCustomName;
            if (presets != null) BuildEqPresets(presets);
            BuildEqCustomList();
            _eqShowCustom = _eqActive == -2;
            ShowEqTab(_eqShowCustom);
            if (_eqTabCustom != null) _eqTabCustom.MouseLeftButtonUp += delegate { ShowEqTab(true); };
            if (_eqTabOfficial != null) _eqTabOfficial.MouseLeftButtonUp += delegate { ShowEqTab(false); };
            BuildEqGuide(page);
            var btnGuide = page.FindName("btnEqGuide") as Border;
            var guide = page.FindName("eqGuide") as Grid;
            var guideClose = page.FindName("btnEqGuideClose") as Border;
            if (btnGuide != null && guide != null)
                btnGuide.MouseLeftButtonUp += delegate { guide.Visibility = Visibility.Visible; };
            if (guideClose != null && guide != null)
                guideClose.MouseLeftButtonUp += delegate { guide.Visibility = Visibility.Collapsed; };
            UpdateEqOnUi();

            if (_eqOnSwitch != null)
            {
                _eqOnSwitch.MouseLeftButtonUp += delegate { ToggleEqOn(); };
            }

            if (save != null && nameBox != null)
            {
                save.MouseLeftButtonUp += delegate
                {
                    string n = (nameBox.Text ?? "").Trim();
                    if (n.Length == 0) n = "我的曲线";
                    _settings.SaveCustom(n, _gains);
                    _settings.EqCustomName = n;
                    _settings.EqPreset = n;
                    _settings.Save();
                    _eqActive = -2;
                    BuildEqCustomList();
                    ShowEqTab(true);
                    UpdateEqChipStyles();
                    if (_eqValue != null) _eqValue.Text = n;
                    if (_eqState != null) _eqState.Text = "已保存自定义曲线「" + n + "」";
                };
            }

            if (_eqValue != null)
            {
                if (_eqActive >= 0) _eqValue.Text = EqOfficial.Names[_eqActive];
                else if (_eqActive == -2) _eqValue.Text = _settings.EqPreset;
                else _eqValue.Text = "自定义曲线";
            }

            BuildEqBands();
            RedrawEq();
            BuildOverviewEq();
        }

        // 各频段听感词与调整建议：显示在频点下方，并在「频段说明」浮层里完整解释
        private static readonly string[] EqBandTitles =
        {
            "超低频", "低频", "中低频", "中低频", "中频",
            "中频", "中高频", "高频", "高频", "极高频"
        };
        private static readonly string[] EqBandHints =
        {
            "下潜", "鼓点", "厚度", "温暖", "饱满",
            "人声", "清晰", "齿音", "明亮", "空气"
        };
        private static readonly string[] EqBandGuides =
        {
            "提升：下潜、氛围和轰鸣感更足；过多容易浑浊。降低：让低频更干净利落。",
            "提升：鼓点更有力和冲击感；过多会盖住人声。降低：减少轰头、松散的低频。",
            "提升：声音更厚实、有量感；过多会发闷。降低：让低频收得更紧。",
            "提升：音色偏暖、厚实；过多会有“箱音”、浑浊。降低：减少闷堵感，空间更干净。",
            "提升：中频更饱满、靠前；过多会像从纸箱里发声。降低：减少鼻音和臃肿感。",
            "提升：人声主体更突出；过多会有电话音或尖锐感。降低：让人声稍退后、更宽松。",
            "提升：咬字和细节更清晰；过多会刺耳、疲劳。降低：减少尖锐感，听感更柔和。",
            "提升：齿音、拨弦细节更明显；过多会齿音过重。降低：让高频更顺滑耐听。",
            "提升：高音更明亮、细节更清楚；过多会发飘、刺耳。降低：减少亮度、更耐听。",
            "提升：增加空气感和通透度；过多会偏薄、发虚。降低：让整体更沉稳、背景更暗。"
        };

        private static string EqBandTip(int i)
        {
            return EqOfficial.Labels[i] + " " + EqBandTitles[i] + " · " + EqBandHints[i] + "\n" + EqBandGuides[i];
        }

        private void UpdateEqTabStyle()
        {
            string[] names = _settings != null ? _settings.CustomNames() : new string[0];
            if (_eqTabCustomText != null) _eqTabCustomText.Text = "我的曲线 " + names.Length;
            if (_eqTabOfficialText != null) _eqTabOfficialText.Text = "官方预设 " + EqOfficial.Count;
            if (_eqTabCustom != null) _eqTabCustom.Background = Theme.Brush(_eqShowCustom ? CAccent : CChip);
            if (_eqTabOfficial != null) _eqTabOfficial.Background = Theme.Brush(_eqShowCustom ? CChip : CAccent);
            if (_eqTabCustomText != null) _eqTabCustomText.Foreground = _eqShowCustom ? Brushes.White : Theme.Brush(CFg);
            if (_eqTabOfficialText != null) _eqTabOfficialText.Foreground = _eqShowCustom ? Theme.Brush(CFg) : Brushes.White;
        }

        private void ShowEqTab(bool custom)
        {
            _eqShowCustom = custom;
            if (_eqMyPanel != null) _eqMyPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            if (_eqOfficialPanel != null) _eqOfficialPanel.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
            UpdateEqTabStyle();
        }

        private static void BuildEqGuide(FrameworkElement page)
        {
            var host = page.FindName("eqGuideList") as System.Windows.Controls.Primitives.UniformGrid;
            if (host == null) return;
            host.Children.Clear();
            for (int i = 0; i < Freqs.Length; i++)
            {
                var card = new Border();
                card.CornerRadius = new CornerRadius(12);
                card.Padding = new Thickness(12, 10, 12, 10);
                card.Margin = new Thickness(0, 0, 10, 10);
                card.Background = Theme.Brush(Theme.C(0xF7, 0xF9, 0xFC));
                card.BorderBrush = Theme.Brush(CLine);
                card.BorderThickness = new Thickness(1);

                var sp = new StackPanel();
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                var freq = new TextBlock();
                freq.Text = EqOfficial.Labels[i];
                freq.FontSize = 12;
                freq.FontWeight = FontWeights.SemiBold;
                freq.Foreground = Theme.Brush(CAccent);
                freq.VerticalAlignment = VerticalAlignment.Center;
                head.Children.Add(freq);
                var title = new TextBlock();
                title.Text = EqBandTitles[i] + " · " + EqBandHints[i];
                title.FontSize = 11;
                title.Foreground = Theme.Brush(CFg);
                title.Margin = new Thickness(8, 0, 0, 0);
                title.VerticalAlignment = VerticalAlignment.Center;
                head.Children.Add(title);
                sp.Children.Add(head);

                var desc = new TextBlock();
                desc.Text = EqBandGuides[i];
                desc.FontSize = 10.5;
                desc.Foreground = Theme.Brush(CMuted);
                desc.TextWrapping = TextWrapping.Wrap;
                desc.LineHeight = 16;
                desc.Margin = new Thickness(0, 5, 0, 0);
                sp.Children.Add(desc);
                card.Child = sp;
                host.Children.Add(card);
            }
        }

        private void BuildEqPresets(StackPanel host)
        {
            host.Children.Clear();
            _eqPresetChips.Clear();
            _eqPresetIcons.Clear();

            var grid = new System.Windows.Controls.Primitives.UniformGrid();
            grid.Columns = 2;

            for (int i = 0; i < EqOfficial.Count; i++)
            {
                double[] g = EqOfficial.GetAt(i);
                double hi = 0, lo = 0;
                for (int k = 0; k < g.Length; k++) { if (g[k] > hi) hi = g[k]; if (g[k] < lo) lo = g[k]; }

                var b = new Border();
                b.CornerRadius = new CornerRadius(12);
                b.Padding = new Thickness(10, 9, 10, 9);
                b.Margin = new Thickness(0, 0, 8, 8);
                b.BorderThickness = new Thickness(1);
                b.Cursor = Cursors.Hand;
                b.Tag = i;

                var rowG = new Grid();
                rowG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowG.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                FrameworkElement ic = Icon(i < EqIconKeys.Length ? EqIconKeys[i] : null, 24, CMuted);
                ic.VerticalAlignment = VerticalAlignment.Center;
                ic.Margin = new Thickness(0, 0, 9, 0);
                Grid.SetColumn(ic, 0);
                rowG.Children.Add(ic);
                _eqPresetIcons.Add(ic);

                var sp = new StackPanel();
                sp.VerticalAlignment = VerticalAlignment.Center;
                var t = new TextBlock();
                t.Text = EqOfficial.Names[i];
                t.FontSize = 12;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                var sub = new TextBlock();
                sub.Text = (hi <= 0 && lo >= 0) ? "全频段平坦" : ("+" + hi.ToString("0") + " / " + lo.ToString("0") + " dB");
                sub.FontSize = 9.5;
                sub.Margin = new Thickness(0, 3, 0, 0);
                sp.Children.Add(t);
                sp.Children.Add(sub);
                Grid.SetColumn(sp, 1);
                rowG.Children.Add(sp);
                b.Child = rowG;

                b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    Border bb = s as Border;
                    if (bb != null) ApplyEqPreset((int)bb.Tag);
                };

                grid.Children.Add(b);
                _eqPresetChips.Add(b);
            }
            host.Children.Add(grid);

            UpdateEqChipStyles();
        }

        private void UpdateEqChipStyles()
        {
            for (int i = 0; i < _eqPresetChips.Count; i++)
            {
                Border b = _eqPresetChips[i];
                bool active = i == _eqActive;
                b.Background = Theme.Brush(active ? CAccent : Theme.C(0xF7, 0xF9, 0xFC));
                b.BorderBrush = Theme.Brush(active ? CAccent : CLine);

                if (i < _eqPresetIcons.Count)
                {
                    var ic = _eqPresetIcons[i] as Border;
                    if (ic != null) ic.Background = Theme.Brush(active ? Colors.White : CMuted);
                }

                var rowG = b.Child as Grid;
                if (rowG == null || rowG.Children.Count < 2) continue;
                var sp = rowG.Children[1] as StackPanel;
                if (sp == null || sp.Children.Count < 2) continue;
                var t = sp.Children[0] as TextBlock;
                var sub = sp.Children[1] as TextBlock;
                if (t != null)
                {
                    t.Foreground = Theme.Brush(active ? Colors.White : CFg);
                    t.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
                if (sub != null)
                    sub.Foreground = Theme.Brush(active ? Theme.C(0xFB, 0xD9, 0xD5) : CFaint);
            }

            RefreshEqCustomStyles();
        }

        // 自定义曲线列表：点选载入，右侧「改名 / 删除」
        private void BuildEqCustomList()
        {
            if (_eqMyPresets == null) return;
            _eqMyPresets.Children.Clear();

            string[] names = _settings.CustomNames();
            if (_eqMyEmpty != null)
                _eqMyEmpty.Visibility = names.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (string name in names)
            {
                string n = name;
                var row = new Border();
                row.CornerRadius = new CornerRadius(9);
                row.Padding = new Thickness(10, 8, 8, 8);
                row.Margin = new Thickness(0, 6, 0, 0);
                row.Cursor = Cursors.Hand;
                row.Tag = n;

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var title = new TextBlock();
                title.Text = n;
                title.FontSize = 12;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(title, 0);
                g.Children.Add(title);

                TextBlock rename = SmallAction("改名");
                Grid.SetColumn(rename, 1);
                rename.Margin = new Thickness(6, 0, 8, 0);
                rename.MouseLeftButtonUp += delegate(object s2, MouseButtonEventArgs e2)
                {
                    e2.Handled = true;
                    string now = n;
                    string input = PromptText("重命名曲线", "给这条曲线起个新名字", n);
                    if (input == null) return;
                    input = input.Trim();
                    if (input.Length == 0 || input == now) return;
                    if (_settings.HasCustom(input))
                    {
                        if (_eqState != null) _eqState.Text = "已有同名曲线「" + input + "」";
                        return;
                    }
                    _settings.RenameCustom(now, input);
                    _settings.Save();
                    BuildEqCustomList();
                    if (_eqActive == -2 && _eqValue != null) _eqValue.Text = input;
                    if (_eqState != null) _eqState.Text = "已重命名为「" + input + "」";
                };
                g.Children.Add(rename);

                TextBlock del = SmallAction("删除");
                Grid.SetColumn(del, 2);
                del.MouseLeftButtonUp += delegate(object s2, MouseButtonEventArgs e2)
                {
                    e2.Handled = true;
                    string target = n;
                    bool wasActive = _eqActive == -2 && _settings.EqPreset == target;
                    _settings.RemoveCustom(target);
                    _settings.Save();
                    if (wasActive)
                    {
                        _eqActive = -1;
                        ApplyEqPreset(0);
                        ShowEqTab(false);
                        if (_eqState != null) _eqState.Text = "已删除「" + target + "」，回到「" + EqOfficial.Names[0] + "」";
                    }
                    else
                    {
                        BuildEqCustomList();
                        if (_eqState != null) _eqState.Text = "已删除「" + target + "」";
                    }
                };
                g.Children.Add(del);

                row.Child = g;
                row.MouseLeftButtonUp += delegate(object s2, MouseButtonEventArgs e2)
                {
                    Border bb = s2 as Border;
                    if (bb != null) LoadEqCustom((string)bb.Tag);
                };
                _eqMyPresets.Children.Add(row);
            }

            UpdateEqTabStyle();
            RefreshEqCustomStyles();
        }

        private static TextBlock SmallAction(string text)
        {
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 10.5;
            t.Foreground = Theme.Brush(CCustom);
            t.Cursor = Cursors.Hand;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        private static readonly Color CCustom = Theme.C(0xD8, 0x3A, 0x2E);

        private void RefreshEqCustomStyles()
        {
            if (_eqMyPresets == null) return;
            foreach (UIElement el in _eqMyPresets.Children)
            {
                Border row = el as Border;
                if (row == null) continue;
                bool active = _eqActive == -2 && _settings.EqPreset == (string)row.Tag;
                row.Background = Theme.Brush(active ? CAccentSoft : CChip);
                var g = row.Child as Grid;
                if (g == null || g.Children.Count == 0) continue;
                var t = g.Children[0] as TextBlock;
                if (t != null)
                {
                    t.Foreground = Theme.Brush(active ? CAccent : CFg);
                    t.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
        }
        private void ApplyEqCurve(double[] gains, string label)
        {
            // 联动期间用户手动换曲线 = 用户接管，取消本次自动恢复
            if (_gameActiveExe != null && !_gameApplying) _gameUserOverride = true;
            _gains = gains;
            _settings.SetEq(_gains);
            _settings.Save();
            RedrawEq();
            if (_eqValue != null) _eqValue.Text = label;

            int[] qs = new int[10];
            for (int i = 0; i < qs.Length; i++) qs[i] = 14;
            int[] types = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

            bool bound = _fx != null && _fx.Bound;
            string err = null;
            bool ok = bound && _fx.WriteEqFull(_gains, EqOfficial.Freqs, qs, types, out err);
            // 开关关着的时候写曲线不打扰：写完再把总开关按回去
            if (ok && !_eqOn) ok = _fx.SetEqOn(false, out err);
            if (ok) QueueFxRefresh();

            if (_eqState != null)
            {
                if (!bound) _eqState.Text = "已保存 · 音效通道未绑定";
                else if (ok) _eqState.Text = "已套用「" + label + "」";
                else _eqState.Text = err == "需要管理员权限" ? "需要管理员权限才能写入" : ("写入失败：" + err);
            }

            // 概览页的快捷选择与这里共用同一份数据，改一处两边同步
            BuildOverviewEq();
        }

        private void ApplyEqPreset(int index)
        {
            if (index < 0 || index >= EqOfficial.Count) return;
            _eqActive = index;
            _settings.EqPreset = EqOfficial.Names[index];
            UpdateEqChipStyles();
            ApplyEqCurve(EqOfficial.GetAt(index), EqOfficial.Names[index]);
        }

        private void LoadEqCustom(string name)
        {
            if (string.IsNullOrEmpty(name) || !_settings.HasCustom(name)) return;
            double[] g = _settings.GetCustomGains(name);
            _eqActive = -2;
            _settings.EqPreset = name;
            _settings.EqCustomName = name;
            _settings.Save();
            UpdateEqChipStyles();
            ApplyEqCurve(g, name);
        }

        // 均衡器总开关：写驱动 pid 0，界面同步状态
        private void ToggleEqOn() { SetEqOn(!_eqOn); }

        private void SetEqOn(bool on)
        {
            // 联动期间用户手动动开关 = 用户接管，取消本次自动恢复
            if (_gameActiveExe != null && !_gameApplying) _gameUserOverride = true;
            _eqOn = on;
            _settings.EqOn = _eqOn;
            _settings.Save();

            string err = null;
            bool ok = _fx != null && _fx.Bound && _fx.SetEqOn(_eqOn, out err);
            if (ok) QueueFxRefresh();
            UpdateEqOnUi();
            RefreshOverviewEqSub();
            if (_eqState != null)
            {
                if (_fx == null || !_fx.Bound) _eqState.Text = _eqOn ? "已开启 · 音效通道未绑定" : "已关闭";
                else if (ok) _eqState.Text = _eqOn ? "均衡器已开启" : "均衡器已关闭，耳机不做均衡处理";
                else _eqState.Text = err == "需要管理员权限" ? "需要管理员权限才能切换" : ("切换失败：" + err);
            }
        }

        // 仅供 --clicktest eqon 自检用：读界面状态与驱动里的真实开关
        internal bool DebugEqOnState() { return _eqOn; }

        internal string DebugIdleReport()
        {
            return "gameWatch=" + (_gameTimer != null && _gameTimer.IsEnabled)
                + " updatePulse=" + (_updUiTimer != null && _updUiTimer.IsEnabled)
                + " wave=" + (_meter != null && _meter.Active)
                + " meterTimer=" + (_meterTimer != null && _meterTimer.IsEnabled)
                + " eqRef=" + (_eqBands != null)
                + " mirrorRef=" + (_mirrorCard != null);
        }
        internal bool DebugDriverEqOn()
        {
            try { return _fx != null && _fx.Bound && _fx.ReadEqOn(); }
            catch { return false; }
        }

        private void UpdateEqOnUi()
        {
            if (_eqOnSwitch != null)
            {
                _eqOnSwitch.Background = Theme.Brush(_eqOn ? CAccent : Theme.C(0xC7, 0xCD, 0xD3));
                if (_eqOnDot != null)
                {
                    _eqOnDot.Fill = Brushes.White;
                    _eqOnDot.HorizontalAlignment = _eqOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                }
                if (_eqOnText != null)
                {
                    _eqOnText.Text = _eqOn ? "均衡器已开启" : "均衡器已关闭";
                    _eqOnText.Foreground = Theme.Brush(_eqOn ? CAccent : Theme.C(0x6B, 0x73, 0x7A));
                }
            }
            if (_ovEqOnSwitch != null)
            {
                _ovEqOnSwitch.Background = Theme.Brush(_eqOn ? CAccent : Theme.C(0xC7, 0xCD, 0xD3));
                if (_ovEqOnThumb != null)
                {
                    _ovEqOnThumb.HorizontalAlignment = _eqOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                    _ovEqOnThumb.Margin = _eqOn ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
                }
            }
            FrameworkElement ovQuick = Find<FrameworkElement>("eqQuick");
            if (ovQuick != null) ovQuick.Opacity = _eqOn ? 1 : 0.45;
            if (_eqBands != null) _eqBands.Opacity = _eqOn ? 1 : 0.42;
            if (_eqFreqs != null) _eqFreqs.Opacity = _eqOn ? 1 : 0.42;
        }

        private void CommitEq()
        {
            if (_fx == null || !_fx.Bound) return;
            string err;
            if (_fx.WriteEq(_gains, out err))
            {
                if (_eqState != null) _eqState.Text = "已写入驱动";
                QueueFxRefresh();
            }
            else if (_eqState != null)
            {
                _eqState.Text = err == "需要管理员权限" ? "需要管理员权限才能写入" : ("写入失败：" + err);
            }
        }

        private const double EqRowPad = 12;

        private void BuildEqBands()
        {
            if (_eqBands == null) return;
            _eqBands.Children.Clear();
            if (_eqFreqs != null) _eqFreqs.Children.Clear();
            _eqTrackCanvas.Clear();
            _eqFillBars.Clear();
            _eqThumbs.Clear();
            _eqGainLabels.Clear();

            for (int i = 0; i < Freqs.Length; i++)
            {
                int idx = i;

                var col = new Grid();
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
                col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                var val = new TextBlock();
                val.FontSize = 9.5;
                val.TextAlignment = TextAlignment.Center;
                val.VerticalAlignment = VerticalAlignment.Bottom;
                val.Foreground = Theme.Brush(Theme.C(0xB0, 0x60, 0x5A));
                Grid.SetRow(val, 0);
                col.Children.Add(val);
                _eqGainLabels.Add(val);

                var track = new Canvas();
                track.Background = Brushes.Transparent;
                track.Cursor = Cursors.Hand;
                track.ToolTip = EqBandTip(i);
                Grid.SetRow(track, 1);
                col.Children.Add(track);

                track.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { EqTrackDown(idx, track, e); };
                track.MouseMove += delegate(object s, MouseEventArgs e) { EqTrackMove(idx, track, e); };
                track.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    _eqDragBand = -1;
                    try { track.ReleaseMouseCapture(); } catch { }
                    CommitEq();
                };
                track.SizeChanged += delegate { UpdateEqBand(idx); };
                _eqTrackCanvas.Add(track);

                var rail = new Border();
                rail.Width = 4;
                rail.CornerRadius = new CornerRadius(2);
                rail.Background = Theme.Brush(Theme.C(0xE7, 0xEA, 0xED));
                rail.IsHitTestVisible = false;
                track.Children.Add(rail);

                var fill = new Border();
                fill.Width = 4;
                fill.CornerRadius = new CornerRadius(2);
                fill.Background = Theme.Brush(Theme.C(210, 0xD8, 0x3A, 0x2E));
                fill.IsHitTestVisible = false;
                track.Children.Add(fill);
                _eqFillBars.Add(fill);

                var thumb = new Border();
                thumb.Width = 16;
                thumb.Height = 16;
                thumb.CornerRadius = new CornerRadius(9);
                thumb.Background = Brushes.White;
                thumb.BorderBrush = Theme.Brush(CAccent);
                thumb.BorderThickness = new Thickness(2.5);
                thumb.IsHitTestVisible = false;
                track.Children.Add(thumb);
                _eqThumbs.Add(thumb);

                _eqBands.Children.Add(col);

                if (_eqFreqs != null)
                {
                    var fsp = new StackPanel();
                    fsp.ToolTip = EqBandTip(i);
                    var f = new TextBlock();
                    f.Text = EqOfficial.Labels[i].Replace(" Hz", "").Replace(" KHz", "k");
                    f.FontSize = 9.5;
                    f.TextTrimming = TextTrimming.CharacterEllipsis;
                    f.TextAlignment = TextAlignment.Center;
                    f.Foreground = Theme.Brush(Theme.C(0x8E, 0x95, 0x9D));
                    fsp.Children.Add(f);
                    var hint = new TextBlock();
                    hint.Text = EqBandHints[i];
                    hint.FontSize = 8.5;
                    hint.TextTrimming = TextTrimming.CharacterEllipsis;
                    hint.TextAlignment = TextAlignment.Center;
                    hint.Foreground = Theme.Brush(Theme.C(0xB4, 0xBA, 0xC0));
                    hint.Margin = new Thickness(0, 1, 0, 0);
                    fsp.Children.Add(hint);
                    _eqFreqs.Children.Add(fsp);
                }
            }
        }

        private static double EqYFor(double h, double gain)
        {
            double top = EqRowPad;
            double bottom = Math.Max(top + 1, h - EqRowPad);
            return top + (20.0 - gain) / 40.0 * (bottom - top);
        }

        private void UpdateEqBand(int idx)
        {
            if (idx < 0 || idx >= _eqTrackCanvas.Count) return;
            Canvas track = _eqTrackCanvas[idx];
            double w = track.ActualWidth;
            double h = track.ActualHeight;
            if (w < 2 || h < 24) return;

            double cx = w / 2;
            double top = EqRowPad;
            double bottom = h - EqRowPad;
            double y = EqYFor(h, _gains[idx]);

            var rail = track.Children[0] as Border;
            if (rail != null)
            {
                rail.Height = Math.Max(1, bottom - top);
                Canvas.SetLeft(rail, cx - 2);
                Canvas.SetTop(rail, top);
            }

            Border fill = _eqFillBars[idx];
            fill.Height = Math.Max(0, bottom - y);
            Canvas.SetLeft(fill, cx - 2);
            Canvas.SetTop(fill, y);

            Border thumb = _eqThumbs[idx];
            Canvas.SetLeft(thumb, cx - 8);
            Canvas.SetTop(thumb, y - 8);

            TextBlock val = _eqGainLabels[idx];
            double g = _gains[idx];
            val.Text = (g > 0 ? "+" : "") + g.ToString("0");
        }

        private void RedrawEq()
        {
            if (_eqAxis != null)
            {
                _eqAxis.Children.Clear();
                double h = _eqAxis.ActualHeight;
                if (h >= 30)
                {
                    int[] marks = { 20, 10, 0, -10, -20 };
                    for (int i = 0; i < marks.Length; i++)
                    {
                        int m = marks[i];
                        double y = EqYFor(h, m);
                        var lab = new TextBlock();
                        lab.Text = (m > 0 ? "+" : "") + m.ToString() + " dB";
                        lab.FontSize = 9.5;
                        lab.Foreground = Theme.Brush(Theme.C(0x9A, 0xA1, 0xA8));
                        lab.TextAlignment = TextAlignment.Right;
                        lab.Width = 40;
                        Canvas.SetLeft(lab, 0);
                        Canvas.SetTop(lab, y - 7);
                        _eqAxis.Children.Add(lab);
                    }
                }
            }

            if (_eqRules != null)
            {
                _eqRules.Children.Clear();
                double w = _eqRules.ActualWidth;
                double h = _eqRules.ActualHeight;
                if (w > 4 && h >= 30)
                {
                    int[] marks = { 20, 10, 0, -10, -20 };
                    for (int i = 0; i < marks.Length; i++)
                    {
                        double y = EqYFor(h, marks[i]);
                        var line = new Line();
                        line.X1 = 0; line.X2 = w;
                        line.Y1 = y; line.Y2 = y;
                        line.Stroke = Theme.Brush(marks[i] == 0
                            ? Theme.C(0xD5, 0xDA, 0xDF)
                            : Theme.C(0xF0, 0xF2, 0xF4));
                        line.StrokeThickness = 1;
                        _eqRules.Children.Add(line);
                    }
                }
            }

            for (int i = 0; i < _eqTrackCanvas.Count; i++) UpdateEqBand(i);
        }

        private void EqTrackDown(int idx, Canvas track, MouseButtonEventArgs e)
        {
            _eqDragBand = idx;
            try { track.CaptureMouse(); } catch { }
            ApplyEqGain(idx, e.GetPosition(track).Y, track.ActualHeight);
        }

        private void EqTrackMove(int idx, Canvas track, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _eqDragBand != idx) return;
            ApplyEqGain(idx, e.GetPosition(track).Y, track.ActualHeight);
        }

        private void ApplyEqGain(int idx, double y, double h)
        {
            if (h < 30 || idx < 0 || idx >= Freqs.Length) return;

            double top = EqRowPad;
            double bottom = h - EqRowPad;
            double g = 20.0 - (y - top) / Math.Max(1, bottom - top) * 40.0;
            if (g > 20) g = 20;
            if (g < -20) g = -20;
            g = Math.Round(g);
            if (Math.Abs(_gains[idx] - g) < 0.01) return;
            _gains[idx] = g;
            if (_gameActiveExe != null && !_gameApplying) _gameUserOverride = true;

            _eqActive = -1;
            _settings.EqPreset = "自定义曲线";
            _settings.SetEq(_gains);
            _settings.Save();
            UpdateEqChipStyles();
            UpdateEqBand(idx);

            if (_eqValue != null)
                _eqValue.Text = "自定义 · " + (g > 0 ? "+" : "") + g.ToString("0") + " dB";
            if (_eqState != null) _eqState.Text = "已写入驱动 · " + EqOfficial.Labels[idx];

            BuildOverviewEq();
        }

        // ================= 麦克风页 =================
        private void WireMic(FrameworkElement page)
        {
            var name = page.FindName("micName") as TextBlock;
            var vol = page.FindName("micVolume") as TextBlock;
            var track = page.FindName("micTrack") as Grid;
            var fill = page.FindName("micFill") as Border;
            var thumb = page.FindName("micThumb") as Ellipse;
            var muteSwitch = page.FindName("micMuteSwitch") as Border;
            var muteThumb = page.FindName("micMuteThumb") as Ellipse;
            var muteText = page.FindName("micMuteText") as TextBlock;
            var fxText = page.FindName("micFxText") as TextBlock;
            var fxCount = page.FindName("micFxCount") as TextBlock;
            var fxList = page.FindName("micFxList") as System.Windows.Controls.Primitives.UniformGrid;

            bool btMic = IsBluetooth();
            if (_mic != null) { _mic.Dispose(); _mic = null; }
            if (_device != null && _device.Link == LinkKind.Bluetooth && !string.IsNullOrEmpty(_device.CaptureId))
            {
                _mic = AudioSession.OpenById(_device.CaptureId);
            }
            else
            {
                FxStore capFx = FxStore.Open(true);
                // 同样只认这只耳机的录音端点，不改系统默认麦克风
                _mic = capFx.Bound ? AudioSession.OpenById(capFx.EndpointId) : null;
            }

            if (name != null)
                name.Text = (_device != null && _device.Present)
                    ? _device.Name + (IsBluetooth() ? "（蓝牙免提）" : "")
                    : "未检测到麦克风";

            float mv = 0f;
            bool muted = false;
            if (_mic != null && _mic.IsAlive)
            {
                mv = _mic.GetVolume();
                if (mv < 0) mv = 0;
                muted = _mic.GetMute();
            }
            else if (vol != null)
            {
                vol.Text = "—";
            }

            Action draw = delegate
            {
                double w = track.ActualWidth;
                double tw = thumb.Width;
                double travel = Math.Max(0, w - tw - 4);
                double left = 2 + travel * mv;
                fill.Width = Math.Max(0, left + tw / 2);
                thumb.Margin = new Thickness(left, 0, 0, 0);
                if (vol != null && _mic != null && _mic.IsAlive) vol.Text = ((int)Math.Round(mv * 100)).ToString();
                if (muteSwitch != null)
                    muteSwitch.Background = muted
                        ? Theme.Brush(CAccent)
                        : Theme.Brush(Theme.C(0xD9, 0xDD, 0xE2));
                if (muteThumb != null)
                {
                    muteThumb.HorizontalAlignment = muted ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                    muteThumb.Margin = muted ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
                }
                if (muteText != null)
                {
                    muteText.Text = muted ? "已静音" : "未静音";
                    muteText.Foreground = Theme.Brush(muted ? CAccent : CMuted);
                }
                var icoState = page.FindName("icoMicState") as TextBlock;
                if (icoState != null)
                {
                    icoState.Text = muted ? "\uE74F" : "\uE720";
                    icoState.Foreground = Theme.Brush(muted ? CAccent : CMuted);
                }
            };

            draw();
            track.SizeChanged += delegate { draw(); };

            bool dragging = false;
            Action<double> seek = delegate(double px)
            {
                double w = track.ActualWidth;
                if (w <= 0) return;
                double tw = thumb.Width;
                double travel = Math.Max(1, w - tw - 4);
                mv = (float)((px - 2 - tw / 2) / travel);
                if (mv < 0) mv = 0; if (mv > 1) mv = 1;
                if (_mic != null && _mic.IsAlive) _mic.SetVolume(mv);
                draw();
            };

            track.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                dragging = true; track.CaptureMouse(); seek(e.GetPosition(track).X);
            };
            track.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (dragging) seek(e.GetPosition(track).X);
            };
            track.MouseLeftButtonUp += delegate { dragging = false; track.ReleaseMouseCapture(); };

            if (muteSwitch != null)
            {
                muteSwitch.MouseLeftButtonUp += delegate
                {
                    if (_mic == null || !_mic.IsAlive) return;
                    muted = !muted;
                    _mic.SetMute(muted);
                    draw();
                };
            }

            if (btMic && fxCount != null)
            {
                // 蓝牙下这组开关作用不到 HFP 通道，整卡置灰，避免点了没反应
                DependencyObject d = fxCount;
                while (d != null && !(d is Border)) d = VisualTreeHelper.GetParent(d);
                Border card = d as Border;
                if (card != null) { card.IsEnabled = false; card.Opacity = 0.55; }
            }

            ReloadFx();
            bool bound = ApoHealth.Evaluate(false).MicReady;
            if (fxText != null)
                fxText.Text = btMic
                    ? "蓝牙模式下麦克风走 HFP 免提通道，这里的降噪/音效开关不生效；音量与静音仍可正常调节。"
                    : (bound
                        ? "录音端点的音效通道已绑定并生效（指向在位音效组件），下面的开关直接作用在麦克风上。"
                        : "录音端点未绑定音效通道，下面的开关暂时不会生效，可先点顶栏的「修复音效」。");

            if (fxCount != null)
            {
                int on = 0;
                foreach (FxEffect fx in _micEffects) if (fx.Enabled) on++;
                fxCount.Text = bound ? (on + " / " + _micEffects.Count + " 已启用") : "未绑定";
            }

            if (fxList != null)
            {
                _fxListHost = fxList;
                _fxCountText = fxCount;
                _fxPageIndex = 3;
                _fxPageRoot = page;
                fxList.Children.Clear();
                foreach (FxEffect fx in _micEffects) fxList.Children.Add(BuildFxRow(fx, bound, 3));
            }
        }


        // ================= 设备页 =================
        private void WireDevice(FrameworkElement page)
        {
            var name = page.FindName("devName") as TextBlock;
            var sub = page.FindName("devSub") as TextBlock;
            var badge = page.FindName("devBadge") as Border;
            var badgeText = page.FindName("devBadgeText") as TextBlock;
            var id = page.FindName("devId") as TextBlock;
            var iface = page.FindName("devInterface") as TextBlock;
            var drv = page.FindName("devDriver") as TextBlock;
            var fmt = page.FindName("devFormat") as TextBlock;
            var apo = page.FindName("devApo") as TextBlock;
            var drvPath = page.FindName("devDriverPath") as TextBlock;
            var rowBattery = page.FindName("rowBattery") as Grid;
            var battery = page.FindName("devBattery") as TextBlock;
            var mgr = page.FindName("btnDevMgr") as Border;
            var snd = page.FindName("btnDevSound") as Border;

            bool present = _device != null && _device.Present;
            bool bt = IsBluetooth();
            if (name != null) name.Text = present ? _device.Name : "未检测到耳机";
            if (sub != null)
                sub.Text = !present ? "请连接耳机后重试"
                    : (bt ? "蓝牙连接 · 音频走 A2DP，音效不可用"
                        : "2.4G 无线连接 · 接收器音频正常");
            if (badgeText != null)
                badgeText.Text = !present ? "未连接" : (bt ? "蓝牙" : "2.4G");
            if (badge != null)
            {
                badge.Background = Theme.Brush(present ? Theme.C(0xE6, 0xF5, 0xEE) : CChip);
                badgeText.Foreground = Theme.Brush(present ? CGreen : CMuted);
            }

            if (id != null) id.Text = present ? ShortId(_device.InstanceId) : "—";
            if (iface != null)
                iface.Text = !present ? "—"
                    : (bt ? "Bluetooth A2DP / HFP" : "USB 音频（2.4G 接收器）");
            if (drv != null) drv.Text = _device != null ? _device.DriverVersion : "—";
            if (fmt != null) fmt.Text = (_audio != null && _audio.IsAlive) ? _audio.ChannelCount + " 声道" : "—";
            if (apo != null)
                apo.Text = bt ? "蓝牙下不可用"
                    : ((_device != null && _device.ApoBound) ? "已生效"
                        : ((_device != null && _device.ApoInstalled) ? "未生效" : "未安装"));

            if (rowBattery != null) rowBattery.Visibility = bt ? Visibility.Visible : Visibility.Collapsed;
            if (battery != null && bt)
                battery.Text = _device.Battery >= 0 ? _device.Battery + "%" : "读取中…";

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string dll = IOPath.GetFullPath(IOPath.Combine(baseDir, @"..\..\driver\apo\CmApoIce.dll"));
            if (drvPath != null) drvPath.Text = File.Exists(dll) ? dll : "未找到驱动文件（程序目录的 driver\\apo 下）";

            if (mgr != null) mgr.MouseLeftButtonUp += delegate { try { Process.Start("devmgmt.msc"); } catch { } };
            if (snd != null) snd.MouseLeftButtonUp += delegate { OpenSoundPanel(); };
        }

        // ================= 设置页 =================
        private void WireSettings(FrameworkElement page)
        {
            var sw = page.FindName("switchAutostart") as Border;
            var thumb = page.FindName("thumbAutostart") as Ellipse;
            var ver = page.FindName("setVersion") as TextBlock;
            var path = page.FindName("setPath") as TextBlock;
            var open = page.FindName("btnOpenFolder") as Border;

            bool on = AppSettings.IsAutostartEnabled();
            Action draw = delegate
            {
                sw.Background = on ? Theme.Brush(CAccent) : Theme.Brush(Theme.C(0xD9, 0xDD, 0xE2));
                thumb.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                thumb.Margin = on ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
            };
            draw();

            sw.MouseLeftButtonUp += delegate
            {
                on = !on;
                if (!AppSettings.SetAutostart(on)) return;
                _settings.Autostart = on;
                _settings.Save();
                draw();
            };

            // 外观主题：浅色（默认）/ 深色，点一下立即切换并保存
            var segThemeLight = page.FindName("segThemeLight") as Border;
            var segThemeDark = page.FindName("segThemeDark") as Border;
            var tThemeLight = page.FindName("segThemeLightText") as TextBlock;
            var tThemeDark = page.FindName("segThemeDarkText") as TextBlock;
            if (segThemeLight != null && segThemeDark != null)
            {
                Action drawTheme = delegate
                {
                    SetSeg(segThemeLight, tThemeLight, !Theme.IsDark);
                    SetSeg(segThemeDark, tThemeDark, Theme.IsDark);
                };
                segThemeLight.MouseLeftButtonUp += delegate
                {
                    _settings.Theme = "light";
                    _settings.Save();
                    Theme.SetDark(false, true);
                    drawTheme();
                };
                segThemeDark.MouseLeftButtonUp += delegate
                {
                    _settings.Theme = "dark";
                    _settings.Save();
                    Theme.SetDark(true, true);
                    drawTheme();
                };
                drawTheme();
            }

            // 关闭按钮行为：每次询问 / 收进托盘 / 退出应用，点一下即生效
            var segAsk = page.FindName("segCloseAsk") as Border;
            var segTray = page.FindName("segCloseTray") as Border;
            var segExit = page.FindName("segCloseExit") as Border;
            var tAsk = page.FindName("segCloseAskText") as TextBlock;
            var tTray = page.FindName("segCloseTrayText") as TextBlock;
            var tExit = page.FindName("segCloseExitText") as TextBlock;
            if (segAsk != null && segTray != null && segExit != null)
            {
                Action drawClose = delegate
                {
                    string a = _settings.CloseAction;
                    SetSeg(segAsk, tAsk, a != "tray" && a != "exit");
                    SetSeg(segTray, tTray, a == "tray");
                    SetSeg(segExit, tExit, a == "exit");
                };
                segAsk.MouseLeftButtonUp += delegate { _settings.CloseAction = "ask"; _settings.Save(); drawClose(); };
                segTray.MouseLeftButtonUp += delegate { _settings.CloseAction = "tray"; _settings.Save(); drawClose(); };
                segExit.MouseLeftButtonUp += delegate { _settings.CloseAction = "exit"; _settings.Save(); drawClose(); };
                drawClose();
            }

            var check = page.FindName("btnCheckUpdate") as Border;
            if (check != null)
            {
                check.MouseLeftButtonUp += delegate { CheckUpdateAsync(); };
                _btnCheckUpdateText = check.Child as TextBlock;
            }
            _setUpdateTip = page.FindName("setUpdateTip") as TextBlock;
            RefreshUpdateUi();

            if (ver != null) ver.Text = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            if (path != null) path.Text = AppSettings.SettingsPath;

            var repo = page.FindName("setRepo") as TextBlock;
            if (repo != null)
            {
                repo.MouseLeftButtonUp += delegate
                {
                    try { Process.Start(AppUpdate.RepoUrl); } catch { }
                };
            }
            if (open != null)
            {
                open.MouseLeftButtonUp += delegate
                {
                    try { Process.Start("explorer.exe", AppDomain.CurrentDomain.BaseDirectory); } catch { }
                };
            }

            WireMirror(page);
        }

        // ================= 设置页 · 下载镜像 =================
        // 每次启动测一遍节点速度：自动模式下载时直接用这次的结果，不再每次下载都重测
        private void StartLaunchProbe()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { AppUpdate.ProbeNodes(null); }
                catch { }
                try
                {
                    _win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { SaveMirrorStats(); } catch { }
                        try { RefreshMirrorCard(); } catch { }
                    }));
                }
                catch { }
            });
        }

        // ================= 设置页 · 下载节点（紧凑卡片 + 弹出面板） =================
        private Border _mirrorCard, _mirrorCardBtn;
        private TextBlock _mirrorCardModeText, _mirrorCardSub, _mirrorCardBtnText, _mirrorCardBtnArrow;
        private bool _previewNoSave;
        private bool _nodePanelNonModal;

        // 设置页只留一张紧凑卡片：模式胶囊 + 一行摘要 + 「更改」，点开面板再改
        private void WireMirror(FrameworkElement page)
        {
            _mirrorCard = page.FindName("mirrorCard") as Border;
            _mirrorCardModeText = page.FindName("mirrorCardModeText") as TextBlock;
            _mirrorCardSub = page.FindName("mirrorCardSub") as TextBlock;
            _mirrorCardBtn = page.FindName("mirrorCardBtn") as Border;
            _mirrorCardBtnText = page.FindName("mirrorCardBtnText") as TextBlock;
            _mirrorCardBtnArrow = page.FindName("mirrorCardBtnArrow") as TextBlock;
            if (_mirrorCard == null) return;

            _mirrorCard.MouseLeftButtonUp += delegate { OpenNodePanel(null); };
            _mirrorCard.MouseEnter += delegate { SetMirrorCardHover(true); };
            _mirrorCard.MouseLeave += delegate { SetMirrorCardHover(false); };
            RefreshMirrorCard();
        }

        private void SetMirrorCardHover(bool on)
        {
            if (_mirrorCardBtn != null)
            {
                _mirrorCardBtn.Background = Theme.Brush(on ? CAccentSoft : Theme.C(0xF7, 0xF9, 0xFC));
                _mirrorCardBtn.BorderBrush = Theme.Brush(on ? Theme.C(0xF0, 0xB9, 0xB3) : CLine);
            }
            if (_mirrorCardBtnText != null) _mirrorCardBtnText.Foreground = Theme.Brush(on ? CAccent : CFg);
            if (_mirrorCardBtnArrow != null) _mirrorCardBtnArrow.Foreground = Theme.Brush(on ? CAccent : CFaint);
        }

        // 紧凑卡片上的一行摘要：模式 + 当前节点 + 上次速度
        private void RefreshMirrorCard()
        {
            if (_mirrorCardModeText == null || _mirrorCardSub == null) return;
            string mode = _settings.MirrorMode;
            string manual = _settings.MirrorManual;
            bool fallback = _settings.MirrorFallback;

            string pill;
            string sub;
            if (mode == "manual")
            {
                pill = "手动";
                string p = (manual == "direct" || manual.Length == 0) ? "" : manual;
                AppUpdate.NodeStat s = AppUpdate.StatOf(p);
                sub = "优先用 " + AppUpdate.NodeLabel(p) + (fallback ? " · 失败自动回退" : " · 已锁定");
                if (s.Kbps > 0) sub += " · " + FmtSpeed(s.Kbps);
            }
            else
            {
                pill = "默认";
                sub = "优先 Gitee 官方 · 失败回退 GitHub 直连";
                AppUpdate.NodeStat gs = AppUpdate.StatOf(AppUpdate.GiteeNode);
                if (gs.Kbps > 0) sub += " · " + FmtSpeed(gs.Kbps);
            }
            _mirrorCardModeText.Text = pill;
            _mirrorCardSub.Text = sub;
        }

        // 弹出面板：模式 / 节点 / 回退开关 / 自定义验证 / 测速都在这里
        private void OpenNodePanel(string previewShot)
        {
            FrameworkElement panel = null;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("pages.NodePanel.xaml"))
                {
                    if (s == null) { MessageBox.Show("缺少页面资源：pages.NodePanel.xaml"); return; }
                    panel = (FrameworkElement)XamlReader.Load(s);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("下载节点面板打开失败：" + ex.Message);
                return;
            }

            var dlg = new Window();
            Theme.Track(dlg);
            dlg.Title = "下载节点";
            dlg.Width = 660; dlg.Height = 680;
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
            var shellBg = new LinearGradientBrush();
            shellBg.StartPoint = new Point(0, 0);
            shellBg.EndPoint = new Point(1, 1);
            shellBg.GradientStops.Add(new GradientStop(Theme.C(0xFB, 0xFF, 0xFF, 0xFF), 0));
            shellBg.GradientStops.Add(new GradientStop(Theme.C(0xEC, 0xFF, 0xFF, 0xFF), 1));
            shell.Background = shellBg;
            var shadow = new System.Windows.Media.Effects.DropShadowEffect();
            shadow.Color = Theme.C(0x1F, 0x33, 0x52);
            shadow.BlurRadius = 40; shadow.ShadowDepth = 12; shadow.Direction = 270; shadow.Opacity = 0.30;
            shell.Effect = shadow;
            shell.Child = panel;
            dlg.Content = shell;

            var head = panel.FindName("panelHead") as FrameworkElement;
            if (head != null)
                head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ButtonState == MouseButtonState.Pressed) { try { dlg.DragMove(); } catch { } }
                };
            var close = panel.FindName("btnPanelClose") as Border;
            if (close != null) close.MouseLeftButtonUp += delegate { dlg.Close(); };
            dlg.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; dlg.Close(); }
            };

            WireNodePanel(panel);
            dlg.Closed += delegate { RefreshMirrorCard(); };

            if (previewShot != null)
            {
                dlg.Show();
                var shotTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                shotTimer.Tick += delegate
                {
                    shotTimer.Stop();
                    try { Shots.Capture(dlg, previewShot); }
                    catch { }
                    try { dlg.Close(); }
                    catch { }
                    ForceClose();
                };
                shotTimer.Start();
                return;
            }
            if (_nodePanelNonModal)
            {
                // 自检用：非模态弹出，测试代码才能继续跑完并自己关掉它
                dlg.Show();
                return;
            }
            dlg.ShowDialog();
            RefreshMirrorCard();
        }

        public void DebugSetNodePanelNonModal(bool on)
        {
            _nodePanelNonModal = on;
        }

        public void PreviewNodePanel(string path, string mode)
        {
            // 预览截图：只在内存里换模式，绝不写用户的设置文件
            _previewNoSave = true;
            if (mode == "manual")
            {
                _settings.MirrorMode = "manual";
                if (string.IsNullOrEmpty(_settings.MirrorManual)) _settings.MirrorManual = AppUpdate.GiteeNode;
            }
            else
            {
                _settings.MirrorMode = "auto";
            }
            AppUpdate.MirrorMode = _settings.MirrorMode;
            AppUpdate.MirrorManual = _settings.MirrorManual;
            AppUpdate.MirrorCustom = "";
            // 先测完两个节点再开面板截图，列表里才是新鲜速度
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { AppUpdate.ProbeNodes(null); } catch { }
                _win.Dispatcher.BeginInvoke(new Action(delegate { OpenNodePanel(path); }));
            });
        }

        // 自检用：在当前页面上按名字找元素
        public UIElement DebugFind(string name)
        {
            if (_pageHost == null) return null;
            var fe = _pageHost.Content as FrameworkElement;
            return fe == null ? null : fe.FindName(name) as UIElement;
        }

        // 自检用：退出弹窗（非模态由调用方 Show），及关闭行为读写
        public Window DebugBuildExitDialog() { return BuildExitDialog(); }
        public string DebugCloseAction() { return _settings.CloseAction; }
        public void DebugSetCloseAction(string a, bool save)
        {
            _settings.CloseAction = a;
            if (save) _settings.Save();
        }
        public void DebugRaiseClose()
        {
            var close = Find<UIElement>("btnClose");
            if (close == null) return;
            var a = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left);
            a.RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent;
            close.RaiseEvent(a);
        }
        public bool DebugMainVisible() { return _win.IsVisible; }
        public void DebugShowMain() { ShowMainFromTray(); }

        // ================= 下载节点面板 =================
        // 模式与节点都是点一下即生效：写设置 → 同步给 AppUpdate → 重画列表。
        private void WireNodePanel(FrameworkElement page)
        {
            var segAuto = page.FindName("segAuto") as Border;
            var segManual = page.FindName("segManual") as Border;
            var tAuto = page.FindName("segAutoText") as TextBlock;
            var tManual = page.FindName("segManualText") as TextBlock;
            var badge = page.FindName("mirrorBadge") as Border;
            var badgeText = page.FindName("mirrorBadgeText") as TextBlock;
            var current = page.FindName("mirrorCurrent") as TextBlock;
            var currentSub = page.FindName("mirrorCurrentSub") as TextBlock;
            var probe = page.FindName("btnMirrorProbe") as Border;
            var probeText = page.FindName("btnMirrorProbeText") as TextBlock;
            var fallbackRow = page.FindName("mirrorFallbackRow") as Grid;
            var switchFallback = page.FindName("switchFallback") as Border;
            var thumbFallback = page.FindName("thumbFallback") as Ellipse;
            var list = page.FindName("mirrorList") as StackPanel;
            var reset = page.FindName("btnMirrorReset") as TextBlock;
            if (segAuto == null || list == null) return;

            string mode = _settings.MirrorMode;
            string manual = _settings.MirrorManual;
            bool fallback = _settings.MirrorFallback;
            bool probing = false;
            // 旧版本遗留的自定义/镜像手动值：统一收敛到新的两节点体系
            if (mode == "custom") mode = "auto";
            if (mode == "manual" && manual != "direct" && manual.Length > 0 && manual != AppUpdate.GiteeNode)
            { mode = "auto"; manual = ""; }

            Action redraw = null;
            Action buildList = null;
            Action<string> pick = null;
            Action apply = null;
            Action flash = null;

            flash = delegate
            {
                if (badge == null || badgeText == null) return;
                badgeText.Text = "已生效";
                badge.Visibility = Visibility.Visible;
                var t = new DispatcherTimer();
                t.Interval = TimeSpan.FromSeconds(2.2);
                t.Tick += delegate { t.Stop(); badge.Visibility = Visibility.Collapsed; };
                t.Start();
            };

            apply = delegate
            {
                _settings.MirrorMode = mode;
                _settings.MirrorManual = manual;
                _settings.MirrorCustom = "";
                _settings.MirrorFallback = fallback;
                AppUpdate.MirrorMode = mode;
                AppUpdate.MirrorManual = manual;
                AppUpdate.MirrorCustom = "";
                AppUpdate.Fallback = fallback;
                _settings.Save();
                if (redraw != null) redraw();
                if (flash != null) flash();
                RefreshMirrorCard();
            };

            pick = delegate(string prefix)
            {
                if (probing) return;
                mode = "manual";
                manual = prefix.Length == 0 ? "direct" : prefix;
                apply();
            };

            buildList = delegate
            {
                list.Children.Clear();
                string[] nodes = AppUpdate.NodeList();
                double best = 0;
                foreach (string n in nodes)
                {
                    double k = AppUpdate.StatOf(n).Kbps;
                    if (k > best) best = k;
                }

                string selected = null;
                if (mode == "manual") selected = (manual == "direct" || manual.Length == 0) ? "" : manual;

                var ordered = new List<string>();
                if (selected != null && Array.IndexOf(nodes, selected) >= 0) ordered.Add(selected);
                var rest = new List<string>(nodes);
                rest.Sort(delegate(string a, string b)
                {
                    return AppUpdate.StatOf(b).Kbps.CompareTo(AppUpdate.StatOf(a).Kbps);
                });
                foreach (string n in rest) if (!ordered.Contains(n)) ordered.Add(n);

                foreach (string n in ordered)
                {
                    AppUpdate.NodeStat st = AppUpdate.StatOf(n);
                    bool isFastest = best > 0 && st.Kbps >= best;
                    bool highlight = selected != null ? (n == selected) : (mode == "auto" ? n == AppUpdate.GiteeNode : isFastest);
                    string pill = selected != null ? (n == selected ? "已锁定" : null) : (mode == "auto" && n == AppUpdate.GiteeNode ? "默认" : (isFastest ? "最快" : null));
                    list.Children.Add(BuildNodeRow(n, st, best, highlight, pill, false, pick));
                }
            };

            redraw = delegate
            {
                SetSeg(segAuto, tAuto, mode == "auto");
                SetSeg(segManual, tManual, mode == "manual");
                if (fallbackRow != null) fallbackRow.Visibility = mode == "auto" ? Visibility.Collapsed : Visibility.Visible;
                if (switchFallback != null)
                {
                    switchFallback.Background = Theme.Brush(fallback ? CAccent : Theme.C(0xD9, 0xDD, 0xE2));
                    if (thumbFallback != null)
                    {
                        thumbFallback.HorizontalAlignment = fallback ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                        thumbFallback.Margin = fallback ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
                    }
                }

                string cur;
                string sub;
                if (mode == "auto")
                {
                    cur = "当前：默认 · 优先 Gitee 官方";
                    sub = "Gitee 失败时自动回退 GitHub 直连";
                    AppUpdate.NodeStat gs = AppUpdate.StatOf(AppUpdate.GiteeNode);
                    if (gs.Kbps > 0) sub += " · 上次实测 " + FmtSpeed(gs.Kbps);
                }
                else
                {
                    string p = (manual == "direct" || manual.Length == 0) ? "" : manual;
                    cur = "当前：手动 · 优先用 " + AppUpdate.NodeLabel(p);
                    AppUpdate.NodeStat s = AppUpdate.StatOf(p);
                    sub = fallback ? "失败自动回退另一个节点" : "已锁定，失败不换节点";
                    if (s.Kbps > 0) sub += " · 上次 " + FmtSpeed(s.Kbps) + " · " + FmtAgo(s.LastOkTicks);
                }
                if (current != null) current.Text = cur;
                if (currentSub != null) currentSub.Text = sub;

                if (buildList != null) buildList();
            };

            segAuto.MouseLeftButtonUp += delegate { if (probing) return; mode = "auto"; apply(); };
            segManual.MouseLeftButtonUp += delegate { if (probing) return; mode = "manual"; if (manual.Length == 0) manual = AppUpdate.GiteeNode; apply(); };
            if (switchFallback != null)
                switchFallback.MouseLeftButtonUp += delegate { fallback = !fallback; apply(); };
            if (reset != null)
                reset.MouseLeftButtonUp += delegate
                {
                    if (probing) return;
                    mode = "auto"; manual = ""; fallback = true;
                    AppUpdate.ClearSkips();
                    AppUpdate.ResetAutoOrder();
                    apply();
                };

            if (probe != null)
                probe.MouseLeftButtonUp += delegate
                {
                    if (probing) return;
                    probing = true;
                    if (probeText != null) probeText.Text = "测速中 0/0";
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            AppUpdate.ProbeNodes(delegate(int d, int t)
                            {
                                _win.Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    if (probing && probeText != null) probeText.Text = "测速中 " + d + "/" + t;
                                }));
                            });
                        }
                        catch { }
                        _win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            probing = false;
                            if (probeText != null) probeText.Text = "重新测速";
                            SaveMirrorStats();
                            redraw();
                            RefreshMirrorCard();
                        }));
                    });
                };

            redraw();
        }

        // 节点行：状态点 + 名称/副标题 + 速度条 + 速度 + 胶囊，点一下即用这个节点
        private Border BuildNodeRow(string prefix, AppUpdate.NodeStat st, double best, bool highlight, string pill, bool isCustom, Action<string> onPick)
        {
            bool skipped = st.SkipUntilTicks > DateTime.UtcNow.Ticks;
            bool ok = st.Kbps > 0 && !skipped;

            var row = new Border();
            row.CornerRadius = new CornerRadius(12);
            row.Padding = new Thickness(14, 10, 14, 10);
            row.Margin = new Thickness(0, 0, 0, 8);
            row.Cursor = Cursors.Hand;
            row.BorderThickness = new Thickness(1);
            row.Background = Theme.Brush(highlight ? CAccentSoft : Theme.C(0xFB, 0xFC, 0xFE));
            row.BorderBrush = Theme.Brush(highlight ? CAccent : Theme.C(0xE9, 0xED, 0xF2));

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new Ellipse();
            dot.Width = 8;
            dot.Height = 8;
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Fill = Theme.Brush(ok ? CGreen : (st.Kbps > 0 ? Theme.C(0xE0, 0xA0, 0x30) : Theme.C(0xC4, 0xC8, 0xCC)));
            Grid.SetColumn(dot, 0);
            grid.Children.Add(dot);

            var nameStack = new StackPanel();
            nameStack.VerticalAlignment = VerticalAlignment.Center;
            var nameRow = new StackPanel();
            nameRow.Orientation = Orientation.Horizontal;
            var name = new TextBlock();
            name.Text = AppUpdate.NodeLabel(prefix);
            name.FontSize = 13;
            name.FontWeight = FontWeights.SemiBold;
            name.Foreground = Theme.Brush(CFg);
            nameRow.Children.Add(name);
            if (isCustom)
            {
                var tag = new Border();
                tag.Background = Theme.Brush(CChip);
                tag.CornerRadius = new CornerRadius(7);
                tag.Padding = new Thickness(7, 1, 7, 1);
                tag.Margin = new Thickness(8, 0, 0, 0);
                tag.VerticalAlignment = VerticalAlignment.Center;
                var tagText = new TextBlock();
                tagText.Text = "自定义";
                tagText.FontSize = 10;
                tagText.Foreground = Theme.Brush(CMuted);
                tag.Child = tagText;
                nameRow.Children.Add(tag);
            }
            nameStack.Children.Add(nameRow);

            string subText;
            if (skipped)
            {
                double left = (new DateTime(st.SkipUntilTicks, DateTimeKind.Utc) - DateTime.UtcNow).TotalMinutes;
                subText = "已自动跳过 · " + Math.Max(1, Math.Round(left)) + " 分钟后恢复";
            }
            else if (st.Kbps > 0)
            {
                subText = st.LatencyMs > 0 ? st.LatencyMs + " ms" : "延迟未知";
                int total = st.Ok + st.Fail;
                if (total > 0) subText += " · 成功率 " + Math.Round(st.Ok * 100.0 / total) + "%";
                if (st.LastOkTicks > 0) subText += " · " + FmtAgo(st.LastOkTicks);
            }
            else if (st.LastOkTicks > 0) subText = "上次可用 " + FmtAgo(st.LastOkTicks) + "，本次不可用";
            else if (st.Fail > 0) subText = "上次测速失败，下载时会自动重试";
            else subText = "尚未测速";

            var sub = new TextBlock();
            sub.Text = subText;
            sub.FontSize = 11;
            sub.Foreground = Theme.Brush(CFaint);
            sub.Margin = new Thickness(0, 3, 0, 0);
            nameStack.Children.Add(sub);
            Grid.SetColumn(nameStack, 2);
            grid.Children.Add(nameStack);

            var barBg = new Border();
            barBg.Height = 6;
            barBg.CornerRadius = new CornerRadius(3);
            barBg.Background = Theme.Brush(Theme.C(0xE7, 0xEA, 0xEF));
            barBg.VerticalAlignment = VerticalAlignment.Center;
            barBg.Margin = new Thickness(0, 0, 12, 0);
            if (st.Kbps > 0 && best > 0)
            {
                var fill = new Border();
                fill.Height = 6;
                fill.CornerRadius = new CornerRadius(3);
                fill.HorizontalAlignment = HorizontalAlignment.Left;
                fill.Width = Math.Max(6, 108.0 * st.Kbps / best);
                fill.Background = Theme.Brush(skipped ? Theme.C(0xC4, 0xC8, 0xCC) : CAccent);
                barBg.Child = fill;
            }
            Grid.SetColumn(barBg, 3);
            grid.Children.Add(barBg);

            var right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.VerticalAlignment = VerticalAlignment.Center;
            if (!string.IsNullOrEmpty(pill))
            {
                var p = new Border();
                p.Background = Theme.Brush(highlight ? CAccent : CChip);
                p.CornerRadius = new CornerRadius(7);
                p.Padding = new Thickness(7, 1, 7, 1);
                p.Margin = new Thickness(0, 0, 8, 0);
                p.VerticalAlignment = VerticalAlignment.Center;
                var pt = new TextBlock();
                pt.Text = pill;
                pt.FontSize = 10;
                pt.Foreground = Theme.Brush(highlight ? Colors.White : CMuted);
                p.Child = pt;
                right.Children.Add(p);
            }
            var speed = new TextBlock();
            speed.Text = st.Kbps > 0 ? FmtSpeed(st.Kbps) : (skipped ? "暂不可用" : "不可用");
            speed.FontSize = 12;
            speed.FontWeight = FontWeights.SemiBold;
            speed.Foreground = Theme.Brush(ok ? CFg : CFaint);
            speed.MinWidth = 62;
            speed.TextAlignment = TextAlignment.Right;
            right.Children.Add(speed);
            Grid.SetColumn(right, 4);
            grid.Children.Add(right);

            row.Child = grid;
            row.MouseLeftButtonUp += delegate { if (onPick != null) onPick(prefix); };
            return row;
        }

        private void SetSeg(Border seg, TextBlock text, bool on)
        {
            if (seg == null) return;
            seg.Background = on ? Theme.Brush(CAccent) : Brushes.Transparent;
            if (text != null) text.Foreground = Theme.Brush(on ? Colors.White : CFg);
        }

        private static string FmtSpeed(double kbps)
        {
            if (kbps <= 0) return "不可用";
            if (kbps >= 1024) return (kbps / 1024).ToString("0.0") + " MB/s";
            return Math.Round(kbps) + " KB/s";
        }

        private static string FmtAgo(long utcTicks)
        {
            if (utcTicks <= 0) return "暂无记录";
            double min = (DateTime.UtcNow - new DateTime(utcTicks, DateTimeKind.Utc)).TotalMinutes;
            if (min < 1) return "刚刚";
            if (min < 60) return Math.Round(min) + " 分钟前";
            double h = min / 60;
            if (h < 24) return Math.Round(h) + " 小时前";
            return Math.Round(h / 24) + " 天前";
        }

        // 节点健康度写回设置文件（只在 UI 线程调用，避免与其它保存打架）
        private void SaveMirrorStats()
        {
            if (_previewNoSave) return;
            _settings.MirrorStats = AppUpdate.StatsLines();
            _settings.Save();
        }


        public void ForceClose()
        {
            _reallyExit = true;
            DisposeTray();
            _win.Close();
        }

        private IEnumerable<FxEffect> AllEffects()
        {
            foreach (FxEffect fx in _effects) yield return fx;
            foreach (FxEffect fx in _micEffects) yield return fx;
        }

        private void ApplyWindowIcon()
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                using (System.Drawing.Icon ico = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                {
                    if (ico != null)
                    {
                        _win.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                            ico.Handle, Int32Rect.Empty,
                            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                    }
                }
            }
            catch { }
        }

        private void ShowAboutVersion()
        {
            string ver = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            MessageBox.Show("竹林鸟朱雀 Hub 版本 " + ver + "。\n\n"
                + "原生 WPF 单进程重构版，音效参数直接写入 C-Media 驱动的 APO 属性存储。\n"
                + "项目地址：" + AppUpdate.RepoUrl,
                "竹林鸟朱雀 Hub", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ================= 在线更新 =================
        private bool _updateBusy;
        private readonly object _updLock = new object();
        private AppUpdate.Release _updLatest;   // 发现的更高版本
        private int _updPct = -1;               // -1 未下载 / 0..99 下载中 / 100 已就绪
        private double _updKbps;                // 实时下载速度（KB/s）
        private string _updFile;
        private string _updError;
        private string _updCheckedText;         // 手动检查后的静态提示
        private string _updChannel;             // 当前正在用的下载节点
        private DispatcherTimer _updUiTimer;    // 仅在下载进行中脉冲刷新，空闲时不轮询

        private bool IsUpdateDownloading()
        {
            lock (_updLock) { return _updPct >= 0 && _updPct < 100; }
        }

        private void EnsureUpdateUiPulse()
        {
            if (!IsUpdateDownloading() || !_win.IsVisible) { StopUpdateUiPulse(); return; }
            if (_updUiTimer == null)
            {
                _updUiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _updUiTimer.Tick += delegate
                {
                    RefreshUpdateUi();
                    if (!IsUpdateDownloading()) StopUpdateUiPulse();
                };
            }
            if (!_updUiTimer.IsEnabled) _updUiTimer.Start();
        }

        private void StopUpdateUiPulse()
        {
            if (_updUiTimer != null && _updUiTimer.IsEnabled) _updUiTimer.Stop();
        }

        // 启动后自动检查一次（静默，失败不打扰）
        private void StartUpdateWatch()
        {
            var once = new DispatcherTimer();
            once.Interval = TimeSpan.FromSeconds(4);
            once.Tick += delegate { once.Stop(); AutoCheckUpdate(); };
            once.Start();

            // 启动后拉一次反馈未读，给侧栏红点
            var fbOnce = new DispatcherTimer();
            fbOnce.Interval = TimeSpan.FromSeconds(9);
            fbOnce.Tick += delegate { fbOnce.Stop(); RefreshFbDot(); };
            fbOnce.Start();
        }

        private bool _autoPopupShown = false;
        private void AutoCheckUpdate()
        {
            lock (_updLock) { if (_updPct >= 0) return; }
            var t = new Thread(new ThreadStart(delegate
            {
                AppUpdate.Release r = null;
                try { r = AppUpdate.Fetch(); } catch { return; }
                _win.Dispatcher.BeginInvoke(new Action(delegate { OnAutoCheckDone(r); }));
            }));
            t.IsBackground = true;
            t.Start();
        }

        // 自动检查：发现新版本才弹窗通知；已是最新或检查失败完全静默
        // （「已是最新版本」小窗只在手动检查时出现）
        private void OnAutoCheckDone(AppUpdate.Release r)
        {
            if (r == null || r.Version == null) return;
            Version cur = Assembly.GetExecutingAssembly().GetName().Version;
            if (r.Version <= cur) return;
            lock (_updLock)
            {
                if (_updPct >= 0) return;
                _updLatest = r;
                _updCheckedText = null;
            }
            RefreshUpdateUi();
            if (_autoPopupShown) return;
            _autoPopupShown = true;
            ShowUpdateDialog(r);
        }

        private void CheckUpdateAsync()
        {
            // 已下好在等安装：直接装
            int pct;
            string file;
            lock (_updLock) { pct = _updPct; file = _updFile; }
            if (pct >= 100 && file != null) { LaunchInstaller(file); return; }
            if (pct >= 0) return;   // 正在后台下载，按钮交给定时刷新

            if (_updateBusy) return;
            _updateBusy = true;
            var t = new Thread(new ThreadStart(delegate
            {
                AppUpdate.Release r = null;
                string err = null;
                try { r = AppUpdate.Fetch(); }
                catch (Exception ex) { err = ex.Message; }
                _win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _updateBusy = false;
                    OnUpdateChecked(r, err);
                }));
            }));
            t.IsBackground = true;
            t.Start();
        }

        private void OnUpdateChecked(AppUpdate.Release r, string err)
        {
            if (err != null)
            {
                string hint = "直连与回退通道都没能取到版本信息。";
                if (err.IndexOf("403", StringComparison.Ordinal) >= 0)
                    hint = "GitHub 接口返回 403（匿名访问每小时 60 次，已用尽）。换个网络或过一小时再试。";
                ShowUpdateInfoDialog(false, "检查更新失败", null, hint, err, true);
                return;
            }
            Version cur = Assembly.GetExecutingAssembly().GetName().Version;
            if (r == null || r.Version == null)
            {
                ShowUpdateInfoDialog(false, "检查更新失败", null,
                    "没有从更新通道获取到可用的版本信息。", null, true);
                return;
            }
            if (r.Version <= cur)
            {
                lock (_updLock) { _updCheckedText = "已是最新版本 v" + cur.ToString(3); }
                RefreshUpdateUi();
                ShowUpdateInfoDialog(true, "已是最新版本", "v" + cur.ToString(3),
                    "检查于 " + DateTime.Now.ToString("HH:mm") + " · 通道 " + (string.IsNullOrEmpty(r.Source) ? "GitHub" : r.Source),
                    null, true);
                return;
            }
            lock (_updLock) { _updLatest = r; _updCheckedText = null; }
            RefreshUpdateUi();
            ShowUpdateDialog(r);
        }

        // 后台静默下载：关掉弹窗也继续，进度显示在顶栏与设置页
        private void StartBackgroundDownload(AppUpdate.Release r)
        {
            lock (_updLock)
            {
                if (_updPct >= 0) return;
                _updPct = 0; _updFile = null; _updError = null; _updLatest = r; _updKbps = 0;
                _updChannel = null;
            }
            RefreshUpdateUi();
            EnsureUpdateUiPulse();
            // 每换一个下载节点都记下来，顶栏与设置页据此显示"正在用哪个节点"
            AppUpdate.ChannelChanged = delegate(string label)
            {
                lock (_updLock) { _updChannel = label; }
            };
            var t = new Thread(new ThreadStart(delegate
            {
                try
                {
                    string f = AppUpdate.Download(r, delegate(int p, double kbps)
                    {
                        lock (_updLock)
                        {
                            if (p > _updPct) _updPct = p;
                            if (kbps > 0) _updKbps = kbps;
                        }
                    });
                    lock (_updLock) { _updFile = f; _updPct = 100; _updKbps = 0; }
                }
                catch (Exception ex)
                {
                    lock (_updLock) { _updPct = -1; _updKbps = 0; _updError = ex.Message; }
                }
                finally
                {
                    AppUpdate.ChannelChanged = null;
                }
            }));
            t.IsBackground = true;
            t.Start();
        }

        private void LaunchInstaller(string file)
        {
            try
            {
                Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动安装程序失败：" + ex.Message, "安装更新",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(900);
            timer.Tick += delegate { timer.Stop(); ForceClose(); };
            timer.Start();
        }

        private void OnUpdatePillClick()
        {
            int pct; string file; AppUpdate.Release r;
            lock (_updLock) { pct = _updPct; file = _updFile; r = _updLatest; }
            if (pct >= 100 && file != null) { LaunchInstaller(file); return; }
            if (pct >= 0) return;
            if (r != null) { ShowUpdateDialog(r); return; }
        }

        // 500ms 刷新一次顶栏与设置页状态（由 UI 线程调用）
        private void RefreshUpdateUi()
        {
            if (_pillUpdate == null) return;
            int pct; AppUpdate.Release r; string err; string staticText; double kbps; string channel;
            lock (_updLock) { pct = _updPct; r = _updLatest; err = _updError; staticText = _updCheckedText; kbps = _updKbps; channel = _updChannel; }

            string ver = r != null && r.Version != null ? r.Version.ToString(3) : null;
            string pill = null;
            string tip = null;
            string btn = "检查更新";

            if (pct >= 100)
            {
                pill = "安装 v" + ver;
                tip = "v" + ver + " 已下载完成，点这里立即安装";
                btn = "安装更新";
            }
            else if (pct >= 0)
            {
                string spd = kbps >= 1 ? (kbps >= 1024 ? (kbps / 1024).ToString("0.0") + " MB/s" : Math.Round(kbps) + " KB/s") : "连接中";
                pill = "下载 " + pct + "%";
                tip = "正在后台下载 v" + ver + "（" + pct + "% · " + spd
                      + (string.IsNullOrEmpty(channel) ? "" : " · 节点 " + channel) + "），关掉窗口也会继续";
                btn = "下载中 " + pct + "%";
            }
            else if (r != null)
            {
                pill = "可更新 v" + ver;
                tip = "发现新版本 v" + ver + "，点击更新";
                btn = "更新到 v" + ver;
            }
            else if (err != null)
            {
                tip = "上次下载失败：" + err;
            }
            else if (staticText != null)
            {
                tip = staticText;
            }

            if (pill == null) _pillUpdate.Visibility = Visibility.Collapsed;
            else { _txtUpdate.Text = pill; _pillUpdate.Visibility = Visibility.Visible; }

            var btnText = _btnCheckUpdateText;
            if (btnText != null) btnText.Text = btn;
            if (_setUpdateTip != null)
            {
                _setUpdateTip.Text = tip == null ? "" : tip;
                _setUpdateTip.Visibility = tip == null ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private static string TrimNotes(string s)
        {
            if (s == null) return "";
            s = s.Replace("\r", "");
            var lines = s.Split('\n');
            var sb = new System.Text.StringBuilder();
            foreach (string raw in lines)
            {
                string t = raw.Trim();
                if (t.Length == 0) { continue; }
                t = t.Replace("**", "");
                while (t.StartsWith("#")) t = t.Substring(1).Trim();
                if (t.StartsWith("- ") || t.StartsWith("* ")) t = "· " + t.Substring(2);
                if (t.Length == 0) continue;
                sb.AppendLine(t);
            }
            s = sb.ToString().Trim();
            if (s.Length > 700) s = s.Substring(0, 700) + "…";
            return s;
        }

        // 通用文字输入弹窗（重命名曲线等），取消返回 null
        private string PromptText(string title, string sub, string value)
        {
            string result = null;

            var dlg = new Window();
            Theme.Track(dlg);
            dlg.WindowStyle = WindowStyle.None;
            dlg.AllowsTransparency = true;
            dlg.Background = Brushes.Transparent;
            dlg.ShowInTaskbar = false;
            dlg.ResizeMode = ResizeMode.NoResize;
            dlg.SizeToContent = SizeToContent.WidthAndHeight;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            dlg.Opacity = 0;
            if (_win.IsVisible) dlg.Owner = _win;

            var card = new Border();
            card.Width = 400;
            card.Margin = new Thickness(18);
            card.Background = Theme.CardBrush;
            card.CornerRadius = new CornerRadius(16);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = Theme.Brush(Theme.C(0xEC, 0xEE, 0xF1));
            card.Padding = new Thickness(22, 20, 22, 16);

            var shadow = new System.Windows.Media.Effects.DropShadowEffect();
            shadow.BlurRadius = 30;
            shadow.ShadowDepth = 10;
            shadow.Direction = 270;
            shadow.Opacity = 0.24;
            shadow.Color = Colors.Black;

            var sp = new StackPanel();

            var t = new TextBlock();
            t.Text = title;
            t.FontSize = 15.5;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Theme.Brush(CFg);
            sp.Children.Add(t);

            var s = new TextBlock();
            s.Text = sub;
            s.FontSize = 11;
            s.Foreground = Theme.Brush(CFaint);
            s.Margin = new Thickness(0, 6, 0, 12);
            sp.Children.Add(s);

            var box = new Border();
            box.Background = Theme.Brush(CChip);
            box.CornerRadius = new CornerRadius(9);
            box.Padding = new Thickness(10, 0, 10, 0);
            box.Height = 38;
            var input = new TextBox();
            input.FocusVisualStyle = null;
            input.Text = value ?? "";
            input.BorderThickness = new Thickness(0);
            input.Background = Brushes.Transparent;
            input.FontSize = 12.5;
            input.Foreground = Theme.Brush(CFg);
            input.VerticalContentAlignment = VerticalAlignment.Center;
            box.Child = input;
            sp.Children.Add(box);

            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Right;
            row.Margin = new Thickness(0, 16, 0, 0);

            Border cancel = DialogButton("取消", false);
            cancel.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(cancel);

            Border okBtn = DialogButton("确定", true);
            row.Children.Add(okBtn);

            sp.Children.Add(row);
            card.Child = sp;
            AttachCard(dlg, card, shadow);

            cancel.MouseLeftButtonUp += delegate { dlg.Close(); };
            okBtn.MouseLeftButtonUp += delegate { result = input.Text; dlg.Close(); };
            input.KeyDown += delegate(object s2, KeyEventArgs e2)
            {
                if (e2.Key == Key.Enter) { result = input.Text; dlg.Close(); }
                else if (e2.Key == Key.Escape) dlg.Close();
            };

            dlg.Loaded += delegate { dlg.Opacity = 1; SnapToPixels(dlg); input.Focus(); input.SelectAll(); };
            dlg.ShowDialog();
            return result;
        }
        // ---------- 更新弹窗共用玻璃壳 ----------
        private Window GlassWindow()
        {
            var dlg = new Window();
            Theme.Track(dlg);
            dlg.WindowStyle = WindowStyle.None;
            dlg.AllowsTransparency = true;
            dlg.Background = Brushes.Transparent;
            dlg.ShowInTaskbar = false;
            dlg.ResizeMode = ResizeMode.NoResize;
            dlg.SizeToContent = SizeToContent.WidthAndHeight;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            dlg.Opacity = 0;
            if (_win.IsVisible) dlg.Owner = _win;
            InstallNoFocusVisual(dlg);
            return dlg;
        }
        private static Border GlassCard(double width)
        {
            var card = new Border();
            card.Width = width;
            card.Margin = new Thickness(20);
            card.CornerRadius = new CornerRadius(16);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = Theme.Brush(CLine);
            var bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0, 0);
            bg.EndPoint = new Point(1, 1);
            bg.GradientStops.Add(new GradientStop(Theme.C(0xFB, 0xFF, 0xFF, 0xFF), 0));
            bg.GradientStops.Add(new GradientStop(Theme.C(0xEC, 0xFF, 0xFF, 0xFF), 1));
            card.Background = bg;
            card.Padding = new Thickness(24, 22, 24, 18);
            return card;
        }
        private static System.Windows.Media.Effects.DropShadowEffect GlassShadow()
        {
            var s = new System.Windows.Media.Effects.DropShadowEffect();
            s.Color = Theme.C(0x1F, 0x33, 0x52);
            s.BlurRadius = 40; s.ShadowDepth = 12; s.Direction = 270; s.Opacity = 0.30;
            return s;
        }
        private static Border VersionChip(string text, bool hot)
        {
            var b = new Border();
            b.CornerRadius = new CornerRadius(8);
            b.Padding = new Thickness(9, 3, 9, 3);
            b.Background = Theme.Brush(hot ? CAccentSoft : CChip);
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 11;
            t.FontWeight = hot ? FontWeights.SemiBold : FontWeights.Normal;
            t.Foreground = Theme.Brush(hot ? CAccent : CMuted);
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            return b;
        }
        private static Border CapsuleButton(string glyph, string text, bool primary)
        {
            Color fg = primary ? Colors.White : CFg;
            var b = new Border();
            b.CornerRadius = new CornerRadius(12);
            b.Padding = new Thickness(22, 11, 22, 11);
            b.Background = Theme.Brush(primary ? CAccent : Theme.CardColor);
            if (!primary)
            {
                b.BorderThickness = new Thickness(1);
                b.BorderBrush = Theme.Brush(CLine);
            }
            b.Cursor = Cursors.Hand;
            b.HorizontalAlignment = HorizontalAlignment.Center;
            var sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            if (glyph != null)
            {
                var g = new TextBlock();
                g.Text = glyph;
                g.FontFamily = new FontFamily("Segoe MDL2 Assets");
                g.FontSize = 12;
                g.Foreground = Theme.Brush(fg);
                g.VerticalAlignment = VerticalAlignment.Center;
                g.Margin = new Thickness(0, 0, 8, 0);
                sp.Children.Add(g);
            }
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 12.5;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Theme.Brush(fg);
            t.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(t);
            b.Child = sp;
            b.MouseEnter += delegate { b.Background = Theme.Brush(primary ? Theme.C(0xAF, 0x32, 0x26) : CChip); };
            b.MouseLeave += delegate { b.Background = Theme.Brush(primary ? CAccent : Theme.CardColor); };
            return b;
        }

        // 已是最新 / 检查失败：玻璃信息小窗（替代原生 MessageBox）
        private void ShowUpdateInfoDialog(bool ok, string title, string chip, string sub, string detail, bool recheck)
        {
            var dlg = GlassWindow();
            var card = GlassCard(400);
            var sp = new StackPanel();
            var badge = new Border();
            badge.Width = 46; badge.Height = 46;
            badge.CornerRadius = new CornerRadius(14);
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            badge.Background = Theme.Brush(ok ? Theme.C(0xE6, 0xF5, 0xEE) : CAccentSoft);
            var bi = new TextBlock();
            bi.Text = ok ? "\uE73E" : "\uE7BA";
            bi.FontFamily = new FontFamily("Segoe MDL2 Assets");
            bi.FontSize = 18;
            bi.HorizontalAlignment = HorizontalAlignment.Center;
            bi.VerticalAlignment = VerticalAlignment.Center;
            bi.Foreground = Theme.Brush(ok ? Theme.C(0x2E, 0x9E, 0x6E) : CAccent);
            badge.Child = bi;
            sp.Children.Add(badge);
            var tt = new TextBlock();
            tt.Text = title;
            tt.FontSize = 16;
            tt.FontWeight = FontWeights.SemiBold;
            tt.HorizontalAlignment = HorizontalAlignment.Center;
            tt.Margin = new Thickness(0, 12, 0, 0);
            tt.Foreground = Theme.Brush(CFg);
            sp.Children.Add(tt);
            if (!string.IsNullOrEmpty(chip))
            {
                var row = new StackPanel();
                row.Orientation = Orientation.Horizontal;
                row.HorizontalAlignment = HorizontalAlignment.Center;
                row.Margin = new Thickness(0, 10, 0, 0);
                var vc = VersionChip(chip, false);
                if (ok)
                {
                    vc.Background = Theme.Brush(Theme.C(0xE6, 0xF5, 0xEE));
                    var vt = (TextBlock)vc.Child;
                    vt.Foreground = Theme.Brush(Theme.C(0x2E, 0x9E, 0x6E));
                    vt.FontWeight = FontWeights.SemiBold;
                }
                row.Children.Add(vc);
                sp.Children.Add(row);
            }
            if (!string.IsNullOrEmpty(sub))
            {
                var st = new TextBlock();
                st.Text = sub;
                st.FontSize = 11;
                st.Foreground = Theme.Brush(CFaint);
                st.TextWrapping = TextWrapping.Wrap;
                st.HorizontalAlignment = HorizontalAlignment.Center;
                st.TextAlignment = TextAlignment.Center;
                st.Margin = new Thickness(0, 8, 0, 0);
                sp.Children.Add(st);
            }
            if (!string.IsNullOrEmpty(detail))
            {
                var box = new Border();
                box.CornerRadius = new CornerRadius(12);
                box.Background = Theme.Brush(CChip);
                box.Padding = new Thickness(14, 10, 14, 10);
                box.Margin = new Thickness(0, 14, 0, 0);
                var dt = new TextBlock();
                dt.Text = detail;
                dt.FontSize = 11;
                dt.TextWrapping = TextWrapping.Wrap;
                dt.Foreground = Theme.Brush(CMuted);
                var sv = new ScrollViewer();
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                sv.MaxHeight = 140;
                sv.Content = dt;
                box.Child = sv;
                sp.Children.Add(box);
            }
            var btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Center;
            btns.Margin = new Thickness(0, 18, 0, 0);
            var bOk = CapsuleButton(null, "知道了", true);
            bOk.MouseLeftButtonUp += delegate { dlg.Close(); };
            btns.Children.Add(bOk);
            if (recheck)
            {
                var bRe = CapsuleButton("\uE72C", "重新检查", false);
                bRe.Margin = new Thickness(10, 0, 0, 0);
                bRe.MouseLeftButtonUp += delegate { dlg.Close(); CheckUpdateAsync(); };
                btns.Children.Add(bRe);
            }
            sp.Children.Add(btns);
            card.Child = sp;
            AttachCard(dlg, card, GlassShadow());
            dlg.Show();
            SnapToPixels(dlg);
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
            fade.Completed += delegate
            {
                dlg.BeginAnimation(Window.OpacityProperty, null);
                dlg.Opacity = 1;
            };
            dlg.BeginAnimation(Window.OpacityProperty, fade);
        }

        private void ShowUpdateDialog(AppUpdate.Release r)
        {
            Version cur = Assembly.GetExecutingAssembly().GetName().Version;
            var dlg = GlassWindow();
            var card = GlassCard(480);
            var sp = new StackPanel();

            // 头部：图标徽标 + 标题 + 版本胶囊（当前 → 最新）+ 来源/大小/时间
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var badge = new Border();
            badge.Width = 40; badge.Height = 40;
            badge.CornerRadius = new CornerRadius(12);
            badge.Background = Theme.Brush(CAccentSoft);
            badge.VerticalAlignment = VerticalAlignment.Top;
            var bi = new TextBlock();
            bi.Text = "\uE896";
            bi.FontFamily = new FontFamily("Segoe MDL2 Assets");
            bi.FontSize = 16;
            bi.HorizontalAlignment = HorizontalAlignment.Center;
            bi.VerticalAlignment = VerticalAlignment.Center;
            bi.Foreground = Theme.Brush(CAccent);
            badge.Child = bi;
            Grid.SetColumn(badge, 0);
            head.Children.Add(badge);
            var hs = new StackPanel();
            hs.Margin = new Thickness(12, 0, 0, 0);
            var title = new TextBlock();
            title.Text = "发现新版本";
            title.FontSize = 16;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = Theme.Brush(CFg);
            hs.Children.Add(title);
            var chips = new StackPanel();
            chips.Orientation = Orientation.Horizontal;
            chips.Margin = new Thickness(0, 8, 0, 0);
            chips.Children.Add(VersionChip("当前 v" + cur.ToString(3), false));
            var ar = new TextBlock();
            ar.Text = "→";
            ar.FontSize = 11;
            ar.Margin = new Thickness(6, 0, 6, 0);
            ar.VerticalAlignment = VerticalAlignment.Center;
            ar.Foreground = Theme.Brush(CFaint);
            chips.Children.Add(ar);
            chips.Children.Add(VersionChip("v" + r.Version.ToString(3), true));
            hs.Children.Add(chips);
            var meta = new TextBlock();
            meta.Text = "来源 " + (string.IsNullOrEmpty(r.Source) ? "GitHub" : r.Source)
                + " · " + (r.Size > 0 ? (r.Size / 1048576.0).ToString("0.00") + " MB" : "大小未知")
                + " · 检查于 " + DateTime.Now.ToString("HH:mm");
            meta.FontSize = 11;
            meta.Foreground = Theme.Brush(CFaint);
            meta.Margin = new Thickness(0, 8, 0, 0);
            hs.Children.Add(meta);
            Grid.SetColumn(hs, 1);
            head.Children.Add(hs);
            head.Margin = new Thickness(0, 0, 0, 14);
            sp.Children.Add(head);

            string notes = TrimNotes(r.Notes);
            if (notes.Length > 0)
            {
                var box = new Border();
                box.Background = Theme.Brush(CChip);
                box.CornerRadius = new CornerRadius(12);
                box.Padding = new Thickness(14, 12, 14, 12);
                box.Margin = new Thickness(0, 0, 0, 16);
                var nt = new TextBlock();
                nt.Text = notes;
                nt.FontSize = 11.5;
                nt.LineHeight = 19;
                nt.Foreground = Theme.Brush(Theme.C(0x5B, 0x63, 0x6B));
                nt.TextWrapping = TextWrapping.Wrap;
                var scroll = new ScrollViewer();
                scroll.MaxHeight = 210;
                scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                scroll.Content = nt;
                box.Child = scroll;
                sp.Children.Add(box);
            }

            var status = new TextBlock();
            status.Text = "";
            status.FontSize = 11;
            status.Foreground = Theme.Brush(CAccent);
            status.Margin = new Thickness(2, 0, 0, 10);
            status.Visibility = Visibility.Collapsed;
            sp.Children.Add(status);

            // 下载进度区：圆角进度轨 + 填充条，实时百分比与速度
            var progPanel = new StackPanel();
            progPanel.Visibility = Visibility.Collapsed;
            progPanel.Margin = new Thickness(0, 0, 0, 12);
            var progText = new TextBlock();
            progText.Text = "准备下载…";
            progText.FontSize = 11.5;
            progText.Foreground = Theme.Brush(Theme.C(0x5B, 0x63, 0x6B));
            progText.Margin = new Thickness(2, 0, 0, 8);
            progPanel.Children.Add(progText);
            var track = new Border();
            track.Height = 8;
            track.CornerRadius = new CornerRadius(4);
            track.Background = Theme.Brush(Theme.C(0xEC, 0xEE, 0xF1));
            var fill = new Border();
            fill.Height = 8;
            fill.Width = 0;
            fill.CornerRadius = new CornerRadius(4);
            fill.HorizontalAlignment = HorizontalAlignment.Left;
            fill.Background = Theme.Brush(CAccent);
            track.Child = fill;
            progPanel.Children.Add(track);
            sp.Children.Add(progPanel);

            Border bNow = CapsuleButton("\uE896", "下载并安装", true);
            bNow.HorizontalAlignment = HorizontalAlignment.Stretch;
            sp.Children.Add(bNow);

            Border bInstall = CapsuleButton("\uE7B8", "立即安装", true);
            bInstall.HorizontalAlignment = HorizontalAlignment.Stretch;
            bInstall.Visibility = Visibility.Collapsed;
            sp.Children.Add(bInstall);

            var later = new TextBlock();
            later.Text = "稍后再说";
            later.FontSize = 11.5;
            later.Foreground = Theme.Brush(CFaint);
            later.HorizontalAlignment = HorizontalAlignment.Center;
            later.Margin = new Thickness(0, 12, 0, 4);
            later.Cursor = Cursors.Hand;
            later.MouseLeftButtonUp += delegate { dlg.Close(); };
            sp.Children.Add(later);

            card.Child = sp;
            AttachCard(dlg, card, GlassShadow());
            dlg.Show();
            SnapToPixels(dlg);
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
            fade.Completed += delegate
            {
                dlg.BeginAnimation(Window.OpacityProperty, null);
                dlg.Opacity = 1;
            };
            dlg.BeginAnimation(Window.OpacityProperty, fade);

            var poll = new DispatcherTimer();
            poll.Interval = TimeSpan.FromMilliseconds(300);
            bool started = false;
            poll.Tick += delegate
            {
                int pct; double kbps; string file; string err; string channel;
                lock (_updLock) { pct = _updPct; kbps = _updKbps; file = _updFile; err = _updError; channel = _updChannel; }
                if (pct >= 100 && file != null)
                {
                    poll.Stop();
                    progPanel.Visibility = Visibility.Collapsed;
                    bNow.Visibility = Visibility.Collapsed;
                    bInstall.Visibility = Visibility.Visible;
                    later.Text = "关闭弹窗，稍后从顶栏安装";
                    return;
                }
                if (pct < 0 && err != null && started)
                {
                    poll.Stop();
                    track.Visibility = Visibility.Collapsed;
                    progText.Text = "下载失败：" + err;
                    progText.Foreground = Theme.Brush(CAccent);
                    bNow.Visibility = Visibility.Visible;
                    return;
                }
                if (pct >= 0)
                {
                    string spd = kbps >= 1 ? (kbps >= 1024 ? (kbps / 1024).ToString("0.0") + " MB/s" : Math.Round(kbps) + " KB/s") : "连接中";
                    progText.Text = "正在下载 v" + r.Version.ToString(3) + " … " + pct + "% · " + spd
                                     + (string.IsNullOrEmpty(channel) ? "" : " · 节点 " + channel);
                    if (track.ActualWidth > 0) fill.Width = track.ActualWidth * pct / 100.0;
                }
            };
            dlg.Closed += delegate { poll.Stop(); };

            bNow.MouseLeftButtonUp += delegate
            {
                if (string.IsNullOrEmpty(r.ExeUrl) && string.IsNullOrEmpty(r.ExeAssetId))
                {
                    try { Process.Start(r.PageUrl != null ? r.PageUrl : AppUpdate.RepoUrl + "/releases"); } catch { }
                    dlg.Close();
                    return;
                }
                started = true;
                bNow.Visibility = Visibility.Collapsed;
                progPanel.Visibility = Visibility.Visible;
                track.Visibility = Visibility.Visible;
                progText.Foreground = Theme.Brush(Theme.C(0x5B, 0x63, 0x6B));
                progText.Text = "正在选择下载节点…";
                StartBackgroundDownload(r);
                poll.Start();
            };

            bInstall.MouseLeftButtonUp += delegate
            {
                string file;
                lock (_updLock) { file = _updFile; }
                if (file != null) LaunchInstaller(file);
            };
        }

        // 自检：自动检查 -> 后台下载 -> 完成后截图
        public void PreviewBackgroundUpdate(string path)
        {
            var wait = new DispatcherTimer();
            wait.Interval = TimeSpan.FromSeconds(8);
            wait.Tick += delegate
            {
                wait.Stop();
                AppUpdate.Release r;
                lock (_updLock) { r = _updLatest; }
                if (r != null) StartBackgroundDownload(r);

                var poll = new DispatcherTimer();
                poll.Interval = TimeSpan.FromMilliseconds(500);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                poll.Tick += delegate
                {
                    int pct;
                    lock (_updLock) { pct = _updPct; }
                    if (pct >= 100 || sw.ElapsedMilliseconds > 180000)
                    {
                        poll.Stop();
                        try { Shots.Capture((FrameworkElement)_win.Content, path); }
                        catch { }
                        ForceClose();
                    }
                };
                poll.Start();
            };
            wait.Start();
        }

        public void PreviewAfterUpdateCheck(string path)
        {
            var t = new DispatcherTimer();
            t.Interval = TimeSpan.FromSeconds(9);
            t.Tick += delegate
            {
                t.Stop();
                try { Shots.Capture((FrameworkElement)_win.Content, path); }
                catch { }
                ForceClose();
            };
            t.Start();
        }

        // 自检：用假的新版本 Release 走真实弹窗路径（不下载不安装）
        private AppUpdate.Release MakeFakeRelease(bool newer)
        {
            Version cur = Assembly.GetExecutingAssembly().GetName().Version;
            var r = new AppUpdate.Release();
            r.Version = newer ? new Version(cur.Major, cur.Minor, cur.Build + 1) : cur;
            r.Tag = "v" + r.Version.ToString(3);
            r.Source = "Gitee";
            r.Size = 2592241;
            r.Notes = "更新内容：\n- 概览卡片拖拽与导入体验优化\n- 游戏自动均衡支持按进程单独设置防抖时长\n- 修复若干已知问题，提升稳定性";
            r.PageUrl = AppUpdate.GiteeRepoUrl + "/releases/tag/" + r.Tag;
            r.GiteeExeUrl = AppUpdate.GiteeRepoUrl + "/releases/download/" + r.Tag + "/ZhubHub-Setup.exe";
            r.ExeUrl = AppUpdate.RepoUrl + "/releases/download/" + r.Tag + "/ZhubHub-Setup.exe";
            return r;
        }
        public void DebugShowUpdateFake()
        {
            ShowUpdateDialog(MakeFakeRelease(true));
        }
        // 自检：自动检查路径——有新版本应弹窗
        public void DebugAutoNew()
        {
            OnAutoCheckDone(MakeFakeRelease(true));
        }
        // 自检：自动检查路径——已是最新应静默无弹窗
        public void DebugAutoUpToDate()
        {
            OnAutoCheckDone(MakeFakeRelease(false));
        }

        // 自检：走真实的「已是最新 / 检查失败」提示路径
        public void DebugShowUpToDate()
        {
            Version cur = Assembly.GetExecutingAssembly().GetName().Version;
            var r = new AppUpdate.Release();
            r.Tag = "v" + cur.ToString(3);
            r.Version = cur;
            r.Source = "Gitee";
            OnUpdateChecked(r, null);
        }

        private void SetBackdropBlur(bool on)
        {
            try
            {
                var root = _win.Content as UIElement;
                if (root == null) return;
                if (on)
                {
                    var blur = new System.Windows.Media.Effects.BlurEffect();
                    blur.Radius = 16;
                    blur.KernelType = System.Windows.Media.Effects.KernelType.Gaussian;
                    blur.RenderingBias = System.Windows.Media.Effects.RenderingBias.Quality;
                    root.Effect = blur;
                }
                else
                {
                    root.Effect = null;
                }
            }
            catch { }
        }

        // 紧凑的单行按钮，用于输入类弹窗（取消 / 确定），区别于大号双行选项卡 DialogOption。
        private static Border DialogButton(string text, bool primary)
        {
            Color fg = primary ? Colors.White : CFg;

            var b = new Border();
            b.CornerRadius = new CornerRadius(9);
            b.Padding = new Thickness(20, 8, 20, 8);
            b.MinWidth = 84;
            b.Background = Theme.Brush(primary ? CAccent : Theme.CardColor);
            b.BorderThickness = new Thickness(primary ? 0 : 1);
            if (!primary) b.BorderBrush = Theme.Brush(Theme.C(0xDD, 0xE0, 0xE4));
            b.Cursor = Cursors.Hand;

            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 12.5;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Theme.Brush(fg);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;

            b.MouseEnter += delegate { b.Background = Theme.Brush(primary ? Theme.C(0xAF, 0x32, 0x26) : CChip); };
            b.MouseLeave += delegate { b.Background = Theme.Brush(primary ? CAccent : Theme.CardColor); };
            return b;
        }

        private static Border DialogOption(string glyph, string title, string sub, bool primary)
        {
            Color bg = primary ? CAccent : Theme.C(0xF5, 0xF6, 0xF8);
            Color bgHover = primary ? Theme.C(0xAF, 0x32, 0x26) : Theme.C(0xEC, 0xEE, 0xF1);
            Color fg = primary ? Colors.White : CFg;
            Color subFg = primary ? Theme.C(0xF6, 0xD9, 0xD5) : CFaint;

            var b = new Border();
            b.CornerRadius = new CornerRadius(12);
            b.Padding = new Thickness(14, 12, 14, 12);
            b.Margin = new Thickness(0, 0, 0, 10);
            b.Background = Theme.Brush(bg);
            b.BorderThickness = new Thickness(primary ? 0 : 1);
            if (!primary) b.BorderBrush = Theme.Brush(CLine);
            b.Cursor = Cursors.Hand;

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var icon = new Border();
            icon.Width = 30;
            icon.Height = 30;
            icon.CornerRadius = new CornerRadius(8);
            icon.Background = Theme.Brush(primary
                ? Theme.C(48, 255, 255, 255)
                : Theme.C(0xEE, 0xF0, 0xF3));
            icon.VerticalAlignment = VerticalAlignment.Center;

            var gi = new TextBlock();
            gi.Text = glyph;
            gi.FontFamily = new FontFamily("Segoe MDL2 Assets");
            gi.FontSize = 13;
            gi.Foreground = Theme.Brush(fg);
            gi.HorizontalAlignment = HorizontalAlignment.Center;
            gi.VerticalAlignment = VerticalAlignment.Center;
            icon.Child = gi;
            Grid.SetColumn(icon, 0);
            g.Children.Add(icon);

            var sp = new StackPanel();
            sp.Margin = new Thickness(10, 0, 0, 0);
            sp.VerticalAlignment = VerticalAlignment.Center;

            var t = new TextBlock();
            t.Text = title;
            t.FontSize = 12.5;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Theme.Brush(fg);

            var s = new TextBlock();
            s.Text = sub;
            s.FontSize = 10.5;
            s.Margin = new Thickness(0, 4, 0, 0);
            s.TextWrapping = TextWrapping.Wrap;
            s.Foreground = Theme.Brush(subFg);

            sp.Children.Add(t);
            sp.Children.Add(s);
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            b.Child = g;
            b.MouseEnter += delegate { b.Background = Theme.Brush(primary ? Theme.C(0xAF, 0x32, 0x26) : Theme.C(0xEC, 0xEE, 0xF1)); };
            b.MouseLeave += delegate { b.Background = Theme.Brush(primary ? CAccent : Theme.C(0xF5, 0xF6, 0xF8)); };
            return b;
        }

        // 把窗口位置对齐到整数设备像素，避免透明窗口在半像素上渲染发虚
        private static void SnapToPixels(Window w)
        {
            try
            {
                var src = PresentationSource.FromVisual(w);
                double sx = 1, sy = 1;
                if (src != null && src.CompositionTarget != null)
                {
                    Matrix m = src.CompositionTarget.TransformToDevice;
                    sx = m.M11; sy = m.M22;
                }
                if (sx > 0) w.Left = Math.Round(w.Left * sx) / sx;
                if (sy > 0) w.Top = Math.Round(w.Top * sy) / sy;
            }
            catch { }
        }

        // 弹窗卡片：阴影画在独立底层，避免 DropShadowEffect 把文字一起栅格化导致发虚
        private static void AttachCard(Window dlg, Border card, System.Windows.Media.Effects.DropShadowEffect shadow)
        {
            TextOptions.SetTextFormattingMode(card, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(card, TextRenderingMode.Grayscale);
            card.UseLayoutRounding = true;
            card.SnapsToDevicePixels = true;

            var back = new Border();
            back.Width = card.Width;
            back.Margin = card.Margin;
            back.CornerRadius = card.CornerRadius;
            back.Background = Theme.CardBrush;
            back.Effect = shadow;

            var layer = new Grid();
            layer.UseLayoutRounding = true;
            layer.Children.Add(back);
            layer.Children.Add(card);
            dlg.Content = layer;
        }

        private bool _dlgExit;
        private bool _dlgTray;

        private Window BuildExitDialog()
        {
            var dlg = new Window();
            Theme.Track(dlg);
            dlg.WindowStyle = WindowStyle.None;
            dlg.AllowsTransparency = true;
            dlg.Background = Brushes.Transparent;
            dlg.ShowInTaskbar = false;
            dlg.ResizeMode = ResizeMode.NoResize;
            dlg.SizeToContent = SizeToContent.WidthAndHeight;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            dlg.Opacity = 0;
            if (_win.IsVisible) dlg.Owner = _win;

            var card = new Border();
            card.Width = 420;
            card.Margin = new Thickness(18);
            card.Background = Theme.CardBrush;
            card.CornerRadius = new CornerRadius(20);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = Theme.Brush(Theme.C(0xEC, 0xEE, 0xF1));
            card.Padding = new Thickness(28, 26, 28, 18);

            var shadow = new System.Windows.Media.Effects.DropShadowEffect();
            shadow.BlurRadius = 34;
            shadow.ShadowDepth = 10;
            shadow.Direction = 270;
            shadow.Opacity = 0.24;
            shadow.Color = Colors.Black;

            var sp = new StackPanel();

            // 顶部大圆图标（居中）
            var badge = new Border();
            badge.Width = 56;
            badge.Height = 56;
            badge.CornerRadius = new CornerRadius(28);
            badge.Background = Theme.Brush(CAccentSoft);
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            var bIcon = new TextBlock();
            bIcon.Text = "\uE7E8";
            bIcon.FontFamily = new FontFamily("Segoe MDL2 Assets");
            bIcon.FontSize = 22;
            bIcon.Foreground = Theme.Brush(CAccent);
            bIcon.HorizontalAlignment = HorizontalAlignment.Center;
            bIcon.VerticalAlignment = VerticalAlignment.Center;
            badge.Child = bIcon;
            sp.Children.Add(badge);

            var title = new TextBlock();
            title.Text = "关闭竹林鸟朱雀 Hub？";
            title.FontSize = 17;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = Theme.Brush(CFg);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(title);

            var desc = new TextBlock();
            desc.Text = "音效与音量保存在驱动中，关闭不会丢失\n收进托盘可让音效继续在后台生效";
            desc.FontSize = 11.5;
            desc.Foreground = Theme.Brush(CFaint);
            desc.TextAlignment = TextAlignment.Center;
            desc.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(desc);

            // 记住选择（居中一行，点整行切换）
            bool remember = false;
            var rememberRow = new StackPanel();
            rememberRow.Orientation = Orientation.Horizontal;
            rememberRow.HorizontalAlignment = HorizontalAlignment.Center;
            rememberRow.Margin = new Thickness(0, 16, 0, 0);
            rememberRow.Cursor = Cursors.Hand;
            var checkBox = new Border();
            checkBox.Width = 16;
            checkBox.Height = 16;
            checkBox.CornerRadius = new CornerRadius(4);
            checkBox.BorderThickness = new Thickness(1.2);
            checkBox.BorderBrush = Theme.Brush(Theme.C(0xC4, 0xC8, 0xCC));
            checkBox.Background = Theme.CardBrush;
            checkBox.VerticalAlignment = VerticalAlignment.Center;
            var checkGlyph = new TextBlock();
            checkGlyph.Text = "\uE73E";
            checkGlyph.FontFamily = new FontFamily("Segoe MDL2 Assets");
            checkGlyph.FontSize = 10;
            checkGlyph.Foreground = Brushes.White;
            checkGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            checkGlyph.VerticalAlignment = VerticalAlignment.Center;
            checkGlyph.Visibility = Visibility.Collapsed;
            checkBox.Child = checkGlyph;
            rememberRow.Children.Add(checkBox);
            var rememberText = new TextBlock();
            rememberText.Text = "记住选择，下次不再询问";
            rememberText.FontSize = 11.5;
            rememberText.Foreground = Theme.Brush(CMuted);
            rememberText.VerticalAlignment = VerticalAlignment.Center;
            rememberText.Margin = new Thickness(7, 0, 0, 0);
            rememberRow.Children.Add(rememberText);
            rememberRow.MouseLeftButtonUp += delegate
            {
                remember = !remember;
                checkBox.Background = Theme.Brush(remember ? CAccent : Theme.CardColor);
                checkBox.BorderBrush = Theme.Brush(remember ? CAccent : Theme.C(0xC4, 0xC8, 0xCC));
                checkGlyph.Visibility = remember ? Visibility.Visible : Visibility.Collapsed;
            };
            sp.Children.Add(rememberRow);

            _dlgExit = false;
            _dlgTray = false;

            // 底部两个等宽全圆胶囊按钮
            var btnRow = new Grid();
            btnRow.Margin = new Thickness(0, 18, 0, 0);
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border bTray = ExitPillButton("收进托盘", true);
            bTray.MouseLeftButtonUp += delegate
            {
                if (remember) { _settings.CloseAction = "tray"; _settings.Save(); }
                _dlgTray = true; dlg.Close();
            };
            Grid.SetColumn(bTray, 0);
            btnRow.Children.Add(bTray);

            Border bExit = ExitPillButton("退出应用", false);
            bExit.MouseLeftButtonUp += delegate
            {
                if (remember) { _settings.CloseAction = "exit"; _settings.Save(); }
                _dlgExit = true; dlg.Close();
            };
            Grid.SetColumn(bExit, 2);
            btnRow.Children.Add(bExit);
            sp.Children.Add(btnRow);

            var cancel = new TextBlock();
            cancel.Text = "取消";
            cancel.FontSize = 11.5;
            cancel.Foreground = Theme.Brush(CFaint);
            cancel.HorizontalAlignment = HorizontalAlignment.Center;
            cancel.Margin = new Thickness(0, 12, 0, 2);
            cancel.Cursor = Cursors.Hand;
            cancel.MouseEnter += delegate { cancel.Foreground = Theme.Brush(CAccent); };
            cancel.MouseLeave += delegate { cancel.Foreground = Theme.Brush(CFaint); };
            cancel.MouseLeftButtonUp += delegate { dlg.Close(); };
            sp.Children.Add(cancel);

            // Esc=取消，回车=默认动作（收进托盘）
            dlg.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; dlg.Close(); }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    if (remember) { _settings.CloseAction = "tray"; _settings.Save(); }
                    _dlgTray = true; dlg.Close();
                }
            };

            card.Child = sp;
            AttachCard(dlg, card, shadow);

            dlg.Loaded += delegate
            {
                SnapToPixels(dlg);
                var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(150)));
                fade.Completed += delegate
                {
                    dlg.BeginAnimation(Window.OpacityProperty, null);
                    dlg.Opacity = 1;
                };
                dlg.BeginAnimation(Window.OpacityProperty, fade);
            };
            dlg.Closed += delegate { SetBackdropBlur(false); };
            SetBackdropBlur(true);

            return dlg;
        }

        // 退出弹窗的全圆胶囊按钮
        private static Border ExitPillButton(string text, bool primary)
        {
            Color bg = primary ? CAccent : Theme.C(0xF5, 0xF6, 0xF8);
            Color bgHover = primary ? Theme.C(0xAF, 0x32, 0x26) : Theme.C(0xEC, 0xEE, 0xF1);
            var b = new Border();
            b.Height = 40;
            b.CornerRadius = new CornerRadius(20);
            b.Background = Theme.Brush(bg);
            b.BorderThickness = new Thickness(primary ? 0 : 1);
            if (!primary) b.BorderBrush = Theme.Brush(CLine);
            b.Cursor = Cursors.Hand;
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 13;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Theme.Brush(primary ? Colors.White : CFg);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            b.MouseEnter += delegate { b.Background = Theme.Brush(primary ? Theme.C(0xAF, 0x32, 0x26) : Theme.C(0xEC, 0xEE, 0xF1)); };
            b.MouseLeave += delegate { b.Background = Theme.Brush(primary ? CAccent : Theme.C(0xF5, 0xF6, 0xF8)); };
            return b;
        }

        /// <summary>供 --traytest 自检托盘是否创建成功。</summary>
        public string TrayTest()
        {
            MinimizeToTray();
            bool tray = _tray != null && _tray.Visible;
            bool hidden = !_win.IsVisible;
            string result = (tray ? "tray_ok" : "tray_fail") + " hidden=" + hidden;
            ShowMainFromTray();
            return result;
        }

        /// <summary>供 --exitdlg 截图预览用。</summary>
        public void PreviewExitDialog(string path)
        {
            Window dlg = BuildExitDialog();
            dlg.Show();
            dlg.Dispatcher.BeginInvoke(new Action(delegate
            {
                try { Shots.Capture((FrameworkElement)dlg.Content, path); }
                catch { }
                dlg.Close();
                ForceClose();
            }), DispatcherPriority.ContextIdle);
        }

        private void ShowExitDialog()
        {
            // 设置里记住了关闭行为：点 X 直接执行，不再弹窗
            if (_settings.CloseAction == "tray") { MinimizeToTray(); return; }
            if (_settings.CloseAction == "exit") { ExitApp(); return; }

            if (_exitDialogOpen) return;
            _exitDialogOpen = true;

            Window dlg = BuildExitDialog();

            try { dlg.ShowDialog(); }
            catch { }

            _exitDialogOpen = false;

            if (_dlgExit) ExitApp();
            else if (_dlgTray) MinimizeToTray();
        }

        private bool _trayHiding;

        private void MinimizeToTray()
        {
            if (_trayHiding) return;
            _trayHiding = true;
            try
            {
                EnsureTray();
                // 先撤任务栏按钮再隐藏，避免留下点了没反应的幽灵按钮
                _win.ShowInTaskbar = false;
                _win.Hide();
                if (_win.WindowState != WindowState.Normal) _win.WindowState = WindowState.Normal;
            }
            catch { }
            finally { _trayHiding = false; }
        }

        private void EnsureTray()
        {
            if (_tray != null) return;
            try
            {
                var ni = new System.Windows.Forms.NotifyIcon();
                ni.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
                ni.Text = "竹林鸟朱雀 Hub";

                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.Items.Add("打开主界面").Click += delegate { ShowMainFromTray(); };
                menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                menu.Items.Add("退出").Click += delegate { ExitApp(); };

                ni.ContextMenuStrip = menu;
                ni.MouseClick += delegate(object s, System.Windows.Forms.MouseEventArgs e)
                {
                    if (e.Button == System.Windows.Forms.MouseButtons.Left) ShowMainFromTray();
                };
                ni.DoubleClick += delegate { ShowMainFromTray(); };
                ni.Visible = true;
                _tray = ni;
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private void ShowMainFromTray()
        {
            try
            {
                _win.ShowInTaskbar = true;
                if (_win.WindowState == WindowState.Minimized) _win.WindowState = WindowState.Normal;
                _win.Show();
                _win.Activate();
                var handle = new System.Windows.Interop.WindowInteropHelper(_win).Handle;
                if (handle != IntPtr.Zero) SetForegroundWindow(handle);
            }
            catch { }
        }

        private void ExitApp()
        {
            _reallyExit = true;
            DisposeTray();
            try { _win.Close(); }
            catch { Application.Current.Shutdown(); }
        }

        private void DisposeTray()
        {
            if (_tray == null) return;
            try { _tray.Visible = false; _tray.Dispose(); }
            catch { }
            _tray = null;
        }

        // ================= 公共 =================
        private void RunRepair(string previewShot = null)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string drv = IOPath.GetFullPath(IOPath.Combine(baseDir, @"..\..\driver"));
            string log = IOPath.Combine(IOPath.GetTempPath(), "zhub-repair-live.log");

            var dlg = new Window();
            Theme.Track(dlg);
            dlg.Title = "诊断与修复";
            dlg.Width = 820; dlg.Height = 700;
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
            var shellBg = new LinearGradientBrush();
            shellBg.StartPoint = new Point(0, 0);
            shellBg.EndPoint = new Point(1, 1);
            shellBg.GradientStops.Add(new GradientStop(Theme.C(0xFB, 0xFF, 0xFF, 0xFF), 0));
            shellBg.GradientStops.Add(new GradientStop(Theme.C(0xEC, 0xFF, 0xFF, 0xFF), 1));
            shell.Background = shellBg;
            var shadow = new System.Windows.Media.Effects.DropShadowEffect();
            shadow.Color = Theme.C(0x1F, 0x33, 0x52);
            shadow.BlurRadius = 40; shadow.ShadowDepth = 12; shadow.Direction = 270; shadow.Opacity = 0.30;
            shell.Effect = shadow;

            var root = new Grid();
            root.Margin = new Thickness(26, 22, 26, 20);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            bool busy = true;
            var lastItems = new List<DiagItem>();
            Action runCheck = null;
            Action<DiagItem> fixOne = null;
            Action startDriver = null;
            Action fixAll = null;

            // ---------- 标题 ----------
            var head = new Grid();
            var headLeft = new StackPanel();
            headLeft.Children.Add(new TextBlock { Text = "诊断与修复", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(CFg) });
            headLeft.Children.Add(new TextBlock { Text = "自动检查驱动、音效组件与运行环境，有问题可以直接在这里修。", FontSize = 12, Foreground = Theme.Brush(CMuted), Margin = new Thickness(0, 5, 0, 0) });
            head.Children.Add(headLeft);
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) { try { dlg.DragMove(); } catch { } }
            };
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            // ---------- 概览条 ----------
            var sumBar = new Border();
            sumBar.CornerRadius = new CornerRadius(12);
            sumBar.Padding = new Thickness(16, 11, 16, 11);
            sumBar.Margin = new Thickness(0, 16, 0, 12);
            sumBar.Background = Theme.Brush(Theme.C(0xB4, 0xFF, 0xFF, 0xFF));
            sumBar.BorderBrush = Theme.Brush(CLine);
            sumBar.BorderThickness = new Thickness(1);
            var sumText = new TextBlock
            {
                Text = "正在检查…",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Brush(CFg),
                VerticalAlignment = VerticalAlignment.Center
            };
            sumBar.Child = sumText;
            Grid.SetRow(sumBar, 1);
            root.Children.Add(sumBar);

            // ---------- 检查项列表 ----------
            var list = new StackPanel();
            var scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.Margin = new Thickness(0, 0, 6, 0);
            scroll.Content = list;
            Grid.SetRow(scroll, 2);
            root.Children.Add(scroll);

            // ---------- 修复进度 ----------
            var progPanel = new StackPanel();
            progPanel.Margin = new Thickness(0, 12, 0, 0);
            progPanel.Visibility = Visibility.Collapsed;
            var stepText = new TextBlock { Text = "", FontSize = 12, Foreground = Theme.Brush(CMuted) };
            var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 8, Value = 0, Margin = new Thickness(0, 8, 0, 0) };
            var logBox = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 108,
                Margin = new Thickness(0, 10, 0, 0),
                FontSize = 11,
                Background = Theme.CardBrush,
                BorderBrush = Theme.Brush(CLine),
                BorderThickness = new Thickness(1)
            };
            progPanel.Children.Add(stepText);
            progPanel.Children.Add(bar);
            progPanel.Children.Add(logBox);
            Grid.SetRow(progPanel, 3);
            root.Children.Add(progPanel);

            // ---------- 底部按钮 ----------
            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            Grid.SetRow(foot, 4);
            root.Children.Add(foot);

            Func<string, bool, Border> makeBtn = delegate(string text, bool primary)
            {
                var b = new Border();
                b.CornerRadius = new CornerRadius(10);
                b.Padding = new Thickness(16, 8, 16, 8);
                b.BorderThickness = new Thickness(1);
                b.Cursor = Cursors.Hand;
                b.Background = Theme.Brush(primary ? CAccent : Theme.C(0xC8, 0xFF, 0xFF, 0xFF));
                b.BorderBrush = Theme.Brush(primary ? CAccent : CLine);
                b.Child = new TextBlock
                {
                    Text = text,
                    FontSize = 12.5,
                    FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = Theme.Brush(primary ? Colors.White : CFg)
                };
                return b;
            };

            var btnRecheck = makeBtn("重新检查", false);
            btnRecheck.Margin = new Thickness(0, 0, 10, 0);
            var btnFixAll = makeBtn("一键修复", true);
            btnFixAll.Margin = new Thickness(0, 0, 10, 0);
            var btnClose = makeBtn("关闭", false);
            foot.Children.Add(btnRecheck);
            foot.Children.Add(btnFixAll);
            foot.Children.Add(btnClose);

            shell.Child = root;
            dlg.Content = shell;

            // ---------- 单行渲染 ----------
            Func<DiagItem, Border> buildRow = delegate(DiagItem it)
            {
                var row = new Border();
                row.CornerRadius = new CornerRadius(12);
                row.Padding = new Thickness(14, 11, 14, 11);
                row.Margin = new Thickness(0, 0, 0, 8);
                row.Background = Theme.Brush(Theme.C(0xB4, 0xFF, 0xFF, 0xFF));
                row.BorderBrush = Theme.Brush(CLine);
                row.BorderThickness = new Thickness(1);

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Color dotBg, dotFg;
                string glyph;
                if (it.State == 0) { dotBg = Theme.C(0xE6, 0xF5, 0xEE); dotFg = CGreen; glyph = "\uE73E"; }
                else if (it.State == 1) { dotBg = Theme.C(0xFD, 0xF3, 0xE4); dotFg = Theme.C(0xC9, 0x8A, 0x16); glyph = "\uE7BA"; }
                else { dotBg = CAccentSoft; dotFg = CAccent; glyph = "\uE711"; }

                var dot = new Border();
                dot.Width = 24; dot.Height = 24;
                dot.CornerRadius = new CornerRadius(12);
                dot.Background = Theme.Brush(dotBg);
                dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Margin = new Thickness(0, 1, 0, 0);
                dot.Child = new TextBlock
                {
                    Text = glyph,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 12,
                    Foreground = Theme.Brush(dotFg),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(dot, 0);
                g.Children.Add(dot);

                var sp = new StackPanel();
                sp.Margin = new Thickness(6, 0, 12, 0);
                sp.Children.Add(new TextBlock { Text = it.Title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(CFg) });
                sp.Children.Add(new TextBlock
                {
                    Text = it.Detail,
                    FontSize = 11.5,
                    Foreground = Theme.Brush(CMuted),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                Grid.SetColumn(sp, 1);
                g.Children.Add(sp);

                if (it.FixId != null && it.State != 0)
                {
                    var fix = new Border();
                    fix.CornerRadius = new CornerRadius(9);
                    fix.Padding = new Thickness(13, 6, 13, 6);
                    fix.BorderThickness = new Thickness(1);
                    fix.BorderBrush = Theme.Brush(CAccent);
                    fix.Background = Theme.Brush(CAccentSoft);
                    fix.Cursor = Cursors.Hand;
                    fix.VerticalAlignment = VerticalAlignment.Center;
                    fix.Child = new TextBlock
                    {
                        Text = it.FixLabel == null ? "修复" : it.FixLabel,
                        FontSize = 12,
                        Foreground = Theme.Brush(CAccent)
                    };
                    DiagItem target = it;
                    fix.MouseLeftButtonUp += delegate { fixOne(target); };
                    Grid.SetColumn(fix, 2);
                    g.Children.Add(fix);
                }

                row.Child = g;
                return row;
            };

            // ---------- 检查 ----------
            runCheck = delegate
            {
                busy = true;
                sumText.Text = "正在检查驱动与运行环境…";
                sumText.Foreground = Theme.Brush(CFg);
                list.Children.Clear();
                list.Children.Add(new TextBlock
                {
                    Text = "正在检查，驱动包与系统组件各需要几秒…",
                    FontSize = 12,
                    Foreground = Theme.Brush(CFaint),
                    Margin = new Thickness(4, 8, 0, 0)
                });
                ThreadPool.QueueUserWorkItem(delegate
                {
                    List<DiagItem> items = null;
                    string err = null;
                    try { items = DiagEngine.Check(drv, baseDir); }
                    catch (Exception ex) { err = ex.Message; }
                    dlg.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        list.Children.Clear();
                        if (err != null || items == null)
                        {
                            sumText.Text = "检查失败";
                            list.Children.Add(new TextBlock
                            {
                                Text = "检查过程出错：" + err,
                                FontSize = 12,
                                Foreground = Theme.Brush(CAccent),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(4, 8, 0, 0)
                            });
                            busy = false;
                            return;
                        }
                        lastItems.Clear();
                        int ok = 0, warn = 0, fail = 0;
                        foreach (DiagItem it in items)
                        {
                            lastItems.Add(it);
                            if (it.State == 0) ok++;
                            else if (it.State == 1) warn++;
                            else fail++;
                            list.Children.Add(buildRow(it));
                        }
                        sumText.Text = string.Format("已检查 {0} 项 · {1} 正常 · {2} 警告 · {3} 异常", items.Count, ok, warn, fail);
                        sumText.Foreground = Theme.Brush(fail > 0 ? CAccent : (warn > 0 ? Theme.C(0xC9, 0x8A, 0x16) : CGreen));
                        busy = false;
                    }));
                });
            };

            // ---------- 单项修复（不需要重装驱动的那种） ----------
            fixOne = delegate(DiagItem it)
            {
                if (busy || it == null || it.FixId == null) return;
                if (it.FixId == "driver") { startDriver(); return; }
                busy = true;
                progPanel.Visibility = Visibility.Visible;
                stepText.Text = "正在处理：" + it.Title;
                logBox.AppendText("▶ " + it.Title + "\n");
                logBox.ScrollToEnd();
                string fixId = it.FixId;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    bool ok;
                    string msg;
                    try { ok = DiagEngine.FixSimple(fixId, drv, baseDir, out msg); }
                    catch (Exception ex) { ok = false; msg = ex.Message; }
                    bool r = ok;
                    string m = msg;
                    dlg.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        logBox.AppendText((r ? "✔ " : "✘ ") + m + "\n");
                        logBox.ScrollToEnd();
                        stepText.Text = r ? "处理完成，正在复检…" : "处理未成功，正在复检…";
                        runCheck();
                    }));
                });
            };

            // ---------- 驱动修复（沿用内置修复引擎） ----------
            startDriver = delegate
            {
                if (busy) return;
                busy = true;
                progPanel.Visibility = Visibility.Visible;
                stepText.Text = "准备修复驱动…";
                bar.Value = 0;
                logBox.AppendText("▶ 开始修复驱动与音效通道\n");
                try { if (File.Exists(log)) File.Delete(log); } catch { }

                Action<string> handle = delegate(string line)
                {
                    if (line == null) return;
                    if (line.StartsWith("#STEP "))
                    {
                        string rest = line.Substring(6);
                        int sp = rest.IndexOf(' ');
                        if (sp > 0)
                        {
                            int n;
                            int.TryParse(rest.Substring(0, sp), out n);
                            bar.Value = n;
                            stepText.Text = rest.Substring(sp + 1);
                        }
                    }
                    else if (line.StartsWith("#DONE "))
                    {
                        string rest = line.Substring(6);
                        bool ok = rest.StartsWith("ok");
                        int sp = rest.IndexOf(' ');
                        string msg = sp > 0 ? rest.Substring(sp + 1) : rest;
                        bar.Value = 8;
                        stepText.Text = ok ? "修复完成，正在复检…" : "修复未完成，正在复检…";
                        logBox.AppendText((ok ? "✔ " : "✘ ") + msg + "\n");
                        logBox.ScrollToEnd();
                        runCheck();
                    }
                    else
                    {
                        logBox.AppendText(line + "\n");
                        logBox.ScrollToEnd();
                    }
                };

                if (FxStore.IsElevated())
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        RepairEngine.Run(drv, delegate(string l) { dlg.Dispatcher.BeginInvoke(handle, l); });
                    });
                }
                else
                {
                    Process child = null;
                    try
                    {
                        var psi = new ProcessStartInfo();
                        psi.FileName = Assembly.GetExecutingAssembly().Location;
                        psi.Arguments = "--repairchild \"" + drv + "\" \"" + log + "\"";
                        psi.Verb = "runas";
                        psi.UseShellExecute = true;
                        psi.WindowStyle = ProcessWindowStyle.Hidden;
                        child = Process.Start(psi);
                    }
                    catch (Exception ex)
                    {
                        busy = false;
                        stepText.Text = "需要管理员授权才能修复驱动";
                        logBox.AppendText("✘ 启动修复失败：" + ex.Message + "\n");
                        return;
                    }
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                    long pos = 0;
                    Process c = child;
                    timer.Tick += delegate
                    {
                        try
                        {
                            if (File.Exists(log))
                            {
                                using (var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                                {
                                    fs.Seek(pos, SeekOrigin.Begin);
                                    using (var sr = new StreamReader(fs, System.Text.Encoding.UTF8))
                                    {
                                        string ln;
                                        while ((ln = sr.ReadLine()) != null) handle(ln);
                                    }
                                    pos = fs.Position;
                                }
                            }
                        }
                        catch { }
                        bool exited = false;
                        try { exited = c == null || c.HasExited; } catch { exited = true; }
                        if (exited)
                        {
                            timer.Stop();
                            if (busy) runCheck();
                        }
                    };
                    timer.Start();
                }
            };

            // ---------- 一键修复：先修简单项，再修驱动 ----------
            fixAll = delegate
            {
                if (busy) return;
                var simple = new List<string>();
                bool needDriver = false;
                foreach (DiagItem it in lastItems)
                {
                    if (it.State == 0 || it.FixId == null) continue;
                    if (it.FixId == "driver") needDriver = true;
                    else if (!simple.Contains(it.FixId)) simple.Add(it.FixId);
                }
                if (simple.Count == 0 && !needDriver)
                {
                    progPanel.Visibility = Visibility.Visible;
                    stepText.Text = "没有需要修复的项目";
                    logBox.AppendText("✔ 所有可自动修复的项目都正常。\n");
                    return;
                }
                busy = true;
                progPanel.Visibility = Visibility.Visible;
                stepText.Text = "正在修复…";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    foreach (string id in simple)
                    {
                        bool ok;
                        string msg;
                        try { ok = DiagEngine.FixSimple(id, drv, baseDir, out msg); }
                        catch (Exception ex) { ok = false; msg = ex.Message; }
                        bool r = ok;
                        string m = msg;
                        dlg.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            logBox.AppendText((r ? "✔ " : "✘ ") + m + "\n");
                            logBox.ScrollToEnd();
                        }));
                    }
                    dlg.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        busy = false;
                        if (needDriver) startDriver();
                        else runCheck();
                    }));
                });
            };

            btnClose.MouseLeftButtonUp += delegate { if (!busy) dlg.Close(); };
            btnRecheck.MouseLeftButtonUp += delegate { if (!busy) runCheck(); };
            btnFixAll.MouseLeftButtonUp += delegate { fixAll(); };

            runCheck();
            if (previewShot != null)
            {
                dlg.Show();
                var shotTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
                shotTimer.Tick += delegate
                {
                    shotTimer.Stop();
                    try { Shots.Capture((FrameworkElement)dlg.Content, previewShot); }
                    catch { }
                    try { dlg.Close(); }
                    catch { }
                    ForceClose();
                };
                shotTimer.Start();
                return;
            }
            dlg.ShowDialog();
            Refresh();
        }

        public void PreviewDiagPanel(string path)
        {
            RunRepair(path);
        }

        private void RelaunchElevated()
        {
            try
            {
                var psi = new ProcessStartInfo();
                psi.FileName = Process.GetCurrentProcess().MainModule.FileName;
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                Process.Start(psi);
                _win.Close();
            }
            catch
            {
            }
        }

        private static Border Pill(string text, bool active)
        {
            var b = new Border();
            b.CornerRadius = new CornerRadius(10);
            b.Padding = new Thickness(13, 7, 13, 7);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Theme.Brush(active ? CAccent : CLine);
            b.Background = Theme.Brush(active ? CAccent : CChip);
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 12;
            t.Foreground = Theme.Brush(active ? Colors.White : CFg);
            if (active) t.FontWeight = FontWeights.SemiBold;
            b.Child = t;
            b.Cursor = Cursors.Hand;
            return b;
        }

        private static Border Switch(bool on)
        {
            var b = new Border();
            b.Width = 40; b.Height = 22; b.CornerRadius = new CornerRadius(11);
            b.Background = Theme.Brush(on ? CAccent : Theme.C(0xD9, 0xDD, 0xE2));
            b.Cursor = Cursors.Hand;
            var dot = new Ellipse();
            dot.Width = 18; dot.Height = 18; dot.Fill = Brushes.White;
            dot.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            dot.Margin = on ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
            b.Child = dot;
            return b;
        }
    }
}
