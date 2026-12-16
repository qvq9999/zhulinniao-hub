using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace ZhubHub
{
    /// <summary>音效链路逐项检查结果（全部基于系统当前真实状态，不缓存）。</summary>
    internal sealed class ApoHealthReport
    {
        public bool Present;
        public string PresentInstance;

        public bool DeviceNodeBound;        // 耳机设备节点 #GlobalTopo\...\FX\0 绑定到 C-Media SFX，且实例就是当前在位实例
        public string BoundInstance;

        public bool ComponentBound;         // SWD\DRIVERENUM 下存在在位且绑定 APO 类的 CMAPO 组件节点
        public string ComponentInstance;
        public bool ComponentDll;           // System32\drivers\CmApoIce.dll 已落地

        public bool RenderEndpoint;         // 活动播放端点：属于当前耳机、有 SFX+MFX 上下文、且 ,100 指向在位 CMAPO 节点
        public string RenderEndpointId;     // IMMDevice 端点 ID（静音探针用）
        public string RenderProblem;

        public bool CaptureActivePresent;   // 存在活动的耳机录音端点（麦克风启用中）
        public bool CaptureEndpoint;        // 活动录音端点：有 MFX 上下文、且 ,100 指向在位 CMAPO 节点
        public string CaptureProblem;

        // audiodg 加载核验：只有管理员权限且能读取模块时才有效
        public bool AudiodgChecked;
        public bool AudiodgLoaded;
        public string AudiodgDetail = "未检查";

        /// <summary>驱动、组件、文件、播放端点绑定全部成立（不管 audiodg 当前是否已加载）。</summary>
        public bool StructuralReady
        {
            get { return Present && DeviceNodeBound && ComponentBound && ComponentDll && RenderEndpoint; }
        }

        /// <summary>播放音效真实生效：结构成立，且若已核验 audiodg 模块则必须已加载 CmApoIce.dll。</summary>
        public bool RenderReady
        {
            get { return StructuralReady && !(AudiodgChecked && !AudiodgLoaded); }
        }

        /// <summary>麦克风音效真实生效。</summary>
        public bool MicReady
        {
            get { return Present && ComponentBound && ComponentDll && CaptureEndpoint; }
        }

        /// <summary>完整就绪：播放生效 +（若有活动的耳机录音端点）录音也生效。</summary>
        public bool AllReady
        {
            get { return RenderReady && (!CaptureActivePresent || CaptureEndpoint); }
        }
    }

    /// <summary>
    /// 音效生效状态统一判定。
    /// 旧版只看注册表里的绑定键，驱动卸载重装后键还在、APO 组件节点却已失效，于是界面误报「已生效」。
    /// 这里逐项核对：
    ///   1) 当前在位的耳机设备节点 FX\0 真正绑定 C-Media SFX（不是旧端口残留节点）；
    ///   2) SWD\DRIVERENUM 下存在在位且绑定 APO 类的 CMAPO 组件节点，且 System32\drivers\CmApoIce.dll 已落地；
    ///   3) 活动播放端点的 FxProperties 同时有 SFX/MFX 上下文，且 {22677c05-...},100 指向上面那个在位的 CMAPO 节点；
    ///   4) 管理员权限下核验 audiodg 进程是否已加载 CmApoIce.dll（必要时先播放 0.3 秒静音强制建立音频管线再核验）；
    ///   5) 活动录音端点（麦克风启用时）的 MFX 上下文及 {22677c06/07-...},100 同样指向在位 CMAPO 节点。
    /// </summary>
    internal static class ApoHealth
    {
        private const string DeviceClassesRoot =
            @"SYSTEM\CurrentControlSet\Control\DeviceClasses\{6994ad04-93ef-11d0-a3cc-00a0c9223196}";
        private const string ApoClassPrefix = "{5989fce8-9cd0-467d-8a6a-5419e31529d4}";
        private const string SfxClsidToken = "22677C05";
        private const string FxClsidValueName = "{D04E05A6-594B-4FB6-A80D-01AF5EED7D1D},13";
        private const string RenderLinkValueName = "{22677c05-5ec6-443c-8082-8d4a1662f4a3},100";
        private const string CtxSfx = "{c31a35a5-22ec-425e-9b74-b64700f067da}";
        private const string CtxMfx = "{4c6c316b-c24f-421c-a266-690540cabd11}";

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceID, uint flags);

        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioRenderClient
        {
            [PreserveSig] int GetBuffer(uint numFramesRequested, out IntPtr data);
            [PreserveSig] int ReleaseBuffer(uint numFramesWritten, uint flags);
        }

        public static ApoHealthReport Evaluate(bool probeAudio)
        {
            var r = new ApoHealthReport();
            try
            {
                r.PresentInstance = FxStore.FindPresentDeviceInstanceId();
                r.Present = !string.IsNullOrEmpty(r.PresentInstance);

                List<string> liveApo = FindLiveApoNodes();
                r.ComponentBound = liveApo.Count > 0;
                if (r.ComponentBound) r.ComponentInstance = liveApo[0];
                r.ComponentDll = File.Exists(Path.Combine(Environment.SystemDirectory, @"drivers\CmApoIce.dll"));

                if (r.Present)
                {
                    CheckDeviceNode(r);
                    CheckEndpoint(r, false, liveApo);
                    CheckEndpoint(r, true, liveApo);
                }

                if (r.StructuralReady)
                {
                    CheckAudiodg(r);
                    // 结构已就绪但 audiodg 未加载（或还没运行）：在管理员权限下播 0.3 秒静音，
                    // 强制 audiodg 为这个耳机端点建立管线、加载 APO 后再核验一次。
                    if (probeAudio && FxStore.IsElevated() && !(r.AudiodgChecked && r.AudiodgLoaded))
                    {
                        if (PlaySilence(r.RenderEndpointId, 320))
                        {
                            for (int i = 0; i < 6; i++)
                            {
                                Thread.Sleep(150);
                                CheckAudiodg(r);
                                if (r.AudiodgChecked && r.AudiodgLoaded) break;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return r;
        }

        // 列举当前在位、Driver 指向 AudioProcessingObject 类的 CMAPO 组件节点
        private static List<string> FindLiveApoNodes()
        {
            var list = new List<string>();
            try
            {
                using (RegistryKey drv = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\SWD\DRIVERENUM"))
                {
                    if (drv == null) return list;
                    foreach (string sub in drv.GetSubKeyNames())
                    {
                        if (sub.IndexOf("CMAPO", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        using (RegistryKey k = drv.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string drvKey = k.GetValue("Driver") as string;
                            if (string.IsNullOrEmpty(drvKey) ||
                                drvKey.IndexOf(ApoClassPrefix, StringComparison.OrdinalIgnoreCase) != 0) continue;
                        }
                        string id = "SWD\\DRIVERENUM\\" + sub;
                        uint devInst;
                        // flags=0 只定位当前在位设备；驱动卸载后残留的旧节点会返回失败
                        if (CM_Locate_DevNodeW(out devInst, id, 0) == 0) list.Add(id);
                    }
                }
            }
            catch { }
            return list;
        }

        // 耳机设备节点（DeviceClasses\{音频接口}\...\#GlobalTopo\Device Parameters\FX\0）绑定检查
        private static void CheckDeviceNode(ApoHealthReport r)
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(DeviceClassesRoot))
                {
                    if (root == null) return;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        if (sub.IndexOf("USB#VID_0D8C&PID_0334&MI_00#", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        int s = sub.IndexOf("##?#", StringComparison.Ordinal);
                        int e = sub.LastIndexOf("#{", StringComparison.Ordinal);
                        if (s < 0 || e <= s + 4) continue;
                        string inst = sub.Substring(s + 4, e - s - 4).Replace('#', '\\');
                        if (!string.Equals(inst, r.PresentInstance, StringComparison.OrdinalIgnoreCase)) continue;

                        r.BoundInstance = inst;
                        using (RegistryKey fx = root.OpenSubKey(sub + "\\#GlobalTopo\\Device Parameters\\FX\\0"))
                        {
                            if (fx == null) continue;
                            object ov = fx.GetValue(FxClsidValueName);
                            string clsid = ov as string;
                            if (clsid == null)
                            {
                                string[] arr = ov as string[];
                                if (arr != null && arr.Length > 0) clsid = arr[0];
                            }
                            if (clsid != null && clsid.IndexOf(SfxClsidToken, StringComparison.OrdinalIgnoreCase) >= 0)
                                r.DeviceNodeBound = true;
                        }
                        break;
                    }
                }
            }
            catch { }
        }

        // 检查活动播放/录音端点：必须挂在当前在位耳机实例上，且 ,100 指向在位的 CMAPO 组件节点
        private static void CheckEndpoint(ApoHealthReport r, bool capture, List<string> liveApo)
        {
            string root = capture ? FxKeys.CaptureRoot : FxKeys.RenderRoot;
            bool foundActive = false;
            string firstProblem = null;
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(root))
                {
                    if (k == null) return;
                    foreach (string sub in k.GetSubKeyNames())
                    {
                        using (RegistryKey ep = k.OpenSubKey(sub))
                        {
                            if (ep == null) continue;
                            object st = ep.GetValue("DeviceState");
                            if (!(st is int) || (int)st != 1) continue;

                            string inst = FxStore.EndpointInstanceOf(root, sub);
                            if (string.IsNullOrEmpty(inst) ||
                                !string.Equals(inst, r.PresentInstance, StringComparison.OrdinalIgnoreCase)) continue;

                            foundActive = true;
                            string problem = CheckOneEndpoint(ep, sub, capture, liveApo);
                            if (problem == null)
                            {
                                if (capture)
                                {
                                    r.CaptureActivePresent = true;
                                    r.CaptureEndpoint = true;
                                    r.CaptureProblem = null;
                                }
                                else
                                {
                                    r.RenderEndpoint = true;
                                    r.RenderProblem = null;
                                    r.RenderEndpointId = "{0.0.0.00000000}." + sub;
                                }
                                return;
                            }
                            if (firstProblem == null) firstProblem = problem;
                        }
                    }
                }
            }
            catch { }
            if (capture)
            {
                r.CaptureActivePresent = foundActive;
                if (!r.CaptureEndpoint) r.CaptureProblem = firstProblem ?? "未找到活动的耳机录音端点";
            }
            else
            {
                if (!r.RenderEndpoint) r.RenderProblem = firstProblem ?? "未找到活动的耳机播放端点";
            }
        }

        private static string CheckOneEndpoint(RegistryKey ep, string endpointGuid, bool capture, List<string> liveApo)
        {
            using (RegistryKey fx = ep.OpenSubKey("FxProperties"))
            {
                if (fx == null) return "端点缺少 FxProperties";
                bool hasMfx = fx.OpenSubKey(CtxMfx) != null;
                bool hasSfx = fx.OpenSubKey(CtxSfx) != null;
                if (!hasMfx) return "端点缺少 MFX 音效上下文";
                if (!capture && !hasSfx) return "端点缺少 SFX 音效上下文";

                if (!capture)
                {
                    // 端点自身记录的 SFX CLSID 必须是 C-Media 的
                    string cl = ReadStringValue(fx, FxClsidValueName);
                    if (cl == null || cl.IndexOf(SfxClsidToken, StringComparison.OrdinalIgnoreCase) < 0)
                        return "端点未指向 C-Media SFX";
                    // 关键：{22677c05-...},100 指向的 APO 组件实例必须当前在位
                    string link = fx.GetValue(RenderLinkValueName) as string;
                    if (!IsLiveApo(link, liveApo))
                        return "播放端点仍指向已失效的音效组件节点";
                }
                else
                {
                    // 录音端点的 APO 关联：{22677c06/07-...},100 至少有一个指向在位组件
                    bool linked = false;
                    foreach (string name in fx.GetValueNames())
                    {
                        string low = name.ToLowerInvariant();
                        if (!(low.StartsWith("{22677c06-") || low.StartsWith("{22677c07-"))) continue;
                        if (!low.EndsWith(",100")) continue;
                        string v = fx.GetValue(name) as string;
                        if (IsLiveApo(v, liveApo)) { linked = true; break; }
                    }
                    if (!linked) return "录音端点仍指向已失效的音效组件节点";
                }
            }
            return null;
        }

        private static bool IsLiveApo(string node, List<string> liveApo)
        {
            if (string.IsNullOrEmpty(node) || liveApo == null) return false;
            for (int i = 0; i < liveApo.Count; i++)
                if (string.Equals(node.Trim(), liveApo[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string ReadStringValue(RegistryKey k, string name)
        {
            object ov = k.GetValue(name);
            string s = ov as string;
            if (s != null) return s;
            string[] arr = ov as string[];
            if (arr != null && arr.Length > 0) return arr[0];
            return null;
        }

        // 核验 audiodg 是否真正加载了 CmApoIce.dll（非管理员看不到 audiodg 的模块列表，标记为未核验）
        public static void CheckAudiodg(ApoHealthReport r)
        {
            r.AudiodgChecked = false;
            r.AudiodgLoaded = false;
            if (!FxStore.IsElevated())
            {
                r.AudiodgDetail = "非管理员运行，无法核验音频引擎加载状态";
                return;
            }
            Process[] ps = null;
            try { ps = Process.GetProcessesByName("audiodg"); }
            catch { r.AudiodgDetail = "读取音频引擎进程失败"; return; }
            if (ps == null || ps.Length == 0)
            {
                r.AudiodgDetail = "音频引擎当前未运行（播放声音时自动加载）";
                return;
            }
            bool readable = false;
            bool loaded = false;
            for (int i = 0; i < ps.Length; i++)
            {
                try
                {
                    ProcessModuleCollection mods = ps[i].Modules;
                    readable = true;
                    for (int j = 0; j < mods.Count; j++)
                    {
                        string n = mods[j].ModuleName;
                        if (n != null && n.IndexOf("CmApoIce.dll", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            loaded = true;
                            break;
                        }
                    }
                }
                catch
                {
                }
            }
            if (!readable)
            {
                r.AudiodgDetail = "无法读取音频引擎模块列表";
                return;
            }
            r.AudiodgChecked = true;
            r.AudiodgLoaded = loaded;
            r.AudiodgDetail = loaded ? "音频引擎已加载 CmApoIce.dll" : "音频引擎正在运行，但未加载 CmApoIce.dll";
        }

        // 在指定播放端点播放一小段静音（共享模式，不打断其它程序），让 audiodg 建立该端点的 APO 管线
        private static bool PlaySilence(string endpointId, int ms)
        {
            if (string.IsNullOrEmpty(endpointId)) return false;
            IMMDevice dev = null;
            IAudioClient client = null;
            IAudioRenderClient render = null;
            IntPtr fmt = IntPtr.Zero;
            try
            {
                var en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                if (en.GetDevice(endpointId, out dev) != 0 || dev == null) return false;

                Guid iid = typeof(IAudioClient).GUID;
                object obj;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                client = (IAudioClient)obj;

                if (client.GetMixFormat(out fmt) != 0 || fmt == IntPtr.Zero) return false;
                int hr = client.Initialize(0, 0, 1000000L, 0L, fmt, IntPtr.Zero);
                if (hr != 0)
                {
                    hr = client.Initialize(0, 0, 0L, 0L, fmt, IntPtr.Zero);
                    if (hr != 0) return false;
                }

                Guid riid = typeof(IAudioRenderClient).GUID;
                obj = null;
                if (client.GetService(ref riid, out obj) != 0 || obj == null) return false;
                render = (IAudioRenderClient)obj;

                uint frames;
                if (client.GetBufferSize(out frames) != 0 || frames == 0) return false;
                IntPtr data;
                if (render.GetBuffer(frames, out data) != 0 || data == IntPtr.Zero) return false;
                int blockAlign = Marshal.ReadInt16(fmt, 12);
                if (blockAlign < 1) blockAlign = 4;
                int bytes = (int)frames * blockAlign;
                if (bytes > 0)
                {
                    byte[] zeros = new byte[Math.Min(bytes, 1024 * 1024)];
                    Marshal.Copy(zeros, 0, data, zeros.Length);
                }
                render.ReleaseBuffer(frames, 0);
                if (client.Start() != 0) return false;
                Thread.Sleep(ms);
                client.Stop();
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (fmt != IntPtr.Zero) { try { Marshal.FreeCoTaskMem(fmt); } catch { } }
                if (render != null) { try { Marshal.ReleaseComObject(render); } catch { } }
                if (client != null) { try { Marshal.ReleaseComObject(client); } catch { } }
                if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } }
            }
        }
    }
}