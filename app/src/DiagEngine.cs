using System;
using System.Collections.Generic;
using System.IO;
using System.ServiceProcess;
using Microsoft.Win32;

namespace ZhubHub
{
    internal sealed class DiagItem
    {
        public string Key;
        public string Title;
        public string Detail;
        public int State;        // 0 正常 / 1 警告 / 2 异常
        public string FixId;     // null = 不能自动修复
        public string FixLabel;  // 修复按钮文字
    }

    // 运行环境自检：驱动包、SDK、驱动注册、音效扩展包、设备挂载、端点启用、
    // 设备在线、音频服务、默认设备、权限、配置文件。全部只读检查，不改系统。
    internal static class DiagEngine
    {
        private static readonly string[] DriverFiles = new string[]
        {
            @"base\CM002X1.Inf",
            @"apo\CM002X1_APO.inf",
            @"ext\CM002X1_Ext.inf",
            @"base\x64\CM002X1.SYS",
            @"apo\CmApoIce.dll"
        };

        private static readonly string[] SdkFiles = new string[] { "CmXearSDK.dll", "CEB122D4.crt" };

        public static List<DiagItem> Check(string drvDir, string baseDir)
        {
            var items = new List<DiagItem>();
            // 统一做一次真实状态判定（管理员权限下会顺带播 0.3 秒静音，核验 audiodg 是否真正加载了 CmApoIce.dll）
            ApoHealthReport apoHealth = ApoHealth.Evaluate(true);

            // 1) 驱动包文件
            {
                var it = new DiagItem();
                it.Key = "files";
                it.Title = "驱动包文件";
                if (!Directory.Exists(drvDir))
                {
                    it.State = 2;
                    it.Detail = "找不到驱动目录：" + drvDir + "。重新运行安装包即可补齐。";
                }
                else
                {
                    var missing = new List<string>();
                    foreach (string rel in DriverFiles)
                        if (!File.Exists(Path.Combine(drvDir, rel))) missing.Add(rel);
                    if (missing.Count == 0)
                    {
                        it.State = 0;
                        it.Detail = "驱动包完整（" + DriverFiles.Length + " 个关键文件齐全）。";
                    }
                    else
                    {
                        it.State = 2;
                        it.Detail = "缺失 " + missing.Count + " 个文件：" + string.Join("、", missing.ToArray()) + "。重新运行安装包即可补齐。";
                    }
                }
                items.Add(it);
            }

            // 2) 音效 SDK
            {
                var it = new DiagItem();
                it.Key = "sdk";
                it.Title = "音效 SDK 文件";
                var missing = new List<string>();
                foreach (string n in SdkFiles)
                    if (!File.Exists(Path.Combine(baseDir, n))) missing.Add(n);
                if (missing.Count == 0)
                {
                    it.State = 0;
                    it.Detail = "CmXearSDK.dll 与许可证证书均在程序目录，音效可以即时写入。";
                }
                else
                {
                    it.State = 2;
                    it.Detail = "缺少 " + string.Join("、", missing.ToArray()) + "，音效开关点了不会生效。";
                    it.FixId = "sdk";
                    it.FixLabel = "补齐";
                }
                items.Add(it);
            }

            // 3) 驱动组件注册
            {
                var it = new DiagItem();
                it.Key = "apo";
                it.Title = "驱动组件注册";
                if (apoHealth.ComponentBound && apoHealth.ComponentDll)
                {
                    it.State = 0;
                    it.Detail = "C-Media 音效组件已在位并绑定 APO 类，System32\\drivers\\CmApoIce.dll 已落地。";
                }
                else
                {
                    it.State = 2;
                    if (!apoHealth.ComponentBound && !apoHealth.ComponentDll)
                        it.Detail = "SWD\\DRIVERENUM 下没有在位的 APO 音效组件节点，CmApoIce.dll 也缺失，音效与均衡器不会生效。";
                    else if (!apoHealth.ComponentBound)
                        it.Detail = "SWD\\DRIVERENUM 下没有在位的 APO 音效组件节点（驱动卸载后组件掉了），音效与均衡器不会生效。";
                    else
                        it.Detail = "System32\\drivers\\CmApoIce.dll 缺失，音频引擎无法加载音效组件。";
                    it.FixId = "driver";
                    it.FixLabel = "修复";
                }
                items.Add(it);
            }

            // 4) 音效扩展包
            {
                var it = new DiagItem();
                it.Key = "ext";
                it.Title = "音效扩展包";
                string oem = RepairEngine.FindExtOem();
                if (oem != null)
                {
                    it.State = 0;
                    it.Detail = "扩展包已安装（" + oem + "）。";
                }
                else
                {
                    it.State = 2;
                    it.Detail = "扩展包没装上，耳机端点不会挂载音效。";
                    it.FixId = "driver";
                    it.FixLabel = "修复";
                }
                items.Add(it);
            }

            // 5) 设备挂载音效
            {
                var it = new DiagItem();
                it.Key = "bind";
                it.Title = "耳机设备挂载音效";
                if (!apoHealth.Present)
                {
                    it.State = 1;
                    it.Detail = "当前没有在位的耳机，无法检查设备节点的音效绑定。";
                }
                else if (apoHealth.DeviceNodeBound)
                {
                    it.State = 0;
                    it.Detail = "当前在位的耳机设备节点已绑定 C-Media 音效（不是旧端口残留节点）。";
                }
                else
                {
                    it.State = 2;
                    it.Detail = "当前在位的耳机设备节点没有绑定到 C-Media 音效（绑定可能残留在旧实例上），参数写不进去。";
                    it.FixId = "driver";
                    it.FixLabel = "修复";
                }
                items.Add(it);
            }

            // 6) 播放端点启用音效
            {
                var it = new DiagItem();
                it.Key = "endpoint";
                it.Title = "播放端点音效通道";
                if (apoHealth.RenderEndpoint)
                {
                    it.State = 0;
                    it.Detail = "活动播放端点已挂载 SFX / MFX，并指向当前在位的 APO 音效组件。";
                }
                else
                {
                    it.State = 2;
                    it.Detail = "播放端点音效通道未生效：" + (apoHealth.RenderProblem ?? "未找到活动的耳机播放端点") + "。";
                    it.FixId = "driver";
                    it.FixLabel = "修复";
                }
                items.Add(it);
            }

            // 6.5) 音频引擎是否真正加载了 APO（管理员权限下核验）
            {
                var it = new DiagItem();
                it.Key = "audiodg";
                it.Title = "音频引擎加载";
                if (apoHealth.AudiodgChecked && apoHealth.AudiodgLoaded)
                {
                    it.State = 0;
                    it.Detail = "音频引擎 audiodg 已加载 CmApoIce.dll，音效正在生效。";
                }
                else if (apoHealth.AudiodgChecked && !apoHealth.AudiodgLoaded)
                {
                    it.State = 2;
                    it.Detail = "音频引擎 audiodg 正在运行但没有加载 CmApoIce.dll，音效当前不会生效。";
                    it.FixId = "driver";
                    it.FixLabel = "修复";
                }
                else if (!FxStore.IsElevated())
                {
                    it.State = apoHealth.StructuralReady ? 0 : 1;
                    it.Detail = apoHealth.StructuralReady
                        ? "非管理员运行，无法核验音频引擎模块；绑定检查已通过（以管理员运行修复或安装器检查时会核验 audiodg）。"
                        : "非管理员运行，无法核验音频引擎模块；请先修好上面未通过的项。";
                }
                else
                {
                    it.State = 0;
                    it.Detail = apoHealth.AudiodgDetail + "；播放声音时会自动加载音效组件。";
                }
                items.Add(it);
            }

            // 6.6) 录音端点音效通道（麦克风启用时）
            {
                var it = new DiagItem();
                it.Key = "capture";
                it.Title = "录音端点音效通道";
                if (!apoHealth.CaptureActivePresent)
                {
                    it.State = 0;
                    it.Detail = "未检测到活动的耳机录音端点（麦克风未启用或不支持），跳过。";
                }
                else if (apoHealth.CaptureEndpoint)
                {
                    it.State = 0;
                    it.Detail = "活动录音端点已挂载 MFX，并指向当前在位的 APO 音效组件，麦克风音效可用。";
                }
                else
                {
                    it.State = 2;
                    it.Detail = "录音端点音效通道未生效：" + (apoHealth.CaptureProblem ?? "录音端点未绑定音效") + "。";
                    it.FixId = "driver";
                    it.FixLabel = "修复";
                }
                items.Add(it);
            }

            // 7) 耳机在线
            {
                var it = new DiagItem();
                it.Key = "device";
                it.Title = "耳机设备";
                DeviceSnapshot snap = null;
                try { snap = DeviceProbe.Scan(); } catch { }
                if (snap == null)
                {
                    it.State = 1;
                    it.Detail = "设备探测失败，稍后点「重新检查」再试。";
                }
                else if (snap.Unknown)
                {
                    it.State = 1;
                    it.Detail = "系统暂时读不到设备信息（可能正在重启），稍后重试。";
                }
                else if (snap.Present)
                {
                    it.State = 0;
                    it.Detail = snap.Name + "，驱动 " + snap.DriverVersion + "。";
                }
                else
                {
                    it.State = 2;
                    it.Detail = "没有检测到耳机。请确认 2.4G 接收器已插好、耳机已开机。";
                }
                items.Add(it);
            }

            // 8) 音频服务
            {
                var it = new DiagItem();
                it.Key = "services";
                it.Title = "系统音频服务";
                string s1, s2;
                bool a = ServiceRunning("Audiosrv", out s1);
                bool b = ServiceRunning("AudioEndpointBuilder", out s2);
                if (a && b)
                {
                    it.State = 0;
                    it.Detail = "Audiosrv 与 AudioEndpointBuilder 都在运行。";
                }
                else
                {
                    it.State = 2;
                    it.Detail = "音频服务未运行（Audiosrv=" + s1 + "，AudioEndpointBuilder=" + s2 + "），系统会没有声音。";
                    it.FixId = "services";
                    it.FixLabel = "启动";
                }
                items.Add(it);
            }

            // 9) 默认播放设备
            {
                var it = new DiagItem();
                it.Key = "defaults";
                it.Title = "默认播放设备";
                string def = AudioSession.GetDefaultId(0, 0);
                FxStore f = FxStore.Open(false);
                if (f.Bound && f.EndpointId != null && def != null &&
                    string.Equals(def, f.EndpointId, StringComparison.OrdinalIgnoreCase))
                {
                    it.State = 0;
                    it.Detail = "系统默认播放设备就是耳机。";
                }
                else if (f.Bound)
                {
                    it.State = 1;
                    it.Detail = "默认播放设备不是耳机，音效可能听不出来。";
                    it.FixId = "defaults";
                    it.FixLabel = "设为耳机";
                }
                else
                {
                    it.State = 1;
                    it.Detail = "耳机端点还没挂载音效，先修好上面的驱动项。";
                }
                items.Add(it);
            }

            // 10) 管理员权限
            {
                var it = new DiagItem();
                it.Key = "admin";
                it.Title = "管理员权限";
                if (FxStore.IsElevated())
                {
                    it.State = 0;
                    it.Detail = "当前以管理员身份运行，修复可以直接执行。";
                }
                else
                {
                    it.State = 1;
                    it.Detail = "当前不是管理员。点「一键修复」时会自动请求管理员授权。";
                }
                items.Add(it);
            }

            // 11) 配置文件
            {
                var it = new DiagItem();
                it.Key = "config";
                it.Title = "配置文件";
                string path = AppSettings.SettingsPath;
                string dir = Path.GetDirectoryName(path);
                bool ok = true;
                string why = "";
                try
                {
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    string probe = Path.Combine(dir, ".write-test");
                    File.WriteAllText(probe, "ok");
                    File.Delete(probe);
                }
                catch (Exception ex)
                {
                    ok = false;
                    why = ex.Message;
                }
                if (ok)
                {
                    it.State = 0;
                    it.Detail = "设置文件可读写：" + path;
                }
                else
                {
                    it.State = 1;
                    it.Detail = "设置文件写不进去（" + why + "），音量等设置不会被记住。";
                }
                items.Add(it);
            }

            return items;
        }

        private static bool ServiceRunning(string name, out string state)
        {
            try
            {
                using (ServiceController sc = new ServiceController(name))
                {
                    state = sc.Status == ServiceControllerStatus.Running ? "运行中" : sc.Status.ToString();
                    return sc.Status == ServiceControllerStatus.Running;
                }
            }
            catch (Exception ex)
            {
                state = "读取失败";
                return false;
            }
        }

        // 不需要重装驱动的单项修复。返回是否成功，msg 为给用户看的说明。
        public static bool FixSimple(string fixId, string drvDir, string baseDir, out string msg)
        {
            msg = "";
            if (fixId == "services")
            {
                string m1, m2;
                bool ok = StartService("Audiosrv", out m1);
                bool ok2 = StartService("AudioEndpointBuilder", out m2);
                msg = m1 + " " + m2;
                return ok && ok2;
            }
            if (fixId == "sdk")
            {
                return CopySdk(baseDir, out msg);
            }
            if (fixId == "defaults")
            {
                string log = AudioSession.FixStaleDefaults();
                FxStore f = FxStore.Open(false);
                if (f.Bound && f.EndpointId != null)
                {
                    AudioSession s = null;
                    try
                    {
                        s = AudioSession.OpenById(f.EndpointId);
                        if (s != null && s.SetAsDefault()) { msg = "默认播放设备已设为耳机。" + log; return true; }
                    }
                    catch (Exception ex) { msg = "设置默认设备失败：" + ex.Message; return false; }
                    finally { if (s != null) s.Dispose(); }
                }
                msg = "没有找到可用的耳机端点：" + log;
                return false;
            }
            msg = "这一项目前只能手动处理。";
            return false;
        }

        private static bool StartService(string name, out string msg)
        {
            try
            {
                using (ServiceController sc = new ServiceController(name))
                {
                    if (sc.Status == ServiceControllerStatus.Running) { msg = name + " 已在运行。"; return true; }
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                    msg = name + " 已启动。";
                    return true;
                }
            }
            catch (Exception ex)
            {
                msg = name + " 启动失败（" + ex.Message + "），需要管理员权限。";
                return false;
            }
        }

        private static bool CopySdk(string baseDir, out string msg)
        {
            var sources = new List<string>();
            string up = Path.GetFullPath(Path.Combine(baseDir, ".."));
            sources.Add(Path.Combine(up, "vendor\\sdk"));
            sources.Add(Path.Combine(Path.GetFullPath(Path.Combine(baseDir, @"..\..")), "app\\vendor\\sdk"));
            string env = Environment.GetEnvironmentVariable("ZHUB_XEAR_SRC");
            if (!string.IsNullOrEmpty(env)) sources.Add(env);
            sources.Add(@"D:\ZHUAUDIO HUB (CM002X1)\UI");

            int copied = 0;
            foreach (string n in SdkFiles)
            {
                if (File.Exists(Path.Combine(baseDir, n))) continue;
                foreach (string dir in sources)
                {
                    try
                    {
                        string cand = Path.Combine(dir, n);
                        if (File.Exists(cand))
                        {
                            File.Copy(cand, Path.Combine(baseDir, n), true);
                            copied++;
                            break;
                        }
                    }
                    catch { }
                }
            }
            if (copied > 0) { msg = "已补齐 " + copied + " 个 SDK 文件。"; return true; }
            msg = "找不到可用的 SDK 来源（vendor\\sdk、原版目录都没有），请重新运行安装包。";
            return false;
        }
    }
}
