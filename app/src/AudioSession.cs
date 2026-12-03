using System;
using System.Runtime.InteropServices;

namespace ZhubHub
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        int RegisterEndpointNotificationCallback(IntPtr client);
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                     [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        int OpenPropertyStore(int access, out IntPtr properties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetState(out int state);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out uint count);
        int SetMasterVolumeLevel(float level, ref Guid context);
        int SetMasterVolumeLevelScalar(float level, ref Guid context);
        int GetMasterVolumeLevel(out float level);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        int GetChannelVolumeLevel(uint channel, out float level);
        int GetChannelVolumeLevelScalar(uint channel, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        int GetVolumeStepInfo(out uint step, out uint stepCount);
        int VolumeStepUp(ref Guid context);
        int VolumeStepDown(ref Guid context);
        int QueryHardwareSupport(out uint mask);
        int GetVolumeRange(out float min, out float max, out float increment);
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    internal class CPolicyConfigClient
    {
    }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr fmt);
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool bDefault, out IntPtr fmt);
        int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpoint, IntPtr mix);
        int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool bDefault, out long a, out long b);
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, ref long period);
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr mode);
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, out IntPtr value);
        int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool visible);
    }

    internal sealed class AudioSession : IDisposable
    {
        private IMMDeviceEnumerator _enumerator;
        private IMMDevice _device;
        private IAudioEndpointVolume _volume;
        private Guid _context = Guid.Empty;

        public string DeviceId { get; private set; }
        public uint ChannelCount { get; private set; }

        // 读取系统当前默认设备的 ID（dataFlow：0=播放 1=录音，role：0=eConsole）
        public static string GetDefaultId(int dataFlow, int role)
        {
            try
            {
                var en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(dataFlow, role, out dev) != 0 || dev == null) return null;
                string id;
                dev.GetId(out id);
                return id;
            }
            catch { return null; }
        }

        // 端点 GUID 是否仍在系统中且为活动状态（端点重枚举后旧 GUID 会失效）
        private static bool IsEndpointActive(string endpointId)
        {
            if (string.IsNullOrEmpty(endpointId)) return false;
            int i = endpointId.LastIndexOf('{');
            int j = endpointId.LastIndexOf('}');
            if (i < 0 || j <= i) return false;
            string guid = endpointId.Substring(i, j - i + 1);
            bool capture = endpointId.IndexOf(".0.1.", StringComparison.Ordinal) >= 0;
            string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" +
                          (capture ? "Capture" : "Render") + @"\" + guid;
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path))
                {
                    if (k == null) return false;
                    object st = k.GetValue("DeviceState");
                    return st is int && (int)st == 1;
                }
            }
            catch { return false; }
        }

        // 系统默认播放/录音设备若指向已失效端点（端点重枚举后很常见），会造成“听不到 / 麦克风没声音”。
        // 仅在这种情况下，把默认设备改回当前挂在音效上的耳机端点；默认设备本身正常时不做任何改动。
        public static string FixStaleDefaults()
        {
            string log = "";
            for (int pass = 0; pass < 2; pass++)
            {
                bool capture = pass == 1;
                string def = GetDefaultId(capture ? 1 : 0, 0);
                if (IsEndpointActive(def)) continue;
                FxStore f = FxStore.Open(capture);
                if (!f.Bound || f.EndpointId == null) continue;
                AudioSession s = null;
                try
                {
                    s = OpenById(f.EndpointId);
                    if (s != null && s.SetAsDefault())
                        log += (capture ? "录音" : "播放") + "默认设备已修复为当前耳机；";
                }
                catch { }
                finally { if (s != null) s.Dispose(); }
            }
            return log;
        }

        public static AudioSession OpenById(string endpointId)
        {
            if (string.IsNullOrEmpty(endpointId)) return null;
            var s = new AudioSession();
            try
            {
                s._enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                IMMDevice dev;
                int hr = s._enumerator.GetDevice(endpointId, out dev);
                if (hr != 0 || dev == null) { s.Dispose(); return null; }
                s.Initialize(dev);
                return s.IsAlive ? s : null;
            }
            catch
            {
                s.Dispose();
                return null;
            }
        }

        private void Initialize(IMMDevice dev)
        {
            _device = dev;
            string id = null;
            dev.GetId(out id);
            DeviceId = id;

            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object obj;
            int hr = dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out obj);
            if (hr != 0 || obj == null) return;

            _volume = (IAudioEndpointVolume)obj;
            uint ch;
            _volume.GetChannelCount(out ch);
            ChannelCount = ch;
        }

        public bool IsAlive
        {
            get { return _volume != null; }
        }

        // 音频服务重启/端点重建后，旧的 COM 指针会失效；释放掉以便重新挂接
        public void Invalidate()
        {
            try { _volume = null; } catch { }
        }

        public float GetVolume()
        {
            if (_volume == null) return -1f;
            try
            {
                float v;
                if (_volume.GetMasterVolumeLevelScalar(out v) != 0) return -1f;
                return v;
            }
            catch { _volume = null; return -1f; }
        }

        public bool SetVolume(float scalar)
        {
            if (_volume == null) return false;
            if (scalar < 0f) scalar = 0f;
            if (scalar > 1f) scalar = 1f;
            try
            {
                return _volume.SetMasterVolumeLevelScalar(scalar, ref _context) == 0;
            }
            catch { _volume = null; return false; }
        }

        public bool GetMute()
        {
            if (_volume == null) return false;
            try
            {
                bool m;
                _volume.GetMute(out m);
                return m;
            }
            catch { _volume = null; return false; }
        }

        public bool SetMute(bool mute)
        {
            if (_volume == null) return false;
            try
            {
                return _volume.SetMute(mute, ref _context) == 0;
            }
            catch { _volume = null; return false; }
        }

        public bool SetAsDefault()
        {
            if (string.IsNullOrEmpty(DeviceId)) return false;
            object obj = null;
            try
            {
                obj = new CPolicyConfigClient();
                var pc = (IPolicyConfig)obj;
                bool ok = true;
                for (int role = 0; role <= 2; role++)
                {
                    if (pc.SetDefaultEndpoint(DeviceId, role) != 0) ok = false;
                }
                return ok;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (obj != null) { try { Marshal.ReleaseComObject(obj); } catch { } }
            }
        }

        public void Dispose()
        {
            if (_volume != null) { Marshal.ReleaseComObject(_volume); _volume = null; }
            if (_device != null) { Marshal.ReleaseComObject(_device); _device = null; }
            if (_enumerator != null) { Marshal.ReleaseComObject(_enumerator); _enumerator = null; }
        }
    }
}
