using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace ZhubHub
{
    internal sealed class FbException : Exception
    {
        public FbException(string msg) : base(msg) { }
    }

    internal sealed class FbSession
    {
        public string access_token;
        public string refresh_token;
        public int expires_in;
        public string email;
    }

    internal static class FbApi
    {
        public const string BaseUrl = "https://oiqroxqneteulqbcirjq.supabase.co";
        public const string AnonKey = "sb_publishable_ZAmUV3aRGin4PAT0-s4WLg_Y5z8JKWe";

        private static JavaScriptSerializer NewJson()
        {
            // 服务端返回的工单列表可能带较长正文，放宽长度上限
            return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        }

        private static void Tls()
        {
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
            ServicePointManager.Expect100Continue = false;
        }

        private static string Send(string path, string json, string bearer, int timeoutSec)
        {
            Tls();
            var req = (HttpWebRequest)WebRequest.Create(BaseUrl + path);
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.UserAgent = "ZhubHub-Feedback";
            req.Headers["apikey"] = AnonKey;
            if (!string.IsNullOrEmpty(bearer))
                req.Headers["Authorization"] = "Bearer " + bearer;
            req.Timeout = timeoutSec * 1000;
            req.ReadWriteTimeout = timeoutSec * 1000;
            req.KeepAlive = false;
            req.AllowAutoRedirect = true;

            byte[] body = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(json) ? "{}" : json);
            req.ContentLength = body.Length;
            using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);

            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch (WebException we)
            {
                string errBody = null;
                try
                {
                    var r = we.Response as HttpWebResponse;
                    if (r != null)
                        using (var sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                            errBody = sr.ReadToEnd();
                }
                catch { }
                throw new FbException(MapError(errBody, we));
            }
        }

        private static string MapError(string body, WebException we)
        {
            if (string.IsNullOrEmpty(body))
            {
                if (we != null && we.Status == WebExceptionStatus.Timeout)
                    return "连接超时，请检查网络后重试";
                return "网络连接失败，请检查网络后重试";
            }

            string msg = null;
            try
            {
                var d = NewJson().Deserialize<Dictionary<string, object>>(body);
                if (d != null)
                {
                    if (d.ContainsKey("msg") && d["msg"] != null) msg = Convert.ToString(d["msg"]);
                    if (msg == null && d.ContainsKey("message") && d["message"] != null)
                        msg = Convert.ToString(d["message"]);
                    if (msg == null && d.ContainsKey("error_description") && d["error_description"] != null)
                        msg = Convert.ToString(d["error_description"]);
                }
            }
            catch { }

            if (msg == null) return "请求失败，请稍后重试";

            switch (msg)
            {
                case "FB_BAD_SECRET": return "设备标识异常，请重启软件后重试";
                case "FB_BODY_TOO_SHORT": return "内容太短了，至少写 5 个字";
                case "FB_BODY_TOO_LONG": return "内容超过 2000 字，请精简一下";
                case "FB_BAD_CATEGORY": return "分类不正确";
                case "FB_BAD_EMAIL": return "邮箱格式不正确";
                case "FB_RATE_LIMIT": return "提交太频繁了，每小时最多 5 条";
                case "FB_NOT_FOUND": return "找不到这条反馈";
                case "FB_CLOSED": return "这条反馈已关闭，不能再回复";
                case "FB_FORBIDDEN": return "没有作者权限，请确认账号已加进白名单";
                case "FB_EMPTY": return "内容不能为空";
                case "Invalid login credentials": return "邮箱或密码不正确";
                case "Email not confirmed": return "账号未完成验证，请在 Supabase 后台确认";
                case "Invalid Refresh Token: Refresh Token Not Found": return "登录已失效，请重新登录";
            }
            if (msg.IndexOf("JWT", StringComparison.OrdinalIgnoreCase) >= 0)
                return "登录已过期，请重新登录";
            return msg;
        }

        public static string Rpc(string fn, Dictionary<string, object> args, string bearer)
        {
            string payload = NewJson().Serialize(args == null
                ? new Dictionary<string, object>() : args);
            return Send("/rest/v1/rpc/" + fn, payload, bearer, 30);
        }

        // ---------- 用户端 ----------
        public static List<FbTicket> List(string secret)
        {
            var a = new Dictionary<string, object>();
            a["p_secret"] = secret;
            string body = Rpc("fb_list", a, null);
            var list = NewJson().Deserialize<List<FbTicket>>(body);
            return list == null ? new List<FbTicket>() : list;
        }

        public static string Submit(string secret, string cat, string text,
            string email, string app, string os, string label)
        {
            var a = new Dictionary<string, object>();
            a["p_secret"] = secret;
            a["p_category"] = cat;
            a["p_body"] = text;
            a["p_email"] = string.IsNullOrEmpty(email) ? null : email;
            a["p_app"] = app;
            a["p_os"] = os;
            a["p_label"] = label;
            string body = Rpc("fb_submit", a, null);
            var d = NewJson().Deserialize<Dictionary<string, object>>(body);
            return d != null && d.ContainsKey("id") ? Convert.ToString(d["id"]) : null;
        }

        public static FbThread Thread(string secret, string id)
        {
            var a = new Dictionary<string, object>();
            a["p_secret"] = secret;
            a["p_id"] = id;
            string body = Rpc("fb_thread", a, null);
            return NewJson().Deserialize<FbThread>(body);
        }

        public static void Reply(string secret, string id, string text)
        {
            var a = new Dictionary<string, object>();
            a["p_secret"] = secret;
            a["p_id"] = id;
            a["p_body"] = text;
            Rpc("fb_reply", a, null);
        }

        // ---------- 作者端 ----------
        public static FbSession Login(string email, string pwd)
        {
            var a = new Dictionary<string, object>();
            a["email"] = email;
            a["password"] = pwd;
            string body = Send("/auth/v1/token?grant_type=password",
                NewJson().Serialize(a), null, 20);
            var s = NewJson().Deserialize<FbSession>(body);
            if (s != null) s.email = email;
            return s;
        }

        private static FbSession RefreshSession(string refresh)
        {
            var a = new Dictionary<string, object>();
            a["refresh_token"] = refresh;
            string body = Send("/auth/v1/token?grant_type=refresh_token",
                NewJson().Serialize(a), null, 20);
            return NewJson().Deserialize<FbSession>(body);
        }

        private static bool TryRefreshAdmin()
        {
            if (string.IsNullOrEmpty(FbLocal.AdminRefresh)) return false;
            try
            {
                FbSession s = RefreshSession(FbLocal.AdminRefresh);
                if (s == null || string.IsNullOrEmpty(s.access_token)) return false;
                FbLocal.SetAdmin(FbLocal.AdminEmail, s.access_token,
                    string.IsNullOrEmpty(s.refresh_token) ? FbLocal.AdminRefresh : s.refresh_token,
                    s.expires_in);
                return true;
            }
            catch { return false; }
        }

        private static string AdminRpc(string fn, Dictionary<string, object> args)
        {
            if (string.IsNullOrEmpty(FbLocal.AdminAccess))
                throw new FbException("请先登录作者账号");
            try
            {
                return Rpc(fn, args, FbLocal.AdminAccess);
            }
            catch (FbException ex)
            {
                if (!IsAuthError(ex.Message) || !TryRefreshAdmin()) throw;
                return Rpc(fn, args, FbLocal.AdminAccess);
            }
        }

        private static bool IsAuthError(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return false;
            return msg.IndexOf("过期", StringComparison.Ordinal) >= 0
                || msg.IndexOf("登录", StringComparison.Ordinal) >= 0
                || msg.IndexOf("JWT", StringComparison.OrdinalIgnoreCase) >= 0
                || msg.IndexOf("401", StringComparison.Ordinal) >= 0;
        }

        public static List<FbTicket> AdminList(string status)
        {
            var a = new Dictionary<string, object>();
            a["p_status"] = string.IsNullOrEmpty(status) ? null : status;
            string body = AdminRpc("admin_list", a);
            var list = NewJson().Deserialize<List<FbTicket>>(body);
            return list == null ? new List<FbTicket>() : list;
        }

        public static FbThread AdminThread(string id)
        {
            var a = new Dictionary<string, object>();
            a["p_id"] = id;
            string body = AdminRpc("admin_thread", a);
            return NewJson().Deserialize<FbThread>(body);
        }

        public static void AdminReply(string id, string text)
        {
            var a = new Dictionary<string, object>();
            a["p_id"] = id;
            a["p_body"] = text;
            AdminRpc("admin_reply", a);
        }

        public static void AdminClose(string id)
        {
            var a = new Dictionary<string, object>();
            a["p_id"] = id;
            AdminRpc("admin_close", a);
        }
    }
}
