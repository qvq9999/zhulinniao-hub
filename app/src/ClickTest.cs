using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ZhubHub
{
    /// <summary>验证标题栏按钮的事件确实能触发（不依赖鼠标坐标）。</summary>
    internal static class ClickTest
    {
        public static void Run(Window win, MainUi ui, string mode, string outPath)
        {
            win.Loaded += delegate
            {
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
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
