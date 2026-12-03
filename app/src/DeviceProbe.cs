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
        public bool ApoBound;      // 端点已绑定音效通道
        public bool ApoInstalled;  // 本机存在 C-Media 音效组件
        public string DriverVersion = "—";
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
                        "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB\\\\VID_0D8C&PID_0334%'"))
                    {
                        foreach (ManagementObject mo in searcher.Get())
                        {
                            string name = mo["Name"] as string;
                            string id = mo["PNPDeviceID"] as string;
                            if (string.IsNullOrEmpty(id)) continue;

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
                    if (snap.Name == "未检测到耳机") snap.Name = "ZhuAudio ZG3";
                    queried = true;
                }
            }

            // 完全无法判断（例如注册表也读不到且 WMI 抛异常）→ 标 Unknown，界面沿用上次状态
            if (!queried) snap.Unknown = true;
            else if (!snap.Present) snap.Unknown = false;

            // 2) 音效通道是否已绑定（看设备节点 #GlobalTopo 下是否真写入了 C-Media SFX）
            try
            {
                snap.ApoBound = FxStore.HasRealBinding();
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

            snap.DriverVersion = ReadPnpDriverVersion();
            return snap;
        }

        // 注册表兜底：USB\VID_0D8C&PID_0334&MI_00 下存在设备实例且未被禁用 → 在位
        private static string ReadPresentFromRegistry()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\USB\VID_0D8C&PID_0334&MI_00"))
                {
                    if (k == null) return null;
                    foreach (string inst in k.GetSubKeyNames())
                    {
                        using (RegistryKey ik = k.OpenSubKey(inst))
                        {
                            if (ik == null) continue;
                            object flags = ik.GetValue("ConfigFlags");
                            if (flags is int && ((int)flags & 0x1) != 0) continue; // CONFIGFLAG_DISABLED
                            return @"USB\VID_0D8C&PID_0334&MI_00\" + inst;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static string ReadPnpDriverVersion()
        {
            // WMI 的 Win32_PnPSignedDriver 有缓存，换驱动后仍报旧值；
            // 直接看设备实例的 Driver 指向，再到类键里读 DriverVersion 才是当前值。
            try
            {
                const string inst = @"SYSTEM\CurrentControlSet\Enum\USB\VID_0D8C&PID_0334&MI_00\6&2d7ffe23&0&0000";
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(inst))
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
