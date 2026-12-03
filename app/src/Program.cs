using System;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Reflection;

namespace ZhubHub
{
    internal static class Program
    {
        // 必须用静态字段持有，否则句柄被回收后互斥量失效，第二次启动会被当成首个实例
        private static System.Threading.Mutex _instanceMutex;
        private static System.Threading.EventWaitHandle _showEvent;

        [STAThread]
        private static void Main()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--selftest")
                {
                    SelfTest.Run(args[i + 1]);
                    return;
                }
                if (args[i] == "--updatetest")
                {
                    AppUpdate.DebugRun(args[i + 1]);
                    return;
                }
                if (args[i] == "--updatedl")
                {
                    AppUpdate.DebugDownload(args[i + 1]);
                    return;
                }
                if (args[i] == "--repairchild" && i + 2 < args.Length)
                {
                    RepairEngine.RunChild(args[i + 1], args[i + 2]);
                    return;
                }
                if (args[i] == "--repaircheck" && i + 1 < args.Length)
                {
                    // 原生快速检测（安装器用，替代 powershell）：绑定+活动端点就绪则写标记并 exit 0
                    bool ready = FxStore.HasRealBinding() && RepairEngine.ActiveEndpointReady();
                    if (ready) { try { System.IO.File.WriteAllText(args[i + 1], "ok"); } catch { } }
                    Environment.Exit(ready ? 0 : 1);
                }
                if (args[i] == "--repair" && i + 2 < args.Length)
                {
                    RepairEngine.RunChild(args[i + 1], args[i + 2]);
                    return;
                }
            }

            int page = 0;
            string shot = null;
            string click = null;
            string clickOut = null;
            string dlgShot = null;
            string trayOut = null;
            string updShot = null;
            string updDlShot = null;
            Size? winSize = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--page") int.TryParse(args[i + 1], out page);
                if (args[i] == "--shot") shot = args[i + 1];
                if (args[i] == "--exitdlg") dlgShot = args[i + 1];
                if (args[i] == "--traytest") trayOut = args[i + 1];
                if (args[i] == "--updshot") updShot = args[i + 1];
                if (args[i] == "--upddlshot") updDlShot = args[i + 1];
                if (args[i] == "--clicktest" && i + 2 < args.Length) { click = args[i + 1]; clickOut = args[i + 2]; }
                if (args[i] == "--size" && i + 1 < args.Length) { string[] wh = args[i + 1].Split('x'); double ww, hh; if (wh.Length == 2 && double.TryParse(wh[0], out ww) && double.TryParse(wh[1], out hh)) { winSize = new Size(ww, hh); } }
            }

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;

            // 兜底：任何未捕获的界面异常都不直接终止程序，写日志后继续运行
            app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                try
                {
                    string dir = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZhubHub");
                    System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "error.log"),
                        "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + e.Exception + "\r\n\r\n");
                }
                catch { }
                e.Handled = true;
            };

            if (shot == null && dlgShot == null && trayOut == null && click == null && updShot == null && updDlShot == null)
            {
                bool created;
                _instanceMutex = new System.Threading.Mutex(true, "ZhubHub.SingleInstance", out created);
                _showEvent = new System.Threading.EventWaitHandle(false,
                    System.Threading.EventResetMode.AutoReset, "ZhubHub.ShowMain");
                if (!created)
                {
                    // 已有实例：通知它把自己显示出来，然后静默退出（不再弹框、不再响提示音）
                    try { _showEvent.Set(); } catch { }
                    return;
                }
                GC.KeepAlive(_instanceMutex);
            }

            // 清理上次更新留下的安装包/残片（%TEMP%\ZhubHubUpdate），用户设置在 %APPDATA% 不受影响
            AppUpdate.CleanResidue();

            Window win;
            Assembly asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream("MainWindow.xaml"))
            {
                if (stream == null) throw new InvalidOperationException("缺少界面资源 MainWindow.xaml");
                win = (Window)XamlReader.Load(stream);
                if (winSize.HasValue) { win.Width = winSize.Value.Width; win.Height = winSize.Value.Height; }
            }

            var ui = new MainUi(win, page);
            win.SourceInitialized += delegate { WindowFx.ApplyRoundCorners(win); };
            if (click != null) ClickTest.Run(win, ui, click, clickOut);

            if (shot != null)
            {
                string path = shot;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { Shots.Capture((FrameworkElement)win.Content, path); }
                        catch { }
                        ui.ForceClose();
                    }), DispatcherPriority.ContextIdle);
                };
            }

            if (trayOut != null)
            {
                string path = trayOut;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { System.IO.File.WriteAllText(path, ui.TrayTest()); }
                        catch { }
                        ui.ForceClose();
                    }), DispatcherPriority.ContextIdle);
                };
            }

            if (dlgShot != null)
            {
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewExitDialog(dlgShot); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            if (updDlShot != null)
            {
                string path2 = updDlShot;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewBackgroundUpdate(path2); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            if (updShot != null)
            {
                string path = updShot;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewAfterUpdateCheck(path); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            app.Run(win);
        }
    }
}
