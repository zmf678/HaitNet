using System;
using System.IO;
using System.Text;

namespace HaitNet
{
    internal static class Logger
    {
        public static event Action<string> OnLine;

        private static readonly object Sync = new object();

        private static string Dir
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

        private static void Write(string level, string msg)
        {
            string line = string.Format("[{0:HH:mm:ss}] [{1}] {2}", DateTime.Now, level, msg);
            lock (Sync)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    string file = Path.Combine(Dir, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
                    File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8);
                }
                catch
                {
                    // 日志失败不影响主流程
                }
            }
            Action<string> handler = OnLine;
            if (handler != null) handler(line);
        }
    }
}
