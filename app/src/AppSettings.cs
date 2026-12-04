using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ZhubHub
{
    internal sealed class AppSettings
    {
        private static readonly string Dir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZhubHub");

        private static readonly string FilePath = Path.Combine(Dir, "settings.ini");

        public bool Autostart;
        public string Volume = "";
        public string Balance = "";
        public string EqGains = "0,0,0,0,0,0,0,0,0,0";
        public string ActivePreset = "通用";
        public string EqPreset = "3A通用";
        public string EqCustomName = "我的曲线";
        public string EqCustomGains = "0,0,0,0,0,0,0,0,0,0";
        public bool EqOn = true;
        // 音效总开关关掉前哪些项是开着的（按 _effects 顺序的 0/1 串）
        // 下载镜像策略：auto / manual / custom
        public string MirrorMode = "auto";
        public string MirrorManual = "";
        public string MirrorCustom = "";
        // 用户保存的多条自定义曲线：Name → 10 段增益字符串
        public List<KeyValuePair<string, string>> EqCustoms = new List<KeyValuePair<string, string>>();

        public static string SettingsPath { get { return FilePath; } }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "autostart") s.Autostart = v == "1";
                    else if (k == "volume") s.Volume = v;
                    else if (k == "balance") s.Balance = v;
                    else if (k == "eq") s.EqGains = v;
                    else if (k == "preset") s.ActivePreset = v;
                    else if (k == "eqpreset") s.EqPreset = v;
                    else if (k == "eqcustomname") s.EqCustomName = v;
                    else if (k == "eqcustom") s.EqCustomGains = v;
                    else if (k == "eqon") s.EqOn = v != "0";
                    else if (k == "mirror_mode") s.MirrorMode = v;
                    else if (k == "mirror_manual") s.MirrorManual = v;
                    else if (k == "mirror_custom") s.MirrorCustom = v;
                    else if (k.StartsWith("myeq."))
                    {
                        int bar = v.IndexOf('\t');
                        if (bar > 0)
                            s.EqCustoms.Add(new KeyValuePair<string, string>(v.Substring(0, bar), v.Substring(bar + 1)));
                    }
                }
                // 老版本只存了一条自定义曲线，迁移成列表
                if (s.EqCustoms.Count == 0 && s.EqCustomGains != "0,0,0,0,0,0,0,0,0,0")
                {
                    s.EqCustoms.Add(new KeyValuePair<string, string>(s.EqCustomName, s.EqCustomGains));
                }
            }
            catch
            {
            }
            return s;
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(Dir)) Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                sb.AppendLine("autostart=" + (Autostart ? "1" : "0"));
                sb.AppendLine("volume=" + Volume);
                sb.AppendLine("balance=" + Balance);
                sb.AppendLine("eq=" + EqGains);
                sb.AppendLine("preset=" + ActivePreset);
                sb.AppendLine("eqpreset=" + EqPreset);
                sb.AppendLine("eqcustomname=" + EqCustomName);
                sb.AppendLine("eqcustom=" + EqCustomGains);
                sb.AppendLine("eqon=" + (EqOn ? "1" : "0"));
                sb.AppendLine("mirror_mode=" + MirrorMode);
                sb.AppendLine("mirror_manual=" + MirrorManual);
                sb.AppendLine("mirror_custom=" + MirrorCustom);
                for (int i = 0; i < EqCustoms.Count; i++)
                {
                    sb.AppendLine("myeq." + i + "=" + EqCustoms[i].Key + "\t" + EqCustoms[i].Value);
                }
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        public static bool IsAutostartEnabled()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k == null) return false;
                    return k.GetValue("ZhubHub") != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetAutostart(bool on)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k == null) return false;
                    if (on) k.SetValue("ZhubHub", "\"" + System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName + "\"");
                    else k.DeleteValue("ZhubHub", false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public double[] GetEq()
        {
            string[] parts = EqGains.Split(',');
            var arr = new double[10];
            for (int i = 0; i < 10; i++)
            {
                if (i < parts.Length)
                {
                    double d;
                    if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) arr[i] = d;
                }
            }
            return arr;
        }

        public double[] GetEqCustom()
        {
            return ParseGains(EqCustomGains);
        }

        public void SetEqCustom(double[] gains)
        {
            EqCustomGains = JoinGains(gains);
        }

        // ---------- 多条自定义曲线 ----------
        public string[] CustomNames()
        {
            var names = new List<string>();
            foreach (var kv in EqCustoms) names.Add(kv.Key);
            return names.ToArray();
        }

        public bool HasCustom(string name)
        {
            foreach (var kv in EqCustoms) if (kv.Key == name) return true;
            return false;
        }

        public double[] GetCustomGains(string name)
        {
            foreach (var kv in EqCustoms) if (kv.Key == name) return ParseGains(kv.Value);
            return ParseGains(EqCustomGains);
        }

        public void SaveCustom(string name, double[] gains)
        {
            string g = JoinGains(gains);
            for (int i = 0; i < EqCustoms.Count; i++)
            {
                if (EqCustoms[i].Key == name)
                {
                    EqCustoms[i] = new KeyValuePair<string, string>(name, g);
                    SyncLegacy(name, g);
                    return;
                }
            }
            EqCustoms.Add(new KeyValuePair<string, string>(name, g));
            SyncLegacy(name, g);
        }

        public void RenameCustom(string oldName, string newName)
        {
            for (int i = 0; i < EqCustoms.Count; i++)
            {
                if (EqCustoms[i].Key != oldName) continue;
                EqCustoms[i] = new KeyValuePair<string, string>(newName, EqCustoms[i].Value);
                if (EqCustomName == oldName) EqCustomName = newName;
                if (EqPreset == oldName) EqPreset = newName;
                SyncLegacy(newName, EqCustoms[i].Value);
                return;
            }
        }

        public void RemoveCustom(string name)
        {
            for (int i = 0; i < EqCustoms.Count; i++)
            {
                if (EqCustoms[i].Key != name) continue;
                EqCustoms.RemoveAt(i);
                break;
            }
            if (EqPreset == name) EqPreset = "3A通用";
            if (EqCustomName == name) EqCustomName = "我的曲线";
        }

        private void SyncLegacy(string name, string gains)
        {
            EqCustomName = name;
            EqCustomGains = gains;
        }

        private static double[] ParseGains(string text)
        {
            string[] parts = (text ?? "").Split(',');
            var arr = new double[10];
            for (int i = 0; i < 10; i++)
            {
                if (i < parts.Length)
                {
                    double d;
                    if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) arr[i] = d;
                }
            }
            return arr;
        }

        private static string JoinGains(double[] gains)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < gains.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(gains[i].ToString("0.#", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public void SetEq(double[] gains)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < gains.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(gains[i].ToString("0.#", CultureInfo.InvariantCulture));
            }
            EqGains = sb.ToString();
        }
    }
}
