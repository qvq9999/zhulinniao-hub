using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ZhubHub
{
    // 对接 GitHub Releases：查最新版本、下载安装包
    // 直连 api.github.com 可能被限流(403)或被墙，所以每条请求都准备镜像回退
    public class AppUpdate
    {
        public const string Owner = "qvq9999";
        public const string Repo = "zhulinniao-hub";
        public const string RepoUrl = "https://github.com/qvq9999/zhulinniao-hub";
        public const string ApiLatest = "https://api.github.com/repos/qvq9999/zhulinniao-hub/releases/latest";
        public const string AtomUrl = "https://github.com/qvq9999/zhulinniao-hub/releases.atom";

        // Gitee 国内同步仓库：Release 附件直连下载，检查更新的首选通道
        public const string GiteeRepoUrl = "https://gitee.com/qvq9999/zhulinniao-hub";
        public const string GiteeApiLatest = "https://gitee.com/api/v5/repos/qvq9999/zhulinniao-hub/releases/latest";
        public const string GiteeNode = "gitee:";   // 节点哨兵前缀：Gitee 官方直连（非镜像前缀式）

        // 国内可用的 GitHub 加速镜像：仅作为广场索引 / GitHub 接口等文本抓取的内部回退，
        // 不再作为下载节点暴露给用户（下载节点只保留 Gitee 官方 + GitHub 直连）
        private static readonly string[] Mirrors = new string[]
        {
            "https://gh-proxy.com/",
            "https://ghfast.top/",
            "https://ghproxy.net/",
            "https://ghfile.geekertao.top/"
        };

        // 用户在设置页选择的下载镜像策略：auto=自动测速选最快；manual=手动指定内置镜像/直连；custom=自定义前缀
        public static string MirrorMode = "auto";
        public static string MirrorManual = "";   // 内置镜像前缀，或 "direct" 表示直连
        public static string MirrorCustom = "";   // 自定义前缀，如 https://my-mirror.example/

        public static string[] BuiltinMirrors { get { return (string[])Mirrors.Clone(); } }

        public static string HostOf(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return "";
            int i = prefix.IndexOf("//");
            if (i < 0) return prefix.Trim('/');
            i += 2;
            int j = prefix.IndexOf('/', i);
            return j > i ? prefix.Substring(i, j - i) : prefix.Substring(i);
        }

        // 实际参与回退的镜像列表：把用户选中的放在最前，其余内置镜像作为兜底
        private static string[] EffectiveMirrors()
        {
            var list = new List<string>();
            if (MirrorMode == "manual")
            {
                if (!string.IsNullOrEmpty(MirrorManual) && MirrorManual != "direct") list.Add(MirrorManual);
            }
            else if (MirrorMode == "custom")
            {
                if (!string.IsNullOrEmpty(MirrorCustom)) list.Add(MirrorCustom);
            }
            foreach (string m in Mirrors) if (!list.Contains(m)) list.Add(m);
            return list.ToArray();
        }

        private static string ChosenLabel()
        {
            if (MirrorMode == "manual")
            {
                if (MirrorManual == GiteeNode) return "Gitee 官方";
                return MirrorManual == "direct" ? "GitHub 直连" : HostOf(MirrorManual);
            }
            if (MirrorMode == "custom" && !string.IsNullOrEmpty(MirrorCustom)) return HostOf(MirrorCustom);
            return null;
        }

        public class Release
        {
            public string Tag;
            public string PageUrl;
            public string ExeUrl;       // github.com/.../releases/download/...（标准下载地址）
            public string GiteeExeUrl;  // gitee.com/.../releases/download/...（国内直连地址）
            public string ExeAssetId;   // 资产 id，用于 api 下载
            public string Notes;
            public long Size;
            public Version Version;
            public string Source;       // 命中的通道，便于排查
        }

        private static void PrepareTls()
        {
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
            ServicePointManager.Expect100Continue = false;
        }

        private static string Get(string url, string accept, int timeoutSec)
        {
            PrepareTls();
            // 必须用 HttpWebRequest 显式设超时：WebClient.DownloadString 不受 timeoutSec 约束，
            // 直连被墙时会长时间挂起，是更新/检查“卡住”的主因。
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "ZhubHub-Updater";
            if (!string.IsNullOrEmpty(accept)) req.Accept = accept;
            req.Timeout = timeoutSec * 1000;
            req.ReadWriteTimeout = timeoutSec * 1000;
            req.AllowAutoRedirect = true;
            req.KeepAlive = false;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        // 直连与各镜像并发抢答，谁先成功用谁；单路超时短，避免串行等待累加成长时间卡顿
        private static string GetWithFallback(string url, string accept, out string source)
        {
            string bust = url + (url.IndexOf('?') >= 0 ? "&" : "?") + "nocache=" + DateTime.UtcNow.Ticks;
            var candidates = new List<KeyValuePair<string, string>>();
            candidates.Add(new KeyValuePair<string, string>("直连", bust));
            foreach (string m in EffectiveMirrors())
                candidates.Add(new KeyValuePair<string, string>(m, m + bust));

            string result = null;
            string src = null;
            string err = null;
            var gate = new object();
            var done = new System.Threading.ManualResetEvent(false);
            var threads = new List<System.Threading.Thread>();
            foreach (var kv in candidates)
            {
                var c = kv;
                var th = new System.Threading.Thread(new System.Threading.ThreadStart(delegate
                {
                    try
                    {
                        string s = Get(c.Value, accept, c.Key == "直连" ? 5 : 8);
                        lock (gate)
                        {
                            if (result == null) { result = s; src = c.Key; done.Set(); }
                        }
                    }
                    catch (Exception ex) { lock (gate) { err = ex.Message; } }
                }));
                th.IsBackground = true;
                threads.Add(th);
                th.Start();
            }
            done.WaitOne(9000);
            lock (gate)
            {
                if (result != null) { source = src; return result; }
                source = null;
                throw new Exception(err ?? "无法连接 GitHub");
            }
        }

        // 配置广场等其它文本资源复用同一条「直连＋镜像回退」通道
        public static string FetchText(string url, out string source)
        {
            return GetWithFallback(url, "text/plain", out source);
        }

        public static Release Fetch()
        {
            string source = null;
            string json = null;
            string err = null;

            // Gitee 国内直连优先：无配额限流、不需要镜像；失败再走 GitHub 链
            try
            {
                string gj = Get(GiteeApiLatest, "application/json", 5);
                Release gr = ParseGitee(gj);
                if (gr != null) { gr.Size = HeadSize(gr.GiteeExeUrl); return gr; }
            }
            catch (Exception ex) { err = ex.Message; }

            try { json = GetWithFallback(ApiLatest, "application/vnd.github+json", out source); }
            catch (Exception ex) { err = ex.Message; }

            if (json != null) return ParseApi(json, source);

            // 接口全挂（多为 403 限流）：退回 releases.atom，它不含配额限制
            string atom = null;
            try { atom = GetWithFallback(AtomUrl, null, out source); }
            catch (Exception ex) { err = ex.Message; }
            if (atom != null) return ParseAtom(atom, source);

            throw new Exception(err ?? "无法连接 GitHub");
        }

        private static Release ParseGitee(string json)
        {
            Match m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) return null;
            var r = new Release();
            r.Source = "Gitee";
            r.Tag = m.Groups[1].Value;
            r.PageUrl = GiteeRepoUrl + "/releases/tag/" + r.Tag;

            m = Regex.Match(json, "\"body\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (m.Success) r.Notes = Unescape(m.Groups[1].Value);

            foreach (Match a in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.exe)\""))
            {
                string u = a.Groups[1].Value;
                if (u.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0) { r.GiteeExeUrl = u; break; }
                if (r.GiteeExeUrl == null) r.GiteeExeUrl = u;
            }
            if (r.GiteeExeUrl == null) return null;   // 没有附件的 Release 不作为更新源

            Match sm = Regex.Match(json, "\"name\"\\s*:\\s*\"[^\"]*\\.exe\"[\\s\\S]{0,2500}?\"size\"\\s*:\\s*(\\d+)");
            if (sm.Success) { try { r.Size = long.Parse(sm.Groups[1].Value); } catch { } }

            string num = r.Tag.TrimStart('v', 'V');
            try { r.Version = new Version(num); } catch { r.Version = null; }
            // GitHub 侧地址保留作回退候选
            r.ExeUrl = RepoUrl + "/releases/download/" + r.Tag + "/ZhubHub-Setup.exe";
            return r;
        }

        // Gitee 附件 JSON 不带 size：用 HEAD 取 Content-Length 补全包大小
        private static long HeadSize(string url)
        {
            try
            {
                PrepareTls();
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD";
                req.UserAgent = "ZhubHub-Updater";
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.AllowAutoRedirect = true;
                req.KeepAlive = false;
                using (var resp = (HttpWebResponse)req.GetResponse()) return resp.ContentLength;
            }
            catch { return 0; }
        }

        // Gitee 节点测速/探测用的真实附件地址（Release 不存在时返回 null）
        private static string GiteeProbeUrl()
        {
            try
            {
                string gj = Get(GiteeApiLatest, "application/json", 5);
                Match m = Regex.Match(gj, "\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.exe)\"");
                if (m.Success) return m.Groups[1].Value;
            }
            catch { }
            return null;
        }

        private static string GiteeUrlOf(Release r)
        {
            if (!string.IsNullOrEmpty(r.GiteeExeUrl)) return r.GiteeExeUrl;
            if (!string.IsNullOrEmpty(r.Tag)) return GiteeRepoUrl + "/releases/download/" + r.Tag + "/ZhubHub-Setup.exe";
            return null;
        }

        private static Release ParseApi(string json, string source)
        {
            var r = new Release();
            r.Source = source;
            Match m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) return null;
            r.Tag = m.Groups[1].Value;

            m = Regex.Match(json, "\"html_url\"\\s*:\\s*\"([^\"]+)\"");
            if (m.Success) r.PageUrl = m.Groups[1].Value;

            m = Regex.Match(json, "\"body\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (m.Success) r.Notes = Unescape(m.Groups[1].Value);

            // 优先 setup exe，其次任意 exe
            foreach (Match a in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.exe)\""))
            {
                string u = a.Groups[1].Value;
                if (u.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0) { r.ExeUrl = u; break; }
                if (r.ExeUrl == null) r.ExeUrl = u;
            }

            Match am = Regex.Match(json,
                "\"url\"\\s*:\\s*\"(https://api\\.github\\.com/[^\"]+/releases/assets/(\\d+))\"[^}]*?\"name\"\\s*:\\s*\"([^\"]*\\.exe)\"");
            if (am.Success) r.ExeAssetId = am.Groups[2].Value;

            Match sm = Regex.Match(json, "\"name\"\\s*:\\s*\"[^\"]*\\.exe\"[\\s\\S]{0,2500}?\"size\"\\s*:\\s*(\\d+)");
            if (sm.Success) { try { r.Size = long.Parse(sm.Groups[1].Value); } catch { } }

            string num = r.Tag.TrimStart('v', 'V');
            try { r.Version = new Version(num); } catch { r.Version = null; }
            return r;
        }

        private static Release ParseAtom(string atom, string source)
        {
            Match entry = Regex.Match(atom, "<entry>[\\s\\S]*?</entry>");
            if (!entry.Success) return null;

            var r = new Release();
            r.Source = source;

            Match t = Regex.Match(entry.Value, "<title>([^<]+)</title>");
            if (t.Success) r.Notes = null;

            Match l = Regex.Match(entry.Value, "href=\"[^\"]*/releases/tag/([^\"]+)\"");
            if (!l.Success) return null;
            r.Tag = Uri.UnescapeDataString(l.Groups[1].Value);
            r.PageUrl = RepoUrl + "/releases/tag/" + r.Tag;

            string num = r.Tag.TrimStart('v', 'V');
            try { r.Version = new Version(num); } catch { r.Version = null; }

            r.ExeUrl = RepoUrl + "/releases/download/" + r.Tag + "/ZhubHub-Setup.exe";
            return r;
        }

        private static string Unescape(string s)
        {
            return s.Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\r", "\n")
                    .Replace("\\t", "  ").Replace("\\\"", "\"").Replace("\\\\", "\\");
        }
        // 组合下载候选：Gitee 官方 → 直连资产接口 → 直连发布地址
        private static List<string> BuildCandidates(Release r)
        {
            var list = new List<string>();
            string gu = GiteeUrlOf(r);
            if (gu != null) list.Add(gu);
            string assetApi = string.IsNullOrEmpty(r.ExeAssetId)
                ? null
                : "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/assets/" + r.ExeAssetId;

            if (assetApi != null) list.Add(assetApi);
            if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(r.ExeUrl);
            return list;
        }

        public class Channel
        {
            public string Url;
            public string Label;
            public double Kbps;
            public string Prefix;      // 节点前缀，"" = GitHub 直连
            public int LatencyMs;      // 首包延迟
            public string Error;       // 不可用时的原因
        }

        // ================= 下载节点：健康度 + 排序 =================

        public class NodeStat
        {
            public string Prefix = "";      // "" = GitHub 直连
            public double Kbps;             // 最近一次实测吞吐 KB/s，0 = 不可用
            public int LatencyMs;           // 首包延迟
            public int Ok;                  // 成功次数
            public int Fail;                // 失败次数
            public int ConsecutiveFail;     // 连续失败次数
            public long LastOkTicks;        // 最后可用时间（UTC ticks）
            public long SkipUntilTicks;     // 临时跳过截止（UTC ticks）
        }

        private static readonly List<NodeStat> _stats = new List<NodeStat>();
        private static readonly object _statGate = new object();
        private static string[] _autoOrder;      // 启动测速得到的节点顺序
        private static bool _autoProbed;

        // 手动/自定义模式下，所选节点失败时是否自动回退到其它节点
        public static bool Fallback = true;

        // 每换一个下载通道回调一次（节点名），界面据此显示"正在用 xx 下载"
        public static Action<string> ChannelChanged;

        public static NodeStat StatOf(string prefix)
        {
            string p = prefix ?? "";
            lock (_statGate)
            {
                foreach (NodeStat s in _stats) if (s.Prefix == p) return s;
                NodeStat n = new NodeStat();
                n.Prefix = p;
                _stats.Add(n);
                return n;
            }
        }

        public static List<NodeStat> SnapshotStats()
        {
            lock (_statGate) { return new List<NodeStat>(_stats); }
        }

        // 持久化：prefix|kbps|latency|ok|fail|lastOkTicks|skipUntilTicks|consecutiveFail
        public static List<string> StatsLines()
        {
            var lines = new List<string>();
            lock (_statGate)
            {
                foreach (NodeStat s in _stats)
                {
                    lines.Add(string.Join("|", new string[]
                    {
                        s.Prefix,
                        s.Kbps.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
                        s.LatencyMs.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        s.Ok.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        s.Fail.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        s.LastOkTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        s.SkipUntilTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        s.ConsecutiveFail.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    }));
                }
            }
            return lines;
        }

        public static void RestoreStats(List<string> lines)
        {
            if (lines == null) return;
            lock (_statGate)
            {
                foreach (string line in lines)
                {
                    if (string.IsNullOrEmpty(line)) continue;
                    string[] p = line.Split('|');
                    if (p.Length < 8) continue;
                    NodeStat s = new NodeStat();
                    s.Prefix = p[0];
                    double k; int i; long l;
                    if (double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out k)) s.Kbps = k;
                    if (int.TryParse(p[2], out i)) s.LatencyMs = i;
                    if (int.TryParse(p[3], out i)) s.Ok = i;
                    if (int.TryParse(p[4], out i)) s.Fail = i;
                    if (long.TryParse(p[5], out l)) s.LastOkTicks = l;
                    if (long.TryParse(p[6], out l)) s.SkipUntilTicks = l;
                    if (int.TryParse(p[7], out i)) s.ConsecutiveFail = i;
                    bool exists = false;
                    foreach (NodeStat o in _stats) if (o.Prefix == s.Prefix) { exists = true; break; }
                    if (!exists) _stats.Add(s);
                }
            }
        }

        public static void ClearSkips()
        {
            lock (_statGate)
            {
                foreach (NodeStat s in _stats) { s.SkipUntilTicks = 0; s.ConsecutiveFail = 0; }
            }
        }

        // 参与排序的全部节点：只有 Gitee 官方（默认）与 GitHub 直连（回退）
        public static string[] NodeList()
        {
            return new string[] { GiteeNode, "" };
        }

        public static bool IsSkipped(string prefix)
        {
            NodeStat s = StatOf(prefix);
            return s.SkipUntilTicks > DateTime.UtcNow.Ticks;
        }

        public static void MarkOk(string prefix, double kbps, int latencyMs)
        {
            NodeStat s = StatOf(prefix);
            lock (_statGate)
            {
                s.Ok++;
                s.ConsecutiveFail = 0;
                if (kbps > 0) s.Kbps = kbps;
                if (latencyMs > 0) s.LatencyMs = latencyMs;
                s.LastOkTicks = DateTime.UtcNow.Ticks;
                s.SkipUntilTicks = 0;
            }
        }

        // 连续失败两次的节点临时跳过 10 分钟，避免每次都去撞死链
        public static void MarkFail(string prefix)
        {
            NodeStat s = StatOf(prefix);
            lock (_statGate)
            {
                s.Fail++;
                s.ConsecutiveFail++;
                if (s.ConsecutiveFail >= 2) s.SkipUntilTicks = DateTime.UtcNow.AddMinutes(10).Ticks;
            }
        }

        public static string NodeLabel(string prefix)
        {
            if (prefix == GiteeNode) return "Gitee 官方";
            if (string.IsNullOrEmpty(prefix)) return "GitHub 直连";
            return HostOf(prefix);
        }

        // 由下载地址反推节点前缀
        public static string PrefixOfUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            if (url.IndexOf("gitee.com", StringComparison.OrdinalIgnoreCase) >= 0) return GiteeNode;
            if (url.StartsWith("https://api.github.com", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("https://github.com", StringComparison.OrdinalIgnoreCase)) return "";
            foreach (string m in Mirrors)
                if (url.StartsWith(m, StringComparison.OrdinalIgnoreCase)) return m;
            if (!string.IsNullOrEmpty(MirrorCustom) && url.StartsWith(MirrorCustom, StringComparison.OrdinalIgnoreCase))
                return MirrorCustom;
            int i = url.IndexOf("//");
            if (i < 0) return "";
            int j = url.IndexOf('/', i + 2);
            return j > 0 ? url.Substring(0, j + 1) : url;
        }

        // 测一遍全部节点：吞吐 + 首包延迟，写回健康度并排好顺序（最长约 8 秒）
        public static List<Channel> ProbeNodes(Action<int, int> onProgress)
        {
            string[] nodes = NodeList();
            string exe = RepoUrl + "/releases/latest/download/ZhubHub-Setup.exe";
            var list = new List<Channel>();
            var threads = new List<System.Threading.Thread>();
            var gate = new object();
            int done = 0;

            foreach (string prefix in nodes)
            {
                string p = prefix;
                var th = new System.Threading.Thread(new System.Threading.ThreadStart(delegate
                {
                    string url = p == GiteeNode ? GiteeProbeUrl() : (p.Length == 0 ? exe : p + exe);
                    int lat = 0;
                    string err = null;
                    double kbps = 0;
                    if (url == null) err = "Gitee 暂无 Release 附件";
                    else kbps = Measure2(url, out lat, out err);
                    var ch = new Channel();
                    ch.Url = url;
                    ch.Prefix = p;
                    ch.Label = NodeLabel(p);
                    ch.Kbps = kbps;
                    ch.LatencyMs = lat;
                    ch.Error = err;
                    lock (gate)
                    {
                        list.Add(ch);
                        done++;
                        if (kbps > 0) MarkOk(p, kbps, lat);
                        else MarkFail(p);
                    }
                    if (onProgress != null) { try { onProgress(done, nodes.Length); } catch { } }
                }));
                th.IsBackground = true;
                threads.Add(th);
                th.Start();
            }
            foreach (var th in threads) th.Join(8000);

            lock (gate)
            {
                list.Sort(delegate(Channel a, Channel b) { return b.Kbps.CompareTo(a.Kbps); });
                var order = new List<string>();
                foreach (Channel c in list) if (c.Kbps > 0 && !order.Contains(c.Prefix)) order.Add(c.Prefix);
                foreach (Channel c in list) if (!order.Contains(c.Prefix)) order.Add(c.Prefix);
                lock (_statGate)
                {
                    _autoOrder = order.ToArray();
                    _autoProbed = true;
                }
                return new List<Channel>(list);
            }
        }

        // 默认顺序固定：Gitee 官方优先，GitHub 直连回退（不再按测速改顺序）
        public static string[] AutoOrder()
        {
            return new string[] { GiteeNode, "" };
        }

        public static bool AutoProbed { get { lock (_statGate) { return _autoProbed; } } }

        public static void ResetAutoOrder()
        {
            lock (_statGate) { _autoOrder = null; _autoProbed = false; }
        }

        // 每条通道先并行取 256KB 样本测速，按实测速度排序（最长等 9 秒）
        public static List<Channel> Probe(Release r)
        {
            return ProbeUrls(BuildCandidates(r));
        }

        // 设置页“重新测速”：Gitee 官方 + GitHub 直连横向对比
        public static List<Channel> ProbeAllMirrors()
        {
            var r = new Release();
            r.ExeUrl = RepoUrl + "/releases/latest/download/ZhubHub-Setup.exe";
            var urls = new List<string>();
            string gu = GiteeProbeUrl();
            if (gu != null) urls.Add(gu);
            urls.Add(r.ExeUrl);
            return ProbeUrls(urls);
        }

        private static List<Channel> ProbeUrls(List<string> urls)
        {
            var list = new List<Channel>();
            var threads = new List<System.Threading.Thread>();
            var gate = new object();

            foreach (string url in urls)
            {
                string u = url;
                var th = new System.Threading.Thread(new System.Threading.ThreadStart(delegate
                {
                    double kbps = Measure(u);
                    var ch = new Channel();
                    ch.Url = u;
                    ch.Kbps = kbps;
                    ch.Label = LabelOf(u);
                    lock (gate) { list.Add(ch); }
                }));
                th.IsBackground = true;
                threads.Add(th);
                th.Start();
            }
            foreach (var th in threads) th.Join(4000);

            lock (gate)
            {
                list.Sort(delegate(Channel a, Channel b) { return b.Kbps.CompareTo(a.Kbps); });
                return new List<Channel>(list);
            }
        }

        private static string LabelOf(string u)
        {
            int i = u.IndexOf("//") + 2;
            int j = u.IndexOf('/', i);
            string host = j > i ? u.Substring(i, j - i) : "镜像";
            if (host.Equals("gitee.com", StringComparison.OrdinalIgnoreCase)) return "Gitee 官方";
            if (host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)) return "GitHub 直连";
            return host;
        }

        private static double Measure(string url)
        {
            int lat;
            string err;
            return Measure2(url, out lat, out err);
        }

        // 取 256KB 样本测吞吐，同时记首包延迟；样本太小或出错都算不可用
        private static double Measure2(string url, out int latencyMs, out string err)
        {
            latencyMs = 0;
            err = null;
            try
            {
                PrepareTls();
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "ZhubHub-Updater";
                req.Accept = "application/octet-stream";
                req.Timeout = 6000;
                req.ReadWriteTimeout = 6000;
                req.AllowAutoRedirect = true;
                req.KeepAlive = false;

                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    latencyMs = (int)sw.ElapsedMilliseconds;
                    byte[] buf = new byte[64 * 1024];
                    long got = 0;
                    while (got < 262144 && sw.ElapsedMilliseconds < 6000)
                    {
                        int n = s.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        got += n;
                    }
                    if (got < 32 * 1024) { err = "取到的数据太少"; return 0; }
                    // 吞吐只算首包之后的时间，避免把延迟算进速度
                    double secs = Math.Max((sw.ElapsedMilliseconds - latencyMs) / 1000.0, 0.05);
                    return got / 1024.0 / secs;
                }
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return 0;
            }
        }

        // 按当前策略排好下载通道：
        //   自动     —— 用启动时测出来的节点顺序（不再每次下载都重测）
        //   手动/自定义 —— 所选节点排最前；回退开关决定失败后是否换其它节点
        // 临时跳过的节点排到最后；两轮尝试，第一轮沿用残片续传，第二轮清空残片重来。
        public static Action<string> Log;

        private static Channel MkChannel2(string prefix, string url)
        {
            var c = new Channel();
            c.Prefix = prefix ?? "";
            c.Url = (c.Prefix.Length == 0 || c.Prefix == GiteeNode) ? url : c.Prefix + url;
            c.Label = NodeLabel(c.Prefix);
            c.Kbps = 0;
            return c;
        }

        private static List<Channel> BuildRanked(Release r)
        {
            string assetApi = string.IsNullOrEmpty(r.ExeAssetId)
                ? null
                : "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/assets/" + r.ExeAssetId;

            string mode = MirrorMode;
            var order = new List<string>();
            if (mode == "manual")
            {
                string p = (MirrorManual == "direct" || string.IsNullOrEmpty(MirrorManual)) ? "" : MirrorManual;
                order.Add(p);
                if (Fallback) foreach (string n in NodeList()) if (!order.Contains(n)) order.Add(n);
            }
            else if (mode == "custom")
            {
                string p = MirrorCustom ?? "";
                if (p.Length > 0) order.Add(p);
                if (Fallback) foreach (string n in NodeList()) if (!order.Contains(n)) order.Add(n);
            }
            else
            {
                foreach (string n in AutoOrder()) if (!order.Contains(n)) order.Add(n);
                foreach (string n in NodeList()) if (!order.Contains(n)) order.Add(n);
            }

            bool locked = (mode == "manual" || mode == "custom") && !Fallback && order.Count > 0;
            if (locked) order = new List<string> { order[0] };

            // 临时跳过的节点排到最后（全部被跳过时仍然会试）
            var finalOrder = new List<string>();
            var skipped = new List<string>();
            foreach (string n in order) { if (IsSkipped(n)) skipped.Add(n); else finalOrder.Add(n); }
            if (!locked) finalOrder.AddRange(skipped);

            var list = new List<Channel>();
            foreach (string p in finalOrder)
            {
                if (p == GiteeNode)
                {
                    string gu = GiteeUrlOf(r);
                    if (gu != null) list.Add(MkChannel2(p, gu));
                    continue;
                }
                if (assetApi != null) list.Add(MkChannel2(p, assetApi));
                if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(MkChannel2(p, r.ExeUrl));
            }
            return list;
        }

        public static string Download(Release r, Action<int, double> progress)
        {
            List<Channel> ranked = BuildRanked(r);
            if (ranked.Count == 0) throw new Exception("没有可用的下载通道");

            string err = null;
            foreach (Channel ch in ranked)
            {
                if (ChannelChanged != null) { try { ChannelChanged(ch.Label); } catch { } }
                try
                {
                    string f = DownloadResume(ch.Url, r.Size, progress);
                    MarkOk(ch.Prefix, 0, 0);
                    return f;
                }
                catch (Exception ex)
                {
                    err = ch.Label + "：" + ex.Message;
                    MarkFail(ch.Prefix);
                    if (Log != null) Log("fail#1 " + err);
                }
            }

            // 第一轮全失败：清掉残片重来；自动模式顺便重新测一遍顺序
            ResetPart();
            if (MirrorMode == "auto")
            {
                try { ProbeNodes(null); } catch { }
                ranked = BuildRanked(r);
            }
            foreach (Channel ch in ranked)
            {
                if (ChannelChanged != null) { try { ChannelChanged(ch.Label); } catch { } }
                try
                {
                    string f = DownloadResume(ch.Url, r.Size, progress);
                    MarkOk(ch.Prefix, 0, 0);
                    return f;
                }
                catch (Exception ex)
                {
                    err = ch.Label + "：" + ex.Message;
                    MarkFail(ch.Prefix);
                    if (Log != null) Log("fail#2 " + err);
                }
            }
            throw new Exception(err ?? "所有下载通道都失败");
        }

        private static Channel MkChannel(string u)
        {
            var c = new Channel();
            c.Url = u;
            c.Label = LabelOf(u);
            c.Kbps = 0;
            return c;
        }

        private static string PartPath()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ZhubHubUpdate");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "ZhubHub-Setup.part");
        }

        public static void ResetPart()
        {
            try
            {
                string p = PartPath();
                if (File.Exists(p)) File.Delete(p);
            }
            catch { }
        }

        // 启动时清理更新残留：下载的安装包 / 续传残片都在 %TEMP%\ZhubHubUpdate。
        // 安装完成后这里会留下 ZhubHub-Setup.exe，新版程序启动时把它清掉。
        // 若安装器进程仍在运行（文件被占用）则跳过，下次启动再清。用户设置在 %APPDATA%，不在此目录，不受影响。
        public static void CleanResidue()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "ZhubHubUpdate");
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { File.Delete(f); }
                    catch { }
                }
                try { if (Directory.GetFiles(dir).Length == 0) Directory.Delete(dir); }
                catch { }
            }
            catch { }
        }

        // 带断点续传的分块下载；4 秒内平均低于 20 KB/s 视为死链，交给下一条通道
        private static string DownloadResume(string url, long expected, Action<int, double> progress)
        {
            PrepareTls();
            string part = PartPath();
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (expected > 0 && have > expected) { ResetPart(); have = 0; }

            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "ZhubHub-Updater";
            req.Accept = "application/octet-stream";
            req.Timeout = 20000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = true;
            req.KeepAlive = false;
            if (have > 0) req.AddRange(have);

            long total = expected;
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if (resp.StatusCode == HttpStatusCode.PartialContent)
                {
                    if (resp.ContentLength > 0) total = have + resp.ContentLength;
                }
                else if (resp.StatusCode == HttpStatusCode.OK)
                {
                    have = 0;   // 对端不支持续传，只能从头写
                    if (resp.ContentLength > 0) total = resp.ContentLength;
                }
                else
                {
                    throw new Exception("HTTP " + (int)resp.StatusCode);
                }

                using (var fs = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024))
                using (Stream s = resp.GetResponseStream())
                {
                    byte[] buf = new byte[64 * 1024];
                    int n;
                    long winBytes = 0;
                    double kbps = 0;
                    int lastPct = -1;
                    var win = System.Diagnostics.Stopwatch.StartNew();

                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        fs.Write(buf, 0, n);
                        have += n;
                        winBytes += n;

                        if (win.ElapsedMilliseconds >= 1000)
                        {
                            kbps = winBytes / 1024.0 / win.Elapsed.TotalSeconds;
                            winBytes = 0;
                            win.Restart();
                            if (kbps < 12 && have > 64 * 1024) throw new Exception("通道速度过低");
                        }

                        if (progress != null)
                        {
                            int pct = total > 0 ? (int)(have * 100 / total) : -1;
                            if (pct != lastPct || win.ElapsedMilliseconds > 200)
                            {
                                lastPct = pct;
                                if (pct > 99) pct = 99;
                                progress(pct < 0 ? 0 : pct, kbps);
                            }
                        }
                    }
                    fs.Flush();
                }
            }

            long got = new FileInfo(part).Length;
            if (got < 100 * 1024) throw new Exception("文件过小");
            if (expected > 0 && got != expected) throw new Exception("大小不符 " + got + "/" + expected);

            if (progress != null) progress(100, 0);
            string final = Path.Combine(Path.GetDirectoryName(part), "ZhubHub-Setup.exe");
            if (File.Exists(final)) File.Delete(final);
            File.Move(part, final);
            return final;
        }

        // 诊断入口：--updatetest <txt>
        public static void DebugRun(string outPath)
        {
            var sb = new StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Release r = Fetch();
                sb.AppendLine("Fetch OK in " + sw.ElapsedMilliseconds + " ms");
                sb.AppendLine("source = " + r.Source);
                sb.AppendLine("tag = " + r.Tag);
                sb.AppendLine("version = " + (r.Version == null ? "(none)" : r.Version.ToString()));
                sb.AppendLine("exe = " + r.ExeUrl);
                sb.AppendLine("size = " + r.Size);
                sb.AppendLine("assetId = " + r.ExeAssetId);
                sb.AppendLine("notes = " + (r.Notes == null ? "(none)" : r.Notes.Length + " chars"));
                sb.AppendLine("candidates:");
                foreach (string u in BuildCandidates(r)) sb.AppendLine("  " + u);
            }
            catch (Exception ex)
            {
                sb.AppendLine("Fetch FAILED: " + ex.Message);
            }
            File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
        }

        // 诊断入口：--updatedl <txt>，真实走一遍下载
        public static void DebugDownload(string outPath)
        {
            var sb = new StringBuilder();
            try
            {
                Release r = Fetch();
                sb.AppendLine("tag = " + r.Tag + "  from " + r.Source);
                foreach (Channel ch in Probe(r)) sb.AppendLine("probe " + Math.Round(ch.Kbps) + " KB/s  " + ch.Label + "  " + ch.Url);
                Log = delegate(string m) { sb.AppendLine("  " + m); };
                string file = Download(r, delegate(int p, double k) { });
                var fi = new FileInfo(file);
                sb.AppendLine("downloaded = " + fi.Length + " bytes");
            }
            catch (Exception ex)
            {
                sb.AppendLine("FAILED: " + ex.Message);
            }
            File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
