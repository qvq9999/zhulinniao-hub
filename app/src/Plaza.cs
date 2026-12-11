using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace ZhubHub
{
    internal sealed class PlazaPreset
    {
        public string Id = "";
        public string Name = "";
        public string Author = "";
        public string Desc = "";
        public string Created = "";
        public string[] Tags = new string[0];
        public double[] Gains = new double[10];
    }

    // 配置广场数据层：GitHub 公开仓库当数据库，索引走下载节点同款镜像通道，本地缓存兜底
    internal static class Plaza
    {
        public const string IndexUrl = "https://raw.githubusercontent.com/qvq9999/zhulinniao-hub-presets/main/index.json";
        public const string RepoUrl = "https://github.com/qvq9999/zhulinniao-hub-presets";
        public const string NewIssueUrl = "https://github.com/qvq9999/zhulinniao-hub-presets/issues/new";

        private static readonly string CachePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZhubHub", "plaza-cache.json");

        private static JavaScriptSerializer Ser()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = 8 * 1024 * 1024;
            return s;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            return "";
        }

        private static bool ReadGains(object raw, out double[] gains)
        {
            gains = new double[10];
            var arr = raw as object[];
            if (arr == null || arr.Length != 10) return false;
            for (int i = 0; i < 10; i++)
            {
                double g;
                try { g = Convert.ToDouble(arr[i], CultureInfo.InvariantCulture); }
                catch { return false; }
                if (g < -20 || g > 20) return false;
                gains[i] = Math.Round(g, 1);
            }
            return true;
        }

        private static PlazaPreset One(object raw)
        {
            var d = raw as Dictionary<string, object>;
            if (d == null) return null;
            var p = new PlazaPreset();
            p.Id = Str(d, "id");
            p.Name = Str(d, "name");
            p.Author = Str(d, "author");
            p.Desc = Str(d, "desc");
            p.Created = Str(d, "created");
            if (p.Name.Length == 0 || p.Name.Length > 40) return null;
            double[] g;
            object gr;
            if (!d.TryGetValue("gains", out gr) || !ReadGains(gr, out g)) return null;
            p.Gains = g;
            var tags = new List<string>();
            object tr;
            if (d.TryGetValue("tags", out tr))
            {
                var ta = tr as object[];
                if (ta != null)
                    foreach (object t in ta)
                    {
                        string ts = Convert.ToString(t, CultureInfo.InvariantCulture);
                        if (ts.Length > 0 && ts.Length <= 12 && tags.Count < 4) tags.Add(ts);
                    }
            }
            p.Tags = tags.ToArray();
            if (p.Author.Length > 30) p.Author = p.Author.Substring(0, 30);
            if (p.Desc.Length > 120) p.Desc = p.Desc.Substring(0, 120);
            return p;
        }

        public static List<PlazaPreset> ParseIndex(string json)
        {
            var list = new List<PlazaPreset>();
            try
            {
                var root = Ser().DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return list;
                object pr;
                if (!root.TryGetValue("presets", out pr)) return list;
                var arr = pr as object[];
                if (arr == null) return list;
                foreach (object o in arr)
                {
                    PlazaPreset p = One(o);
                    if (p != null) list.Add(p);
                }
            }
            catch { }
            return list;
        }

        // 单条配置文件（本地导入 / 上传生成用同一格式）
        public static PlazaPreset ParseSingle(string json)
        {
            try
            {
                var root = Ser().DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return null;
                if (Str(root, "format") != "zhub-eq") return null;
                return One(root);
            }
            catch { return null; }
        }

        public static string ToJson(PlazaPreset p)
        {
            var d = new Dictionary<string, object>();
            d["format"] = "zhub-eq";
            d["version"] = 1;
            d["id"] = p.Id;
            d["name"] = p.Name;
            d["author"] = p.Author;
            d["desc"] = p.Desc;
            d["tags"] = p.Tags;
            d["gains"] = p.Gains;
            d["created"] = p.Created;
            return Ser().Serialize(d);
        }

        public static List<PlazaPreset> LoadCache(out DateTime when)
        {
            when = DateTime.MinValue;
            try
            {
                if (!File.Exists(CachePath)) return new List<PlazaPreset>();
                when = File.GetLastWriteTime(CachePath);
                return ParseIndex(File.ReadAllText(CachePath, System.Text.Encoding.UTF8));
            }
            catch { return new List<PlazaPreset>(); }
        }

        public static void SaveCache(string json)
        {
            try
            {
                string dir = Path.GetDirectoryName(CachePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(CachePath, json, new System.Text.UTF8Encoding(false));
            }
            catch { }
        }

        // 联调/截图用示例索引（不联网）
        public static string DemoIndex()
        {
            return "{\"format\":\"zhub-plaza\",\"version\":1,\"presets\":["
                + "{\"id\":\"d1\",\"name\":\"三角洲听声辨位\",\"author\":\"HLM\",\"desc\":\"低频压 3dB，2k-4k 抬 5dB，脚步更突出\",\"tags\":[\"FPS\",\"脚步\"],\"gains\":[-3,-2,0,2,3,4,5,5,3,1],\"created\":\"2026-12-10\"},"
                + "{\"id\":\"d2\",\"name\":\"CS2 脚步增强\",\"author\":\"ZG3玩家\",\"desc\":\"削爆炸低频，抬高频细节，适合竞技\",\"tags\":[\"FPS\",\"脚步\"],\"gains\":[-4,-3,-1,1,3,5,5,4,2,0],\"created\":\"2026-12-09\"},"
                + "{\"id\":\"d3\",\"name\":\"夜曲人声\",\"author\":\"音乐酱\",\"desc\":\"中频人声前凸，低频收一点，耐听\",\"tags\":[\"音乐\",\"人声\"],\"gains\":[1,1,0,-1,1,3,3,2,1,0],\"created\":\"2026-12-08\"},"
                + "{\"id\":\"d4\",\"name\":\"影院低频\",\"author\":\"HLM\",\"desc\":\"低频加 6dB，高频略亮，看电影更震撼\",\"tags\":[\"影视\",\"低音\"],\"gains\":[6,5,3,1,0,0,1,2,3,2],\"created\":\"2026-12-07\"}"
                + "]}";
        }
    }
}