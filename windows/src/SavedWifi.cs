using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;

namespace HaitNet
{
    // 仅使用已有的学生网配置，不扫描附近的网络，不查询 BSSID，不请求明文密钥。
    internal sealed class SavedWifi : IDisposable
    {
        private IntPtr _handle;
        private Guid _id;
        private readonly string _ssid;

        private SavedWifi(Guid id, string ssid) { _id = id; _ssid = ssid; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InterfaceInfo
        {
            public Guid Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            public int State;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Connection
        {
            public int Mode;
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid, BssidList;
            public int BssType;
            public uint Flags;
        }

        [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr pointer);
        [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr interfaces);
        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint WlanGetProfile(IntPtr handle, ref Guid id, string profile, IntPtr reserved,
            out IntPtr xml, ref uint flags, out uint access);
        [DllImport("wlanapi.dll")] private static extern uint WlanDisconnect(IntPtr handle, ref Guid id, IntPtr reserved);
        [DllImport("wlanapi.dll")] private static extern uint WlanConnect(IntPtr handle, ref Guid id, ref Connection parameters, IntPtr reserved);

        public static SavedWifi Open(CampusWifi wifi)
        {
            if (wifi.InterfaceId == Guid.Empty || !wifi.IsCampus(CampusWifi.DefaultPrefix) ||
                !CampusWifi.IsSsid(wifi.Ssid)) return null;
            var saved = new SavedWifi(wifi.InterfaceId, wifi.Ssid);
            uint negotiated;
            if (WlanOpenHandle(2, IntPtr.Zero, out negotiated, out saved._handle) != 0) return null;
            bool ready = false;
            try
            {
                ready = saved.State() == 1 && saved.CheckProfile();
                return ready ? saved : null;
            }
            finally { if (!ready) saved.Dispose(); }
        }

        // WLAN_INTERFACE_STATE 1 = connected，4 = disconnected。未知状态不发起连接。
        public int State()
        {
            IntPtr list;
            if (WlanEnumInterfaces(_handle, IntPtr.Zero, out list) != 0) return -1;
            try
            {
                int count = Marshal.ReadInt32(list);
                int size = Marshal.SizeOf(typeof(InterfaceInfo));
                for (int i = 0; i < count; i++)
                {
                    var item = (InterfaceInfo)Marshal.PtrToStructure(IntPtr.Add(list, 8 + i * size), typeof(InterfaceInfo));
                    if (item.Id == _id) return item.State;
                }
                return -1;
            }
            finally { WlanFreeMemory(list); }
        }

        private bool CheckProfile()
        {
            IntPtr xml;
            uint flags = 0, access;
            if (WlanGetProfile(_handle, ref _id, _ssid, IntPtr.Zero, out xml, ref flags, out access) != 0) return false;
            try
            {
                // 对所有用户共享的配置，要求 WLAN_EXECUTE_ACCESS。用户专有配置不返回该掩码。
                const uint userProfile = 2, execute = 0x20021;
                if ((flags & userProfile) == 0 && (access & execute) != execute) return false;
                return MatchesProfile(Marshal.PtrToStringUni(xml), _ssid);
            }
            finally { WlanFreeMemory(xml); }
        }

        internal static bool MatchesProfile(string xml, string ssid)
        {
            var doc = new XmlDocument { XmlResolver = null };
            try { doc.LoadXml(xml); }
            catch (XmlException) { return false; }
            var ids = doc.SelectNodes("/*[local-name()='WLANProfile']/*[local-name()='SSIDConfig']/*[local-name()='SSID']");
            if (ids.Count != 1) return false;
            var name = ids[0].SelectSingleNode("*[local-name()='name']");
            var hex = ids[0].SelectSingleNode("*[local-name()='hex']");
            if (name != null && name.InnerText != ssid) return false;
            string expected = BitConverter.ToString(Encoding.UTF8.GetBytes(ssid)).Replace("-", "");
            return hex == null ? name != null : expected.Equals(hex.InnerText, StringComparison.OrdinalIgnoreCase);
        }

        public bool Disconnect()
        {
            return WlanDisconnect(_handle, ref _id, IntPtr.Zero) == 0;
        }

        public bool Connect()
        {
            // wlan_connection_mode_profile + dot11_BSS_type_infrastructure。返回值仅代表请求是否受理。
            var parameters = new Connection { Mode = 0, Profile = _ssid, BssType = 1 };
            return WlanConnect(_handle, ref _id, ref parameters, IntPtr.Zero) == 0;
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero) WlanCloseHandle(_handle, IntPtr.Zero);
            _handle = IntPtr.Zero;
        }
    }
}
