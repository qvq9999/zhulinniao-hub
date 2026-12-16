using System;
using System.IO;
using System.Management;
using Microsoft.Win32;

namespace ZhubHub
{
    internal sealed class DeviceSnapshot
    {
        public bool Present;
        public bool Unknown;       // 探测本身失败（WMI 异常等）：界面应保持上次状态，不要当成「未连接」
        public string Name = "未检测到耳机";
        public string InstanceId = "";
        public bool ApoBound;      // 播放音效真实生效（端点绑定到在位 APO 组件 + 音频引擎已加载/未发现异常）
        public bool MicApoBound;   // 麦克风音效真实生效
        public bool ApoInstalled;  // 本机存在 C-Media 音效组件
        public string DriverVersion = "—";

        // 当前实际出声的通路
        public LinkKind Link = LinkKind.None;
        public string RenderId;
        public string CaptureId;
        public string BtAddress = "";
        public int Battery = -1;   // 蓝牙电量百分比，-1 表示读不到
    }

    internal static class DeviceProbe
    {
        private const string DeviceClassesRoot =
            @"SYSTEM\CurrentControlSet\Control\DeviceClasses\{6994ad04-93ef-11d0-a3cc-00a0c9223196}";
        private const string ApoObjectKey = @"Device Parameters\FX\0";

        public static DeviceSnapshot Scan()
        {
            var snap = new DeviceSnapshot();

            // 1) 设备是否存在，取音频接口节点（MI_00）的名称
            //    WMI 偶发异常/驱动重启瞬间查不到，会导致误报「未连接」：
            //    先重试 WMI，仍失败则用注册表 Enum 兜底，两者都拿不到才标记 Unknown。
            bool queried = false;
            for (int attempt = 0; attempt < 3 && !queried; attempt++)
            {
                try
                {
                    string bestName = null;
                    string bestId = null;
                    int bestScore = -1;

                    using (var searcher = new ManagementObjectSearcher(
                        "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB\\\\VID_0D8C%'"))
                    {
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            string name = mo["Name"] as string;
                            string id = mo["PNPDeviceID"] as string;
                            if (string.IsNullOrEmpty(id)) continue;
                            // 同款耳机换了 PID 也要认：PID_0334 或名字带 ZhuAudio/ZG3/竹林鸟
                            if (id.IndexOf("PID_0334", StringComparison.OrdinalIgnoreCase) < 0
                                && !AudioEndpoints.IsZhuAudio(name)) continue;

                            int score = 0;
                            if (id.IndexOf("MI_00", StringComparison.OrdinalIgnoreCase) >= 0) score = 3;
                            else if (id.IndexOf("MI_", StringComparison.OrdinalIgnoreCase) >= 0) score = 1;
                            if (!string.IsNullOrEmpty(name) &&
                                name.IndexOf("Composite", StringComparison.OrdinalIgnoreCase) < 0) score++;

                            if (score > bestScore)
                            {
                                bestScore = score;
                                bestId = id;
                                bestName = name;
                            }
                        }
                    }

                    queried = true;
                    if (bestId != null)
                    {
                        snap.Present = true;
                        snap.InstanceId = bestId;
                        if (!string.IsNullOrEmpty(bestName)) snap.Name = bestName;
                    }
                }
                catch
                {
                    System.Threading.Thread.Sleep(60);
                }
            }

            // 注册表兜底：设备实例键存在即视为在位（WMI 不可用时的可靠判据）
            if (!queried || !snap.Present)
            {
                string regId = ReadPresentFromRegistry();
                if (regId != null)
                {
                    snap.Present = true;
                    if (string.IsNullOrEmpty(snap.InstanceId)) snap.InstanceId = regId;
                    if (snap.Name == "未检测到耳机") snap.Name = ReadFriendlyFromInstance(regId) ?? "ZhuAudio 耳机";
                    queried = true;
                }
            }

            // 完全无法判断（例如注册表也读不到且 WMI 抛异常）→ 标 Unknown，界面沿用上次状态
            if (!queried) snap.Unknown = true;
            else if (!snap.Present) snap.Unknown = false;

            // 1.5) 当前实际出声的通路：USB（含 2.4G 接收器）还是蓝牙
            try
            {
                LinkInfo link = LinkProbe.Detect();
                if (link.Kind != LinkKind.None)
                {
                    snap.Link = link.Kind;
                    snap.RenderId = link.RenderId;
                    snap.CaptureId = link.CaptureId;
                    snap.BtAddress = link.BtAddress;
                    snap.Battery = link.Battery;
                    snap.Present = true;
                    queried = true;

                    string clean = CleanEndpointName(link.RenderName);
                    if (!string.IsNullOrEmpty(clean)) snap.Name = clean;
                    snap.InstanceId = link.Kind == LinkKind.Bluetooth
                        ? FormatMac(link.BtAddress)
                        : (string.IsNullOrEmpty(snap.InstanceId) ? "USB 音频端点" : snap.InstanceId);
                    if (link.Kind == LinkKind.Bluetooth)
                    {
                        string dv = ReadDriverVersionForEndpoint(link.RenderId);
                        if (!string.IsNullOrEmpty(dv)) snap.DriverVersion = dv;
                    }
                }
            }
            catch
            {
            }

            // 2) 音效通道是否真实生效（设备节点绑定 + 在位 APO 组件 + 端点指向在位组件 + DLL 落地）
            try
            {
                ApoHealthReport hr = ApoHealth.Evaluate(false);
                snap.ApoBound = hr.RenderReady;
                snap.MicApoBound = hr.MicReady;
            }
            catch
            {
            }

            // 3) 本机是否装了 C-Media 音效组件
            try
            {
                snap.ApoInstalled = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    @"..\..\driver\apo\CmApoIce.dll"));
            }
            catch
            {
            }

            if (snap.Link == LinkKind.Bluetooth)
            {
                if (string.IsNullOrEmpty(snap.DriverVersion) || snap.DriverVersion == "—")
                    snap.DriverVersion = "系统蓝牙音频";
            }
            else
            {
                snap.DriverVersion = ReadPnpDriverVersion();
            }
            return snap;
        }

        // 注册表兜底：USB 下的 C-Media 音频接口节点存在且未被禁用 → 在位。
        // 同款耳机可能换 PID，所以 PID_0334 之外也认名字里带 ZhuAudio/ZG3/竹林鸟的节点。
        private static string ReadPresentFromRegistry()
        {
            try
            {
                using (RegistryKey usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB"))
                {
                    if (usb == null) return null;
                    foreach (string key in usb.GetSubKeyNames())
                    {
                        if (!key.StartsWith("VID_0D8C&PID_", StringComparison.OrdinalIgnoreCase)) continue;
                        if (key.IndexOf("&MI_00", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        bool sameModel = key.IndexOf("PID_0334", StringComparison.OrdinalIgnoreCase) >= 0;
                        using (RegistryKey k = usb.OpenSubKey(key))
                        {
                            if (k == null) continue;
                            foreach (string inst in k.GetSubKeyNames())
                            {
                                using (RegistryKey ik = k.OpenSubKey(inst))
                                {
                                    if (ik == null) continue;
                                    object flags = ik.GetValue("ConfigFlags");
                                    if (flags is int && ((int)flags & 0x1) != 0) continue; // CONFIGFLAG_DISABLED
                                    string fn = ik.GetValue("FriendlyName") as string;
                                    if (!sameModel && !AudioEndpoints.IsZhuAudio(fn)) continue;
                                    return @"USB\" + key + @"\" + inst;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static string ReadFriendlyFromInstance(string instanceId)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\" + instanceId))
                {
                    if (k == null) return null;
                    string fn = k.GetValue("FriendlyName") as string;
                    return string.IsNullOrEmpty(fn) ? null : fn;
                }
            }
            catch { return null; }
        }

        // "耳机 (2- ZhuAudio ZG3)" → "ZhuAudio ZG3"
        private static string CleanEndpointName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            int l = name.IndexOf('(');
            int r = name.LastIndexOf(')');
            string s = (l >= 0 && r > l) ? name.Substring(l + 1, r - l - 1) : name;
            s = s.Trim();
            // Windows 给重名设备自动加的 "2- " 前缀去掉
            int dash = -1;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '-' && i > 0) { dash = i; break; }
                if (s[i] < '0' || s[i] > '9') break;
            }
            if (dash > 0 && dash + 1 < s.Length && s[dash + 1] == ' ') s = s.Substring(dash + 2).Trim();
            return s.Length == 0 ? null : s;
        }

        // 111F38DCC195 → 11:1F:38:DC:C1:95
        private static string FormatMac(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length != 12) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < 12; i += 2)
            {
                if (sb.Length > 0) sb.Append(':');
                sb.Append(hex.Substring(i, 2));
            }
            return sb.ToString();
        }

        // 蓝牙端点的驱动版本：从设备实例的 Driver 描述符到类键里取
        private static string ReadDriverVersionForEndpoint(string endpointId)
        {
            try
            {
                string inst = LinkProbe.InstanceFor(endpointId, false);
                if (string.IsNullOrEmpty(inst)) return null;
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\" + inst))
                {
                    if (k == null) return null;
                    string drv = k.GetValue("Driver") as string;
                    if (string.IsNullOrEmpty(drv)) return null;
                    using (RegistryKey ck = Registry.LocalMachine.OpenSubKey(
                        @"SYSTEM\CurrentControlSet\Control\Class\" + drv))
                    {
                        if (ck == null) return null;
                        return ck.GetValue("DriverVersion") as string;
                    }
                }
            }
            catch { return null; }
        }

        private static string ReadPnpDriverVersion()
        {
            // WMI 的 Win32_PnPSignedDriver 有缓存，换驱动后仍报旧值；
            // 直接看设备实例的 Driver 指向，再到类键里读 DriverVersion 才是当前值。
            // 设备实例 ID 随主机/USB 口变化，必须实时枚举，不能写死。
            try
            {
                string inst = FxStore.FindPresentDeviceInstanceId();
                if (!string.IsNullOrEmpty(inst))
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                        @"SYSTEM\CurrentControlSet\Enum\" + inst))
                    {
                        if (k != null)
                        {
                            string drv = k.GetValue("Driver") as string;
                            if (!string.IsNullOrEmpty(drv))
                            {
                                using (RegistryKey ck = Registry.LocalMachine.OpenSubKey(
                                    @"SYSTEM\CurrentControlSet\Control\Class\" + drv))
                                {
                                    if (ck != null)
                                    {
                                        string v = ck.GetValue("DriverVersion") as string;
                                        if (!string.IsNullOrEmpty(v)) return v;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT DriverVersion FROM Win32_PnPSignedDriver WHERE DeviceID LIKE 'USB\\\\VID_0D8C&PID_0334&MI_00%'"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        string v = mo["DriverVersion"] as string;
                        if (!string.IsNullOrEmpty(v)) return v;
                    }
                }
            }
            catch
            {
            }
            return "—";
        }    }
}
