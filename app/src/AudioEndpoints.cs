using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ZhubHub
{
    internal sealed class EndpointInfo
    {
        public string Id;
        public string Name;
        public bool IsCapture;
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        int GetCount(out uint count);
        int Item(uint index, out IMMDevice device);
    }

    // 枚举当前活动的播放/录音端点，用来判断耳机现在走的是 USB 还是蓝牙
    internal static class AudioEndpoints
    {
        private const int DEVICE_STATE_ACTIVE = 0x1;
        private const int STGM_READ = 0;

        public static List<EndpointInfo> List(bool capture)
        {
            var list = new List<EndpointInfo>();
            IMMDeviceCollection col = null;
            try
            {
                var en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                IntPtr p;
                int hr = en.EnumAudioEndpoints(capture ? 1 : 0, DEVICE_STATE_ACTIVE, out p);
                if (hr != 0 || p == IntPtr.Zero) return list;
                col = (IMMDeviceCollection)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);
                uint n;
                if (col.GetCount(out n) != 0) return list;
                for (uint i = 0; i < n; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0 || dev == null) continue;
                    try
                    {
                        string id;
                        if (dev.GetId(out id) != 0 || string.IsNullOrEmpty(id)) continue;
                        list.Add(new EndpointInfo { Id = id, Name = FriendlyName(dev), IsCapture = capture });
                    }
                    finally { Marshal.ReleaseComObject(dev); }
                }
            }
            catch { }
            finally { if (col != null) { try { Marshal.ReleaseComObject(col); } catch { } } }
            return list;
        }

        private static string FriendlyName(IMMDevice dev)
        {
            try
            {
                IntPtr ps;
                if (dev.OpenPropertyStore(STGM_READ, out ps) != 0 || ps == IntPtr.Zero) return "";
                var store = (IPropertyStore)Marshal.GetObjectForIUnknown(ps);
                Marshal.Release(ps);
                try
                {
                    var key = new PROPERTYKEY();
                    key.fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
                    key.pid = 14;
                    PROPVARIANT pv;
                    if (store.GetValue(ref key, out pv) != 0) return "";
                    try
                    {
                        return pv.vt == 31 ? (Marshal.PtrToStringUni(pv.ptr) ?? "") : "";
                    }
                    finally { PropVariantClear(ref pv); }
                }
                finally { Marshal.ReleaseComObject(store); }
            }
            catch { return ""; }
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pv);

        // 名字里带这些词的端点也认（设备被改名时的兜底）
        public static bool IsZhuAudio(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("ZhuAudio", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("ZG3", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("竹林鸟", StringComparison.Ordinal) >= 0;
        }

        // C-Media 芯片（VB 视频/C-Media 声卡都用这个 VID）；只在认不出型号时兜底
        public static bool IsCMedia(EndpointInfo e)
        {
            if (e == null) return false;
            try
            {
                string inst = LinkProbe.InstanceFor(e.Id, e.IsCapture);
                return !string.IsNullOrEmpty(inst)
                    && inst.IndexOf("VID_0D8C", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        // 是不是这套耳机的端点：优先认硬件 ID（同款不同只、用户改过设备名都能认出来），
        // 认不出再退回名字关键字。USB/2.4G 与蓝牙两套 ID 都覆盖。
        public static bool IsTarget(EndpointInfo e)
        {
            if (e == null) return false;
            try
            {
                string inst = LinkProbe.InstanceFor(e.Id, e.IsCapture);
                if (!string.IsNullOrEmpty(inst))
                {
                    // USB 直连 / 2.4G 接收器：C-Media 0334
                    if (inst.IndexOf("VID_0D8C&PID_0334", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    // 蓝牙：耳机端 VID/PID（同一型号的所有机器一致）
                    if (inst.IndexOf("VID&000105D6_PID&000A", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            catch { }
            return IsZhuAudio(e.Name);
        }
    }
}
