using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace TeacherAdmin
{
    public partial class TeacherApp
    {
        private bool IsDark => _set.dark_theme;
        private SolidColorBrush BgWin => BrushHex(IsDark ? "#0f172a" : "#f1f5f9");
        private SolidColorBrush BgBar => BrushHex(IsDark ? "#0b1120" : "#e2e8f0");
        private SolidColorBrush BgPanel => BrushHex(IsDark ? "#162033" : "#ffffff");
        private SolidColorBrush BgCard => BrushHex(IsDark ? "#1e293b" : "#f8fafc");
        private SolidColorBrush BgLog => BrushHex(IsDark ? "#020617" : "#f8fafc");
        private SolidColorBrush FgText => BrushHex(IsDark ? "#f8fafc" : "#0f172a");
        private SolidColorBrush FgMuted => BrushHex(IsDark ? "#94a3b8" : "#475569");
        private SolidColorBrush BrdCol => BrushHex(IsDark ? "#334155" : "#cbd5e1");

        private readonly List<Border> _toolGroups = new();
        private Button _themeBtn = null!, _langBtn = null!, _netBtn = null!;
        private Border _profBox = null!, _fullBar = null!;
        private TextBlock _profTitleLbl = null!, _leftTitleLbl = null!, _logTitleLbl = null!;

        private static Button Btn(string text, string hex, Action onClick, Thickness? m = null, double w = double.NaN)
        {
            var b = new Button
            {
                Content = text, Background = BrushHex(hex), Foreground = Brushes.White, BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 5, 10, 5), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand,
                Margin = m ?? new Thickness(2), Height = 30
            };
            if (!double.IsNaN(w)) b.Width = w;
            b.Click += (_, _) => onClick();
            return b;
        }

        private TextBlock Lbl(string text, bool muted = false, bool bold = false, double size = 12) => new()
        {
            Text = text, Foreground = muted ? FgMuted : FgText,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, FontSize = size
        };

        private Border ToolGroup(params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var it in items) sp.Children.Add(it);
            var b = new Border { Background = BgCard, CornerRadius = new CornerRadius(6), Padding = new Thickness(3), Margin = new Thickness(0, 0, 6, 0), Child = sp };
            _toolGroups.Add(b);
            return b;
        }

        private static void ApplyModernButtonStyle()
        {
            var btnStyle = new Style(typeof(Button));
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            var trgH = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            trgH.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85));
            var trgP = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            trgP.Setters.Add(new Setter(UIElement.OpacityProperty, 0.70));
            tpl.Triggers.Add(trgH); tpl.Triggers.Add(trgP);
            btnStyle.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            Application.Current.Resources[typeof(Button)] = btnStyle;
        }

        private string? AskText(string title, string prompt, string init = "", bool secret = false)
        {
            string? res = null;
            var w = new Window
            {
                Title = title, Width = 440, Height = 185, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = MainWindow.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Owner = MainWindow.IsVisible ? MainWindow : null,
                Background = BgWin, Foreground = FgText
            };
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(new TextBlock { Text = prompt, Foreground = FgText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            Control box = secret
                ? new PasswordBox { Background = BgCard, Foreground = FgText, Padding = new Thickness(6), BorderBrush = BrdCol, BorderThickness = new Thickness(1) }
                : new TextBox { Text = init, Background = BgCard, Foreground = FgText, Padding = new Thickness(6), BorderBrush = BrdCol, BorderThickness = new Thickness(1) };
            sp.Children.Add(box);
            void Submit() { res = secret ? ((PasswordBox)box).Password : ((TextBox)box).Text; w.Close(); }
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Submit(); };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            row.Children.Add(Btn(Lang.T("Cancel"), "#475569", () => w.Close(), new Thickness(0, 0, 8, 0)));
            row.Children.Add(Btn(Lang.T("Ok"), "#2563eb", Submit, new Thickness(0)));
            sp.Children.Add(row);
            w.Content = sp; box.Focus(); w.ShowDialog();
            return res;
        }

        private bool PromptTeacherLogin()
        {
            bool ok = false;
            var w = new Window { Title = $"🔐 {Program.AppName}", Width = 390, Height = 220, ResizeMode = ResizeMode.NoResize, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = BgWin, Foreground = FgText };
            var sp = new StackPanel { Margin = new Thickness(20) };
            sp.Children.Add(new TextBlock { Text = $"🔐 {Program.AppName}", Foreground = FgText, FontSize = 16, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = Lang.T("LoginPrompt"), Foreground = FgMuted, Margin = new Thickness(0, 6, 0, 10), HorizontalAlignment = HorizontalAlignment.Center });
            var pb = new PasswordBox { Background = BgCard, Foreground = FgText, Padding = new Thickness(7), BorderBrush = BrdCol, BorderThickness = new Thickness(1) };
            var err = new TextBlock { Foreground = BrushHex("#ef4444"), Margin = new Thickness(0, 4, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
            void Check() { if (HashPw(pb.Password) == _set.teacher_pw_hash) { ok = true; w.Close(); } else { err.Text = Lang.T("WrongPw"); pb.Clear(); } }
            pb.KeyDown += (_, e) => { if (e.Key == Key.Enter) Check(); };
            sp.Children.Add(pb); sp.Children.Add(err);
            sp.Children.Add(Btn(Lang.T("LoginBtn"), "#2563eb", Check, new Thickness(0, 4, 0, 0), 150));
            w.Content = sp; pb.Focus(); w.ShowDialog();
            return ok;
        }

        private void ToggleTheme()
        {
            _set.dark_theme = !_set.dark_theme;
            SaveJson(_setPath, _set);
            ApplyTheme();
            if (_setWin != null && _setWin.IsVisible) { _setWin.Close(); OpenSettingsWindow(3); }
        }

        private void ToggleLanguage()
        {
            Lang.Current = Lang.Current == "ru" ? "en" : "ru";
            _set.lang = Lang.Current;
            SaveJson(_setPath, _set);
            BuildUi();
            RefreshProfileCombo();
            RefreshFavoritesBar();
            if (_setWin != null && _setWin.IsVisible) { _setWin.Close(); OpenSettingsWindow(3); }
        }

        private void RefreshNetBtnState()
        {
            bool netActive = _relay.IsRunning || !string.IsNullOrWhiteSpace(_set.relay_server);
            _netBtn.Content = netActive ? Lang.T("NetModeInt") : Lang.T("NetModeLan");
            _netBtn.Background = BrushHex(netActive ? "#059669" : "#0284c7");
        }

        private void OpenNetModePopup()
        {
            var w = new Window { Title = Lang.T("NetQuickTitle"), Width = 470, Height = 300, ResizeMode = ResizeMode.NoResize, Owner = MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = BgWin, Foreground = FgText };
            var sp = new StackPanel { Margin = new Thickness(16) };
            bool netActive = _relay.IsRunning || !string.IsNullOrWhiteSpace(_set.relay_server);
            sp.Children.Add(Lbl(netActive ? Lang.T("NetLanAndInt") : Lang.T("NetLanOnly"), false, true, 14));

            string localIp = GetLocalIps().FirstOrDefault() ?? "127.0.0.1";
            var ipInfo = Lbl($"LAN IP: {localIp}   |   Public IP: ...", true, false, 12);
            ipInfo.Margin = new Thickness(0, 6, 0, 12);
            sp.Children.Add(ipInfo);
            string pubIp = "";
            _ = Task.Run(async () => { try { using var h = new HttpClient(); pubIp = (await h.GetStringAsync("https://api.ipify.org")).Trim(); RunOnUi(() => { if (w.IsVisible) ipInfo.Text = $"LAN IP: {localIp}   |   Public IP: {pubIp}"; }); } catch { } });

            var rBtn = Btn(_relay.IsRunning ? $"{Lang.T("StopRelay")} (:{Program.RelayPort})" : $"{Lang.T("StartRelay")} (:{Program.RelayPort})", _relay.IsRunning ? "#dc2626" : "#2563eb", () =>
            {
                if (_relay.IsRunning) _relay.Stop();
                else if (!_relay.Start(Program.RelayPort, out string err)) MessageBox.Show(err);
                RefreshNetBtnState();
                w.Close();
                OpenNetModePopup();
            }, new Thickness(0, 0, 0, 8));
            sp.Children.Add(rBtn);

            sp.Children.Add(Btn(Lang.T("NetCopyCfg"), "#16a34a", () =>
            {
                string addr = !string.IsNullOrWhiteSpace(_set.relay_server) ? $"Relay: {_set.relay_server} | Room: {_set.relay_room}" : $"Direct IP: {(string.IsNullOrEmpty(pubIp) ? localIp : pubIp)}:55557";
                Clipboard.SetText(addr);
                MessageBox.Show(addr);
            }, new Thickness(0, 0, 0, 8)));

            sp.Children.Add(Btn(Lang.T("Settings") + " -> " + Lang.T("TabNet"), "#334155", () => { w.Close(); OpenSettingsWindow(0); }));
            w.Content = sp; w.ShowDialog();
        }

        private void ApplyTheme()
        {
            MainWindow.Title = $"{Program.AppName} — {Lang.T("RoleTeacher")} (v{Program.AppVersion})";
            MainWindow.Background = BgWin;
            MainWindow.Foreground = FgText;
            _toolbar.Background = BgBar;
            _favBar.Background = BgCard;
            _statusBar.Background = BgBar;
            _statusText.Foreground = FgMuted;
            _logPanel.Background = BgBar;
            _logBox.Background = BgLog;
            _logBox.Foreground = FgText;
            _logTitleLbl.Foreground = FgText;
            _leftPanel.Background = BgPanel;
            _profBox.Background = BgCard;
            _profTitleLbl.Foreground = FgMuted;
            _leftTitleLbl.Foreground = FgText;
            _fullBar.Background = BgPanel;
            _fullTitle.Foreground = FgText;
            _ctrlSwitch.Foreground = FgText;
            _themeBtn.Content = IsDark ? "☀️" : "🌙";
            _langBtn.Content = $"🌐 {Lang.Current.ToUpper()}";
            foreach (var g in _toolGroups) g.Background = BgCard;

            RefreshNetBtnState();
            RefreshFavoritesBar();
            RebuildPcList();
            RebuildGrid();
        }

        private void BuildUi()
        {
            ApplyModernButtonStyle();
            _toolGroups.Clear();
            _rootDock = new DockPanel();

            _toolbar = new StackPanel();
            var r1 = new DockPanel { Margin = new Thickness(8, 6, 8, 3) };
            var r1Left = new StackPanel { Orientation = Orientation.Horizontal };
            _leftToggleBtn = Btn(_leftVisible ? Lang.T("WinHide") : Lang.T("WinShow"), "#334155", ToggleLeftPanel, new Thickness(0, 0, 6, 0));
            r1Left.Children.Add(_leftToggleBtn);

            _netBtn = Btn(Lang.T("NetModeLan"), "#0284c7", OpenNetModePopup);
            r1Left.Children.Add(ToolGroup(
                _netBtn,
                Btn(Lang.T("Find"), "#2563eb", () => Task.Run(() => ScanLan(false))),
                Btn(Lang.T("Ip"), "#334155", AddManualIp)
            ));
            _tabGridBtn = Btn(Lang.T("Grid"), _viewMode == "Сетка" ? "#2563eb" : "#334155", () => SetViewMode("Сетка"));
            _tabListBtn = Btn(Lang.T("List"), _viewMode == "Список" ? "#2563eb" : "#334155", () => SetViewMode("Список"));
            _tabWallBtn = Btn(Lang.T("Wall"), _viewMode == "Все окна" ? "#2563eb" : "#334155", () => SetViewMode("Все окна"));
            r1Left.Children.Add(ToolGroup(Btn(Lang.T("All"), "#334155", ToggleSelectAll), _tabGridBtn, _tabListBtn, _tabWallBtn));

            var r1Right = new StackPanel { Orientation = Orientation.Horizontal };
            _msgBadgeBtn = Btn(Lang.T("Messages"), "#334155", OpenMessagesWindow);
            _langBtn = Btn($"🌐 {Lang.Current.ToUpper()}", "#334155", ToggleLanguage, new Thickness(2), 58);
            _themeBtn = Btn("☀️", "#334155", ToggleTheme, new Thickness(2), 34);
            r1Right.Children.Add(_msgBadgeBtn);
            r1Right.Children.Add(Btn(Lang.T("LogBtn"), "#0f766e", ToggleLogPanel));
            r1Right.Children.Add(Btn(Lang.T("Settings"), "#475569", () => OpenSettingsWindow(0)));
            r1Right.Children.Add(_langBtn);
            r1Right.Children.Add(_themeBtn);
            DockPanel.SetDock(r1Right, Dock.Right);
            r1.Children.Add(r1Right);
            r1.Children.Add(r1Left);

            var r2 = new WrapPanel { Margin = new Thickness(8, 2, 8, 6) };
            _demoBtn = Btn(_demoRunning ? Lang.T("DemoStop") : Lang.T("Demo"), _demoRunning ? "#ef4444" : "#7c3aed", ToggleDemo);
            r2.Children.Add(ToolGroup(
                _demoBtn,
                Btn(Lang.T("Lock"), "#dc2626", () => MassLock(true, false)),
                Btn(Lang.T("Unlock"), "#16a34a", () => MassLock(false))
            ));
            r2.Children.Add(ToolGroup(
                Btn(Lang.T("Broadcast"), "#2563eb", BroadcastMessage),
                Btn(Lang.T("File"), "#334155", () => MassFile(null)),
                Btn(Lang.T("RunUrl"), "#334155", () => MassRunOrUrl(null)),
                Btn(Lang.T("Fav"), "#d97706", OpenFavoritesManager)
            ));
            r2.Children.Add(ToolGroup(
                Btn(Lang.T("Screen"), "#334155", () => MassScreenshot(null)),
                Btn(Lang.T("Power"), "#b45309", () => MassPowerMenu(null))
            ));

            _toolbar.Children.Add(r1);
            _toolbar.Children.Add(r2);
            DockPanel.SetDock(_toolbar, Dock.Top);
            _rootDock.Children.Add(_toolbar);

            _favBar = new WrapPanel { Visibility = Visibility.Collapsed };
            DockPanel.SetDock(_favBar, Dock.Top);
            _rootDock.Children.Add(_favBar);

            _statusBar = new Border { Padding = new Thickness(12, 4, 12, 4) };
            _statusText = new TextBlock { FontSize = 11.5 };
            _statusBar.Child = _statusText;
            DockPanel.SetDock(_statusBar, Dock.Bottom);
            _rootDock.Children.Add(_statusBar);

            _logPanel = new Border { Height = 145, Padding = new Thickness(10, 4, 10, 6), Visibility = _logVisible ? Visibility.Visible : Visibility.Collapsed };
            var logDock = new DockPanel();
            var lh = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            _logTitleLbl = new TextBlock { Text = Lang.T("LogTitle"), FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            lh.Children.Add(_logTitleLbl);
            var lbClr = Btn(Lang.T("Clear"), "#475569", () => _logBox.Clear());
            var lbCpy = Btn(Lang.T("Copy"), "#2563eb", () => Clipboard.SetText(_logBox.Text));
            DockPanel.SetDock(lbClr, Dock.Right); DockPanel.SetDock(lbCpy, Dock.Right);
            lh.Children.Add(lbClr); lh.Children.Add(lbCpy);
            DockPanel.SetDock(lh, Dock.Top);
            logDock.Children.Add(lh);
            _logBox = new TextBox { FontFamily = new FontFamily("Consolas"), FontSize = 11, IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0), Padding = new Thickness(6), Text = string.Join("", _logHistory) };
            _logBox.ScrollToEnd();
            logDock.Children.Add(_logBox);
            _logPanel.Child = logDock;
            DockPanel.SetDock(_logPanel, Dock.Bottom);
            _rootDock.Children.Add(_logPanel);

            _leftPanel = new Border { Width = 248, CornerRadius = new CornerRadius(10), Margin = new Thickness(10, 6, 4, 6), Padding = new Thickness(8), Visibility = _leftVisible ? Visibility.Visible : Visibility.Collapsed };
            var lpDock = new DockPanel();

            _profBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 8) };
            var profSp = new StackPanel();
            _profTitleLbl = new TextBlock { Text = Lang.T("ProfileLbl"), FontSize = 11.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
            profSp.Children.Add(_profTitleLbl);
            var profRow = new DockPanel();
            var profGear = Btn("⚙️", "#334155", () => OpenSettingsWindow(2), new Thickness(4, 0, 0, 0), 32);
            DockPanel.SetDock(profGear, Dock.Right);
            _profileCombo = new ComboBox { Height = 28, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black };
            _profileCombo.SelectionChanged += (_, _) => { if (_profileCombo.SelectedItem is string s && s != _prof.active) SwitchProfile(s); };
            profRow.Children.Add(profGear); profRow.Children.Add(_profileCombo);
            profSp.Children.Add(profRow);
            _profBox.Child = profSp;
            DockPanel.SetDock(_profBox, Dock.Top);
            lpDock.Children.Add(_profBox);

            var lpHdr = new DockPanel { Margin = new Thickness(2, 0, 2, 6) };
            _leftTitleLbl = new TextBlock { Text = Lang.T("WinTitle"), FontSize = 13, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            lpHdr.Children.Add(_leftTitleLbl);
            var lpBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            lpBtns.Children.Add(Btn(Lang.T("ShowAll"), "#334155", () => SetAllVisible(true), new Thickness(0, 0, 4, 0)));
            lpBtns.Children.Add(Btn(Lang.T("HideAll"), "#334155", () => SetAllVisible(false), new Thickness(0)));
            DockPanel.SetDock(lpBtns, Dock.Right); lpHdr.Children.Add(lpBtns);
            DockPanel.SetDock(lpHdr, Dock.Top); lpDock.Children.Add(lpHdr);

            _pcListPanel = new StackPanel();
            lpDock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _pcListPanel });
            _leftPanel.Child = lpDock;
            DockPanel.SetDock(_leftPanel, Dock.Left);
            _rootDock.Children.Add(_leftPanel);

            _mainContent = new Grid { Margin = new Thickness(6) };
            _gridPanel = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top };
            _listPanel = new StackPanel();
            _gridScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _gridPanel };
            _mainContent.Children.Add(_gridScroll);

            _wallGrid = new UniformGrid { Visibility = Visibility.Collapsed };
            _mainContent.Children.Add(_wallGrid);

            _wallExitBtn = Btn(Lang.T("WallExit"), "#dc2626", ExitWallMode, new Thickness(0, 12, 0, 0), 300);
            _wallExitBtn.VerticalAlignment = VerticalAlignment.Top;
            _wallExitBtn.HorizontalAlignment = HorizontalAlignment.Center;
            _wallExitBtn.Visibility = Visibility.Collapsed;
            _mainContent.Children.Add(_wallExitBtn);

            _wallHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _wallHideTimer.Tick += (_, _) => { _wallHideTimer.Stop(); if (_wallFullscreen) _wallExitBtn.Visibility = Visibility.Collapsed; };
            _wallGrid.MouseMove += (_, _) => { if (_wallFullscreen) { _wallExitBtn.Visibility = Visibility.Visible; _wallHideTimer.Stop(); _wallHideTimer.Start(); } };

            _fullPanel = new DockPanel { Visibility = Visibility.Collapsed };
            var fBar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var fLeft = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };
            fLeft.Children.Add(Btn(Lang.T("Back"), "#475569", CloseFullscreen));
            _fullTitle = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 14, 0) };
            fLeft.Children.Add(_fullTitle);
            _ctrlSwitch = new CheckBox { Content = Lang.T("ControlChk"), IsChecked = true, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            fLeft.Children.Add(_ctrlSwitch);
            var fRight = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };
            fRight.Children.Add(Btn(Lang.T("FilesPc"), "#0284c7", () => { if (_fullPc != null) OpenFileBrowser(_fullPc); }));
            fRight.Children.Add(Btn(Lang.T("TextBtn"), "#334155", FullPasteText));
            fRight.Children.Add(Btn(Lang.T("HdBtn"), "#334155", () => { if (_fullPc != null) MassScreenshot(new[] { _fullPc }); }));
            DockPanel.SetDock(fRight, Dock.Right);
            fBar.Children.Add(fRight); fBar.Children.Add(fLeft);
            _fullBar = new Border { Child = fBar, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(_fullBar, Dock.Top);
            _fullPanel.Children.Add(_fullBar);

            _fullImgHost = new Border { Background = BrushHex("#0b0f19"), Focusable = true };
            _fullImg = new Image { Stretch = Stretch.Uniform };
            _fullImgHost.Child = _fullImg;
            _fullImgHost.MouseMove += OnFullMouseMove;
            _fullImgHost.MouseDown += OnFullMouseDown;
            _fullImgHost.MouseUp += OnFullMouseUp;
            _fullImgHost.MouseWheel += OnFullMouseWheel;
            _fullImgHost.KeyDown += OnFullKeyDown;
            _fullPanel.Children.Add(_fullImgHost);
            _mainContent.Children.Add(_fullPanel);

            _rootDock.Children.Add(_mainContent);
            MainWindow.Content = _rootDock;

            ApplyTheme();
            UpdateMsgBadge();
        }

        private void SetViewMode(string mode)
        {
            _viewMode = mode;
            _tabGridBtn.Background = BrushHex(mode == "Сетка" ? "#2563eb" : "#334155");
            _tabListBtn.Background = BrushHex(mode == "Список" ? "#2563eb" : "#334155");
            _tabWallBtn.Background = BrushHex(mode == "Все окна" ? "#2563eb" : "#334155");
            if (mode == "Все окна") { if (_fullPc != null) CloseFullscreen(); EnterWallMode(); }
            else { if (_wallFullscreen) ExitWallMode(); RebuildGrid(); }
        }

        private void EnterWallMode()
        {
            _wallFullscreen = true;
            _toolbar.Visibility = Visibility.Collapsed; _favBar.Visibility = Visibility.Collapsed;
            _logPanel.Visibility = Visibility.Collapsed; _statusBar.Visibility = Visibility.Collapsed; _leftPanel.Visibility = Visibility.Collapsed;
            _mainContent.Margin = new Thickness(0);
            MainWindow.WindowStyle = WindowStyle.None; MainWindow.WindowState = WindowState.Maximized;
            _wallExitBtn.Visibility = Visibility.Visible; _wallHideTimer.Start();
            RebuildGrid();
        }

        private void ExitWallMode()
        {
            if (!_wallFullscreen) return;
            _wallFullscreen = false; _wallHideTimer.Stop(); _wallExitBtn.Visibility = Visibility.Collapsed;
            MainWindow.WindowStyle = WindowStyle.SingleBorderWindow; MainWindow.WindowState = WindowState.Normal;
            _toolbar.Visibility = Visibility.Visible; RefreshFavoritesBar(); _statusBar.Visibility = Visibility.Visible;
            if (_logVisible) _logPanel.Visibility = Visibility.Visible;
            if (_leftVisible) _leftPanel.Visibility = Visibility.Visible;
            _mainContent.Margin = new Thickness(6);
            foreach (var pc in _pcs.Values) if (pc.Connected) _ = SendCmdAsync(pc, new { cmd = "quality", high = false });
            SetViewMode("Сетка");
        }

        private void ToggleLeftPanel()
        {
            _leftVisible = !_leftVisible;
            _leftPanel.Visibility = _leftVisible ? Visibility.Visible : Visibility.Collapsed;
            _leftToggleBtn.Content = _leftVisible ? Lang.T("WinHide") : Lang.T("WinShow");
        }

        private void ToggleLogPanel() { _logVisible = !_logVisible; _logPanel.Visibility = _logVisible ? Visibility.Visible : Visibility.Collapsed; }

        private void AttachDynamicContextMenu(FrameworkElement el, RemotePC pc)
        {
            var cm = new ContextMenu();
            el.ContextMenu = cm;
            el.ContextMenuOpening += (_, _) => PopulatePcContextMenu(cm, pc);
        }

        private void RebuildPcList()
        {
            _pcListPanel.Children.Clear();
            foreach (var pc in _pcs.Values.OrderBy(p => p.DisplayName))
            {
                var row = new Border { Background = BgCard, BorderBrush = BrdCol, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 4) };
                var dp = new DockPanel();
                var chk = new CheckBox { Content = pc.DisplayName, IsChecked = pc.Visible, Foreground = FgText, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                chk.Click += (_, _) => { pc.Visible = chk.IsChecked == true; SaveCurrentProfileState(); RebuildGrid(); };
                pc.SideStatusLbl = new TextBlock { Text = "⚪", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
                DockPanel.SetDock(pc.SideStatusLbl, Dock.Right);
                dp.Children.Add(pc.SideStatusLbl); dp.Children.Add(chk);
                row.Child = dp;
                AttachDynamicContextMenu(row, pc);
                _pcListPanel.Children.Add(row);
            }
            UpdateCardStatuses();
        }

        private void RebuildGrid()
        {
            _gridPanel.Children.Clear(); _listPanel.Children.Clear(); _wallGrid.Children.Clear();
            foreach (var pc in _pcs.Values) { pc.CardBorder = null; pc.PreviewImg = null; pc.PreviewPlaceholder = null; pc.StatusLbl = null; pc.AlertLbl = null; pc.LockBtn = null; pc.SelectChk = null; }
            var vis = _pcs.Values.Where(p => p.Visible).OrderBy(p => p.DisplayName).ToList();

            if (_viewMode == "Все окна")
            {
                _gridScroll.Visibility = Visibility.Collapsed; _wallGrid.Visibility = Visibility.Visible;
                int n = Math.Max(1, vis.Count), cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(n))), rows = Math.Max(1, (int)Math.Ceiling((double)n / cols));
                _wallGrid.Columns = cols; _wallGrid.Rows = rows;
                int mw = vis.Count <= 4 ? 1280 : (vis.Count <= 9 ? 960 : 640), ql = vis.Count <= 4 ? 78 : (vis.Count <= 9 ? 74 : 70), dt = vis.Count <= 4 ? 50 : (vis.Count <= 9 ? 70 : 95);
                foreach (var pc in vis)
                {
                    if (pc.Connected) _ = SendCmdAsync(pc, new { cmd = "quality", high = false, max_w = mw, qual = ql, dt });
                    var tile = new Border { Background = BgPanel, BorderBrush = BrdCol, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(5), Margin = new Thickness(2) };
                    pc.CardBorder = tile;
                    var dp = new DockPanel();
                    var hdr = new DockPanel { Margin = new Thickness(6, 2, 6, 2) };
                    hdr.Children.Add(new TextBlock { Text = $"{pc.DisplayName} ({pc.Ip})", Foreground = FgText, FontSize = 11, FontWeight = FontWeights.Bold });
                    pc.StatusLbl = new TextBlock { Text = "⚪", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
                    DockPanel.SetDock(pc.StatusLbl, Dock.Right); hdr.Children.Add(pc.StatusLbl);
                    DockPanel.SetDock(hdr, Dock.Top); dp.Children.Add(hdr);
                    var imgBox = new Grid { Background = BrushHex("#0b0f19") };
                    pc.PreviewPlaceholder = new TextBlock { Text = Lang.T("NoSignal"), Foreground = BrushHex("#64748b"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    pc.PreviewImg = new Image { Stretch = Stretch.Uniform };
                    imgBox.Children.Add(pc.PreviewPlaceholder); imgBox.Children.Add(pc.PreviewImg);
                    imgBox.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { ExitWallMode(); OpenFullscreen(pc); } };
                    dp.Children.Add(imgBox); tile.Child = dp;
                    AttachDynamicContextMenu(tile, pc);
                    pc.FrameDirty = true; _wallGrid.Children.Add(tile);
                }
                UpdateCardStatuses(); return;
            }

            _wallGrid.Visibility = Visibility.Collapsed; _gridScroll.Visibility = Visibility.Visible;

            if (_viewMode == "Список")
            {
                _gridScroll.Content = _listPanel;
                foreach (var pc in vis)
                {
                    var card = new Border { Background = BgPanel, BorderBrush = BrdCol, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Margin = new Thickness(4) };
                    pc.CardBorder = card;
                    var dp = new DockPanel();
                    pc.SelectChk = new CheckBox { IsChecked = pc.Selected, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
                    pc.SelectChk.Click += (_, _) => pc.Selected = pc.SelectChk.IsChecked == true;
                    dp.Children.Add(pc.SelectChk);
                    var prevBox = new Border { Width = 80, Height = 46, Background = BrushHex("#0b0f19"), Margin = new Thickness(0, 0, 10, 0) };
                    pc.PreviewImg = new Image { Stretch = Stretch.Uniform }; prevBox.Child = pc.PreviewImg;
                    prevBox.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) OpenFullscreen(pc); };
                    dp.Children.Add(prevBox);
                    var rBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    rBtns.Children.Add(Btn(Lang.T("ControlBtn"), "#2563eb", () => OpenFullscreen(pc)));
                    rBtns.Children.Add(Btn(Lang.T("FilesBtn"), "#0284c7", () => OpenFileBrowser(pc)));
                    pc.LockBtn = Btn("🔒", "#dc2626", () => ToggleSingleLock(pc)); rBtns.Children.Add(pc.LockBtn);
                    rBtns.Children.Add(Btn("💬", "#2563eb", () => SendIndividualMessage(pc)));
                    rBtns.Children.Add(Btn("🗑️", "#334155", () => RemovePc(pc.Key)));
                    DockPanel.SetDock(rBtns, Dock.Right); dp.Children.Add(rBtns);
                    var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    info.Children.Add(new TextBlock { Text = $"{pc.DisplayName} ({pc.Ip})", Foreground = FgText, FontWeight = FontWeights.Bold, FontSize = 13 });
                    var stRow = new StackPanel { Orientation = Orientation.Horizontal };
                    pc.StatusLbl = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 10, 0) };
                    pc.AlertLbl = new TextBlock { Foreground = BrushHex("#d97706"), FontSize = 11.5, FontWeight = FontWeights.Bold };
                    stRow.Children.Add(pc.StatusLbl); stRow.Children.Add(pc.AlertLbl); info.Children.Add(stRow); dp.Children.Add(info);
                    card.Child = dp;
                    AttachDynamicContextMenu(card, pc);
                    pc.FrameDirty = true; _listPanel.Children.Add(card);
                }
            }
            else
            {
                _gridScroll.Content = _gridPanel;
                int cols = Math.Min(3, Math.Max(1, vis.Count)); _gridPanel.Columns = cols;
                double ph = cols == 1 ? 360 : (cols == 2 ? 250 : 190);
                foreach (var pc in vis)
                {
                    var card = new Border { Background = BgPanel, BorderBrush = BrdCol, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Padding = new Thickness(10), Margin = new Thickness(6) };
                    pc.CardBorder = card;
                    var sp = new StackPanel();
                    var top = new DockPanel();
                    pc.SelectChk = new CheckBox { Content = $"{pc.DisplayName} ({pc.Ip})", IsChecked = pc.Selected, Foreground = FgText, FontWeight = FontWeights.Bold };
                    pc.SelectChk.Click += (_, _) => pc.Selected = pc.SelectChk.IsChecked == true;
                    pc.StatusLbl = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(pc.StatusLbl, Dock.Right); top.Children.Add(pc.StatusLbl); top.Children.Add(pc.SelectChk); sp.Children.Add(top);
                    pc.AlertLbl = new TextBlock { Foreground = BrushHex("#d97706"), FontWeight = FontWeights.Bold, FontSize = 11.5, Height = 18 };
                    sp.Children.Add(pc.AlertLbl);
                    var pHost = new Grid { Height = ph, Background = BrushHex("#0b0f19"), Margin = new Thickness(0, 4, 0, 6), Cursor = Cursors.Hand };
                    pc.PreviewPlaceholder = new TextBlock { Text = Lang.T("NoSignal"), Foreground = BrushHex("#64748b"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    pc.PreviewImg = new Image { Stretch = Stretch.Uniform }; pHost.Children.Add(pc.PreviewPlaceholder); pHost.Children.Add(pc.PreviewImg);
                    pHost.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) OpenFullscreen(pc); };
                    sp.Children.Add(pHost);
                    var bot = new DockPanel();
                    var del = Btn("🗑️", "#334155", () => RemovePc(pc.Key)); DockPanel.SetDock(del, Dock.Right); bot.Children.Add(del);
                    bot.Children.Add(Btn(Lang.T("ControlBtn"), "#2563eb", () => OpenFullscreen(pc)));
                    bot.Children.Add(Btn(Lang.T("MenuBtn"), "#334155", () => { PopulatePcContextMenu(card.ContextMenu!, pc); card.ContextMenu!.PlacementTarget = card; card.ContextMenu!.IsOpen = true; }));
                    pc.LockBtn = Btn("🔒", "#dc2626", () => ToggleSingleLock(pc)); bot.Children.Add(pc.LockBtn);
                    bot.Children.Add(Btn("💬", "#2563eb", () => SendIndividualMessage(pc)));
                    sp.Children.Add(bot);
                    card.Child = sp;
                    AttachDynamicContextMenu(card, pc);
                    pc.FrameDirty = true; _gridPanel.Children.Add(card);
                }
            }
            UpdateCardStatuses();
        }

        private void PopulatePcContextMenu(ContextMenu cm, RemotePC pc)
        {
            cm.Items.Clear();
            void Add(string txt, Action act) { var mi = new MenuItem { Header = txt }; mi.Click += (_, _) => act(); cm.Items.Add(mi); }

            if (pc.Alert != null)
            {
                Add($"{Lang.T("AcceptStatus")} ({pc.Alert.text})", () => ClearStudentAlert(pc));
                cm.Items.Add(new Separator());
            }

            Add($"{Lang.T("DirectMsg")} ({pc.DisplayName})", () => SendIndividualMessage(pc));
            Add(Lang.T("Rename"), () => RenamePc(pc));
            cm.Items.Add(new Separator());
            Add(Lang.T("ControlScreen"), () => OpenFullscreen(pc));
            Add(Lang.T("FilesStudent"), () => OpenFileBrowser(pc));
            Add(Lang.T("LockTemp"), () => SetSingleLock(pc, true, false));
            Add(Lang.T("LockPerm"), () => SetSingleLock(pc, true, true));
            Add(Lang.T("UnlockAny"), () => SetSingleLock(pc, false, false));
            Add(Lang.T("IndivPw"), () => SetIndividualPcPassword(pc));
            cm.Items.Add(new Separator());
            Add(Lang.T("SendFile"), () => MassFile(new[] { pc }));
            Add(Lang.T("OpenUrlRun"), () => MassRunOrUrl(new[] { pc }));
            if (_favs.Count > 0)
            {
                var fm = new MenuItem { Header = Lang.T("Favs") };
                foreach (var fav in _favs) { var sub = new MenuItem { Header = $"▶ {fav.name}" }; sub.Click += (_, _) => LaunchTargetOnPcs(fav.target, new[] { pc }); fm.Items.Add(sub); }
                cm.Items.Add(fm);
            }
            Add(Lang.T("HdShot"), () => MassScreenshot(new[] { pc }));
            cm.Items.Add(new Separator());
            Add(Lang.T("UpdAgent"), () => { if (pc.Connected) _ = SendCmdAsync(pc, new { cmd = "update_github" }); });
            Add(Lang.T("PowerMenu"), () => MassPowerMenu(new[] { pc }));
            Add(Lang.T("RemovePc"), () => RemovePc(pc.Key));
        }

        private void UpdateCardStatuses()
        {
            int online = 0;
            foreach (var pc in _pcs.Values)
            {
                if (pc.Connected)
                {
                    online++;
                    string dot = pc.Alert != null ? "✋" : (pc.PermLocked ? "🔐" : (pc.Locked ? "🔒" : (pc.Demo ? "📺" : "🟢")));
                    if (pc.SideStatusLbl != null) pc.SideStatusLbl.Text = dot;
                    if (pc.StatusLbl != null)
                    {
                        pc.StatusLbl.Text = pc.PermLocked ? Lang.T("PermLocked") : (pc.Locked ? Lang.T("Locked") : (pc.Demo ? Lang.T("DemoSt") : Lang.T("Online")));
                        pc.StatusLbl.Foreground = BrushHex(pc.PermLocked || pc.Locked ? "#ef4444" : (pc.Demo ? "#a855f7" : "#16a34a"));
                    }
                    if (pc.LockBtn != null)
                    {
                        pc.LockBtn.Content = pc.PermLocked ? "🔐" : (pc.Locked ? "🔓" : "🔒");
                        pc.LockBtn.Background = BrushHex(pc.PermLocked ? "#991b1b" : (pc.Locked ? "#16a34a" : "#dc2626"));
                    }
                }
                else
                {
                    if (pc.SideStatusLbl != null) pc.SideStatusLbl.Text = "⚪";
                    if (pc.StatusLbl != null) { pc.StatusLbl.Text = Lang.T("Offline"); pc.StatusLbl.Foreground = FgMuted; }
                    if (pc.PreviewImg != null) pc.PreviewImg.Source = null;
                    if (pc.PreviewPlaceholder != null) { pc.PreviewPlaceholder.Text = Lang.T("OfflineShort"); pc.PreviewPlaceholder.Visibility = Visibility.Visible; }
                }
                if (pc.AlertLbl != null) pc.AlertLbl.Text = pc.Alert != null ? $"📣 {pc.Alert.text}" : "";
                if (pc.CardBorder != null) pc.CardBorder.BorderBrush = pc.Alert != null ? BrushHex("#f59e0b") : (pc.Locked || pc.PermLocked ? BrushHex("#ef4444") : BrdCol);
            }
            SetStatus($"{Program.AppShort} | " + string.Format(Lang.T("StatusLine"), _prof.active, _pcs.Count, online));
        }

        private void RenamePc(RemotePC pc) { string? nm = AskText(Lang.T("Rename"), $"{pc.Ip}:", pc.DisplayName); if (nm != null) { pc.CustomName = string.IsNullOrWhiteSpace(nm) ? null : nm.Trim(); SaveCurrentProfileState(); SaveComputers(); RebuildPcList(); RebuildGrid(); } }
        private void SetAllVisible(bool v) { foreach (var pc in _pcs.Values) pc.Visible = v; SaveCurrentProfileState(); RebuildPcList(); RebuildGrid(); }
        private void ToggleSelectAll() { bool all = _pcs.Values.All(p => p.Selected); foreach (var pc in _pcs.Values) pc.Selected = !all; RebuildGrid(); }
        private void AddManualIp() { string? ip = AskText(Lang.T("Ip"), "IP:", "192.168.10.2"); if (!string.IsNullOrWhiteSpace(ip)) AddOrUpdatePc(ip.Trim()); }

        private void SendIndividualMessage(RemotePC pc) { if (!pc.Connected) return; string? txt = AskText($"{Lang.T("DirectMsg")} -> {pc.DisplayName}", $"{pc.DisplayName}:"); if (!string.IsNullOrEmpty(txt)) _ = SendCmdAsync(pc, new { cmd = "msg", title = $"📩 {Program.AppShort}", text = txt }); }
        private void BroadcastMessage() { var on = _pcs.Values.Where(p => p.Connected).ToList(); if (on.Count == 0) return; string? txt = AskText(Lang.T("Broadcast"), $"({on.Count} PC):"); if (!string.IsNullOrEmpty(txt)) foreach (var pc in on) _ = SendCmdAsync(pc, new { cmd = "msg", title = $"📢 {Program.AppShort}", text = txt }); }

        private void LaunchTargetOnPcs(string target, IEnumerable<RemotePC> pcs) { string t = target.Trim(); object cmd = t.StartsWith("http://") || t.StartsWith("https://") ? new { cmd = "url", url = t } : new { cmd = "run", target = t }; foreach (var pc in pcs.Where(p => p.Connected)) _ = SendCmdAsync(pc, cmd); }
        private void MassRunOrUrl(IEnumerable<RemotePC>? exp) { var t = GetTargets(exp); if (t.Count == 0) return; string? val = AskText(Lang.T("RunUrl"), "URL / App:", "https://google.com"); if (!string.IsNullOrWhiteSpace(val)) LaunchTargetOnPcs(val, t); }

        private void MassFile(IEnumerable<RemotePC>? exp)
        {
            var t = GetTargets(exp); if (t.Count == 0) return;
            var dlg = new WinForms.OpenFileDialog(); if (dlg.ShowDialog() != WinForms.DialogResult.OK) return;
            bool open = MessageBox.Show(Lang.Current == "en" ? "Open file automatically on student PC?" : "Открыть файл на ПК после получения?", Program.AppShort, MessageBoxButton.YesNo) == MessageBoxResult.Yes;
            byte[] raw = File.ReadAllBytes(dlg.FileName), meta = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { name = Path.GetFileName(dlg.FileName), open }));
            byte[] pkt = new byte[4 + meta.Length + raw.Length]; BitConverter.GetBytes(IPAddress.HostToNetworkOrder(meta.Length)).CopyTo(pkt, 0); meta.CopyTo(pkt, 4); raw.CopyTo(pkt, 4 + meta.Length);
            foreach (var pc in t) _ = SendPacketAsync(pc, (byte)'T', pkt);
        }

        private void MassScreenshot(IEnumerable<RemotePC>? exp) { foreach (var pc in GetTargets(exp)) _ = SendCmdAsync(pc, new { cmd = "take_screenshot" }); }

        private void MassPowerMenu(IEnumerable<RemotePC>? exp)
        {
            var t = GetTargets(exp); if (t.Count == 0) return;
            var w = new Window { Title = Lang.T("Power"), Width = 300, Height = 195, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = MainWindow, Background = BgWin, Foreground = FgText };
            var sp = new StackPanel { Margin = new Thickness(16) };
            void DoP(string mode) { if (MessageBox.Show($"{mode} ({t.Count} PC)?", Program.AppShort, MessageBoxButton.YesNo) == MessageBoxResult.Yes) { foreach (var pc in t) _ = SendCmdAsync(pc, new { cmd = "power", mode }); w.Close(); } }
            sp.Children.Add(Btn("🔄 Reboot", "#d97706", () => DoP("reboot")));
            sp.Children.Add(Btn("⏻ Shutdown", "#dc2626", () => DoP("shutdown")));
            sp.Children.Add(Btn("🚪 Logoff", "#475569", () => DoP("logoff")));
            w.Content = sp; w.ShowDialog();
        }

        private void HandleHdShot(RemotePC pc, byte[] jpg)
        {
            Directory.CreateDirectory(_shotsDir);
            string fn = $"{pc.DisplayName}_{pc.Ip}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_HD.jpg";
            File.WriteAllBytes(Path.Combine(_shotsDir, fn), jpg);
            if (MessageBox.Show($"{fn}\nOpen folder?", "HD Screenshot", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(_shotsDir) { UseShellExecute = true });
        }

        private void HandleStudentFile(RemotePC pc, byte[] payload)
        {
            int hlen = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(payload, 0));
            var meta = JsonDocument.Parse(Encoding.UTF8.GetString(payload, 4, hlen)).RootElement;
            string fn = Path.GetFileName(meta.GetProperty("name").GetString() ?? "file.bin");
            bool req = meta.TryGetProperty("requested", out var r) && r.GetBoolean();
            string? dst = null;
            foreach (var k in _pendingSavePaths.Keys.ToList()) if (k.Item1 == pc.Ip && Path.GetFileName(k.Item2) == fn) { dst = _pendingSavePaths[k]; _pendingSavePaths.Remove(k); break; }
            if (dst == null) { string dir = Path.Combine(_recvDir, $"{pc.DisplayName}_{pc.Ip}"); Directory.CreateDirectory(dir); dst = Path.Combine(dir, fn); }
            using (var fs = File.Create(dst)) fs.Write(payload, 4 + hlen, payload.Length - 4 - hlen);
            if (req) MessageBox.Show($"Saved:\n{dst}");
            else if (MessageBox.Show($"{pc.DisplayName} sent:\n{fn}\nOpen folder?", "File", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(Path.GetDirectoryName(dst)!) { UseShellExecute = true });
        }

        private void OpenFileBrowser(RemotePC pc)
        {
            if (!pc.Connected) return;
            _fbWin?.Close(); _fbPc = pc;
            _fbWin = new Window { Title = $"{pc.DisplayName} ({pc.Ip})", Width = 680, Height = 500, Owner = MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = BgWin, Foreground = FgText };
            var dp = new DockPanel { Margin = new Thickness(10) };
            var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var (lbl, p) in new[] { ("Desktop", "__DESKTOP__"), ("Downloads", "__DOWNLOADS__"), ("Documents", "__DOCS__"), ("Drives", "__DRIVES__") })
                top.Children.Add(Btn(lbl, "#334155", () => _ = SendCmdAsync(pc, new { cmd = "list_dir", path = p })));
            top.Children.Add(Btn("⬆ Up", "#475569", () => { string? par = Path.GetDirectoryName(_fbCurPath.TrimEnd('\\', '/')); _ = SendCmdAsync(pc, new { cmd = "list_dir", path = string.IsNullOrEmpty(par) ? "__DRIVES__" : par }); }));
            DockPanel.SetDock(top, Dock.Top); dp.Children.Add(top);
            var pb = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            _fbPathTb = new TextBox { Background = BgCard, Foreground = FgText, Padding = new Thickness(6), BorderBrush = BrdCol, BorderThickness = new Thickness(1) };
            var go = Btn("➜ Go", "#2563eb", () => _ = SendCmdAsync(pc, new { cmd = "list_dir", path = _fbPathTb.Text.Trim() }));
            DockPanel.SetDock(go, Dock.Right); pb.Children.Add(go); pb.Children.Add(_fbPathTb);
            DockPanel.SetDock(pb, Dock.Top); dp.Children.Add(pb);
            var dl = Btn("📥 Download", "#16a34a", () =>
            {
                if (_fbList?.SelectedIndex is not int idx || idx < 0 || idx >= _fbItems.Count || _fbItems[idx].dir) return;
                string rPath = Path.Combine(_fbCurPath, _fbItems[idx].name);
                var sfd = new WinForms.SaveFileDialog { FileName = _fbItems[idx].name };
                if (sfd.ShowDialog() == WinForms.DialogResult.OK) { _pendingSavePaths[(pc.Ip, rPath)] = sfd.FileName; _ = SendCmdAsync(pc, new { cmd = "get_file", path = rPath }); }
            });
            DockPanel.SetDock(dl, Dock.Bottom); dp.Children.Add(dl);
            _fbList = new ListBox { Background = BgLog, Foreground = FgText, BorderBrush = BrdCol, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8) };
            _fbList.MouseDoubleClick += (_, _) => { int idx = _fbList.SelectedIndex; if (idx >= 0 && idx < _fbItems.Count && _fbItems[idx].dir) _ = SendCmdAsync(pc, new { cmd = "list_dir", path = _fbCurPath == "__DRIVES__" ? _fbItems[idx].name : Path.Combine(_fbCurPath, _fbItems[idx].name) }); };
            dp.Children.Add(_fbList); _fbWin.Content = dp; _fbWin.Show();
            _ = SendCmdAsync(pc, new { cmd = "list_dir", path = "__DESKTOP__" });
        }

        private void HandleDirResponse(RemotePC pc, JsonElement d)
        {
            if (_fbWin == null || !_fbWin.IsVisible || _fbPc != pc) return;
            if (d.TryGetProperty("error", out var er) && er.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(er.GetString())) { MessageBox.Show(er.GetString()); return; }
            _fbCurPath = d.GetProperty("path").GetString() ?? ""; _fbPathTb!.Text = _fbCurPath;
            _fbItems.Clear(); _fbList!.Items.Clear();
            foreach (var it in d.GetProperty("items").EnumerateArray())
            {
                string nm = it.GetProperty("name").GetString() ?? ""; bool dir = it.GetProperty("dir").GetBoolean(); long sz = it.GetProperty("size").GetInt64();
                _fbItems.Add((nm, dir, sz)); _fbList.Items.Add(dir ? $"📁 {nm}" : $"📄 {nm} ({Math.Max(1, sz / 1024)} KB)");
            }
        }

        private void HandleStudentMsg(RemotePC pc, JsonElement d)
        {
            string kind = d.GetProperty("kind").GetString() ?? "chat", text = d.GetProperty("text").GetString() ?? "";
            bool active = !d.TryGetProperty("active", out var a) || a.GetBoolean();
            if (kind == "clear" || (kind == "hand" && !active)) pc.Alert = null;
            else
            {
                var item = new StudentMsgItem { pc_key = pc.Key, name = pc.DisplayName, ip = pc.Ip, kind = kind, text = text, time = DateTime.Now.ToString("HH:mm:ss") };
                pc.Alert = item; _messages.Add(item); if (_messages.Count > 100) _messages.RemoveAt(0);
                _unreadAlerts++; Native.MessageBeep(0x40); ShowToast($"🙋 {pc.DisplayName}: {text}");
            }
            UpdateCardStatuses(); UpdateMsgBadge(); _msgWinRefresh?.Invoke();
        }

        private void UpdateMsgBadge()
        {
            int c = Math.Max(_pcs.Values.Count(p => p.Alert != null), _unreadAlerts);
            _msgBadgeBtn.Content = c > 0 ? $"{Lang.T("Messages")} ({c})" : Lang.T("Messages");
            _msgBadgeBtn.Background = BrushHex(c > 0 ? "#d97706" : "#334155");
        }

        private void ShowToast(string text)
        {
            var w = new Window { WindowStyle = WindowStyle.None, Topmost = true, ShowInTaskbar = false, Width = 330, Height = 74, Background = BgCard, Left = SystemParameters.WorkArea.Right - 345, Top = SystemParameters.WorkArea.Bottom - 90 };
            var dp = new DockPanel(); var b = new Border { Width = 6, Background = BrushHex("#f59e0b") }; DockPanel.SetDock(b, Dock.Left); dp.Children.Add(b);
            dp.Children.Add(new TextBlock { Text = text, Foreground = FgText, FontWeight = FontWeights.Bold, Padding = new Thickness(12), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            w.Content = dp; w.MouseLeftButtonDown += (_, _) => { w.Close(); OpenMessagesWindow(); }; w.Show();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) }; t.Tick += (_, _) => { t.Stop(); w.Close(); }; t.Start();
        }

        private void ClearStudentAlert(RemotePC pc)
        {
            pc.Alert = null;
            if (pc.Connected) _ = SendCmdAsync(pc, new { cmd = "clear_hand" });
            UpdateCardStatuses(); UpdateMsgBadge(); _msgWinRefresh?.Invoke();
        }

        private void OpenMessagesWindow()
        {
            _unreadAlerts = 0; UpdateMsgBadge();
            if (_msgWin != null && _msgWin.IsVisible) { _msgWin.Activate(); _msgWinRefresh?.Invoke(); return; }
            _msgWin = new Window { Title = $"{Lang.T("MsgWinTitle")} — {Program.AppShort}", Width = 660, Height = 520, Owner = MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = BgWin, Foreground = FgText };
            var sp = new StackPanel { Margin = new Thickness(12) };
            sp.Children.Add(Lbl(Lang.T("ActiveSig"), false, true));
            var actBox = new StackPanel();
            sp.Children.Add(new ScrollViewer { Height = 160, Content = actBox, Margin = new Thickness(0, 4, 0, 10) });
            sp.Children.Add(Lbl(Lang.T("MsgHist"), false, true));
            var histBox = new StackPanel();
            sp.Children.Add(new ScrollViewer { Height = 240, Content = histBox, Margin = new Thickness(0, 4, 0, 0) });

            void Render()
            {
                actBox.Children.Clear(); histBox.Children.Clear();
                foreach (var pc in _pcs.Values.Where(p => p.Alert != null))
                {
                    var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3), Background = BgCard };
                    var r = new StackPanel { Orientation = Orientation.Horizontal };
                    r.Children.Add(Btn(Lang.T("AcceptBtn"), "#16a34a", () => ClearStudentAlert(pc)));
                    r.Children.Add(Btn(Lang.T("ReplyBtn"), "#2563eb", () => SendIndividualMessage(pc)));
                    r.Children.Add(Btn(Lang.T("ScreenBtn"), "#334155", () => { _msgWin.Close(); OpenFullscreen(pc); }));
                    DockPanel.SetDock(r, Dock.Right); row.Children.Add(r);
                    row.Children.Add(new TextBlock { Text = $" {pc.DisplayName}: {pc.Alert!.text} [{pc.Alert.time}]", Foreground = FgText, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Bold });
                    actBox.Children.Add(row);
                }
                foreach (var m in _messages.AsEnumerable().Reverse())
                {
                    var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Background = BgPanel };
                    if (_pcs.TryGetValue(m.pc_key, out var pRef)) { var b = Btn("💬", "#2563eb", () => SendIndividualMessage(pRef)); DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
                    row.Children.Add(new TextBlock { Text = $" [{m.time}] {m.name}: {m.text}", Foreground = FgText, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                    histBox.Children.Add(row);
                }
            }
            _msgWinRefresh = Render; Render();
            _msgWin.Content = sp; _msgWin.Show();
        }

        private void RefreshFavoritesBar()
        {
            _favBar.Children.Clear();
            var pinned = _favs.Where(f => f.pinned).ToList();
            if (pinned.Count == 0 || _wallFullscreen) { _favBar.Visibility = Visibility.Collapsed; return; }
            _favBar.Children.Add(new TextBlock { Text = Lang.T("FavPrefix"), Foreground = FgText, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) });
            foreach (var f in pinned)
                _favBar.Children.Add(Btn($"▶ {f.name}", "#1d4ed8", () => LaunchTargetOnPcs(f.target, _pcs.Values.Where(p => p.Connected))));
            _favBar.Visibility = Visibility.Visible;
        }

        private void OpenFavoritesManager()
        {
            var w = new Window { Title = Lang.T("Fav"), Width = 580, Height = 480, Owner = MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = BgWin, Foreground = FgText };
            var dp = new DockPanel { Margin = new Thickness(12) };
            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var nm = new TextBox { Margin = new Thickness(0, 2, 0, 6), Background = BgCard, Foreground = FgText, Padding = new Thickness(5) };
            var tg = new TextBox { Margin = new Thickness(0, 2, 0, 6), Background = BgCard, Foreground = FgText, Padding = new Thickness(5) };
            var pin = new CheckBox { Content = "Pin to bar", IsChecked = true, Foreground = FgText, Margin = new Thickness(0, 0, 0, 6) };
            top.Children.Add(Lbl("Name:")); top.Children.Add(nm);
            top.Children.Add(Lbl("Path / URL:")); top.Children.Add(tg);
            var listSp = new StackPanel();
            void Render()
            {
                listSp.Children.Clear();
                for (int i = 0; i < _favs.Count; i++)
                {
                    int idx = i; var f = _favs[i];
                    var row = new DockPanel { Background = BgCard, Margin = new Thickness(0, 3, 0, 3) };
                    var r = new StackPanel { Orientation = Orientation.Horizontal };
                    var chk = new CheckBox { Content = "Pin", IsChecked = f.pinned, Foreground = FgText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                    chk.Click += (_, _) => { f.pinned = chk.IsChecked == true; SaveJson(_favPath, _favs); RefreshFavoritesBar(); };
                    r.Children.Add(chk); r.Children.Add(Btn(Lang.T("RunAll"), "#16a34a", () => LaunchTargetOnPcs(f.target, _pcs.Values.Where(p => p.Connected))));
                    r.Children.Add(Btn("🗑️", "#dc2626", () => { _favs.RemoveAt(idx); SaveJson(_favPath, _favs); RefreshFavoritesBar(); Render(); }));
                    DockPanel.SetDock(r, Dock.Right); row.Children.Add(r);
                    row.Children.Add(new TextBlock { Text = $" {f.name} ({f.target})", Foreground = FgText, VerticalAlignment = VerticalAlignment.Center });
                    listSp.Children.Add(row);
                }
            }
            top.Children.Add(pin);
            top.Children.Add(Btn("➕ Add", "#16a34a", () => { if (!string.IsNullOrWhiteSpace(nm.Text) && !string.IsNullOrWhiteSpace(tg.Text)) { _favs.Add(new FavItem { name = nm.Text.Trim(), target = tg.Text.Trim(), pinned = pin.IsChecked == true }); SaveJson(_favPath, _favs); RefreshFavoritesBar(); nm.Clear(); tg.Clear(); Render(); } }));
            DockPanel.SetDock(top, Dock.Top); dp.Children.Add(top);
            dp.Children.Add(new ScrollViewer { Content = listSp });
            Render(); w.Content = dp; w.ShowDialog();
        }
    }
}