using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace HaitNet
{
    internal sealed class LoginResult
    {
        public bool Ok;
        public bool AlreadyOnline;
        public bool Retryable;
        public string Message = "";
        public string Detail = "";
    }

    internal sealed class HttpPage
    {
        public int Status;
        public string Location = "";
        public string Body = "";
    }

    /// <summary>Dr.COM（城市热点）Portal 认证客户端，河南工学院适配。</summary>
    internal sealed class PortalClient
    {
        private const string DefaultAcName = "HAIT-SR8808";

        private static readonly string[] KnownBases = new string[]
        {
            Primary,
            "http://211.69.15.33:9999"
        };

        private readonly CookieContainer _cookies = new CookieContainer();

        public const string Primary = "http://211.69.15.10:6060";
        public const string PasswordCheck = "http://211.69.15.36:8080/ext/check-password/complexity";
        public const string DefaultEntry = "http://1.1.1.1/";
        private readonly IPAddress _address;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        public PortalClient(IPAddress address) { _address = address; }

        public static string DirectUrl(IPAddress address)
        {
            return Primary + "/portalReceiveAction.do?wlanuserip=" + address + "&wlanacname=" + DefaultAcName;
        }

        // ---------------------------------------------------------------- 对外入口

        public LoginResult Login(string username, string password, int op, Action<string> log)
        {
            string ip = _address.ToString();
            LoginResult quick = QuickLogin(DirectUrl(_address), username, password, op, log, true);
            if (!quick.Retryable) return quick;

            List<Endpoint> endpoints = Discover(ip);
            List<string> errors = new List<string>();

            foreach (Endpoint ep in endpoints)
            {
                log("认证服务器：" + ep.BaseUrl + "（AC：" + ep.AcName + "）");

                string pageUrl = ep.BaseUrl + "/portalReceiveAction.do?wlanuserip=" +
                                 Uri.EscapeDataString(ep.UserIp) + "&wlanacname=" + Uri.EscapeDataString(ep.AcName);
                if (ep.BaseUrl == Primary)
                {
                    if (pageUrl != DirectUrl(_address))
                    {
                        quick = QuickLogin(pageUrl, username, password, op, log);
                        if (!quick.Retryable) return quick;
                    }
                    continue;
                }
                HttpPage page = Get(pageUrl, pageUrl);
                if (page.Status != 200 || page.Body.Length == 0)
                {
                    errors.Add("打开登录页失败（" + ep.BaseUrl + "）");
                    continue;
                }

                Dictionary<string, string> hidden = ParseInputs(page.Body);
                string wlanuserip = Get(hidden, "wlanuserip", ep.UserIp);
                string wlanacip = Get(hidden, "wlanacIp", "");
                string wlanacname = Get(hidden, "wlanacname", ep.AcName);
                log("登录页已加载（隐藏字段 " + hidden.Count + " 个）");

                for (int strategy = 0; strategy < 4; strategy++)
                {
                    Dictionary<string, string> form = BuildForm(
                        wlanuserip, wlanacname, wlanacip, username, password, op, strategy, hidden);

                    string label = StrategyName(strategy);
                    HttpPage resp = Post(ep.BaseUrl + "/portalAuthAction.do", form, pageUrl);
                    string msg;
                    bool ok = Interpret(resp, out msg);

                    if (ok)
                    {
                        bool online = NetInfo.Probe(_address);
                        LoginResult r = new LoginResult();
                        r.Ok = true;
                        r.Message = online ? "认证成功，网络已连通" : "认证请求已提交（网络稍后恢复）";
                        r.Detail = msg;
                        log(r.Message + " · " + label);
                        return r;
                    }

                    log("尝试 " + label + " 失败：" + msg);
                    errors.Add(label + "：" + msg);

                    if (resp.Status != 0 && (msg.Contains("密码") || msg.Contains("用户不存在")))
                        return Fail("认证失败：" + msg);
                    if (resp.Status == 0)
                    {
                        break; // 服务器都连不上，换下一个端点
                    }
                }
            }

            if (errors.Count == 0) return quick;
            LoginResult fail = Fail("等待认证服务器（" + errors[errors.Count - 1] + "）");
            fail.Retryable = true;
            fail.Detail = string.Join("\n", errors.ToArray());
            return fail;
        }

        private LoginResult QuickLogin(string pageUrl, string user, string password, int op, Action<string> log,
            bool checkOnline = false)
        {
            string query = new Uri(pageUrl).Query.TrimStart('?');
            HttpPage init = Get(Primary + "/PortalJsonAction.do?" + query + "&viewStatus=1", pageUrl);
            if (checkOnline && NetInfo.Probe(_address))
                return new LoginResult { Ok = true, AlreadyOnline = true, Message = "当前已联网，无需认证" };
            var data = JsonObject(init);
            var form = Child(data, "portalForm");
            var server = Child(data, "serverForm");
            var settings = Child(data, "portalconfig");
            string ip = Value(form, "wlanuserip");
            string ac = Value(form, "wlanacname");
            if (ip != _address.ToString() || ac.Length == 0 || server == null || settings == null)
                return Retry("等待认证服务器返回本机的校园网会话");
            if (Value(data, "authByRas").Equals("true", StringComparison.OrdinalIgnoreCase) ||
                Value(data, "dropMacAuth").Equals("true", StringComparison.OrdinalIgnoreCase) ||
                Value(settings, "checkOnlineFlag") == "1" ||
                (Value(settings, "listpasscode").Length > 0 && Value(settings, "listpasscode") != "0"))
                return Fail("认证页要求额外验证，请打开认证页完成");
            if (!Regex.IsMatch(user, @"^[A-Za-z0-9._]+$"))
                return Fail("学号或账号含有不支持的字符");

            log("认证服务器已响应，正在验证所选账号");
            string userid = user + (op == 0 ? "@gxylocal" : SuffixOf(op));
            var check = new Dictionary<string, object> {
                { "userId", userid }, { "password", password }, { "requireSpecialChar", false },
                { "minLength", 8 }, { "maxLength", 200 }, { "minCharTypeCount", 3 },
                { "requireLowerCase", false }, { "requireUpperCase", false }, { "requireDigit", false }
            };
            var complexity = JsonObject(Request("POST", PasswordCheck, null, pageUrl, false, _json.Serialize(check)));
            if (Value(complexity, "result") == "1" &&
                Value(Child(complexity, "data"), "passed").Equals("false", StringComparison.OrdinalIgnoreCase))
                return Fail("校园网要求修改密码，请打开认证页处理");

            var args = new Dictionary<string, string> {
                { "userid", userid }, { "passwd", Regex.Replace(password, @"\s+", "") },
                { "wlanuserip", ip }, { "wlanacname", ac }, { "wlanacIp", Value(server, "serverip") },
                { "ssid", Value(form, "ssid") }, { "vlan", Value(form, "vlan") }, { "mac", Value(form, "mac") },
                { "version", Value(server, "portalVer") }, { "portalpageid", Value(settings, "id") },
                { "timestamp", Value(settings, "timestamp") }, { "uuid", Value(settings, "uuid") },
                { "portaltype", Value(data, "portaltypeDefaultVal") }, { "hostname", "" }, { "bindCtrlId", "" }
            };
            var encoded = new List<string>();
            foreach (var pair in args)
                encoded.Add(Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value));
            var auth = JsonObject(Get(Primary + "/quickauth.do?" + string.Join("&", encoded), pageUrl));
            string code = Value(auth, "code");
            if (code == "0")
                return new LoginResult { Ok = true, Message = "校园网认证成功" };
            if (code.Length == 0)
                return Fail("认证结果未确认，请查看连接状态或打开认证页");
            return Fail("校园网拒绝认证（代码 " + SafeCode(code) + "），请核对账号、密码和运营商");
        }

        private static string SafeCode(string code)
        {
            return Regex.IsMatch(code, @"^-?[0-9]{1,8}$") ? code : "未知";
        }

        private Dictionary<string, object> JsonObject(HttpPage page)
        {
            if (page.Status != 200) return null;
            try { return _json.Deserialize<Dictionary<string, object>>(page.Body); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private static Dictionary<string, object> Child(Dictionary<string, object> data, string key)
        {
            object value;
            return data != null && data.TryGetValue(key, out value) ? value as Dictionary<string, object> : null;
        }

        private static string Value(Dictionary<string, object> data, string key)
        {
            object value;
            return data != null && data.TryGetValue(key, out value)
                ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        }

        private static LoginResult Retry(string message)
        {
            return new LoginResult { Retryable = true, Message = message };
        }

        // ---------------------------------------------------------------- 端点发现

        private sealed class Endpoint
        {
            public string BaseUrl = "";
            public string AcName = DefaultAcName;
            public string UserIp = "";
        }

        private List<Endpoint> Discover(string ip)
        {
            var list = new List<Endpoint>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HttpPage redirect = Get(DefaultEntry, null);
            AddEndpoint(list, seen, redirect.Location, ip);
            foreach (string server in KnownBases) AddEndpoint(list, seen, server, ip);
            return list;
        }

        private static void AddEndpoint(List<Endpoint> list, HashSet<string> seen, string url, string fallbackIp)
        {
            if (string.IsNullOrEmpty(url)) return;
            try
            {
                Uri u = new Uri(url, UriKind.Absolute);
                string baseUrl = u.GetLeftPart(UriPartial.Authority);
                if (Array.IndexOf(KnownBases, baseUrl) < 0 || u.UserInfo.Length != 0) return;

                Endpoint ep = new Endpoint();
                ep.BaseUrl = baseUrl;
                ep.UserIp = fallbackIp;

                Dictionary<string, string> q = ParseQuery(u.Query);
                string v;
                if (q.TryGetValue("wlanuserip", out v) && v != fallbackIp) return;
                if (q.TryGetValue("wlanacname", out v) && v.Length > 0) ep.AcName = v;
                if (seen.Add(baseUrl)) list.Add(ep);
            }
            catch
            {
            }
        }

        // ---------------------------------------------------------------- 表单

        private static string StrategyName(int s)
        {
            switch (s)
            {
                case 0: return "账号后缀模式（老版）";
                case 1: return "运营商代码模式（yd/lt/dx）";
                case 2: return "lsp 参数模式";
                default: return "代码 + lsp 组合模式";
            }
        }

        private static string SuffixOf(int op)
        {
            switch (op)
            {
                case 1: return "@gxyyd";
                case 2: return "@gxylt";
                case 3: return "@gxydx";
                default: return "";
            }
        }

        private static string RadioOf(int op)
        {
            switch (op)
            {
                case 1: return "yd";
                case 2: return "lt";
                case 3: return "dx";
                default: return "xn";
            }
        }

        private static string LspOf(int op)
        {
            switch (op)
            {
                case 1: return "2";
                case 2: return "3";
                case 3: return "1";
                default: return "0";
            }
        }

        private static Dictionary<string, string> BuildForm(
            string wlanuserip, string wlanacname, string wlanacip,
            string username, string password, int op, int strategy,
            Dictionary<string, string> pageHidden)
        {
            string suffix = SuffixOf(op);
            string radio = RadioOf(op);
            string lsp = LspOf(op);
            string userid = username;
            string operatorValue = "";

            switch (strategy)
            {
                case 0:
                    userid = username + suffix;
                    operatorValue = suffix;
                    break;
                case 1:
                    userid = username;
                    operatorValue = radio;
                    break;
                case 2:
                    userid = username;
                    operatorValue = "";
                    break;
                default:
                    userid = username;
                    operatorValue = radio;
                    break;
            }

            Dictionary<string, string> f = new Dictionary<string, string>();
            // 以页面隐藏字段为底，避免漏掉一次性 token
            foreach (KeyValuePair<string, string> kv in pageHidden)
            {
                if (IsNoiseField(kv.Key)) continue;
                f[kv.Key] = kv.Value;
            }

            f["wlanuserip"] = wlanuserip;
            f["wlanacname"] = wlanacname;
            if (wlanacip.Length > 0) f["wlanacIp"] = wlanacip;
            f["chal_id"] = Get(pageHidden, "chal_id", "");
            f["chal_vector"] = Get(pageHidden, "chal_vector", "");
            f["auth_type"] = "PAP";
            f["seq_id"] = Get(pageHidden, "seq_id", "");
            f["req_id"] = Get(pageHidden, "req_id", "");
            f["ssid"] = "";
            f["vlan"] = "";
            f["mac"] = "";
            f["message"] = "";
            f["bank_acct"] = "";
            f["isCookies"] = "";
            f["version"] = "0";
            f["authkey"] = "88----89";
            f["url"] = "";
            f["usertime"] = "0";
            f["listpasscode"] = "0";
            f["listgetpass"] = "0";
            f["getpasstype"] = "0";
            f["randstr"] = "7150";
            f["domain"] = "";
            f["isRadiusProxy"] = "true";
            f["usertype"] = "0";
            f["isHaveNotice"] = "0";
            f["times"] = "12";
            f["weizhi"] = "0";
            f["smsid"] = "";
            f["freeuser"] = "";
            f["freepasswd"] = "";
            f["listwxauth"] = "0";
            f["templatetype"] = "1";
            f["tname"] = "gxy_pc_portal";
            f["logintype"] = "0";
            f["act"] = "";
            f["is189"] = "false";
            f["terminalType"] = "";
            f["checkterminal"] = "true";
            f["portalpageid"] = "23";
            f["listfreeauth"] = "0";
            f["viewlogin"] = "1";
            f["userid"] = userid;
            f["authGroupId"] = "";
            f["smsoperatorsflat"] = "";
            f["useridtemp"] = userid;
            f["passwd"] = password;
            f["operator"] = operatorValue;

            if (strategy >= 2)
            {
                f["lsp"] = lsp;
                f["operator"] = strategy == 3 ? radio : "";
            }

            return f;
        }

        private static bool IsNoiseField(string name)
        {
            string n = name.ToLowerInvariant();
            return n == "username" || n == "password" || n == "userid" || n == "passwd" ||
                   n == "submit" || n == "reset" || n == "image" || n == "button";
        }

        // ---------------------------------------------------------------- 结果判定

        private static bool Interpret(HttpPage resp, out string message)
        {
            message = "";
            if (resp.Status == 0)
            {
                message = "连接认证服务器失败";
                return false;
            }

            string body = resp.Body ?? "";
            string lower = body.ToLowerInvariant();

            // 明确失败
            Match msga = Regex.Match(body, "msga\\s*=\\s*'([^']*)'", RegexOptions.IgnoreCase);
            if (msga.Success && msga.Groups[1].Value.Trim().Length > 0)
            {
                string m = msga.Groups[1].Value.Trim();
                if (m.IndexOf("成功", StringComparison.Ordinal) < 0)
                {
                    message = m.Contains("密码") ? "账号或密码错误" :
                        m.Contains("用户不存在") ? "用户不存在" : "认证失败，请查看认证页";
                    return false;
                }
            }

            string[] badWords = new string[]
            {
                "密码错误", "账号或密码", "用户不存在", "认证失败", "登录失败", "已欠费", "账号已停用",
                "不在认证范围", "绑定", "验证码错误"
            };
            foreach (string w in badWords)
            {
                if (body.IndexOf(w, StringComparison.Ordinal) >= 0)
                {
                    message = w;
                    return false;
                }
            }

            // 明确成功
            if (lower.Contains("loginout") || lower.Contains("logout") ||
                body.IndexOf("认证成功", StringComparison.Ordinal) >= 0 ||
                body.IndexOf("注销", StringComparison.Ordinal) >= 0)
            {
                message = "已通过认证";
                return true;
            }

            // JSON 返回（新版 quickauth 可能是 JSON）
            if (body.TrimStart().StartsWith("{"))
            {
                Match code = Regex.Match(body, "\"(?:code|result|error)\"\\s*:\\s*\"?(-?\\d+)\"?");
                if (code.Success)
                {
                    int c = int.Parse(code.Groups[1].Value);
                    if (c == 0) { message = "接口返回成功"; return true; }
                    message = "接口返回 code=" + c;
                    return false;
                }
            }

            message = "无法识别的返回（HTTP " + resp.Status + "）";
            return false;
        }

        // ---------------------------------------------------------------- HTTP

        private HttpPage Get(string url, string referer, bool allowRedirect = false)
        {
            return Request("GET", url, null, referer, allowRedirect);
        }

        private HttpPage Post(string url, Dictionary<string, string> form, string referer)
        {
            return Request("POST", url, form, referer, false);
        }

        private HttpPage Request(string method, string url, Dictionary<string, string> form,
            string referer, bool allowRedirect, string jsonBody = null)
        {
            HttpPage result = new HttpPage();
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Timeout = jsonBody != null ? 1500 : 2000;
                req.ReadWriteTimeout = req.Timeout;
                req.AllowAutoRedirect = allowRedirect;
                req.CookieContainer = _cookies;
                NetInfo.Bind(req, _address);
                req.UserAgent =
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
                    "Chrome/120.0.0.0 Safari/537.36";
                req.Accept = "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8";
                if (!string.IsNullOrEmpty(referer)) req.Referer = referer;

                if (method == "POST" && (form != null || jsonBody != null))
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (KeyValuePair<string, string> kv in form ?? new Dictionary<string, string>())
                    {
                        if (sb.Length > 0) sb.Append('&');
                        sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
                    }
                    byte[] data = Encoding.UTF8.GetBytes(jsonBody ?? sb.ToString());
                    req.ContentType = jsonBody != null ? "application/json" : "application/x-www-form-urlencoded";
                    req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream())
                    {
                        s.Write(data, 0, data.Length);
                    }
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    result.Status = (int)resp.StatusCode;
                    result.Location = resp.Headers["Location"] ?? "";

                    using (Stream s = resp.GetResponseStream())
                    {
                        if (s != null)
                        {
                            using (MemoryStream ms = new MemoryStream())
                            {
                                byte[] buf = new byte[8192];
                                int n;
                                while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                                result.Body = Decode(ms.ToArray(), resp.ContentType);
                            }
                        }
                    }
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse r = wex.Response as HttpWebResponse;
                if (r != null)
                {
                    result.Status = (int)r.StatusCode;
                    result.Location = r.Headers["Location"] ?? "";

                    try
                    {
                        using (Stream s = r.GetResponseStream())
                        {
                            if (s != null)
                            {
                                using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                                {
                                    result.Body = sr.ReadToEnd();
                                }
                            }
                        }
                    }
                    catch
                    {
                    }
                    r.Close();
                }
            }
            catch
            {
            }
            return result;
        }

        private static string Decode(byte[] data, string contentType)
        {
            if (data == null || data.Length == 0) return "";
            Encoding enc = Encoding.UTF8;
            if (!string.IsNullOrEmpty(contentType))
            {
                Match m = Regex.Match(contentType, "charset=([\\w\\-]+)", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    try { enc = Encoding.GetEncoding(m.Groups[1].Value); }
                    catch { }
                }
            }
            string text = enc.GetString(data);
            if (text.IndexOf('\uFFFD') >= 0)
            {
                try { text = Encoding.GetEncoding("gbk").GetString(data); }
                catch { }
            }
            return text;
        }

        // ---------------------------------------------------------------- 解析

        private static Dictionary<string, string> ParseInputs(string html)
        {
            Dictionary<string, string> dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(html)) return dict;

            MatchCollection tags = Regex.Matches(html, "<input\\b[^>]*>", RegexOptions.IgnoreCase);
            foreach (Match tag in tags)
            {
                string t = tag.Value;
                string name = Attr(t, "name");
                if (string.IsNullOrEmpty(name)) continue;
                string value = Attr(t, "value");
                dict[name] = value;
            }
            return dict;
        }

        private static string Attr(string tag, string attr)
        {
            Match m = Regex.Match(tag, attr + "\\s*=\\s*(\"([^\"]*)\"|'([^']*)'|([^\\s>]+))", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            if (m.Groups[2].Success) return m.Groups[2].Value;
            if (m.Groups[3].Success) return m.Groups[3].Value;
            return m.Groups[4].Value;
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            Dictionary<string, string> dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(query)) return dict;
            string q = query.TrimStart('?');
            string[] parts = q.Split('&');
            foreach (string part in parts)
            {
                if (part.Length == 0) continue;
                int idx = part.IndexOf('=');
                if (idx < 0) dict[Uri.UnescapeDataString(part)] = "";
                else
                {
                    string k = Uri.UnescapeDataString(part.Substring(0, idx));
                    string v = Uri.UnescapeDataString(part.Substring(idx + 1));
                    dict[k] = v;
                }
            }
            return dict;
        }

        private static string Get(Dictionary<string, string> d, string key, string def)
        {
            string v;
            if (d != null && d.TryGetValue(key, out v) && !string.IsNullOrEmpty(v)) return v;
            return def;
        }

        private static LoginResult Fail(string msg)
        {
            LoginResult r = new LoginResult();
            r.Ok = false;
            r.Message = msg;
            return r;
        }
    }
}
