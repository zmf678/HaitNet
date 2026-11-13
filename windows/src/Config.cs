using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace HaitNet
{
    internal sealed class Account
    {
        public string Username { get; set; }
        public string Password { get; set; }
        public int Operator { get; set; }
        public override string ToString() { return Username + " · " + Config.OperatorName(Operator); }
    }

    internal sealed class Config
    {
        public readonly List<Account> Accounts = new List<Account>();
        public int Selected = -1;
        public Account Active { get { return Selected >= 0 && Selected < Accounts.Count ? Accounts[Selected] : null; } }
        public string SsidPrefix = CampusWifi.DefaultPrefix;
        public string Target = "";
        public readonly List<string> Prefixes = new List<string>();
        public bool AutoLogin = true;
        public bool AutoStart;
        public int IntervalSec = 30;
        private bool _accountsUnreadable;

        private static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HaitNet");
        private static readonly string FilePath = Path.Combine(Dir, "config.ini");

        public static Config Load()
        {
            Config c = new Config();
            Account legacy = new Account { Operator = 1 };
            bool hasAccounts = false;
            try
            {
                if (!File.Exists(FilePath)) return c;
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int equals = raw.IndexOf('=');
                    if (equals <= 0) continue;
                    string val = raw.Substring(equals + 1).Trim();
                    switch (raw.Substring(0, equals).Trim())
                    {
                        case "username": legacy.Username = val; break;
                        case "password": legacy.Password = val; break;
                        case "operator": legacy.Operator = ParseInt(val, 1); break;
                        case "accounts":
                            hasAccounts = true;
                            c._accountsUnreadable = true;
                            c.Accounts.AddRange(new JavaScriptSerializer().Deserialize<List<Account>>(Unprotect(val)));
                            c._accountsUnreadable = false;
                            break;
                        case "selected": c.Selected = ParseInt(val, -1); break;
                        case "target": c.Target = val; break;
                        case "wifi_prefixes":
                            c.Prefixes.AddRange(new JavaScriptSerializer().Deserialize<List<string>>(val));
                            break;
                        case "ssid": if (val.Length > 0) c.SsidPrefix = val; break;
                        case "autologin": c.AutoLogin = val == "1"; break;
                        case "autostart": c.AutoStart = val == "1"; break;
                        case "interval": c.IntervalSec = ParseInt(val, 30); break;
                    }
                }
                if (!hasAccounts && !string.IsNullOrEmpty(legacy.Username))
                {
                    legacy.Password = string.IsNullOrEmpty(legacy.Password) ? "" : Unprotect(legacy.Password);
                    c.Accounts.Add(legacy);
                }
            }
            catch (Exception ex)
            {
                if (!hasAccounts && !string.IsNullOrEmpty(legacy.Password)) c._accountsUnreadable = true;
                Logger.Warn("读取配置失败：" + ex.GetType().Name);
            }
            if (c.Active == null && c.Accounts.Count > 0) c.Selected = 0;
            if (c.Prefixes.Count == 0 && Array.IndexOf(CampusWifi.Preferred, c.Target) >= 0)
            {
                c.AddPrefix(c.SsidPrefix);
                c.SsidPrefix = c.Target;
            }
            c.AddPrefix(c.SsidPrefix);
            c.Target = CampusWifi.ExplicitTarget(c.SsidPrefix);
            return c;
        }

        public void Save()
        {
            if (_accountsUnreadable) throw new InvalidOperationException("无法解密原账号配置");
            Directory.CreateDirectory(Dir);
            string contents = "# 河南工学院校园网助手配置\n" +
                "accounts=" + Protect(new JavaScriptSerializer().Serialize(Accounts)) + "\n" +
                "selected=" + Selected + "\n" +
                "target=" + Target + "\n" +
                "ssid=" + SsidPrefix + "\n" +
                "wifi_prefixes=" + new JavaScriptSerializer().Serialize(Prefixes) + "\n" +
                "autologin=" + (AutoLogin ? "1" : "0") + "\n" +
                "autostart=" + (AutoStart ? "1" : "0") + "\n" +
                "interval=" + IntervalSec + "\n";
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, contents, Encoding.UTF8);
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
            else File.Move(temp, FilePath);
        }

        public void AddPrefix(string value)
        {
            if (!string.IsNullOrWhiteSpace(value) && !Prefixes.Exists(p => string.Equals(p, value, StringComparison.OrdinalIgnoreCase)))
                Prefixes.Add(value);
        }

        public static string OperatorName(int op)
        {
            switch (op)
            {
                case 1: return "中国移动";
                case 2: return "中国联通";
                case 3: return "中国电信";
                default: return "本地账号";
            }
        }

        private static int ParseInt(string s, int def)
        {
            int v;
            return int.TryParse(s, out v) ? v : def;
        }

        private static string Protect(string plain)
        {
            return Convert.ToBase64String(ProtectedData.Protect(
                Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));
        }

        private static string Unprotect(string value)
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(
                Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser));
        }
    }
}
