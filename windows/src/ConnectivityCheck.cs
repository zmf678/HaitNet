using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace HaitNet
{
    internal enum ProbeTarget { Primary, Microsoft, Apple }
    internal enum ProbeResult { Passed, Portal, Failed, UnexpectedHttp }
    internal enum NetworkVerdict { Online, CampusPortal, WindowsOnly, Unreachable }

    internal sealed class NetworkCheck
    {
        public readonly NetworkVerdict Verdict;
        public readonly string Summary;
        public readonly string Details;
        public readonly bool ReceivedHttp;
        public bool Online { get { return Verdict == NetworkVerdict.Online; } }

        public NetworkCheck(NetworkVerdict verdict, string summary, string details, bool receivedHttp = false)
        {
            Verdict = verdict;
            Summary = summary;
            Details = details;
            ReceivedHttp = receivedHttp;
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

        private static ProbeResult ProbeEndpoint(IPAddress address, ProbeTarget target, CancellationToken stop, out string detail)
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
                using (AbortWhenCancelled(request, stop))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    string body = status == 200 ? ReadProbeBody(response.GetResponseStream()) : "";
                    var verdict = ClassifyProbe(target, status, response.Headers["Location"], body);
                    detail = "HTTP " + status + (verdict == ProbeResult.Passed ? " 通过" :
                        verdict == ProbeResult.Portal ? " 校园登录页" : " 非预期响应");
                    return verdict == ProbeResult.Failed ? ProbeResult.UnexpectedHttp : verdict;
                }
            }
            catch (WebException ex)
            {
                var http = ex.Response as HttpWebResponse;
                detail = http == null ? ex.Status.ToString() : "HTTP " + (int)http.StatusCode;
                if (ex.Response != null) ex.Response.Close();
                if (http != null) return ProbeResult.UnexpectedHttp;
            }
            catch (SocketException ex) { detail = ex.SocketErrorCode.ToString(); }
            catch (IOException) { detail = "读取失败"; }
            finally { detail += "（" + elapsed.ElapsedMilliseconds + " ms）"; }
            return ProbeResult.Failed;
        }

        // DNS 可能超出 HttpWebRequest.Timeout。即使系统解析尚未返回，调用方也只等这一轮的预算。
        internal const int CheckBudgetMs = 3000;
        private static readonly SemaphoreSlim ProbeSlots = new SemaphoreSlim(6);

        internal static CancellationTokenRegistration AbortWhenCancelled(HttpWebRequest request, CancellationToken stop)
        {
            return stop.Register(delegate
            {
                // Abort 在部分系统会等待网络栈，不能阻塞 UI 或占用本轮时限。
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { request.Abort(); }
                    catch (WebException) { }
                    catch (ObjectDisposedException) { }
                });
            });
        }

        private sealed class Probe
        {
            public ProbeTarget Target;
            public ProbeResult Result;
            public string Detail;
        }

        private static Task<Probe> StartProbe(IPAddress address, ProbeTarget target, CancellationToken stop)
        {
            return Task.Run(delegate
            {
                var probe = new Probe { Target = target, Result = ProbeResult.Failed, Detail = "上一轮请求尚未释放" };
                if (!ProbeSlots.Wait(0)) return probe;
                try
                {
                    if (!stop.IsCancellationRequested)
                        probe.Result = ProbeEndpoint(address, target, stop, out probe.Detail);
                }
                catch (Exception ex) { probe.Detail = ex.GetType().Name; }
                finally { ProbeSlots.Release(); }
                return probe;
            });
        }

        public static NetworkCheck CheckInternet(CampusWifi wifi, CancellationToken stop = default(CancellationToken))
        {
            if (wifi.Address == null) return new NetworkCheck(NetworkVerdict.Unreachable, "等待校园网 IP", "");
            stop.ThrowIfCancellationRequested();
            var clock = Stopwatch.StartNew();
            var pending = new List<Task<Probe>>();
            string[] names = { "主检测", "备用", "HTTPS" };
            var details = new string[names.Length];
            int launched = 0, portals = 0, nextLaunch = 0;
            bool primaryPortal = false, receivedHttp = false;
            NetworkVerdict verdict = wifi.WindowsInternet == true ? NetworkVerdict.WindowsOnly : NetworkVerdict.Unreachable;
            string summary = wifi.WindowsInternet == true ? "检测异常，Windows 仍报告在线" : "三项检测均未通过";
            using (var finish = new CancellationTokenSource())
            {
                try
                {
                    while (clock.ElapsedMilliseconds < CheckBudgetMs)
                    {
                        stop.ThrowIfCancellationRequested();
                        int now = (int)clock.ElapsedMilliseconds;
                        // 快速成功时只访问主站。前一项慢或失败时，后续探测不等它超时。
                        if (launched < names.Length && (pending.Count == 0 || now >= nextLaunch))
                        {
                            pending.Add(StartProbe(wifi.Address, (ProbeTarget)launched++, finish.Token));
                            nextLaunch = now + 150;
                        }
                        if (pending.Count == 0) break;
                        int until = launched < names.Length ? Math.Min(nextLaunch, CheckBudgetMs) : CheckBudgetMs;
                        int done = Task.WaitAny(pending.ToArray(), Math.Max(0, until - (int)clock.ElapsedMilliseconds), stop);
                        if (done < 0) continue;
                        Probe item = pending[done].Result;
                        pending.RemoveAt(done);
                        details[(int)item.Target] = item.Detail;
                        receivedHttp |= item.Result != ProbeResult.Failed;
                        if (item.Result == ProbeResult.Passed && !(item.Target == ProbeTarget.Microsoft && primaryPortal))
                        {
                            verdict = NetworkVerdict.Online;
                            summary = item.Target == ProbeTarget.Primary ? "" :
                                item.Target == ProbeTarget.Microsoft ? "备用检测通过" : "HTTPS 复核通过";
                            break;
                        }
                        if (item.Result == ProbeResult.Portal && item.Target != ProbeTarget.Apple)
                        {
                            primaryPortal |= item.Target == ProbeTarget.Primary;
                            verdict = NetworkVerdict.CampusPortal;
                            summary = "检测到校园登录页";
                            if (++portals == 2) break;
                        }
                    }
                }
                finally { finish.Cancel(); }
            }
            stop.ThrowIfCancellationRequested();
            var trace = new List<string>();
            trace.Add("Windows " + (wifi.WindowsInternet == null ? "未知" : wifi.WindowsInternet.Value ? "可联网" : "受限"));
            for (int i = 0; i < launched; i++)
                trace.Add(names[i] + " " + (details[i] ?? (clock.ElapsedMilliseconds >= CheckBudgetMs ? "总时限到期" : "提前结束")));
            trace.Add("合计 " + clock.ElapsedMilliseconds + " ms");
            return new NetworkCheck(verdict, summary, string.Join("，", trace), receivedHttp);
        }
    }
}
