using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;
using WinForms = System.Windows.Forms;

namespace StudentAgent
{
    public static class Native
    {
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
        [DllImport("user32.dll")] public static extern void mouse_event(uint dwFlags, uint dx, uint dy, int dwData, UIntPtr dwExtraInfo);
        [DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern bool GetCursorInfo(ref CURSORINFO pci);
        [DllImport("user32.dll")] public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
        [DllImport("user32.dll")] public static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyHeight, int istepIfAniCur, IntPtr hbrFlickerFreeDraw, int diFlags);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll")] public static extern bool MessageBeep(uint uType);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT ptScreenPos; }
        [StructLayout(LayoutKind.Sequential)] public struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

        [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }
        [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public InputUnion u; }

        public static void SendUnicodeChar(char ch)
        {
            var inputs = new INPUT[2];
            inputs[0] = new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 } } };
            inputs[1] = new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 | 0x0002 } } };
            SendInput(2, inputs, Marshal.SizeOf<INPUT>());
        }

        public static void SendVk(byte vk, bool ctrl = false, bool alt = false, bool shift = false)
        {
            if (ctrl) keybd_event(0x11, 0, 0, UIntPtr.Zero);
            if (alt) keybd_event(0x12, 0, 0, UIntPtr.Zero);
            if (shift) keybd_event(0x10, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 2, UIntPtr.Zero);
            if (shift) keybd_event(0x10, 0, 2, UIntPtr.Zero);
            if (alt) keybd_event(0x12, 0, 2, UIntPtr.Zero);
            if (ctrl) keybd_event(0x11, 0, 2, UIntPtr.Zero);
        }

        public static readonly Dictionary<string, byte> VkMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["space"] = 0x20, ["return"] = 0x0D, ["enter"] = 0x0D, ["backspace"] = 0x08, ["tab"] = 0x09,
            ["escape"] = 0x1B, ["esc"] = 0x1B, ["delete"] = 0x2E, ["insert"] = 0x2D,
            ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27,
            ["home"] = 0x24, ["end"] = 0x23, ["prior"] = 0x21, ["pageup"] = 0x21, ["next"] = 0x22, ["pagedown"] = 0x22
        };

        static Native()
        {
            for (int i = 1; i <= 12; i++) VkMap[$"f{i}"] = (byte)(0x6F + i);
            for (char c = 'a'; c <= 'z'; c++) VkMap[c.ToString()] = (byte)char.ToUpperInvariant(c);
            for (char d = '0'; d <= '9'; d++) VkMap[d.ToString()] = (byte)d;
        }
    }

    public class SettingsModel
    {
        public string uid { get; set; } = "";
        public string lang { get; set; } = "ru";
        public bool perm_locked { get; set; }
        public string global_pw_hash { get; set; } = "";
        public string pc_pw_hash { get; set; } = "";
        public string direct_teacher { get; set; } = "";
        public string relay_server { get; set; } = "";
        public string relay_room { get; set; } = "class1";
        public string net_secret { get; set; } = "";
        public string github_repo { get; set; } = "V-LST/-Classroom-PC-manager-";
        public bool autostart_init { get; set; }
        public bool ctx_menu_init { get; set; }
        public Dictionary<string, string> hotkeys { get; set; } = new()
        {
            ["open_panel"] = "Ctrl+Alt+Space",
            ["raise_hand"] = "Ctrl+Alt+H",
            ["ask_question"] = "Ctrl+Alt+Q",
            ["report_problem"] = "Ctrl+Alt+P"
        };
    }

    public class Program
    {
        public const string AppName = "Classroom PC Manager";
        public const string AppShort = "CPC Manager";
        public const string AppVersion = "3.0.3";
        public const int UdpPort = 55555;
        public const int TcpPort = 55556;
        public const int TeacherRevPort = 55557;
        public const int TeacherHelloPort = 55559;

        private static Mutex? _mutex;

        [STAThread]
        public static void Main(string[] args)
        {
            string? sendFile = null;
            int idx = Array.IndexOf(args, "--send-file");
            if (idx >= 0 && idx + 1 < args.Length) sendFile = args[idx + 1];

            _mutex = new Mutex(true, "CPCManager_Student_SingleMutex_v1", out bool created);
            if (!created)
            {
                try
                {
                    using var u = new UdpClient();
                    string msg = !string.IsNullOrEmpty(sendFile) ? $"LANSCHOOL_SENDFILE|{sendFile}" : "LANSCHOOL_SHOW";
                    byte[] b = Encoding.UTF8.GetBytes(msg);
                    u.Send(b, b.Length, "127.0.0.1", UdpPort);
                }
                catch { }
                return;
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            _ = new StudentApp(true, sendFile);
            app.Run();
        }
    }

    public class StudentApp
    {
        private readonly string _dataDir;
        private readonly string _settingsPath;
        private SettingsModel _cfg;
        private readonly string[] _localIps;

        private readonly Window _mainWin;
        private TextBlock _statusBadge = null!;
        private CheckBox _autostartChk = null!;
        private CheckBox _ctxMenuChk = null!;
        private TextBox _logBox = null!;
        private readonly List<string> _logHistory = new();
        private WinForms.NotifyIcon? _trayIcon;

        private Window? _lockWin;
        private TextBlock? _lockTimeLbl, _lockSubLbl, _lockIconLbl, _lockErrLbl, _lockTitleLbl;
        private Button? _lockPwBtn;
        private StackPanel? _lockPwPanel;
        private PasswordBox? _lockPwBox;

        private Window? _demoWin;
        private Image? _demoImage;

        private Window? _quickWin;
        private TextBlock? _quickStatusLbl;
        private Button? _quickHandBtn;
        private TextBox? _quickChatBox;

        private volatile bool _running = true;
        private volatile bool _adminConnected;
        private volatile bool _inDemo;
        private volatile bool _isLocked;
        private volatile bool _isPermLocked;
        private volatile int _streamMaxW = 960;
        private volatile int _streamQual = 74;
        private volatile int _streamDelayMs = 85;
        private volatile bool _reverseTrying;

        private bool _handRaised;
        private string _currentSignal = "";
        private string _adminLabel = "";
        private string? _pendingCliFile;
        private readonly List<string> _chatHistory = new();

        private TcpClient? _activeClient;
        private NetworkStream? _activeStream;
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private CancellationTokenSource? _sessionCts;
        private SD.Rectangle _monBounds = new(0, 0, 1920, 1080);

        private IntPtr _hwnd;
        private readonly Dictionary<int, string> _hotkeyActions = new();
        private readonly DispatcherTimer _lockTopTimer;

        public StudentApp(bool startInTray, string? cliFile)
        {
            _pendingCliFile = cliFile;
            CleanupLegacyVbs();
            _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClassroomPCManager");
            Directory.CreateDirectory(_dataDir);
            _settingsPath = Path.Combine(_dataDir, "student_settings.json");

            _cfg = LoadSettings();
            Lang.Current = _cfg.lang == "en" ? "en" : "ru";

            if (string.IsNullOrEmpty(_cfg.uid))
            {
                _cfg.uid = Guid.NewGuid().ToString("N")[..12];
                SaveSettings();
            }

            LoadRegistryLockState(out bool regPerm, out string regGh, out string regPh);
            _isPermLocked = _cfg.perm_locked || regPerm;
            if (string.IsNullOrEmpty(_cfg.global_pw_hash)) _cfg.global_pw_hash = regGh;
            if (string.IsNullOrEmpty(_cfg.pc_pw_hash)) _cfg.pc_pw_hash = regPh;

            if (!_cfg.autostart_init || _isPermLocked)
            {
                if (SetAutostart(true)) { _cfg.autostart_init = true; SaveSettings(); }
            }
            else if (IsAutostartEnabled()) SetAutostart(true);

            if (!_cfg.ctx_menu_init)
            {
                if (SetExplorerContextMenu(true)) { _cfg.ctx_menu_init = true; SaveSettings(); }
            }
            else if (IsExplorerContextMenuEnabled()) SetExplorerContextMenu(true);

            _localIps = GetLocalIps();

            _mainWin = new Window
            {
                Width = 710, Height = 605, MinWidth = 540, MinHeight = 470,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = BrushFromHex("#0f172a"), Foreground = Brushes.White,
                Icon = GetAppIconSource()
            };
            _mainWin.Closing += (_, e) => { e.Cancel = true; HideToTray(); };

            BuildMainUi();

            _hwnd = new WindowInteropHelper(_mainWin).EnsureHandle();
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            RegisterConfiguredHotkeys();

            InitTrayIcon();
            if (!startInTray) _mainWin.Show();

            _lockTopTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _lockTopTimer.Tick += (_, _) => KeepLockOnTop();
            _lockTopTimer.Start();

            Task.Run(UdpDiscoveryLoop);
            Task.Run(AnnounceLoop);
            Task.Run(TcpServerLoop);
            Task.Run(InternetConnectLoop);
            Task.Run(RelayConnectLoop);

            Log($"{Program.AppShort} C# v{Program.AppVersion} | IP: {string.Join(", ", _localIps)}");
            if (_isPermLocked) RunOnUi(() => OpenLockScreen(true));
        }

        private static ImageSource? GetAppIconSource()
        {
            try
            {
                string? exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    using var ico = SD.Icon.ExtractAssociatedIcon(exe);
                    if (ico != null) return Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                }
            }
            catch { }
            return null;
        }

        private void ToggleLanguage()
        {
            Lang.Current = Lang.Current == "ru" ? "en" : "ru";
            _cfg.lang = Lang.Current;
            SaveSettings();
            if (IsExplorerContextMenuEnabled()) SetExplorerContextMenu(true);
            BuildMainUi();
            RebuildTrayMenu();
        }

        private void BuildMainUi()
        {
            _mainWin.Title = $"{Program.AppName} — {Lang.T("RoleStudent")} (v{Program.AppVersion})";
            var root = new DockPanel();

            var header = new Border { Background = BrushFromHex("#1e293b"), Padding = new Thickness(14, 10, 14, 10) };
            var hdrGrid = new DockPanel();
            var langBtn = MakeBtn($"🌐 {Lang.Current.ToUpper()}", "#334155", ToggleLanguage, new Thickness(10, 0, 0, 0));
            DockPanel.SetDock(langBtn, Dock.Right);
            _statusBadge = new TextBlock
            {
                Text = _adminConnected ? $"{Lang.T("Connected")} ({_adminLabel})" : Lang.T("Waiting"),
                Foreground = BrushFromHex(_adminConnected ? "#60a5fa" : "#4ade80"),
                FontSize = 13, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_statusBadge, Dock.Right);
            hdrGrid.Children.Add(langBtn);
            hdrGrid.Children.Add(_statusBadge);
            hdrGrid.Children.Add(new TextBlock { Text = $"🖥️ {Program.AppName} (v{Program.AppVersion})", FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            header.Child = hdrGrid;
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var footer = new DockPanel { Margin = new Thickness(14, 10, 14, 12) };
            var btnHide = MakeBtn(Lang.T("HideBtn"), "#334155", HideToTray);
            var btnExit = MakeBtn(Lang.T("ExitBtn"), "#dc2626", ExitApp);
            DockPanel.SetDock(btnHide, Dock.Left);
            DockPanel.SetDock(btnExit, Dock.Right);
            footer.Children.Add(btnHide);
            footer.Children.Add(btnExit);
            footer.Children.Add(new TextBlock());
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            var body = new StackPanel { Margin = new Thickness(14, 10, 14, 0) };
            var infoCard = new Border { Background = BrushFromHex("#1e293b"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8) };
            var infoStack = new StackPanel();
            infoStack.Children.Add(new TextBlock { Text = $"{Lang.T("PcName")}: {Environment.MachineName}", Foreground = BrushFromHex("#cbd5e1"), FontSize = 13 });
            var ipRow = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            ipRow.Children.Add(new TextBlock { Text = $"IP: {string.Join(", ", _localIps)}", Foreground = BrushFromHex("#60a5fa"), FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            var btnNet = MakeBtn(Lang.T("Internet"), "#0284c7", OpenInternetSettings, new Thickness(6, 0, 0, 0));
            var btnCopyIp = MakeBtn(Lang.T("CopyIp"), "#2563eb", () => { Clipboard.SetText(_localIps[0]); Log($"IP {_localIps[0]} copied."); });
            DockPanel.SetDock(btnNet, Dock.Right);
            DockPanel.SetDock(btnCopyIp, Dock.Right);
            ipRow.Children.Add(btnNet);
            ipRow.Children.Add(btnCopyIp);
            infoStack.Children.Add(ipRow);

            _autostartChk = new CheckBox { Content = Lang.T("Autostart"), IsChecked = IsAutostartEnabled(), Foreground = BrushFromHex("#e2e8f0"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 4) };
            _autostartChk.Click += (_, _) => ToggleAutostartFromUi();
            infoStack.Children.Add(_autostartChk);

            _ctxMenuChk = new CheckBox { Content = Lang.T("CtxMenuChk"), IsChecked = IsExplorerContextMenuEnabled(), Foreground = BrushFromHex("#e2e8f0"), FontWeight = FontWeights.SemiBold };
            _ctxMenuChk.Click += (_, _) =>
            {
                bool st = _ctxMenuChk.IsChecked == true;
                if (!SetExplorerContextMenu(st)) _ctxMenuChk.IsChecked = IsExplorerContextMenuEnabled();
                else Log($"Explorer context menu: {(st ? "ON" : "OFF")}");
            };
            infoStack.Children.Add(_ctxMenuChk);
            infoCard.Child = infoStack;
            body.Children.Add(infoCard);

            var quickCard = new Border { Background = BrushFromHex("#1e293b"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 8) };
            var qRow = new DockPanel();
            var btnHk = MakeBtn(Lang.T("HotkeysBtn"), "#334155", OpenHotkeySettings, new Thickness(8, 0, 0, 0));
            DockPanel.SetDock(btnHk, Dock.Right);
            qRow.Children.Add(btnHk);
            qRow.Children.Add(MakeBtn($"{Lang.T("QuickPanelBtn")} ({_cfg.hotkeys.GetValueOrDefault("open_panel")})", "#d97706", OpenQuickPanel));
            quickCard.Child = qRow;
            body.Children.Add(quickCard);

            var actRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            actRow.Children.Add(MakeBtn(Lang.T("SendFileBtn"), "#16a34a", ChooseAndSendFile, new Thickness(0, 0, 6, 4)));
            actRow.Children.Add(MakeBtn(Lang.T("OpenPortsBtn"), "#0284c7", OpenFirewallPorts, new Thickness(0, 0, 6, 4)));
            actRow.Children.Add(MakeBtn(Lang.T("UpdateBtn"), "#7c3aed", () => Task.Run(() => CheckGithubUpdate(false)), new Thickness(0, 0, 6, 4)));
            actRow.Children.Add(MakeBtn(Lang.T("CopyLogBtn"), "#334155", () => Clipboard.SetText(_logBox.Text), new Thickness(0, 0, 6, 4)));
            body.Children.Add(actRow);
            DockPanel.SetDock(body, Dock.Top);
            root.Children.Add(body);

            var logPanel = new DockPanel { Margin = new Thickness(14, 0, 14, 0) };
            var logLbl = new TextBlock { Text = Lang.T("LogLabel"), Foreground = BrushFromHex("#94a3b8"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(logLbl, Dock.Top);
            logPanel.Children.Add(logLbl);
            _logBox = new TextBox
            {
                Background = BrushFromHex("#020617"), Foreground = BrushFromHex("#e2e8f0"),
                FontFamily = new FontFamily("Consolas"), FontSize = 11.5,
                IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(0), Padding = new Thickness(8),
                Text = string.Join("", _logHistory)
            };
            _logBox.ScrollToEnd();
            logPanel.Children.Add(_logBox);
            root.Children.Add(logPanel);
            _mainWin.Content = root;
        }

        // ==================== Красивое окно сообщения от учителя ====================
        private void ShowTeacherMessageWindow(string title, string text)
        {
            Native.MessageBeep(0x40);
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                Topmost = true, ShowInTaskbar = true, Width = 470, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };

            var card = new Border
            {
                Background = BrushFromHex("#0f172a"), BorderBrush = BrushFromHex("#3b82f6"),
                BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(14), Margin = new Thickness(12),
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.65, Color = Colors.Black }
            };

            var sp = new StackPanel();
            var hdr = new Border { Background = BrushFromHex("#1e293b"), CornerRadius = new CornerRadius(12, 12, 0, 0), Padding = new Thickness(16, 12, 14, 12), Cursor = Cursors.SizeAll };
            hdr.MouseLeftButtonDown += (_, _) => { try { w.DragMove(); } catch { } };
            var hDock = new DockPanel();
            var xBtn = new Button { Content = "✕", Background = Brushes.Transparent, Foreground = BrushFromHex("#94a3b8"), BorderThickness = new Thickness(0), FontSize = 14, FontWeight = FontWeights.Bold, Cursor = Cursors.Hand };
            xBtn.Click += (_, _) => w.Close();
            DockPanel.SetDock(xBtn, Dock.Right);
            hDock.Children.Add(xBtn);
            hDock.Children.Add(new TextBlock { Text = $"{title}  •  {DateTime.Now:HH:mm}", Foreground = BrushFromHex("#f8fafc"), FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            hdr.Child = hDock;
            sp.Children.Add(hdr);

            var bodyScroll = new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(18, 16, 18, 14) };
            bodyScroll.Content = new TextBlock { Text = text, Foreground = BrushFromHex("#f1f5f9"), FontSize = 15.5, TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
            sp.Children.Add(bodyScroll);

            var btns = new DockPanel { Margin = new Thickness(16, 4, 16, 16) };
            var okBtn = MakeBtn(Lang.T("MsgOkBtn"), "#16a34a", () => w.Close());
            var repBtn = MakeBtn(Lang.T("MsgReplyBtn"), "#2563eb", () => { w.Close(); OpenQuickPanel(); }, new Thickness(0, 0, 8, 0));
            DockPanel.SetDock(okBtn, Dock.Right);
            DockPanel.SetDock(repBtn, Dock.Right);
            btns.Children.Add(okBtn);
            btns.Children.Add(repBtn);
            btns.Children.Add(new TextBlock());
            sp.Children.Add(btns);

            w.KeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Escape or System.Windows.Input.Key.Enter) w.Close(); };
            card.Child = sp;
            w.Content = card;
            w.Show();
            w.Activate();
        }

        // ==================== Контекстное меню Проводника Windows (ПКМ по файлу) ====================
        private static bool IsExplorerContextMenuEnabled()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\*\shell\CPCManagerSendFile", false);
                return k != null;
            }
            catch { return false; }
        }

        private static bool SetExplorerContextMenu(bool enable)
        {
            try
            {
                const string baseKey = @"Software\Classes\*\shell\CPCManagerSendFile";
                if (enable)
                {
                    string exe = Environment.ProcessPath ?? "";
                    using var k = Registry.CurrentUser.CreateSubKey(baseKey);
                    k.SetValue("", Lang.Current == "en" ? "📤 Send to Teacher (CPC Manager)" : "📤 Отправить учителю (CPC Manager)");
                    k.SetValue("Icon", $"\"{exe}\",0");
                    using var cmd = k.CreateSubKey("command");
                    cmd.SetValue("", $"\"{exe}\" --send-file \"%1\"");
                }
                else
                {
                    Registry.CurrentUser.DeleteSubKeyTree(baseKey, false);
                }
                return true;
            }
            catch { return false; }
        }

        // ==================== Вспомогательные UI ====================
        private static SolidColorBrush BrushFromHex(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        private void RunOnUi(Action act) => _mainWin.Dispatcher.BeginInvoke(act);

        private static Button MakeBtn(string text, string hex, Action onClick, Thickness? margin = null)
        {
            var b = new Button
            {
                Content = text, Background = BrushFromHex(hex), Foreground = Brushes.White,
                BorderThickness = new Thickness(0), Padding = new Thickness(12, 6, 12, 6),
                FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand,
                Margin = margin ?? new Thickness(0)
            };
            b.Click += (_, _) => onClick();
            return b;
        }

        private void Log(string msg)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {msg}\n";
            _logHistory.Add(line);
            if (_logHistory.Count > 200) _logHistory.RemoveAt(0);
            RunOnUi(() => { _logBox.AppendText(line); _logBox.ScrollToEnd(); });
        }

        private void ShowToast(string text)
        {
            RunOnUi(() =>
            {
                var w = new Window
                {
                    WindowStyle = WindowStyle.None, Topmost = true, ShowInTaskbar = false,
                    Width = 340, Height = 82, Background = BrushFromHex("#1e293b"), ResizeMode = ResizeMode.NoResize,
                    Left = SystemParameters.WorkArea.Right - 356, Top = SystemParameters.WorkArea.Bottom - 98
                };
                var dp = new DockPanel();
                var bar = new Border { Width = 6, Background = BrushFromHex("#3b82f6") };
                DockPanel.SetDock(bar, Dock.Left);
                dp.Children.Add(bar);
                dp.Children.Add(new TextBlock { Text = text, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(12), VerticalAlignment = VerticalAlignment.Center });
                w.Content = dp;
                w.Show();
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                t.Tick += (_, _) => { t.Stop(); w.Close(); };
                t.Start();
            });
        }

        // ==================== Трей и Автозапуск ====================
        private void InitTrayIcon()
        {
            _trayIcon = new WinForms.NotifyIcon
            {
                Text = $"{Program.AppName} (v{Program.AppVersion})",
                Icon = GetTrayIcon("#22c55e"),
                Visible = true
            };
            RebuildTrayMenu();
            _trayIcon.DoubleClick += (_, _) => RunOnUi(ShowMainWindow);
        }

        private void RebuildTrayMenu()
        {
            if (_trayIcon == null) return;
            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add(Lang.T("TrayOpen"), null, (_, _) => RunOnUi(ShowMainWindow));
            menu.Items.Add(Lang.T("TrayQuick"), null, (_, _) => RunOnUi(OpenQuickPanel));
            menu.Items.Add(Lang.T("TraySend"), null, (_, _) => RunOnUi(ChooseAndSendFile));
            menu.Items.Add("-");
            menu.Items.Add(Lang.T("TrayExit"), null, (_, _) => RunOnUi(ExitApp));
            _trayIcon.ContextMenuStrip = menu;
        }

        private void UpdateTrayDot()
        {
            RunOnUi(() =>
            {
                if (_trayIcon == null) return;
                string c = _isLocked ? "#ef4444" : (_adminConnected ? "#3b82f6" : "#22c55e");
                _trayIcon.Icon = GetTrayIcon(c);
            });
        }

        private static SD.Icon GetTrayIcon(string dotHex)
        {
            try
            {
                string? exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    using var baseIco = SD.Icon.ExtractAssociatedIcon(exe);
                    if (baseIco != null)
                    {
                        using var bmp = baseIco.ToBitmap();
                        using var g = SD.Graphics.FromImage(bmp);
                        g.FillEllipse(new SD.SolidBrush(SD.ColorTranslator.FromHtml(dotHex)), bmp.Width - 13, bmp.Height - 13, 12, 12);
                        return SD.Icon.FromHandle(bmp.GetHicon());
                    }
                }
            }
            catch { }
            using var fb = new SD.Bitmap(32, 32);
            using var fg = SD.Graphics.FromImage(fb);
            fg.FillEllipse(new SD.SolidBrush(SD.ColorTranslator.FromHtml(dotHex)), 6, 6, 20, 20);
            return SD.Icon.FromHandle(fb.GetHicon());
        }

        private void HideToTray() => _mainWin.Hide();
        private void ShowMainWindow() { _mainWin.Show(); _mainWin.WindowState = WindowState.Normal; _mainWin.Activate(); }

        private void ExitApp()
        {
            if (_isPermLocked) { MessageBox.Show(Lang.T("ErrPermExit"), Program.AppShort, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            _running = false;
            UnregisterHotkeys();
            _sessionCts?.Cancel();
            if (_trayIcon != null) _trayIcon.Visible = false;
            Application.Current.Shutdown();
            Environment.Exit(0);
        }

        private static void CleanupLegacyVbs()
        {
            try { string v = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "ClassroomPCManager_Student.vbs"); if (File.Exists(v)) File.Delete(v); }
            catch { }
        }

        private static bool IsAutostartEnabled()
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false); return k?.GetValue("ClassroomPCManager_Student") != null; }
            catch { return false; }
        }

        private static bool SetAutostart(bool enable)
        {
            CleanupLegacyVbs();
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
                if (enable) k?.SetValue("ClassroomPCManager_Student", $"\"{Environment.ProcessPath}\" --tray");
                else k?.DeleteValue("ClassroomPCManager_Student", false);
                using var ak = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true);
                if (enable) ak?.SetValue("ClassroomPCManager_Student", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
                else ak?.DeleteValue("ClassroomPCManager_Student", false);
                return true;
            }
            catch { return false; }
        }

        private void ToggleAutostartFromUi()
        {
            bool target = _autostartChk.IsChecked == true;
            if (!target && _isPermLocked) { _autostartChk.IsChecked = true; return; }
            if (!SetAutostart(target)) _autostartChk.IsChecked = IsAutostartEnabled();
        }

        // ==================== Настройки и Реестр ====================
        private SettingsModel LoadSettings()
        {
            try { if (File.Exists(_settingsPath)) return JsonSerializer.Deserialize<SettingsModel>(File.ReadAllText(_settingsPath)) ?? new SettingsModel(); }
            catch { }
            return new SettingsModel();
        }

        private void SaveSettings()
        {
            try { File.WriteAllText(_settingsPath, JsonSerializer.Serialize(_cfg, new JsonSerializerOptions { WriteIndented = true })); }
            catch { }
        }

        private static void SaveRegistryLockState(bool perm, string gh, string ph)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(@"Software\ClassroomPCManager");
                k.SetValue("PermLocked", perm ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("GlobalPwHash", gh ?? "", RegistryValueKind.String);
                k.SetValue("PcPwHash", ph ?? "", RegistryValueKind.String);
            }
            catch { }
        }

        private static void LoadRegistryLockState(out bool perm, out string gh, out string ph)
        {
            perm = false; gh = ""; ph = "";
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\ClassroomPCManager", false);
                if (k != null)
                {
                    perm = Convert.ToInt32(k.GetValue("PermLocked", 0)) != 0;
                    gh = k.GetValue("GlobalPwHash", "")?.ToString() ?? "";
                    ph = k.GetValue("PcPwHash", "")?.ToString() ?? "";
                }
            }
            catch { }
        }

        private void PersistLockState(bool perm, string? gh = null, string? ph = null)
        {
            _isPermLocked = perm;
            if (gh != null) _cfg.global_pw_hash = gh;
            if (ph != null) _cfg.pc_pw_hash = ph;
            _cfg.perm_locked = perm;
            SaveSettings();
            SaveRegistryLockState(perm, _cfg.global_pw_hash, _cfg.pc_pw_hash);
            if (perm) { SetAutostart(true); RunOnUi(() => _autostartChk.IsChecked = IsAutostartEnabled()); }
        }

        private static string HashPassword(string pw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("CPC_SALT_v1:" + pw))).ToLowerInvariant();

        // ==================== Хоткеи ====================
        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY && _hotkeyActions.TryGetValue(wParam.ToInt32(), out string? action)) { handled = true; HandleHotkeyAction(action); }
            return IntPtr.Zero;
        }

        private void UnregisterHotkeys() { foreach (int id in _hotkeyActions.Keys.ToList()) Native.UnregisterHotKey(_hwnd, id); _hotkeyActions.Clear(); }

        private void RegisterConfiguredHotkeys()
        {
            UnregisterHotkeys();
            int id = 1;
            foreach (var kv in _cfg.hotkeys)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                var parts = kv.Value.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                uint mods = Native.MOD_NOREPEAT; byte vk = 0;
                foreach (var p in parts)
                {
                    if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) mods |= Native.MOD_CONTROL;
                    else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) mods |= Native.MOD_ALT;
                    else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods |= Native.MOD_SHIFT;
                    else if (Native.VkMap.TryGetValue(p, out byte v)) vk = v;
                }
                if (vk != 0 && Native.RegisterHotKey(_hwnd, id, mods, vk)) _hotkeyActions[id++] = kv.Key;
            }
        }

        private void HandleHotkeyAction(string action)
        {
            if (_isLocked) return;
            if (action == "open_panel") OpenQuickPanel();
            else if (action == "raise_hand") ToggleHandRaise(true);
            else if (action == "ask_question") SendStudentSignal("question", Lang.T("TxtQuestion"), true, true);
            else if (action == "report_problem") SendStudentSignal("problem", Lang.T("TxtProblem"), true, true);
        }

        // ==================== Экран блокировки ====================
        private void OpenLockScreen(bool perm)
        {
            _isLocked = true;
            if (perm) PersistLockState(true);
            UpdateTrayDot();

            if (_lockWin != null)
            {
                _lockIconLbl!.Text = _isPermLocked ? "🔐" : "🔒";
                _lockIconLbl.Foreground = BrushFromHex(_isPermLocked ? "#ef4444" : "#3b82f6");
                _lockTitleLbl!.Text = Lang.T("LockTitle");
                _lockSubLbl!.Text = _isPermLocked ? Lang.T("LockSubPerm") : Lang.T("LockSubTemp");
                return;
            }

            var vs = WinForms.SystemInformation.VirtualScreen;
            _lockWin = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowInTaskbar = false,
                Left = vs.Left, Top = vs.Top, Width = vs.Width, Height = vs.Height,
                Background = BrushFromHex("#0f172a"), Foreground = Brushes.White
            };
            _lockWin.Closing += (_, e) => { if (_isLocked) e.Cancel = true; };
            _lockWin.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.System && e.SystemKey == System.Windows.Input.Key.F4) { e.Handled = true; return; }
                if (!(_lockPwPanel?.Visibility == Visibility.Visible && _lockPwBox?.IsKeyboardFocusWithin == true)) e.Handled = true;
            };

            var root = new Canvas();
            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            _lockIconLbl = new TextBlock { Text = _isPermLocked ? "🔐" : "🔒", FontSize = 68, Foreground = BrushFromHex(_isPermLocked ? "#ef4444" : "#3b82f6"), HorizontalAlignment = HorizontalAlignment.Center };
            center.Children.Add(_lockIconLbl);
            _lockTitleLbl = new TextBlock { Text = Lang.T("LockTitle"), FontSize = 28, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 10, 0, 8), HorizontalAlignment = HorizontalAlignment.Center };
            center.Children.Add(_lockTitleLbl);
            _lockSubLbl = new TextBlock { Text = _isPermLocked ? Lang.T("LockSubPerm") : Lang.T("LockSubTemp"), FontSize = 15, Foreground = BrushFromHex("#94a3b8"), HorizontalAlignment = HorizontalAlignment.Center };
            center.Children.Add(_lockSubLbl);
            _lockTimeLbl = new TextBlock { Text = DateTime.Now.ToString("HH:mm:ss"), FontSize = 20, Foreground = BrushFromHex("#64748b"), Margin = new Thickness(0, 16, 0, 14), HorizontalAlignment = HorizontalAlignment.Center };
            center.Children.Add(_lockTimeLbl);

            _lockPwPanel = new StackPanel { Visibility = Visibility.Collapsed, Background = BrushFromHex("#1e293b"), Width = 300, Margin = new Thickness(0, 8, 0, 0) };
            var pwInner = new StackPanel { Margin = new Thickness(16) };
            pwInner.Children.Add(new TextBlock { Text = Lang.T("LockPwPrompt"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            _lockPwBox = new PasswordBox { Padding = new Thickness(6), FontSize = 14, Background = BrushFromHex("#0f172a"), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
            _lockErrLbl = new TextBlock { Foreground = BrushFromHex("#f87171"), FontSize = 12, Margin = new Thickness(0, 4, 0, 6) };
            void TryUnlock()
            {
                string ent = _lockPwBox.Password;
                if (string.IsNullOrEmpty(ent)) return;
                string h = HashPassword(ent);
                if ((!string.IsNullOrEmpty(_cfg.pc_pw_hash) && h == _cfg.pc_pw_hash) || (!string.IsNullOrEmpty(_cfg.global_pw_hash) && h == _cfg.global_pw_hash))
                {
                    PersistLockState(false); CloseLockScreen();
                }
                else { _lockErrLbl.Text = Lang.T("LockWrongPw"); _lockPwBox.Clear(); }
            }
            _lockPwBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) TryUnlock(); };
            pwInner.Children.Add(_lockPwBox); pwInner.Children.Add(_lockErrLbl);
            var pwBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            pwBtns.Children.Add(MakeBtn(Lang.T("LockUnlockBtn"), "#16a34a", TryUnlock, new Thickness(0, 0, 6, 0)));
            pwBtns.Children.Add(MakeBtn(Lang.T("LockHideBtn"), "#475569", () => _lockPwPanel.Visibility = Visibility.Collapsed));
            pwInner.Children.Add(pwBtns);
            _lockPwPanel.Children.Add(pwInner);

            _lockPwBtn = MakeBtn(Lang.T("LockPwBtn"), "#1e293b", () =>
            {
                if (string.IsNullOrEmpty(_cfg.pc_pw_hash) && string.IsNullOrEmpty(_cfg.global_pw_hash)) _lockErrLbl.Text = Lang.T("LockNoPw");
                _lockPwPanel.Visibility = _lockPwPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                if (_lockPwPanel.Visibility == Visibility.Visible) _lockPwBox.Focus();
            });
            center.Children.Add(_lockPwBtn);
            center.Children.Add(_lockPwPanel);

            var hostGrid = new Grid { Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight };
            hostGrid.Children.Add(new Border { Child = center, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
            Canvas.SetLeft(hostGrid, -vs.Left); Canvas.SetTop(hostGrid, -vs.Top);
            root.Children.Add(hostGrid);
            _lockWin.Content = root; _lockWin.Show(); _lockWin.Activate();
        }

        private void CloseLockScreen() { _isLocked = false; UpdateTrayDot(); _lockWin?.Close(); _lockWin = null; }

        private void KeepLockOnTop()
        {
            if (!_isLocked || _lockWin == null) return;
            _lockTimeLbl!.Text = DateTime.Now.ToString("HH:mm:ss");
            _lockWin.Topmost = true;
            if (_lockPwPanel?.Visibility != Visibility.Visible) _lockWin.Activate();
        }

        // ==================== Демо ====================
        private void OpenDemoWindow()
        {
            _inDemo = true;
            if (_demoWin != null) return;
            _demoWin = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowInTaskbar = false,
                Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight,
                Background = BrushFromHex("#0b0f19")
            };
            var dp = new DockPanel();
            var bar = new Border { Background = BrushFromHex("#1d4ed8"), Padding = new Thickness(8, 5, 8, 5) };
            bar.Child = new TextBlock { Text = Lang.T("DemoBanner"), Foreground = Brushes.White, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
            DockPanel.SetDock(bar, Dock.Top); dp.Children.Add(bar);
            _demoImage = new Image { Stretch = Stretch.Uniform };
            dp.Children.Add(_demoImage);
            _demoWin.Content = dp; _demoWin.Show();
        }

        private void CloseDemoWindow() { _inDemo = false; _demoWin?.Close(); _demoWin = null; _demoImage = null; }

        // ==================== Быстрая панель ученика ====================
        private void ToggleHandRaise(bool toast) => SendStudentSignal("hand", !_handRaised ? Lang.T("TxtHandUp") : Lang.T("TxtHandDown"), !_handRaised, toast);

        private void SendStudentSignal(string kind, string text, bool active, bool toast = false)
        {
            if (kind == "hand") _handRaised = active;
            else if (kind == "clear") { _handRaised = false; _currentSignal = ""; }
            else _currentSignal = active ? text : "";

            if (!string.IsNullOrEmpty(text) && kind != "clear")
            {
                _chatHistory.Add($"[{DateTime.Now:HH:mm}] {text}");
                if (_chatHistory.Count > 30) _chatHistory.RemoveAt(0);
            }
            RefreshQuickPanelUi();

            if (!_adminConnected || _activeStream == null) { ShowToast(Lang.T("ToastNoTeacher")); return; }
            _ = SendPacketAsync(_activeStream, (byte)'M', Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { kind, text, active })));
            if (toast) ShowToast($"{Lang.T("ToastSent")}\n{text}");
        }

        private void OpenQuickPanel()
        {
            if (_isLocked) return;
            if (_quickWin != null && _quickWin.IsVisible) { _quickWin.Activate(); RefreshQuickPanelUi(); return; }

            _quickWin = new Window
            {
                Title = $"{Lang.T("QuickTitle")} — {Program.AppShort}",
                Width = 480, Height = 550, ResizeMode = ResizeMode.NoResize, Topmost = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = BrushFromHex("#0f172a"), Foreground = Brushes.White, Icon = GetAppIconSource()
            };
            var dp = new DockPanel();
            var hdr = new Border { Background = BrushFromHex("#1e293b"), Padding = new Thickness(14, 10, 14, 10) };
            var hg = new DockPanel();
            var hkBtn = MakeBtn(Lang.T("HotkeysBtn"), "#334155", OpenHotkeySettings);
            DockPanel.SetDock(hkBtn, Dock.Right);
            hg.Children.Add(hkBtn);
            hg.Children.Add(new TextBlock { Text = Lang.T("QuickTitle"), FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            hdr.Child = hg; DockPanel.SetDock(hdr, Dock.Top); dp.Children.Add(hdr);

            var sendRow = new DockPanel { Margin = new Thickness(14, 8, 14, 12) };
            var msgTb = new TextBox { Background = BrushFromHex("#1e293b"), Foreground = Brushes.White, Padding = new Thickness(8, 6, 8, 6), BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 8, 0) };
            void DoSend() { string t = msgTb.Text.Trim(); if (!string.IsNullOrEmpty(t)) { msgTb.Clear(); SendStudentSignal("chat", t, true); } }
            msgTb.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) DoSend(); };
            var sendBtn = MakeBtn(Lang.T("SendBtn"), "#2563eb", DoSend);
            DockPanel.SetDock(sendBtn, Dock.Right);
            sendRow.Children.Add(sendBtn); sendRow.Children.Add(msgTb);
            DockPanel.SetDock(sendRow, Dock.Bottom); dp.Children.Add(sendRow);

            var topBody = new StackPanel { Margin = new Thickness(14, 8, 14, 6) };
            _quickStatusLbl = new TextBlock { FontSize = 13, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
            topBody.Children.Add(_quickStatusLbl);

            var grid = new UniformGrid { Columns = 2, Rows = 3 };
            _quickHandBtn = MakeBtn(Lang.T("HandRaise"), "#d97706", () => ToggleHandRaise(false), new Thickness(3));
            grid.Children.Add(_quickHandBtn);
            grid.Children.Add(MakeBtn(Lang.T("BtnQuestion"), "#2563eb", () => SendStudentSignal("question", Lang.T("TxtQuestion"), true), new Thickness(3)));
            grid.Children.Add(MakeBtn(Lang.T("BtnProblem"), "#dc2626", () => SendStudentSignal("problem", Lang.T("TxtProblem"), true), new Thickness(3)));
            grid.Children.Add(MakeBtn(Lang.T("BtnDone"), "#16a34a", () => SendStudentSignal("done", Lang.T("TxtDone"), true), new Thickness(3)));
            grid.Children.Add(MakeBtn(Lang.T("BtnLeave"), "#475569", () => SendStudentSignal("leave", Lang.T("TxtLeave"), true), new Thickness(3)));
            grid.Children.Add(MakeBtn(Lang.T("BtnReset"), "#334155", () => SendStudentSignal("clear", "", false), new Thickness(3)));
            topBody.Children.Add(grid);
            topBody.Children.Add(MakeBtn(Lang.T("SendFileBtn"), "#0284c7", ChooseAndSendFile, new Thickness(3, 6, 3, 2)));
            DockPanel.SetDock(topBody, Dock.Top); dp.Children.Add(topBody);

            _quickChatBox = new TextBox
            {
                Margin = new Thickness(14, 4, 14, 0), Background = BrushFromHex("#020617"), Foreground = BrushFromHex("#e2e8f0"),
                IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0), Padding = new Thickness(8)
            };
            dp.Children.Add(_quickChatBox);
            _quickWin.Content = dp; _quickWin.Show(); msgTb.Focus();
            RefreshQuickPanelUi();
        }

        private void RefreshQuickPanelUi()
        {
            if (_quickWin == null || !_quickWin.IsVisible) return;
            if (_quickStatusLbl != null)
            {
                if (!_adminConnected) { _quickStatusLbl.Text = Lang.T("QuickOff"); _quickStatusLbl.Foreground = BrushFromHex("#94a3b8"); }
                else if (_handRaised) { _quickStatusLbl.Text = Lang.T("QuickHand"); _quickStatusLbl.Foreground = BrushFromHex("#fbbf24"); }
                else if (!string.IsNullOrEmpty(_currentSignal)) { _quickStatusLbl.Text = $"{Lang.T("QuickActive")} {_currentSignal}"; _quickStatusLbl.Foreground = BrushFromHex("#60a5fa"); }
                else { _quickStatusLbl.Text = Lang.T("QuickOn"); _quickStatusLbl.Foreground = BrushFromHex("#4ade80"); }
            }
            if (_quickHandBtn != null) _quickHandBtn.Content = _handRaised ? Lang.T("HandLower") : Lang.T("HandRaise");
            if (_quickChatBox != null) { _quickChatBox.Text = string.Join("\n", _chatHistory); _quickChatBox.ScrollToEnd(); }
        }

        private void OpenHotkeySettings()
        {
            var win = new Window { Title = Lang.T("HkTitle"), Width = 500, Height = 330, Topmost = true, Background = BrushFromHex("#0f172a"), Foreground = Brushes.White, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new TextBlock { Text = Lang.T("HkDesc"), FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
            var map = new Dictionary<string, string> { ["open_panel"] = Lang.T("HkOpenPanel"), ["raise_hand"] = Lang.T("HkRaiseHand"), ["ask_question"] = Lang.T("HkQuestion"), ["report_problem"] = Lang.T("HkProblem") };
            foreach (var kv in map)
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var tb = new TextBox { Text = _cfg.hotkeys.GetValueOrDefault(kv.Key, ""), Width = 160, IsReadOnly = true, Background = BrushFromHex("#1e293b"), Foreground = BrushFromHex("#60a5fa"), FontWeight = FontWeights.Bold, Padding = new Thickness(6) };
                tb.PreviewKeyDown += (_, e) =>
                {
                    e.Handled = true;
                    var k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
                    if (k is System.Windows.Input.Key.LeftCtrl or System.Windows.Input.Key.RightCtrl or System.Windows.Input.Key.LeftAlt or System.Windows.Input.Key.RightAlt or System.Windows.Input.Key.LeftShift or System.Windows.Input.Key.RightShift) return;
                    var parts = new List<string>();
                    var mods = System.Windows.Input.Keyboard.Modifiers;
                    if (mods.HasFlag(System.Windows.Input.ModifierKeys.Control)) parts.Add("Ctrl");
                    if (mods.HasFlag(System.Windows.Input.ModifierKeys.Alt)) parts.Add("Alt");
                    if (mods.HasFlag(System.Windows.Input.ModifierKeys.Shift)) parts.Add("Shift");
                    parts.Add(k.ToString());
                    string combo = string.Join("+", parts);
                    _cfg.hotkeys[kv.Key] = combo; tb.Text = combo; SaveSettings(); RegisterConfiguredHotkeys();
                };
                var clr = MakeBtn("✕", "#475569", () => { _cfg.hotkeys[kv.Key] = ""; tb.Text = ""; SaveSettings(); RegisterConfiguredHotkeys(); }, new Thickness(4, 0, 0, 0));
                DockPanel.SetDock(clr, Dock.Right); DockPanel.SetDock(tb, Dock.Right);
                row.Children.Add(clr); row.Children.Add(tb);
                row.Children.Add(new TextBlock { Text = kv.Value, VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(row);
            }
            sp.Children.Add(MakeBtn(Lang.T("DoneBtn"), "#16a34a", () => win.Close(), new Thickness(0, 14, 0, 0)));
            win.Content = sp; win.ShowDialog();
        }

        private void OpenInternetSettings()
        {
            var win = new Window { Title = Lang.T("NetTitle"), Width = 470, Height = 365, ResizeMode = ResizeMode.NoResize, Background = BrushFromHex("#0f172a"), Foreground = Brushes.White, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            var sp = new StackPanel { Margin = new Thickness(16) };
            TextBox AddField(string lbl, string val)
            {
                sp.Children.Add(new TextBlock { Text = lbl, Foreground = BrushFromHex("#cbd5e1"), Margin = new Thickness(0, 6, 0, 2) });
                var tb = new TextBox { Text = val, Background = BrushFromHex("#1e293b"), Foreground = Brushes.White, Padding = new Thickness(6), BorderThickness = new Thickness(0) };
                sp.Children.Add(tb); return tb;
            }
            var eDir = AddField(Lang.T("NetDirect"), _cfg.direct_teacher);
            var eRel = AddField(Lang.T("NetRelay"), _cfg.relay_server);
            var eRoom = AddField(Lang.T("NetRoom"), _cfg.relay_room);
            var eSec = AddField(Lang.T("NetSecret"), _cfg.net_secret);
            sp.Children.Add(MakeBtn(Lang.T("SaveBtn"), "#16a34a", () =>
            {
                _cfg.direct_teacher = eDir.Text.Trim(); _cfg.relay_server = eRel.Text.Trim();
                _cfg.relay_room = string.IsNullOrWhiteSpace(eRoom.Text) ? "class1" : eRoom.Text.Trim();
                _cfg.net_secret = eSec.Text.Trim(); SaveSettings(); win.Close();
            }, new Thickness(0, 14, 0, 0)));
            win.Content = sp; win.ShowDialog();
        }

        // ==================== Сетевые циклы ====================
        private async Task UdpDiscoveryLoop()
        {
            using var udp = new UdpClient(Program.UdpPort);
            while (_running)
            {
                try
                {
                    var res = await udp.ReceiveAsync();
                    string txt = Encoding.UTF8.GetString(res.Buffer);
                    if (txt == "LANSCHOOL_SHOW" && IPAddress.IsLoopback(res.RemoteEndPoint.Address))
                        RunOnUi(ShowMainWindow);
                    else if (txt.StartsWith("LANSCHOOL_SENDFILE|") && IPAddress.IsLoopback(res.RemoteEndPoint.Address))
                    {
                        string fp = txt["LANSCHOOL_SENDFILE|".Length..];
                        if (File.Exists(fp))
                        {
                            if (_adminConnected) _ = Task.Run(() => SendFileToAdmin(fp, false));
                            else ShowToast(Lang.T("ToastNoTeacher"));
                        }
                    }
                    else if (txt == "LANSCHOOL_DISCOVER")
                    {
                        byte[] info = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { name = Environment.MachineName, uid = _cfg.uid, locked = _isLocked, perm_locked = _isPermLocked }));
                        await udp.SendAsync(info, info.Length, res.RemoteEndPoint);
                        if (!_adminConnected && !_reverseTrying)
                            _ = Task.Run(() => TryReverseConnect(res.RemoteEndPoint.Address.ToString()));
                    }
                }
                catch { await Task.Delay(200); }
            }
        }

        private async Task AnnounceLoop()
        {
            while (_running)
            {
                await Task.Delay(5000);
                if (_adminConnected) continue;
                try
                {
                    byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { @event = "student_online", name = Environment.MachineName, uid = _cfg.uid, locked = _isLocked, perm_locked = _isPermLocked }));
                    using var s = new UdpClient { EnableBroadcast = true };
                    await s.SendAsync(payload, payload.Length, "255.255.255.255", Program.TeacherHelloPort);
                }
                catch { }
            }
        }

        private async Task TryReverseConnect(string ip)
        {
            if (_reverseTrying || _adminConnected) return;
            _reverseTrying = true;
            try { await Task.Delay(700); if (_adminConnected || !_running) return; var c = new TcpClient { NoDelay = true }; await c.ConnectAsync(ip, Program.TeacherRevPort); StartSession(c, ip); }
            catch { }
            finally { _reverseTrying = false; }
        }

        private async Task TcpServerLoop()
        {
            var srv = new TcpListener(IPAddress.Any, Program.TcpPort);
            try { srv.Start(); } catch { return; }
            while (_running)
            {
                try { var c = await srv.AcceptTcpClientAsync(); c.NoDelay = true; StartSession(c, ((IPEndPoint)c.Client.RemoteEndPoint!).Address.ToString()); }
                catch { await Task.Delay(200); }
            }
        }

        private async Task InternetConnectLoop()
        {
            while (_running)
            {
                await Task.Delay(4000);
                if (_adminConnected || string.IsNullOrWhiteSpace(_cfg.direct_teacher)) continue;
                try
                {
                    var parts = _cfg.direct_teacher.Split(':');
                    string host = parts[0]; int port = parts.Length > 1 && int.TryParse(parts[1], out int p) ? p : Program.TeacherRevPort;
                    var c = new TcpClient { NoDelay = true }; await c.ConnectAsync(host, port);
                    StartSession(c, $"{host}:{port}");
                }
                catch { }
            }
        }

        private async Task RelayConnectLoop()
        {
            while (_running)
            {
                await Task.Delay(4000);
                if (_adminConnected || string.IsNullOrWhiteSpace(_cfg.relay_server)) continue;
                try
                {
                    var parts = _cfg.relay_server.Split(':');
                    string host = parts[0]; int port = parts.Length > 1 && int.TryParse(parts[1], out int p) ? p : 55558;
                    var c = new TcpClient { NoDelay = true }; await c.ConnectAsync(host, port);
                    var ns = c.GetStream();
                    await ns.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { role = "student", room = _cfg.relay_room, secret = _cfg.net_secret, uid = _cfg.uid, name = Environment.MachineName, ip = _localIps[0] }) + "\n"));
                    using var sr = new StreamReader(ns, Encoding.UTF8, false, 1024, true);
                    string? l1 = await sr.ReadLineAsync();
                    if (l1 == null || !JsonDocument.Parse(l1).RootElement.GetProperty("ok").GetBoolean()) { c.Close(); continue; }
                    if (await sr.ReadLineAsync() == null) { c.Close(); continue; }
                    StartSession(c, $"Relay({host})");
                }
                catch { }
            }
        }

        private void StartSession(TcpClient client, string adminLabel)
        {
            _sessionCts?.Cancel(); _activeClient?.Close();
            var cts = new CancellationTokenSource();
            _sessionCts = cts; _activeClient = client; _activeStream = client.GetStream();
            _adminConnected = true; _adminLabel = adminLabel;
            _streamMaxW = 960; _streamQual = 74; _streamDelayMs = 85;
            Log($"Connected: {adminLabel}");
            RunOnUi(() => { _statusBadge.Text = $"{Lang.T("Connected")} ({adminLabel})"; _statusBadge.Foreground = BrushFromHex("#60a5fa"); RefreshQuickPanelUi(); });
            UpdateTrayDot();
            _ = Task.Run(() => SessionLoop(client, _activeStream, adminLabel, cts.Token));
        }

        private async Task SessionLoop(TcpClient client, NetworkStream ns, string adminLabel, CancellationToken ct)
        {
            var inputQueue = new BlockingCollection<JsonElement>();
            _ = Task.Run(() =>
            {
                try
                {
                    foreach (var cmd in inputQueue.GetConsumingEnumerable(ct))
                    {
                        var act = cmd.GetProperty("cmd").GetString(); var cur = cmd;
                        if (act == "move")
                        {
                            while (inputQueue.TryTake(out var next))
                            {
                                if (next.GetProperty("cmd").GetString() == "move") cur = next;
                                else { ExecuteInput(cur); cur = next; break; }
                            }
                        }
                        ExecuteInput(cur);
                    }
                }
                catch { }
            }, ct);

            try
            {
                byte[] hello = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { name = Environment.MachineName, uid = _cfg.uid, local_ip = _localIps[0], locked = _isLocked, perm_locked = _isPermLocked, secret = _cfg.net_secret }));
                await SendPacketAsync(ns, (byte)'H', hello);
            }
            catch { }

            if (!string.IsNullOrEmpty(_pendingCliFile) && File.Exists(_pendingCliFile))
            {
                string fp = _pendingCliFile; _pendingCliFile = null;
                _ = Task.Run(() => SendFileToAdmin(fp, false), ct);
            }

            _ = Task.Run(() => StreamScreenLoop(ns, ct), ct);

            try
            {
                while (!ct.IsCancellationRequested && _running)
                {
                    var (ptype, payload) = await ReadPacketAsync(ns, ct);
                    if (ptype == 0) break;
                    if (ptype == (byte)'C')
                    {
                        using var doc = JsonDocument.Parse(payload);
                        var root = doc.RootElement.Clone();
                        string? act = root.GetProperty("cmd").GetString();
                        if (act is "move" or "mouse_down" or "mouse_up" or "click" or "scroll" or "key") inputQueue.Add(root, ct);
                        else HandleCommand(root, ns);
                    }
                    else if (ptype == (byte)'D' && _inDemo && _demoImage != null)
                    {
                        using var ms = new MemoryStream(payload);
                        var bi = new BitmapImage();
                        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit(); bi.Freeze();
                        RunOnUi(() => { if (_demoImage != null) _demoImage.Source = bi; });
                    }
                    else if (ptype == (byte)'T') ReceiveFile(payload);
                }
            }
            catch { }
            finally
            {
                inputQueue.CompleteAdding();
                if (_activeClient == client)
                {
                    _adminConnected = false; _activeClient = null; _activeStream = null;
                    RunOnUi(() => { CloseDemoWindow(); if (!_isPermLocked) CloseLockScreen(); _statusBadge.Text = Lang.T("Waiting"); _statusBadge.Foreground = BrushFromHex("#4ade80"); RefreshQuickPanelUi(); });
                    UpdateTrayDot();
                }
                try { client.Close(); } catch { }
            }
        }

        private async Task StreamScreenLoop(NetworkStream ns, CancellationToken ct)
        {
            var jpegCodec = SDI.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == SDI.ImageFormat.Jpeg.Guid);
            int lastHash = 0; long lastSentTick = 0;
            while (!ct.IsCancellationRequested && _running)
            {
                if (_inDemo) { await Task.Delay(250, ct); continue; }
                var sw = Stopwatch.StartNew();
                try
                {
                    var bounds = WinForms.Screen.PrimaryScreen!.Bounds;
                    _monBounds = bounds;
                    using var bmp = new SD.Bitmap(bounds.Width, bounds.Height, SDI.PixelFormat.Format24bppRgb);
                    using (var g = SD.Graphics.FromImage(bmp)) { g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size); DrawCursor(g, bounds.Left, bounds.Top); }
                    int curHash = QuickFrameHash(bmp);
                    long now = Environment.TickCount64;
                    if (curHash != lastHash || now - lastSentTick > 600)
                    {
                        lastHash = curHash; lastSentTick = now;
                        int maxW = _streamMaxW;
                        using var outBmp = bmp.Width > maxW ? new SD.Bitmap(bmp, new SD.Size(maxW, (int)(bmp.Height * ((double)maxW / bmp.Width)))) : bmp;
                        using var ms = new MemoryStream();
                        using var ep = new SDI.EncoderParameters(1);
                        ep.Param[0] = new SDI.EncoderParameter(SDI.Encoder.Quality, (long)_streamQual);
                        outBmp.Save(ms, jpegCodec, ep);
                        await SendPacketAsync(ns, (byte)'F', ms.ToArray());
                    }
                }
                catch { break; }
                int wait = _streamDelayMs - (int)sw.ElapsedMilliseconds;
                if (wait > 2) await Task.Delay(wait, ct);
            }
        }

        private static unsafe int QuickFrameHash(SD.Bitmap bmp)
        {
            var data = bmp.LockBits(new SD.Rectangle(0, 0, bmp.Width, bmp.Height), SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format24bppRgb);
            try
            {
                int hash = 17;
                byte* p = (byte*)data.Scan0;
                int total = Math.Abs(data.Stride) * bmp.Height;
                for (int i = 0; i < total; i += 257) hash = hash * 31 + p[i];
                return hash;
            }
            finally { bmp.UnlockBits(data); }
        }

        private static void DrawCursor(SD.Graphics g, int monLeft, int monTop)
        {
            var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf<Native.CURSORINFO>() };
            if (!Native.GetCursorInfo(ref ci) || (ci.flags & 1) == 0) return;
            int hx = 0, hy = 0;
            if (Native.GetIconInfo(ci.hCursor, out var ii))
            {
                hx = ii.xHotspot; hy = ii.yHotspot;
                if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
            }
            IntPtr hdc = g.GetHdc();
            try { Native.DrawIconEx(hdc, ci.ptScreenPos.X - monLeft - hx, ci.ptScreenPos.Y - monTop - hy, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3); }
            finally { g.ReleaseHdc(hdc); }
        }

        private void ExecuteInput(JsonElement cmd)
        {
            try
            {
                string? act = cmd.GetProperty("cmd").GetString();
                if (act == "move")
                {
                    Native.SetCursorPos(_monBounds.Left + (int)(cmd.GetProperty("x").GetDouble() * _monBounds.Width), _monBounds.Top + (int)(cmd.GetProperty("y").GetDouble() * _monBounds.Height));
                }
                else if (act is "mouse_down" or "mouse_up")
                {
                    Native.SetCursorPos(_monBounds.Left + (int)(cmd.GetProperty("x").GetDouble() * _monBounds.Width), _monBounds.Top + (int)(cmd.GetProperty("y").GetDouble() * _monBounds.Height));
                    string btn = cmd.GetProperty("btn").GetString() ?? "left";
                    uint flag = (btn, act) switch
                    {
                        ("left", "mouse_down") => 0x0002, ("left", "mouse_up") => 0x0004,
                        ("right", "mouse_down") => 0x0008, ("right", "mouse_up") => 0x0010,
                        ("middle", "mouse_down") => 0x0020, ("middle", "mouse_up") => 0x0040, _ => 0
                    };
                    if (flag != 0) Native.mouse_event(flag, 0, 0, 0, UIntPtr.Zero);
                }
                else if (act == "scroll") Native.mouse_event(0x0800, 0, 0, cmd.GetProperty("delta").GetInt32(), UIntPtr.Zero);
                else if (act == "key")
                {
                    string ks = cmd.GetProperty("keysym").GetString() ?? "", ch = cmd.GetProperty("char").GetString() ?? "";
                    int kc = cmd.TryGetProperty("keycode", out var kcEl) ? kcEl.GetInt32() : 0;
                    bool ctrl = cmd.TryGetProperty("ctrl", out var cEl) && cEl.GetBoolean();
                    bool alt = cmd.TryGetProperty("alt", out var aEl) && aEl.GetBoolean();
                    bool shift = cmd.TryGetProperty("shift", out var sEl) && sEl.GetBoolean();
                    if (ctrl || alt) { byte vk = Native.VkMap.TryGetValue(ks, out byte v) ? v : (kc is >= 32 and <= 126 ? (byte)kc : (byte)0); if (vk != 0) Native.SendVk(vk, ctrl, alt, shift); }
                    else if (Native.VkMap.TryGetValue(ks, out byte spVk) && ks.Length > 1) Native.SendVk(spVk, false, false, shift);
                    else if (ch.Length == 1 && !char.IsControl(ch[0])) Native.SendUnicodeChar(ch[0]);
                }
            }
            catch { }
        }

        private void HandleCommand(JsonElement cmd, NetworkStream ns)
        {
            string? act = cmd.GetProperty("cmd").GetString();
            if (act == "msg")
            {
                string txt = cmd.GetProperty("text").GetString() ?? "";
                string title = cmd.TryGetProperty("title", out var t) ? t.GetString() ?? Lang.T("MsgTeacherHdr") : Lang.T("MsgTeacherHdr");
                _chatHistory.Add($"[{DateTime.Now:HH:mm}] {txt}");
                RunOnUi(() => { RefreshQuickPanelUi(); ShowTeacherMessageWindow(title, txt); });
            }
            else if (act == "clear_hand") { _handRaised = false; _currentSignal = ""; RunOnUi(RefreshQuickPanelUi); ShowToast(Lang.T("ToastAccepted")); }
            else if (act == "sync_passwords")
            {
                string gh = cmd.TryGetProperty("global_pw_hash", out var gEl) ? gEl.GetString() ?? "" : _cfg.global_pw_hash;
                string ph = cmd.TryGetProperty("pc_pw_hash", out var pEl) ? pEl.GetString() ?? "" : _cfg.pc_pw_hash;
                PersistLockState(_isPermLocked, gh, ph);
            }
            else if (act == "lock")
            {
                bool perm = cmd.TryGetProperty("perm", out var p) && p.GetBoolean();
                bool finalPerm = perm || _isPermLocked;
                string? gh = cmd.TryGetProperty("global_pw_hash", out var gEl) ? gEl.GetString() : null;
                string? ph = cmd.TryGetProperty("pc_pw_hash", out var pcEl) ? pcEl.GetString() : null;
                if (finalPerm || gh != null || ph != null) PersistLockState(finalPerm, gh, ph);
                RunOnUi(() => OpenLockScreen(finalPerm));
            }
            else if (act == "unlock")
            {
                bool onlyTemp = cmd.TryGetProperty("only_temp", out var o) && o.GetBoolean();
                if (!(onlyTemp && _isPermLocked)) { PersistLockState(false); RunOnUi(CloseLockScreen); }
            }
            else if (act == "demo_start") RunOnUi(OpenDemoWindow);
            else if (act == "demo_stop") RunOnUi(CloseDemoWindow);
            else if (act == "quality")
            {
                bool high = cmd.TryGetProperty("high", out var h) && h.GetBoolean();
                if (high) { _streamMaxW = 1440; _streamQual = 78; _streamDelayMs = 30; }
                else if (cmd.TryGetProperty("max_w", out var mw)) { _streamMaxW = mw.GetInt32(); _streamQual = cmd.TryGetProperty("qual", out var q) ? q.GetInt32() : 74; _streamDelayMs = cmd.TryGetProperty("dt", out var dt) ? dt.GetInt32() : 80; }
                else { _streamMaxW = 960; _streamQual = 72; _streamDelayMs = 85; }
            }
            else if (act == "take_screenshot") _ = Task.Run(() => SendHdScreenshot(ns));
            else if (act == "list_dir") _ = Task.Run(() => SendDirListing(cmd.GetProperty("path").GetString() ?? "__DESKTOP__", ns));
            else if (act == "get_file") { string f = cmd.GetProperty("path").GetString() ?? ""; if (File.Exists(f)) _ = Task.Run(() => SendFileToAdmin(f, true)); }
            else if (act == "url") Process.Start(new ProcessStartInfo(cmd.GetProperty("url").GetString() ?? "") { UseShellExecute = true });
            else if (act == "run") Process.Start(new ProcessStartInfo("cmd.exe", $"/c start \"\" \"{cmd.GetProperty("target").GetString()}\"") { CreateNoWindow = true });
            else if (act == "power") { string mode = cmd.GetProperty("mode").GetString() ?? ""; Process.Start(new ProcessStartInfo("shutdown", mode == "shutdown" ? "/s /t 5" : mode == "reboot" ? "/r /t 5" : "/l") { CreateNoWindow = true }); }
            else if (act == "paste_text") { string txt = cmd.GetProperty("text").GetString() ?? ""; RunOnUi(() => { Clipboard.SetText(txt); Native.SendVk((byte)'V', ctrl: true); }); }
            else if (act == "update_github") _ = Task.Run(() => CheckGithubUpdate(true));
        }

        // ==================== Файлы, Скрины, Порты, Обновление ====================
        private void ChooseAndSendFile()
        {
            if (!_adminConnected) { ShowToast(Lang.T("ToastNoTeacher")); return; }
            var dlg = new WinForms.OpenFileDialog();
            if (dlg.ShowDialog() == WinForms.DialogResult.OK) _ = Task.Run(() => SendFileToAdmin(dlg.FileName, false));
        }

        private async Task SendFileToAdmin(string path, bool requested)
        {
            if (_activeStream == null) return;
            try
            {
                byte[] raw = await File.ReadAllBytesAsync(path);
                byte[] meta = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { name = Path.GetFileName(path), requested }));
                byte[] pkt = new byte[4 + meta.Length + raw.Length];
                BitConverter.GetBytes(IPAddress.HostToNetworkOrder(meta.Length)).CopyTo(pkt, 0);
                meta.CopyTo(pkt, 4); raw.CopyTo(pkt, 4 + meta.Length);
                await SendPacketAsync(_activeStream, (byte)'U', pkt);
                Log($"Sent file: {Path.GetFileName(path)}");
                if (!requested) ShowToast($"{Lang.T("ToastFileSent")}\n{Path.GetFileName(path)}");
            }
            catch (Exception ex) { Log($"Send error: {ex.Message}"); }
        }

        private void ReceiveFile(byte[] payload)
        {
            try
            {
                int hlen = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(payload, 0));
                var meta = JsonDocument.Parse(Encoding.UTF8.GetString(payload, 4, hlen)).RootElement;
                string fname = Path.GetFileName(meta.GetProperty("name").GetString() ?? "file.bin");
                bool open = meta.TryGetProperty("open", out var o) && o.GetBoolean();
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "FromAdmin");
                Directory.CreateDirectory(dir);
                string dst = Path.Combine(dir, fname);
                using (var fs = File.Create(dst)) fs.Write(payload, 4 + hlen, payload.Length - 4 - hlen);
                ShowToast($"{Lang.T("ToastFileRecv")}\n{fname}");
                if (open) Process.Start(new ProcessStartInfo(dst) { UseShellExecute = true });
            }
            catch { }
        }

        private async Task SendHdScreenshot(NetworkStream ns)
        {
            var b = WinForms.Screen.PrimaryScreen!.Bounds;
            using var bmp = new SD.Bitmap(b.Width, b.Height);
            using (var g = SD.Graphics.FromImage(bmp)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
            using var ms = new MemoryStream();
            var codec = SDI.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == SDI.ImageFormat.Jpeg.Guid);
            using var ep = new SDI.EncoderParameters(1);
            ep.Param[0] = new SDI.EncoderParameter(SDI.Encoder.Quality, 95L);
            bmp.Save(ms, codec, ep);
            await SendPacketAsync(ns, (byte)'S', ms.ToArray());
        }

        private async Task SendDirListing(string req, NetworkStream ns)
        {
            var items = new List<object>(); string resolved = req; string? err = null;
            try
            {
                if (req == "__DESKTOP__") resolved = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                else if (req == "__DOWNLOADS__") resolved = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                else if (req == "__DOCS__") resolved = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                else if (req == "__DRIVES__") foreach (var d in DriveInfo.GetDrives()) items.Add(new { name = d.Name, dir = true, size = 0L });
                if (resolved != "__DRIVES__")
                {
                    foreach (var d in Directory.GetDirectories(resolved)) items.Add(new { name = Path.GetFileName(d), dir = true, size = 0L });
                    foreach (var f in Directory.GetFiles(resolved)) items.Add(new { name = Path.GetFileName(f), dir = false, size = new FileInfo(f).Length });
                }
            }
            catch (Exception ex) { err = ex.Message; }
            await SendPacketAsync(ns, (byte)'L', Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { path = resolved, items, error = err })));
        }

        private void OpenFirewallPorts()
        {
            string exe = Environment.ProcessPath ?? "";
            string cmds = $"/c netsh advfirewall firewall add rule name=\"CPC_Student_TCP\" dir=in action=allow protocol=TCP localport={Program.TcpPort} profile=any & " +
                          $"netsh advfirewall firewall add rule name=\"CPC_Student_UDP\" dir=in action=allow protocol=UDP localport={Program.UdpPort} profile=any & " +
                          $"netsh advfirewall firewall add rule name=\"CPC_Student_App\" dir=in action=allow program=\"{exe}\" profile=any";
            try { Process.Start(new ProcessStartInfo("cmd.exe", cmds) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }); Log("Firewall updated."); }
            catch (Exception ex) { Log($"Firewall error: {ex.Message}"); }
        }

        private async Task CheckGithubUpdate(bool silent)
        {
            try
            {
                using var http = new HttpClient();
                http.DefaultRequestHeaders.UserAgent.ParseAdd("CPCManagerUpdater");
                string json = await http.GetStringAsync($"https://api.github.com/repos/{_cfg.github_repo}/releases/latest");
                using var doc = JsonDocument.Parse(json);
                string tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "0.0.0";
                if (Version.TryParse(tag, out var vn) && Version.TryParse(Program.AppVersion, out var vc) && vn <= vc)
                {
                    if (!silent) RunOnUi(() => MessageBox.Show($"{Lang.T("UpdLatest")} (v{Program.AppVersion})."));
                    return;
                }
                string? url = null;
                foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
                    if (a.GetProperty("name").GetString()?.Equals("student_agent.exe", StringComparison.OrdinalIgnoreCase) == true)
                        url = a.GetProperty("browser_download_url").GetString();
                if (url == null) return;
                if (silent || MessageBox.Show(string.Format(Lang.T("UpdAvail"), tag), Program.AppShort, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    byte[] data = await http.GetByteArrayAsync(url);
                    string cur = Environment.ProcessPath!, nxt = Path.Combine(_dataDir, "student_new.exe");
                    await File.WriteAllBytesAsync(nxt, data);
                    string bat = Path.Combine(Path.GetTempPath(), "upd_cpc_s.bat");
                    File.WriteAllText(bat, $"@echo off\n:l\nping -n 2 127.0.0.1 >nul\nmove /Y \"{nxt}\" \"{cur}\" >nul 2>&1\nif errorlevel 1 goto l\nstart \"\" \"{cur}\" {(silent ? "--tray" : "")}\ndel \"%~f0\"\n");
                    Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{bat}\"") { CreateNoWindow = true });
                    Environment.Exit(0);
                }
            }
            catch (Exception ex) { Log($"Update error: {ex.Message}"); }
        }

        private async Task SendPacketAsync(NetworkStream ns, byte ptype, byte[] data)
        {
            byte[] header = new byte[5];
            BitConverter.GetBytes(IPAddress.HostToNetworkOrder(data.Length + 1)).CopyTo(header, 0);
            header[4] = ptype;
            await _sendLock.WaitAsync();
            try { await ns.WriteAsync(header); if (data.Length > 0) await ns.WriteAsync(data); }
            finally { _sendLock.Release(); }
        }

        private static async Task<(byte, byte[])> ReadPacketAsync(NetworkStream ns, CancellationToken ct)
        {
            byte[] lenBuf = await ReadExactAsync(ns, 4, ct);
            if (lenBuf.Length == 0) return (0, Array.Empty<byte>());
            int total = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(lenBuf, 0));
            byte[] payload = await ReadExactAsync(ns, total, ct);
            if (payload.Length == 0) return (0, Array.Empty<byte>());
            return (payload[0], payload[1..]);
        }

        private static async Task<byte[]> ReadExactAsync(NetworkStream ns, int n, CancellationToken ct)
        {
            byte[] buf = new byte[n]; int read = 0;
            while (read < n) { int r = await ns.ReadAsync(buf.AsMemory(read, n - read), ct); if (r == 0) return Array.Empty<byte>(); read += r; }
            return buf;
        }

        private static string[] GetLocalIps()
        {
            var list = new List<string>();
            try { foreach (var a in Dns.GetHostEntry(Dns.GetHostName()).AddressList) if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) list.Add(a.ToString()); }
            catch { }
            return list.Count > 0 ? list.ToArray() : new[] { "127.0.0.1" };
        }
    }
}