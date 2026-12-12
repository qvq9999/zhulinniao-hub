using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ZhubHub
{
    // 概览均衡器卡片管理：显示列表（官方/自定义）、拖拽排序、移除、添加与导入，上限 12 张。
    // 移除只影响概览显示，曲线本身保留在均衡器页 / 我的曲线里。
    internal sealed partial class MainUi
    {
        private TextBlock _ovManageBtn;
        private TextBlock _ovEqHint;
        private bool _ovManage;
        private List<KeyValuePair<string, string>> _ovCards;
        private int _ovDragIndex = -1;
        private bool _ovDragMoved;
        private Point _ovDragStart;
        // 拖动排序：卡片留在网格里跟随鼠标，其余卡片用 TranslateTransform 做位移补间
        private Border _dndCard;
        private bool _dndActive;
        private int _dndOrig;
        private Point _dndGrab;
        private Point _dndBase;
        private TranslateTransform _dndTt;
        private ScaleTransform _dndScale;
        private bool _ovHostWired;
        private bool _ovPickerNonModal;

        private const int OvCardMax = 12;

        private static int OfficialIndex(string name)
        {
            for (int i = 0; i < EqOfficial.Names.Length; i++) if (EqOfficial.Names[i] == name) return i;
            return -1;
        }

        // 读设置里的显示列表并校验（改名/删除后的失效条目丢弃）；没存过 = 默认 12 官方
        private void EnsureOvCards()
        {
            if (_ovCards != null) return;
            _ovCards = new List<KeyValuePair<string, string>>();
            foreach (var kv in _settings.OvCards)
            {
                if (_ovCards.Count >= OvCardMax) break;
                bool ok = kv.Key == "official" ? OfficialIndex(kv.Value) >= 0 : (kv.Key == "custom" && _settings.HasCustom(kv.Value));
                if (!ok) continue;
                bool dup = false;
                foreach (var e in _ovCards) if (e.Key == kv.Key && e.Value == kv.Value) { dup = true; break; }
                if (!dup) _ovCards.Add(kv);
            }
            if (_ovCards.Count == 0)
                for (int i = 0; i < EqOfficial.Count; i++)
                    _ovCards.Add(new KeyValuePair<string, string>("official", EqOfficial.Names[i]));
        }

        private void SaveOvCards()
        {
            _settings.OvCards = new List<KeyValuePair<string, string>>(_ovCards);
            _settings.Save();
        }

        private void ApplyOvManageUi()
        {
            if (_ovManageBtn != null)
            {
                _ovManageBtn.Text = _ovManage ? "完成" : "管理";
                _ovManageBtn.Foreground = new SolidColorBrush(_ovManage ? CAccent : CMuted);
                _ovManageBtn.FontWeight = _ovManage ? FontWeights.SemiBold : FontWeights.Normal;
            }
            RefreshOvHint();
        }

        // 提示行三态：管理操作说明 > 联动状态 > 默认说明（标签里不再塞联动后缀，避免挤到开关）
        internal void RefreshOvHint()
        {
            if (_ovEqHint == null) return;
            if (_ovManage)
            {
                _ovEqHint.Text = "拖动卡片排序 · 点 × 从概览移除 · 最多 12 张";
                _ovEqHint.Foreground = new SolidColorBrush(CFaint);
                return;
            }
            if (_gameActiveExe != null)
            {
                string disp = _gameActiveExe;
                foreach (var kv in _settings.GameBinds)
                    if (string.Equals(kv.Key, _gameActiveExe, StringComparison.OrdinalIgnoreCase))
                    {
                        string d = BindField(kv.Value, 1);
                        if (d.Length > 0) disp = d;
                        break;
                    }
                _ovEqHint.Text = "自动切换中 · " + disp + " → " + _settings.EqPreset;
                _ovEqHint.Foreground = new SolidColorBrush(CAccent);
                return;
            }
            _ovEqHint.Text = "点一下换整套曲线，立即写入耳机";
            _ovEqHint.Foreground = new SolidColorBrush(CFaint);
        }

        private void ToggleOvManage()
        {
            _ovManage = !_ovManage;
            _ovDragIndex = -1;
            _ovDragMoved = false;
            ApplyOvManageUi();
            BuildOverviewEq();
        }

        private void BuildOvTiles(UniformGrid host, bool bt)
        {
            // 重建前先收掉进行中的拖动，避免旧卡片与新列表叠在一起（曾经出现重复图标的原因）
            if (_dndCard != null)
            {
                var old = _dndCard;
                _dndCard = null;
                _dndActive = false;
                _ovDragIndex = -1;
                _dndTt = null;
                _dndScale = null;
                old.RenderTransform = null;
                old.Effect = null;
                old.Opacity = 1;
                Panel.SetZIndex(old, 0);
            }
            host.Children.Clear();
            EnsureOvCards();
            for (int i = 0; i < _ovCards.Count; i++)
            {
                var kv = _ovCards[i];
                int idx = i;
                string kind = kv.Key, name = kv.Value;
                bool active = _settings.EqPreset == name;
                int oi = kind == "official" ? OfficialIndex(name) : -1;

                var b = new Border();
                b.CornerRadius = new CornerRadius(12);
                b.Padding = new Thickness(6, 8, 6, 7);
                b.Margin = new Thickness(0, 0, 8, 8);
                b.Background = new SolidColorBrush(active ? CAccent : Color.FromRgb(0xF7, 0xF9, 0xFC));
                b.BorderThickness = new Thickness(1);
                b.BorderBrush = new SolidColorBrush(active ? CAccent : CLine);
                b.Cursor = _ovManage ? Cursors.SizeAll : (bt ? Cursors.Arrow : Cursors.Hand);

                var sp = new StackPanel();
                sp.HorizontalAlignment = HorizontalAlignment.Center;
                FrameworkElement icon;
                if (oi >= 0)
                {
                    icon = Icon(oi < EqIconKeys.Length ? EqIconKeys[oi] : null, 28, active ? Colors.White : CMuted);
                }
                else
                {
                    // 自定义曲线用滑杆线稿字形，与官方游戏线稿区分
                    var g = new TextBlock();
                    g.Text = "";
                    g.FontFamily = new FontFamily("Segoe MDL2 Assets");
                    g.FontSize = 24;
                    g.Foreground = new SolidColorBrush(active ? Colors.White : CMuted);
                    icon = g;
                }
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                sp.Children.Add(icon);

                var t = new TextBlock();
                t.Text = name;
                t.FontSize = 12;
                t.Margin = new Thickness(0, 7, 0, 0);
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.TextAlignment = TextAlignment.Center;
                t.Foreground = new SolidColorBrush(active ? Colors.White : CFg);
                if (active) t.FontWeight = FontWeights.SemiBold;
                sp.Children.Add(t);

                if (_ovManage)
                {
                    var grid = new Grid();
                    grid.Children.Add(sp);

                    // 移动把手：一眼看出这张卡可以拖
                    var grip = new TextBlock();
                    grip.Text = "\u283F";
                    grip.FontSize = 12;
                    grip.Foreground = new SolidColorBrush(active ? Colors.White : CMuted);
                    grip.HorizontalAlignment = HorizontalAlignment.Left;
                    grip.VerticalAlignment = VerticalAlignment.Top;
                    grip.Margin = new Thickness(2, -2, 0, 0);
                    grip.Opacity = active ? 0.75 : 0.85;
                    grip.IsHitTestVisible = false;
                    grid.Children.Add(grip);

                    var badge = new Border();
                    badge.Width = 18; badge.Height = 18;
                    badge.CornerRadius = new CornerRadius(9);
                    badge.Background = new SolidColorBrush(Color.FromArgb(0xE6, 0xC0, 0x39, 0x2B));
                    badge.HorizontalAlignment = HorizontalAlignment.Right;
                    badge.VerticalAlignment = VerticalAlignment.Top;
                    badge.Margin = new Thickness(0, -2, -2, 0);
                    badge.Cursor = Cursors.Hand;
                    var bx = new TextBlock();
                    bx.Text = "";
                    bx.FontFamily = new FontFamily("Segoe MDL2 Assets");
                    bx.FontSize = 8;
                    bx.Foreground = Brushes.White;
                    bx.HorizontalAlignment = HorizontalAlignment.Center;
                    bx.VerticalAlignment = VerticalAlignment.Center;
                    badge.Child = bx;
                    badge.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        e.Handled = true;
                        RemoveOvCard(idx);
                    };
                    grid.Children.Add(badge);
                    b.Child = grid;
                    b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        if (_dndCard != null) return;
                        _dndCard = b;
                        _dndActive = false;
                        _dndOrig = host.Children.IndexOf(b);
                        _dndGrab = e.GetPosition(b);
                        _ovDragStart = e.GetPosition(host);
                        host.CaptureMouse();
                        e.Handled = true;
                    };
                }
                else
                {
                    b.Child = sp;
                    b.MouseLeftButtonUp += delegate
                    {
                        if (bt) return;
                        if (kind == "official") { int o2 = OfficialIndex(name); if (o2 >= 0) ApplyEqPreset(o2); }
                        else LoadEqCustom(name);
                    };
                }
                if (bt && !_ovManage) b.Opacity = 0.45;
                host.Children.Add(b);
            }

            if (_ovManage && _ovCards.Count < OvCardMax)
            {
                var add = new Border();
                add.CornerRadius = new CornerRadius(12);
                add.Padding = new Thickness(6, 8, 6, 7);
                add.Margin = new Thickness(0, 0, 8, 8);
                add.Background = new SolidColorBrush(Color.FromRgb(0xFB, 0xFC, 0xFE));
                add.BorderThickness = new Thickness(1);
                add.BorderBrush = new SolidColorBrush(CLine);
                add.Cursor = Cursors.Hand;
                var asp = new StackPanel();
                asp.HorizontalAlignment = HorizontalAlignment.Center;
                var plus = new TextBlock();
                plus.Text = "";
                plus.FontFamily = new FontFamily("Segoe MDL2 Assets");
                plus.FontSize = 20;
                plus.Foreground = new SolidColorBrush(CMuted);
                plus.HorizontalAlignment = HorizontalAlignment.Center;
                asp.Children.Add(plus);
                var at = new TextBlock();
                at.Text = "添加曲线";
                at.FontSize = 11;
                at.Margin = new Thickness(0, 7, 0, 0);
                at.Foreground = new SolidColorBrush(CMuted);
                at.HorizontalAlignment = HorizontalAlignment.Center;
                asp.Children.Add(at);
                add.Child = asp;
                add.MouseLeftButtonUp += delegate { OpenOvAddPicker(); };
                host.Children.Add(add);
            }

            if (!_ovHostWired)
            {
                host.MouseMove += OvHostMove;
                host.MouseLeftButtonUp += OvHostUp;
                _ovHostWired = true;
            }
        }

        // ── 拖动排序 ────────────────────────────────────────────────────────
        // 参考社区常见的 "shuffle on drag" 做法：被拖的卡片留在网格里，只用
        // TranslateTransform 跟着鼠标走；目标格一变就把它在 Children 里换位，
        // 其余卡片按「旧位置 → 新位置」做一次位移补间（FLIP），看起来就是被挤开的。
        private void OvHostMove(object sender, MouseEventArgs e)
        {
            if (!_ovManage) return;
            var host = sender as UniformGrid;
            if (host == null || _dndCard == null) return;
            Point p = e.GetPosition(host);
            if (!_dndActive)
            {
                if (Math.Abs(p.X - _ovDragStart.X) < 6 && Math.Abs(p.Y - _ovDragStart.Y) < 6) return;
                BeginDnd(host);
            }
            if (!_dndActive) return;
            MoveDnd(host, p);
        }

        // 某个格子的左上角（host 坐标）；UniformGrid 等分，直接按行列算，不受 RenderTransform 干扰
        private Point SlotOrigin(UniformGrid host, int index)
        {
            int cols = host.Columns > 0 ? host.Columns : 3;
            int rows = (host.Children.Count + cols - 1) / cols;
            if (rows < 1) rows = 1;
            double cw = host.ActualWidth / cols, ch = host.ActualHeight / rows;
            if (index < 0) index = 0;
            return new Point((index % cols) * cw, (index / cols) * ch);
        }

        private void BeginDnd(UniformGrid host)
        {
            var card = _dndCard;
            if (card == null) return;
            int at = host.Children.IndexOf(card);
            if (at < 0) { _dndCard = null; return; }

            _dndActive = true;
            _dndOrig = at;
            _ovDragIndex = at;
            _ovDragMoved = true;
            _dndBase = SlotOrigin(host, at);

            _dndScale = new ScaleTransform(1, 1);
            _dndTt = new TranslateTransform(0, 0);
            var tg = new TransformGroup();
            tg.Children.Add(_dndScale);
            tg.Children.Add(_dndTt);
            card.RenderTransformOrigin = new Point(0.5, 0.5);
            card.RenderTransform = tg;
            Panel.SetZIndex(card, 1000);
            card.Opacity = 0.97;

            var grow = new System.Windows.Media.Animation.DoubleAnimation(1.0, 1.045, TimeSpan.FromMilliseconds(120));
            grow.EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            _dndScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            _dndScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);

            var sh = new System.Windows.Media.Effects.DropShadowEffect();
            sh.Color = Color.FromRgb(0x1F, 0x33, 0x52);
            sh.BlurRadius = 22;
            sh.ShadowDepth = 7;
            sh.Direction = 270;
            sh.Opacity = 0.24;
            card.Effect = sh;
        }

        private void MoveDnd(UniformGrid host, Point p)
        {
            if (_dndCard == null || _dndTt == null) return;
            ApplyDndOffset(p);

            double cx = p.X - _dndGrab.X + _dndCard.ActualWidth / 2;
            double cy = p.Y - _dndGrab.Y + _dndCard.ActualHeight / 2;
            int target = NearestSlot(host, cx, cy);
            if (target >= 0 && target != _ovDragIndex)
            {
                ReorderDnd(host, target);
                // 换格后基准原点变了，按同一鼠标位置重新贴合，视觉上不会跳
                ApplyDndOffset(p);
            }
        }

        private void ApplyDndOffset(Point p)
        {
            _dndTt.X = p.X - _dndGrab.X - _dndBase.X;
            _dndTt.Y = p.Y - _dndGrab.Y - _dndBase.Y;
        }

        private int NearestSlot(UniformGrid host, double cx, double cy)
        {
            int cols = host.Columns > 0 ? host.Columns : 3;
            int count = _ovCards.Count;
            int rows = (host.Children.Count + cols - 1) / cols;
            if (rows < 1) rows = 1;
            double cw = host.ActualWidth / cols, ch = host.ActualHeight / rows;
            int best = -1;
            double bd = double.MaxValue;
            for (int i = 0; i < count; i++)
            {
                double x = (i % cols) * cw + cw / 2;
                double y = (i / cols) * ch + ch / 2;
                double d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        // 换位：只改 Children 里的先后顺序，其余元素不重建；随后给它们补偿位移并补间到 0
        private void ReorderDnd(UniformGrid host, int target)
        {
            var card = _dndCard;
            if (card == null) return;
            if (target < 0) target = 0;
            if (target > _ovCards.Count - 1) target = _ovCards.Count - 1;
            if (target == _ovDragIndex) return;

            var kids = new List<FrameworkElement>();
            var olds = new Dictionary<FrameworkElement, Point>();
            foreach (UIElement el in host.Children)
            {
                var fe = el as FrameworkElement;
                if (fe == null) continue;
                kids.Add(fe);
                olds[fe] = fe.TranslatePoint(new Point(0, 0), host);
            }

            host.Children.RemoveAt(_ovDragIndex);
            host.Children.Insert(target, card);
            var kv = _ovCards[_ovDragIndex];
            _ovCards.RemoveAt(_ovDragIndex);
            _ovCards.Insert(target, kv);
            _ovDragIndex = target;
            host.UpdateLayout();

            _dndBase = SlotOrigin(host, target);

            foreach (var fe in kids)
            {
                if (object.ReferenceEquals(fe, card)) continue;
                Point old;
                if (!olds.TryGetValue(fe, out old)) continue;
                var keep = fe.RenderTransform;
                fe.RenderTransform = null;
                Point np = fe.TranslatePoint(new Point(0, 0), host);
                double dx = old.X - np.X, dy = old.Y - np.Y;
                if (Math.Abs(dx) < 0.4 && Math.Abs(dy) < 0.4)
                {
                    fe.RenderTransform = keep;
                    continue;
                }
                var tt = new TranslateTransform(dx, dy);
                fe.RenderTransform = tt;
                var ax = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(230));
                ax.EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                var ay = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(230));
                ay.EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                tt.BeginAnimation(TranslateTransform.XProperty, ax);
                tt.BeginAnimation(TranslateTransform.YProperty, ay);
            }
        }

        // 松手：卡片吸附回当前格子，放大和投影一起收回
        private void EndDnd(UniformGrid host)
        {
            var card = _dndCard;
            if (card == null) return;

            bool moved = _dndActive && _ovDragIndex >= 0 && _ovDragIndex != _dndOrig;
            bool wasActive = _dndActive;
            _dndCard = null;
            _dndActive = false;
            _ovDragIndex = -1;
            _ovDragMoved = false;

            var tt = _dndTt;
            var scale = _dndScale;
            _dndTt = null;
            _dndScale = null;

            if (!wasActive || tt == null || scale == null)
            {
                FinishDndVisual(card, scale, tt);
                if (moved) SaveOvCards();
                return;
            }

            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            var ax = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(190));
            ax.EasingFunction = ease;
            var ay = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(190));
            ay.EasingFunction = ease;
            var sx = new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(190));
            sx.EasingFunction = ease;
            var sy = new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(190));
            sy.EasingFunction = ease;

            ax.Completed += delegate { FinishDndVisual(card, scale, tt); };
            tt.BeginAnimation(TranslateTransform.XProperty, ax);
            tt.BeginAnimation(TranslateTransform.YProperty, ay);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            Panel.SetZIndex(card, 0);

            if (moved) SaveOvCards();
        }

        private void FinishDndVisual(Border card, ScaleTransform scale, TranslateTransform tt)
        {
            if (card == null) return;
            if (tt != null)
            {
                tt.BeginAnimation(TranslateTransform.XProperty, null);
                tt.BeginAnimation(TranslateTransform.YProperty, null);
            }
            if (scale != null)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
            card.RenderTransform = null;
            card.Effect = null;
            card.Opacity = 1;
        }

        private void OvHostUp(object sender, MouseButtonEventArgs e)
        {
            var host = sender as UniformGrid;
            if (host != null) host.ReleaseMouseCapture();
            if (_dndCard == null) { _ovDragIndex = -1; return; }
            EndDnd(host);
        }

        // 自检：模拟「提起第 0 张卡 → 拖到第 target 格」，延时截图（动画中间 / 落位后）
        public void PreviewEqDrag(string path, int target)
        {
            PreviewEqDrag(path, target, false);
        }

        public void PreviewEqDrag(string path, int target, bool finish)
        {
            // 自检模式不落盘，避免把演示用的顺序写进用户配置
            _previewNoSave = true;
            AppSettings.SuppressSave = true;
            if (!_ovManage) ToggleOvManage();
            var host = Find<UniformGrid>("eqQuick");
            if (host == null) { File.WriteAllText(path, "no host"); return; }
            host.UpdateLayout();
            if (host.Children.Count < 3 || _ovCards.Count < 3) { File.WriteAllText(path, "few cards"); return; }

            var card = host.Children[0] as Border;
            if (card == null) { File.WriteAllText(path, "no card"); return; }
            _dndCard = card;
            _dndGrab = new Point(card.ActualWidth / 2, card.ActualHeight / 2);
            _ovDragStart = new Point(-200, -200);
            BeginDnd(host);
            if (!_dndActive) { File.WriteAllText(path, "begin failed"); return; }

            int to = target;
            if (to > _ovCards.Count - 1) to = _ovCards.Count - 1;
            if (to < 1) to = 1;

            int cols = host.Columns > 0 ? host.Columns : 3;
            int rows = (host.Children.Count + cols - 1) / cols;
            if (rows < 1) rows = 1;
            double cw = host.ActualWidth / cols, ch = host.ActualHeight / rows;
            Point pc = new Point((to % cols) * cw + cw / 2, (to / cols) * ch + ch / 2 + 30);
            MoveDnd(host, pc);
            if (finish) EndDnd(host);

            var t = new System.Windows.Threading.DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(finish ? 620 : 150);
            t.Tick += delegate
            {
                t.Stop();
                try { Shots.Capture((FrameworkElement)_win.Content, path); }
                catch (Exception ex) { try { File.WriteAllText(path, ex.Message); } catch { } }
                ForceClose();
            };
            t.Start();
        }

        private void RemoveOvCard(int i)
        {
            EnsureOvCards();
            if (i < 0 || i >= _ovCards.Count) return;
            if (_ovCards.Count <= 1) { ShowGameToast("概览至少保留一张卡片"); return; }
            string name = _ovCards[i].Value;
            _ovCards.RemoveAt(i);
            SaveOvCards();
            BuildOverviewEq();
            ShowGameToast("已从概览移除「" + name + "」，曲线本身保留");
        }

        private bool AddOvCard(string kind, string name)
        {
            EnsureOvCards();
            if (_ovCards.Count >= OvCardMax) { ShowGameToast("概览最多 12 张卡片，先移除一张再添加"); return false; }
            foreach (var e in _ovCards) if (e.Key == kind && e.Value == name) return false;
            _ovCards.Add(new KeyValuePair<string, string>(kind, name));
            SaveOvCards();
            BuildOverviewEq();
            return true;
        }

        // ===== 添加选择弹窗：未显示的官方预设 + 我的曲线 + 导入 =====
        private void OpenOvAddPicker()
        {
            EnsureOvCards();
            var root = new Grid();
            NameScope.SetNameScope(root, new NameScope());
            root.Margin = new Thickness(22, 18, 22, 18);
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions[0].Height = GridLength.Auto;
            root.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
            root.RowDefinitions[2].Height = GridLength.Auto;

            var head = new Grid();
            head.Margin = new Thickness(0, 0, 0, 12);
            var hleft = new StackPanel();
            var ht = new TextBlock();
            ht.Text = "添加概览卡片";
            ht.FontSize = 15;
            ht.FontWeight = FontWeights.SemiBold;
            ht.Foreground = new SolidColorBrush(CFg);
            hleft.Children.Add(ht);
            var hs = new TextBlock();
            hs.Text = "从未显示的官方预设与我的曲线里选，或导入 .json";
            hs.FontSize = 10.5;
            hs.Margin = new Thickness(0, 4, 0, 0);
            hs.Foreground = new SolidColorBrush(CFaint);
            hleft.Children.Add(hs);
            head.Children.Add(hleft);
            var x = new Border();
            x.Width = 28; x.Height = 28;
            x.CornerRadius = new CornerRadius(14);
            x.Background = new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xF7));
            x.Cursor = Cursors.Hand;
            x.HorizontalAlignment = HorizontalAlignment.Right;
            x.VerticalAlignment = VerticalAlignment.Top;
            var xt = new TextBlock();
            xt.Text = "";
            xt.FontFamily = new FontFamily("Segoe MDL2 Assets");
            xt.FontSize = 10;
            xt.Foreground = new SolidColorBrush(CMuted);
            xt.HorizontalAlignment = HorizontalAlignment.Center;
            xt.VerticalAlignment = VerticalAlignment.Center;
            x.Child = xt;
            head.Children.Add(x);
            root.RegisterName("panelHead", head);
            root.RegisterName("btnPanelClose", x);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            var list = new StackPanel();
            var sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = list;
            sv.Margin = new Thickness(0, 0, 0, 12);
            Grid.SetRow(sv, 1);
            root.Children.Add(sv);

            var import = new Border();
            import.CornerRadius = new CornerRadius(10);
            import.Padding = new Thickness(10, 9, 10, 9);
            import.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFC));
            import.BorderThickness = new Thickness(1);
            import.BorderBrush = new SolidColorBrush(CLine);
            import.Cursor = Cursors.Hand;
            var it = new TextBlock();
            it.Text = "导入 .json 曲线文件…";
            it.FontSize = 12;
            it.Foreground = new SolidColorBrush(CFg);
            it.HorizontalAlignment = HorizontalAlignment.Center;
            import.Child = it;
            Grid.SetRow(import, 2);
            root.Children.Add(import);

            Window dlg = GlassDialog(root, "添加概览卡片", 430, 560);

            Action refresh = null;
            refresh = delegate
            {
                list.Children.Clear();
                var off = new List<string>();
                for (int i = 0; i < EqOfficial.Count; i++)
                    if (!OvShown("official", EqOfficial.Names[i])) off.Add(EqOfficial.Names[i]);
                var cus = new List<string>();
                foreach (string n in _settings.CustomNames())
                    if (!OvShown("custom", n)) cus.Add(n);
                if (off.Count > 0)
                {
                    list.Children.Add(OvSectionLabel("官方预设"));
                    foreach (string n in off) list.Children.Add(OvPickRow("official", n, refresh));
                }
                if (cus.Count > 0)
                {
                    list.Children.Add(OvSectionLabel("我的曲线"));
                    foreach (string n in cus) list.Children.Add(OvPickRow("custom", n, refresh));
                }
                if (off.Count == 0 && cus.Count == 0)
                {
                    var em = new TextBlock();
                    em.Text = "没有可添加的曲线：官方预设已全部显示，也没有未显示的自定义曲线。可先导入 .json 或在均衡器页保存一条曲线。";
                    em.FontSize = 11.5;
                    em.TextWrapping = TextWrapping.Wrap;
                    em.Foreground = new SolidColorBrush(CFaint);
                    em.Margin = new Thickness(0, 8, 0, 8);
                    list.Children.Add(em);
                }
            };
            refresh();
            import.MouseLeftButtonUp += delegate { ImportOvCurve(refresh); };
            if (_ovPickerNonModal) dlg.Show(); else dlg.ShowDialog();
        }

        private bool OvShown(string kind, string name)
        {
            foreach (var e in _ovCards) if (e.Key == kind && e.Value == name) return true;
            return false;
        }

        private TextBlock OvSectionLabel(string text)
        {
            var t = new TextBlock();
            t.Text = text;
            t.FontSize = 11;
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = new SolidColorBrush(CMuted);
            t.Margin = new Thickness(0, 6, 0, 6);
            return t;
        }

        private Border OvPickRow(string kind, string name, Action refresh)
        {
            var row = new Border();
            row.CornerRadius = new CornerRadius(10);
            row.Padding = new Thickness(10, 7, 10, 7);
            row.Margin = new Thickness(0, 0, 0, 6);
            row.Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF9, 0xFC));
            row.Cursor = Cursors.Hand;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            var left = new StackPanel();
            left.Orientation = Orientation.Horizontal;
            left.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement ic;
            int oi = kind == "official" ? OfficialIndex(name) : -1;
            if (oi >= 0) ic = Icon(oi < EqIconKeys.Length ? EqIconKeys[oi] : null, 20, CMuted);
            else
            {
                var gg = new TextBlock();
                gg.Text = "";
                gg.FontFamily = new FontFamily("Segoe MDL2 Assets");
                gg.FontSize = 17;
                gg.Foreground = new SolidColorBrush(CMuted);
                ic = gg;
            }
            ic.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(ic);
            var nt = new TextBlock();
            nt.Text = name;
            nt.FontSize = 12.5;
            nt.Margin = new Thickness(9, 0, 0, 0);
            nt.VerticalAlignment = VerticalAlignment.Center;
            nt.Foreground = new SolidColorBrush(CFg);
            nt.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(nt);
            Grid.SetColumn(left, 0);
            g.Children.Add(left);
            var pill = new Border();
            pill.CornerRadius = new CornerRadius(9);
            pill.Padding = new Thickness(9, 3, 9, 3);
            pill.Background = new SolidColorBrush(Color.FromRgb(0xFD, 0xEC, 0xEA));
            pill.VerticalAlignment = VerticalAlignment.Center;
            var pt = new TextBlock();
            pt.Text = "添加";
            pt.FontSize = 11;
            pt.Foreground = new SolidColorBrush(CAccent);
            pill.Child = pt;
            Grid.SetColumn(pill, 1);
            g.Children.Add(pill);
            row.Child = g;
            row.MouseLeftButtonUp += delegate
            {
                if (AddOvCard(kind, name)) ShowGameToast("已添加「" + name + "」到概览");
                refresh();
            };
            return row;
        }

        private void ImportOvCurve(Action refresh)
        {
            var ofd = new Microsoft.Win32.OpenFileDialog();
            ofd.Title = "导入均衡器曲线";
            ofd.Filter = "朱雀配置 (*.json)|*.json|所有文件 (*.*)|*.*";
            if (ofd.ShowDialog() != true) return;
            PlazaPreset p = null;
            try { p = Plaza.ParseSingle(File.ReadAllText(ofd.FileName, System.Text.Encoding.UTF8)); }
            catch { }
            if (p == null) { MessageBox.Show("文件格式不对：需要本软件导出的 .json 配置（format=zhub-eq，10 段增益）。"); return; }
            string name = string.IsNullOrEmpty(p.Name) ? "导入曲线" : p.Name;
            while (_settings.HasCustom(name)) name += "·2";
            _settings.SaveCustom(name, p.Gains);
            _settings.Save();
            if (AddOvCard("custom", name)) ShowGameToast("已导入并添加「" + name + "」");
            refresh();
        }

        // ===== 自检 / 预览 =====
        internal void DebugSetOvManage(bool on) { if (_ovManage != on) ToggleOvManage(); }
        internal int DebugOvCount() { EnsureOvCards(); return _ovCards.Count; }
        internal int DebugOvTiles()
        {
            var h = Find<UniformGrid>("eqQuick");
            return h == null ? -1 : h.Children.Count;
        }
        internal string DebugOvNames()
        {
            EnsureOvCards();
            var sb = new System.Text.StringBuilder();
            foreach (var kv in _ovCards)
            {
                if (sb.Length > 0) sb.Append(",");
                if (kv.Key == "custom") sb.Append("c:");
                sb.Append(kv.Value);
            }
            return sb.ToString();
        }
        internal bool DebugOvRemove(int i)
        {
            int before = DebugOvCount();
            RemoveOvCard(i);
            return DebugOvCount() == before - 1;
        }
        internal bool DebugOvAdd(string kind, string name) { return AddOvCard(kind, name); }
        internal bool DebugOvMove(int from, int to)
        {
            EnsureOvCards();
            if (from < 0 || from >= _ovCards.Count || to < 0 || to >= _ovCards.Count || from == to) return false;
            var kv = _ovCards[from];
            _ovCards.RemoveAt(from);
            _ovCards.Insert(to, kv);
            SaveOvCards();
            BuildOverviewEq();
            return true;
        }
        // 模拟一次真实拖拽的换序核心（按下→移到目标格→抬起落盘）
        internal bool DebugOvDragSim(int from, int to)
        {
            EnsureOvCards();
            var host = Find<UniformGrid>("eqQuick");
            if (host == null) return false;
            if (from < 0 || from >= _ovCards.Count || to < 0 || to >= _ovCards.Count) return false;
            var card = host.Children[from] as Border;
            if (card == null) return false;

            _dndCard = card;
            _dndGrab = new Point(card.ActualWidth / 2, card.ActualHeight / 2);
            _ovDragStart = new Point(-200, -200);
            BeginDnd(host);
            if (!_dndActive) return false;

            int cols = host.Columns > 0 ? host.Columns : 3;
            int rows = (host.Children.Count + cols - 1) / cols;
            if (rows < 1) rows = 1;
            double cw = host.ActualWidth / cols, ch = host.ActualHeight / rows;
            MoveDnd(host, new Point((to % cols) * cw + cw / 2, (to / cols) * ch + ch / 2));
            bool ok = _ovDragIndex == to;
            EndDnd(host);
            return ok;
        }
        internal void DebugTempCustom()
        {
            if (_settings.CustomNames().Length == 0)
                _settings.SaveCustom("自检曲线", new double[] { -3, -2, 0, 1, 3, 5, 5, 4, 2, 0 });
        }
        internal void DebugOvReset()
        {
            _ovCards = null;
            _ovManage = false;
            _ovDragIndex = -1;
            ApplyOvManageUi();
            EnsureOvCards();
            _settings.OvCards = new List<KeyValuePair<string, string>>(_ovCards);
            BuildOverviewEq();
        }
        internal void PreviewOvManage(string path)
        {
            _previewNoSave = true;
            AppSettings.SuppressSave = true;
            DebugSelectNav(0);
            DebugSetOvManage(true);
            var t = new System.Windows.Threading.DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(500);
            t.Tick += delegate
            {
                t.Stop();
                Shots.Capture(_win, path);
                ForceClose();
            };
            t.Start();
        }
        internal void PreviewOvPicker(string path)
        {
            _previewNoSave = true;
            AppSettings.SuppressSave = true;
            DebugSelectNav(0);
            DebugSetOvManage(true);
            _ovPickerNonModal = true;
            OpenOvAddPicker();
            var t = new System.Windows.Threading.DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(700);
            t.Tick += delegate
            {
                t.Stop();
                foreach (Window w in Application.Current.Windows)
                    if (w.Title == "添加概览卡片") { Shots.Capture((FrameworkElement)w.Content, path); break; }
                ForceClose();
            };
            t.Start();
        }
        internal string DebugFirstCustom()
        {
            string[] n = _settings.CustomNames();
            return n.Length > 0 ? n[0] : null;
        }
    }
}
