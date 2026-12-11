using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace ZhubHub
{
    // 内置“修复音效”引擎：不再启动外置 PowerShell / 终端窗口。
    // 直接以隐藏进程调用系统 pnputil 并捕获输出，逐步骤向界面上报，供软件内可视化进度页显示。
    // 逻辑与 repair-apo.ps1 保持一致：健康早退 -> 暂存/安装驱动 -> 重装扩展包 -> 重启设备 -> 缺失时重建节点。
    internal static class RepairEngine
    {
        private const string SfxClsid = "22677C05";
        private const string ApoClass = @"SYSTEM\CurrentControlSet\Control\Class\{5989fce8-9cd0-467d-8a6a-5419e31529d4}";
        private const string ApoObj = @"AudioEngine\AudioProcessingObjects\{22677C05-5EC6-443C-8082-8D4A1662F4A3}";
        private const string RenderRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
        private const string CtxSfx = "{c31a35a5-22ec-425e-9b74-b64700f067da}";
        private const string FallbackDev = @"USB\VID_0D8C&PID_0334&MI_00\6&2d7ffe23&0&0000";

        // emit 行协议： "#STEP n title" / "#DONE ok|fail message" / 其余为普通日志
        public static void Run(string drvDir, Action<string> emit)
        {
            try
            {
                emit("#STEP 1 检测当前音效状态");
                bool apo = TestApo();
                bool fx = FxStore.HasRealBinding();
                bool act = TestActiveEndpoint();
                emit("驱动注册=" + apo + "  音效绑定=" + fx + "  活动端点=" + act);

                if (apo && fx && act)
                {
                    emit("驱动、音效通道与活动端点均已就绪，跳过重装（不重启设备，不影响其它程序声音）。");
                    emit("#DONE ok 音效通道已就绪，无需修复。");
                    return;
                }

                if (!Directory.Exists(drvDir) || !File.Exists(Path.Combine(drvDir, "ext\\CM002X1_Ext.inf")))
                {
                    emit("#DONE fail 找不到驱动目录：" + drvDir);
                    return;
                }

                string dev = FxStore.FindDeviceInstanceId() ?? FallbackDev;

                emit("#STEP 2 暂存驱动包");
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "base\\CM002X1.Inf")));
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "apo\\CM002X1_APO.inf")));
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "ext\\CM002X1_Ext.inf")));

                emit("#STEP 3 安装基础驱动");
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "base\\CM002X1.Inf"), "/install"));

                emit("#STEP 4 清理并重装扩展包");
                string extOem = FindExtOem();
                if (extOem != null)
                {
                    emit("卸载陈旧扩展包 " + extOem);
                    emit(Pnputil("/delete-driver", extOem, "/uninstall", "/force"));
                    System.Threading.Thread.Sleep(2000);
                }
                emit(Pnputil("/add-driver", Path.Combine(drvDir, "ext\\CM002X1_Ext.inf"), "/install"));

                emit("#STEP 5 重启耳机设备");
                emit(Pnputil("/restart-device", "/deviceid", dev));
                System.Threading.Thread.Sleep(3000);

                bool ok = FxStore.HasRealBinding() && TestActiveEndpoint();
                if (!ok)
                {
                    emit("#STEP 6 端点未绑定，重建设备节点");
                    emit(Pnputil("/remove-device", dev));
                    System.Threading.Thread.Sleep(3000);
                    emit(Pnputil("/scan-devices"));

                    emit("#STEP 7 等待音效绑定");
                    for (int i = 0; i < 15; i++)
                    {
                        System.Threading.Thread.Sleep(3000);
                        ok = FxStore.HasRealBinding() && TestActiveEndpoint();
                        emit("第 " + (i + 1) + " 次检测：绑定=" + FxStore.HasRealBinding() + " 活动=" + TestActiveEndpoint());
                        if (ok) break;
                        if (i == 6)
                        {
                            emit(Pnputil("/add-driver", Path.Combine(drvDir, "ext\\CM002X1_Ext.inf"), "/install"));
                            emit(Pnputil("/restart-device", "/deviceid", dev));
                        }
                    }
                }

                emit("#STEP 8 完成");
                if (ok) emit("#DONE ok 驱动与音效通道已就绪，音效 / 均衡器可以生效。");
                else emit("#DONE fail 音效通道仍未绑定。请拔插一次耳机或重启电脑后再试。");
            }
            catch (Exception ex)
            {
                emit("#DONE fail 修复过程出错：" + ex.Message);
            }
        }

        private static string Pnputil(params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo();
                psi.FileName = "pnputil.exe";
                foreach (string a in args) psi.Arguments += "\"" + a + "\" ";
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
                    p.WaitForExit(60000);
                    string s = (o + e).Trim();
                    return s.Length > 0 ? s : "(exit " + p.ExitCode + ")";
                }
            }
            catch (Exception ex) { return "pnputil 调用失败：" + ex.Message; }
        }

        public static bool TestApo()
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(ApoClass))
                {
                    if (root == null) return false;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        using (RegistryKey k = root.OpenSubKey(sub + "\\" + ApoObj))
                            if (k != null) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool ActiveEndpointReady()
        {
            return TestActiveEndpoint();
        }

        private static bool TestActiveEndpoint()
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(RenderRoot))
                {
                    if (root == null) return false;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        using (RegistryKey k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            object st = k.GetValue("DeviceState");
                            if (!(st is int) || (int)st != 1) continue;
                            using (RegistryKey ctx = k.OpenSubKey("FxProperties\\" + CtxSfx))
                                if (ctx != null) return true;
                        }
                    }
                }
            }
            catch { }
            return false;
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
                    System.Text.RegularExpressions.Match m =
                        System.Text.RegularExpressions.Regex.Match(line, @"oem\d+\.inf",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success) { pub = m.Value; continue; }
                    if (pub != null && line.IndexOf("CM002X1_Ext", StringComparison.OrdinalIgnoreCase) >= 0)
                        return pub;
                }
            }
            catch { }
            return null;
        }

        // 子进程入口：--repairchild <drvDir> <logPath>，把引擎输出逐行写日志供主界面轮询显示
        public static int RunChild(string drvDir, string logPath)
        {
            try
            {
                using (var sw = new StreamWriter(logPath, false, new UTF8Encoding(false)))
                {
                    sw.AutoFlush = true;
                    Run(drvDir, delegate(string line) { sw.WriteLine(line); });
                }
                return 0;
            }
            catch { return 1; }
        }
    }
}