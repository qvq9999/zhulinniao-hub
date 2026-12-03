using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ZhubHub
{
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr format, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint bufferFrames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint numFrames, out uint flags, out long devicePosition, out long qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint numFrames);
        [PreserveSig] int GetNextPacketSize(out uint numFrames);
    }

    // 麦克风电平表：以共享模式打开录音端点（不打断其它软件、不外置命令），
    // 只取峰值供概览页画语音波纹。这里必须用轮询：该 C-Media 端点会拒绝事件回调标志。
    internal sealed class MicMeter : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateEvent(IntPtr attrs, bool manualReset, bool initialState, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        private const int CLSCTX_ALL = 23;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const uint BUFFERFLAGS_SILENT = 0x2;

        private IMMDevice _device;
        private IAudioClient _client;
        private IAudioCaptureClient _capture;
        private IntPtr _fmt = IntPtr.Zero;
        private Thread _thread;
        private volatile bool _run;
        private volatile float _peak;
        private int _channels = 1;
        private int _bits = 32;
        private float[] _fbuf = new float[4096];
        private short[] _sbuf = new short[4096];

        public string Error { get; private set; }
        public bool Active { get { return _client != null && _run; } }
        public string EndpointId { get; private set; }
        public int SampleRate { get; private set; }

        public static MicMeter Start(string endpointId)
        {
            var m = new MicMeter();
            m.EndpointId = endpointId;
            if (string.IsNullOrEmpty(endpointId)) { m.Error = "未找到录音端点"; return m; }
            try
            {
                if (!m.Open()) return m;
                m._run = true;
                m._thread = new Thread(m.Loop);
                m._thread.IsBackground = true;
                m._thread.Priority = ThreadPriority.AboveNormal;
                m._thread.Start();
                return m;
            }
            catch (Exception ex)
            {
                m.Error = ex.Message;
                m.Cleanup();
                return m;
            }
        }

        private bool Open()
        {
            var en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
            int hr = en.GetDevice(EndpointId, out _device);
            if (hr != 0 || _device == null) { Error = "找不到录音端点"; return false; }

            Guid iid = typeof(IAudioClient).GUID;
            object obj;
            hr = _device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out obj);
            if (hr != 0 || obj == null) { Error = "无法打开麦克风"; return false; }
            _client = (IAudioClient)obj;

            hr = _client.GetMixFormat(out _fmt);
            if (hr != 0 || _fmt == IntPtr.Zero) { Error = "读取麦克风格式失败"; return false; }
            _channels = Marshal.ReadInt16(_fmt, 2);
            SampleRate = Marshal.ReadInt32(_fmt, 4);
            _bits = Marshal.ReadInt16(_fmt, 14);
            if (_channels < 1) _channels = 1;

            hr = _client.Initialize(AUDCLNT_SHAREMODE_SHARED, 0, 10000000L, 0L, _fmt, IntPtr.Zero);
            if (hr != 0)
            {
                Error = hr == unchecked((int)0x8889000A) ? "麦克风被其它程序独占" : "初始化麦克风失败(" + hr.ToString("X8") + ")";
                return false;
            }

            Guid capIid = typeof(IAudioCaptureClient).GUID;
            obj = null;
            hr = _client.GetService(ref capIid, out obj);
            if (hr != 0 || obj == null) { Error = "获取采集接口失败(" + hr.ToString("X8") + ")"; return false; }
            _capture = (IAudioCaptureClient)obj;

            hr = _client.Start();
            if (hr != 0) { Error = "启动采集失败(" + hr.ToString("X8") + ")"; return false; }
            return true;
        }

        private void Loop()
        {
            while (_run)
            {
                Thread.Sleep(12);
                if (!_run) break;
                uint packet;
                while (_run && _capture.GetNextPacketSize(out packet) == 0 && packet > 0)
                {
                    IntPtr data;
                    uint frames, flags;
                    long devPos, qpc;
                    if (_capture.GetBuffer(out data, out frames, out flags, out devPos, out qpc) != 0) break;
                    if (frames > 0 && (flags & BUFFERFLAGS_SILENT) == 0)
                    {
                        float p = Peek(data, (int)frames);
                        if (p > _peak) _peak = p;
                    }
                    _capture.ReleaseBuffer(frames);
                }
            }
        }

        private float Peek(IntPtr data, int frames)
        {
            int count = frames * _channels;
            float peak = 0f;
            if (_bits == 32)
            {
                if (_fbuf.Length < count) _fbuf = new float[count * 2];
                Marshal.Copy(data, _fbuf, 0, count);
                for (int i = 0; i < count; i++)
                {
                    float v = _fbuf[i];
                    float a = v < 0 ? -v : v;
                    if (a > peak) peak = a;
                }
            }
            else if (_bits == 16)
            {
                if (_sbuf.Length < count) _sbuf = new short[count * 2];
                Marshal.Copy(data, _sbuf, 0, count);
                for (int i = 0; i < count; i++)
                {
                    int s = _sbuf[i];
                    float a = (s < 0 ? -s : s) / 32768f;
                    if (a > peak) peak = a;
                }
            }
            if (peak > 1f) peak = 1f;
            return peak;
        }

        // 取走自上次调用以来的峰值，并清零
        public float Take()
        {
            float p = _peak;
            _peak = 0f;
            return p;
        }

        private void Cleanup()
        {
            try { if (_client != null) _client.Stop(); } catch { }
            if (_capture != null) { try { Marshal.ReleaseComObject(_capture); } catch { } _capture = null; }
            if (_client != null) { try { Marshal.ReleaseComObject(_client); } catch { } _client = null; }
            if (_device != null) { try { Marshal.ReleaseComObject(_device); } catch { } _device = null; }
        }

        public void Dispose()
        {
            _run = false;
            if (_thread != null)
            {
                try { if (!_thread.Join(400)) _thread.Abort(); } catch { }
                _thread = null;
            }
            Cleanup();
        }
    }
}
