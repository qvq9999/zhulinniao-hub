using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ZhubHub
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PROPERTYKEY
    {
        public Guid fmtid;
        public int pid;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct PROPVARIANT
    {
        [FieldOffset(0)] public short vt;
        [FieldOffset(2)] public short r1;
        [FieldOffset(4)] public short r2;
        [FieldOffset(6)] public short r3;
        [FieldOffset(8)] public int p1;
        [FieldOffset(12)] public int p2;
        [FieldOffset(8)] public IntPtr ptr;
        [FieldOffset(8)] public byte b0;
        [FieldOffset(8)] public long l0;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        int GetCount(out uint count);
        int GetAt(uint index, out PROPERTYKEY key);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        int Commit();
    }

    internal static class EpProbe
    {
        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pv);

        public static void Run(string outPath, string endpointId)
        {
            var sb = new StringBuilder();
            IMMDevice dev = null;
            try
            {
                var en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                int hr = en.GetDevice(endpointId, out dev);
                sb.AppendLine("getdevice=" + hr.ToString("X8"));
                if (hr == 0 && dev != null)
                {
                    IntPtr ps;
                    hr = dev.OpenPropertyStore(0 /*STGM_READ*/, out ps);
                    sb.AppendLine("openstore=" + hr.ToString("X8"));
                    if (hr == 0 && ps != IntPtr.Zero)
                    {
                        var store = (IPropertyStore)Marshal.GetObjectForIUnknown(ps);
                        uint n;
                        store.GetCount(out n);
                        sb.AppendLine("props=" + n);
                        for (uint i = 0; i < n; i++)
                        {
                            PROPERTYKEY key;
                            if (store.GetAt(i, out key) != 0) continue;
                            PROPVARIANT pv;
                            if (store.GetValue(ref key, out pv) != 0) continue;
                            string val = ToString(pv);
                            sb.AppendLine("  {" + key.fmtid.ToString() + "}," + key.pid + " vt=" + pv.vt + " = " + val);
                            PropVariantClear(ref pv);
                        }
                        Marshal.ReleaseComObject(store);
                        Marshal.Release(ps);
                    }
                }
            }
            catch (Exception ex) { sb.AppendLine("EX " + ex.Message); }
            finally { if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } } }
            System.IO.File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
        }

        private static string ToString(PROPVARIANT pv)
        {
            switch (pv.vt)
            {
                case 31: return Marshal.PtrToStringUni(pv.ptr);
                case 19: return pv.p1.ToString();
                case 18: return ((ushort)pv.p1).ToString();
                case 17: return ((byte)pv.p1).ToString();
                case 11: return (pv.p1 != 0).ToString();
                case 8: return Marshal.PtrToStringUni(pv.ptr);
                default: return "<vt " + pv.vt + ">";
            }
        }
    }
}
