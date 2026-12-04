using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ZhubHub
{
    internal enum LinkKind
    {
        None = 0,
        Usb = 1,        // USB 直连或 2.4G 接收器（两者在系统里都是 USB 音频设备）
        Bluetooth = 2
    }

    internal sealed class LinkInfo
    {
        public LinkKind Kind = LinkKind.None;
        public string RenderId;
        public string RenderName;
        public string CaptureId;
        public string BtAddress = "";
        public int Battery = -1;   // -1 表示读不到
    }

    // 判断耳机当前走的是 USB(含 2.4G 接收器) 还是蓝牙，并读取蓝牙电量。
    // 端点归属看 MMDevices 注册表里该端点的设备实例 ID：
    //   USB\VID_0D8C&PID_0334...        → USB
    //   BTHENUM\{0000110b...}          → 蓝牙 A2DP
    //   BTHHFENUM\BthHFPAudio\...      → 蓝牙免提
    // 电量走设备节点属性 {104EA319-6EE2-4701-BD47-8DDBF425BBE5},2（Windows 设置页显示的就是它）。
    internal static class LinkProbe
    {
        private const string MmAudioRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\";
        private const string InstanceIdValue = "{b3f8fa53-0004-438e-9003-51a46e139bfc},2";
        private const string HfpAgService = "{0000111e-0000-1000-8000-00805f9b34fb}";

        public static LinkInfo Detect()
        {
            var info = new LinkInfo();
            List<EndpointInfo> renders = AudioEndpoints.List(false);
            List<EndpointInfo> captures = AudioEndpoints.List(true);

            // 认不出具体型号时（例如用户改过设备名、同款换了 PID），退一步按 C-Media 芯片认
            bool hasTarget = false;
            for (int i = 0; i < renders.Count; i++) if (AudioEndpoints.IsTarget(renders[i])) { hasTarget = true; break; }

            string defRender = AudioSession.GetDefaultId(0, 0);
            string best = null;
            string bestName = null;
            LinkKind bestKind = LinkKind.None;

            // 1) 系统默认播放设备就是这只耳机 → 当前实际出声的通路就是它
            if (!string.IsNullOrEmpty(defRender))
            {
                for (int i = 0; i < renders.Count; i++)
                {
                    EndpointInfo e = renders[i];
                    if (!string.Equals(e.Id, defRender, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!Match(e, hasTarget)) break;
                    best = e.Id;
                    bestName = e.Name;
                    bestKind = KindOf(e.Id, false);
                    break;
                }
            }

            // 2) 默认设备不是它（例如被手动切到扬声器）→ 优先 USB，其次蓝牙 A2DP，
            //    最后才用蓝牙免提（HFP 是单声道，只适合通话）
            if (best == null)
            {
                int bestScore = -1;
                for (int i = 0; i < renders.Count; i++)
                {
                    EndpointInfo e = renders[i];
                    if (!Match(e, hasTarget)) continue;
                    LinkKind k = KindOf(e.Id, false);
                    if (k == LinkKind.None) continue;
                    int score = k == LinkKind.Usb ? 3 : (IsHandsFree(e.Name) ? 1 : 2);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = e.Id;
                        bestName = e.Name;
                        bestKind = k;
                    }
                }
            }

            info.Kind = bestKind;
            info.RenderId = best;
            info.RenderName = bestName;

            // 录音端点跟播放端点保持同一条通路
            string defCapture = AudioSession.GetDefaultId(1, 0);
            string capBest = null;
            for (int pass = 0; pass < 2 && capBest == null; pass++)
            {
                for (int i = 0; i < captures.Count; i++)
                {
                    EndpointInfo e = captures[i];
                    if (!Match(e, hasTarget)) continue;
                    if (pass == 0)
                    {
                        if (bestKind != LinkKind.None && KindOf(e.Id, true) != bestKind) continue;
                        capBest = e.Id;
                        break;
                    }
                    capBest = e.Id;
                }
            }
            if (capBest == null && !string.IsNullOrEmpty(defCapture))
            {
                for (int i = 0; i < captures.Count; i++)
                {
                    if (string.Equals(captures[i].Id, defCapture, StringComparison.OrdinalIgnoreCase)
                        && Match(captures[i], hasTarget))
                    {
                        capBest = captures[i].Id;
                        break;
                    }
                }
            }
            info.CaptureId = capBest;

            if (bestKind == LinkKind.Bluetooth)
            {
                info.BtAddress = AddressOf(best);
                info.Battery = ReadBattery(info.BtAddress);
            }
            return info;
        }

        // 从蓝牙端点反查耳机蓝牙地址（形如 111F38DCC195）
        private static string AddressOf(string endpointId)
        {
            string inst = InstanceOf(endpointId, false);
            if (string.IsNullOrEmpty(inst)) return "";
            int p = inst.LastIndexOf('&');
            if (p < 0) return "";
            string tail = inst.Substring(p + 1);
            int u = tail.IndexOf('_');
            string head = u > 0 ? tail.Substring(0, u) : tail;
            if (head.Length > 12) head = head.Substring(head.Length - 12);
            if (IsHex12(head)) return head.ToUpperInvariant();
            // 形如 ...&BluetoothDevice_111F38DCC195：取末尾 12 位
            if (tail.Length >= 12 && IsHex12(tail.Substring(tail.Length - 12)))
                return tail.Substring(tail.Length - 12).ToUpperInvariant();
            return "";
        }

        private static bool IsHex12(string s)
        {
            if (s == null || s.Length != 12) return false;
            for (int i = 0; i < 12; i++)
            {
                char c = s[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f');
                if (!hex) return false;
            }
            return true;
        }

        private static string InstanceOf(string endpointId, bool capture)
        {            if (string.IsNullOrEmpty(endpointId)) return null;
            int i = endpointId.LastIndexOf('{');
            int j = endpointId.LastIndexOf('}');
            if (i < 0 || j <= i) return null;
            string guid = endpointId.Substring(i, j - i + 1);
            string path = MmAudioRoot + (capture ? "Capture" : "Render") + @"\" + guid + @"\Properties";
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(path))
                {
                    if (k == null) return null;
                    string s = k.GetValue(InstanceIdValue) as string;
                    return Normalize(s);
                }
            }
            catch { return null; }
        }

        // "{1}.USB\VID_0D8C..." → "USB\VID_0D8C..."
        private static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (s[0] == '{')
            {
                int dot = s.IndexOf("}.");
                if (dot > 0) return s.Substring(dot + 2);
            }
            return s;
        }

        public static LinkKind KindOf(string endpointId, bool capture)
        {
            string inst = InstanceOf(endpointId, capture);
            if (string.IsNullOrEmpty(inst)) return LinkKind.None;
            if (inst.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase)
                || inst.StartsWith("BTHHFENUM", StringComparison.OrdinalIgnoreCase)
                || inst.StartsWith("BTHLE", StringComparison.OrdinalIgnoreCase))
                return LinkKind.Bluetooth;
            if (inst.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))
                return LinkKind.Usb;
            return LinkKind.None;
        }

        private static bool Match(EndpointInfo e, bool hasTarget)
        {
            if (AudioEndpoints.IsTarget(e)) return true;
            return !hasTarget && AudioEndpoints.IsCMedia(e);
        }
        private static bool IsHandsFree(string name)
        {
            return name != null && name.IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // 端点背后的设备实例 ID（去掉了前缀里的 {n}.），拿不到返回 null
        public static string InstanceFor(string endpointId, bool capture)
        {
            return InstanceOf(endpointId, capture);
        }

        // ===== 电量 =====

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key,
            out uint type, IntPtr buffer, ref uint size, uint flags);

        // 遍历 HFP AG 节点，读 {104EA319-...},2。
        // 先按当前端点的蓝牙地址精确匹配；匹配不到（地址格式不同/多设备）再退回「第一个有电量的节点」。
        public static int ReadBattery(string address)
        {
            int byAddress = ScanBattery(address);
            if (byAddress >= 0) return byAddress;
            if (!string.IsNullOrEmpty(address)) return ScanBattery("");
            return -1;
        }

        private static int ScanBattery(string address)
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\BTHENUM"))
                {
                    if (root == null) return -1;
                    string[] svcs = root.GetSubKeyNames();
                    foreach (string svc in svcs)
                    {
                        if (!svc.StartsWith(HfpAgService, StringComparison.OrdinalIgnoreCase)) continue;
                        using (RegistryKey sk = root.OpenSubKey(svc))
                        {
                            if (sk == null) continue;
                            string[] insts = sk.GetSubKeyNames();
                            foreach (string inst in insts)
                            {
                                if (!string.IsNullOrEmpty(address)
                                    && inst.IndexOf(address, StringComparison.OrdinalIgnoreCase) < 0) continue;
                                int v = ReadNode(@"BTHENUM\" + svc + @"\" + inst);
                                if (v >= 0) return v;
                            }
                        }
                    }
                }
            }
            catch { }
            return -1;
        }

        private static int ReadNode(string instanceId)
        {
            try
            {
                uint devInst;
                if (CM_Locate_DevNodeW(out devInst, instanceId, 0) != 0) return -1;

                var key = new DEVPROPKEY();
                key.fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5");
                key.pid = 2;

                uint type = 0;
                uint size = 1;
                IntPtr buf = Marshal.AllocHGlobal(4);
                try
                {
                    int hr = CM_Get_DevNode_PropertyW(devInst, ref key, out type, buf, ref size, 0);
                    if (hr != 0 || size < 1) return -1;
                    int v = (int)Marshal.ReadByte(buf);
                    if (v < 0 || v > 100) return -1;
                    return v;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { return -1; }
        }
    }
}
