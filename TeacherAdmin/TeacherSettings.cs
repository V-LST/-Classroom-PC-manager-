using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinForms = System.Windows.Forms;

namespace TeacherAdmin
{
    public partial class TeacherApp
    {
        private void OpenSettingsWindow(int tabIndex)
        {
            if (_setWin != null && _setWin.IsVisible) { _setWin.Activate(); return; }
            _setWin = new Window
            {
                Title = $"{Lang.T("Settings")} — {Program.AppName}",
                Width = 780, Height = 640, Owner = MainWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = BgWin, Foreground = FgText
            };
            var tabs = new TabControl { Margin = new Thickness(10), Background = BgPanel, BorderBrush = BrdCol };

            TabItem MakeTab(string title, UIElement content)
            {
                var hdr = new TextBlock { Text = title, Foreground = Brushes.Black, FontWeight = FontWeights.SemiBold, Padding = new Thickness(4, 2, 4, 2) };
                var wrap = new Border { Background = BgPanel, Child = content };
                return new TabItem { Header = hdr, Content = wrap };
            }

            // Вкладка 1: Интернет и Relay
            var nSp = new StackPanel { Margin = new Thickness(14) };
            string myIps = string.Join(", ", GetLocalIps());
            var pubTb = new TextBlock { Text = $"Local IP: {myIps}  |  Public IP: ...", Foreground = BrushHex("#3b82f6"), FontWeight = FontWeights.Bold, FontSize = 13, Margin = new Thickness(0, 0, 0, 8) };
            nSp.Children.Add(pubTb);
            _ = Task.Run(async () => { try { using var h = new HttpClient(); string p = (await h.GetStringAsync("https://api.ipify.org")).Trim(); RunOnUi(() => pubTb.Text = $"Local IP: {myIps}  |  Public IP: {p}"); } catch { } });

            var eRel = new TextBox { Text = _set.relay_server, Background = BgCard, Foreground = FgText, BorderBrush = BrdCol, BorderThickness = new Thickness(1), Padding = new Thickness(6), Margin = new Thickness(0, 2, 0, 6) };
            var eRm = new TextBox { Text = _set.relay_room, Background = BgCard, Foreground = FgText, BorderBrush = BrdCol, BorderThickness = new Thickness(1), Padding = new Thickness(6), Margin = new Thickness(0, 2, 0, 6) };
            var eSec = new TextBox { Text = _set.net_secret, Background = BgCard, Foreground = FgText, BorderBrush = BrdCol, BorderThickness = new Thickness(1), Padding = new Thickness(6), Margin = new Thickness(0, 2, 0, 8) };
            nSp.Children.Add(Lbl(Lang.Current == "en" ? "Relay server address (host:55558):" : "Адрес Relay-сервера (host:55558):", false, true)); nSp.Children.Add(eRel);
            nSp.Children.Add(Lbl(Lang.Current == "en" ? "Class ID (Room):" : "ID класса (Комната):", false, true)); nSp.Children.Add(eRm);
            nSp.Children.Add(Lbl(Lang.Current == "en" ? "Access key (password):" : "Ключ доступа (пароль):", false, true)); nSp.Children.Add(eSec);

            var rBtns = new WrapPanel { Margin = new Thickness(0, 2, 0, 10) };
            rBtns.Children.Add(Btn(Lang.Current == "en" ? "💾 Save Relay" : "💾 Сохранить Relay", "#16a34a", () => { _set.relay_server = eRel.Text.Trim(); _set.relay_room = string.IsNullOrWhiteSpace(eRm.Text) ? "class1" : eRm.Text.Trim(); _set.net_secret = eSec.Text.Trim(); SaveJson(_setPath, _set); MessageBox.Show("OK"); }));
            Button? srvBtn = null;
            srvBtn = Btn("", "#2563eb", () =>
            {
                if (_relay.IsRunning) _relay.Stop();
                else if (!_relay.Start(Program.RelayPort, out string err)) MessageBox.Show(err);
                srvBtn!.Content = _relay.IsRunning ? $"⏹ Stop Embedded Relay (:{Program.RelayPort})" : $"▶ Start Embedded Relay (:{Program.RelayPort})";
                srvBtn.Background = BrushHex(_relay.IsRunning ? "#dc2626" : "#2563eb");
            });
            srvBtn.Content = _relay.IsRunning ? $"⏹ Stop Embedded Relay (:{Program.RelayPort})" : $"▶ Start Embedded Relay (:{Program.RelayPort})";
            srvBtn.Background = BrushHex(_relay.IsRunning ? "#dc2626" : "#2563eb");
            rBtns.Children.Add(srvBtn);
            rBtns.Children.Add(Btn(Lang.Current == "en" ? "📂 Export RelayServer (VPS)" : "📂 Создать папку RelayServer (для VPS)", "#0284c7", ExportRelayFolder));
            nSp.Children.Add(rBtns);

            nSp.Children.Add(Lbl(Lang.Current == "en" ? "📖 Connection Guide (LAN & Internet):" : "📖 Подробный гайд (LAN без интернета + 3 способа через интернет):", false, true));
            nSp.Children.Add(new TextBox { Text = Lang.Current == "en" ? GuideTextEn : GuideTextRu, IsReadOnly = true, Height = 235, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap, Background = BgLog, Foreground = FgText, BorderBrush = BrdCol, BorderThickness = new Thickness(1), FontFamily = new FontFamily("Consolas"), FontSize = 11.5, Padding = new Thickness(8), Margin = new Thickness(0, 4, 0, 0) });

            // Вкладка 2: Пароли и Защита
            var sSp = new StackPanel { Margin = new Thickness(14) };
            var tSt = Lbl(string.IsNullOrEmpty(_set.teacher_pw_hash) ? "Teacher Password: ⚪ Off" : "Teacher Password: ✅ Set", false, true);
            sSp.Children.Add(tSt);
            var tr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 14) };
            tr.Children.Add(Btn(Lang.Current == "en" ? "🔑 Set Teacher Password" : "🔑 Задать пароль учителя", "#2563eb", () => { string? p = AskText("Password", "Password (empty = disable):", "", true); if (p != null) { _set.teacher_pw_hash = string.IsNullOrWhiteSpace(p) ? "" : HashPw(p); SaveJson(_setPath, _set); tSt.Text = string.IsNullOrEmpty(_set.teacher_pw_hash) ? "Teacher Password: ⚪ Off" : "Teacher Password: ✅ Set"; } }));
            tr.Children.Add(Btn(Lang.Current == "en" ? "🔒 Lock Console" : "🔒 Заблокировать консоль", "#dc2626", () => { _setWin.Close(); if (!string.IsNullOrEmpty(_set.teacher_pw_hash)) { MainWindow.Hide(); if (!PromptTeacherLogin()) Environment.Exit(0); MainWindow.Show(); } else MessageBox.Show("Set a password first."); }));
            sSp.Children.Add(tr);

            var gSt = Lbl(string.IsNullOrEmpty(_set.global_unlock_pw_hash) ? "Global Student Unlock PW: ⚪ Off" : "Global Student Unlock PW: ✅ Set", false, true);
            sSp.Children.Add(gSt);
            sSp.Children.Add(Btn(Lang.Current == "en" ? "🔑 Set Global Unlock Password" : "🔑 Задать общий пароль учеников", "#2563eb", () => { string? p = AskText("Global Unlock PW", "Password (empty = disable):", "", true); if (p != null) { _set.global_unlock_pw_hash = string.IsNullOrWhiteSpace(p) ? "" : HashPw(p); SaveJson(_setPath, _set); gSt.Text = string.IsNullOrEmpty(_set.global_unlock_pw_hash) ? "Global Student Unlock PW: ⚪ Off" : "Global Student Unlock PW: ✅ Set"; foreach (var pc in _pcs.Values) SyncPasswordsToPc(pc); } }, new Thickness(0, 6, 0, 14)));

            sSp.Children.Add(Lbl(Lang.Current == "en" ? "Per-PC Passwords (current profile):" : "Индивидуальные пароли по ПК (в текущем профиле):", false, true));
            var pwSp = new StackPanel();
            void RenderPws()
            {
                pwSp.Children.Clear();
                foreach (var pc in _pcs.Values)
                {
                    var row = new DockPanel { Background = BgCard, Margin = new Thickness(0, 3, 0, 3) };
                    var r = new StackPanel { Orientation = Orientation.Horizontal };
                    r.Children.Add(Btn("Set", "#2563eb", () => { SetIndividualPcPassword(pc); RenderPws(); }));
                    r.Children.Add(Btn("Reset", "#475569", () => { pc.UnlockPwHash = ""; SaveCurrentProfileState(); SyncPasswordsToPc(pc); RenderPws(); }));
                    DockPanel.SetDock(r, Dock.Right); row.Children.Add(r);
                    row.Children.Add(new TextBlock { Text = $" {pc.DisplayName} ({pc.Ip}) — {(string.IsNullOrEmpty(pc.UnlockPwHash) ? "global" : "✅ custom")}", Foreground = FgText, VerticalAlignment = VerticalAlignment.Center });
                    pwSp.Children.Add(row);
                }
            }
            RenderPws();
            sSp.Children.Add(new ScrollViewer { Height = 240, Content = pwSp, Margin = new Thickness(0, 6, 0, 0) });

            // Вкладка 3: Профили класса
            var pSp = new StackPanel { Margin = new Thickness(14) };
            var pList = new StackPanel();
            void RenderProfs()
            {
                pList.Children.Clear();
                foreach (var kv in _prof.profiles.ToList())
                {
                    bool act = kv.Key == _prof.active;
                    var row = new DockPanel { Background = BgCard, Margin = new Thickness(0, 3, 0, 3) };
                    var r = new StackPanel { Orientation = Orientation.Horizontal };
                    if (!act) r.Children.Add(Btn("Select", "#2563eb", () => { SwitchProfile(kv.Key); RenderProfs(); RenderPws(); }));
                    r.Children.Add(Btn("✏️", "#334155", () => { string? nn = AskText("Rename", "Name:", kv.Key); if (!string.IsNullOrWhiteSpace(nn) && !_prof.profiles.ContainsKey(nn.Trim())) { _prof.profiles[nn.Trim()] = _prof.profiles.pop_val(kv.Key); if (_prof.active == kv.Key) _prof.active = nn.Trim(); SaveJson(_profPath, _prof); RefreshProfileCombo(); RenderProfs(); } }));
                    r.Children.Add(Btn("🗑️", "#dc2626", () => { if (_prof.profiles.Count > 1 && MessageBox.Show($"Delete «{kv.Key}»?", Program.AppShort, MessageBoxButton.YesNo) == MessageBoxResult.Yes) { _prof.profiles.Remove(kv.Key); if (_prof.active == kv.Key) SwitchProfile(_prof.profiles.Keys.First()); else { SaveJson(_profPath, _prof); RefreshProfileCombo(); } RenderProfs(); } }));
                    DockPanel.SetDock(r, Dock.Right); row.Children.Add(r);
                    row.Children.Add(new TextBlock { Text = $" {(act ? "✅" : "🏫")} {kv.Key} ({kv.Value.Count})", Foreground = FgText, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
                    pList.Children.Add(row);
                }
            }
            var pBtns = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            void NewProf(bool copy)
            {
                string? nm = AskText("New Profile", "Profile name:");
                if (string.IsNullOrWhiteSpace(nm) || _prof.profiles.ContainsKey(nm.Trim())) return;
                SaveCurrentProfileState(); string key = nm.Trim();
                _prof.profiles[key] = copy ? JsonSerializer.Deserialize<Dictionary<string, ProfilePcEntry>>(JsonSerializer.Serialize(_prof.profiles[_prof.active]))! : new();
                SwitchProfile(key); RenderProfs(); RenderPws();
            }
            pBtns.Children.Add(Btn("➕ New", "#16a34a", () => NewProf(false)));
            pBtns.Children.Add(Btn("📋 Duplicate", "#2563eb", () => NewProf(true)));
            pBtns.Children.Add(Btn("💾 Save", "#334155", () => { SaveCurrentProfileState(); RenderProfs(); }));
            pSp.Children.Add(pBtns);
            pSp.Children.Add(new ScrollViewer { Height = 380, Content = pList });
            RenderProfs();

            // Вкладка 4: Система и Обновления
            var sysSp = new StackPanel { Margin = new Thickness(14) };
            sysSp.Children.Add(Lbl(Lang.Current == "en" ? "Appearance & Language" : "Интерфейс и Язык", false, true, 13));
            sysSp.Children.Add(Btn(IsDark ? Lang.T("ThemeToLight") : Lang.T("ThemeToDark"), "#475569", ToggleTheme, new Thickness(0, 6, 0, 6)));
            sysSp.Children.Add(Btn(Lang.T("LangBtnSys"), "#334155", ToggleLanguage, new Thickness(0, 0, 0, 6)));
            sysSp.Children.Add(Btn(Lang.T("LogTitle"), "#0f766e", ToggleLogPanel, new Thickness(0, 0, 0, 14)));

            sysSp.Children.Add(Lbl(Lang.Current == "en" ? "Network & GitHub Updates" : "Сеть и Обновления (GitHub)", false, true, 13));
            sysSp.Children.Add(Btn("🛡️ Windows Firewall (55557 / 55558 / 55559)", "#0284c7", OpenFirewallPorts, new Thickness(0, 6, 0, 6)));
            sysSp.Children.Add(Btn(Lang.T("UpdWinTitle"), "#059669", OpenTeacherUpdateWindow, new Thickness(0, 0, 0, 6)));
            sysSp.Children.Add(Btn(Lang.T("UpdAgent"), "#2563eb", () => { foreach (var pc in _pcs.Values.Where(p => p.Connected)) _ = SendCmdAsync(pc, new { cmd = "update_github" }); MessageBox.Show("OK"); }, new Thickness(0, 0, 0, 14)));
            sysSp.Children.Add(Lbl($"v{Program.AppVersion}  |  {_dataDir}", true));

            tabs.Items.Add(MakeTab(Lang.T("TabNet"), new ScrollViewer { Content = nSp }));
            tabs.Items.Add(MakeTab(Lang.T("TabSec"), new ScrollViewer { Content = sSp }));
            tabs.Items.Add(MakeTab(Lang.T("TabProf"), new ScrollViewer { Content = pSp }));
            tabs.Items.Add(MakeTab(Lang.T("TabSys"), new ScrollViewer { Content = sysSp }));
            tabs.SelectedIndex = tabIndex;
            _setWin.Content = tabs; _setWin.Show();
        }

        // ==================== Красивое окно обновления учителя ====================
        private void OpenTeacherUpdateWindow()
        {
            var win = new Window
            {
                Title = Lang.T("UpdWinTitle"), Width = 520, Height = 420,
                ResizeMode = ResizeMode.NoResize, Owner = _setWin ?? MainWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = BgWin, Foreground = FgText
            };

            var dp = new DockPanel { Margin = new Thickness(16) };

            var hdr = new Border { Background = BgCard, CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 10) };
            var hSp = new StackPanel();
            var statusLbl = new TextBlock { Text = Lang.T("UpdChecking"), Foreground = FgText, FontSize = 14, FontWeight = FontWeights.Bold };
            var verLbl = new TextBlock { Text = $"{Lang.T("UpdCurVer")} v{Program.AppVersion}", Foreground = FgMuted, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
            hSp.Children.Add(statusLbl); hSp.Children.Add(verLbl);
            hdr.Child = hSp;
            DockPanel.SetDock(hdr, Dock.Top); dp.Children.Add(hdr);

            var bot = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var pb = new ProgressBar { Height = 12, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
            var btnRow = new DockPanel();
            var dlBtn = Btn(Lang.T("UpdDownload"), "#16a34a", () => { });
            dlBtn.Visibility = Visibility.Collapsed;
            var clsBtn = Btn(Lang.T("CloseBtn"), "#475569", () => win.Close());
            DockPanel.SetDock(clsBtn, Dock.Right);
            btnRow.Children.Add(clsBtn); btnRow.Children.Add(dlBtn);
            bot.Children.Add(pb); bot.Children.Add(btnRow);
            DockPanel.SetDock(bot, Dock.Bottom); dp.Children.Add(bot);

            var notesLbl = Lbl(Lang.T("UpdNotes"), true, true);
            DockPanel.SetDock(notesLbl, Dock.Top); dp.Children.Add(notesLbl);
            var notesBox = new TextBox
            {
                Background = BgLog, Foreground = FgText, BorderBrush = BrdCol, BorderThickness = new Thickness(1),
                IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(10), Margin = new Thickness(0, 4, 0, 0), FontSize = 12
            };
            dp.Children.Add(notesBox);
            win.Content = dp;
            win.Show();

            _ = Task.Run(async () =>
            {
                try
                {
                    using var http = new HttpClient();
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("CPCManagerUpdater");
                    string json = await http.GetStringAsync($"https://api.github.com/repos/{_set.github_repo}/releases/latest");
                    using var doc = JsonDocument.Parse(json);
                    string tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "0.0.0";
                    string body = doc.RootElement.TryGetProperty("body", out var bEl) ? bEl.GetString() ?? "" : "";
                    string? url = null;
                    foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
                        if (a.GetProperty("name").GetString()?.Equals("teacher_admin.exe", StringComparison.OrdinalIgnoreCase) == true)
                            url = a.GetProperty("browser_download_url").GetString();

                    RunOnUi(() =>
                    {
                        if (!win.IsVisible) return;
                        notesBox.Text = string.IsNullOrWhiteSpace(body) ? "—" : body;
                        if (Version.TryParse(tag, out var vn) && Version.TryParse(Program.AppVersion, out var vc) && vn <= vc)
                        {
                            statusLbl.Text = Lang.T("UpdLatestMsg");
                            statusLbl.Foreground = BrushHex("#22c55e");
                            verLbl.Text = $"{Lang.T("UpdCurVer")} v{Program.AppVersion} (Latest: v{tag})";
                        }
                        else if (string.IsNullOrEmpty(url))
                        {
                            statusLbl.Text = Lang.T("UpdNoAsset");
                            statusLbl.Foreground = BrushHex("#f59e0b");
                        }
                        else
                        {
                            statusLbl.Text = $"{Lang.T("UpdNewAvail")} v{tag}";
                            statusLbl.Foreground = BrushHex("#3b82f6");
                            verLbl.Text = $"{Lang.T("UpdCurVer")} v{Program.AppVersion}  →  v{tag}";
                            dlBtn.Visibility = Visibility.Visible;
                            dlBtn.Click += async (_, _) =>
                            {
                                dlBtn.IsEnabled = false;
                                pb.Visibility = Visibility.Visible;
                                statusLbl.Text = Lang.T("UpdDownloading");
                                await DownloadTeacherUpdateWithProgress(url, pb, statusLbl);
                            };
                        }
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(() => { if (win.IsVisible) { statusLbl.Text = ex.Message; statusLbl.Foreground = BrushHex("#ef4444"); } });
                }
            });
        }

        private async Task DownloadTeacherUpdateWithProgress(string url, ProgressBar pb, TextBlock statusLbl)
        {
            try
            {
                using var http = new HttpClient();
                http.DefaultRequestHeaders.UserAgent.ParseAdd("CPCManagerUpdater");
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? -1;

                string cur = Environment.ProcessPath!, nxt = Path.Combine(_dataDir, "teacher_new.exe");
                using (var src = await resp.Content.ReadAsStreamAsync())
                using (var fs = File.Create(nxt))
                {
                    byte[] buf = new byte[65536];
                    long readTotal = 0; int r;
                    while ((r = await src.ReadAsync(buf)) > 0)
                    {
                        await fs.WriteAsync(buf.AsMemory(0, r));
                        readTotal += r;
                        if (total > 0)
                        {
                            int pct = (int)(readTotal * 100 / total);
                            RunOnUi(() => { pb.Value = pct; statusLbl.Text = $"{Lang.T("UpdDownloading")} {pct}%"; });
                        }
                    }
                }

                string bat = Path.Combine(Path.GetTempPath(), "upd_cpc_t.bat");
                File.WriteAllText(bat, $"@echo off\n:l\nping -n 2 127.0.0.1 >nul\nmove /Y \"{nxt}\" \"{cur}\" >nul 2>&1\nif errorlevel 1 goto l\nstart \"\" \"{cur}\"\ndel \"%~f0\"\n");
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{bat}\"") { CreateNoWindow = true });
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                RunOnUi(() => { statusLbl.Text = ex.Message; statusLbl.Foreground = BrushHex("#ef4444"); });
            }
        }

        private void SetIndividualPcPassword(RemotePC pc)
        {
            string? pw = AskText($"Password: {pc.DisplayName}", "Unlock password (empty = reset):", "", true);
            if (pw != null) { pc.UnlockPwHash = string.IsNullOrWhiteSpace(pw) ? "" : HashPw(pw); SaveCurrentProfileState(); SaveComputers(); SyncPasswordsToPc(pc); }
        }

        private void ExportRelayFolder()
        {
            using var fbd = new WinForms.FolderBrowserDialog();
            if (fbd.ShowDialog() != WinForms.DialogResult.OK) return;
            string outDir = Path.Combine(fbd.SelectedPath, "RelayServer");
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "relay_server.py"), RelayPyScript);
            File.WriteAllText(Path.Combine(outDir, "start_relay.bat"), "@echo off\npython relay_server.py\npause\n");
            File.WriteAllText(Path.Combine(outDir, "start_relay.sh"), "#!/bin/bash\nnohup python3 relay_server.py > relay.log 2>&1 &\n");
            File.WriteAllText(Path.Combine(outDir, "README.txt"), Lang.Current == "en" ? GuideTextEn : GuideTextRu);
            if (MessageBox.Show($"{outDir}\nOpen?", Program.AppShort, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(outDir) { UseShellExecute = true });
        }

        private void OpenFirewallPorts()
        {
            string exe = Environment.ProcessPath ?? "";
            string cmds = $"/c netsh advfirewall firewall add rule name=\"CPC_Teacher_Rev\" dir=in action=allow protocol=TCP localport={Program.TeacherRevPort} profile=any & " +
                          $"netsh advfirewall firewall add rule name=\"CPC_Teacher_Relay\" dir=in action=allow protocol=TCP localport={Program.RelayPort} profile=any & " +
                          $"netsh advfirewall firewall add rule name=\"CPC_Teacher_Hello\" dir=in action=allow protocol=UDP localport={Program.TeacherHelloPort} profile=any & " +
                          $"netsh advfirewall firewall add rule name=\"CPC_Teacher_App\" dir=in action=allow program=\"{exe}\" profile=any";
            try { Process.Start(new ProcessStartInfo("cmd.exe", cmds) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }); Log("Firewall updated."); }
            catch (Exception ex) { Log($"Error: {ex.Message}"); }
        }

        private const string GuideTextRu =
@"МОЖНО ЛИ БЕЗ ИНТЕРНЕТА?
Да! Если ПК в одной локальной сети (роутер, коммутатор, Wi-Fi или прямой LAN-кабель между двумя ПК), интернет НЕ нужен. Программы находят друг друга сами за 1–5 секунд по UDP (порты 55555/55559) и работают на максимальной скорости.

ЧЕМ ОТЛИЧАЮТСЯ 3 СПОСОБА ЧЕРЕЗ ИНТЕРНЕТ (когда ПК в разных сетях/городах):

1) VPN (Radmin VPN / Tailscale / ZeroTier) — САМЫЙ ПРОСТОЙ:
   Создаёт виртуальную локальную сеть поверх интернета. Сервер и настройка роутера не нужны, но VPN нужно установить на каждый ПК.
   Настройка: у ученика в «🌐 Интернет» -> «1) Прямой адрес учителя» введите VPN_IP_учителя:55557.

2) Прямой белый IP + проброс порта (Port Forwarding) — САМЫЙ БЫСТРЫЙ:
   Работает напрямую без посредников и доп. программ, но у учителя должен быть статический «белый» IP и доступ к настройкам роутера.
   Настройка: пробросьте на роутере TCP порт 55557 -> локальный IP учителя:55557. У ученика в «🌐 Интернет» -> «1) Прямой адрес учителя» введите Внешний_IP:55557.

3) Relay-сервер (на VPS или встроенный) — САМЫЙ УНИВЕРСАЛЬНЫЙ:
   Не нужен ни VPN, ни доступ к роутерам учеников. Запустите relay_server.py на любом VPS (откройте TCP порт 55558) либо включите встроенный Relay у учителя (если у учителя белый IP и открыт порт 55558).
   Настройка: введите адрес Сервера:55558, ID класса и пароль у учителя и учеников (поле «1) Прямой адрес» у ученика оставьте ПУСТЫМ!).";

        private const string GuideTextEn =
@"CAN IT WORK WITHOUT INTERNET?
Yes! If PCs are in the same local network (router, switch, Wi-Fi, or direct LAN cable between two PCs), NO internet is needed. Programs discover each other automatically in 1–5 seconds via UDP (ports 55555/55559) and work at full speed.

HOW THE 3 INTERNET METHODS DIFFER (when PCs are in different networks/cities):

1) VPN (Radmin VPN / Tailscale / ZeroTier) — EASIEST:
   Creates a virtual LAN over the internet. No server or router configuration needed, but VPN software must be installed on every PC.
   Setup: on Student open «🌐 Internet» -> «1) Direct Teacher Address» and enter TeacherVPN_IP:55557.

2) Direct Public IP + Port Forwarding — FASTEST:
   Direct connection with zero overhead and no extra apps, but Teacher must have a static public IP and router access.
   Setup: forward TCP port 55557 -> TeacherLocal_IP:55557 on Teacher's router. On Student open «🌐 Internet» -> «1) Direct Teacher Address» and enter Public_IP:55557.

3) Relay Server (VPS or Embedded) — MOST UNIVERSAL:
   No VPN or student router setup needed. Run relay_server.py on any VPS (open TCP port 55558), or start Embedded Relay on Teacher PC (if Teacher has a public IP with port 55558 open).
   Setup: enter Server_IP:55558, Class ID, and Password on both Teacher and Student (leave «1) Direct Address» on Student EMPTY!).";

        private const string RelayPyScript = "import json,uuid,socket,threading\nHOST,PORT='0.0.0.0',55558\nlock,teachers,pending=threading.Lock(),{},{}\ndef pipe(a,b):\n try:\n  while True:\n   d=a.recv(65536)\n   if not d:break\n   b.sendall(d)\n except:pass\n finally:\n  for s in(a,b):\n   try:s.close()\n   except:pass\ndef handle(s,a):\n try:\n  buf=b''\n  while b'\\n'not in buf:\n   c=s.recv(1024)\n   if not c:s.close();return\n   buf+=c\n  l,rest=buf.split(b'\\n',1)\n  info=json.loads(l.decode());r,rm,sc=info.get('role'),str(info.get('room','class1')),str(info.get('secret',''))\n  if r=='teacher':\n   with lock:teachers[(rm,sc)]=s\n   while s.recv(1024):pass\n  elif r=='student':\n   with lock:ts=teachers.get((rm,sc))\n   if not ts:s.sendall(b'{\"ok\":false}\\n');s.close();return\n   cid=uuid.uuid4().hex[:12];ev=threading.Event()\n   with lock:pending[cid]=[s,ev,None]\n   s.sendall(b'{\"ok\":true}\\n')\n   ts.sendall((json.dumps({'event':'student','conn_id':cid,'uid':info.get('uid',cid),'name':info.get('name','PC'),'ip':info.get('ip',a[0])})+'\\n').encode())\n   if not ev.wait(15):s.close();return\n   with lock:td=pending.pop(cid,[None,None,None])[2]\n   if not td:s.close();return\n   s.sendall(b'{\"go\":true}\\n')\n   if rest:td.sendall(rest)\n   threading.Thread(target=pipe,args=(s,td),daemon=True).start();threading.Thread(target=pipe,args=(td,s),daemon=True).start()\n  elif r=='teacher_attach':\n   with lock:\n    e=pending.get(info.get('conn_id'))\n    if e:e[2]=s;e[1].set()\n except:s.close()\nsrv=socket.socket();srv.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1);srv.bind((HOST,PORT));srv.listen(100)\nwhile True:c,a=srv.accept();threading.Thread(target=handle,args=(c,a),daemon=True).start()\n";
    }
}