using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace ZhubHub
{
    // 内置“修复音效”引擎：不再启动外置 PowerShell / 终端窗口。
    // 直接以隐藏进程调用系统 pnputil 并捕获输出，逐步骤向界面上报，供软件内可视化进度页显示。
    // 逻辑与 repair-apo.ps1 保持一致：健康早退 -> 暂存/安装驱动 -> 重装扩展包 -> 安装 APO 组件 -> 重启设备 -> 缺失时重建节点。
    internal static class RepairEngine
    {
        private const string RenderRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";

        // emit 行协议： "#STEP n title" / "#DONE ok|fail message" / 其余为普通日志
        public static void Run(string drvDir, Action<string> emit)
        {
            try
            {
                emit("#STEP 1 检测当前音效状态");
                ApoHealthReport h = ApoHealth.Evaluate(true);
                emit(Describe(h));
                emit("音频引擎：" + h.AudiodgDetail);
                if (!string.IsNullOrEmpty(h.ComponentInstance)) emit("在位 APO 组件：" + h.ComponentInstance);

                if (h.AllReady)
                {
                    emit("驱动、音效组件、播放/录音端点与音频引擎均已就绪，跳过重装（不重启设备，不影响其它程序声音）。");
                    emit("#DONE ok 音效通道已就绪，无需修复。");
                    return;
                }

                if (!Directory.Exists(drvDir) || !File.Exists(Path.Combine(drvDir, "ext\\CM002X1_Ext.inf")))
                {
                    emit("#DONE fail 找不到驱动目录：" + drvDir);
                    return;
                }

                // 设备实例 ID 里的 "6&xxxx&0&0000" 由 USB 端口路径生成，每台电脑/每个 USB 口都不同，
                // 必须实时枚举当前在位的耳机实例，绝不能使用写死的实例 ID。
                string dev = FxStore.FindPresentDeviceInstanceId();
                emit("耳机设备实例：" + (dev ?? "未检测到（耳机未连接）"));

                emit("#STEP 2 暂存驱动包");
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "base\\CM002X1.Inf")));
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "apo\\CM002X1_APO.inf")));
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "ext\\CM002X1_Ext.inf")));

                if (dev == null)
                {
                    // 耳机没插：驱动包已进系统驱动库，插上后由即插即用自动安装 base + 扩展包（含音效挂载）。
                    emit("耳机当前未连接，驱动包已暂存到系统驱动库，插上耳机后系统会自动安装并挂载音效。");
                    emit("#DONE ok 驱动已暂存，插上耳机后自动安装生效。");
                    return;
                }

                emit("#STEP 3 安装基础驱动");
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "base\\CM002X1.Inf"), "/install"));
                Thread.Sleep(1500);

                emit("#STEP 4 清理并重装扩展包");
                string extOem = FindExtOem();
                if (extOem != null)
                {
                    emit("卸载陈旧扩展包 " + extOem);
                    emit(Pnputil("/delete-driver", extOem, "/uninstall", "/force"));
                    Thread.Sleep(2000);
                }
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "ext\\CM002X1_Ext.inf"), "/install"));
                Thread.Sleep(1500);

                // APO 组件设备（SWD\DRIVERENUM\...CMAPO...）必须单独用 /install 安装/重配到 CM002X1_APO.inf：
                // 只把 APO 包暂存进驱动库、靠扩展包的 AddComponent 不会重建它。驱动被卸载重装后
                // 该组件节点会掉回通用 SoftwareComponent，CmApoIce.dll 不再被 audiodg 加载，
                // 表现为绑定/端点键都在但音效、均衡器完全没有效果。
                if (!TestApo())
                {
                    emit("#STEP 5 安装 APO 音效组件");
                    emit(Pnputil("/add-driver", Path.Combine(drvDir, "apo\\CM002X1_APO.inf"), "/install"));
                    Thread.Sleep(2000);
                    emit("APO 组件已安装=" + TestApo());
                }

                emit("#STEP 6 重启耳机设备");
                dev = WaitPresent(6000) ?? dev;
                if (dev != null)
                {
                    emit("重启设备：" + dev);
                    emit(Pnputil("/restart-device", "/deviceid", dev));
                }
                else
                {
                    emit("未找到在位耳机，跳过重启设备");
                }

                emit("#STEP 7 等待音效通道生效");
                bool ok = false;
                h = null;
                for (int i = 0; i < 6; i++)
                {
                    Thread.Sleep(1500);
                    h = ApoHealth.Evaluate(false);
                    if (h.StructuralReady) h = ApoHealth.Evaluate(true); // 结构就绪后播静音促使 audiodg 建管线并核验
                    emit("第 " + (i + 1) + " 次检测：" + Describe(h));
                    if (h.AllReady) { ok = true; break; }
                }

                // 驱动与端点结构都成立，但 audiodg 仍没加载 CmApoIce.dll：
                // 重启音频服务强制 audiodg 重建，再播静音探针复核
                if (!ok && h != null && h.StructuralReady && h.AudiodgChecked && !h.AudiodgLoaded)
                {
                    emit("#STEP 8 音频引擎未加载音效组件，重启音频服务");
                    for (int attempt = 0; attempt < 2 && !ok; attempt++)
                    {
                        string info;
                        bool rs = FxStore.RestartEndpointDevice(out info);
                        emit("重启音频服务=" + rs + " " + (info ?? ""));
                        Thread.Sleep(1500);
                        for (int i = 0; i < 6; i++)
                        {
                            h = ApoHealth.Evaluate(true);
                            emit("音频服务重启后第 " + (attempt + 1) + "-" + (i + 1) + " 次检测：" + Describe(h));
                            if (h.AllReady) { ok = true; break; }
                            Thread.Sleep(1500);
                        }
                        if (!(h != null && h.AudiodgChecked && !h.AudiodgLoaded)) break;
                    }
                }

                // APO 已注册但端点没挂上 FX 绑定、绑定落在已失效的旧端点上、或录音端点没挂上，都等于音效不生效；
                // 移除设备节点并重扫，让扩展包的 AddReg / AddComponent 真正落到新的活动节点上
                bool needRebuild = !ok && (h == null || !h.StructuralReady || (h.CaptureActivePresent && !h.CaptureEndpoint));
                if (needRebuild)
                {
                    emit("#STEP 9 端点未绑定，重建设备节点");
                    dev = WaitPresent(3000);
                    if (dev != null)
                    {
                        emit("移除设备：" + dev);
                        emit(Pnputil("/remove-device", dev));
                        Thread.Sleep(3000);
                    }
                    else
                    {
                        emit("未找到在位耳机，跳过移除设备");
                    }
                    emit(Pnputil("/scan-devices"));

                    for (int i = 0; i < 20; i++)
                    {
                        Thread.Sleep(2000);
                        h = ApoHealth.Evaluate(false);
                        if (h.StructuralReady) h = ApoHealth.Evaluate(true);
                        emit("第 " + (i + 1) + " 次检测：" + Describe(h));
                        ok = h.AllReady;
                        if (ok) break;
                        if (i == 3 || i == 8 || i == 13)
                        {
                            string d2 = FxStore.FindPresentDeviceInstanceId();
                            if (d2 == null) continue;
                            if (i == 8)
                            {
                                emit("重新应用扩展包");
                                emit(Pnputil("/add-driver", Path.Combine(drvDir, "ext\\CM002X1_Ext.inf"), "/install"));
                            }
                            emit("重启设备：" + d2);
                            emit(Pnputil("/restart-device", "/deviceid", d2));
                        }
                    }

                    // 重扫后结构已就绪但仍只有音频引擎没加载：再重启一次音频服务兜底
                    if (!ok && h != null && h.StructuralReady && h.AudiodgChecked && !h.AudiodgLoaded)
                    {
                        emit("音频引擎仍未加载音效组件，重启音频服务");
                        string info;
                        emit("重启音频服务=" + FxStore.RestartEndpointDevice(out info) + " " + (info ?? ""));
                        Thread.Sleep(1500);
                        for (int i = 0; i < 6 && !ok; i++)
                        {
                            h = ApoHealth.Evaluate(true);
                            emit("音频服务重启后第 " + (i + 1) + " 次检测：" + Describe(h));
                            ok = h.AllReady;
                            if (!ok) Thread.Sleep(1500);
                        }
                    }
                }

                emit("#STEP 10 完成");
                if (ok)
                {
                    emit("#DONE ok 驱动、音效组件、播放/录音端点与音频引擎均已就绪，音效 / 均衡器可以生效。");
                }
                else if (h == null || !h.Present)
                {
                    emit("#DONE fail 未检测到耳机。请插好耳机后重新打开软件并点「修复音效」。");
                }
                else if (!h.RenderReady)
                {
                    emit("#DONE fail 音效通道仍未就绪（" + FailReason(h) + "）。请拔插一次耳机或重启电脑后再试。");
                }
                else if (h.CaptureActivePresent && !h.CaptureEndpoint)
                {
                    emit("#DONE fail 播放音效已生效，但录音端点音效未就绪（" + h.CaptureProblem + "）。请拔插一次耳机或重启电脑后再试。");
                }
                else
                {
                    emit("#DONE fail 音效通道仍未就绪。请拔插一次耳机或重启电脑后再试。");
                }
            }
            catch (Exception ex)
            {
                emit("#DONE fail 修复过程出错：" + ex.Message);
            }
        }

        private static string Describe(ApoHealthReport h)
        {
            var sb = new StringBuilder();
            sb.Append("耳机在位=").Append(h.Present);
            sb.Append(" 设备绑定=").Append(h.DeviceNodeBound);
            sb.Append(" 音效组件=").Append(h.ComponentBound);
            sb.Append(" 组件DLL=").Append(h.ComponentDll);
            sb.Append(" 播放端点=").Append(h.RenderEndpoint);
            if (h.CaptureActivePresent) sb.Append(" 录音端点=").Append(h.CaptureEndpoint);
            sb.Append(" 音频引擎=");
            if (h.AudiodgChecked) sb.Append(h.AudiodgLoaded ? "已加载" : "未加载");
            else sb.Append("未核验");
            return sb.ToString();
        }

        private static string FailReason(ApoHealthReport h)
        {
            if (!h.ComponentBound || !h.ComponentDll) return "APO 音效组件未正确安装";
            if (!h.DeviceNodeBound) return "耳机设备节点未绑定 C-Media 音效";
            if (!h.RenderEndpoint) return h.RenderProblem ?? "播放端点未指向在位音效组件";
            if (h.AudiodgChecked && !h.AudiodgLoaded) return "音频引擎未加载 CmApoIce.dll";
            return "音效通道未就绪";
        }

        private static string WaitPresent(int maxMs)
        {
            int waited = 0;
            while (true)
            {
                string id = FxStore.FindPresentDeviceInstanceId();
                if (id != null) return id;
                if (waited >= maxMs) return null;
                Thread.Sleep(500);
                waited += 500;
            }
        }

        private static string Pnputil(params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo();
                psi.FileName = "pnputil.exe";
                var cmd = new StringBuilder();
                foreach (string a in args)
                {
                    if (cmd.Length > 0) cmd.Append(' ');
                    // 开关参数不加引号，路径参数加引号
                    if (a.StartsWith("/") && a.IndexOf(' ') < 0) cmd.Append(a);
                    else cmd.Append('"').Append(a).Append('"');
                }
                psi.Arguments = cmd.ToString();
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.Default;
                psi.StandardErrorEncoding = Encoding.Default;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(60000))
                    {
                        try { p.Kill(); } catch { }
                        return "pnputil 超时";
                    }
                    string s = (o + e).Trim();
                    if (s.Length == 0) return "(exit " + p.ExitCode + ")";
                    if (p.ExitCode != 0) s += " (exit " + p.ExitCode + ")";
                    return s;
                }
            }
            catch (Exception ex) { return "pnputil 调用失败：" + ex.Message; }
        }

        /// <summary>APO 音效组件是否真的装好（组件节点在位且绑定 APO 类 + System32\drivers\CmApoIce.dll 存在）。</summary>
        public static bool TestApo()
        {
            ApoHealthReport h = ApoHealth.Evaluate(false);
            return h.ComponentBound && h.ComponentDll;
        }

        public static bool ActiveEndpointReady()
        {
            return ApoHealth.Evaluate(false).RenderEndpoint;
        }

        /// <summary>安装器 / --repaircheck 用：完整校验（含静音探针核验 audiodg 已加载 APO）。</summary>
        public static bool IsReadyForCheck()
        {
            return ApoHealth.Evaluate(true).AllReady;
        }

        public static string FindExtOem()
        {
            try
            {
                string o = Pnputil("/enum-drivers");
                // 输出字段名会随系统语言变化（发布名称 / Published Name），所以不按字段名解析：
                // 记住最近出现的 oemNN.inf，块内只要出现 CM002X1_Ext 就认定是扩展包。
                string[] lines = o.Split('\n');
                string pub = null;
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;
                    Match m = Regex.Match(line, @"oem\d+\.inf",
                            RegexOptions.IgnoreCase);
                    if (m.Success) { pub = m.Value; continue; }
                    if (pub != null && line.IndexOf("CM002X1_Ext", StringComparison.OrdinalIgnoreCase) >= 0)
                        return pub;
                }
            }
            catch { }
            return null;
        }

        // 子进程入口：--repairchild/--repair <drvDir> <logPath> [resultPath]，
        // 把引擎输出逐行写日志供主界面轮询显示；resultPath 写入 ok / fail 供安装器判定结果。
        public static int RunChild(string drvDir, string logPath, string resultPath = null)
        {
            bool sawOk = false;
            bool sawFail = false;
            try
            {
                using (var sw = new StreamWriter(logPath, false, new UTF8Encoding(false)))
                {
                    sw.AutoFlush = true;
                    Run(drvDir, delegate(string line)
                    {
                        sw.WriteLine(line);
                        if (line != null && line.StartsWith("#DONE "))
                        {
                            if (line.StartsWith("#DONE ok")) sawOk = true;
                            else sawFail = true;
                        }
                    });
                }
            }
            catch { sawFail = true; }

            string verdict = (!sawFail && sawOk) ? "ok" : "fail";
            if (!string.IsNullOrEmpty(resultPath))
            {
                try { File.WriteAllText(resultPath, verdict, new UTF8Encoding(false)); } catch { }
            }
            return verdict == "ok" ? 0 : 1;
        }
    }
}