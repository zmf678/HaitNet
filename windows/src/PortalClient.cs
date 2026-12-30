using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace HaitNet
{
    // 只有尚未提交认证时才允许同一轮继续查找备用门户。
    internal enum LoginState { WaitingForPortal, NetworkChanged, Unconfirmed, Rejected, Authenticated, Online }

    internal sealed class LoginResult
    {
        public readonly LoginState State;
        public readonly string Message;
        public bool AlreadyOnline { get { return State == LoginState.Online; } }
        public bool Ok { get { return AlreadyOnline || State == LoginState.Authenticated; } }
        public bool Retryable { get { return !Ok && State != LoginState.Rejected; } }

        public LoginResult(LoginState state, string message)
        {
            State = state;
            Message = message;
        }
    }

    internal sealed class HttpPage
    {
        public int Status;
        public string Location = "";
        public string Body = "";
        public string Error = "";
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
        private readonly Func<bool> _sameConnection;
        private readonly Action<string> _log;

        private readonly CancellationToken _stop;
        private readonly bool _gatewayFault;
        public bool ReceivedResponse { get; private set; }
        public bool Submitted { get; private set; }

        public PortalClient(IPAddress address, Func<bool> sameConnection, Action<string> log,
            CancellationToken stop = default(CancellationToken), bool gatewayFault = false)
        {
            _stop = stop;
            _gatewayFault = gatewayFault;
            _address = address;
            _sameConnection = sameConnection;
            _log = log;
        }

        public static string DirectUrl(IPAddress address)
        {
            return Primary + "/portalReceiveAction.do?wlanuserip=" + address + "&wlanacname=" + DefaultAcName;
        }

        // ---------------------------------------------------------------- 对外入口

        public LoginResult Login(string username, string password, int op)
        {
            string ip = _address.ToString();
            LoginResult quick = QuickLogin(DirectUrl(_address), username, password, op);
            if (quick.State != LoginState.WaitingForPortal) return quick;

            // 网关异常时仍直连一次主门户，避免把陈旧的邻居表当成确凿的断网证据。
            if (_gatewayFault && !ReceivedResponse) return quick;
            List<Endpoint> endpoints = Discover(ip);

            foreach (Endpoint ep in endpoints)
            {
                string pageUrl = ep.BaseUrl + "/portalReceiveAction.do?wlanuserip=" +
                                 Uri.EscapeDataString(ep.UserIp) + "&wlanacname=" + Uri.EscapeDataString(ep.AcName);
                if (ep.BaseUrl == Primary)
                {
                    if (pageUrl != DirectUrl(_address))
                    {
                        quick = QuickLogin(pageUrl, username, password, op);
                        if (quick.State != LoginState.WaitingForPortal) return quick;
                    }
                    continue;
                }
                HttpPage page = Get(pageUrl, pageUrl);
                if (page.Status != 200 || page.Body.Length == 0 || page.Error.Length != 0) continue;

                Dictionary<string, string> hidden = ParseInputs(page.Body);
                // 普通拦截页也可能返回 200。旧门户必须明确给出当前网卡的会话地址。
                string wlanuserip = Get(hidden, "wlanuserip", "");
                if (wlanuserip != ip) continue;
                string wlanacip = Get(hidden, "wlanacIp", "");
                string wlanacname = Get(hidden, "wlanacname", ep.AcName);
                _log("登录页已加载（隐藏字段 " + hidden.Count + " 个）");

                for (int strategy = 0; strategy < 4; strategy++)
                {
                    Dictionary<string, string> form = BuildForm(
                        wlanuserip, wlanacname, wlanacip, username, password, op, strategy, hidden);

                    string label = StrategyName(strategy);
                    if (!_sameConnection()) return NetworkChanged();
                    HttpPage resp = Post(ep.BaseUrl + "/portalAuthAction.do", form, pageUrl);
                    if (resp.Status == 401) return Fail("旧版门户拒绝认证，请打开认证页");
                    if (resp.Error.Length > 0 || resp.Status != 200 || string.IsNullOrWhiteSpace(resp.Body))
                        return Unconfirmed();
                    string msg;
                    switch (Interpret(resp, out msg))
                    {
                        case LegacyReply.Success:
                            return new LoginResult(LoginState.Authenticated, "校园网认证成功 · " + label);
                        case LegacyReply.Rejected: return Fail("认证失败：" + msg);
                        case LegacyReply.Unknown: return Unconfirmed();
                    }
                    if (strategy == 3) return Fail("请核对运营商或打开认证页");
                    _log(label + "不适用，尝试下一种运营商参数");
                }
            }

            return quick;
        }

        private LoginResult QuickLogin(string pageUrl, string user, string password, int op)
        {
            string query = new Uri(pageUrl).Query.TrimStart('?');
            HttpPage init = Get(Primary + "/PortalJsonAction.do?" + query + "&viewStatus=1", pageUrl);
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

            if (!_sameConnection()) return NetworkChanged();
            _log("认证服务器已响应，正在验证所选账号");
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
            if (!_sameConnection()) return NetworkChanged();
            var response = Get(Primary + "/quickauth.do?" + string.Join("&", encoded), pageUrl);
            if (response.Status == 401) return Fail("校园网拒绝认证，请打开认证页");
            var auth = JsonObject(response);
            if (auth == null)
            {
                if (response.Status == 200 && response.Body.Length < 256 &&
                    response.Body.IndexOfAny(new[] { '<', '{', '[' }) < 0 && ExplicitRejection(response.Body))
                    return Fail("校园网拒绝认证，请核对账号或打开认证页");
                return Unconfirmed(response.Body.Length == 0 ? "未收到有效响应" : "无法解析响应");
            }
            string code = Value(auth, "code").Trim();
            if (code == "0")
                return new LoginResult(LoginState.Authenticated, "校园网认证成功");
            string reason = Value(auth, "msg") + Value(auth, "message") + Value(auth, "msga");
            if (ExplicitRejection(reason)) return Fail("校园网拒绝认证，请核对账号或打开认证页");
            if (TemporaryError(reason)) return Unconfirmed("服务暂不可用");
            if (!Regex.IsMatch(code, @"\A-?[0-9]{1,8}\z")) return Unconfirmed("缺少有效结果码");
            return Fail("校园网拒绝认证（代码 " + code + "），请核对账号、密码和运营商");
        }

        private static bool ExplicitRejection(string reason)
        {
            return Regex.IsMatch(reason, "密码错误|账号或密码|用户不存在|账号不存在|已欠费|已停用|锁定|验证码|修改密码|密码不正确|invalid credentials|incorrect password",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static bool TemporaryError(string reason)
        {
            return Regex.IsMatch(reason, "超时|服务器忙|系统繁忙|网络异常|稍后再试|会话失效|会话过期|timeout|timed out|server busy",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static LoginResult Unconfirmed(string reason = "旧版门户未返回有效结果")
        {
            return new LoginResult(LoginState.Unconfirmed, "认证结果未确认（" + reason + "）");
        }

        private Dictionary<string, object> JsonObject(HttpPage page)
        {
            if (page.Status != 200 || page.Error.Length != 0 || string.IsNullOrWhiteSpace(page.Body)) return null;
            try { return _json.Deserialize<Dictionary<string, object>>(page.Body); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (FormatException) { return null; }
            catch (OverflowException) { return null; }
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
            return new LoginResult(LoginState.WaitingForPortal, message);
        }

        private static LoginResult NetworkChanged()
        {
            return new LoginResult(LoginState.NetworkChanged, "连接或登录设置已变化，已中止本轮认证");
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

        private enum LegacyReply { Success, Rejected, OperatorMismatch, Unknown }

        private LegacyReply Interpret(HttpPage resp, out string message)
        {
            message = "";
            string body = resp.Body ?? "";
            string lower = body.ToLowerInvariant();
            if (body.TrimStart().StartsWith("{"))
            {
                var data = JsonObject(resp);
                string code = Value(data, "code");
                if (code.Length == 0) code = Value(data, "result");
                if (code.Length == 0) code = Value(data, "error");
                if (code == "0") return LegacyReply.Success;
                string reason = Value(data, "msg") + Value(data, "message");
                if (!ExplicitRejection(reason) &&
                    (TemporaryError(reason) || !Regex.IsMatch(code, @"\A-?[0-9]{1,8}\z"))) return LegacyReply.Unknown;
                message = "旧版认证接口拒绝请求，请查看认证页";
                return LegacyReply.Rejected;
            }

            // 明确失败
            Match msga = Regex.Match(body, "msga\\s*=\\s*'([^']*)'", RegexOptions.IgnoreCase);
            if (msga.Success && msga.Groups[1].Value.Trim().Length > 0)
            {
                string m = msga.Groups[1].Value.Trim();
                if (m.IndexOf("成功", StringComparison.Ordinal) < 0)
                {
                    if (!ExplicitRejection(m) && TemporaryError(m)) return LegacyReply.Unknown;
                    if (!ExplicitRejection(m) && Regex.IsMatch(m, "运营商(参数)?(错误|不匹配)"))
                        return LegacyReply.OperatorMismatch;
                    message = m.Contains("密码") ? "账号或密码错误" :
                        m.Contains("用户不存在") ? "用户不存在" : "认证失败，请查看认证页";
                    return LegacyReply.Rejected;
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
                    return LegacyReply.Rejected;
                }
            }

            // 明确成功
            if (lower.Contains("loginout") || lower.Contains("logout") ||
                body.IndexOf("认证成功", StringComparison.Ordinal) >= 0 ||
                body.IndexOf("注销", StringComparison.Ordinal) >= 0)
            {
                message = "已通过认证";
                return LegacyReply.Success;
            }

            return LegacyReply.Unknown;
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
            // 只记录预定义阶段和耗时。URL、请求体、响应体和异常消息都可能带有凭据。
            bool quickAuth = url.StartsWith(Primary + "/quickauth.do?", StringComparison.Ordinal);
            bool init = url.StartsWith(Primary + "/PortalJsonAction.do?", StringComparison.Ordinal);
            string stage = url == PasswordCheck ? "检查密码规则" :
                url == DefaultEntry ? "获取门户地址" :
                quickAuth ? "提交认证" : init ? "获取校园网会话" :
                method == "POST" ? "旧版门户认证" : "打开旧版登录页";
            int timeout = quickAuth || form != null ? 5000 : init ? 4000 : 2000;
            if (_gatewayFault && init) timeout = 1500;
            // 已提交的认证要等到结果和复查完成，不能因点击一键连接而再次提交。
            if (!Submitted) _stop.ThrowIfCancellationRequested();
            if (quickAuth || form != null) Submitted = true;
            var timer = Stopwatch.StartNew();
            HttpPage page = SendHttp(method, url, form, referer, allowRedirect, jsonBody, timeout);
            if (page.Status > 0) ReceivedResponse = true;
            if (!Submitted) _stop.ThrowIfCancellationRequested();
            string outcome = page.Status == 0 ? "" : "HTTP " + page.Status;
            if (page.Error.Length > 0) outcome += " " + page.Error;
            else if (page.Status == 200 && string.IsNullOrWhiteSpace(page.Body)) outcome += " 空响应";
            _log(stage + "：" + outcome.Trim() + "，耗时 " + timer.ElapsedMilliseconds + " ms");
            return page;
        }

        private HttpPage SendHttp(string method, string url, Dictionary<string, string> form,
            string referer, bool allowRedirect, string jsonBody, int timeout)
        {
            HttpPage result = new HttpPage();
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Timeout = timeout;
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

                using (NetInfo.AbortWhenCancelled(req, Submitted ? CancellationToken.None : _stop))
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
                result.Error = wex.Status == WebExceptionStatus.Timeout ? "请求超时" : wex.Status.ToString();
                HttpWebResponse r = wex.Response as HttpWebResponse;
                if (r != null)
                {
                    result.Status = (int)r.StatusCode;
                    r.Close();
                }
            }
            catch (Exception ex)
            {
                result.Error = ex.GetType().Name;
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
            return new LoginResult(LoginState.Rejected, msg);
        }
    }
}
