using System;
using System.Net;
using System.Text;

namespace HaitNet
{
    // 仅使用内存中的配置和模拟时钟，不会调用网卡、认证服务器或用户配置。
    internal static class RecoveryChecks
    {
        private static readonly DateTime Start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly Account User = new Account();
        private static readonly Guid Card = Guid.NewGuid();
        private static int _checks;

        private static CampusWifi Student()
        {
            return new CampusWifi {
                Interface = "Test Wi-Fi", InterfaceId = Card, InterfaceIndex = 16,
                Address = IPAddress.Parse("192.0.2.2"), Gateway = "192.0.2.1", Ssid = "HAIT-Student-5G-13",
                DhcpEnabled = true, WindowsInternet = false
            };
        }

        private static void Check(bool ok, string title)
        {
            if (!ok) throw new Exception(title);
            _checks++;
        }

        private static void RejectChange(string title, Action<CampusWifi> change)
        {
            var policy = new NetworkRecovery();
            policy.RecordRenewal(Start, Student(), User);
            policy.Observe(Student(), User, GatewayState.Unreachable, Start.AddSeconds(4));
            var changed = Student();
            change(changed);
            Check(policy.Observe(changed, User, GatewayState.Unreachable, Start.AddSeconds(8)) ==
                RecoveryAction.Wait, title);
        }

        private static RecoveryAction AfterRenewal(NetworkRecovery policy, DateTime when)
        {
            policy.RecordRenewal(when, Student(), User);
            Check(policy.Observe(Student(), User, GatewayState.Unreachable, when.AddSeconds(4)) ==
                RecoveryAction.Wait, "first post-renewal failure");
            return policy.Observe(Student(), User, GatewayState.Unreachable, when.AddSeconds(8));
        }

        public static void Main()
        {
            var policy = new NetworkRecovery();
            for (int i = 0; i < 3; i++)
                Check(policy.Observe(Student(), User, GatewayState.Unreachable, Start.AddSeconds(i * 5)) ==
                    (i == 2 ? RecoveryAction.Renew : RecoveryAction.Wait), "initial samples");
            Check(AfterRenewal(policy, Start.AddSeconds(12)) == RecoveryAction.Reconnect, "two fresh failures");
            policy.RecordReconnect(Start.AddSeconds(20));
            policy.Reset();
            Check(AfterRenewal(policy, Start.AddMinutes(20)) == RecoveryAction.Wait, "one per outage");
            policy.RecordReconnect(Start.AddMinutes(21));
            policy.VerifiedOnline();
            Check(AfterRenewal(policy, Start.AddMinutes(35)) == RecoveryAction.Wait, "15-minute cooldown");
            Check(AfterRenewal(policy, Start.AddMinutes(41)) == RecoveryAction.Reconnect, "new outage");

            RejectChange("campus change", w => w.Ssid = "HAIT-Student-2");
            RejectChange("hotspot", w => w.Ssid = "Phone");
            RejectChange("recycled adapter name", w => w.InterfaceId = Guid.NewGuid());
            RejectChange("index", w => w.InterfaceIndex++);
            RejectChange("address", w => w.Address = IPAddress.Parse("192.0.2.3"));
            RejectChange("new gateway", w => w.Gateway = "192.0.2.254");
            RejectChange("static IP", w => w.DhcpEnabled = false);
            RejectChange("online", w => w.WindowsInternet = true);
            RejectChange("unknown status", w => w.WindowsInternet = null);

            foreach (GatewayState state in Enum.GetValues(typeof(GatewayState)))
            {
                if (state == GatewayState.Unreachable) continue;
                policy = new NetworkRecovery();
                policy.RecordRenewal(Start, Student(), User);
                policy.Observe(Student(), User, state, Start.AddSeconds(4));
                Check(policy.Observe(Student(), User, GatewayState.Unreachable, Start.AddSeconds(8)) ==
                    RecoveryAction.Wait, "streak interrupted by " + state);
            }
            policy = new NetworkRecovery();
            policy.RecordRenewal(Start, Student(), User);
            policy.Observe(Student(), User, GatewayState.Unreachable, Start.AddSeconds(4));
            Check(policy.Observe(Student(), new Account(), GatewayState.Unreachable, Start.AddSeconds(8)) ==
                RecoveryAction.Wait, "account changed");
            policy.RecordRenewal(Start, Student(), User);
            policy.Observe(Student(), User, GatewayState.Unreachable, Start.AddSeconds(4));
            Check(policy.Observe(Student(), User, GatewayState.Unreachable, Start.AddSeconds(51)) ==
                RecoveryAction.Wait, "expired sample");

            string ssid = Student().Ssid;
            string hex = BitConverter.ToString(Encoding.UTF8.GetBytes(ssid)).Replace("-", "");
            string profile = "<WLANProfile xmlns='urn:test'><SSIDConfig><SSID><hex>" + hex +
                "</hex><name>" + ssid + "</name></SSID></SSIDConfig></WLANProfile>";
            Check(SavedWifi.MatchesProfile(profile, ssid), "exact stored profile");
            Check(!SavedWifi.MatchesProfile(profile.Replace(hex, "00"), ssid), "conflicting hex");
            Check(!SavedWifi.MatchesProfile(profile.Replace(ssid, "Phone"), ssid), "conflicting name");
            Check(!SavedWifi.MatchesProfile(profile.Replace("</SSID>", "</SSID><SSID/>"), ssid), "multiple targets");
            Check(!SavedWifi.MatchesProfile("<invalid", ssid), "invalid profile");
            Console.WriteLine("Passed {0} offline recovery checks.", _checks);
        }
    }
}
