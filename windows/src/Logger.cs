using System;
using System.IO;
using System.Text;

namespace HaitNet
{
    internal static class Logger
    {
        public static event Action<string> OnLine;

        private static readonly object Sync = new object();

        internal static string Dir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "HaitNet", "logs");
            }
        }

        public static void Info(string msg) { Write("信息", msg); }
        public static void Warn(string msg) { Write("警告", msg); }
        public static void Error(string msg) { Write("错误", msg); }

        public static void Detail(string msg) { Write("详情", msg, true); }

        public static void Summary(string message, bool authenticated, bool recovered)
        {
            Write(authenticated ? (recovered ? "认证并恢复" : "认证") : "恢复", message);
        }

        private static void Write(string level, string msg, bool detail = false)
        {
            DateTime now = DateTime.Now;
            string line = string.Format("[{0:HH:mm:ss}] [{1}] {2}", now, level, msg.Replace('\r', ' ').Replace('\n', ' '));
            lock (Sync)
            {
                try
                {
                    string dir = detail ? Path.Combine(Dir, "details") : Dir;
                    Directory.CreateDirectory(dir);
                    string file = Path.Combine(dir, now.ToString("yyyy-MM-dd") + ".log");
                    File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8);
                }
                catch
                {
                    // 日志失败不影响主流程
                }
            }
            if (detail) return;
            Action<string> handler = OnLine;
            if (handler != null) handler(line);
        }
    }
}
