using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace HaitNet
{
    internal enum ProbeTarget { Primary, Microsoft, Apple }
    internal enum ProbeResult { Passed, Portal, Failed }
    internal enum NetworkVerdict { Online, CampusPortal, WindowsOnly, Unreachable }

    internal sealed class NetworkCheck
    {
        public readonly NetworkVerdict Verdict;
        public readonly string Summary;
        public readonly string Details;
        public bool Online { get { return Verdict == NetworkVerdict.Online; } }

        public NetworkCheck(NetworkVerdict verdict, string summary, string details)
        {
            Verdict = verdict;
            Summary = summary;
            Details = details;
        }
    }

    internal static partial class NetInfo
    {
        private const int ProbeLimit = 8192;
        private static readonly string[] ProbeUrls = {
            "http://connect.rom.miui.com/generate_204",
            "http://www.msftconnecttest.com/connecttest.txt",
            "https://www.apple.com/library/test/success.html"
        };

        // 学校地址仅作为拦截页特征。检测结果中的地址、表单和参数绝不用于发起认证。
        private static readonly Regex PortalUrl = new Regex(
            @"\bhttps?://211\.69\.15\.(?:10:6060|33:9999)/(?:portalReceiveAction|PortalJsonAction|portalAuthAction)\.do(?=[?#\s'""<>]|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex AppleReply = new Regex(
            @"\A\s*<html>\s*<head>\s*<title>Success</title>\s*</head>\s*<body>Success</body>\s*</html>\s*\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static ProbeResult ClassifyProbe(ProbeTarget target, int status, string location, string body)
        {
            if (target == ProbeTarget.Primary && status == 204) return ProbeResult.Passed;
            if (status == 200 && target == ProbeTarget.Microsoft && body == "Microsoft Connect Test")
                return ProbeResult.Passed;
            if (status == 200 && target == ProbeTarget.Apple && AppleReply.IsMatch(body))
                return ProbeResult.Passed;

            if (status >= 300 && status < 400 && !string.IsNullOrEmpty(location))
            {
                var match = PortalUrl.Match(location);
                if (match.Success && match.Index == 0) return ProbeResult.Portal;
            }
            if (status == 200 && (PortalUrl.IsMatch(body) ||
                (body.IndexOf("HAIT-SR8808", StringComparison.OrdinalIgnoreCase) >= 0 &&
                 body.IndexOf("wlanuserip", StringComparison.OrdinalIgnoreCase) >= 0)))
                return ProbeResult.Portal;
            return ProbeResult.Failed;
        }

        private static string ReadProbeBody(Stream input)
        {
            if (input == null) return "";
            var data = new byte[ProbeLimit];
            int used = 0;
            while (used < data.Length)
            {
                int n = input.Read(data, used, data.Length - used);
                if (n == 0) break;
                used += n;
            }
            // 不将刚好被截断的正文当作完整成功响应。
            return Encoding.UTF8.GetString(data, 0, used) + (used == data.Length ? "\0" : "");
        }

        private static ProbeResult ProbeEndpoint(IPAddress address, ProbeTarget target, out string detail)
        {
            var elapsed = Stopwatch.StartNew();
            detail = "失败";
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(ProbeUrls[(int)target]);
                Bind(request, address);
                request.AllowAutoRedirect = false;
                request.Timeout = target == ProbeTarget.Apple ? 2200 : 1500;
                request.ReadWriteTimeout = request.Timeout;
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    string body = status == 200 ? ReadProbeBody(response.GetResponseStream()) : "";
                    var verdict = ClassifyProbe(target, status, response.Headers["Location"], body);
                    detail = "HTTP " + status + (verdict == ProbeResult.Passed ? " 通过" :
                        verdict == ProbeResult.Portal ? " 校园登录页" : " 非预期响应");
                    return verdict;
                }
            }
            catch (WebException ex)
            {
                var http = ex.Response as HttpWebResponse;
                detail = http == null ? ex.Status.ToString() : "HTTP " + (int)http.StatusCode;
                if (ex.Response != null) ex.Response.Close();
            }
            catch (SocketException ex) { detail = ex.SocketErrorCode.ToString(); }
            catch (IOException) { detail = "读取失败"; }
            finally { detail += "（" + elapsed.ElapsedMilliseconds + " ms）"; }
            return ProbeResult.Failed;
        }

        public static NetworkCheck CheckInternet(CampusWifi wifi)
        {
            if (wifi.Address == null) return new NetworkCheck(NetworkVerdict.Unreachable, "等待校园网 IP", "");
            string a, b, c;
            var first = ProbeEndpoint(wifi.Address, ProbeTarget.Primary, out a);
            if (first == ProbeResult.Passed) return new NetworkCheck(NetworkVerdict.Online, "", "主检测 " + a);
            var second = ProbeEndpoint(wifi.Address, ProbeTarget.Microsoft, out b);
            string trace = "Windows " + (wifi.WindowsInternet == null ? "未知" : wifi.WindowsInternet.Value ? "可联网" : "受限") +
                "，主检测 " + a + "，备用 " + b;
            if (second == ProbeResult.Passed && first != ProbeResult.Portal)
                return new NetworkCheck(NetworkVerdict.Online, "主检测异常，备用检测通过", trace);

            // 两个独立地址均指向学校门户时，避免为第三次检测额外等待 TLS 超时。
            if (first == ProbeResult.Portal && second == ProbeResult.Portal)
                return new NetworkCheck(NetworkVerdict.CampusPortal, "检测到校园登录页", trace);

            var third = ProbeEndpoint(wifi.Address, ProbeTarget.Apple, out c);
            trace += "，HTTPS " + c;
            if (third == ProbeResult.Passed)
                return new NetworkCheck(NetworkVerdict.Online, "检测异常，HTTPS 复核通过", trace);
            if (first == ProbeResult.Portal || second == ProbeResult.Portal)
                return new NetworkCheck(NetworkVerdict.CampusPortal, "检测到校园登录页", trace);
            if (wifi.WindowsInternet == true)
                return new NetworkCheck(NetworkVerdict.WindowsOnly, "检测异常，Windows 仍报告在线", trace);
            return new NetworkCheck(NetworkVerdict.Unreachable, "三项检测均未通过", trace);
        }
    }
}
