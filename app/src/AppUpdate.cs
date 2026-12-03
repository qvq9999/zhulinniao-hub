using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ZhubHub
{
    // 对接 GitHub Releases：查最新版本、下载安装包
    public class AppUpdate
    {
        public const string Owner = "qvq9999";
        public const string Repo = "zhulinniao-hub";
        public const string RepoUrl = "https://github.com/qvq9999/zhulinniao-hub";
        public const string ApiLatest = "https://api.github.com/repos/qvq9999/zhulinniao-hub/releases/latest";

        public class Release
        {
            public string Tag;
            public string PageUrl;
            public string ExeUrl;      // github.com/releases/download/...（网页下载地址）
            public string ExeApiUrl;   // api.github.com/.../releases/assets/{id}（可绕开 github.com 直连）
            public string Notes;
            public Version Version;
        }

        private static void PrepareTls()
        {
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
            ServicePointManager.Expect100Continue = false;
        }

        public static Release Fetch()
        {
            PrepareTls();
            string json;
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers["User-Agent"] = "ZhubHub-Updater";
                wc.Headers["Accept"] = "application/vnd.github+json";
                json = wc.DownloadString(ApiLatest);
            }

            var r = new Release();
            Match m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) return null;
            r.Tag = m.Groups[1].Value;

            m = Regex.Match(json, "\"html_url\"\\s*:\\s*\"([^\"]+)\"");
            if (m.Success) r.PageUrl = m.Groups[1].Value;

            m = Regex.Match(json, "\"body\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (m.Success) r.Notes = Unescape(m.Groups[1].Value);

            // 优先取 setup exe，其次任意 exe 资产
            foreach (Match a in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.exe)\""))
            {
                string u = a.Groups[1].Value;
                if (u.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0) { r.ExeUrl = u; break; }
                if (r.ExeUrl == null) r.ExeUrl = u;
            }

            // 资产 API 地址：下载时不经过 github.com，改用 api.github.com + objects 域名
            Match am = Regex.Match(json,
                "\"url\"\\s*:\\s*\"(https://api\\.github\\.com/[^\"]+/releases/assets/\\d+)\"[^}]*?\"name\"\\s*:\\s*\"([^\"]*\\.exe)\"");
            if (am.Success) r.ExeApiUrl = am.Groups[1].Value;

            string num = r.Tag.TrimStart('v', 'V');
            try { r.Version = new Version(num); } catch { r.Version = null; }
            return r;
        }

        private static string Unescape(string s)
        {
            return s.Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\r", "\n")
                    .Replace("\\t", "  ").Replace("\\\"", "\"").Replace("\\\\", "\\");
        }

        // 下载到临时目录，回调 0..100；返回文件路径
        public static string Download(string url, Action<int> progress)
        {
            PrepareTls();
            string dir = Path.Combine(Path.GetTempPath(), "ZhubHubUpdate");
            if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "ZhubHub-Setup.exe");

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
            return file;
        }
    }
}
