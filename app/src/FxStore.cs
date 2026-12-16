using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ZhubHub
{
    /// <summary>
    /// C-Media APO 参数存储：HKLM\...\MMDevices\Audio\{Render|Capture}\{端点}\FxProperties\{上下文}\User
    /// 值名形如 "{GUID},pid"，DWORD。
    /// </summary>
    internal static class FxKeys
    {
        // 属性 GUID
        public const string SFX = "{5E96E4D9-FF2C-4D84-9BD6-FE10CF815009}";
        public const string EQ = "{BD341FFB-9FD1-4ED4-8159-7999D546EA8A}";
        public const string SurroundHP = "{C020CDBF-756F-4B6D-9031-BE6E20CF1C9F}";
        public const string SurroundMax = "{31AF2432-4E37-47C5-9785-9D9529E07129}";
        public const string MicNr = "{B1132012-70C8-49CF-B860-E34ADA163170}";
        public const string MicVoice = "{3BC6329A-2397-4FF3-92F5-2CD9894BB889}";
        public const string VocalCancel = "{64805010-C7E7-4408-9BE0-658ED5DD0ED2}";
        public const string VrmsLimit = "{9287D038-9DDE-4472-9509-D1EE9371C1D6}";

        // 属性上下文（FxProperties 下的子键）
        public const string CtxSFX = "{c31a35a5-22ec-425e-9b74-b64700f067da}";
        public const string CtxMFX = "{4c6c316b-c24f-421c-a266-690540cabd11}";
        public const string CtxEFX = "{9c97fb8f-7c45-4ef3-a5a8-67d0ac630e8f}";

        public const string RenderRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
        public const string CaptureRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";

        // 真实的 APO 绑定落在设备节点（#GlobalTopo）下，而不是端点的 FxProperties
        public const string DeviceClassesRoot =
            @"SYSTEM\CurrentControlSet\Control\DeviceClasses\{6994ad04-93ef-11d0-a3cc-00a0c9223196}";
        public const string FxClsidValue = "{D04E05A6-594B-4FB6-A80D-01AF5EED7D1D},13";
        public const string SfxClsid = "22677C05-5EC6-443C-8082-8D4A1662F4A3";

        public static string Key(string guid, int pid)
        {
            return guid + "," + pid.ToString(CultureInfo.InvariantCulture);
        }

        public static string ContextFor(string valueName)
        {
            string g = valueName.ToLowerInvariant();
            if (g.StartsWith("{5e96e4d9") || g.StartsWith("{bd341ffb") || g.StartsWith("{554be46d") ||
                g.StartsWith("{64805010") || g.StartsWith("{b1132012") || g.StartsWith("{3bc6329a") ||
                g.StartsWith("{9306f425") || g.StartsWith("{540ceeeb"))
                return CtxMFX;
            if (g.StartsWith("{c020cdbf") || g.StartsWith("{31af2432") || g.StartsWith("{f9736e6b") ||
                g.StartsWith("{9287d038"))
                return CtxEFX;
            return CtxSFX;
        }
    }

    internal sealed class FxStore
    {
        public string EndpointId;
        public string EndpointGuid;
        public bool Bound;
        /// <summary>true = 录音（麦克风）端点，false = 播放（耳机）端点。</summary>
        public bool Capture;

        /// <summary>自动找到挂了 C-Media 音效的耳机端点。</summary>
        /// 同一设备重枚举/换 USB 口后会留下已失效的旧端点（DeviceState != 1），其 FxProperties 里可能仍残留音效上下文；
        /// 所以这里按「活动端点优先、耳机硬件 ID 优先」挑，不能直接取注册表顺序里的第一个。
        public static FxStore Open(bool capture)
        {
            var s = new FxStore();
            s.Capture = capture;
            string root = capture ? FxKeys.CaptureRoot : FxKeys.RenderRoot;
            string probe = capture ? FxKeys.CtxMFX : FxKeys.CtxSFX;

            FxStore best = null;
            int bestScore = -1;
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(root))
                {
                    if (k == null) return s;
                    foreach (string sub in k.GetSubKeyNames())
                    {
                        int score;
                        using (RegistryKey ep = k.OpenSubKey(sub))
                        {
                            if (ep == null) continue;
                            using (RegistryKey fx = ep.OpenSubKey("FxProperties"))
                            {
                                if (fx == null) continue;
                                using (RegistryKey ctx = fx.OpenSubKey(probe))
                                {
                                    if (ctx == null) continue;
                                }
                            }
                            object st = ep.GetValue("DeviceState");
                            bool active = st is int && (int)st == 1;
                            score = active ? 4 : 0;
                        }
                        string inst = EndpointInstanceOf(root, sub);
                        if (!string.IsNullOrEmpty(inst) &&
                            inst.IndexOf("VID_0D8C&PID_0334", StringComparison.OrdinalIgnoreCase) >= 0) score += 2;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = new FxStore();
                            best.Capture = capture;
                            best.EndpointGuid = sub;
                            best.EndpointId = (capture ? "{0.0.1.00000000}." : "{0.0.0.00000000}.") + sub;
                            best.Bound = true;
                        }
                    }
                }
            }
            catch
            {
            }
            return best ?? s;
        }

        // ---------- 设备实例 / 端点归属 ----------

        public const string EndpointInstanceValue = "{b3f8fa53-0004-438e-9003-51a46e139bfc},2";

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceID, uint flags);

        /// <summary>读取某个 MMDevices 端点背后挂的设备实例 ID（去掉 "{n}." 前缀）。</summary>
        public static string EndpointInstanceOf(string root, string guidSub)
        {
            try
            {
                using (RegistryKey p = Registry.LocalMachine.OpenSubKey(root + "\\" + guidSub + "\\Properties"))
                {
                    if (p == null) return null;
                    string s = p.GetValue(EndpointInstanceValue) as string;
                    if (string.IsNullOrEmpty(s)) return null;
                    if (s[0] == '{')
                    {
                        int dot = s.IndexOf("}.");
                        if (dot > 0) s = s.Substring(dot + 2);
                    }
                    return s;
                }
            }
            catch { return null; }
        }

        /// <summary>
        /// 动态找出当前在位的耳机 USB 音频接口实例（USB\VID_0D8C&amp;PID_0334&amp;MI_00\...）。
        /// 实例 ID 里的 "6&amp;xxxx&amp;0&amp;0000" 随主机/USB 口变化，绝不能写死某一台机器上的值。
        /// 耳机未连接或已移除时返回 null。
        /// </summary>
        public static string FindPresentDeviceInstanceId()
        {
            try
            {
                using (RegistryKey usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB"))
                {
                    if (usb == null) return null;
                    foreach (string key in usb.GetSubKeyNames())
                    {
                        if (!key.StartsWith("VID_0D8C&PID_0334&MI_00", StringComparison.OrdinalIgnoreCase)) continue;
                        using (RegistryKey k = usb.OpenSubKey(key))
                        {
                            if (k == null) continue;
                            foreach (string inst in k.GetSubKeyNames())
                            {
                                using (RegistryKey ik = k.OpenSubKey(inst))
                                {
                                    if (ik == null) continue;
                                    object flags = ik.GetValue("ConfigFlags");
                                    if (flags is int && ((int)flags & 0x1) != 0) continue; // 已禁用
                                }
                                string id = "USB\\" + key + "\\" + inst;
                                uint devInst;
                                // 0 = CM_LOCATE_DEVNODE_NORMAL，只在设备当前在位时成功
                                if (CM_Locate_DevNodeW(out devInst, id, 0) == 0) return id;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private string FxPath
        {
            get
            {
                string root = EndpointGuid == null ? null : FindRoot(EndpointGuid);
                return root == null ? null : root + "\\" + EndpointGuid + "\\FxProperties";
            }
        }

        /// <summary>找出被 C-Media 音效真实绑定的耳机设备实例（USB\VID_0D8C&amp;PID_0334&amp;MI_00\...）。</summary>
        public static string FindDeviceInstanceId()
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(FxKeys.DeviceClassesRoot))
                {
                    if (root == null) return null;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        if (sub.IndexOf("USB#VID_0D8C&PID_0334&MI_00#", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        using (RegistryKey fx = root.OpenSubKey(sub + "\\#GlobalTopo\\Device Parameters\\FX\\0"))
                        {
                            if (fx == null) continue;
                            object ov = fx.GetValue(FxKeys.FxClsidValue);
                            string clsid = ov as string;
                            if (clsid == null)
                            {
                                string[] arr = ov as string[];
                                if (arr != null && arr.Length > 0) clsid = arr[0];
                            }
                            if (clsid == null || clsid.IndexOf(FxKeys.SfxClsid, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        }
                        int s = sub.IndexOf("##?#", StringComparison.Ordinal);
                        int e = sub.LastIndexOf("#{", StringComparison.Ordinal);
                        if (s < 0 || e <= s + 4) continue;
                        return sub.Substring(s + 4, e - s - 4).Replace('#', '\\');
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>音效是否真正绑到了当前在位的耳机设备上（设备节点 FX\0 里有 C-Media SFX，且实例就是当前在位实例）。</summary>
        public static bool HasRealBinding()
        {
            return ApoHealth.Evaluate(false).DeviceNodeBound;
        }

        public static bool IsElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 强制重载音效（兜底手段，正常切换不需要）：重启 Windows 音频服务，让所有音频流重建并重新加载 APO。
        /// 正常路径是走原版 SDK 下发属性（见 XearSdk），点一下即生效，不需要重启任何东西；
        /// 只有在 SDK 不可用、又必须让参数生效时才需要调用。会中断所有程序的声音约半秒，需要管理员权限。
        /// </summary>
        public static bool RestartEndpointDevice(out string info)
        {
            info = null;
            if (!IsElevated()) { info = "需要管理员权限"; return false; }
            try
            {
                using (var svc = new System.ServiceProcess.ServiceController("Audiosrv"))
                {
                    var stopped = new List<System.ServiceProcess.ServiceController>();
                    foreach (var d in svc.DependentServices)
                    {
                        try
                        {
                            if (d.Status == System.ServiceProcess.ServiceControllerStatus.Running)
                            {
                                d.Stop();
                                d.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                                stopped.Add(d);
                            }
                        }
                        catch { }
                    }
                    if (svc.Status != System.ServiceProcess.ServiceControllerStatus.Stopped)
                    {
                        svc.Stop();
                        svc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                    }
                    svc.Start();
                    svc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
                    foreach (var d in stopped)
                    {
                        try { d.Start(); d.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(5)); }
                        catch { }
                    }
                }
                info = "ok";
                return true;
            }
            catch (Exception ex)
            {
                info = ex.Message;
                return false;
            }
        }

        private static string FindRoot(string guid)
        {
            foreach (string root in new[] { FxKeys.RenderRoot, FxKeys.CaptureRoot })
            {
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(root + "\\" + guid))
                    {
                        if (k != null) return root;
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        public Dictionary<string, int> ReadAll()
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string path = FxPath;

            if (path != null)
            {
                try
                {
                    using (RegistryKey fx = Registry.LocalMachine.OpenSubKey(path))
                    {
                        if (fx != null)
                        {
                            foreach (string ctxName in fx.GetSubKeyNames())
                            {
                                using (RegistryKey user = fx.OpenSubKey(ctxName + "\\User"))
                                {
                                    if (user == null) continue;
                                    foreach (string name in user.GetValueNames())
                                    {
                                        object v = user.GetValue(name);
                                        if (v is int) result[name] = (int)v;
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            // SDK 读回来的是设备真正生效的值，优先用它覆盖注册表快照
            if (XearSdk.Ready)
            {
                foreach (string key in XearSdk.MappedKeys(Capture))
                {
                    int v, err;
                    if (XearSdk.TryGet(Capture, key, out v, out err)) result[key] = v;
                }
            }
            return result;
        }

        public bool Write(string valueName, int value, out string error)
        {
            error = null;

            // 首选：走原版 SDK 下发。只有它才能让音效「点一下就生效」；
            // 直接写注册表的话 APO 不会重新读参数（之前「点了没反应」就卡在这里）。
            int sdkErr;
            if (XearSdk.TrySet(Capture, valueName, value, out sdkErr)) return true;

            string path = FxPath;
            if (path == null) { error = "未找到音效端点"; return false; }

            try
            {
                using (RegistryKey fx = Registry.LocalMachine.OpenSubKey(
                    path, RegistryKeyPermissionCheck.ReadSubTree, RegistryRights.ReadKey))
                {
                    if (fx == null) { error = "音效属性存储不可读"; return false; }

                    string target = null;
                    foreach (string ctxName in fx.GetSubKeyNames())
                    {
                        using (RegistryKey user = fx.OpenSubKey(ctxName + "\\User"))
                        {
                            if (user == null) continue;
                            foreach (string n in user.GetValueNames())
                            {
                                if (string.Equals(n, valueName, StringComparison.OrdinalIgnoreCase)) { target = ctxName; break; }
                            }
                        }
                        if (target != null) break;
                    }

                    if (target == null)
                    {
                        error = "参数未初始化（需以管理员身份修复音效后再试）";
                        return false;
                    }

                    // 只申请 SetValue 权限：Administrators 组通常只有这个权限，申请 WriteKey 会被拒
                    using (RegistryKey user2 = fx.OpenSubKey(
                        target + "\\User",
                        RegistryKeyPermissionCheck.ReadWriteSubTree,
                        RegistryRights.SetValue | RegistryRights.ReadKey))
                    {
                        if (user2 == null) { error = "参数键不可写"; return false; }
                        try
                        {
                            user2.SetValue(valueName, value, RegistryValueKind.DWord);
                        }
                        catch (UnauthorizedAccessException)
                        {
                            error = "需要管理员权限";
                            return false;
                        }
                        return true;
                    }
                }
            }
            catch (System.Security.SecurityException)
            {
                error = "需要管理员权限";
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                error = "需要管理员权限";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return false;
            }
        }
        // ---------- 均衡器 ----------
        public double[] ReadEq()
        {
            var eq = new double[10];
            Dictionary<string, int> all = ReadAll();
            for (int i = 0; i < 10; i++)
            {
                int v;
                if (all.TryGetValue(FxKeys.Key(FxKeys.EQ, i + 1), out v)) eq[i] = v;
            }
            return eq;
        }

        /// <summary>EQ 总开关（pid 0）。读不到时按开启处理。</summary>
        public bool ReadEqOn()
        {
            Dictionary<string, int> all = ReadAll();
            int v;
            if (!all.TryGetValue(FxKeys.Key(FxKeys.EQ, 0), out v)) return true;
            return v != 0;
        }

        public bool SetEqOn(bool on, out string error)
        {
            return Write(FxKeys.Key(FxKeys.EQ, 0), on ? 1 : 0, out error);
        }

        public bool WriteEq(double[] gains, out string error)        {
            error = null;
            bool any = false;
            for (int i = 0; i < 10 && i < gains.Length; i++) if (Math.Abs(gains[i]) > 0.01) any = true;

            string err;
            if (!Write(FxKeys.Key(FxKeys.EQ, 0), any ? 1 : 0, out err)) { error = err; return false; }
            for (int i = 0; i < 10 && i < gains.Length; i++)
            {
                int v = (int)Math.Round(gains[i]);
                if (v > 20) v = 20;
                if (v < -20) v = -20;
                if (!Write(FxKeys.Key(FxKeys.EQ, i + 1), v, out err)) { error = err; return false; }
            }
            return true;
        }

        /// <summary>写入完整 EQ：增益 + 频点 + Q + 滤波类型（官方预设使用）。</summary>
        public bool WriteEqFull(double[] gains, int[] freqs, int[] qs, int[] types, out string error)
        {
            error = null;
            string err;
            // 官方套用预设时 EQ 总开关保持开启（pid 0 = 1），平坦预设也一样
            if (!Write(FxKeys.Key(FxKeys.EQ, 0), 1, out err)) { error = err; return false; }

            for (int i = 0; i < 10; i++)
            {
                int g = i < gains.Length ? (int)Math.Round(gains[i]) : 0;
                if (g > 20) g = 20;
                if (g < -20) g = -20;
                if (!Write(FxKeys.Key(FxKeys.EQ, i + 1), g, out err)) { error = err; return false; }
                if (freqs != null && i < freqs.Length && !Write(FxKeys.Key(FxKeys.EQ, 11 + i), freqs[i], out err)) { error = err; return false; }
                if (qs != null && i < qs.Length && !Write(FxKeys.Key(FxKeys.EQ, 21 + i), qs[i], out err)) { error = err; return false; }
                if (types != null && i < types.Length && !Write(FxKeys.Key(FxKeys.EQ, 31 + i), types[i], out err)) { error = err; return false; }
            }
            return true;
        }
    }

    internal sealed class FxParam
    {
        public string GroupGuid;
        public int Pid;
        public string Label;
        public string Unit = "";
        public int Min;
        public int Max;
        public int Value;
        public string[] ModeNames; // 非空表示模式选择（单选）

        public bool IsMode { get { return ModeNames != null && ModeNames.Length > 0; } }
        public string Key { get { return FxKeys.Key(GroupGuid, Pid); } }
    }

    internal sealed class FxEffect
    {
        public string Id;
        public string Name;
        public string Desc;
        public string EnabledKey;
        public bool Capture;
        public bool Enabled;
        public List<FxParam> Params = new List<FxParam>();
    }

    internal static class FxCatalog
    {
        private static FxParam Slider(string guid, int pid, string label, int min, int max, string unit)
        {
            var p = new FxParam();
            p.GroupGuid = guid;
            p.Pid = pid;
            p.Label = label;
            p.Min = min;
            p.Max = max;
            p.Unit = unit;
            return p;
        }

        private static FxParam Modes(string guid, int pid, string label, params string[] names)
        {
            var p = new FxParam();
            p.GroupGuid = guid;
            p.Pid = pid;
            p.Label = label;
            p.Min = 0;
            p.Max = names.Length - 1;
            p.ModeNames = names;
            return p;
        }

        private static FxEffect Make(string id, string name, string desc, string guid, int enabledPid)
        {
            var fx = new FxEffect();
            fx.Id = id;
            fx.Name = name;
            fx.Desc = desc;
            fx.EnabledKey = FxKeys.Key(guid, enabledPid);
            return fx;
        }

        /// <summary>播放端效果，与官方 XearONE 的 6 个开关一一对应。</summary>
        public static List<FxEffect> Create()
        {
            var list = new List<FxEffect>();

            FxEffect surround = Make("surround", "Xear 7.1环绕", "音乐/游戏或电影模式，可调房间大小",
                FxKeys.SurroundHP, 0);
            surround.Params.Add(Modes(FxKeys.SurroundHP, 5, "环绕模式", "音乐 / 游戏", "电影"));
            surround.Params.Add(Modes(FxKeys.SurroundHP, 2, "房间大小", "小房间", "中房间", "大房间"));
            list.Add(surround);

            FxEffect brilliant = Make("brilliant", "Xear 音频明亮化", "提亮高频，声音更通透",
                FxKeys.SFX, 0);
            brilliant.Params.Add(Slider(FxKeys.SFX, 1, "明亮等级", 0, 10, ""));
            list.Add(brilliant);

            FxEffect bass = Make("bass", "Xear 动态低频", "补足低频下潜，可调截取频段",
                FxKeys.SFX, 5);
            bass.Params.Add(Slider(FxKeys.SFX, 7, "低频等级", 0, 10, ""));
            bass.Params.Add(Slider(FxKeys.SFX, 8, "低音频段截取", 100, 400, "Hz"));
            list.Add(bass);

            FxEffect smart = Make("smartvol", "Xear 智能音量", "自动拉平忽大忽小的音量",
                FxKeys.SFX, 9);
            smart.Params.Add(Slider(FxKeys.SFX, 10, "等级", 0, 100, ""));
            smart.Params.Add(Modes(FxKeys.SFX, 11, "模式", "音乐 (高动态)", "演说 (低动态)"));
            list.Add(smart);

            FxEffect clarity = Make("clarity", "Xear 人声清晰化", "提升中频细节，人声更靠前",
                FxKeys.SFX, 2);
            clarity.Params.Add(Slider(FxKeys.SFX, 3, "清晰化等级", 0, 10, ""));
            clarity.Params.Add(Slider(FxKeys.SFX, 4, "通话噪音抑制", 0, 20, "dB"));
            list.Add(clarity);

            FxEffect max = Make("surroundmax", "Xear 环绕扩增", "更强的空间化处理，看电影用",
                FxKeys.SurroundMax, 0);
            list.Add(max);

            return list;
        }

        /// <summary>录音端（麦克风）效果，与官方麦克风面板一致。</summary>
        public static List<FxEffect> CreateMic()
        {
            var list = new List<FxEffect>();

            FxEffect nr = Make("micnr", "麦克风降噪", "压制键盘、风扇等环境噪声",
                FxKeys.MicNr, 0);
            nr.Capture = true;
            nr.Params.Add(Slider(FxKeys.MicNr, 1, "强度", 6, 40, ""));
            list.Add(nr);

            FxEffect mv = Make("magicvoice", "Xear 魔幻音效", "把声音变成怪兽、卡通或异性",
                FxKeys.MicVoice, 2);
            mv.Capture = true;
            mv.Params.Add(Modes(FxKeys.MicVoice, 3, "模式", "怪兽", "卡通", "男生", "女生"));
            list.Add(mv);

            return list;
        }
    }
}
