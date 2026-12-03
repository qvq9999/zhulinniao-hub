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

        // 国内可用的 GitHub 加速镜像（前缀式：镜像 + 原始地址）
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
                return MirrorManual == "direct" ? "GitHub 直连" : HostOf(MirrorManual);
            if (MirrorMode == "custom" && !string.IsNullOrEmpty(MirrorCustom)) return HostOf(MirrorCustom);
            return null;
        }

        public class Release
        {
            public string Tag;
            public string PageUrl;
            public string ExeUrl;       // github.com/.../releases/download/...（标准下载地址）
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

        public static Release Fetch()
        {
            string source = null;
            string json = null;
            string err = null;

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
        // 组合下载候选：直连资产接口（302 到 objects 域名，通常最快）→ 直连发布地址 → 各镜像
        private static List<string> BuildCandidates(Release r)
        {
            var list = new List<string>();
            string assetApi = string.IsNullOrEmpty(r.ExeAssetId)
                ? null
                : "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/assets/" + r.ExeAssetId;

            if (assetApi != null) list.Add(assetApi);
            if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(r.ExeUrl);
            foreach (string m in EffectiveMirrors())
            {
                if (assetApi != null) list.Add(m + assetApi);
                if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(m + r.ExeUrl);
            }
            return list;
        }

        public class Channel
        {
            public string Url;
            public string Label;
            public double Kbps;
        }

        // 每条通道先并行取 256KB 样本测速，按实测速度排序（最长等 9 秒）
        public static List<Channel> Probe(Release r)
        {
            return ProbeUrls(BuildCandidates(r));
        }

        // 设置页“一键测速”：直连 + 全部内置镜像 + 自定义镜像，横向对比速度
        public static List<Channel> ProbeAllMirrors()
        {
            var r = new Release();
            r.ExeUrl = RepoUrl + "/releases/latest/download/ZhubHub-Setup.exe";
            var urls = new List<string>();
            urls.Add(r.ExeUrl);
            foreach (string m in Mirrors) urls.Add(m + r.ExeUrl);
            if (!string.IsNullOrEmpty(MirrorCustom)) urls.Add(MirrorCustom + r.ExeUrl);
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
            if (host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)) return "GitHub 直连";
            return host;
        }

        private static double Measure(string url)
        {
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
                    byte[] buf = new byte[64 * 1024];
                    long got = 0;
                    while (got < 262144 && sw.ElapsedMilliseconds < 6000)
                    {
                        int n = s.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        got += n;
                    }
                    if (got < 32 * 1024) return 0;
                    return got / 1024.0 / Math.Max(sw.Elapsed.TotalSeconds, 0.001);
                }
            }
            catch { return 0; }
        }

        // 自动模式：先测速再按速度依次尝试；手动/自定义模式：跳过测速，直接用选中的源，失败才回退其它源。
        // 两轮：第一轮沿用已下好的残片续传，第二轮清空残片重来
        public static Action<string> Log;

        public static string Download(Release r, Action<int, double> progress)
        {
            bool probed = MirrorMode == "auto";
            var ranked = probed ? Probe(r) : BuildOrderedNoProbe(r);
            if (ranked.Count == 0) throw new Exception("没有可用的下载通道");

            string err = null;
            foreach (Channel ch in ranked)
            {
                try { return DownloadResume(ch.Url, r.Size, progress); }
                catch (Exception ex)
                {
                    err = ch.Label + "：" + ex.Message;
                    if (Log != null) Log("fail#1 " + err);
                }
            }

            ResetPart();
            foreach (Channel ch in ranked)
            {
                if (probed && ch.Kbps <= 0) continue;
                try { return DownloadResume(ch.Url, r.Size, progress); }
                catch (Exception ex)
                {
                    err = ch.Label + "：" + ex.Message;
                    if (Log != null) Log("fail#2 " + err);
                }
            }
            throw new Exception(err ?? "所有下载通道都失败");
        }

        // 手动/自定义：不测速，选中的源排最前，直连与其余内置镜像仅作失败兜底
        private static List<Channel> BuildOrderedNoProbe(Release r)
        {
            var list = new List<Channel>();
            string assetApi = string.IsNullOrEmpty(r.ExeAssetId)
                ? null
                : "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/assets/" + r.ExeAssetId;

            string prefix = null;
            if (MirrorMode == "manual" && MirrorManual != "direct" && !string.IsNullOrEmpty(MirrorManual)) prefix = MirrorManual;
            else if (MirrorMode == "custom" && !string.IsNullOrEmpty(MirrorCustom)) prefix = MirrorCustom;

            if (prefix != null)
            {
                if (assetApi != null) list.Add(MkChannel(prefix + assetApi));
                if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(MkChannel(prefix + r.ExeUrl));
            }
            if (assetApi != null) list.Add(MkChannel(assetApi));
            if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(MkChannel(r.ExeUrl));
            foreach (string m in Mirrors)
            {
                if (prefix != null && m == prefix) continue;
                if (assetApi != null) list.Add(MkChannel(m + assetApi));
                if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(MkChannel(m + r.ExeUrl));
            }
            return list;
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
