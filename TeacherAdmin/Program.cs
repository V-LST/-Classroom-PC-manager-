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
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;
using WinForms = System.Windows.Forms;

namespace TeacherAdmin
{
    public static class Native
    {
        [DllImport("user32.dll")] public static extern bool GetCursorInfo(ref CURSORINFO pci);
        [DllImport("user32.dll")] public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
        [DllImport("user32.dll")] public static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyHeight, int istepIfAniCur, IntPtr hbrFlickerFreeDraw, int diFlags);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] public static extern bool MessageBeep(uint uType);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? cls, string title);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT ptScreenPos; }
        [StructLayout(LayoutKind.Sequential)] public struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
    }

    public class SettingsModel
    {
        public string teacher_pw_hash { get; set; } = "";
        public string global_unlock_pw_hash { get; set; } = "";
        public string net_secret { get; set; } = "";
        public string relay_server { get; set; } = "";
        public string relay_room { get; set; } = "class1";
        public string github_repo { get; set; } = "V-LST/-Classroom-PC-manager-";
        public bool dark_theme { get; set; } = true;
    }

    public class PcSavedModel
    {
        public string? key { get; set; } = "";
        public string? ip { get; set; } = "";
        public string? name { get; set; } = "PC";
        public string? custom_name { get; set; }
        public string? uid { get; set; } = "";
        public string? unlock_pw_hash { get; set; } = "";
    }

    public class ProfilePcEntry
    {
        public string custom_name { get; set; } = "";
        public bool visible { get; set; } = true;
        public string unlock_pw_hash { get; set; } = "";
    }

    public class ProfilesFileModel
    {
        public string active { get; set; } = "По умолчанию";
        public Dictionary<string, Dictionary<string, ProfilePcEntry>> profiles { get; set; } = new() { ["По умолчанию"] = new() };
    }

    public class FavItem
    {
        public string name { get; set; } = "";
        public string target { get; set; } = "";
        public bool pinned { get; set; }
    }

    public class StudentMsgItem
    {
        public string pc_key { get; set; } = "";
        public string name { get; set; } = "";
        public string ip { get; set; } = "";
        public string kind { get; set; } = "";
        public string text { get; set; } = "";
        public string time { get; set; } = "";
    }

    public class RemotePC
    {
        public string Key { get; set; }
        public string Ip { get; set; }
        public string Name { get; set; }
        public string? CustomName { get; set; }
        public string Uid { get; set; }
        public string UnlockPwHash { get; set; }
        public bool Connected { get; set; }
        public bool Connecting { get; set; }
        public bool Locked { get; set; }
        public bool PermLocked { get; set; }
        public bool Demo { get; set; }
        public bool Selected { get; set; } = true;
        public bool Visible { get; set; } = true;
        public StudentMsgItem? Alert { get; set; }

        public TcpClient? Client { get; set; }
        public NetworkStream? Stream { get; set; }
        public SemaphoreSlim SendLock { get; } = new(1, 1);

        public volatile byte[]? LatestFrame;
        public volatile bool FrameDirty;

        public Border? CardBorder;
        public Image? PreviewImg;
        public TextBlock? PreviewPlaceholder;
        public TextBlock? StatusLbl;
        public TextBlock? AlertLbl;
        public TextBlock? SideStatusLbl;
        public Button? LockBtn;
        public CheckBox? SelectChk;

        public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? Name : CustomName!;
        public string ProfileId => string.IsNullOrEmpty(Uid) ? Key : Uid;

        public RemotePC(string key, string ip, string name = "PC", string? customName = null, string uid = "", string pwHash = "")
        {
            Key = key ?? "";
            Ip = ip ?? "";
            Name = string.IsNullOrWhiteSpace(name) ? "PC" : name;
            CustomName = customName;
            Uid = uid ?? "";
            UnlockPwHash = pwHash ?? "";
        }
    }

    public class EmbeddedRelayServer
    {
        private readonly Action<string> _log;
        private TcpListener? _srv;
        private volatile bool _running;
        private readonly object _lk = new();
        private readonly Dictionary<(string, string), TcpClient> _teachers = new();
        private readonly Dictionary<string, (TcpClient student, ManualResetEventSlim ev, TcpClient? teacherData)> _pending = new();

        public bool IsRunning => _running;
        public EmbeddedRelayServer(Action<string> log) => _log = log;

        public bool Start(int port, out string err)
        {
            err = "";
            if (_running) return true;
            try
            {
                _srv = new TcpListener(IPAddress.Any, port);
                _srv.Start();
                _running = true;
                Task.Run(AcceptLoop);
                _log($"Встроенный Relay-сервер запущен на порту {port}.");
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }

        public void Stop()
        {
            _running = false;
            try { _srv?.Stop(); } catch { }
            _srv = null;
            lock (_lk)
            {
                foreach (var t in _teachers.Values) try { t.Close(); } catch { }
                _teachers.Clear();
                _pending.Clear();
            }
            _log("Встроенный Relay-сервер остановлен.");
        }

        private async Task AcceptLoop()
        {
            while (_running && _srv != null)
            {
                try { var c = await _srv.AcceptTcpClientAsync(); _ = Task.Run(() => HandleClient(c)); }
                catch { break; }
            }
        }

        private async Task HandleClient(TcpClient sock)
        {
            sock.NoDelay = true;
            try
            {
                var ns = sock.GetStream();
                using var sr = new StreamReader(ns, Encoding.UTF8, false, 1024, true);
                string? line = await sr.ReadLineAsync();
                if (string.IsNullOrEmpty(line)) { sock.Close(); return; }
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                string role = root.GetProperty("role").GetString() ?? "";
                string room = root.TryGetProperty("room", out var r) ? r.GetString() ?? "class1" : "class1";
                string secret = root.TryGetProperty("secret", out var s) ? s.GetString() ?? "" : "";

                if (role == "teacher")
                {
                    var key = (room, secret);
                    TcpClient? old;
                    lock (_lk) { _teachers.TryGetValue(key, out old); _teachers[key] = sock; }
                    try { old?.Close(); } catch { }
                    byte[] buf = new byte[1024];
                    while (_running && await ns.ReadAsync(buf) > 0) { }
                    lock (_lk) { if (_teachers.TryGetValue(key, out var cur) && cur == sock) _teachers.Remove(key); }
                }
                else if (role == "student")
                {
                    TcpClient? tSock;
                    lock (_lk) { _teachers.TryGetValue((room, secret), out tSock); }
                    if (tSock == null) { await ns.WriteAsync(Encoding.UTF8.GetBytes("{\"ok\":false}\n")); sock.Close(); return; }

                    string cid = Guid.NewGuid().ToString("N")[..12];
                    var ev = new ManualResetEventSlim(false);
                    lock (_lk) _pending[cid] = (sock, ev, null);
                    await ns.WriteAsync(Encoding.UTF8.GetBytes("{\"ok\":true}\n"));

                    string notify = JsonSerializer.Serialize(new
                    {
                        @event = "student",
                        conn_id = cid,
                        uid = root.TryGetProperty("uid", out var u) ? u.GetString() ?? cid : cid,
                        name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "Student" : "Student",
                        ip = root.TryGetProperty("ip", out var i) ? i.GetString() ?? "Internet" : "Internet"
                    }) + "\n";
                    await tSock.GetStream().WriteAsync(Encoding.UTF8.GetBytes(notify));

                    if (!ev.Wait(15000)) { lock (_lk) _pending.Remove(cid); sock.Close(); return; }
                    TcpClient? tData;
                    lock (_lk) { tData = _pending.TryGetValue(cid, out var ent) ? ent.teacherData : null; _pending.Remove(cid); }
                    if (tData == null) { sock.Close(); return; }
                    await ns.WriteAsync(Encoding.UTF8.GetBytes("{\"go\":true}\n"));

                    _ = Task.Run(() => Pipe(ns, tData.GetStream(), sock, tData));
                    _ = Task.Run(() => Pipe(tData.GetStream(), ns, tData, sock));
                }
                else if (role == "teacher_attach")
                {
                    string cid = root.GetProperty("conn_id").GetString() ?? "";
                    bool ok = false;
                    lock (_lk)
                    {
                        if (_pending.TryGetValue(cid, out var ent))
                        {
                            _pending[cid] = (ent.student, ent.ev, sock);
                            ent.ev.Set();
                            ok = true;
                        }
                    }
                    if (!ok) sock.Close();
                }
            }
            catch { try { sock.Close(); } catch { } }
        }

        private static async Task Pipe(NetworkStream src, NetworkStream dst, TcpClient c1, TcpClient c2)
        {
            byte[] buf = new byte[65536];
            try { int r; while ((r = await src.ReadAsync(buf)) > 0) await dst.WriteAsync(buf.AsMemory(0, r)); }
            catch { }
            finally { try { c1.Close(); } catch { } try { c2.Close(); } catch { } }
        }
    }

    public class Program
    {
        public const string AppName = "Classroom PC Manager";
        public const string AppShort = "CPC Manager";
        public const string AppVersion = "3.0.1";
        public const int UdpPort = 55555;
        public const int TcpPort = 55556;
        public const int TeacherRevPort = 55557;
        public const int RelayPort = 55558;
        public const int TeacherHelloPort = 55559;

        private static Mutex? _mutex;

        [STAThread]
        public static void Main()
        {
            try
            {
                _mutex = new Mutex(true, "CPCManager_Teacher_SingleMutex_v1", out bool created);
                if (!created)
                {
                    var h = Native.FindWindow(null, $"{AppName} — Учитель (v{AppVersion})");
                    if (h != IntPtr.Zero) { Native.ShowWindow(h, 9); Native.SetForegroundWindow(h); }
                    else MessageBox.Show($"{AppName} уже запущен!", AppShort);
                    return;
                }

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (_, e) =>
                {
                    ReportCrash(e.Exception);
                    e.Handled = true;
                };

                var teacher = new TeacherApp();
                app.MainWindow = teacher.MainWindow;
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.Run(teacher.MainWindow);
            }
            catch (Exception ex)
            {
                ReportCrash(ex);
            }
        }

        private static void ReportCrash(Exception ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClassroomPCManager");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "crash_teacher.log"), $"[{DateTime.Now}]\n{ex}");
            }
            catch { }
            MessageBox.Show($"Ошибка программы учителя:\n\n{ex.Message}", AppShort, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public partial class TeacherApp
    {
        public Window MainWindow { get; }

        private readonly string _dataDir, _cfgPath, _setPath, _profPath, _favPath, _shotsDir, _recvDir;
        private SettingsModel _set;
        private ProfilesFileModel _prof;
        private List<FavItem> _favs = new();
        private readonly ConcurrentDictionary<string, RemotePC> _pcs = new();
        private readonly List<StudentMsgItem> _messages = new();
        private int _unreadAlerts;

        private readonly EmbeddedRelayServer _relay;

        private string _viewMode = "Сетка";
        private bool _wallFullscreen, _leftVisible = true, _logVisible;
        private volatile bool _running = true, _demoRunning;
        private CancellationTokenSource? _demoCts;
        private (int id, byte[] data) _curDemoPkt = (0, Array.Empty<byte>());

        private RemotePC? _fullPc;
        private (double x0, double y0, double nw, double nh) _imgBox = (0, 0, 1, 1);
        private long _lastMoveTick;

        private readonly Dictionary<(string, string), string> _pendingSavePaths = new();
        private Window? _fbWin, _msgWin, _setWin;
        private RemotePC? _fbPc;
        private string _fbCurPath = "";
        private List<(string name, bool dir, long size)> _fbItems = new();
        private ListBox? _fbList;
        private TextBox? _fbPathTb;
        private Action? _msgWinRefresh;

        private DockPanel _rootDock = null!;
        private StackPanel _toolbar = null!;
        private WrapPanel _favBar = null!;
        private Border _leftPanel = null!, _logPanel = null!, _statusBar = null!;
        private StackPanel _pcListPanel = null!;
        private ComboBox _profileCombo = null!;
        private Grid _mainContent = null!;
        private ScrollViewer _gridScroll = null!;
        private UniformGrid _gridPanel = null!;
        private StackPanel _listPanel = null!;
        private UniformGrid _wallGrid = null!;
        private Button _wallExitBtn = null!, _leftToggleBtn = null!, _msgBadgeBtn = null!, _demoBtn = null!;
        private DockPanel _fullPanel = null!;
        private TextBlock _fullTitle = null!, _statusText = null!;
        private CheckBox _ctrlSwitch = null!;
        private Image _fullImg = null!;
        private Border _fullImgHost = null!;
        private TextBox _logBox = null!;
        private Button _tabGridBtn = null!, _tabListBtn = null!, _tabWallBtn = null!;
        private DispatcherTimer _wallHideTimer = null!;

        public TeacherApp()
        {
            _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClassroomPCManager");
            Directory.CreateDirectory(_dataDir);
            _cfgPath = Path.Combine(_dataDir, "computers.json");
            _setPath = Path.Combine(_dataDir, "settings.json");
            _profPath = Path.Combine(_dataDir, "profiles.json");
            _favPath = Path.Combine(_dataDir, "favorites.json");
            _shotsDir = Path.Combine(_dataDir, "Screenshots");
            _recvDir = Path.Combine(_dataDir, "ReceivedFromStudents");

            _set = LoadJson(_setPath, new SettingsModel());
            _prof = LoadJson(_profPath, new ProfilesFileModel());
            if (_prof.profiles == null || _prof.profiles.Count == 0) _prof.profiles = new() { ["По умолчанию"] = new() };
            if (string.IsNullOrEmpty(_prof.active) || !_prof.profiles.ContainsKey(_prof.active)) _prof.active = _prof.profiles.Keys.First();
            _favs = LoadJson(_favPath, new List<FavItem>());

            _relay = new EmbeddedRelayServer(Log);

            if (!string.IsNullOrEmpty(_set.teacher_pw_hash))
            {
                if (!PromptTeacherLogin()) Environment.Exit(0);
            }

            MainWindow = new Window
            {
                Title = $"{Program.AppName} — Учитель (v{Program.AppVersion})",
                Width = Math.Min(1340, SystemParameters.PrimaryScreenWidth - 60),
                Height = Math.Min(840, SystemParameters.PrimaryScreenHeight - 80),
                MinWidth = 940, MinHeight = 600,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Background = BrushHex("#0f172a"), Foreground = Brushes.White
            };
            MainWindow.KeyDown += (_, e) => { if (e.Key == Key.Escape && _wallFullscreen) ExitWallMode(); };
            MainWindow.Closing += (_, _) => OnClose();

            BuildUi();
            LoadComputers();
            RefreshProfileCombo();
            RefreshFavoritesBar();

            Log($"{Program.AppShort} C# v{Program.AppVersion} запущен. Профиль: {_prof.active}");

            Task.Run(ReverseTcpServerLoop);
            Task.Run(HelloUdpListenerLoop);
            Task.Run(RelayClientLoop);
            Task.Run(FrameDecodeLoop);
            Task.Run(AutoDiscoverLoop);
        }

        private static SolidColorBrush BrushHex(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        private void RunOnUi(Action act) => MainWindow.Dispatcher.BeginInvoke(act);
        private static string HashPw(string pw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("CPC_SALT_v1:" + pw))).ToLowerInvariant();

        private static T LoadJson<T>(string path, T fallback)
        {
            try { if (File.Exists(path)) return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? fallback; }
            catch { }
            return fallback;
        }
        private static void SaveJson(string path, object obj)
        {
            try { File.WriteAllText(path, JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true })); }
            catch { }
        }

        private void Log(string msg)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {msg}\n";
            RunOnUi(() => { _logBox?.AppendText(line); _logBox?.ScrollToEnd(); });
        }

        private void SetStatus(string msg) => RunOnUi(() => { if (_statusText != null) _statusText.Text = msg; });

        // ==================== GPU Декодер кадров ====================
        private async Task FrameDecodeLoop()
        {
            while (_running)
            {
                bool any = false;
                if (_fullPc != null)
                {
                    if (_fullPc.Connected && _fullPc.FrameDirty && _fullPc.LatestFrame is byte[] fb)
                    {
                        _fullPc.FrameDirty = false;
                        any = true;
                        var bmp = DecodeFrozen(fb);
                        if (bmp != null)
                        {
                            var pcRef = _fullPc;
                            RunOnUi(() => { if (_fullPc == pcRef) { _fullImg.Source = bmp; UpdateImgBox(); } });
                        }
                    }
                }
                else
                {
                    foreach (var pc in _pcs.Values)
                    {
                        if (!pc.Visible || !pc.Connected || !pc.FrameDirty || pc.LatestFrame is not byte[] raw) continue;
                        pc.FrameDirty = false;
                        any = true;
                        var bmp = DecodeFrozen(raw);
                        if (bmp != null)
                        {
                            RunOnUi(() =>
                            {
                                if (pc.PreviewImg != null)
                                {
                                    pc.PreviewImg.Source = bmp;
                                    if (pc.PreviewPlaceholder != null) pc.PreviewPlaceholder.Visibility = Visibility.Collapsed;
                                }
                            });
                        }
                    }
                }
                await Task.Delay(any ? 12 : 30);
            }
        }

        private static BitmapSource? DecodeFrozen(byte[] jpg)
        {
            try
            {
                using var ms = new MemoryStream(jpg);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        // ==================== Профили ====================
        private void SaveCurrentProfileState()
        {
            if (!_prof.profiles.TryGetValue(_prof.active, out var map))
            {
                map = new();
                _prof.profiles[_prof.active] = map;
            }
            foreach (var pc in _pcs.Values)
            {
                var ent = new ProfilePcEntry { custom_name = pc.CustomName ?? "", visible = pc.Visible, unlock_pw_hash = pc.UnlockPwHash ?? "" };
                if (!string.IsNullOrEmpty(pc.ProfileId)) map[pc.ProfileId] = ent;
                if (!string.IsNullOrEmpty(pc.Key) && pc.Key != pc.ProfileId) map[pc.Key] = ent;
            }
            SaveJson(_profPath, _prof);
        }

        private void ApplyProfileToPc(RemotePC pc)
        {
            ProfilePcEntry? ent = null;
            if (_prof.profiles.TryGetValue(_prof.active, out var map))
            {
                if (!string.IsNullOrEmpty(pc.Uid)) map.TryGetValue(pc.Uid, out ent);
                if (ent == null && !string.IsNullOrEmpty(pc.Key)) map.TryGetValue(pc.Key, out ent);
                if (ent == null && !string.IsNullOrEmpty(pc.Ip)) map.TryGetValue(pc.Ip, out ent);
            }
            if (ent != null)
            {
                pc.CustomName = string.IsNullOrWhiteSpace(ent.custom_name) ? null : ent.custom_name;
                pc.Visible = ent.visible;
                pc.UnlockPwHash = ent.unlock_pw_hash ?? "";
            }
            else { pc.CustomName = null; pc.Visible = true; pc.UnlockPwHash = ""; }
        }

        private void SwitchProfile(string newName)
        {
            if (newName == _prof.active || !_prof.profiles.ContainsKey(newName)) return;
            SaveCurrentProfileState();
            _prof.active = newName;
            SaveJson(_profPath, _prof);
            foreach (var pc in _pcs.Values)
            {
                ApplyProfileToPc(pc);
                SyncPasswordsToPc(pc);
            }
            RebuildPcList();
            RebuildGrid();
            RefreshProfileCombo();
            Log($"Переключён профиль класса: «{newName}»");
        }

        private void RefreshProfileCombo()
        {
            var names = _prof.profiles.Keys.ToList();
            _profileCombo.ItemsSource = names;
            _profileCombo.SelectedItem = _prof.active;
        }

        // ==================== Сеть и Автообнаружение ====================
        private async Task AutoDiscoverLoop()
        {
            await Task.Delay(500);
            while (_running)
            {
                await ScanLan(true);
                foreach (var pc in _pcs.Values.Where(p => !p.Connected && !p.Connecting && !p.Key.StartsWith("relay:")))
                    _ = Task.Run(() => ConnectPcAsync(pc));
                await Task.Delay(6000);
            }
        }

        private async Task ScanLan(bool silent)
        {
            if (!silent) SetStatus("Сканирование локальной сети...");
            try
            {
                using var udp = new UdpClient { EnableBroadcast = true };
                byte[] req = Encoding.UTF8.GetBytes("LANSCHOOL_DISCOVER");
                await udp.SendAsync(req, req.Length, "255.255.255.255", Program.UdpPort);
                var end = DateTime.UtcNow.AddMilliseconds(silent ? 800 : 1400);
                int cnt = 0;
                while (DateTime.UtcNow < end)
                {
                    var recvTask = udp.ReceiveAsync();
                    var done = await Task.WhenAny(recvTask, Task.Delay(250));
                    if (done != recvTask) continue;
                    var res = recvTask.Result;
                    using var doc = JsonDocument.Parse(res.Buffer);
                    string ip = res.RemoteEndPoint.Address.ToString();
                    string name = doc.RootElement.GetProperty("name").GetString() ?? "PC";
                    string uid = doc.RootElement.TryGetProperty("uid", out var u) ? u.GetString() ?? "" : "";
                    cnt++;
                    RunOnUi(() => AddOrUpdatePc(ip, name, uid: uid));
                }
                if (!silent) SetStatus($"Найдено ПК: {cnt}");
            }
            catch { }
        }

        private async Task HelloUdpListenerLoop()
        {
            using var udp = new UdpClient(Program.TeacherHelloPort);
            while (_running)
            {
                try
                {
                    var res = await udp.ReceiveAsync();
                    using var doc = JsonDocument.Parse(res.Buffer);
                    if (doc.RootElement.TryGetProperty("event", out var ev) && ev.GetString() == "student_online")
                    {
                        string ip = res.RemoteEndPoint.Address.ToString();
                        string name = doc.RootElement.GetProperty("name").GetString() ?? "PC";
                        string uid = doc.RootElement.TryGetProperty("uid", out var u) ? u.GetString() ?? "" : "";
                        RunOnUi(() => AddOrUpdatePc(ip, name, uid: uid));
                    }
                }
                catch { await Task.Delay(200); }
            }
        }

        private async Task ReverseTcpServerLoop()
        {
            var srv = new TcpListener(IPAddress.Any, Program.TeacherRevPort);
            try { srv.Start(); } catch (Exception ex) { Log($"Ошибка TCP:{Program.TeacherRevPort}: {ex.Message}"); return; }
            while (_running)
            {
                try
                {
                    var c = await srv.AcceptTcpClientAsync();
                    c.NoDelay = true;
                    string ip = ((IPEndPoint)c.Client.RemoteEndPoint!).Address.ToString();
                    RunOnUi(() => { var pc = AddOrUpdatePc(ip, "PC"); AttachSocket(pc, c, "Обратное TCP"); });
                }
                catch { await Task.Delay(200); }
            }
        }

        private async Task RelayClientLoop()
        {
            while (_running)
            {
                await Task.Delay(2000);
                string raddr = _set.relay_server.Trim();
                if (string.IsNullOrEmpty(raddr)) continue;
                try
                {
                    var parts = raddr.Split(':');
                    string host = parts[0];
                    int port = parts.Length > 1 && int.TryParse(parts[1], out int p) ? p : Program.RelayPort;
                    using var ctrl = new TcpClient { NoDelay = true };
                    await ctrl.ConnectAsync(host, port);
                    var ns = ctrl.GetStream();
                    await ns.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { role = "teacher", room = _set.relay_room, secret = _set.net_secret }) + "\n"));
                    Log($"Relay: подключено к комнате '{_set.relay_room}' ({host}:{port})");
                    using var sr = new StreamReader(ns, Encoding.UTF8);
                    while (_running && _set.relay_server.Trim() == raddr)
                    {
                        string? line = await sr.ReadLineAsync();
                        if (line == null) break;
                        using var doc = JsonDocument.Parse(line);
                        if (doc.RootElement.TryGetProperty("event", out var ev) && ev.GetString() == "student")
                        {
                            string cid = doc.RootElement.GetProperty("conn_id").GetString() ?? "";
                            string uid = doc.RootElement.TryGetProperty("uid", out var u) ? u.GetString() ?? cid : cid;
                            string name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "Student" : "Student";
                            string ip = doc.RootElement.TryGetProperty("ip", out var i) ? i.GetString() ?? "Internet" : "Internet";
                            _ = Task.Run(() => AttachRelayStudent(host, port, cid, uid, name, ip));
                        }
                    }
                }
                catch { await Task.Delay(3000); }
            }
        }

        private async Task AttachRelayStudent(string host, int port, string cid, string uid, string name, string ip)
        {
            try
            {
                var ds = new TcpClient { NoDelay = true };
                await ds.ConnectAsync(host, port);
                await ds.GetStream().WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { role = "teacher_attach", conn_id = cid }) + "\n"));
                RunOnUi(() =>
                {
                    var existing = _pcs.Values.FirstOrDefault(p => !string.IsNullOrEmpty(uid) && p.Uid == uid);
                    var pc = existing ?? AddOrUpdatePc(ip, name, key: $"relay:{uid}", uid: uid, save: false);
                    AttachSocket(pc, ds, "Relay");
                });
            }
            catch { }
        }

        private RemotePC AddOrUpdatePc(string ip, string name = "PC", string? key = null, string uid = "", bool save = true)
        {
            string k = key ?? ip;
            if (!_pcs.ContainsKey(k) && !string.IsNullOrEmpty(uid))
            {
                var ex = _pcs.Values.FirstOrDefault(p => p.Uid == uid);
                if (ex != null)
                {
                    if (!ex.Connected) { _pcs.TryRemove(ex.Key, out _); ex.Key = k; ex.Ip = ip; _pcs[k] = ex; RebuildPcList(); RebuildGrid(); }
                    return ex;
                }
            }
            if (!_pcs.TryGetValue(k, out var pc))
            {
                pc = new RemotePC(k, ip, name, uid: uid);
                ApplyProfileToPc(pc);
                _pcs[k] = pc;
                RebuildPcList();
                RebuildGrid();
                _ = Task.Run(() => ConnectPcAsync(pc));
            }
            else
            {
                if (name != "PC" && pc.Name != name) { pc.Name = name; RebuildPcList(); RebuildGrid(); }
                if (!pc.Connected && !pc.Connecting) _ = Task.Run(() => ConnectPcAsync(pc));
            }
            if (save) SaveComputers();
            return pc;
        }

        private void RemovePc(string key)
        {
            if (_pcs.TryRemove(key, out var pc))
            {
                try { pc.Client?.Close(); } catch { }
                SaveComputers();
                RebuildPcList();
                RebuildGrid();
            }
        }

        private void LoadComputers()
        {
            foreach (var item in LoadJson(_cfgPath, new List<PcSavedModel>()))
            {
                string ip = item.ip ?? "";
                if (string.IsNullOrEmpty(ip)) continue;
                string k = string.IsNullOrEmpty(item.key) ? ip : item.key!;
                var pc = new RemotePC(k, ip, item.name ?? "PC", item.custom_name, item.uid ?? "", item.unlock_pw_hash ?? "");
                ApplyProfileToPc(pc);
                _pcs[k] = pc;
                _ = Task.Run(() => ConnectPcAsync(pc));
            }
            RebuildPcList();
            RebuildGrid();
        }

        private void SaveComputers()
        {
            var list = _pcs.Values.Where(p => !p.Key.StartsWith("relay:")).Select(p => new PcSavedModel
            {
                key = p.Key, ip = p.Ip, name = p.Name, custom_name = p.CustomName, uid = p.Uid, unlock_pw_hash = p.UnlockPwHash
            }).ToList();
            SaveJson(_cfgPath, list);
        }

        private async Task ConnectPcAsync(RemotePC pc)
        {
            if (pc.Connected || pc.Connecting || pc.Key.StartsWith("relay:")) return;
            pc.Connecting = true;
            try
            {
                var c = new TcpClient { NoDelay = true };
                var t = c.ConnectAsync(pc.Ip, Program.TcpPort);
                if (await Task.WhenAny(t, Task.Delay(2500)) != t) { c.Close(); return; }
                await t;
                RunOnUi(() => AttachSocket(pc, c, "TCP"));
            }
            catch { }
            finally { pc.Connecting = false; }
        }

        private void AttachSocket(RemotePC pc, TcpClient client, string label)
        {
            if (pc.Connected) { try { client.Close(); } catch { } return; }
            pc.Client = client;
            pc.Stream = client.GetStream();
            pc.Connected = true;
            pc.Connecting = false;
            Log($"{label}: подключено к {pc.DisplayName} ({pc.Ip})!");
            UpdateCardStatuses();
            _ = Task.Run(() => RecvLoop(pc, client, pc.Stream));
        }

        private async Task RecvLoop(RemotePC pc, TcpClient client, NetworkStream ns)
        {
            try
            {
                while (_running && pc.Connected && pc.Client == client)
                {
                    var (pt, pl) = await ReadPacketAsync(ns);
                    if (pt == 0) break;
                    if (pt == (byte)'F') { pc.LatestFrame = pl; pc.FrameDirty = true; }
                    else if (pt == (byte)'H') { var d = JsonDocument.Parse(pl).RootElement; RunOnUi(() => HandleHello(pc, d)); }
                    else if (pt == (byte)'M') { var d = JsonDocument.Parse(pl).RootElement; RunOnUi(() => HandleStudentMsg(pc, d)); }
                    else if (pt == (byte)'L') { var d = JsonDocument.Parse(pl).RootElement; RunOnUi(() => HandleDirResponse(pc, d)); }
                    else if (pt == (byte)'U') RunOnUi(() => HandleStudentFile(pc, pl));
                    else if (pt == (byte)'S') RunOnUi(() => HandleHdShot(pc, pl));
                }
            }
            catch { }
            if (pc.Client == client)
            {
                pc.Connected = false; pc.Demo = false; pc.Client = null; pc.Stream = null;
                try { client.Close(); } catch { }
                Log($"Разрыв связи с {pc.DisplayName} ({pc.Ip})");
                RunOnUi(() => { if (_fullPc == pc) CloseFullscreen(); UpdateCardStatuses(); });
            }
        }

        private void HandleHello(RemotePC pc, JsonElement d)
        {
            bool changed = false;
            if (d.TryGetProperty("name", out var n) && pc.Name is "PC" or "Student" or "") { pc.Name = n.GetString() ?? pc.Name; changed = true; }
            if (d.TryGetProperty("uid", out var u) && string.IsNullOrEmpty(pc.Uid)) { pc.Uid = u.GetString() ?? ""; ApplyProfileToPc(pc); changed = true; }
            if (d.TryGetProperty("local_ip", out var lip) && pc.Ip is "Internet" or "") { pc.Ip = lip.GetString() ?? pc.Ip; changed = true; }
            pc.Locked = d.TryGetProperty("locked", out var lk) && lk.GetBoolean();
            pc.PermLocked = d.TryGetProperty("perm_locked", out var plk) && plk.GetBoolean();
            SyncPasswordsToPc(pc);
            if (changed) { RebuildPcList(); RebuildGrid(); SaveComputers(); }
            UpdateCardStatuses();
        }

        // ==================== Пакеты, Блокировка, Демо, Управление ====================
        private async Task SendCmdAsync(RemotePC pc, object cmd)
        {
            if (!pc.Connected || pc.Stream == null) return;
            await SendPacketAsync(pc, (byte)'C', Encoding.UTF8.GetBytes(JsonSerializer.Serialize(cmd)));
        }

        private async Task SendPacketAsync(RemotePC pc, byte ptype, byte[] data)
        {
            if (!pc.Connected || pc.Stream == null) return;
            byte[] hdr = new byte[5];
            BitConverter.GetBytes(IPAddress.HostToNetworkOrder(data.Length + 1)).CopyTo(hdr, 0);
            hdr[4] = ptype;
            await pc.SendLock.WaitAsync();
            try { await pc.Stream.WriteAsync(hdr); if (data.Length > 0) await pc.Stream.WriteAsync(data); }
            catch { pc.Connected = false; }
            finally { pc.SendLock.Release(); }
        }

        private static async Task<(byte, byte[])> ReadPacketAsync(NetworkStream ns)
        {
            byte[] lb = await ReadExactAsync(ns, 4);
            if (lb.Length == 0) return (0, Array.Empty<byte>());
            int len = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(lb, 0));
            byte[] pl = await ReadExactAsync(ns, len);
            if (pl.Length == 0) return (0, Array.Empty<byte>());
            return (pl[0], pl[1..]);
        }

        private static async Task<byte[]> ReadExactAsync(NetworkStream ns, int n)
        {
            byte[] buf = new byte[n];
            int r = 0;
            while (r < n) { int x = await ns.ReadAsync(buf.AsMemory(r, n - r)); if (x == 0) return Array.Empty<byte>(); r += x; }
            return buf;
        }

        private void SyncPasswordsToPc(RemotePC pc)
        {
            if (pc.Connected) _ = SendCmdAsync(pc, new { cmd = "sync_passwords", global_pw_hash = _set.global_unlock_pw_hash, pc_pw_hash = pc.UnlockPwHash });
        }

        private List<RemotePC> GetTargets(IEnumerable<RemotePC>? explicitTargets = null)
        {
            var list = (explicitTargets ?? _pcs.Values.Where(p => p.Selected)).Where(p => p.Connected).ToList();
            if (list.Count == 0) MessageBox.Show("Нет выбранных компьютеров онлайн.", Program.AppShort);
            return list;
        }

        private void SetSingleLock(RemotePC pc, bool lk, bool perm, bool onlyTemp = false)
        {
            if (!pc.Connected) return;
            if (lk)
            {
                bool effPerm = pc.PermLocked || perm;
                pc.Locked = true; pc.PermLocked = effPerm;
                _ = SendCmdAsync(pc, new { cmd = "lock", perm = effPerm, global_pw_hash = _set.global_unlock_pw_hash, pc_pw_hash = pc.UnlockPwHash });
            }
            else
            {
                if (onlyTemp && pc.PermLocked) return;
                pc.Locked = false; pc.PermLocked = false;
                _ = SendCmdAsync(pc, new { cmd = "unlock", only_temp = onlyTemp });
            }
            UpdateCardStatuses();
        }

        private void ToggleSingleLock(RemotePC pc)
        {
            if (pc.PermLocked)
            {
                if (MessageBox.Show($"На ПК {pc.DisplayName} постоянная блокировка. Снять её?", "Разблокировка", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    SetSingleLock(pc, false, false);
            }
            else SetSingleLock(pc, !pc.Locked, false);
        }

        private void MassLock(bool lk, bool perm = false)
        {
            if (lk)
            {
                var t = GetTargets();
                if (t.Count == 0) return;
                if (perm && MessageBox.Show($"Включить постоянную блокировку на {t.Count} ПК?\nСохранится даже после перезагрузки.", "Постоянная блокировка", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                foreach (var pc in t) SetSingleLock(pc, true, perm);
            }
            else
            {
                var online = _pcs.Values.Where(p => p.Connected).ToList();
                var permList = online.Where(p => p.PermLocked).ToList();
                bool onlyTemp = false;
                if (permList.Count > 0)
                {
                    var r = MessageBox.Show($"Есть ПК с постоянной блокировкой ({permList.Count} шт.).\n\nДа — разблокировать ВСЕ\nНет — снять только временную блокировку", "Разблокировка", MessageBoxButton.YesNoCancel);
                    if (r == MessageBoxResult.Cancel) return;
                    onlyTemp = (r == MessageBoxResult.No);
                }
                foreach (var pc in online) SetSingleLock(pc, false, false, onlyTemp);
            }
        }

        private void ToggleDemo() { if (_demoRunning) StopDemo(); else StartDemo(); }

        private void StartDemo()
        {
            var targets = GetTargets();
            if (targets.Count == 0) return;
            _demoRunning = true;
            _demoCts = new CancellationTokenSource();
            var ct = _demoCts.Token;
            _demoBtn.Content = "⏹ Стоп демо";
            _demoBtn.Background = BrushHex("#ef4444");

            foreach (var pc in targets)
            {
                pc.Demo = true;
                _ = SendCmdAsync(pc, new { cmd = "demo_start" });
                _ = Task.Run(() => DemoSenderWorker(pc, ct), ct);
            }
            UpdateCardStatuses();

            _ = Task.Run(async () =>
            {
                var codec = SDI.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == SDI.ImageFormat.Jpeg.Guid);
                int fid = 0, lastHash = 0; long lastSent = 0;
                while (!ct.IsCancellationRequested && _demoRunning)
                {
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        var b = WinForms.Screen.PrimaryScreen!.Bounds;
                        using var bmp = new SD.Bitmap(b.Width, b.Height, SDI.PixelFormat.Format24bppRgb);
                        using (var g = SD.Graphics.FromImage(bmp))
                        {
                            g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
                            DrawCursor(g, b.Left, b.Top);
                        }
                        int h = QuickBmpHash(bmp);
                        long now = Environment.TickCount64;
                        if (h != lastHash || now - lastSent > 500)
                        {
                            lastHash = h; lastSent = now;
                            using var outBmp = bmp.Width > 1366 ? new SD.Bitmap(bmp, new SD.Size(1366, (int)(bmp.Height * (1366.0 / bmp.Width)))) : bmp;
                            using var ms = new MemoryStream();
                            using var ep = new SDI.EncoderParameters(1);
                            ep.Param[0] = new SDI.EncoderParameter(SDI.Encoder.Quality, 74L);
                            outBmp.Save(ms, codec, ep);
                            _curDemoPkt = (++fid, ms.ToArray());
                        }
                    }
                    catch { }
                    int wait = 33 - (int)sw.ElapsedMilliseconds;
                    if (wait > 2) await Task.Delay(wait, ct);
                }
            }, ct);
        }

        private async Task DemoSenderWorker(RemotePC pc, CancellationToken ct)
        {
            int lastFid = 0;
            while (!ct.IsCancellationRequested && _demoRunning && pc.Connected && pc.Demo)
            {
                var (fid, data) = _curDemoPkt;
                if (fid != lastFid && data.Length > 0) { lastFid = fid; await SendPacketAsync(pc, (byte)'D', data); }
                else await Task.Delay(12, ct);
            }
        }

        private void StopDemo()
        {
            _demoRunning = false;
            _demoCts?.Cancel();
            _demoBtn.Content = "📺 Демо";
            _demoBtn.Background = BrushHex("#7c3aed");
            foreach (var pc in _pcs.Values.Where(p => p.Demo)) { pc.Demo = false; _ = SendCmdAsync(pc, new { cmd = "demo_stop" }); }
            UpdateCardStatuses();
        }

        private static int QuickBmpHash(SD.Bitmap bmp)
        {
            var data = bmp.LockBits(new SD.Rectangle(0, 0, bmp.Width, bmp.Height), SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format24bppRgb);
            try
            {
                int len = Math.Abs(data.Stride) * bmp.Height;
                byte[] buf = new byte[Math.Min(len, 65536)];
                Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                int h = 17;
                for (int i = 0; i < buf.Length; i += 64) h = h * 31 + buf[i];
                return h;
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

        private void OpenFullscreen(RemotePC pc)
        {
            if (!pc.Connected) { MessageBox.Show("ПК не в сети."); return; }
            _fullPc = pc;
            pc.FrameDirty = true;
            _ = SendCmdAsync(pc, new { cmd = "quality", high = true });
            _fullTitle.Text = $"Управление: {pc.DisplayName} ({pc.Ip})";
            _gridScroll.Visibility = Visibility.Collapsed;
            _wallGrid.Visibility = Visibility.Collapsed;
            _fullPanel.Visibility = Visibility.Visible;
            _fullImgHost.Focus();
        }

        private void CloseFullscreen()
        {
            if (_fullPc != null) { _ = SendCmdAsync(_fullPc, new { cmd = "quality", high = false }); _fullPc = null; }
            _fullPanel.Visibility = Visibility.Collapsed;
            RebuildGrid();
        }

        private void UpdateImgBox()
        {
            if (_fullImg.Source == null) return;
            double cw = _fullImgHost.ActualWidth, ch = _fullImgHost.ActualHeight;
            double iw = _fullImg.Source.Width, ih = _fullImg.Source.Height;
            if (cw <= 1 || ch <= 1 || iw <= 1 || ih <= 1) return;
            double sc = Math.Min(cw / iw, ch / ih);
            double nw = iw * sc, nh = ih * sc;
            _imgBox = ((cw - nw) / 2.0, (ch - nh) / 2.0, nw, nh);
        }

        private (double x, double y)? MapCoords(MouseEventArgs e)
        {
            UpdateImgBox();
            var p = e.GetPosition(_fullImgHost);
            var (x0, y0, nw, nh) = _imgBox;
            if (p.X >= x0 && p.X <= x0 + nw && p.Y >= y0 && p.Y <= y0 + nh)
                return ((p.X - x0) / nw, (p.Y - y0) / nh);
            return null;
        }

        private void OnFullMouseMove(object s, MouseEventArgs e)
        {
            if (_fullPc == null || _ctrlSwitch.IsChecked != true) return;
            long now = Environment.TickCount64;
            if (now - _lastMoveTick < 16) return;
            var c = MapCoords(e);
            if (c != null) { _lastMoveTick = now; _ = SendCmdAsync(_fullPc, new { cmd = "move", x = c.Value.x, y = c.Value.y }); }
        }

        private void OnFullMouseDown(object s, MouseButtonEventArgs e)
        {
            _fullImgHost.Focus();
            if (_fullPc == null || _ctrlSwitch.IsChecked != true) return;
            var c = MapCoords(e);
            if (c != null)
            {
                string btn = e.ChangedButton == MouseButton.Right ? "right" : (e.ChangedButton == MouseButton.Middle ? "middle" : "left");
                _ = SendCmdAsync(_fullPc, new { cmd = "mouse_down", x = c.Value.x, y = c.Value.y, btn });
            }
        }

        private void OnFullMouseUp(object s, MouseButtonEventArgs e)
        {
            if (_fullPc == null || _ctrlSwitch.IsChecked != true) return;
            var c = MapCoords(e);
            if (c != null)
            {
                string btn = e.ChangedButton == MouseButton.Right ? "right" : (e.ChangedButton == MouseButton.Middle ? "middle" : "left");
                _ = SendCmdAsync(_fullPc, new { cmd = "mouse_up", x = c.Value.x, y = c.Value.y, btn });
            }
        }

        private void OnFullMouseWheel(object s, MouseWheelEventArgs e)
        {
            if (_fullPc != null && _ctrlSwitch.IsChecked == true)
                _ = SendCmdAsync(_fullPc, new { cmd = "scroll", delta = e.Delta });
        }

        private void OnFullKeyDown(object s, KeyEventArgs e)
        {
            if (_fullPc == null || _ctrlSwitch.IsChecked != true) return;
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
            e.Handled = true;
            var mods = Keyboard.Modifiers;
            int vk = KeyInterop.VirtualKeyFromKey(k);
            string ch = vk is >= 32 and <= 126 && !mods.HasFlag(ModifierKeys.Control) && !mods.HasFlag(ModifierKeys.Alt) ? ((char)vk).ToString() : "";
            _ = SendCmdAsync(_fullPc, new
            {
                cmd = "key", keysym = k.ToString(), @char = ch, keycode = vk,
                ctrl = mods.HasFlag(ModifierKeys.Control), alt = mods.HasFlag(ModifierKeys.Alt), shift = mods.HasFlag(ModifierKeys.Shift)
            });
        }

        private void FullPasteText()
        {
            if (_fullPc == null) return;
            string? txt = AskText("Вставка текста", "Введите любой текст:");
            if (!string.IsNullOrEmpty(txt)) _ = SendCmdAsync(_fullPc, new { cmd = "paste_text", text = txt });
        }

        private static string[] GetLocalIps()
        {
            var list = new List<string>();
            try { foreach (var a in Dns.GetHostEntry(Dns.GetHostName()).AddressList) if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) list.Add(a.ToString()); }
            catch { }
            return list.Count > 0 ? list.ToArray() : new[] { "127.0.0.1" };
        }

        private void OnClose()
        {
            _running = false;
            SaveCurrentProfileState();
            StopDemo();
            _relay.Stop();
            foreach (var pc in _pcs.Values) try { pc.Client?.Close(); } catch { }
        }
    }

    static class DictExt
    {
        public static TVal pop_val<TKey, TVal>(this Dictionary<TKey, TVal> d, TKey key) where TKey : notnull
        {
            var v = d[key]; d.Remove(key); return v;
        }
    }
}