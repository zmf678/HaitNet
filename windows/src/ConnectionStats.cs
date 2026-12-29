using System;
using System.IO;

namespace HaitNet
{
    // 每日数字从当天摘要还原。在线计时只覆盖本次运行中实际观察到的会话。
    internal sealed class ConnectionStats
    {
        private DateTime _day;
        private string _session = "";
        private bool _hadOutage;
        private DateTime? _since;
        public int Authentications { get; private set; }
        public int Recoveries { get; private set; }

        public ConnectionStats(DateTime now)
        {
            _day = now.Date;
            string file = Path.Combine(Logger.Dir, now.ToString("yyyy-MM-dd") + ".log");
            try
            {
                if (!File.Exists(file)) return;
                foreach (string line in File.ReadLines(file))
                {
                    if (line.Length <= 11 || line[0] != '[' || line[9] != ']') continue;
                    string entry = line.Substring(11);
                    bool both = entry.StartsWith("[认证并恢复] ", StringComparison.Ordinal);
                    if (both || entry.StartsWith("[认证] ", StringComparison.Ordinal) ||
                        entry == "[信息] 校园网认证成功" || entry.StartsWith("[信息] 校园网认证成功 · ", StringComparison.Ordinal))
                        Authentications++;
                    if (both || entry.StartsWith("[恢复] ", StringComparison.Ordinal)) Recoveries++;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void RefreshDay(DateTime now)
        {
            if (_day == now.Date) return;
            _day = now.Date;
            Authentications = Recoveries = 0;
        }

        public bool Observe(string session, bool lost, bool online, bool authenticated, DateTime now)
        {
            RefreshDay(now);
            if (authenticated) Authentications++;
            if (session != _session)
            {
                _since = null;
                _hadOutage = false;
                _session = session;
            }
            if (lost && _since.HasValue)
            {
                _hadOutage = true;
                _since = null;
            }
            if (!online || session.Length == 0) return false;
            if (!_since.HasValue) _since = now;
            if (!_hadOutage) return false;
            _hadOutage = false;
            Recoveries++;
            return true;
        }

        public string Duration(DateTime now)
        {
            if (!_since.HasValue) return "—";
            TimeSpan elapsed = now - _since.Value;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            return string.Format("{0:00}:{1:00}:{2:00}", (int)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds);
        }
    }
}
