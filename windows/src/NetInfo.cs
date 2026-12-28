using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Connectivity = Windows.Networking.Connectivity;

namespace HaitNet
{
    internal sealed class CampusWifi
    {
        public const string DefaultPrefix = "HAIT-Student";
        public static readonly string[] Preferred = { "HAIT-Student-5G-13", "HAIT-Student" };
        private static readonly Regex StudentSsid = new Regex(@"\AHAIT-Student(?:-(?:5G-)?[0-9]+)?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public string Ssid = "";
        public string Interface = "";
        public string Gateway = "";
        public IPAddress Address;

        public bool IsCampus(string prefix, string target = "")
        {
            return MatchPriority(Ssid, prefix) > 0 &&
                (target.Length == 0 || Ssid.Equals(target, StringComparison.OrdinalIgnoreCase));
        }

        public static int MatchPriority(string ssid, string prefix)
        {
            if (string.IsNullOrEmpty(ssid)) return 0;
            bool student = StudentSsid.IsMatch(ssid);
            if (string.IsNullOrWhiteSpace(prefix)) return student ? 1 : 0;
            bool preferred = DefaultPrefix.Equals(prefix, StringComparison.OrdinalIgnoreCase) ? student :
                StudentSsid.IsMatch(prefix) ? ssid.Equals(prefix, StringComparison.OrdinalIgnoreCase) :
                ssid.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            return preferred ? 2 : student ? 1 : 0;
        }

        public static string ExplicitTarget(string prefix)
        {
            return Preferred.FirstOrDefault(ssid => ssid != DefaultPrefix && ssid.Equals(prefix, StringComparison.OrdinalIgnoreCase)) ?? "";
        }

        public static bool IsSsid(string ssid)
        {
            return !string.IsNullOrWhiteSpace(ssid) && Encoding.UTF8.GetByteCount(ssid) <= 32 &&
                ssid.IndexOfAny(new[] { '"', '\\', '\r', '\n', '\0' }) < 0;
        }
    }

    internal sealed class WifiChoice
    {
        public string Ssid;
        public bool Open;
        public bool Saved;
        public bool Connected;
        public override string ToString()
        {
            return Ssid + (Connected ? "   ·   已连接" : Saved ? "   ·   已保存" : Open ? "   ·   开放" : "   ·   需要密码");
        }
    }

    internal static class NetInfo
    {
        private const string ConnectivityProbe = "http://connect.rom.miui.com/generate_204";
        private const string BackupProbe = "http://www.msftconnecttest.com/connecttest.txt";

        public static CampusWifi ReadWifi(string prefix, string target = "")
        {
            var adapters = new Dictionary<Guid, NetworkInterface>();
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                Guid id;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && Guid.TryParse(nic.Id, out id))
                    adapters[id] = nic;
            }
            if (adapters.Count == 0) return new CampusWifi();

            var links = new List<CampusWifi>();
            try
            {
                ReadConnectedProfiles(adapters, links);
            }
            catch (Exception ex)
            {
                // Windows 登录时网络服务可能仍在启动。保留原有查询作为后备。
                if (!(ex is System.Runtime.InteropServices.COMException || ex is UnauthorizedAccessException ||
                      ex is InvalidOperationException || ex is TypeLoadException)) throw;
            }
            if (links.Count == 0) ReadShellInterfaces(adapters, links);

            return links.OrderByDescending(wifi => wifi.IsCampus(prefix, target))
                .ThenByDescending(wifi => wifi.Ssid.Length > 0)
                .ThenByDescending(wifi => wifi.Address != null)
                .ThenByDescending(wifi => CampusWifi.MatchPriority(wifi.Ssid, prefix))
                .FirstOrDefault() ?? new CampusWifi();
        }

        // 只读已连接的 SSID，不需要扫描附近的 BSSID，也不要求这张网卡已能访问互联网。
        private static void ReadConnectedProfiles(Dictionary<Guid, NetworkInterface> adapters, List<CampusWifi> links)
        {
            foreach (var profile in Connectivity.NetworkInformation.GetConnectionProfiles())
            {
                // GetConnectionProfiles 也会枚举已保存但未连接的网络，不能按 ProfileName 认证。
                if (!profile.IsWlanConnectionProfile ||
                    profile.GetNetworkConnectivityLevel() == Connectivity.NetworkConnectivityLevel.None) continue;
                var network = profile.NetworkAdapter;
                NetworkInterface adapter;
                if (network == null || !adapters.TryGetValue(network.NetworkAdapterId, out adapter) ||
                    adapter.OperationalStatus != OperationalStatus.Up) continue;
                var details = profile.WlanConnectionProfileDetails;
                string ssid = details == null ? null : details.GetConnectedSsid();
                if (!string.IsNullOrEmpty(ssid)) links.Add(ReadLink(adapter, ssid));
            }
        }

        // 兼容旧系统，并为尚未关联 Wi-Fi 的网卡保留原有的选网功能。
        private static void ReadShellInterfaces(Dictionary<Guid, NetworkInterface> adapters, List<CampusWifi> links)
        {
            int exitCode;
            string output = Run("netsh", "wlan show interfaces", 3000, out exitCode);
            if (exitCode != 0) return;
            foreach (Match entry in Regex.Matches(output, @"(?im)^[ \t]*GUID[ \t]*:[ \t]*([0-9a-f-]+)[^\r\n]*(?<details>[\s\S]*?)(?=^[ \t]*GUID[ \t]*:|\z)"))
            {
                Guid id;
                NetworkInterface adapter;
                if (!Guid.TryParse(entry.Groups[1].Value, out id) || !adapters.TryGetValue(id, out adapter)) continue;
                string ssid = Regex.Match(entry.Groups["details"].Value, @"(?m)^[ \t]*SSID[ \t]*:[ \t]*([^\r\n]+)")
                    .Groups[1].Value.Trim();
                if (ssid.Length > 0 && adapter.OperationalStatus == OperationalStatus.Up)
                    links.Add(ReadLink(adapter, ssid));
                else if (ssid.Length == 0 && adapter.OperationalStatus == OperationalStatus.Down)
                    links.Add(new CampusWifi { Interface = adapter.Name });
            }
        }

        private static CampusWifi ReadLink(NetworkInterface adapter, string ssid)
        {
            var wifi = new CampusWifi { Interface = adapter.Name, Ssid = ssid };
            IPInterfaceProperties props = adapter.GetIPProperties();
            var gateway = props.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                && !g.Address.Equals(IPAddress.Any));
            if (gateway != null) wifi.Gateway = gateway.Address.ToString();
            var address = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork &&
                a.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred &&
                !a.Address.Equals(IPAddress.Any) && !a.Address.ToString().StartsWith("169.254.") && !IPAddress.IsLoopback(a.Address));
            if (address != null) wifi.Address = address.Address;
            return wifi;
        }

        public static bool Join(string target, CampusWifi wifi, Action<string> log, bool createOpenProfile = true)
        {
            if (!CampusWifi.IsSsid(target) || wifi.Interface.Length == 0) return false;
            string name = " name=\"" + target + "\"";
            string adapter = " interface=\"" + wifi.Interface + "\"";
            int code;
            Run("netsh", "wlan show profile" + name + adapter, 4000, out code);
            if (code != 0)
            {
                if (!createOpenProfile) return false;
                string xmlName = System.Security.SecurityElement.Escape(target);
                string profile = "<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">" +
                    "<name>" + xmlName + "</name><SSIDConfig><SSID><name>" + xmlName +
                    "</name></SSID></SSIDConfig><connectionType>ESS</connectionType><connectionMode>auto</connectionMode>" +
                    "<MSM><security><authEncryption><authentication>open</authentication><encryption>none</encryption>" +
                    "<useOneX>false</useOneX></authEncryption></security></MSM></WLANProfile>";
                string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml");
                try
                {
                    File.WriteAllText(path, profile, new UTF8Encoding(false));
                    Run("netsh", "wlan add profile filename=\"" + path + "\" user=current" + adapter, 5000, out code);
                    if (code != 0) return false;
                }
                finally { File.Delete(path); }
            }
            log("正在连接 Wi-Fi " + target + "（" + wifi.Interface + "）");
            Run("netsh", "wlan connect" + name + " ssid=\"" + target + "\"" + adapter, 5000, out code);
            return code == 0;
        }

        public static WifiChoice SelectJoinCandidate(IEnumerable<WifiChoice> choices, string prefix, ISet<string> attempted)
        {
            bool useDefault = CampusWifi.DefaultPrefix.Equals(prefix, StringComparison.OrdinalIgnoreCase);
            return choices.Where(wifi => (wifi.Open || wifi.Saved) && !attempted.Contains(wifi.Ssid) &&
                    CampusWifi.MatchPriority(wifi.Ssid, prefix) > 0)
                .OrderByDescending(wifi => !useDefault && wifi.Ssid.Equals(prefix, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(wifi => CampusWifi.MatchPriority(wifi.Ssid, prefix))
                .ThenByDescending(wifi => wifi.Ssid.Equals(CampusWifi.Preferred[0], StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault();
        }

        public static WifiChoice[] ListWifi(CampusWifi current)
        {
            string adapter = current == null || current.Interface.Length == 0 ? "" : " interface=\"" + current.Interface + "\"";
            string output = Run("netsh", "wlan show networks" + adapter, 4000);
            string profileOutput = Run("netsh", "wlan show profiles" + adapter, 3500);
            var profiles = new HashSet<string>(Regex.Matches(profileOutput, @"(?m)^[ \t]*[^:\r\n]+[ \t]+:[ \t]*([^\r\n]+)")
                .Cast<Match>().Select(match => match.Groups[1].Value.Trim()), StringComparer.OrdinalIgnoreCase);
            var result = new List<WifiChoice>();
            foreach (Match item in Regex.Matches(output,
                @"(?im)^[ \t]*SSID[ \t]+\d+[ \t]*:[ \t]*([^\r\n]+)(?<details>[\s\S]*?)(?=^[ \t]*SSID[ \t]+\d+[ \t]*:|\z)"))
            {
                string ssid = item.Groups[1].Value.Trim();
                if (!CampusWifi.IsSsid(ssid) || result.Any(network => network.Ssid.Equals(ssid, StringComparison.OrdinalIgnoreCase))) continue;
                bool open = Regex.IsMatch(item.Groups["details"].Value,
                    @"(?im)^[ \t]*(?:Authentication|身份验证|身份驗證|验证)[ \t]*:[ \t]*(?:Open|开放|開放|开放式|開放式)[ \t]*\r?$");
                result.Add(new WifiChoice { Ssid = ssid, Open = open,
                    Saved = profiles.Contains(ssid), Connected = current != null && ssid == current.Ssid });
            }
            if (current != null && CampusWifi.IsSsid(current.Ssid) && !result.Any(wifi => wifi.Connected))
                result.Add(new WifiChoice { Ssid = current.Ssid, Connected = true, Saved = profiles.Contains(current.Ssid) });
            return result.OrderByDescending(wifi => wifi.Connected)
                .ThenByDescending(wifi => CampusWifi.MatchPriority(wifi.Ssid, CampusWifi.DefaultPrefix))
                .ThenBy(wifi => wifi.Ssid, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static void Bind(HttpWebRequest request, IPAddress address)
        {
            request.Proxy = null;
            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            request.KeepAlive = false;
            request.ConnectionGroupName = address.ToString();
            request.ServicePoint.BindIPEndPointDelegate = delegate(ServicePoint service, IPEndPoint remote, int attempt)
            {
                if (attempt > 0) throw new SocketException((int)SocketError.AddressNotAvailable);
                return new IPEndPoint(address, 0);
            };
        }

        public static bool Probe(IPAddress address)
        {
            if (address == null) return false;
            string first, second;
            if (ProbeEndpoint(address, false, out first)) return true;
            bool connected = ProbeEndpoint(address, true, out second);
            Logger.Info("联网复查：主检测 " + first + "，备用检测 " + second);
            return connected;
        }

        // 不跟随门户重定向，避免把拦截页的 HTTP 200 当成外网畅通。
        internal static bool MatchesProbe(bool backup, int status, Stream body)
        {
            if (!backup) return status == 204;
            if (status != 200 || body == null) return false;
            const string expected = "Microsoft Connect Test";
            foreach (char ch in expected)
                if (body.ReadByte() != ch) return false;
            return body.ReadByte() == -1;
        }

        private static bool ProbeEndpoint(IPAddress address, bool backup, out string detail)
        {
            var elapsed = Stopwatch.StartNew();
            detail = "失败";
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(backup ? BackupProbe : ConnectivityProbe);
                Bind(request, address);
                request.AllowAutoRedirect = false;
                request.Timeout = 1500;
                request.ReadWriteTimeout = 1500;
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    bool ok = MatchesProbe(backup, status, response.GetResponseStream());
                    detail = "HTTP " + status + (ok ? " 通过" : " 未通过");
                    return ok;
                }
            }
            catch (WebException ex)
            {
                var http = ex.Response as HttpWebResponse;
                detail = http == null ? ex.Status.ToString() : "HTTP " + (int)http.StatusCode;
                if (ex.Response != null) ex.Response.Close();
                return false;
            }
            catch (SocketException ex) { detail = ex.SocketErrorCode.ToString(); return false; }
            catch (IOException) { detail = "读取失败"; return false; }
            finally { detail += "（" + elapsed.ElapsedMilliseconds + " ms）"; }
        }

        public static bool RenewDhcp(CampusWifi wifi)
        {
            if (wifi.Interface.Length == 0) return false;
            int code;
            Run("ipconfig", "/renew \"" + wifi.Interface + "\"", 12000, out code);
            return code == 0;
        }

        private static string Run(string file, string args, int timeout)
        {
            int code;
            return Run(file, args, timeout, out code);
        }

        private static string Run(string file, string args, int timeout, out int code)
        {
            code = -1;
            try
            {
                var settings = new ProcessStartInfo(file, args);
                settings.UseShellExecute = false;
                settings.CreateNoWindow = true;
                settings.RedirectStandardOutput = true;
                settings.StandardOutputEncoding = Encoding.GetEncoding(
                    System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                using (Process process = Process.Start(settings))
                {
                    var output = process.StandardOutput.ReadToEndAsync();
                    if (!process.WaitForExit(timeout))
                    {
                        process.Kill();
                        return "";
                    }
                    code = process.ExitCode;
                    return output.GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(file + "：" + ex.GetType().Name);
                return "";
            }
        }
    }
}
