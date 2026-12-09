using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace ZhubHub
{
    /// <summary>
    /// 原版 XearONE 使用的 C-Media SDK（CmXearSDK.dll）。
    ///
    /// 为什么必须走它：只往端点 FxProperties 写注册表，APO 不会重新读参数，
    /// 所以我们之前「点一下没反应」。原版点开关时唯一做的事就是
    /// CmSetProperty(音频端点UID, 属性名, 值)，由 SDK 负责把参数真正推给音效链路。
    /// 这里做的是同一件事：初始化 → 激活许可证 → 按 VID/PID 找到耳机端点 → 下发属性。
    ///
    /// 随包需要两个文件（放在 exe 同目录）：
    ///   CmXearSDK.dll   SDK 本体
    ///   CEB122D4.crt    许可证校验用的证书，缺它 CmActivateLicense 会返回 2（LicenseError）
    /// </summary>
    internal static class XearSdk
    {
        private const string DllName = "CmXearSDK.dll";
        private const string CertName = "CEB122D4.crt";

        // 原版 XearONE 硬编码的许可证 GUID（DriverInstance..ctor 里的 GUIDLicense）
        private static readonly Guid LicenseGuid = new Guid("B46429AE-6FA2-47AB-9749-64887CCAB0AA");

        // 竹林鸟朱雀 ZG3
        private const int TargetVid = 0x0D8C;
        private const int TargetPid = 0x0334;

        // CmDataType
        private const int TypeGuid = 1;
        private const int TypeInt32 = 2;

        // CmErr2
        public const int ErrOk = 0;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetDllDirectory(string path);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private static extern int CmXearInit();

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private static extern int CmXearDeinit();

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private static extern int CmActivateLicense(Guid license);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private static extern int CmGetAudioEndpoint(out int type, out int count, out IntPtr data);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private static extern int CmFreeData(int type, int count, IntPtr data);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private static extern int CmSetProperty(Guid endpoint, string name, int type, int count, IntPtr data);

        [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        private static extern int CmGetProperty(Guid endpoint, string name, int reqType, int reqCount, IntPtr reqData,
            out int outType, out int outCount, out IntPtr outData);

        private static readonly object Gate = new object();
        private static bool _tried;
        private static bool _ready;
        private static string _lastError;
        private static Guid _render = Guid.Empty;
        private static Guid _capture = Guid.Empty;
        private static int _endpointCount;

        /// <summary>SDK 是否可用（第一次访问时会初始化）。</summary>
        public static bool Ready { get { return Ensure(); } }

        public static string LastError { get { return _lastError; } }

        public static string RenderUid { get { return _render == Guid.Empty ? "" : _render.ToString(); } }

        public static string CaptureUid { get { return _capture == Guid.Empty ? "" : _capture.ToString(); } }

        public static int EndpointCount { get { return _endpointCount; } }

        /// <summary>设备插拔/端点重枚举后调用，下次访问会重新找设备。</summary>
        public static void Reset()
        {
            lock (Gate)
            {
                _tried = false;
                _ready = false;
                _render = Guid.Empty;
                _capture = Guid.Empty;
                _endpointCount = 0;
            }
        }

        /// <summary>退出时释放 SDK（失败不影响退出）。</summary>
        public static void Shutdown()
        {
            lock (Gate)
            {
                if (!_tried || !_ready) return;
                try { CmXearDeinit(); } catch { }
                _tried = false;
                _ready = false;
            }
        }

        private static bool _hooked;

        /// <summary>
        /// 注册进程退出钩子。SDK 初始化后进程不会自己退出（内部线程/句柄未释放），
        /// 必须显式 CmXearDeinit，所以每个用到 SDK 的入口都要保证走到 Shutdown。
        /// </summary>
        public static void RegisterExitHook()
        {
            if (_hooked) return;
            _hooked = true;
            try
            {
                AppDomain.CurrentDomain.ProcessExit += delegate { try { Shutdown(); } catch { } };
            }
            catch { }
        }

        public static bool Ensure()
        {
            lock (Gate)
            {
                if (_tried) return _ready;
                _tried = true;
                _ready = false;
                try { InitLocked(); }
                catch (Exception ex)
                {
                    _ready = false;
                    _lastError = ex.GetType().Name + "：" + ex.Message;
                }
                return _ready;
            }
        }

        private static void InitLocked()
        {
            string dir = ResolveSdkDir();
            if (dir == null)
            {
                _lastError = "未找到 " + DllName + "（需与 " + CertName + " 一起放在程序目录）";
                return;
            }
            try { SetDllDirectory(dir); } catch { }

            int e = CmXearInit();
            if (e != ErrOk) { _lastError = "CmXearInit 失败（" + e + "）"; return; }

            int le = CmActivateLicense(LicenseGuid);
            if (le != ErrOk)
            {
                _lastError = "许可证激活失败（" + le + "），请确认 " + CertName + " 与 " + DllName + " 在同一目录";
                return;
            }

            DiscoverEndpointsLocked();
            if (_render == Guid.Empty && _capture == Guid.Empty)
            {
                _lastError = "未找到耳机端点（VID 0D8C / PID 0334）";
                return;
            }

            _ready = true;
            _lastError = null;
        }

        private static string ResolveSdkDir()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] candidates = { baseDir, Path.Combine(baseDir, "sdk") };
                foreach (string c in candidates)
                {
                    if (File.Exists(Path.Combine(c, DllName)) && File.Exists(Path.Combine(c, CertName))) return c;
                }
                // 允许只缺证书时也尝试加载，交给 SDK 报明确的许可证错误
                foreach (string c in candidates)
                {
                    if (File.Exists(Path.Combine(c, DllName))) return c;
                }
            }
            catch { }
            return null;
        }

        private static void DiscoverEndpointsLocked()
        {
            _render = Guid.Empty;
            _capture = Guid.Empty;
            _endpointCount = 0;

            int type, count;
            IntPtr data;
            int err = CmGetAudioEndpoint(out type, out count, out data);
            if (err != ErrOk || data == IntPtr.Zero || count <= 0) return;

            try
            {
                if (type != TypeGuid) return;
                _endpointCount = count;
                byte[] buf = new byte[count * 16];
                Marshal.Copy(data, buf, 0, buf.Length);

                for (int i = 0; i < count; i++)
                {
                    byte[] g = new byte[16];
                    Array.Copy(buf, i * 16, g, 0, 16);
                    Guid uid = new Guid(g);

                    int e1, e2, e3;
                    int vid = GetIntRaw(uid, "USBVendorID", out e1);
                    int pid = GetIntRaw(uid, "USBProductID", out e2);
                    int flow = GetIntRaw(uid, "DataFlow", out e3);
                    if (e1 != ErrOk || e2 != ErrOk || e3 != ErrOk) continue;
                    if (vid != TargetVid || pid != TargetPid) continue;

                    if (flow == 1 && _render == Guid.Empty) _render = uid;      // 1 = 播放
                    else if (flow == 2 && _capture == Guid.Empty) _capture = uid; // 2 = 录音
                }
            }
            finally
            {
                try { CmFreeData(type, count, data); } catch { }
            }

            // 兜底：USB 属性读不到时，用「谁能读出音效开关」来认端点
            if (_render == Guid.Empty || _capture == Guid.Empty) FallbackDiscoverLocked();
        }

        private static void FallbackDiscoverLocked()
        {
            // 重新枚举一次，逐个试探
            int type, count;
            IntPtr data;
            if (CmGetAudioEndpoint(out type, out count, out data) != ErrOk || data == IntPtr.Zero || count <= 0) return;
            try
            {
                if (type != TypeGuid) return;
                byte[] buf = new byte[count * 16];
                Marshal.Copy(data, buf, 0, buf.Length);
                for (int i = 0; i < count; i++)
                {
                    byte[] g = new byte[16];
                    Array.Copy(buf, i * 16, g, 0, 16);
                    Guid uid = new Guid(g);
                    int e;
                    if (_render == Guid.Empty)
                    {
                        GetIntRaw(uid, "Enable_VIRTUALBASS_LFX", out e);
                        if (e == ErrOk) { _render = uid; continue; }
                    }
                    if (_capture == Guid.Empty)
                    {
                        GetIntRaw(uid, "NR_Enable", out e);
                        if (e == ErrOk) _capture = uid;
                    }
                }
            }
            finally
            {
                try { CmFreeData(type, count, data); } catch { }
            }
        }

        private static int GetIntRaw(Guid uid, string prop, out int err)
        {
            int t, c;
            IntPtr d;
            err = CmGetProperty(uid, prop, TypeInt32, 1, IntPtr.Zero, out t, out c, out d);
            int val = int.MinValue;
            if (err == ErrOk && d != IntPtr.Zero && c > 0 && t == TypeInt32) val = Marshal.ReadInt32(d);
            if (d != IntPtr.Zero) { try { CmFreeData(t, c, d); } catch { } }
            return val;
        }

        private static int SetIntRaw(Guid uid, string prop, int value)
        {
            IntPtr p = Marshal.AllocHGlobal(4);
            try
            {
                Marshal.WriteInt32(p, value);
                return CmSetProperty(uid, prop, TypeInt32, 1, p);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        // ---------- 注册表键 → SDK 属性名 ----------
        // 键名就是 FxKeys.Key(组GUID, pid)，全部经实机「写入后快照差异」验证一一对应。
        private static readonly Dictionary<string, string> PlaybackMap = BuildMap(new[]
        {
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},0",  "Enable_EQ_GFX",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},1",  "EQ_Slider1",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},2",  "EQ_Slider2",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},3",  "EQ_Slider3",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},4",  "EQ_Slider4",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},5",  "EQ_Slider5",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},6",  "EQ_Slider6",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},7",  "EQ_Slider7",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},8",  "EQ_Slider8",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},9",  "EQ_Slider9",
            "{bd341ffb-9fd1-4ed4-8159-7999d546ea8a},10", "EQ_Slider10",
            "{c020cdbf-756f-4b6d-9031-be6e20cf1c9f},0",  "Enable_CONLAB_HPSPK_LFX",
            "{c020cdbf-756f-4b6d-9031-be6e20cf1c9f},5",  "CONLAB_HPSPK_MODE",
            "{c020cdbf-756f-4b6d-9031-be6e20cf1c9f},2",  "CONLAB_HPSPK_ROOMSIZE",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},0",  "Enable_AUDIOBRILLIANT_LFX",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},1",  "AUDIOBRILLIANT_LEVEL",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},5",  "Enable_VIRTUALBASS_LFX",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},7",  "VIRTUALBASS_Level",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},8",  "VIRTUALBASS_CutOffFrequency",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},9",  "Enable_ADAPTIVEVOLUME_GFX",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},10", "ADAPTIVEVOLUME_LEVEL",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},11", "ADAPTIVEVOLUME_MODE",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},2",  "Enable_VOICECLARITY_LFX",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},3",  "VOICECLARITY_LEVEL",
            "{5e96e4d9-ff2c-4d84-9bd6-fe10cf815009},4",  "VOICECLARITY_NOISESUPP_LEVEL",
            "{31af2432-4e37-47c5-9785-9d9529e07129},0",  "Enable_Channel_COPY_LFX",
        });

        private static readonly Dictionary<string, string> CaptureMap = BuildMap(new[]
        {
            "{b1132012-70c8-49cf-b860-e34ada163170},0", "NR_Enable",
            "{b1132012-70c8-49cf-b860-e34ada163170},1", "NR_Level",
            "{3bc6329a-2397-4ff3-92f5-2cd9894bb889},2", "Enable_MAGICVOICE",
            "{3bc6329a-2397-4ff3-92f5-2cd9894bb889},3", "MagicVoice_Selection",
        });

        private static Dictionary<string, string> BuildMap(string[] pairs)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[pairs[i]] = pairs[i + 1];
            return d;
        }

        /// <summary>这个注册表键有没有对应的 SDK 属性名（没有就走注册表直写）。</summary>
        public static string PropFor(bool capture, string valueName)
        {
            if (string.IsNullOrEmpty(valueName)) return null;
            string prop;
            Dictionary<string, string> map = capture ? CaptureMap : PlaybackMap;
            return map.TryGetValue(valueName, out prop) ? prop : null;
        }

        /// <summary>该方向上所有能用 SDK 读写的注册表键。</summary>
        public static IEnumerable<string> MappedKeys(bool capture)
        {
            return new List<string>((capture ? CaptureMap : PlaybackMap).Keys);
        }

        private static Guid UidFor(bool capture)
        {
            lock (Gate) return capture ? _capture : _render;
        }

        /// <summary>通过 SDK 下发属性。成功返回 true；失败时 err 为 SDK 错误码（0 表示成功）。</summary>
        public static bool TrySet(bool capture, string valueName, int value, out int err)
        {
            err = -1;
            string prop = PropFor(capture, valueName);
            if (prop == null) return false;
            if (!Ensure()) return false;

            lock (Gate)
            {
                Guid uid = capture ? _capture : _render;
                if (uid == Guid.Empty) return false;
                try
                {
                    err = SetIntRaw(uid, prop, value);
                    if (err == ErrOk) return true;

                    // 端点可能已经重枚举：重新找一次设备再试
                    if (err == 4 /* DeviceError */ || err == 3 /* NotSupported */ || err == 6 /* PropertyError */)
                    {
                        DiscoverEndpointsLocked();
                        uid = capture ? _capture : _render;
                        if (uid != Guid.Empty) err = SetIntRaw(uid, prop, value);
                    }
                    return err == ErrOk;
                }
                catch (Exception ex)
                {
                    _lastError = ex.GetType().Name + "：" + ex.Message;
                    return false;
                }
            }
        }

        /// <summary>通过 SDK 读属性。读不到返回 false。</summary>
        public static bool TryGet(bool capture, string valueName, out int value, out int err)
        {
            value = 0;
            err = -1;
            string prop = PropFor(capture, valueName);
            if (prop == null) return false;
            if (!Ensure()) return false;

            lock (Gate)
            {
                Guid uid = capture ? _capture : _render;
                if (uid == Guid.Empty) return false;
                try
                {
                    int v = GetIntRaw(uid, prop, out err);
                    if (err == ErrOk) { value = v; return true; }
                    return false;
                }
                catch (Exception ex)
                {
                    _lastError = ex.GetType().Name + "：" + ex.Message;
                    return false;
                }
            }
        }

        /// <summary>自检用：一行状态描述。</summary>
        public static string Describe()
        {
            bool ok = Ensure();
            return (ok ? "ready" : "unavailable") +
                   "  endpoints=" + _endpointCount +
                   "  render=" + (_render == Guid.Empty ? "-" : _render.ToString()) +
                   "  capture=" + (_capture == Guid.Empty ? "-" : _capture.ToString()) +
                   (_lastError == null ? "" : "  err=" + _lastError);
        }
    }
}
