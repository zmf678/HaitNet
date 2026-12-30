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
            return first.InterfaceIndex == second.InterfaceIndex && first.Interface == second.Interface &&
                first.Ssid == second.Ssid && Equals(first.Address, second.Address) && first.Gateway == second.Gateway;
        }

        // 仅从用户确认的手动操作调用。先核对权限和已有配置，不能重连时交给系统界面。
        public static bool Reconnect(CampusWifi original, string prefix)
        {
            if (original.InterfaceIndex <= 0 || !SafeInterface(original.Interface) || !CampusWifi.IsSsid(original.Ssid) ||
                !original.IsCampus(CampusWifi.DefaultPrefix)) return false;
            int code;
            string adapter = " interface=\"" + original.Interface + "\"";
            string name = " name=\"" + original.Ssid + "\"";
            Run("netsh", "wlan show interfaces", 3000, out code);
            if (code != 0) return false;
            Run("netsh", "wlan show profile" + name + adapter, 3000, out code);
            if (code != 0 || !SameLink(original, ReadWifi(prefix, original.Ssid))) return false;
            Run("netsh", "wlan disconnect" + adapter, 4000, out code);
            if (code != 0) return false;
            Thread.Sleep(700);
            var current = ReadWifi(prefix, original.Ssid);
            if (current.Ssid.Length != 0) return current.Ssid == original.Ssid && current.Interface == original.Interface;
            if (current.Interface != original.Interface) return false;
            Run("netsh", "wlan connect" + name + " ssid=\"" + original.Ssid + "\"" + adapter, 5000, out code);
            return code == 0;
        }
    }

    // 只有连接工作线程访问此状态。账号、网卡、SSID、IPv4 或网关变化后重新采样。
    internal sealed class NetworkRecovery
    {
        private CampusWifi _failed;
        private Account _account;
        private int _count;
        private DateTime _lastFailure;
        private DateTime _nextRenew;

        public static bool Fault(GatewayState state)
        {
            return state == GatewayState.Missing || state == GatewayState.NoAddress || state == GatewayState.Unreachable;
        }

        public void Reset()
        {
            _failed = null;
            _account = null;
            _count = 0;
        }

        public bool Observe(CampusWifi wifi, Account account, GatewayState state, DateTime now)
        {
            if (!Fault(state) || account == null || wifi.InterfaceIndex <= 0 || !wifi.DhcpEnabled ||
                !wifi.IsCampus(CampusWifi.DefaultPrefix) || wifi.WindowsInternet == true)
            {
                Reset();
                return false;
            }
            if (_failed == null || _account != account || !NetInfo.SameLink(_failed, wifi) ||
                (now - _lastFailure).TotalSeconds > 45) Reset();
            _failed = wifi;
            _account = account;
            _lastFailure = now;
            return ++_count >= 3 && now >= _nextRenew;
        }

        public void RecordRenewal(DateTime now)
        {
            Reset();
            _nextRenew = now.AddMinutes(5);
        }
    }
}
