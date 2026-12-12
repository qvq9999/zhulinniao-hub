using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ZhubHub
{
    // 服务端返回结构（字段名与 SQL/JSON 一致）
    internal sealed class FbTicket
    {
        public string id;
        public string category;
        public string status;
        public string body;
        public string email;
        public string device_label;
        public string app_version;
        public string os_version;
        public string created_at;
        public string updated_at;
        public string last_at;
        public string last_body;
        public int unread;
        public int msg_count;
    }

    internal sealed class FbMsg
    {
        public string id;
        public string role;
        public string body;
        public string created_at;
    }

    internal sealed class FbThread
    {
        public FbTicket ticket;
        public List<FbMsg> msgs;
    }

    internal static class FbText
    {
        public static string Category(string k)
        {
            if (k == "bug") return "程序问题";
            if (k == "play") return "音效问题";
            if (k == "idea") return "功能建议";
            return "其他";
        }

        public static string Status(string k)
        {
            if (k == "open") return "待回复";
            if (k == "replied") return "已回复";
            if (k == "closed") return "已关闭";
            return k;
        }

        public static string Time(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "";
            try
            {
                DateTime dt = DateTime.Parse(iso, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind).ToLocalTime();
                TimeSpan span = DateTime.Now - dt;
                if (span.TotalSeconds < 60) return "刚刚";
                if (span.TotalMinutes < 60) return ((int)span.TotalMinutes) + " 分钟前";
                if (span.TotalHours < 24) return ((int)span.TotalHours) + " 小时前";
                if (span.TotalDays < 7) return ((int)span.TotalDays) + " 天前";
                return dt.ToString("MM-dd HH:mm");
            }
            catch { return ""; }
        }

        public static string Short(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        public static string Version()
        {
            return System.Reflection.Assembly.GetExecutingAssembly()
                .GetName().Version.ToString(3);
        }

        public static string OsText()
        {
            try
            {
                return Environment.OSVersion.VersionString + " · " +
                       (Environment.Is64BitOperatingSystem ? "64 位" : "32 位");
            }
            catch { return "Windows"; }
        }
    }

    // 本地机密：设备密钥 + 作者会话，全部用 DPAPI 绑定当前 Windows 用户加密
    internal static class FbLocal
    {
        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZhubHub");
        private static readonly string FilePath = Path.Combine(Dir, "feedback.dat");

        public static string OverrideSecret;   // 仅调试截图用

        public static string AdminEmail = "";
        public static string AdminAccess = "";
        public static string AdminRefresh = "";
        public static long AdminExpireTicks;

        private static string _secret;
        private static bool _loaded;

        public static string Secret
        {
            get
            {
                Ensure();
                return _secret;
            }
        }

        public static bool HasAdmin
        {
            get { return !string.IsNullOrEmpty(AdminRefresh); }
        }

        private static void Ensure()
        {
            if (_loaded) return;
            _loaded = true;
            Load();
            if (!string.IsNullOrEmpty(OverrideSecret)) _secret = OverrideSecret;
            if (string.IsNullOrEmpty(_secret))
            {
                // 64 位十六进制随机串，仅本机持有
                _secret = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
                Save();
            }
        }

        private static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                byte[] raw = File.ReadAllBytes(FilePath);
                byte[] plain = ProtectedData.Unprotect(raw, null, DataProtectionScope.CurrentUser);
                string text = Encoding.UTF8.GetString(plain);
                foreach (string line in text.Split(new char[] { '\n' }))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "secret") _secret = v;
                    else if (k == "admin_email") AdminEmail = v;
                    else if (k == "admin_access") AdminAccess = v;
                    else if (k == "admin_refresh") AdminRefresh = v;
                    else if (k == "admin_expire")
                    {
                        long t;
                        if (long.TryParse(v, out t)) AdminExpireTicks = t;
                    }
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                sb.Append("secret=").Append(_secret).Append('\n');
                sb.Append("admin_email=").Append(AdminEmail).Append('\n');
                sb.Append("admin_access=").Append(AdminAccess).Append('\n');
                sb.Append("admin_refresh=").Append(AdminRefresh).Append('\n');
                sb.Append("admin_expire=").Append(AdminExpireTicks).Append('\n');
                byte[] plain = Encoding.UTF8.GetBytes(sb.ToString());
                byte[] enc = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(FilePath, enc);
            }
            catch { }
        }

        public static void SetAdmin(string email, string access, string refresh, int expiresIn)
        {
            AdminEmail = email;
            AdminAccess = access;
            AdminRefresh = refresh;
            AdminExpireTicks = DateTime.UtcNow.AddSeconds(expiresIn > 0 ? expiresIn : 3600).Ticks;
            Save();
        }

        public static void ClearAdmin()
        {
            AdminEmail = "";
            AdminAccess = "";
            AdminRefresh = "";
            AdminExpireTicks = 0;
            Save();
        }
    }
}
