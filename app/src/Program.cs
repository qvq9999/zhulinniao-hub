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
            XearSdk.RegisterExitHook();
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--epdump" && i + 2 < args.Length)
                {
                    EpProbe.Run(args[i + 1], args[i + 2]);
                    return;
                }
                if (args[i] == "--selftest")
                {
                    SelfTest.Run(args[i + 1]);
                    try { XearSdk.Shutdown(); } catch { }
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
                    string res = i + 3 < args.Length ? args[i + 3] : null;
                    RepairEngine.RunChild(args[i + 1], args[i + 2], res);
                    return;
                }
                if (args[i] == "--repaircheck" && i + 1 < args.Length)
                {
                    // 原生完整检测（安装器用）：APO 组件、设备/端点绑定、录音端点，并在管理员下用静音探针核验 audiodg 已加载 CmApoIce.dll
                    bool ready = RepairEngine.IsReadyForCheck();
                    if (ready) { try { System.IO.File.WriteAllText(args[i + 1], "ok"); } catch { } }
                    Environment.Exit(ready ? 0 : 1);
                }
                if (args[i] == "--apocheck" && i + 1 < args.Length)
                {
                    // 诊断入口：输出逐项音效健康状态（含静音探针核验 audiodg）
                    ApoHealthReport hr = ApoHealth.Evaluate(true);
                    var hsb = new System.Text.StringBuilder();
                    hsb.AppendLine("present=" + hr.Present + "  inst=" + hr.PresentInstance);
                    hsb.AppendLine("deviceNodeBound=" + hr.DeviceNodeBound + "  boundInstance=" + hr.BoundInstance);
                    hsb.AppendLine("componentBound=" + hr.ComponentBound + "  component=" + hr.ComponentInstance);
                    hsb.AppendLine("componentDll=" + hr.ComponentDll);
                    hsb.AppendLine("renderEndpoint=" + hr.RenderEndpoint + "  id=" + hr.RenderEndpointId + "  problem=" + hr.RenderProblem);
                    hsb.AppendLine("captureActivePresent=" + hr.CaptureActivePresent + "  captureEndpoint=" + hr.CaptureEndpoint + "  problem=" + hr.CaptureProblem);
                    hsb.AppendLine("audiodgChecked=" + hr.AudiodgChecked + "  audiodgLoaded=" + hr.AudiodgLoaded + "  detail=" + hr.AudiodgDetail);
                    hsb.AppendLine("structural=" + hr.StructuralReady + "  renderReady=" + hr.RenderReady + "  micReady=" + hr.MicReady + "  allReady=" + hr.AllReady);
                    try { System.IO.File.WriteAllText(args[i + 1], hsb.ToString(), System.Text.Encoding.UTF8); } catch { }
                    return;
                }
                if (args[i] == "--repair" && i + 2 < args.Length)
                {
                    string res = i + 3 < args.Length ? args[i + 3] : null;
                    RepairEngine.RunChild(args[i + 1], args[i + 2], res);
                    return;
                }
                if (args[i] == "--linkdump" && i + 1 < args.Length)
                {
                    var sb3 = new System.Text.StringBuilder();
                    try
                    {
                        var li = LinkProbe.Detect();
                        sb3.AppendLine("kind=" + li.Kind);
                        sb3.AppendLine("render=" + li.RenderId + " name=" + li.RenderName);
                        sb3.AppendLine("capture=" + li.CaptureId + " addr=" + li.BtAddress + " battery=" + li.Battery);
                        var ra = AudioSession.OpenById(li.RenderId);
                        sb3.AppendLine("render alive=" + (ra != null && ra.IsAlive)
                            + " ch=" + (ra == null ? -1 : (int)ra.ChannelCount)
                            + " vol=" + (ra == null ? -1f : ra.GetVolume()));
                        var fxs = FxStore.Open(false);
                        sb3.AppendLine("fx bound=" + fxs.Bound);
                        foreach (FxEffect fxe in FxCatalog.Create())
                        {
                            int ev;
                            bool has = fxs.ReadAll().TryGetValue(fxe.EnabledKey, out ev);
                            sb3.AppendLine("  fx " + fxe.Name + " = " + (has ? ev.ToString() : "?"));
                        }
                        var ca = AudioSession.OpenById(li.CaptureId);
                        sb3.AppendLine("capture alive=" + (ca != null && ca.IsAlive)
                            + " ch=" + (ca == null ? -1 : (int)ca.ChannelCount)
                            + " vol=" + (ca == null ? -1f : ca.GetVolume()));
                    }
                    catch (Exception ex) { sb3.AppendLine("ERR " + ex); }
                    System.IO.File.WriteAllText(args[i + 1], sb3.ToString(), System.Text.Encoding.UTF8);
                    try { XearSdk.Shutdown(); } catch { }
                    return;
                }
                if (args[i] == "--setdefault" && i + 1 < args.Length)
                {
                    // 把当前耳机端点重设为系统默认播放/录音设备（端点重枚举后旧默认会失效，导致录音/播放没声音）
                    string outp = args[i + 1];
                    var sb2 = new System.Text.StringBuilder();
                    try
                    {
                        FxStore rf = FxStore.Open(false);
                        sb2.AppendLine("render bound=" + rf.Bound + " id=" + rf.EndpointId);
                        if (rf.Bound && rf.EndpointId != null)
                        {
                            AudioSession ra = AudioSession.OpenById(rf.EndpointId);
                            sb2.AppendLine("render default=" + (ra != null && ra.SetAsDefault()));
                            if (ra != null) ra.Dispose();
                        }
                        FxStore cf = FxStore.Open(true);
                        sb2.AppendLine("capture bound=" + cf.Bound + " id=" + cf.EndpointId);
                        if (cf.Bound && cf.EndpointId != null)
                        {
                            AudioSession ca = AudioSession.OpenById(cf.EndpointId);
                            sb2.AppendLine("capture default=" + (ca != null && ca.SetAsDefault()));
                            if (ca != null) ca.Dispose();
                        }
                    }
                    catch (Exception ex) { sb2.AppendLine("ERR " + ex.Message); }
                    sb2.AppendLine("now-render-default=" + AudioSession.GetDefaultId(0, 0));
                    sb2.AppendLine("now-capture-default=" + AudioSession.GetDefaultId(1, 0));
                    System.IO.File.WriteAllText(outp, sb2.ToString(), System.Text.Encoding.UTF8);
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
            string diagShot = null;
            string nodeShot = null;
            string nodeMode = "auto";
            string bindShot = null;
            string plazaShot = null;
            bool plazaDemo = false;
            string uploadShot = null;
            string ovMgShot = null;
            string ovAddShot = null;
            string fbShot = null;
            string fbMode = "list";
            string fbSecret = null;
            string dragShot = null;
            int dragTo = 4;
            bool dragEnd = false;
            bool stayOpen = false;
            Size? winSize = null;
            string themeArg = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--page") int.TryParse(args[i + 1], out page);
                if (args[i] == "--shot") shot = args[i + 1];
                if (args[i] == "--exitdlg") dlgShot = args[i + 1];
                if (args[i] == "--traytest") trayOut = args[i + 1];
                if (args[i] == "--updshot") updShot = args[i + 1];
                if (args[i] == "--upddlshot") updDlShot = args[i + 1];
                if (args[i] == "--diagshot") diagShot = args[i + 1];
                if (args[i] == "--nodeshot") nodeShot = args[i + 1];
                if (args[i] == "--nodemode") nodeMode = args[i + 1];
                if (args[i] == "--bindshot") bindShot = args[i + 1];
                if (args[i] == "--plazashot") plazaShot = args[i + 1];
                if (args[i] == "--plazademo") plazaDemo = true;
                if (args[i] == "--uploadshot") uploadShot = args[i + 1];
                if (args[i] == "--ovmgshot") ovMgShot = args[i + 1];
                if (args[i] == "--ovaddshot") ovAddShot = args[i + 1];
                if (args[i] == "--fbshot") fbShot = args[i + 1];
                if (args[i] == "--fbmode" && i + 1 < args.Length) fbMode = args[i + 1];
                if (args[i] == "--fbsecret" && i + 1 < args.Length) fbSecret = args[i + 1];
                if (args[i] == "--eqdragshot") dragShot = args[i + 1];
                if (args[i] == "--eqdragto" && i + 1 < args.Length) int.TryParse(args[i + 1], out dragTo);
                if (args[i] == "--theme" && i + 1 < args.Length) themeArg = args[i + 1] == "dark" ? "dark" : (args[i + 1] == "light" ? "light" : null);
                if (args[i] == "--stayopen") stayOpen = true;
                if (args[i] == "--clicktest" && i + 2 < args.Length) { click = args[i + 1]; clickOut = args[i + 2]; }
                if (args[i] == "--size" && i + 1 < args.Length) { string[] wh = args[i + 1].Split('x'); double ww, hh; if (wh.Length == 2 && double.TryParse(wh[0], out ww) && double.TryParse(wh[1], out hh)) { winSize = new Size(ww, hh); } }
            }
            // 无值开关可能出现在最后一个参数，上面的循环会漏掉，这里补查
            if (args.Length > 0 && args[args.Length - 1] == "--plazademo") plazaDemo = true;
            if (args.Length > 0 && args[args.Length - 1] == "--stayopen") stayOpen = true;
            if (args.Length > 0 && args[args.Length - 1] == "--eqdragend") dragEnd = true;

            // 调试截图时用固定设备密钥，便于外部预先造数据
            if (fbSecret != null) FbLocal.OverrideSecret = fbSecret;
            if (themeArg != null) Theme.PreviewOverride = themeArg;
            Theme.Install();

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

            if (shot == null && dlgShot == null && trayOut == null && click == null && updShot == null && updDlShot == null && diagShot == null && nodeShot == null && bindShot == null && plazaShot == null && uploadShot == null && ovMgShot == null && ovAddShot == null && fbShot == null && dragShot == null && !stayOpen)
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

            // 默认播放/录音设备若还指着已失效的旧端点（重枚举后常见），会导致“没声音”，启动时自愈
            try { AudioSession.FixStaleDefaults(); } catch { }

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

            // 后台预热原版 SDK：初始化 + 激活许可证 + 找耳机端点，避免第一次点开关时才做
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { XearSdk.Ensure(); } catch { }
            });
            if (click != null) ClickTest.Run(win, ui, click, clickOut);

            if (fbShot != null)
            {
                string path = fbShot;
                string mode = fbMode;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        ui.PreviewFeedback(path, mode);
                    }), DispatcherPriority.ContextIdle);
                };
            }

            if (dragShot != null)
            {
                string path = dragShot;
                int to = dragTo;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        ui.PreviewEqDrag(path, to, dragEnd);
                    }), DispatcherPriority.ContextIdle);
                };
            }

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

            if (diagShot != null)
            {
                string path = diagShot;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewDiagPanel(path); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            if (nodeShot != null)
            {
                string path = nodeShot;
                string mode = nodeMode;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewNodePanel(path, mode); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            if (bindShot != null)
            {
                string path = bindShot;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewBindPanel(path); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            if (plazaShot != null)
            {
                string path = plazaShot;
                bool demo = plazaDemo;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewPlaza(path, demo); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            if (uploadShot != null)
            {
                string path = uploadShot;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewUpload(path); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            if (ovMgShot != null)
            {
                string path = ovMgShot;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewOvManage(path); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            if (ovAddShot != null)
            {
                string path = ovAddShot;
                win.Loaded += delegate
                {
                    win.Dispatcher.BeginInvoke(new Action(delegate { ui.PreviewOvPicker(path); }),
                        DispatcherPriority.ContextIdle);
                };
            }

            app.Run(win);

            try { XearSdk.Shutdown(); } catch { }
        }
    }
}
