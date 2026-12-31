using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace HaitNet
{
    internal enum GatewayState { Unknown, NoAddress, Missing, Unreachable, Resolving, Resolved }

    internal static partial class NetInfo
    {
        // MIB_IPNET_ROW2 只使用 IPv4 地址、接口索引和状态。其余字段由系统填写。
        // https://learn.microsoft.com/windows/win32/api/netioapi/ns-netioapi-mib_ipnet_row2
        [StructLayout(LayoutKind.Explicit, Size = 88)]
        private struct Neighbor
        {
            [FieldOffset(0)] public ushort Family;
            [FieldOffset(4)] public uint Address;
            [FieldOffset(28)] public uint Index;
            [FieldOffset(76)] public int State;
            [FieldOffset(80)] public byte Flags;
        }

        [DllImport("iphlpapi.dll")]
        private static extern uint GetIpNetEntry2(ref Neighbor row);

        public static GatewayState Gateway(CampusWifi wifi)
        {
            if (wifi.Address == null) return GatewayState.NoAddress;
            if (wifi.Gateway.Length == 0) return GatewayState.Missing;
            IPAddress gateway;
            if (wifi.InterfaceIndex <= 0 || !IPAddress.TryParse(wifi.Gateway, out gateway) ||
                gateway.AddressFamily != AddressFamily.InterNetwork) return GatewayState.Unknown;
            var row = new Neighbor {
                Family = (ushort)AddressFamily.InterNetwork, Index = (uint)wifi.InterfaceIndex,
                Address = BitConverter.ToUInt32(gateway.GetAddressBytes(), 0)
            };
            try
            {
                if (GetIpNetEntry2(ref row) != 0) return GatewayState.Unknown;
                if (row.State == 0 || (row.Flags & 2) != 0) return GatewayState.Unreachable;
                if (row.State == 1) return GatewayState.Resolving;
                if (row.State >= 2 && row.State <= 6) return GatewayState.Resolved;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return GatewayState.Unknown;
        }

        public static string DescribeGateway(GatewayState state)
        {
            switch (state)
            {
                case GatewayState.NoAddress: return "尚无可用 IPv4";
                case GatewayState.Missing: return "缺少 IPv4 默认网关";
                case GatewayState.Unreachable: return "网关不可达";
                case GatewayState.Resolving: return "正在解析网关地址";
                case GatewayState.Resolved: return "已有网关地址记录";
                default: return "网关状态未知";
            }
        }

        public static bool SameLink(CampusWifi first, CampusWifi second)
        {
            return first.InterfaceId == second.InterfaceId && first.InterfaceIndex == second.InterfaceIndex && first.Interface == second.Interface &&
                first.Ssid == second.Ssid && Equals(first.Address, second.Address) && first.Gateway == second.Gateway;
        }

        public static bool Reconnect(CampusWifi original, string prefix, Func<CampusWifi, bool> allow = null)
        {
            if (original.InterfaceIndex <= 0 || !SafeInterface(original.Interface) ||
                !CampusWifi.IsSsid(original.Ssid) || !original.IsCampus(CampusWifi.DefaultPrefix)) return false;
            using (var saved = SavedWifi.Open(original))
            {
                if (saved == null) return false;
                var latest = ReadWifi(prefix, original.Ssid);
                if (!SameLink(original, latest) || (allow != null && !allow(latest))) return false;
                // 操作过程中关闭窗口，也要先向系统交回原配置，避免进程恰好在断开后退出。
                var worker = Thread.CurrentThread;
                bool background = worker.IsBackground;
                try
                {
                    worker.IsBackground = false;
                    if (!saved.Disconnect()) return false;
                    for (int i = 0; i < 30; i++)
                    {
                        Thread.Sleep(100);
                        int state = saved.State();
                        if (state == 4) return saved.Connect();
                        if (state != 1 && state != 3) return false; // 已切网或接口消失。
                    }
                    return false;
                }
                finally { worker.IsBackground = background; }
            }
        }
    }

    internal enum RecoveryAction { Wait, Renew, Reconnect }

    // 只有连接工作线程访问此状态。保留跨网络的冷却时间，切网时丢弃故障采样。
    internal sealed class NetworkRecovery
    {
        private CampusWifi _failed;
        private Account _account;
        private int _count;
        private DateTime _lastFailure;
        private DateTime _nextRenew;
        private DateTime _nextReconnect;
        private bool _afterRenew;
        private bool _waitForInternet;

        public static bool Fault(GatewayState state)
        {
            return state == GatewayState.Missing || state == GatewayState.NoAddress || state == GatewayState.Unreachable;
        }

        public void Reset()
        {
            _failed = null;
            _account = null;
            _count = 0;
            _afterRenew = false;
        }

        public void VerifiedOnline()
        {
            Reset();
            _waitForInternet = false;
        }

        public RecoveryAction Observe(CampusWifi wifi, Account account, GatewayState state, DateTime now)
        {
            if (!Fault(state) || account == null || wifi.InterfaceIndex <= 0 || !wifi.DhcpEnabled ||
                !wifi.IsCampus(CampusWifi.DefaultPrefix) || wifi.WindowsInternet == true)
            {
                Reset();
                return RecoveryAction.Wait;
            }
            if (_failed == null || _account != account || !NetInfo.SameLink(_failed, wifi) ||
                now < _lastFailure || (now - _lastFailure).TotalSeconds > 45 ||
                (_afterRenew && (state != GatewayState.Unreachable || wifi.WindowsInternet != false))) Reset();
            _failed = wifi;
            _account = account;
            _lastFailure = now;
            _count++;
            if (_afterRenew && _count >= 2 && !_waitForInternet && now >= _nextReconnect)
                return RecoveryAction.Reconnect;
            return _count >= 3 && now >= _nextRenew ? RecoveryAction.Renew : RecoveryAction.Wait;
        }

        public void RecordRenewal(DateTime now, CampusWifi wifi = null, Account account = null)
        {
            Reset();
            _nextRenew = now.AddMinutes(5);
            if (wifi == null || account == null || wifi.WindowsInternet != false || _waitForInternet ||
                wifi.Address == null || wifi.Gateway.Length == 0 || now < _nextReconnect) return;
            _failed = wifi;
            _account = account;
            _lastFailure = now;
            _afterRenew = true;
        }

        public void RecordReconnect(DateTime now)
        {
            Reset();
            _nextReconnect = now.AddMinutes(15);
            _waitForInternet = true;
        }
    }
}
