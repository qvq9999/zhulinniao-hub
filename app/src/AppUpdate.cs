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
            "https://ghproxy.net/"
        };

        public class Release
        {
            public string Tag;
            public string PageUrl;
            public string ExeUrl;       // github.com/.../releases/download/...（标准下载地址）
            public string ExeAssetId;   // 资产 id，用于 api 下载
            public string Notes;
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
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers["User-Agent"] = "ZhubHub-Updater";
                if (!string.IsNullOrEmpty(accept)) wc.Headers["Accept"] = accept;
                return wc.DownloadString(url);
            }
        }

        // 依次尝试：直连 -> 各镜像。镜像会缓存 releases/latest，必须加时间戳绕开旧缓存
        private static string GetWithFallback(string url, string accept, out string source)
        {
            string err = null;
            string bust = url + (url.IndexOf('?') >= 0 ? "&" : "?") + "nocache=" + DateTime.UtcNow.Ticks;
            try
            {
                string s = Get(bust, accept, 15);
                source = "直连";
                return s;
            }
            catch (Exception ex) { err = ex.Message; }

            foreach (string m in Mirrors)
            {
                try
                {
                    string s = Get(m + bust, accept, 20);
                    source = m;
                    return s;
                }
                catch (Exception ex) { err = ex.Message; }
            }
            source = null;
            throw new Exception(err);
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

        // 组合下载候选：镜像优先（国内更快、也不吃 API 配额），再直连
        private static List<string> BuildCandidates(Release r)
        {
            var list = new List<string>();
            string assetApi = string.IsNullOrEmpty(r.ExeAssetId)
                ? null
                : "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/assets/" + r.ExeAssetId;

            foreach (string m in Mirrors)
            {
                if (assetApi != null) list.Add(m + assetApi);
                if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(m + r.ExeUrl);
            }
            if (assetApi != null) list.Add(assetApi);
            if (!string.IsNullOrEmpty(r.ExeUrl)) list.Add(r.ExeUrl);
            return list;
        }

        // 逐个候选尝试下载，回调 0..100；返回文件路径
        public static string Download(Release r, Action<int> progress)
        {
            var urls = BuildCandidates(r);
            string err = null;
            foreach (string url in urls)
            {
                string file = DownloadOne(url, progress);
                if (file != null) return file;
            }
            throw new Exception(err ?? "所有下载通道都失败");
        }

        private static string DownloadOne(string url, Action<int> progress)
        {
            PrepareTls();
            string dir = Path.Combine(Path.GetTempPath(), "ZhubHubUpdate");
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch { }
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "ZhubHub-Setup.exe");

            try
            {
                using (var wc = new WebClient())
                {
                    wc.Headers["User-Agent"] = "ZhubHub-Updater";
                    // 走资产 API 时必须声明 octet-stream，GitHub 才会 302 到真实文件
                    wc.Headers["Accept"] = "application/octet-stream";
                    wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
                    {
                        if (progress != null) progress(e.ProgressPercentage);
                    };
                    wc.DownloadFile(url, file);
                }
                var fi = new FileInfo(file);
                if (fi.Exists && fi.Length > 1024 * 100) return file;
                return null;
            }
            catch
            {
                try { if (File.Exists(file)) File.Delete(file); } catch { }
                return null;
            }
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
                string file = Download(r, delegate(int p) { });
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
