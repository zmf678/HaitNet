using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HaitNet
{
    internal sealed class MainForm : Form
    {
        private readonly Config _config;
        private ComboBox _accounts;
        private ComboBox _prefixes;
        private int _editingIndex = -1;
        private bool _loadingPrefixes;
        private RoundButton _showPassword;
        private Label _lblIp;
        private Label _lblLast;
        private Label _lblAuthCount, _lblRecoveries, _lblUptime;
        private readonly ConnectionStats _stats = new ConnectionStats(DateTime.Now);
        private string _lastNotice = "";
        private DateTime _lastNoticeAt;
        private string _pendingSession = "";
        private DateTime _pendingUntil;
        private string _conflictSession = "";
        private DateTime _conflictSince;
        private ToggleSwitch _startup;
        private RoundButton _delete;
        private bool _loadingAccounts;
        private string _blockedSession = "";
        private string _onlineSession = "";
        private string _unconfirmedSession = "";
        private int _retrySeconds;

        private RoundTextBox _txtPass;
        private Segment _segOp;
        private ToggleSwitch _swAuto;
        private Label _lblStatus;
        private Label _lblSub;
        private StatusDot _dot;
        private TextBox _txtLog;
        private RoundButton _btnLogin;
        private RoundButton _btnSave;
        private RoundButton _btnStop;
        private RoundButton _btnWeb;
        private RoundButton _btnFix;
        private RoundButton _btnDiag;
        private RoundButton _btnWifi;
        private System.Windows.Forms.Timer _timer;

        private volatile bool _busy;
        private readonly NetworkRecovery _recovery = new NetworkRecovery();
        private CancellationTokenSource _background;
        private bool _manualQueued, _queuedRepair, _queuedReconnect;
        private RoundButton _btnReconnect;
        private string _queuedSsid = "";
        private bool _joiningWifi;
        private DateTime _lastLogin = DateTime.MinValue;
        private DateTime _nextCheck = DateTime.MinValue;
        private DateTime _nextWifiJoin = DateTime.MinValue;
        private HashSet<string> _autoJoinAttempts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);


        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "HaitNet";

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 0x2;

        public MainForm(Config config, bool startup)
        {
            _config = config;
            Text = AppName;
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(936, 665);
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Ui.Surface;
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { Icon = SystemIcons.Shield; }
            DoubleBuffered = true;

            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(936, area.Width), Math.Min(665, area.Height));
            BuildUi();
            LoadConfigToUi();
            Logger.OnLine += AppendLog;
            ApplyAutoStart(_config.AutoStart);
            if (startup) WindowState = FormWindowState.Minimized;

            Logger.Info(startup ? "已随 Windows 登录启动，正在检查校园网 Wi-Fi" : "程序已启动，正在检查校园网 Wi-Fi");
            StartTimer();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyWindowRegion();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyWindowRegion();
        }

        private void ApplyWindowRegion()
        {
            try
            {
                if (Width <= 0 || Height <= 0) return;
                using (GraphicsPath p = Ui.RoundRect(new Rectangle(0, 0, Width, Height), 14))
                {
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------ UI

        private void BuildUi()
        {
            AutoScrollMinSize = new Size(912, 640);
            var brandMark = new RoundButton {
                Bounds = new Rectangle(24, 17, 38, 38), Radius = 12, Text = "", Glyph = "wifi",
                AccentColor = Ui.Accent, TextColor = Color.White, TabStop = false
            };
            brandMark.MouseDown += DragWindow;
            Controls.Add(brandMark);
            var brand = AddLabel(this, "HaitNet", 74, 13, 130, 29, 17F, Ui.Ink, true, "Segoe UI");
            brand.MouseDown += DragWindow;
            AddLabel(this, "v" + Application.ProductVersion, 170, 21, 94, 20, 9F, Ui.Muted, false, "Segoe UI").MouseDown += DragWindow;
            AddLabel(this, "河南工学院", 76, 43, 120, 19, 8.5F, Ui.Muted, false).MouseDown += DragWindow;
            MouseDown += DragWindow;

            Label min = WindowButton("—", 830);
            min.AccessibleName = "最小化";
            min.Click += delegate { WindowState = FormWindowState.Minimized; };
            Controls.Add(min);
            Label close = WindowButton("✕", 874);
            close.AccessibleName = "退出软件";
            close.Click += delegate { Close(); };
            Controls.Add(close);

            var hero = new HeaderPanel { Bounds = new Rectangle(24, 76, 888, 204), BackColor = Ui.Surface };
            hero.MouseDown += DragWindow;
            Controls.Add(hero);
            var pill = new Card { Bounds = new Rectangle(24, 16, 224, 30), Radius = 15,
                FillColor = Ui.Hex(0x174E45), BorderColor = Ui.Hex(0x35675D) };
            hero.Controls.Add(pill);
            _dot = new StatusDot { Location = new Point(12, 11), Size = new Size(9, 9), DotColor = Ui.Hex(0xA4BDB6) };
            pill.Controls.Add(_dot);
            _lblStatus = AddLabel(pill, "正在检测校园网…", 28, 2, 185, 26, 9F, Ui.Hex(0xE5FAF2), true);
            _lblStatus.AccessibleName = "连接状态";
            _lblSub = AddLabel(hero, "尚未连接", 20, 49, 500, 45, 22F, Color.White, true);
            Color hint = Ui.Hex(0xBCE2D6);
            _lblIp = AddLabel(hero, "IPv4  —", 24, 94, 220, 23, 10F, hint, false, "Consolas");
            _lblLast = AddLabel(hero, "", 248, 94, 262, 23, 9F, hint, false);
            hero.Controls.Add(new Panel { Bounds = new Rectangle(26, 125, 467, 1), BackColor = Ui.Hex(0x347065) });
            _lblAuthCount = AddStat(hero, "今日认证", 24);
            _lblRecoveries = AddStat(hero, "今日恢复", 164);
            _lblUptime = AddStat(hero, "连续在线", 304);
            UpdateStats();
            _btnWifi = AddButton(hero, "查找 Wi-Fi", 540, 120, 152, 44, false, delegate { FindWifi(); });
            _btnWifi.FillColor = Ui.Hex(0x164D43);
            _btnWifi.HoverColor = Ui.Hex(0x255F52);
            _btnWifi.BorderColor = Ui.Hex(0x4E796E);
            _btnWifi.TextColor = Ui.Hex(0xE0F8F0);

            _btnLogin = AddButton(hero, "一键连接", 540, 56, 316, 54, true, delegate { Connect(); });
            _btnLogin.AccentColor = Ui.Hex(0xA4F0D6);
            _btnLogin.TextColor = Ui.Hex(0x103F34);
            _btnLogin.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
            _btnLogin.Glyph = "arrow";
            _btnWeb = AddButton(hero, "打开认证页", 704, 120, 152, 44, false, delegate { OpenPortal(); });
            _btnWeb.FillColor = Ui.Hex(0x164D43);
            _btnWeb.HoverColor = Ui.Hex(0x255F52);
            _btnWeb.BorderColor = Ui.Hex(0x4E796E);
            _btnWeb.TextColor = Ui.Hex(0xE0F8F0);

            var accountCard = new Card { Bounds = new Rectangle(24, 298, 522, 342), Radius = 21 };
            Controls.Add(accountCard);
            AddLabel(accountCard, "账号与网络", 22, 16, 230, 32, 14F, Ui.Ink, true);
            _delete = AddButton(accountCard, "删除账号", 408, 18, 91, 32, false, delegate { DeleteAccount(); });
            _delete.Ghost = true;
            _delete.TextColor = Ui.Hex(0x985653);
            AddLabel(accountCard, "学号 / 账号", 24, 58, 228, 22, 9F, Ui.Muted, false);
            _accounts = AddDropdown(accountCard, "学号 / 账号", 22, 83, 230);
            _accounts.SelectionChangeCommitted += delegate { SelectAccount(); };
            _accounts.TextUpdate += delegate
            {
                Account editing = _editingIndex >= 0 ? _config.Accounts[_editingIndex] : null;
                if (!_loadingAccounts && editing != null && !_accounts.Text.Trim().Equals(editing.Username, StringComparison.OrdinalIgnoreCase))
                    LoadAccountFields(null, -1);
            };

            AddLabel(accountCard, "校园网密码", 270, 58, 225, 22, 9F, Ui.Muted, false);
            _txtPass = new RoundTextBox { Bounds = new Rectangle(268, 83, 232, 38), UseSystemPasswordChar = true };
            _txtPass.Inner.AccessibleName = "校园网密码";
            accountCard.Controls.Add(_txtPass);
            _showPassword = _txtPass.AddAction("显示", "显示密码", delegate { SetPasswordVisible(_txtPass.UseSystemPasswordChar); });

            AddLabel(accountCard, "校园网 Wi-Fi 前缀", 24, 136, 228, 22, 9F, Ui.Muted, false);
            _prefixes = AddDropdown(accountCard, "校园网 Wi-Fi 前缀", 22, 161, 230);
            _prefixes.SelectionChangeCommitted += delegate { SelectPrefix(); };
            AddLabel(accountCard, "运营商", 270, 136, 220, 22, 9F, Ui.Muted, false);
            _segOp = new Segment { Items = new[] { "本地", "移动", "联通", "电信" },
                Bounds = new Rectangle(268, 161, 232, 38), AccessibleName = "运营商" };
            accountCard.Controls.Add(_segOp);

            var line = new Panel { Bounds = new Rectangle(22, 218, 478, 1), BackColor = Ui.Border };
            accountCard.Controls.Add(line);
            _swAuto = AddSwitch(accountCard, "自动登录", 22, 234);
            _startup = AddSwitch(accountCard, "开机启动", 178, 234);
            AddLabel(accountCard, "网关持续异常时自动重连 Wi-Fi", 328, 234, 179, 25, 8.5F, Ui.Muted, false);
            _btnSave = AddButton(accountCard, "保存设置", 22, 279, 230, 42, false,
                delegate { if (SaveForm()) Logger.Info("账号与设置已保存"); });
            _btnSave.FillColor = Ui.Tint;
            _btnSave.HoverColor = Ui.Hex(0xDCEFE8);
            _btnSave.TextColor = Ui.Accent;
            _btnStop = AddButton(accountCard, "暂停自动登录", 268, 279, 232, 42, false, delegate
            {
                _swAuto.Checked = false;
                bool previous = _config.AutoLogin;
                _config.AutoLogin = false;
                if (Persist()) Logger.Info("已关闭自动登录");
                else _swAuto.Checked = _config.AutoLogin = previous;
            });

            var diagnostics = new Card { Bounds = new Rectangle(564, 298, 348, 342), Radius = 21 };
            Controls.Add(diagnostics);
            AddLabel(diagnostics, "运行日志", 21, 16, 200, 32, 14F, Ui.Ink, true);
            var clear = AddButton(diagnostics, "清空", 269, 18, 59, 32, false, delegate { _txtLog.Clear(); });
            clear.Ghost = true;
            clear.TextColor = Ui.Muted;
            var console = new Card { Bounds = new Rectangle(20, 61, 308, 200), Radius = 13,
                FillColor = Ui.Hex(0xF3F8F6), BorderColor = Ui.Border };
            diagnostics.Controls.Add(console);
            _txtLog = new TextBox {
                Bounds = new Rectangle(11, 11, 286, 177), Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = console.FillColor,
                ForeColor = Ui.Ink, Font = new Font("Microsoft YaHei UI", 9F), AccessibleName = "运行日志"
            };
            console.Controls.Add(_txtLog);
            _btnDiag = AddButton(diagnostics, "网络诊断", 20, 279, 96, 42, false, delegate { DoDiagnose(); });
            _btnFix = AddButton(diagnostics, "修复网络", 126, 279, 96, 42, false, delegate { DoRepair(); });
            _btnReconnect = AddButton(diagnostics, "重连 Wi-Fi", 232, 279, 96, 42, false, delegate { DoReconnect(); });

        }

        private static Label AddStat(Control parent, string name, int left)
        {
            AddLabel(parent, name, left, 131, 126, 22, 9F, Ui.Hex(0xBCE2D6), false);
            Label value = AddLabel(parent, "—", left, 151, left > 300 ? 192 : 126, 34,
                15F, Color.White, true, "Consolas");
            value.AccessibleName = name;
            return value;
        }

        private void UpdateStats()
        {
            DateTime now = DateTime.Now;
            _stats.RefreshDay(now);
            _lblAuthCount.Text = _stats.Authentications.ToString();
            _lblRecoveries.Text = _stats.Recoveries.ToString();
            _lblUptime.Text = _stats.Duration(now);
        }

        private static Label AddLabel(Control parent, string text, int x, int y, int width, int height, float size,
            Color color, bool bold, string family = "Microsoft YaHei UI")
        {
            var label = new Label {
                Text = text, Bounds = new Rectangle(x, y, width, height), ForeColor = color,
                Font = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular),
                BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
            };
            parent.Controls.Add(label);
            return label;
        }

        private static RoundButton AddButton(Control parent, string text, int x, int y, int width, int height,
            bool accent, EventHandler click)
        {
            var button = new RoundButton {
                Text = text, Bounds = new Rectangle(x, y, width, height), Radius = 11,
                Accent = accent, TextColor = accent ? Color.White : Ui.Ink
            };
            button.Click += click;
            parent.Controls.Add(button);
            return button;
        }

        private static ComboBox AddDropdown(Control parent, string name, int x, int y, int width)
        {
            var frame = new Card { Bounds = new Rectangle(x, y, width, 38), Radius = 10 };
            var box = new ComboBox {
                Bounds = new Rectangle(7, 6, width - 14, 26), DropDownStyle = ComboBoxStyle.DropDown,
                FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 10F),
                ForeColor = Ui.Ink, BackColor = Color.White, AccessibleName = name, MaxDropDownItems = 8,
                DropDownWidth = width
            };
            box.Enter += delegate { frame.BorderColor = Ui.Accent; frame.Invalidate(); };
            box.Leave += delegate { frame.BorderColor = Ui.Border; frame.Invalidate(); };
            frame.Controls.Add(box);
            parent.Controls.Add(frame);
            return box;
        }

        private static ToggleSwitch AddSwitch(Control parent, string title, int x, int y)
        {
            var toggle = new ToggleSwitch { Location = new Point(x, y), AccessibleName = title };
            parent.Controls.Add(toggle);
            Label label = AddLabel(parent, title, x + 52, y, 98, 25, 9F, Ui.Ink, false);
            label.Click += delegate { toggle.Checked = !toggle.Checked; };
            return toggle;
        }

        private Label WindowButton(string glyph, int x)
        {
            var button = new Label {
                Text = glyph, Bounds = new Rectangle(x, 18, 38, 34), TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 11F), ForeColor = Ui.Muted, Cursor = Cursors.Hand
            };
            button.MouseEnter += delegate { button.BackColor = Ui.Hex(0xDCEBE5); };
            button.MouseLeave += delegate { button.BackColor = Ui.Surface; };
            return button;
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_timer != null) _timer.Stop();
            if (_background != null) _background.Cancel();
            Logger.OnLine -= AppendLog;
            base.OnFormClosing(e);
        }

        // ------------------------------------------------------------ 配置

        private void LoadConfigToUi()
        {
            _swAuto.Checked = _config.AutoLogin;
            _startup.Checked = _config.AutoStart;
            LoadPrefixes();
            LoadAccounts();
        }

        private void LoadAccounts()
        {
            _loadingAccounts = true;
            _accounts.Items.Clear();
            _accounts.Items.Add("＋ 新增账号");
            foreach (Account account in _config.Accounts) _accounts.Items.Add(account);
            _accounts.Text = _config.Active == null ? "" : _config.Active.Username;
            LoadAccountFields(_config.Active, _config.Selected);
            _loadingAccounts = false;
        }

        private void LoadAccountFields(Account account, int index)
        {
            _editingIndex = index;
            SetPasswordVisible(false);
            _txtPass.Text = account == null ? "" : account.Password;
            _segOp.SelectedIndex = account == null ? 0 : Math.Max(0, Math.Min(3, account.Operator));
            _delete.Enabled = account != null;
        }

        private void SetPasswordVisible(bool visible)
        {
            _txtPass.UseSystemPasswordChar = !visible;
            _showPassword.Text = visible ? "隐藏" : "显示";
            _showPassword.AccessibleName = visible ? "隐藏密码" : "显示密码";
        }

        private void SelectAccount()
        {
            if (_loadingAccounts) return;
            int index = _accounts.SelectedIndex - 1;
            if (index < 0)
            {
                _accounts.SelectedIndex = -1;
                _accounts.Text = "";
                LoadAccountFields(null, -1);
                return;
            }
            int previous = _config.Selected;
            _config.Selected = index;
            if (!Persist()) _config.Selected = previous;
            LoadAccounts();
            ResetLoginState();
            _nextCheck = DateTime.MinValue;
        }

        private void DeleteAccount()
        {
            int index = _editingIndex;
            if (index < 0) return;
            if (MessageBox.Show("删除选中的已保存账号？", "校园网助手",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Account account = _config.Accounts[index];
            _config.Accounts.RemoveAt(index);
            _config.Selected = Math.Min(index, _config.Accounts.Count - 1);
            if (!Persist())
            {
                _config.Accounts.Insert(index, account);
                _config.Selected = index;
            }
            LoadAccounts();
            ResetLoginState();
        }

        private void LoadPrefixes()
        {
            _loadingPrefixes = true;
            _prefixes.Items.Clear();
            foreach (string prefix in CampusWifi.Preferred) _prefixes.Items.Add(prefix);
            foreach (string prefix in _config.Prefixes)
            {
                bool exists = false;
                foreach (string item in _prefixes.Items)
                    if (item.Equals(prefix, StringComparison.OrdinalIgnoreCase)) exists = true;
                if (!exists) _prefixes.Items.Add(prefix);
            }
            _prefixes.Text = _config.SsidPrefix;
            _loadingPrefixes = false;
        }

        private void SelectPrefix()
        {
            if (_loadingPrefixes || _prefixes.SelectedItem == null) return;
            string previous = _config.SsidPrefix;
            _config.SsidPrefix = _prefixes.SelectedItem.ToString();
            if (!Persist())
            {
                _config.SsidPrefix = previous;
                LoadPrefixes();
            }
            ResetLoginState();
            _nextCheck = DateTime.MinValue;
            _nextWifiJoin = DateTime.MinValue;
            _autoJoinAttempts.Clear();
        }

        private bool SaveForm()
        {
            string username = _accounts.Text.Trim();
            string password = _txtPass.Text;
            if (username.Length == 0 || string.IsNullOrWhiteSpace(password))
            {
                MessageBox.Show("请先填写学号和密码。", "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            string wifi = _prefixes.Text.Trim();
            if (wifi.Length == 0) wifi = CampusWifi.DefaultPrefix;
            if (!CampusWifi.IsSsid(wifi))
            {
                MessageBox.Show("请输入有效的 Wi-Fi 前缀（最多 32 字节）。", "校园网助手",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            Account account = new Account { Username = username, Password = password, Operator = _segOp.SelectedIndex };
            int index = _config.Accounts.FindIndex(a => a.Username.Equals(username, StringComparison.OrdinalIgnoreCase)
                && a.Operator == account.Operator);
            int previous = _config.Selected;
            Account old = index >= 0 ? _config.Accounts[index] : null;
            if (old == null)
            {
                index = _config.Accounts.Count;
                _config.Accounts.Add(account);
            }
            else if (!SameAccount(old, account)) _config.Accounts[index] = account;
            _config.Selected = index;
            string prefix = _config.SsidPrefix;
            bool autoLogin = _config.AutoLogin;
            bool autoStart = _config.AutoStart;
            int prefixCount = _config.Prefixes.Count;
            _config.SsidPrefix = wifi;
            _config.AddPrefix(wifi);
            _config.AutoLogin = _swAuto.Checked;
            _config.AutoStart = _startup.Checked;
            if (!Persist())
            {
                if (old == null) _config.Accounts.RemoveAt(index);
                else _config.Accounts[index] = old;
                if (_config.Prefixes.Count > prefixCount) _config.Prefixes.RemoveAt(prefixCount);
                _config.Selected = previous;
                _config.SsidPrefix = prefix;
                _config.AutoLogin = autoLogin;
                _config.AutoStart = autoStart;
                return false;
            }
            if (!ApplyAutoStart(_config.AutoStart))
                MessageBox.Show("账号与 Wi-Fi 设置已保存，但无法更新 Windows 启动项。详情见运行日志。",
                    "校园网助手", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            LoadAccounts();
            LoadPrefixes();
            ResetLoginState();
            _nextCheck = DateTime.MinValue;
            _nextWifiJoin = DateTime.MinValue;
            _autoJoinAttempts.Clear();
            return true;
        }

        private bool Persist()
        {
            try
            {
                _config.Save();
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("保存配置失败：" + ex.GetType().Name);
                MessageBox.Show("无法保存账号配置，请查看运行日志。", "校园网助手",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        private bool ApplyAutoStart(bool enabled)
        {
            try
            {
                using (RegistryKey key = enabled ? Registry.CurrentUser.CreateSubKey(RunKey) :
                    Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (enabled)
                    {
                        if (key == null) throw new InvalidOperationException("无法打开 Windows 启动项");
                        string command = "\"" + Application.ExecutablePath + "\" " + Program.StartupArgument;
                        if (!command.Equals(key.GetValue(AppName) as string, StringComparison.OrdinalIgnoreCase))
                            key.SetValue(AppName, command);
                    }
                    else if (key != null) key.DeleteValue(AppName, false);
                }
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn("设置开机自启失败：" + ex.Message);
                return false;
            }
        }

        // ------------------------------------------------------------ 定时与状态

        private void StartTimer()
        {
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 1000;
            _timer.Tick += OnTimerTick;
            _timer.Start();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            UpdateStats();
            if (!_busy && !_joiningWifi && DateTime.Now >= _nextCheck) RunConnection(false, false, false);
        }

        private void RenderStatus(string message, CampusWifi wifi, bool online)
        {
            _lblStatus.Text = message;
            _dot.DotColor = online ? Ui.Hex(0x92E9B4) :
                wifi.IsCampus(_config.SsidPrefix) ? Ui.Hex(0xF7CE82) : Ui.Hex(0xABC3BD);
            _dot.Invalidate();
            _lblSub.Text = wifi.Ssid.Length == 0 ? "尚未连接" : wifi.Ssid;
            _lblIp.Text = "IPv4  " + (wifi.Address == null ? "—" : wifi.Address.ToString());
            _lblLast.Text = _lastLogin == DateTime.MinValue ? "" : "上次认证  " + _lastLogin.ToString("HH:mm:ss");
        }

        private void Connect()
        {
            if (SaveForm()) ConnectWhenIdle("");
        }

        private void ConnectWhenIdle(string ssid, bool repair = false, bool reconnect = false)
        {
            if (_busy)
            {
                if (_background == null) return;
                _manualQueued = true;
                _queuedSsid = ssid;
                _queuedRepair = repair;
                _queuedReconnect = reconnect;
                SetButtons(false);
                _lblStatus.Text = "正在切换到手动操作";
                _background.Cancel();
                Logger.Info("优先处理手动操作，已提交的认证会先确认结果");
                return;
            }
            if (reconnect) ConfirmReconnect();
            else RunConnection(true, false, repair, ssid);
        }

        private void DoDiagnose() { RunConnection(false, true, false); }
        private void DoRepair() { ConnectWhenIdle("", true); }
        private void DoReconnect() { ConnectWhenIdle("", false, true); }

        private void ConfirmReconnect()
        {
            _joiningWifi = true;
            SetButtons(false);
            string prefix = _config.SsidPrefix;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var original = NetInfo.ReadWifi(prefix);
                    if (!original.IsCampus(CampusWifi.DefaultPrefix))
                    {
                        Logger.Warn("请在系统 Wi-Fi 中选择校园网，未断开当前网络");
                        SafeUi(OpenSystemWifi);
                        return;
                    }
                    bool confirmed = (bool)Invoke(new Func<bool>(delegate
                    {
                        return MessageBox.Show(this, "将短暂断开并重新连接 " + original.Ssid +
                            "，可能中断下载或通话。确定继续吗？", "重连校园 Wi-Fi", MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                    }));
                    if (!confirmed || IsDisposed) return;
                    if (NetInfo.Reconnect(original, prefix))
                        Logger.Info("已请求重连原校园 Wi-Fi，等待系统连接");
                    else
                    {
                        Logger.Warn("无法自动重连或网络已变化，请在系统 Wi-Fi 中确认连接");
                        SafeUi(OpenSystemWifi);
                    }
                }
                catch (Exception ex) { Logger.Warn("重连未完成：" + ex.GetType().Name); }
                finally
                {
                    SafeUi(delegate
                    {
                        _joiningWifi = false;
                        SetButtons(true);
                        _nextCheck = DateTime.MinValue;
                        _nextWifiJoin = DateTime.Now.AddSeconds(30);
                    });
                }
            });
        }

        private void Stage(string text, CampusWifi wifi)
        {
            SafeUi(delegate { if (!_manualQueued) RenderStatus(text, wifi, false); });
        }

        private void RecoverLink(CampusWifi wifi, Account account, string prefix, GatewayState state,
            CancellationToken stop, CheckRound round)
        {
            if (!_config.AutoLogin) { _recovery.Reset(); return; }
            RecoveryAction action = _recovery.Observe(wifi, account, state, DateTime.UtcNow);
            if (action == RecoveryAction.Wait) return;
            stop.ThrowIfCancellationRequested();
            var current = NetInfo.ReadWifi(prefix, wifi.Ssid);
            if (!NetInfo.SameLink(wifi, current) || !current.DhcpEnabled || current.WindowsInternet == true ||
                !_config.AutoLogin || _config.Active != account || _config.SsidPrefix != prefix || IsDisposed)
            {
                _recovery.Reset();
                return;
            }
            GatewayState verified = NetInfo.Gateway(current);
            if (state != verified || !NetworkRecovery.Fault(verified)) { _recovery.Reset(); return; }
            stop.ThrowIfCancellationRequested();
            if (action == RecoveryAction.Renew)
            {
                Stage("正在续租校园网 IP", current);
                Logger.Info("校园网连续三次出现地址或网关异常，正在自动续租 DHCP");
                bool completed = NetInfo.RenewDhcp(current);
                bool unreachable = state == GatewayState.Unreachable;
                _recovery.RecordRenewal(DateTime.UtcNow, unreachable ? current : null, account);
                if (completed) Logger.Info("续租命令已完成，将重新检查校园网");
                else Logger.Warn("续租命令未完成，将重新检查校园网");
                return;
            }

            _recovery.Reset();
            if (verified != GatewayState.Unreachable || current.WindowsInternet != false) return;
            Stage("正在重连校园 Wi-Fi", current);
            bool requested = NetInfo.Reconnect(current, prefix, delegate(CampusWifi latest)
            {
                // 在断开前最后核实网络、用户操作和登录设置，不用续租前的缓存决定是否重连。
                if (!latest.DhcpEnabled || latest.WindowsInternet != false ||
                    NetInfo.Gateway(latest) != GatewayState.Unreachable || !_config.AutoLogin ||
                    _config.Active != account || _config.SsidPrefix != prefix || IsDisposed ||
                    stop.IsCancellationRequested) return false;
                _recovery.RecordReconnect(DateTime.UtcNow);
                round.ReconnectAttempted = true;
                Logger.Info("续租后两次复查网关仍不可达，正在自动重连原校园 Wi-Fi");
                return true;
            });
            if (!requested)
            {
                Logger.Warn(round.ReconnectAttempted ? "自动重连请求未完成，请在系统中检查 Wi-Fi" :
                    "未断开 Wi-Fi，请检查当前网络和已保存的校园网配置");
                return;
            }
            Logger.Info("系统已受理重连请求，正在复查连接");
            round.ReconnectRequested = true;
        }

        private static bool SameAccount(Account a, Account b)
        {
            return a == b || (a != null && b != null && a.Username == b.Username && a.Operator == b.Operator && a.Password == b.Password);
        }

        private void ResetLoginState()
        {
            _blockedSession = _onlineSession = _unconfirmedSession = "";
            _pendingSession = _conflictSession = "";
            _retrySeconds = 0;
        }

        private static string SessionKey(CampusWifi wifi)
        {
            return wifi.Interface + "|" + wifi.Ssid + "|" + wifi.Address;
        }

        // 一轮检测的初始证据和提交后复查分开保留，避免把门户接受当作已联网。
        private sealed class CheckRound
        {
            public NetworkCheck Before;
            public NetworkCheck After;
            public bool ConfirmedLoss;
            public bool Holding;
            public bool ReconnectAttempted, ReconnectRequested;
            public string LinkFault = "";
            public bool Conflict;
            public bool SameNetwork = true;
            public long DurationMs;
        }

        private void Notice(string text, bool warning = false)
        {
            if (text == _lastNotice && (DateTime.Now - _lastNoticeAt).TotalMinutes < 10) return;
            _lastNotice = text;
            _lastNoticeAt = DateTime.Now;
            if (warning) Logger.Warn(text);
            else Logger.Info(text);
        }

        private int ScheduleNextCheck(CampusWifi wifi, string session, LoginResult result,
            string status, bool manual, int interval, CheckRound round)
        {
            int next = status.StartsWith("等待", StringComparison.Ordinal) ? 4 : interval;
            bool authenticated = result != null && result.State == LoginState.Authenticated;
            bool online = status == "已联网";
            bool wasOnline = _onlineSession == session && session.Length > 0;
            bool pending = _pendingSession == session && session.Length > 0;
            if (authenticated) _lastLogin = DateTime.Now;
            if (result != null && result.State == LoginState.Rejected)
                _blockedSession = session;
            else if ((result != null && result.Ok) || (session != "" && session != _blockedSession) ||
                (wifi.Ssid.Length > 0 && !wifi.IsCampus(_config.SsidPrefix)))
                _blockedSession = "";

            _onlineSession = online ? session : "";
            if (!round.Conflict) _conflictSession = "";
            else if (_conflictSession != session)
            {
                _conflictSession = session;
                _conflictSince = DateTime.Now;
            }
            if (authenticated && !online && round.SameNetwork)
            {
                _pendingSession = session;
                _pendingUntil = DateTime.Now.AddSeconds(60);
            }
            else if (online || !pending || DateTime.Now >= _pendingUntil) _pendingSession = "";

            if (_unconfirmedSession != session || (result != null && !result.Retryable))
            {
                _unconfirmedSession = "";
                _retrySeconds = 0;
            }
            _stats.RefreshDay(DateTime.Now);
            bool first = _stats.Authentications == 0;
            bool recovered = _stats.Observe(session, round.ConfirmedLoss, online, authenticated, DateTime.Now);
            UpdateStats();
            string reason = round.Before == null ? "" : round.Before.Summary;
            if (authenticated || recovered)
            {
                string timing = " · 本轮 " + (round.DurationMs / 1000.0).ToString("0.0") + " 秒";
                string summary = recovered ? (authenticated ? "重新认证成功，外网已恢复" : "复查通过，外网已恢复") :
                    (first ? "首次认证成功" : "再次认证成功") +
                    (!round.SameNetwork ? " · 网络已变化" : online ? " · 已联网" : " · 等待外网放行");
                Logger.Summary(summary + timing, authenticated, recovered);
                _lastNotice = "";
            }
            else if (result != null && result.State == LoginState.Unconfirmed && _config.AutoLogin)
            {
                _unconfirmedSession = session;
                _retrySeconds = _retrySeconds == 0 ? 8 : Math.Min(60, _retrySeconds * 2);
                next = _retrySeconds;
                Notice(result.Message + "，" + next + " 秒后复查", true);
            }
            else if (round.ReconnectAttempted)
                _lastNotice = ""; // 已记录请求结果。下一轮以实际网络状态为准。
            else if (round.Holding)
                Notice("认证已通过，正在等待外网放行，暂不重复提交");
            else if (round.LinkFault.Length > 0)
                Notice(round.LinkFault + "，将复查。持续异常可选择「重连 Wi-Fi」", true);
            else if (result != null && result.State == LoginState.WaitingForPortal)
                Notice("未取得校园网会话，等待认证服务器响应", true);
            else if (result != null && !result.Ok)
                Notice(result.Message, true);
            else if (status == "等待复查联网")
                Notice(reason + "，4 秒后复查");
            else if (online && pending)
                Notice("认证后复查通过，外网已连通");
            else if (online && result != null && round.After != null)
                Notice(result.Message);
            else if (online && reason.Length > 0)
                Notice(reason + "，无需重新认证");
            else if (online && (manual || !wasOnline))
                Notice("当前已联网，无需认证");
            else if (online) _lastNotice = "";
            return next;
        }

        private static NetworkCheck VerifyAfterLogin(CampusWifi wifi, bool accepted, string prefix,
            string requestedSsid, out CampusWifi latest)
        {
            // 仅在工作线程等待，给校园网网关留出放行时间。
            if (accepted) Thread.Sleep(1800);
            latest = NetInfo.ReadWifi(prefix, requestedSsid);
            if (latest.Address == null || SessionKey(latest) != SessionKey(wifi)) return null;
            return NetInfo.CheckInternet(latest);
        }

        private void RunConnection(bool manual, bool diagnose, bool repair, string requestedSsid = "")
        {
            if (_busy || _joiningWifi) return;
            _busy = true;
            if (manual) SetButtons(false);
            _background = manual ? null : new CancellationTokenSource();
            CancellationToken stop = manual ? CancellationToken.None : _background.Token;
            Account account = _config.Active;
            string prefix = _config.SsidPrefix;
            bool authenticate = manual || (!diagnose && _config.AutoLogin);
            bool hasAccount = account != null && !string.IsNullOrWhiteSpace(account.Password);
            bool autoJoin = !manual && authenticate && _config.AutoStart && hasAccount &&
                DateTime.Now >= _nextWifiJoin;
            var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (autoJoin) attempted.UnionWith(_autoJoinAttempts);
            string blocked = _blockedSession;
            string onlineBefore = _onlineSession;
            string pendingSession = _pendingSession, conflictSession = _conflictSession;
            DateTime pendingUntil = _pendingUntil, conflictSince = _conflictSince;
            int delay = Math.Max(10, _config.IntervalSec);

            ThreadPool.QueueUserWorkItem(delegate
            {
                CampusWifi wifi = new CampusWifi();
                CheckRound round = new CheckRound();
                var elapsed = Stopwatch.StartNew();
                LoginResult result = null;
                string status = "等待校园网 Wi-Fi";
                string session = "";
                bool scannedForAutoJoin = false;
                bool interrupted = false;
                PortalClient client = null;
                try
                {
                    wifi = NetInfo.ReadWifi(prefix, requestedSsid);
                    stop.ThrowIfCancellationRequested();
                    if (autoJoin && wifi.Ssid.Length == 0 && wifi.Interface.Length > 0)
                    {
                        scannedForAutoJoin = true;
                        WifiChoice[] choices = NetInfo.ListWifi(wifi);
                        WifiChoice choice = NetInfo.SelectJoinCandidate(choices, prefix, attempted);
                        if (choice == null && attempted.Count > 0)
                        {
                            attempted.Clear();
                            choice = NetInfo.SelectJoinCandidate(choices, prefix, attempted);
                        }
                        CampusWifi latest = NetInfo.ReadWifi(prefix);
                        stop.ThrowIfCancellationRequested();
                        if (choice != null && latest.Ssid.Length == 0 && latest.Interface == wifi.Interface)
                        {
                            attempted.Add(choice.Ssid);
                            NetInfo.Join(choice.Ssid, latest, Logger.Info, choice.Open);
                            latest = NetInfo.ReadWifi(prefix);
                        }
                        wifi = latest;
                    }
                    bool allowManualJoin = manual && !repair && requestedSsid.Length == 0;
                    WifiChoice[] manualChoices = null;
                    int nextJoin = 0;
                    var wait = Stopwatch.StartNew();
                    string lastStage = "";
                    do
                    {
                        session = "";
                        result = null;
                        round = new CheckRound();
                        stop.ThrowIfCancellationRequested();
                        bool campus = wifi.IsCampus(prefix, requestedSsid);
                        if (!campus || !authenticate || !hasAccount) _recovery.Reset();
                        if (campus) allowManualJoin = false;
                        if (!campus && allowManualJoin && wait.Elapsed.TotalSeconds >= nextJoin)
                        {
                            if (manualChoices == null) manualChoices = NetInfo.ListWifi(wifi);
                            WifiChoice choice = NetInfo.SelectJoinCandidate(manualChoices, prefix, attempted);
                            if (choice == null || wifi.Interface.Length == 0)
                            {
                                if (attempted.Count == 0)
                                    Logger.Warn("请在 Windows 中连接校园 Wi-Fi。识别已连接的网络无需定位权限。");
                                break;
                            }
                            attempted.Add(choice.Ssid);
                            bool joining = NetInfo.Join(choice.Ssid, wifi, Logger.Info, choice.Open);
                            nextJoin = (int)wait.Elapsed.TotalSeconds + (joining ? 15 : 0);
                        }
                        if (repair)
                        {
                            if (!campus) break;
                            Stage("正在续租校园网 IP", wifi);
                            _recovery.RecordRenewal(DateTime.UtcNow);
                            Logger.Info(NetInfo.RenewDhcp(wifi) ? "校园网网卡已续租" : "校园网网卡续租未完成");
                            repair = false;
                            wifi = NetInfo.ReadWifi(prefix, requestedSsid);
                            campus = wifi.IsCampus(prefix, requestedSsid);
                        }

                        status = !campus ? "等待校园网 Wi-Fi" :
                            wifi.Address == null ? "等待校园网 IP" : "等待认证服务器";
                        if (status != lastStage && (manual || !campus || wifi.Address == null))
                        {
                            CampusWifi current = wifi;
                            string stage = status;
                            Stage(stage, current);
                            if (manual) Logger.Detail(stage);
                            lastStage = status;
                        }
                        if (campus && wifi.Address == null && authenticate && hasAccount)
                        {
                            round.LinkFault = NetInfo.DescribeGateway(GatewayState.NoAddress);
                            RecoverLink(wifi, account, prefix, GatewayState.NoAddress, stop, round);
                        }
                        if (campus && wifi.Address != null)
                        {
                            session = SessionKey(wifi);
                            if (manual || diagnose || session != onlineBefore) Stage("正在检查外网连接", wifi);
                            round.Before = NetInfo.CheckInternet(wifi, stop);
                            NetworkCheck check = round.Before;
                            GatewayState gateway = check.Online && !diagnose ? GatewayState.Unknown : NetInfo.Gateway(wifi);
                            bool badGateway = NetworkRecovery.Fault(gateway) && !check.Online &&
                                check.Verdict != NetworkVerdict.CampusPortal;
                            if (check.Online) _recovery.VerifiedOnline();
                            else if (check.ReceivedHttp || session == blocked ||
                                session == pendingSession || wifi.WindowsInternet == true) _recovery.Reset();
                            if (diagnose || check.Summary.Length > 0)
                                Logger.Detail("联网检测：" + check.Details + (check.Online && !diagnose ? "" :
                                    "，" + NetInfo.DescribeGateway(gateway)));
                            round.ConfirmedLoss = check.Verdict == NetworkVerdict.CampusPortal ||
                                (check.Verdict == NetworkVerdict.Unreachable && session != onlineBefore);

                            if (!authenticate || !hasAccount || (!manual && session == blocked))
                            {
                                status = check.Online ? "已联网" : session == blocked ? "请检查账号或打开认证页" :
                                    badGateway ? "等待网关恢复" : "校园网待认证";
                                break;
                            }
                            if (check.Online)
                            {
                                result = new LoginResult(LoginState.Online, "当前已联网，无需认证");
                                status = "已联网";
                                break;
                            }
                            if (!manual && pendingSession == session && DateTime.Now < pendingUntil)
                            {
                                round.Holding = true;
                                status = "等待外网放行";
                                break;
                            }
                            // Windows 的状态可能滞后；冲突时先复查，不能无限期阻止真实的校园网登录。
                            round.Conflict = !manual && check.Verdict == NetworkVerdict.WindowsOnly;
                            if (!manual && (session == onlineBefore || (round.Conflict &&
                                (session != conflictSession || (DateTime.Now - conflictSince).TotalSeconds < 30))))
                            {
                                status = "等待复查联网";
                                break;
                            }

                            stop.ThrowIfCancellationRequested();
                            Stage(badGateway ? "网关异常，正在核实" : "正在获取校园网会话", wifi);
                            Func<bool> sameConnection = delegate
                            {
                                if ((!manual && !_config.AutoLogin) || _config.Active != account ||
                                    _config.SsidPrefix != prefix) return false;
                                CampusWifi latest = NetInfo.ReadWifi(prefix, requestedSsid);
                                return latest.Address != null && SessionKey(latest) == session;
                            };
                            CampusWifi beforeLogin = wifi;
                            client = new PortalClient(wifi.Address, sameConnection, delegate(string message)
                            {
                                Logger.Detail(message);
                                if (message.StartsWith("认证服务器已响应") || message.StartsWith("登录页已加载"))
                                    Stage("正在验证校园网账号", beforeLogin);
                            }, stop, badGateway);
                            result = client.Login(account.Username, account.Password, account.Operator);
                            if (!client.ReceivedResponse && result.State == LoginState.WaitingForPortal &&
                                check.Verdict != NetworkVerdict.CampusPortal)
                            {
                                // 直连门户也未收到响应。再次取样，避免使用登录前已过期的网关状态。
                                GatewayState initialGateway = gateway;
                                gateway = NetInfo.Gateway(wifi);
                                if (NetworkRecovery.Fault(gateway))
                                {
                                    round.LinkFault = NetInfo.DescribeGateway(gateway);
                                    status = "等待网关恢复";
                                    if (gateway == initialGateway && !check.ReceivedHttp && !client.Submitted &&
                                        session != blocked && session != pendingSession)
                                        RecoverLink(wifi, account, prefix, gateway, stop, round);
                                    else _recovery.Reset();
                                    if (round.ReconnectRequested)
                                    {
                                        round.LinkFault = "";
                                        status = "等待校园网重连";
                                    }
                                    break;
                                }
                            }
                            _recovery.Reset();
                            if (result.State == LoginState.NetworkChanged)
                            {
                                wifi = NetInfo.ReadWifi(prefix);
                                session = "";
                                status = "等待重新检查网络";
                                break;
                            }
                            if (result.State == LoginState.Unconfirmed || result.State == LoginState.Authenticated)
                            {
                                bool accepted = result.State == LoginState.Authenticated;
                                CampusWifi latest;
                                Stage("正在复查外网连接", wifi);
                                round.After = VerifyAfterLogin(wifi, accepted, prefix, requestedSsid, out latest);
                                round.SameNetwork = round.After != null;
                                if (!round.SameNetwork)
                                {
                                    session = "";
                                    wifi = latest;
                                    status = "等待重新检查网络";
                                    if (!accepted) result = new LoginResult(LoginState.NetworkChanged, "复查时网络已变化");
                                    break;
                                }
                                Logger.Detail("认证后复查：" + round.After.Details);
                                if (round.After.Online)
                                {
                                    _recovery.VerifiedOnline();
                                    if (!accepted)
                                        result = new LoginResult(LoginState.Online, "认证响应未确认，复查已联网，停止重试");
                                    status = "已联网";
                                }
                                else status = accepted ? "等待外网放行" : "等待确认认证结果";
                                break;
                            }
                            if (!result.Retryable)
                            {
                                status = "请检查账号或打开认证页";
                                break;
                            }
                            status = "等待认证服务器";
                        }
                        // 已连上校园网后交还定时器继续复查。未启用自动登录时，给手动连接留出获取 IP 的时间。
                        if (!manual || (campus && (wifi.Address != null || _config.AutoLogin)) ||
                            wait.Elapsed.TotalSeconds >= 30) break;
                        Thread.Sleep(1800);
                        wifi = NetInfo.ReadWifi(prefix, requestedSsid);
                    } while (true);

                    if (diagnose)
                    {
                        Logger.Info("诊断：Wi-Fi " + wifi.Ssid + "，网卡 " + wifi.Interface +
                            "，IPv4 " + wifi.Address + "，网关 " + wifi.Gateway + "，" + status + "，" +
                            NetInfo.DescribeGateway(NetInfo.Gateway(wifi)) +
                            (round.Before == null ? "" : "，" + round.Before.Details));
                    }
                }
                catch (OperationCanceledException) { interrupted = true; }
                catch (Exception ex)
                {
                    status = "连接未完成";
                    Logger.Warn("检查失败：" + ex.GetType().Name);
                }
                SafeUi(delegate
                {
                    _busy = false;
                    if (_background != null) { _background.Dispose(); _background = null; }
                    if (manual || _manualQueued) SetButtons(true);
                    if (prefix == _config.SsidPrefix)
                    {
                        if (scannedForAutoJoin)
                        {
                            _nextWifiJoin = DateTime.Now.AddSeconds(15);
                            _autoJoinAttempts = attempted;
                        }
                        if (wifi.IsCampus(prefix) && wifi.Address != null) _autoJoinAttempts.Clear();
                    }
                    if (!interrupted)
                    {
                        round.DurationMs = elapsed.ElapsedMilliseconds;
                        bool submitted = client != null && client.Submitted;
                        _nextCheck = DateTime.Now.AddSeconds(!SameAccount(account, _config.Active) || prefix != _config.SsidPrefix ? 0 :
                            ScheduleNextCheck(wifi, session, result, status, manual, delay, round));
                        if (round.ReconnectAttempted)
                        {
                            // 让原配置先完成关联，避免自动选网抢先连接其他 SSID。
                            _nextWifiJoin = DateTime.Now.AddSeconds(30);
                            _nextCheck = DateTime.MinValue;
                        }
                        RenderStatus(status, wifi, status == "已联网");
                        if (_manualQueued && submitted && !_queuedRepair && !_queuedReconnect &&
                            (_queuedSsid.Length == 0 || _queuedSsid == wifi.Ssid) &&
                            SameAccount(account, _config.Active)) _manualQueued = false;
                    }
                    if (_manualQueued && !_joiningWifi)
                    {
                        _manualQueued = false;
                        ConnectWhenIdle(_queuedSsid, _queuedRepair, _queuedReconnect);
                    }
                });
            });
        }

        private void FindWifi()
        {
            if (!_btnWifi.Enabled) return;
            _btnWifi.Enabled = false;
            _btnWifi.Text = "正在读取…";
            string prefix = _config.SsidPrefix;
            ThreadPool.QueueUserWorkItem(delegate
            {
                CampusWifi current = null;
                WifiChoice[] choices = new WifiChoice[0];
                try
                {
                    current = NetInfo.ReadWifi(prefix);
                    choices = NetInfo.ListWifi(current);
                }
                catch (Exception ex) { Logger.Warn("读取 Wi-Fi 列表失败：" + ex.GetType().Name); }
                SafeUi(delegate
                {
                    _btnWifi.Enabled = _btnLogin.Enabled;
                    _btnWifi.Text = "查找 Wi-Fi";
                    if (!_btnWifi.Enabled) return;
                    ShowWifiChoices(current, choices);
                });
            });
        }

        private void ShowWifiChoices(CampusWifi current, WifiChoice[] choices)
        {
            WifiChoice selected = null;
            using (var dialog = new Form {
                Text = "选择 Wi-Fi", StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(430, 376),
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                ShowInTaskbar = false, BackColor = Ui.Surface, Font = Font
            })
            {
                AddLabel(dialog, "附近的 Wi-Fi", 20, 10, 385, 40, 15F, Ui.Ink, true);
                var list = new ListBox {
                    Bounds = new Rectangle(20, 58, 390, 244), BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Microsoft YaHei UI", 10F), ForeColor = Ui.Ink,
                    AccessibleName = "附近的 Wi-Fi"
                };
                dialog.Controls.Add(list);
                list.Items.AddRange(choices);
                if (choices.Length == 0)
                    AddLabel(dialog, "未读取到网络，可在系统 Wi-Fi 界面连接。", 31, 75, 366, 39, 10F, Ui.Muted, false).BringToFront();
                else list.SelectedIndex = 0;
                EventHandler connect = delegate
                {
                    selected = list.SelectedItem as WifiChoice;
                    if (selected != null) dialog.DialogResult = DialogResult.OK;
                };
                list.DoubleClick += connect;
                list.KeyDown += delegate(object sender, KeyEventArgs args)
                {
                    if (args.KeyCode == Keys.Enter) { args.Handled = true; connect(sender, args); }
                };
                AddButton(dialog, "系统 Wi-Fi", 20, 318, 116, 38, false, delegate
                {
                    dialog.Close();
                    OpenSystemWifi();
                });
                var join = AddButton(dialog, "连接所选网络", 244, 318, 166, 38, true, connect);
                join.Enabled = choices.Length > 0;
                dialog.ShowDialog(this);
            }
            if (selected == null) return;
            bool campus = CampusWifi.MatchPriority(selected.Ssid, _config.SsidPrefix) > 0;
            if (campus && (selected.Open || selected.Connected))
            {
                string previous = _config.SsidPrefix;
                int previousCount = _config.Prefixes.Count;
                _config.SsidPrefix = selected.Ssid;
                _config.AddPrefix(selected.Ssid);
                if (!Persist())
                {
                    _config.SsidPrefix = previous;
                    if (_config.Prefixes.Count > previousCount) _config.Prefixes.RemoveAt(previousCount);
                }
                LoadPrefixes();
                ResetLoginState();
                if (selected.Connected) _nextCheck = DateTime.MinValue;
            }
            if (selected.Connected) return;
            if (current == null || (!selected.Open && !selected.Saved))
            {
                OpenSystemWifi();
                return;
            }

            string ssid = selected.Ssid;
            bool open = selected.Open;
            _joiningWifi = true;
            SetButtons(false);
            _btnWifi.Text = "正在连接…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool joined = false;
                try { joined = NetInfo.Join(ssid, current, Logger.Info, open); }
                catch (Exception ex) { Logger.Warn("连接 Wi-Fi 失败：" + ex.GetType().Name); }
                SafeUi(delegate
                {
                    _joiningWifi = false;
                    SetButtons(true);
                    _btnWifi.Text = "查找 Wi-Fi";
                    if (joined && campus && _config.Active != null)
                        ConnectWhenIdle(ssid);
                    else if (joined) _nextCheck = DateTime.MinValue;
                    else OpenSystemWifi();
                });
            });
        }

        private void OpenSystemWifi()
        {
            try { Process.Start("ms-availablenetworks:"); }
            catch (Exception ex) { Logger.Warn("打开系统 Wi-Fi 失败：" + ex.GetType().Name); }
        }

        private void OpenPortal()
        {
            string prefix = _config.SsidPrefix;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    CampusWifi wifi = NetInfo.ReadWifi(prefix);
                    if (!wifi.IsCampus(prefix) || wifi.Address == null)
                    {
                        Logger.Warn("请先连接校园网并等待获取 IP");
                        return;
                    }
                    Process.Start(PortalClient.DirectUrl(wifi.Address));
                    Logger.Info("已打开校园网认证页");
                }
                catch (Exception ex)
                {
                    Logger.Warn("打开浏览器失败：" + ex.GetType().Name);
                }
            });
        }

        private void SetButtons(bool enabled)
        {
            _btnLogin.Enabled = enabled;
            _btnLogin.Text = enabled ? "一键连接" : "连接中…";
            _btnSave.Enabled = enabled;
            _btnStop.Enabled = enabled;
            _btnWeb.Enabled = enabled;
            _btnFix.Enabled = enabled;
            _btnReconnect.Enabled = enabled;
            _btnDiag.Enabled = enabled;
            _btnWifi.Enabled = enabled;
            _accounts.Enabled = enabled;
            _delete.Enabled = enabled && _editingIndex >= 0;
            _prefixes.Enabled = enabled;
            _txtPass.Enabled = enabled;
            _segOp.Enabled = enabled;
            if (!enabled) SetPasswordVisible(false);
        }

        private void AppendLog(string line)
        {
            SafeUi(delegate
            {
                if (_txtLog.TextLength > 60000)
                {
                    _txtLog.Text = _txtLog.Text.Substring(_txtLog.TextLength - 30000);
                }
                _txtLog.AppendText(line + Environment.NewLine);
            });
        }

        private void SafeUi(MethodInvoker action)
        {
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch
            {
            }
        }

    }
}
