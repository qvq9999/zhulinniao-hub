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
    internal sealed class MainUi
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
        private Ellipse _dotApo, _dotDevice, _volumeThumb, _switchMuteThumb;
        private TextBlock _txtApo, _txtDeviceName, _txtDeviceStatus, _txtVolume, _txtMuteSub,
                          _txtDeviceId, _txtDriver, _txtFormat,
                          _txtHeaderSub, _txtVersion, _txtPageTitle;
        private Grid _volumeTrack;
        private Border _volumeFill;
        private readonly Border[] _nav = new Border[5];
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

        private static readonly Color CAccent = Color.FromRgb(0xC3, 0x3B, 0x2E);        private static readonly Color CAccentSoft = Color.FromRgb(0xFB, 0xED, 0xEB);
        private static readonly Color CFg = Color.FromRgb(0x18, 0x1B, 0x1E);
        private static readonly Color CMuted = Color.FromRgb(0x5F, 0x66, 0x6C);
        private static readonly Color CFaint = Color.FromRgb(0x8A, 0x91, 0x99);
        private static readonly Color CGreen = Color.FromRgb(0x3F, 0x7A, 0x5A);

        private static readonly string[] PageTitles = { "概览", "音效", "均衡器", "麦克风", "设置" };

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
        private StackPanel _eqMyPresets;
        private TextBlock _eqMyEmpty;
        private Border _eqOnSwitch;
        private Ellipse _eqOnDot;
        private TextBlock _eqOnText;
        private bool _eqOn = true;
        private int _eqActive = -1;
        private int _eqDragBand = -1;
        private static readonly int[] Freqs = EqOfficial.Freqs;

        public MainUi(Window win, int initialPage)
        {
            _win = win;
            _settings = AppSettings.Load();
            AppUpdate.MirrorMode = _settings.MirrorMode;
            AppUpdate.MirrorManual = _settings.MirrorManual;
            AppUpdate.MirrorCustom = _settings.MirrorCustom;
            _effects = FxCatalog.Create();
            _micEffects = FxCatalog.CreateMic();
            Resolve();
            Wire();
            ApplyShellClip();
            InstallWindowDrag();
            InstallWindowResize();
            Refresh();
            StartUpdateWatch();
            if (initialPage > 0) SelectNav(initialPage);
            _win.Activated += delegate { Refresh(); };
            _win.Loaded += delegate { ApplyWindowIcon(); };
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
                if (_win.IsVisible) { if (_currentPage == 0) StartWave(); }
                else StopWave();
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

            TextBlock lnkEq = Find<TextBlock>("lnkEqMore");
            if (lnkEq != null) lnkEq.MouseLeftButtonUp += delegate { SelectNav(2); };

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
                if (_currentPage == 0 && _win.IsVisible) StartWave();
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
                    ? new SolidColorBrush(CAccent)
                    : new SolidColorBrush(Color.FromRgb(0xDD, 0xE0, 0xE3));
            if (_ovMicMuteThumb != null)
            {
                _ovMicMuteThumb.HorizontalAlignment = _ovMicMuted ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                _ovMicMuteThumb.Margin = _ovMicMuted ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
            }
            if (_ovMicMuteText != null)
                _ovMicMuteText.Text = !alive ? "未连接" : (_ovMicMuted ? "已静音" : "当前未静音");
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
            var brush = new SolidColorBrush(CAccent);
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
            _txtWaveState.Foreground = new SolidColorBrush(live ? CGreen : CFaint);
        }

        private void StartWave()
        {
            if (_waveCanvas == null) return;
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
                    _txtWaveState.Foreground = new SolidColorBrush(want.IndexOf("正在拾音") >= 0 ? CGreen : CFaint);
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
                _txtFxQuick.Foreground = new SolidColorBrush(!usable ? CMuted : (on > 0 ? CAccent : CMuted));
            }
            if (_pillFxQuick != null)
                _pillFxQuick.Background = new SolidColorBrush(usable && on > 0 ? CAccentSoft : Color.FromRgb(0xF2, 0xF3, 0xF5));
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
                b.CornerRadius = new CornerRadius(8);
                b.Padding = new Thickness(8, 7, 8, 7);
                b.Margin = new Thickness(0, 0, 6, 6);
                b.Cursor = usable ? Cursors.Hand : Cursors.Arrow;
                b.Background = new SolidColorBrush(active ? CAccentSoft : Color.FromRgb(0xF7, 0xF8, 0xFA));
                b.BorderThickness = new Thickness(1);
                b.BorderBrush = new SolidColorBrush(active ? Color.FromRgb(0xE8, 0xC3, 0xBE) : Color.FromRgb(0xED, 0xEF, 0xF2));

                var t = new TextBlock();
                t.Text = fx.Name;
                t.FontSize = 11;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.TextAlignment = TextAlignment.Center;
                t.Foreground = new SolidColorBrush(active ? CAccent : CFg);
                if (active) t.FontWeight = FontWeights.SemiBold;
                b.Child = t;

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
                _pillBattery.Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF3, 0xF5));
                _txtBattery.Text = "电量 —";
                if (_txtOvBattery != null) _txtOvBattery.Text = "未读取";
                _txtBattery.Foreground = new SolidColorBrush(CFaint);
                return;
            }
            bool low = b <= 20;
            _pillBattery.Background = new SolidColorBrush(low ? CAccentSoft : Color.FromRgb(0xEA, 0xF2, 0xED));
            _txtBattery.Text = "电量 " + b + "%";
            if (_txtOvBattery != null) _txtOvBattery.Text = b + "%";
            _txtBattery.Foreground = new SolidColorBrush(low ? CAccent : CGreen);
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
                _dotDevice.Fill = new SolidColorBrush(CGreen);
                _txtHeaderSub.Text = _device.Name + " · " + LinkText() + " 连接";
                _txtDeviceId.Text = ShortId(_device.InstanceId);
            }
            else
            {
                _txtDeviceName.Text = "未检测到耳机";
                _txtDeviceStatus.Text = "请连接耳机后重试";
                _dotDevice.Fill = new SolidColorBrush(Color.FromRgb(0xC4, 0xC8, 0xCC));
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
        }

        private void BuildOverviewEq()
        {
            RefreshOverviewEqSub();
            System.Windows.Controls.Primitives.UniformGrid host = Find<System.Windows.Controls.Primitives.UniformGrid>("eqQuick");
            if (host == null) return;
            host.Children.Clear();
            bool bt = IsBluetooth();

            for (int i = 0; i < EqOfficial.Count; i++)
            {
                int idx = i;
                bool active = _settings.EqPreset == EqOfficial.Names[i];

                var b = new Border();
                b.CornerRadius = new CornerRadius(8);
                b.Padding = new Thickness(8, 7, 8, 7);
                b.Margin = new Thickness(0, 0, 6, 6);
                b.Cursor = bt ? Cursors.Arrow : Cursors.Hand;
                b.Background = new SolidColorBrush(active ? CAccentSoft : Color.FromRgb(0xF7, 0xF8, 0xFA));
                b.BorderThickness = new Thickness(1);
                b.BorderBrush = new SolidColorBrush(active ? Color.FromRgb(0xE8, 0xC3, 0xBE) : Color.FromRgb(0xED, 0xEF, 0xF2));

                var t = new TextBlock();
                t.Text = EqOfficial.Names[i];
                t.FontSize = 11.5;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.TextAlignment = TextAlignment.Center;
                t.Foreground = new SolidColorBrush(active ? CAccent : CFg);
                if (active) t.FontWeight = FontWeights.SemiBold;
                b.Child = t;

                b.MouseLeftButtonUp += delegate
                {
                    if (bt) return;
                    ApplyEqPreset(idx);
                };
                if (bt) b.Opacity = 0.45;
                host.Children.Add(b);
            }
        }

        private void ApplyApo()
        {
            bool present = _device != null && _device.Present;
            bool bound = _device != null && _device.ApoBound;
            bool installed = _device != null && _device.ApoInstalled;

            if (!present)
            {
                _pillApo.Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF3, 0xF5));
                _dotApo.Fill = new SolidColorBrush(Color.FromRgb(0xC4, 0xC8, 0xCC));
                _txtApo.Text = "等待设备连接";
                _txtApo.Foreground = new SolidColorBrush(CMuted);
                return;
            }

            if (IsBluetooth())
            {
                // 蓝牙链路走系统 A2DP，C-Media 的电脑端音效/均衡器接不上去
                _pillApo.Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF3, 0xF5));
                _dotApo.Fill = new SolidColorBrush(Color.FromRgb(0xC4, 0xC8, 0xCC));
                _txtApo.Text = "蓝牙模式 · 音效不可用";
                _txtApo.Foreground = new SolidColorBrush(CMuted);
                return;
            }

            if (bound)
            {
                _pillApo.Background = new SolidColorBrush(Color.FromRgb(0xEA, 0xF2, 0xED));
                _dotApo.Fill = new SolidColorBrush(CGreen);
                _txtApo.Text = "音效已生效";
                _txtApo.Foreground = new SolidColorBrush(CGreen);
                return;
            }

            _pillApo.Background = new SolidColorBrush(Color.FromRgb(0xFD, 0xF1, 0xE3));
            _dotApo.Fill = new SolidColorBrush(Color.FromRgb(0xC9, 0x8A, 0x16));
            _txtApo.Text = installed ? "音效未生效" : "音效未安装";
            _txtApo.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x6A, 0x10));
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
                ? new SolidColorBrush(CAccent)
                : new SolidColorBrush(Color.FromRgb(0xDD, 0xE0, 0xE3));
            _switchMuteThumb.HorizontalAlignment = _mute ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _switchMuteThumb.Margin = _mute ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
            _txtMuteSub.Text = _mute ? "已静音" : "当前未静音";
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
            for (int i = 0; i < 5; i++)
            {
                bool active = i == index;
                _nav[i].Background = active ? new SolidColorBrush(CAccentSoft) : Brushes.Transparent;
                _navText[i].Foreground = active ? new SolidColorBrush(CAccent) : new SolidColorBrush(CMuted);
                _navIcon[i].Foreground = _navText[i].Foreground;
                _navText[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }

            _txtPageTitle.Text = PageTitles[index];
            _currentPage = index;

            if (index == 0)
            {
                _pageOverlay.Visibility = Visibility.Collapsed;
                _pageHost.Content = null;
                bool present = _device != null && _device.Present;
                _txtHeaderSub.Text = present ? _device.Name + " · " + LinkText() + " 连接" : "未检测到竹林鸟设备";
                if (_win.IsVisible) StartWave();
                return;
            }

            StopWave();
            LoadPage(index);
        }

        private void LoadPage(int index)
        {
            string[] files = { null, "pages.Fx.xaml", "pages.Eq.xaml", "pages.Mic.xaml", "pages.Settings.xaml" };
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(files[index]))
                {
                    if (s == null) { MessageBox.Show("缺少页面资源：" + files[index]); return; }
                    var page = (FrameworkElement)XamlReader.Load(s);
                    _pageHost.Content = page;
                    _pageOverlay.Visibility = Visibility.Visible;
                    KillFocusVisuals(page);

                    switch (index)
                    {
                        case 1: WireFx(page); break;
                        case 2: WireEq(page); break;
                        case 3: WireMic(page); break;
                        case 4: WireDevice(page); WireSettings(page); break;

                    }
                }
                _txtHeaderSub.Text = PageTitles[index];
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
            card.Background = Brushes.White;
            card.CornerRadius = new CornerRadius(14);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE6, 0xE8, 0xEB));
            card.Padding = new Thickness(26, 24, 26, 24);
            card.VerticalAlignment = VerticalAlignment.Top;

            var sp = new StackPanel();
            var t = new TextBlock();
            t.Text = title;
            t.FontSize = 15;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = new SolidColorBrush(CFg);
            sp.Children.Add(t);

            var tag = new Border();
            tag.Background = new SolidColorBrush(CAccentSoft);
            tag.CornerRadius = new CornerRadius(8);
            tag.Padding = new Thickness(7, 2, 7, 2);
            tag.HorizontalAlignment = HorizontalAlignment.Left;
            tag.Margin = new Thickness(0, 10, 0, 0);
            var tagText = new TextBlock();
            tagText.Text = "蓝牙模式";
            tagText.FontSize = 10.5;
            tagText.Foreground = new SolidColorBrush(CAccent);
            tag.Child = tagText;
            sp.Children.Add(tag);

            var b = new TextBlock();
            b.Text = body;
            b.FontSize = 12;
            b.Foreground = new SolidColorBrush(CMuted);
            b.TextWrapping = TextWrapping.Wrap;
            b.LineHeight = 20;
            b.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(b);

            card.Child = sp;
            root.Children.Add(card);
        }

        // 页面载入后统一去掉焦点虚线框：滚动区不可聚焦，所有元素不画 FocusVisual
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
            var list = page.FindName("fxList") as StackPanel;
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
        private StackPanel _fxListHost;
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
            row.Background = Brushes.White;
            row.CornerRadius = new CornerRadius(12);
            row.BorderThickness = new Thickness(1);
            row.BorderBrush = new SolidColorBrush(fx.Enabled ? Color.FromRgb(0xD9, 0xB1, 0xAC) : Color.FromRgb(0xE1, 0xE4, 0xE8));
            row.Padding = new Thickness(15, 12, 15, 14);
            row.Margin = new Thickness(0, 0, 0, 10);

            var root = new StackPanel();

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var texts = new StackPanel();
            var name = new TextBlock();
            name.Text = fx.Name;
            name.FontSize = 13;
            name.Foreground = new SolidColorBrush(fx.Enabled ? CFg : CMuted);
            var desc = new TextBlock();
            desc.Text = fx.Desc;
            desc.FontSize = 10.5;
            desc.Foreground = new SolidColorBrush(CFaint);
            desc.Margin = new Thickness(0, 3, 0, 0);
            texts.Children.Add(name);
            texts.Children.Add(desc);
            Grid.SetColumn(texts, 0);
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
            Grid.SetColumn(toggle, 1);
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
            label.Foreground = new SolidColorBrush(CMuted);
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
            label.Foreground = new SolidColorBrush(CMuted);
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
            track.Height = 4;
            track.CornerRadius = new CornerRadius(2);
            track.Background = new SolidColorBrush(Color.FromRgb(0xE2, 0xE5, 0xE8));
            Canvas.SetTop(track, 7);

            var fill = new Border();
            fill.Height = 4;
            fill.CornerRadius = new CornerRadius(2);
            fill.Background = new SolidColorBrush(CAccent);
            Canvas.SetTop(fill, 7);

            var thumb = new Border();
            thumb.Width = 12;
            thumb.Height = 12;
            thumb.CornerRadius = new CornerRadius(6);
            thumb.Background = Brushes.White;
            thumb.BorderBrush = new SolidColorBrush(CAccent);
            thumb.BorderThickness = new Thickness(1.5);
            Canvas.SetTop(thumb, 3);

            canvas.Children.Add(track);
            canvas.Children.Add(fill);
            canvas.Children.Add(thumb);

            var valueText = new TextBlock();
            valueText.Text = p.Value + p.Unit;
            valueText.FontSize = 11.5;
            valueText.Foreground = new SolidColorBrush(CFg);
            valueText.HorizontalAlignment = HorizontalAlignment.Right;
            valueText.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(valueText, 2);
            g.Children.Add(valueText);

            double travel = 1;
            Action draw = delegate
            {
                double w = canvas.ActualWidth;
                if (w <= 2) return;
                travel = Math.Max(1, w - 16);
                double pct = (p.Value - p.Min) / (double)Math.Max(1, p.Max - p.Min);
                double left = 2 + travel * pct;
                track.Width = w;
                fill.Width = Math.Max(0, left + 6);
                Canvas.SetLeft(thumb, left);
                valueText.Text = p.Value + p.Unit;
            };
            canvas.SizeChanged += delegate { draw(); };

            bool dragging = false;
            Action<double> apply = delegate(double x)
            {
                double v = p.Min + (x - 2 - 6) / travel * (p.Max - p.Min);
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

        // 驱动的 APO 只在音频流创建时读参数，改完得让正在播放的程序重建一次流。
        private DispatcherTimer _fxRefreshTimer;
        private bool _fxRefreshing;

        private void QueueFxRefresh()
        {
            if (!FxStore.IsElevated())
            {
                if (_eqState != null) _eqState.Text = "已应用 · 重启播放器后生效（管理员运行可自动刷新）";
                return;
            }
            if (_fxRefreshTimer == null)
            {
                _fxRefreshTimer = new DispatcherTimer();
                _fxRefreshTimer.Interval = TimeSpan.FromMilliseconds(450);
                _fxRefreshTimer.Tick += delegate { _fxRefreshTimer.Stop(); StartFxRefresh(); };
            }
            _fxRefreshTimer.Stop();
            _fxRefreshTimer.Start();
        }

        private void StartFxRefresh()
        {
            if (_fxRefreshing) return;
            _fxRefreshing = true;
            if (_eqState != null) _eqState.Text = "正在应用音效…（声音短暂中断约半秒）";
            var t = new Thread(new ThreadStart(delegate
            {
                string info = null;
                bool ok = false;
                try { ok = FxStore.RestartEndpointDevice(out info); }
                catch { }
                _win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _fxRefreshing = false;
                    // 音频服务已被重启，旧的端点 COM 指针失效，必须重新挂接，否则随后调音量/静音会崩
                    if (_audio != null) { try { _audio.Invalidate(); } catch { } }
                    _audio = null;
                    try { ReloadAudio(); } catch { }
                    ReloadFx();
                    if (ok)
                    {
                        if (_eqState != null) _eqState.Text = "已应用，音效已生效";
                        RefreshOverviewEqSub();
                    }
                    else if (_eqState != null && info != null && info != "需要管理员权限")
                    {
                        _eqState.Text = "已保存 · 刷新音频失败：" + info;
                    }
                }));
            }));
            t.IsBackground = true;
            t.Start();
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

        private void BuildEqPresets(StackPanel host)
        {
            host.Children.Clear();
            _eqPresetChips.Clear();

            var grid = new System.Windows.Controls.Primitives.UniformGrid();
            grid.Columns = 2;

            for (int i = 0; i < EqOfficial.Count; i++)
            {
                double[] g = EqOfficial.GetAt(i);
                double hi = 0, lo = 0;
                for (int k = 0; k < g.Length; k++) { if (g[k] > hi) hi = g[k]; if (g[k] < lo) lo = g[k]; }

                var b = new Border();
                b.CornerRadius = new CornerRadius(9);
                b.Padding = new Thickness(10, 9, 10, 9);
                b.Margin = new Thickness(0, 0, 6, 6);
                b.Cursor = Cursors.Hand;
                b.Tag = i;

                var sp = new StackPanel();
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
                b.Child = sp;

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
                b.Background = new SolidColorBrush(active ? CAccentSoft : Color.FromRgb(0xF7, 0xF8, 0xFA));
                var sp = b.Child as StackPanel;
                if (sp == null || sp.Children.Count < 2) continue;
                var t = sp.Children[0] as TextBlock;
                var sub = sp.Children[1] as TextBlock;
                if (t != null)
                {
                    t.Foreground = new SolidColorBrush(active ? CAccent : CFg);
                    t.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
                if (sub != null)
                    sub.Foreground = new SolidColorBrush(active ? Color.FromRgb(0xB0, 0x60, 0x5A) : CFaint);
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

            RefreshEqCustomStyles();
        }

        private static TextBlock SmallAction(string text)
        {
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 10.5;
            t.Foreground = new SolidColorBrush(CCustom);
            t.Cursor = Cursors.Hand;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        private static readonly Color CCustom = Color.FromRgb(0xC3, 0x3B, 0x2E);

        private void RefreshEqCustomStyles()
        {
            if (_eqMyPresets == null) return;
            foreach (UIElement el in _eqMyPresets.Children)
            {
                Border row = el as Border;
                if (row == null) continue;
                bool active = _eqActive == -2 && _settings.EqPreset == (string)row.Tag;
                row.Background = new SolidColorBrush(active ? CAccentSoft : Color.FromRgb(0xF7, 0xF8, 0xFA));
                var g = row.Child as Grid;
                if (g == null || g.Children.Count == 0) continue;
                var t = g.Children[0] as TextBlock;
                if (t != null)
                {
                    t.Foreground = new SolidColorBrush(active ? CAccent : CFg);
                    t.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
        }
        private void ApplyEqCurve(double[] gains, string label)
        {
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
        private void ToggleEqOn()
        {
            _eqOn = !_eqOn;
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

        private void UpdateEqOnUi()
        {
            if (_eqOnSwitch == null) return;
            _eqOnSwitch.Background = new SolidColorBrush(_eqOn ? CAccent : Color.FromRgb(0xC7, 0xCD, 0xD3));
            if (_eqOnDot != null)
            {
                _eqOnDot.Fill = Brushes.White;
                _eqOnDot.HorizontalAlignment = _eqOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            }
            if (_eqOnText != null)
            {
                _eqOnText.Text = _eqOn ? "均衡器已开启" : "均衡器已关闭";
                _eqOnText.Foreground = new SolidColorBrush(_eqOn ? CAccent : Color.FromRgb(0x6B, 0x73, 0x7A));
            }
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
                val.Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0x60, 0x5A));
                Grid.SetRow(val, 0);
                col.Children.Add(val);
                _eqGainLabels.Add(val);

                var track = new Canvas();
                track.Background = Brushes.Transparent;
                track.Cursor = Cursors.Hand;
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
                rail.Background = new SolidColorBrush(Color.FromRgb(0xE7, 0xEA, 0xED));
                rail.IsHitTestVisible = false;
                track.Children.Add(rail);

                var fill = new Border();
                fill.Width = 4;
                fill.CornerRadius = new CornerRadius(2);
                fill.Background = new SolidColorBrush(Color.FromArgb(210, 0xC3, 0x3B, 0x2E));
                fill.IsHitTestVisible = false;
                track.Children.Add(fill);
                _eqFillBars.Add(fill);

                var thumb = new Border();
                thumb.Width = 16;
                thumb.Height = 16;
                thumb.CornerRadius = new CornerRadius(9);
                thumb.Background = Brushes.White;
                thumb.BorderBrush = new SolidColorBrush(CAccent);
                thumb.BorderThickness = new Thickness(2.5);
                thumb.IsHitTestVisible = false;
                track.Children.Add(thumb);
                _eqThumbs.Add(thumb);

                _eqBands.Children.Add(col);

                if (_eqFreqs != null)
                {
                    var f = new TextBlock();
                    f.Text = EqOfficial.Labels[i].Replace(" Hz", "").Replace(" KHz", "k");
                    f.FontSize = 9.5;
                    f.TextTrimming = TextTrimming.CharacterEllipsis;
                    f.TextAlignment = TextAlignment.Center;
                    f.Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x91, 0x99));
                    _eqFreqs.Children.Add(f);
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
                        lab.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA1, 0xA8));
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
                        line.Stroke = new SolidColorBrush(marks[i] == 0
                            ? Color.FromRgb(0xD5, 0xDA, 0xDF)
                            : Color.FromRgb(0xF0, 0xF2, 0xF4));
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
            var fxList = page.FindName("micFxList") as StackPanel;
            var btnFix = page.FindName("btnMicFix") as Border;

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
                        ? new SolidColorBrush(CAccent)
                        : new SolidColorBrush(Color.FromRgb(0xDD, 0xE0, 0xE3));
                if (muteThumb != null)
                {
                    muteThumb.HorizontalAlignment = muted ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                    muteThumb.Margin = muted ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
                }
                if (muteText != null) muteText.Text = muted ? "已静音" : "当前未静音";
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

            if (btnFix != null)
            {
                if (IsBluetooth()) btnFix.Visibility = Visibility.Collapsed;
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
            bool bound = _fxCap != null && _fxCap.Bound;
            if (fxText != null)
                fxText.Text = btMic
                    ? "蓝牙模式下麦克风走 HFP 免提通道，这里的降噪/音效开关不生效；音量与静音仍可正常调节。"
                    : (bound
                        ? "录音端点的音效通道已绑定，下面的开关直接作用在麦克风上。"
                        : "录音端点未绑定音效通道，下面的开关暂时不会生效，可先点「修复音效通道」。");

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

            if (btnFix != null) btnFix.MouseLeftButtonUp += delegate { RunRepair(); };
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
                badge.Background = new SolidColorBrush(present ? Color.FromRgb(0xEA, 0xF2, 0xED) : Color.FromRgb(0xF2, 0xF3, 0xF5));
                badgeText.Foreground = new SolidColorBrush(present ? CGreen : CMuted);
            }

            if (id != null) id.Text = present ? ShortId(_device.InstanceId) : "—";
            if (iface != null)
                iface.Text = !present ? "—"
                    : (bt ? "Bluetooth A2DP / HFP" : "USB 音频（2.4G 接收器）");
            if (drv != null) drv.Text = _device != null ? _device.DriverVersion : "—";
            if (fmt != null) fmt.Text = (_audio != null && _audio.IsAlive) ? _audio.ChannelCount + " 声道" : "—";
            if (apo != null)
                apo.Text = bt ? "蓝牙下不可用"
                    : ((_device != null && _device.ApoBound) ? "已绑定"
                        : ((_device != null && _device.ApoInstalled) ? "未绑定" : "未安装"));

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
                sw.Background = on ? new SolidColorBrush(CAccent) : new SolidColorBrush(Color.FromRgb(0xDD, 0xE0, 0xE3));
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
        private void WireMirror(FrameworkElement page)
        {
            var chipAuto = page.FindName("mirrorModeAuto") as Border;
            var chipManual = page.FindName("mirrorModeManual") as Border;
            var chipCustom = page.FindName("mirrorModeCustom") as Border;
            var tAuto = page.FindName("mirrorModeAutoText") as TextBlock;
            var tManual = page.FindName("mirrorModeManualText") as TextBlock;
            var tCustom = page.FindName("mirrorModeCustomText") as TextBlock;
            var manualPanel = page.FindName("mirrorManualPanel") as StackPanel;
            var customPanel = page.FindName("mirrorCustomPanel") as StackPanel;
            var combo = page.FindName("mirrorCombo") as ComboBox;
            var customBox = page.FindName("mirrorCustomBox") as TextBox;
            var probe = page.FindName("btnMirrorProbe") as Border;
            var probeText = page.FindName("btnMirrorProbeText") as TextBlock;
            var apply = page.FindName("btnMirrorApply") as Border;
            var current = page.FindName("mirrorCurrent") as TextBlock;
            var result = page.FindName("mirrorProbeResult") as StackPanel;
            if (chipAuto == null || combo == null) return;

            string mode = _settings.MirrorMode;
            string manual = _settings.MirrorManual;
            string custom = _settings.MirrorCustom;

            combo.Items.Clear();
            var itDirect = new ComboBoxItem { Content = "GitHub 直连", Tag = "direct" };
            combo.Items.Add(itDirect);
            foreach (string m in AppUpdate.BuiltinMirrors)
                combo.Items.Add(new ComboBoxItem { Content = AppUpdate.HostOf(m), Tag = m });
            foreach (ComboBoxItem it in combo.Items)
                if ((string)it.Tag == manual) { combo.SelectedItem = it; break; }
            if (combo.SelectedItem == null) combo.SelectedItem = itDirect;
            customBox.Text = custom;

            Action draw = delegate
            {
                SetChip(chipAuto, tAuto, mode == "auto");
                SetChip(chipManual, tManual, mode == "manual");
                SetChip(chipCustom, tCustom, mode == "custom");
                manualPanel.Visibility = mode == "manual" ? Visibility.Visible : Visibility.Collapsed;
                customPanel.Visibility = mode == "custom" ? Visibility.Visible : Visibility.Collapsed;
                if (current != null)
                {
                    if (mode == "auto") current.Text = "当前：自动测速选最快（每次下载前测速）。";
                    else if (mode == "manual") current.Text = "当前：手动 " + ComboLabel(combo) + "（不测速，直接下载）。";
                    else current.Text = "当前：自定义 " + AppUpdate.HostOf(customBox.Text) + "（不测速，直接下载）。";
                }
            };
            draw();

            chipAuto.MouseLeftButtonUp += delegate { mode = "auto"; draw(); };
            chipManual.MouseLeftButtonUp += delegate { mode = "manual"; draw(); };
            chipCustom.MouseLeftButtonUp += delegate { mode = "custom"; draw(); };
            combo.SelectionChanged += delegate { draw(); };
            customBox.TextChanged += delegate { draw(); };

            apply.MouseLeftButtonUp += delegate
            {
                if (mode == "custom" && string.IsNullOrEmpty(customBox.Text.Trim()))
                {
                    MessageBox.Show("自定义模式需要填写镜像前缀，例如 https://my-mirror.example/", "下载镜像", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string sel = (combo.SelectedItem as ComboBoxItem != null) ? (string)((ComboBoxItem)combo.SelectedItem).Tag : "direct";
                _settings.MirrorMode = mode;
                _settings.MirrorManual = sel;
                _settings.MirrorCustom = NormalizePrefix(customBox.Text);
                _settings.Save();
                AppUpdate.MirrorMode = mode;
                AppUpdate.MirrorManual = sel;
                AppUpdate.MirrorCustom = _settings.MirrorCustom;
                customBox.Text = _settings.MirrorCustom;
                draw();
                if (current != null) current.Text += "  已保存。";
            };

            probe.MouseLeftButtonUp += delegate
            {
                if (probeText.Text == "测速中…") return;
                probeText.Text = "测速中…";
                result.Children.Clear();
                AppUpdate.MirrorCustom = NormalizePrefix(customBox.Text);
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    List<AppUpdate.Channel> chans = AppUpdate.ProbeAllMirrors();
                    _win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        probeText.Text = "一键测速";
                        result.Children.Clear();
                        bool first = true;
                        foreach (AppUpdate.Channel ch in chans)
                        {
                            string speed = ch.Kbps > 0 ? Math.Round(ch.Kbps) + " KB/s" : "不可用";
                            var tb = new TextBlock
                            {
                                Text = (first && ch.Kbps > 0 ? "★ " : "") + ch.Label + "　" + speed,
                                FontSize = 11.5,
                                Margin = new Thickness(0, 3, 0, 0),
                                Foreground = new SolidColorBrush(first && ch.Kbps > 0 ? CAccent : Color.FromRgb(0x5F, 0x66, 0x6C)),
                                FontWeight = first && ch.Kbps > 0 ? FontWeights.SemiBold : FontWeights.Normal
                            };
                            result.Children.Add(tb);
                            if (ch.Kbps > 0) first = false;
                        }
                        if (result.Children.Count == 0)
                            result.Children.Add(new TextBlock { Text = "没有测到可用镜像。", FontSize = 11.5, Foreground = new SolidColorBrush(CMuted) });
                    }));
                });
            };
        }

        private static string ComboLabel(ComboBox combo)
        {
            var it = combo.SelectedItem as ComboBoxItem;
            return it == null ? "" : (string)it.Content;
        }

        private static string NormalizePrefix(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return "";
            if (!s.EndsWith("/")) s += "/";
            return s;
        }

        private void SetChip(Border chip, TextBlock text, bool on)
        {
            chip.Background = new SolidColorBrush(on ? CAccent : Color.FromRgb(0xF2, 0xF3, 0xF5));
            text.Foreground = new SolidColorBrush(on ? Colors.White : Color.FromRgb(0x18, 0x1B, 0x1E));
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

        // 启动后自动检查一次（静默，失败不打扰）
        private void StartUpdateWatch()
        {
            var tick = new DispatcherTimer();
            tick.Interval = TimeSpan.FromMilliseconds(500);
            tick.Tick += delegate { RefreshUpdateUi(); };
            tick.Start();

            var once = new DispatcherTimer();
            once.Interval = TimeSpan.FromSeconds(4);
            once.Tick += delegate { once.Stop(); AutoCheckUpdate(); };
            once.Start();
        }

        private void AutoCheckUpdate()
        {
            lock (_updLock) { if (_updPct >= 0) return; }
            var t = new Thread(new ThreadStart(delegate
            {
                AppUpdate.Release r = null;
                try { r = AppUpdate.Fetch(); } catch { return; }
                if (r == null || r.Version == null) return;
                Version cur = Assembly.GetExecutingAssembly().GetName().Version;
                if (r.Version > cur)
                {
                    lock (_updLock) { if (_updLatest == null) _updLatest = r; }
                }
            }));
            t.IsBackground = true;
            t.Start();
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
                string hint = "检查更新失败，直连与镜像都没能取到版本信息。\n\n";
                if (err.IndexOf("403", StringComparison.Ordinal) >= 0)
                    hint = "GitHub 接口返回 403（匿名访问每小时 60 次，已用尽），镜像也没能接上。换个网络或过一小时再试。\n\n";
                MessageBox.Show(hint + err,
                    "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Version cur = Assembly.GetExecutingAssembly().GetName().Version;
            if (r == null || r.Version == null)
            {
                MessageBox.Show("没有从 GitHub 获取到可用的版本信息。",
                    "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (r.Version <= cur)
            {
                lock (_updLock) { _updCheckedText = "已是最新版本 v" + cur.ToString(3); }
                RefreshUpdateUi();
                MessageBox.Show("已是最新版本 v" + cur.ToString(3) + "。",
                    "检查更新", MessageBoxButton.OK, MessageBoxImage.Information);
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
            }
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
            int pct; AppUpdate.Release r; string err; string staticText; double kbps;
            lock (_updLock) { pct = _updPct; r = _updLatest; err = _updError; staticText = _updCheckedText; kbps = _updKbps; }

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
                string spd = kbps >= 1 ? (kbps >= 1024 ? (kbps / 1024).ToString("0.0") + " MB/s" : Math.Round(kbps) + " KB/s") : "测速中";
                pill = "下载 " + pct + "%";
                tip = "正在后台下载 v" + ver + "（" + pct + "% · " + spd + "），已自动选择最快的镜像，关掉窗口也会继续";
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
            card.Background = Brushes.White;
            card.CornerRadius = new CornerRadius(16);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1));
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
            t.Foreground = new SolidColorBrush(CFg);
            sp.Children.Add(t);

            var s = new TextBlock();
            s.Text = sub;
            s.FontSize = 11;
            s.Foreground = new SolidColorBrush(CFaint);
            s.Margin = new Thickness(0, 6, 0, 12);
            sp.Children.Add(s);

            var box = new Border();
            box.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF8, 0xFA));
            box.CornerRadius = new CornerRadius(9);
            box.Padding = new Thickness(10, 0, 10, 0);
            box.Height = 38;
            var input = new TextBox();
            input.Text = value ?? "";
            input.BorderThickness = new Thickness(0);
            input.Background = Brushes.Transparent;
            input.FontSize = 12.5;
            input.Foreground = new SolidColorBrush(CFg);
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
        private void ShowUpdateDialog(AppUpdate.Release r)
        {
            Version cur = Assembly.GetExecutingAssembly().GetName().Version;

            var dlg = new Window();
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
            card.Width = 460;
            card.Margin = new Thickness(18);
            card.Background = Brushes.White;
            card.CornerRadius = new CornerRadius(18);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1));
            card.Padding = new Thickness(24, 22, 24, 16);

            var shadow = new System.Windows.Media.Effects.DropShadowEffect();
            shadow.BlurRadius = 34;
            shadow.ShadowDepth = 10;
            shadow.Direction = 270;
            shadow.Opacity = 0.24;
            shadow.Color = Colors.Black;

            var sp = new StackPanel();

            var head = new StackPanel();
            var title = new TextBlock();
            title.Text = "发现新版本 v" + r.Version.ToString(3);
            title.FontSize = 16.5;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = new SolidColorBrush(CFg);
            var meta = new TextBlock();
            meta.Text = "当前 v" + cur.ToString(3) + "   →   GitHub 最新 v" + r.Version.ToString(3);
            meta.FontSize = 11;
            meta.Foreground = new SolidColorBrush(CFaint);
            meta.Margin = new Thickness(0, 5, 0, 0);
            head.Children.Add(title);
            head.Children.Add(meta);
            head.Margin = new Thickness(0, 0, 0, 14);
            sp.Children.Add(head);

            string notes = TrimNotes(r.Notes);
            if (notes.Length > 0)
            {
                var box = new Border();
                box.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF8, 0xFA));
                box.CornerRadius = new CornerRadius(10);
                box.Padding = new Thickness(14, 12, 14, 12);
                box.Margin = new Thickness(0, 0, 0, 16);
                var nt = new TextBlock();
                nt.Text = notes;
                nt.FontSize = 11.5;
                nt.LineHeight = 19;
                nt.Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x66, 0x6C));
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
            status.Foreground = new SolidColorBrush(CAccent);
            status.Margin = new Thickness(2, 0, 0, 10);
            status.Visibility = Visibility.Collapsed;
            sp.Children.Add(status);

            // 下载进度区：点下载后弹窗保持打开，实时显示百分比与速度
            var progPanel = new StackPanel();
            progPanel.Visibility = Visibility.Collapsed;
            progPanel.Margin = new Thickness(0, 0, 0, 12);
            var progText = new TextBlock();
            progText.Text = "准备下载…";
            progText.FontSize = 11.5;
            progText.Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x66, 0x6C));
            progText.Margin = new Thickness(2, 0, 0, 8);
            progPanel.Children.Add(progText);
            var progBar = new System.Windows.Controls.ProgressBar();
            progBar.Height = 8;
            progBar.Minimum = 0;
            progBar.Maximum = 100;
            progBar.Foreground = new SolidColorBrush(CAccent);
            progBar.Background = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1));
            progBar.BorderThickness = new Thickness(0);
            progPanel.Children.Add(progBar);
            sp.Children.Add(progPanel);

            Border bNow = DialogOption("\uE896", "下载并安装", "弹窗内实时显示进度，下载完成后一键安装", true);
            sp.Children.Add(bNow);

            Border bInstall = DialogOption("\uE7B8", "立即安装", "下载完成，安装后自动重启到新版本", true);
            bInstall.Visibility = Visibility.Collapsed;
            sp.Children.Add(bInstall);

            var later = new TextBlock();
            later.Text = "稍后再说";
            later.FontSize = 11.5;
            later.Foreground = new SolidColorBrush(CFaint);
            later.HorizontalAlignment = HorizontalAlignment.Center;
            later.Margin = new Thickness(0, 2, 0, 4);
            later.Cursor = Cursors.Hand;
            later.MouseLeftButtonUp += delegate { dlg.Close(); };
            sp.Children.Add(later);

            card.Child = sp;
            AttachCard(dlg, card, shadow);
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
                int pct; double kbps; string file; string err;
                lock (_updLock) { pct = _updPct; kbps = _updKbps; file = _updFile; err = _updError; }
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
                    progBar.Visibility = Visibility.Collapsed;
                    progText.Text = "下载失败：" + err;
                    progText.Foreground = new SolidColorBrush(CAccent);
                    bNow.Visibility = Visibility.Visible;
                    return;
                }
                if (pct >= 0)
                {
                    string spd = kbps >= 1 ? (kbps >= 1024 ? (kbps / 1024).ToString("0.0") + " MB/s" : Math.Round(kbps) + " KB/s") : "测速中";
                    progText.Text = "正在下载 v" + r.Version.ToString(3) + " … " + pct + "% · " + spd;
                    progBar.Value = pct;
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
                progBar.Visibility = Visibility.Visible;
                progText.Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x66, 0x6C));
                progText.Text = "正在选择最快的镜像…";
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
            Color bg = primary ? CAccent : Colors.White;
            Color bgHover = primary ? Color.FromRgb(0xAF, 0x32, 0x26) : Color.FromRgb(0xF2, 0xF3, 0xF5);
            Color fg = primary ? Colors.White : CFg;

            var b = new Border();
            b.CornerRadius = new CornerRadius(9);
            b.Padding = new Thickness(20, 8, 20, 8);
            b.MinWidth = 84;
            b.Background = new SolidColorBrush(bg);
            b.BorderThickness = new Thickness(primary ? 0 : 1);
            if (!primary) b.BorderBrush = new SolidColorBrush(Color.FromRgb(0xDD, 0xE0, 0xE4));
            b.Cursor = Cursors.Hand;

            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 12.5;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = new SolidColorBrush(fg);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;

            b.MouseEnter += delegate { b.Background = new SolidColorBrush(bgHover); };
            b.MouseLeave += delegate { b.Background = new SolidColorBrush(bg); };
            return b;
        }

        private static Border DialogOption(string glyph, string title, string sub, bool primary)
        {
            Color bg = primary ? CAccent : Color.FromRgb(0xF5, 0xF6, 0xF8);
            Color bgHover = primary ? Color.FromRgb(0xAF, 0x32, 0x26) : Color.FromRgb(0xEC, 0xEE, 0xF1);
            Color fg = primary ? Colors.White : CFg;
            Color subFg = primary ? Color.FromRgb(0xF6, 0xD9, 0xD5) : CFaint;

            var b = new Border();
            b.CornerRadius = new CornerRadius(12);
            b.Padding = new Thickness(14, 12, 14, 12);
            b.Margin = new Thickness(0, 0, 0, 10);
            b.Background = new SolidColorBrush(bg);
            b.BorderThickness = new Thickness(primary ? 0 : 1);
            if (!primary) b.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE6, 0xE8, 0xEB));
            b.Cursor = Cursors.Hand;

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var icon = new Border();
            icon.Width = 30;
            icon.Height = 30;
            icon.CornerRadius = new CornerRadius(8);
            icon.Background = new SolidColorBrush(primary
                ? Color.FromArgb(48, 255, 255, 255)
                : Color.FromRgb(0xEE, 0xF0, 0xF3));
            icon.VerticalAlignment = VerticalAlignment.Center;

            var gi = new TextBlock();
            gi.Text = glyph;
            gi.FontFamily = new FontFamily("Segoe MDL2 Assets");
            gi.FontSize = 13;
            gi.Foreground = new SolidColorBrush(fg);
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
            t.Foreground = new SolidColorBrush(fg);

            var s = new TextBlock();
            s.Text = sub;
            s.FontSize = 10.5;
            s.Margin = new Thickness(0, 4, 0, 0);
            s.TextWrapping = TextWrapping.Wrap;
            s.Foreground = new SolidColorBrush(subFg);

            sp.Children.Add(t);
            sp.Children.Add(s);
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            b.Child = g;
            b.MouseEnter += delegate { b.Background = new SolidColorBrush(bgHover); };
            b.MouseLeave += delegate { b.Background = new SolidColorBrush(bg); };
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
            back.Background = Brushes.White;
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
            card.Background = Brushes.White;
            card.CornerRadius = new CornerRadius(18);
            card.BorderThickness = new Thickness(1);
            card.BorderBrush = new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF1));
            card.Padding = new Thickness(24, 22, 24, 16);

            var shadow = new System.Windows.Media.Effects.DropShadowEffect();
            shadow.BlurRadius = 34;
            shadow.ShadowDepth = 10;
            shadow.Direction = 270;
            shadow.Opacity = 0.24;
            shadow.Color = Colors.Black;

            var sp = new StackPanel();

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badge = new Border();
            badge.Width = 38;
            badge.Height = 38;
            badge.CornerRadius = new CornerRadius(19);
            badge.Background = new SolidColorBrush(CAccentSoft);
            badge.VerticalAlignment = VerticalAlignment.Top;
            var bIcon = new TextBlock();
            bIcon.Text = "\uE7E8";
            bIcon.FontFamily = new FontFamily("Segoe MDL2 Assets");
            bIcon.FontSize = 16;
            bIcon.Foreground = new SolidColorBrush(CAccent);
            bIcon.HorizontalAlignment = HorizontalAlignment.Center;
            bIcon.VerticalAlignment = VerticalAlignment.Center;
            badge.Child = bIcon;
            Grid.SetColumn(badge, 0);
            head.Children.Add(badge);

            var headText = new StackPanel();
            headText.Margin = new Thickness(12, 0, 0, 0);
            var title = new TextBlock();
            title.Text = "关闭竹林鸟朱雀 Hub？";
            title.FontSize = 16.5;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = new SolidColorBrush(CFg);
            var desc = new TextBlock();
            desc.Text = "音效与音量设置保存在驱动中，关闭程序不会丢失。";
            desc.FontSize = 11;
            desc.Foreground = new SolidColorBrush(CFaint);
            desc.TextWrapping = TextWrapping.Wrap;
            desc.Margin = new Thickness(0, 5, 0, 0);
            headText.Children.Add(title);
            headText.Children.Add(desc);
            Grid.SetColumn(headText, 1);
            head.Children.Add(headText);

            head.Margin = new Thickness(0, 0, 0, 20);
            sp.Children.Add(head);

            _dlgExit = false;
            _dlgTray = false;

            Border bTray = DialogOption("\uE921", "最小化到后台", "窗口收进系统托盘，音量与音效继续在后台生效", true);
            bTray.MouseLeftButtonUp += delegate { _dlgTray = true; dlg.Close(); };
            sp.Children.Add(bTray);

            Border bExit = DialogOption("\uE7E8", "退出应用", "结束进程，耳机保持驱动中的当前音效与音量", false);
            bExit.MouseLeftButtonUp += delegate { _dlgExit = true; dlg.Close(); };
            sp.Children.Add(bExit);

            var cancel = new TextBlock();
            cancel.Text = "取消";
            cancel.FontSize = 11.5;
            cancel.Foreground = new SolidColorBrush(CFaint);
            cancel.HorizontalAlignment = HorizontalAlignment.Center;
            cancel.Margin = new Thickness(0, 4, 0, 2);
            cancel.Cursor = Cursors.Hand;
            cancel.MouseEnter += delegate { cancel.Foreground = new SolidColorBrush(CAccent); };
            cancel.MouseLeave += delegate { cancel.Foreground = new SolidColorBrush(CFaint); };
            cancel.MouseLeftButtonUp += delegate { dlg.Close(); };
            sp.Children.Add(cancel);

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
        private void RunRepair()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string drv = IOPath.GetFullPath(IOPath.Combine(baseDir, @"..\..\driver"));
            string log = IOPath.Combine(IOPath.GetTempPath(), "zhub-repair-live.log");
            try { if (File.Exists(log)) File.Delete(log); } catch { }

            var dlg = new Window();
            dlg.Title = "修复音效";
            dlg.Width = 580; dlg.Height = 480;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            dlg.Owner = _win;
            dlg.ResizeMode = ResizeMode.NoResize;
            dlg.Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF6, 0xF7));

            var root = new StackPanel { Margin = new Thickness(20) };
            root.Children.Add(new TextBlock { Text = "修复音效", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x1B, 0x1E)) });
            var step = new TextBlock { Text = "准备…", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x66, 0x6C)), Margin = new Thickness(0, 10, 0, 6) };
            root.Children.Add(step);
            var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 8, Value = 0 };
            root.Children.Add(bar);
            var logBox = new TextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 260,
                Margin = new Thickness(0, 12, 0, 0),
                FontSize = 11,
                Background = new SolidColorBrush(Colors.White),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE6, 0xE8, 0xEB))
            };
            root.Children.Add(logBox);
            var closeText = new TextBlock { Text = "修复中…", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x91, 0x99)) };
            var closeBtn = new Border { Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF3, 0xF5)), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Child = closeText };
            root.Children.Add(closeBtn);
            dlg.Content = root;

            bool running = true;
            closeBtn.MouseLeftButtonUp += delegate { if (!running) dlg.Close(); };

            Action<string> handle = delegate(string line)
            {
                if (line == null) return;
                if (line.StartsWith("#STEP "))
                {
                    string rest = line.Substring(6);
                    int sp = rest.IndexOf(' ');
                    if (sp > 0) { int n; int.TryParse(rest.Substring(0, sp), out n); bar.Value = n; step.Text = rest.Substring(sp + 1); }
                }
                else if (line.StartsWith("#DONE "))
                {
                    string rest = line.Substring(6);
                    bool ok = rest.StartsWith("ok");
                    int sp = rest.IndexOf(' ');
                    string msg = sp > 0 ? rest.Substring(sp + 1) : rest;
                    bar.Value = 8;
                    step.Text = ok ? "修复完成" : "修复未完成";
                    logBox.AppendText(msg + "\n");
                    logBox.ScrollToEnd();
                    running = false;
                    closeText.Text = "关闭";
                    closeText.Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x1B, 0x1E));
                    closeBtn.Cursor = System.Windows.Input.Cursors.Hand;
                }
                else
                {
                    logBox.AppendText(line + "\n");
                    logBox.ScrollToEnd();
                }
            };

            if (FxStore.IsElevated())
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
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
                    MessageBox.Show("启动修复失败：" + ex.Message, "竹林鸟朱雀 Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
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
                        if (running)
                        {
                            running = false;
                            closeText.Text = "关闭";
                            closeText.Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x1B, 0x1E));
                            closeBtn.Cursor = System.Windows.Input.Cursors.Hand;
                        }
                        Refresh();
                    }
                };
                timer.Start();
            }

            dlg.ShowDialog();
            Refresh();
            SelectNav(1);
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
            b.CornerRadius = new CornerRadius(8);
            b.Padding = new Thickness(12, 7, 12, 7);
            b.Background = new SolidColorBrush(active ? CAccentSoft : Color.FromRgb(0xF2, 0xF3, 0xF5));
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 12;
            t.Foreground = new SolidColorBrush(active ? CAccent : CFg);
            if (active) t.FontWeight = FontWeights.SemiBold;
            b.Child = t;
            b.Cursor = Cursors.Hand;
            return b;
        }

        private static Border Switch(bool on)
        {
            var b = new Border();
            b.Width = 40; b.Height = 22; b.CornerRadius = new CornerRadius(11);
            b.Background = new SolidColorBrush(on ? CAccent : Color.FromRgb(0xDD, 0xE0, 0xE3));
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
