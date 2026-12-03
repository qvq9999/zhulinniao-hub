using System;
using System.IO;
using System.Management;
using Microsoft.Win32;

namespace ZhubHub
{
    internal sealed class DeviceSnapshot
    {
        public bool Present;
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

                if (bestId != null)
                {
                    snap.Present = true;
                    snap.InstanceId = bestId;
                    if (!string.IsNullOrEmpty(bestName)) snap.Name = bestName;
                }
            }
            catch
            {
            }

            // 2) 音效通道是否已绑定（端点 FxProperties 里出现 C-Media 上下文即视为已绑定）
            try
            {
                FxStore render = FxStore.Open(false);
                snap.ApoBound = render.Bound && render.EndpointGuid != null;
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
