using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ZhubHub
{
    /// <summary>
    /// 全局轻量动效：页面切换淡入滑动、弹窗入场、按钮按下缩放反馈。
    /// 遵循系统“显示动画”开关；关闭时全部退化为即时切换。
    /// </summary>
    internal static class Motion
    {
        private static bool _installed;
        private static readonly Dictionary<FrameworkElement, ScaleTransform> ActivePress = new Dictionary<FrameworkElement, ScaleTransform>();
        private static readonly ConditionalWeakTable<Window, object> DialogAnimated = new ConditionalWeakTable<Window, object>();
        private static readonly ConditionalWeakTable<Window, object> AttachedWindows = new ConditionalWeakTable<Window, object>();

        public static bool Enabled
        {
            get
            {
                try { return SystemParameters.ClientAreaAnimation; }
                catch { return true; }
            }
        }

        public static void Install()
        {
            _installed = true;
        }

        /// <summary>给窗口挂上按下/松开反馈（主窗口与所有独立弹窗都调用）。</summary>
        public static void Attach(Window w)
        {
            if (w == null) return;
            object dummy;
            if (AttachedWindows.TryGetValue(w, out dummy)) return;
            AttachedWindows.Add(w, new object());
            w.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPreviewMouseDown), true);
            w.AddHandler(UIElement.PreviewMouseUpEvent, new MouseButtonEventHandler(OnPreviewMouseUp), true);
        }

        // ================= 按钮按下反馈 =================
        private static FrameworkElement FindClickable(DependencyObject src)
        {
            DependencyObject cur = src;
            FrameworkElement textOnly = null;
            for (int depth = 0; cur != null && depth < 18; depth++)
            {
                if (cur is Window) break;
                FrameworkElement fe = cur as FrameworkElement;
                if (fe != null && fe.Cursor == Cursors.Hand)
                {
                    if (fe is ButtonBase || fe is Border) return fe;
                    if (textOnly == null && fe is TextBlock) textOnly = fe;
                }
                DependencyObject parent = null;
                try { parent = VisualTreeHelper.GetParent(cur); } catch { }
                if (parent == null)
                {
                    try { parent = LogicalTreeHelper.GetParent(cur); } catch { }
                }
                cur = parent;
            }
            return textOnly;
        }

        private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!Enabled) return;
            if (e.ChangedButton != MouseButton.Left) return;
            try
            {
                FrameworkElement fe = FindClickable(e.OriginalSource as DependencyObject);
                if (fe != null) Press(fe);
            }
            catch { }
        }

        private static void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!Enabled) return;
            if (e.ChangedButton != MouseButton.Left) return;
            try
            {
                // 鼠标同一时刻只按下一个目标，松开时统一恢复，避免页面切走后残留缩放态
                if (ActivePress.Count > 0)
                {
                    var list = new List<FrameworkElement>(ActivePress.Keys);
                    for (int i = 0; i < list.Count; i++) Release(list[i]);
                }
            }
            catch { }
        }

        private static bool HasCustomTransform(UIElement el)
        {
            if (el == null) return false;
            Transform t = el.RenderTransform;
            if (t == null) return false;
            MatrixTransform mt = t as MatrixTransform;
            if (mt != null) return !mt.Matrix.IsIdentity;
            if (t is ScaleTransform)
            {
                ScaleTransform st = (ScaleTransform)t;
                return Math.Abs(st.ScaleX - 1) > 0.0001 || Math.Abs(st.ScaleY - 1) > 0.0001;
            }
            return true;
        }

        private static void Press(FrameworkElement fe)
        {
            if (fe == null) return;
            if (ActivePress.ContainsKey(fe)) return;
            // 已有自定义位移/缩放的控件（如概览拖动卡片）不接管，避免冲突；默认的 Identity 变换视为无变换
            if (HasCustomTransform(fe)) return;
            // 细长滑轨不缩放，避免点击跳变的感觉
            if (fe.ActualHeight > 0 && fe.ActualHeight <= 26 && fe.ActualWidth >= 140) return;

            double target = (fe.ActualWidth > 300 || fe.ActualHeight > 110) ? 0.978 : 0.955;
            var st = new ScaleTransform(1, 1);
            fe.RenderTransformOrigin = new Point(0.5, 0.5);
            fe.RenderTransform = st;
            ActivePress[fe] = st;

            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            TimeSpan dur = TimeSpan.FromMilliseconds(80);
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, target, dur) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, target, dur) { EasingFunction = ease });

            // 长按或拖出窗口导致收不到 MouseUp 时兜底复位
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            timer.Tick += delegate
            {
                timer.Stop();
                Release(fe);
            };
            timer.Start();
        }

        private static void Release(FrameworkElement fe)
        {
            ScaleTransform st;
            if (fe == null || !ActivePress.TryGetValue(fe, out st)) return;
            ActivePress.Remove(fe);

            double curX = 1, curY = 1;
            try { curX = st.ScaleX; curY = st.ScaleY; } catch { }
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            TimeSpan dur = TimeSpan.FromMilliseconds(170);
            var ax = new DoubleAnimation(curX, 1, dur) { EasingFunction = ease };
            var ay = new DoubleAnimation(curY, 1, dur) { EasingFunction = ease };
            ax.Completed += delegate
            {
                try
                {
                    if (ReferenceEquals(fe.RenderTransform, st))
                    {
                        st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                        st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                        fe.RenderTransform = null;
                    }
                }
                catch { }
            };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, ax);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, ay);
        }

        // ================= 页面切换 =================
        /// <summary>页面进场：淡入 + 轻微横向滑动。direction：1 从右进，-1 从左进，0 仅淡入。</summary>
        public static void PageIn(FrameworkElement el, int direction)
        {
            if (el == null || !Enabled) return;
            try
            {
                el.BeginAnimation(UIElement.OpacityProperty, null);
                el.Opacity = 1;

                double dx = direction > 0 ? 18 : (direction < 0 ? -18 : 0);
                double dy = direction == 0 ? 6 : 0;
                if (dx != 0 || dy != 0)
                {
                    TranslateTransform tt = new TranslateTransform(dx, dy);
                    el.RenderTransform = tt;
                    CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    TimeSpan dur = TimeSpan.FromMilliseconds(250);
                    if (dx != 0)
                    {
                        var ax = new DoubleAnimation(dx, 0, dur) { EasingFunction = ease };
                        ax.Completed += delegate
                        {
                            try { if (ReferenceEquals(el.RenderTransform, tt)) el.RenderTransform = null; }
                            catch { }
                        };
                        tt.BeginAnimation(TranslateTransform.XProperty, ax);
                    }
                    if (dy != 0)
                    {
                        var ay = new DoubleAnimation(dy, 0, dur) { EasingFunction = ease };
                        ay.Completed += delegate
                        {
                            try { if (ReferenceEquals(el.RenderTransform, tt)) el.RenderTransform = null; }
                            catch { }
                        };
                        tt.BeginAnimation(TranslateTransform.YProperty, ay);
                    }
                }

                var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(210))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                el.BeginAnimation(UIElement.OpacityProperty, fade);
            }
            catch { }
        }

        // ================= 弹窗入场 =================
        public static void DialogIn(Window w)
        {
            if (w == null || !Enabled || !w.ShowActivated) return;
            try
            {
                object dummy;
                if (DialogAnimated.TryGetValue(w, out dummy)) return;
                DialogAnimated.Add(w, new object());
                FrameworkElement root = w.Content as FrameworkElement;
                if (root == null) return;
                if (HasCustomTransform(root)) return;

                ScaleTransform sc = new ScaleTransform(0.965, 0.965);
                TranslateTransform tt = new TranslateTransform(0, 12);
                TransformGroup tg = new TransformGroup();
                tg.Children.Add(sc);
                tg.Children.Add(tt);
                root.RenderTransformOrigin = new Point(0.5, 0.5);
                root.RenderTransform = tg;

                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                TimeSpan dur = TimeSpan.FromMilliseconds(190);
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1, dur) { EasingFunction = ease });
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1, dur) { EasingFunction = ease });
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, dur) { EasingFunction = ease });
            }
            catch { }
        }
    }
}