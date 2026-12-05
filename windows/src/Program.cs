using System;
using System.Threading;
using System.Windows.Forms;

namespace HaitNet
{
    internal static class Program
    {
        internal const string StartupArgument = "--startup";

        [STAThread]
        private static void Main(string[] args)
        {
            bool startup = Array.IndexOf(args, StartupArgument) >= 0;
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "HaitNet_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    if (!startup)
                        MessageBox.Show("校园网助手已经在运行了。", "河南工学院校园网助手",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Config config = Config.Load();
                if (startup && !config.AutoStart) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(config, startup));
            }
        }
    }
}
