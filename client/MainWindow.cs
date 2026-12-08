using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;

namespace RemoteLink {
public class MainWindow : Window {
    static readonly FontFamily InterfaceFont = new FontFamily("Times New Roman, KaiTi, STKaiti");
    readonly Api api;
    readonly bool preview;
    LocalState state;
    bool registering, busy, updateBusy, refreshing;
    Release availableRelease;
    DispatcherTimer timer;
    TextBox username, deviceName, search;
    PasswordBox password;
    TextBlock status, accountLabel, pageTitle, pageDescription, authTitle, localName, localState;
    Button authButton, updateButton, loginTab, registerTab, unbindLocal;
    StackPanel loginPanel, signedInPanel;
    Grid devicesPage, accountPage;
    ScrollViewer settingsPage, deviceScroll;
    WrapPanel devices;
    CheckBox remote, files, terminal;
    readonly Dictionary<string, Button> navigation = new Dictionary<string, Button>();
    readonly List<Dictionary<string, object>> cachedDevices = new List<Dictionary<string, object>>();

    public MainWindow(string origin, bool automaticUpdates = true, bool previewMode = false) {
        api = new Api(origin);
        preview = previewMode;
        state = preview ? new LocalState() : Store.Load();
        Title = "澜翻远程";
        Width = 1120; Height = 760; MinWidth = 920; MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = InterfaceFont; FontSize = 18;
        Background = Brushes.White; Foreground = Ink("#171717");
        Resources.Add(typeof(Button), ButtonStyle());

        var shell = new Grid();
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(184) });
        shell.ColumnDefinitions.Add(new ColumnDefinition());
        Content = shell;
        var sidebar = new DockPanel { Margin = new Thickness(20, 28, 20, 20) };
        var rail = new Border { Background = Ink("#F7F7F7"), BorderBrush = Ink("#E9E9E9"), BorderThickness = new Thickness(0, 0, 1, 0), Child = sidebar };
        shell.Children.Add(rail);
        var brand = Text("澜翻远程", 27, true); brand.Margin = new Thickness(0, 0, 0, 42);
        DockPanel.SetDock(brand, Dock.Top); sidebar.Children.Add(brand);
        var bottom = new StackPanel();
        updateButton = Button("检查更新", async () => await CheckForUpdates(false));
        bottom.Children.Add(updateButton);
        DockPanel.SetDock(bottom, Dock.Bottom); sidebar.Children.Add(bottom);
        var nav = new StackPanel();
        foreach (var item in new[] { new[] { "devices", "我的设备" }, new[] { "settings", "本机设置" }, new[] { "account", "我的账号" } }) {
            string key = item[0]; var button = Button(item[1], () => ShowPage(key));
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Padding = new Thickness(18, 13, 18, 13); button.Margin = new Thickness(0, 0, 0, 10);
            navigation.Add(key, button); nav.Children.Add(button);
        }
        sidebar.Children.Add(nav);

        var main = new Grid { Margin = new Thickness(32, 28, 32, 20) };
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition());
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(main, 1); shell.Children.Add(main);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 28) };
        var account = Button("登录 / 注册", () => ShowPage("account"));
        accountLabel = Text("登录 / 注册", 17); account.Content = accountLabel;
        account.Padding = new Thickness(16, 9, 16, 9); account.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(account, Dock.Right); header.Children.Add(account);
        var heading = new StackPanel();
        pageTitle = Text("我的设备", 30, true); pageDescription = Text("连接自己的另一台电脑。", 17);
        pageDescription.Foreground = Ink("#616161"); pageDescription.Margin = new Thickness(0, 6, 0, 0);
        heading.Children.Add(pageTitle); heading.Children.Add(pageDescription); header.Children.Add(heading); main.Children.Add(header);

        var content = new Grid(); Grid.SetRow(content, 1); main.Children.Add(content);
        devicesPage = BuildDevicesPage(); settingsPage = BuildSettingsPage(); accountPage = BuildAccountPage();
        content.Children.Add(devicesPage); content.Children.Add(settingsPage); content.Children.Add(accountPage);
        status = Text("", 16); status.Foreground = Ink("#555555"); status.MaxHeight = 68;
        status.Margin = new Thickness(0, 14, 0, 0); status.Visibility = Visibility.Collapsed;
        Grid.SetRow(status, 2); main.Children.Add(status);
        ShowPage("devices");
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += async (s, e) => {
            if (!busy && state.Token != "") {
                try { await Heartbeat(); await RefreshDevices(); }
                catch { SetStatus("设备状态暂未刷新，请检查网络后重试。"); }
            }
        };
        Loaded += async (s, e) => {
            if (preview) return;
            timer.Start();
            if (state.Token != "") {
                try { await api.Call("/api/me", null, state.Token); ShowWorkspace(); await Heartbeat(); await RefreshDevices(); }
                catch (ApiError ex) { if (ex.Status == 401) { state.Token = ""; Store.Save(state); cachedDevices.Clear(); RenderDevices(); ShowPage("account"); } SetStatus("请重新登录或稍后刷新设备。"); }
                catch { SetStatus("暂时无法连接服务，请检查网络后刷新。"); }
            }
            if (automaticUpdates) await CheckForUpdates(true);
        };
        Closing += async (s, e) => { timer.Stop(); if (!preview) { try { await Heartbeat(false); } catch { } } };
    }

    Grid BuildDevicesPage() {
        var page = new Grid();
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition());
        var local = new Grid();
        local.ColumnDefinitions.Add(new ColumnDefinition()); local.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel(); words.Children.Add(Text("本机", 17));
        localName = Text(Environment.MachineName, 23, true); localName.Margin = new Thickness(0, 10, 16, 8);
        localName.TextWrapping = TextWrapping.NoWrap; localName.TextTrimming = TextTrimming.CharacterEllipsis; words.Children.Add(localName);
        localState = Text("登录后绑定本机", 17); localState.Foreground = Ink("#626262"); words.Children.Add(localState); local.Children.Add(words);
        var configure = Button("设置本机", () => ShowPage("settings")); configure.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(configure, 1); local.Children.Add(configure);
        page.Children.Add(Surface(local, 22));
        var toolbar = new DockPanel { Margin = new Thickness(0, 24, 0, 16) };
        var refresh = Button("刷新", async () => { if (state.Token == "") { ShowPage("account"); return; } try { await RefreshDevices(); SetStatus("设备已刷新。"); } catch { SetStatus("暂时无法刷新，请稍后重试。"); } });
        DockPanel.SetDock(refresh, Dock.Right); toolbar.Children.Add(refresh);
        search = new TextBox { Width = 240, Height = 40, Padding = new Thickness(12, 7, 12, 7), BorderBrush = Ink("#DEDEDE"), BorderThickness = new Thickness(1), ToolTip = "按设备名称搜索", VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 80 };
        search.TextChanged += (s, e) => RenderDevices();
        search.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "搜索设备");
        var searchBox = new Grid { Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
        var hint = Text("搜索设备", 17); hint.Foreground = Ink("#747474"); hint.IsHitTestVisible = false; hint.Margin = new Thickness(13, 0, 0, 0); hint.VerticalAlignment = VerticalAlignment.Center;
        searchBox.Children.Add(search); searchBox.Children.Add(hint);
        search.TextChanged += (s, e) => hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        toolbar.Children.Add(searchBox); Grid.SetRow(toolbar, 1); page.Children.Add(toolbar);
        devices = new WrapPanel { Orientation = Orientation.Horizontal };
        deviceScroll = new ScrollViewer { Content = devices, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        deviceScroll.SizeChanged += (s, e) => ResizeCards();
        Grid.SetRow(deviceScroll, 2); page.Children.Add(deviceScroll);
        UpdateLocalCard(); RenderDevices(); return page;
    }

    ScrollViewer BuildSettingsPage() {
        var panel = new StackPanel { Width = 520, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(Label("本机名称")); deviceName = Input(Environment.MachineName); deviceName.Text = Environment.MachineName; panel.Children.Add(deviceName);
        var permissions = new StackPanel(); permissions.Children.Add(Text("允许其他设备", 21, true));
        remote = Check("远程操控与剪贴板", state.Remote); files = Check("文件传输", state.Files); terminal = Check("独立终端", state.Terminal);
        permissions.Children.Add(remote); permissions.Children.Add(files); permissions.Children.Add(terminal);
        var box = Surface(permissions, 20); box.Margin = new Thickness(0, 14, 0, 20); panel.Children.Add(box);
        var actions = new WrapPanel();
        var save = Button("保存并绑定本机", async () => await ConfigureHost(), true); save.HorizontalAlignment = HorizontalAlignment.Left; actions.Children.Add(save);
        unbindLocal = Button("解绑本机", async () => { if (state.DeviceId != "") await Remove(state.DeviceId); }); unbindLocal.Margin = new Thickness(12, 0, 0, 0); actions.Children.Add(unbindLocal); panel.Children.Add(actions);
        var tip = Text("首次配置需要管理员授权。", 17); tip.Foreground = Ink("#626262"); tip.Margin = new Thickness(0, 14, 0, 26); panel.Children.Add(tip);
        var display = new Expander { Header = "虚拟显示器", FontSize = 18, Padding = new Thickness(0, 10, 0, 10) };
        var advanced = new StackPanel();
        var note = Text("安装驱动后，从远控窗口添加虚拟屏幕。", 17); note.Margin = new Thickness(0, 14, 0, 10); advanced.Children.Add(note);
        var driver = Button("配置显示驱动", async () => await ConfigureDriver()); driver.HorizontalAlignment = HorizontalAlignment.Left; advanced.Children.Add(driver); display.Content = advanced; panel.Children.Add(display);
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    Grid BuildAccountPage() {
        var page = new Grid();
        loginPanel = new StackPanel { Width = 340, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        authTitle = Text("欢迎回来", 30, true); authTitle.Margin = new Thickness(0, 0, 0, 24); loginPanel.Children.Add(authTitle);
        var tabs = new Grid(); tabs.ColumnDefinitions.Add(new ColumnDefinition()); tabs.ColumnDefinitions.Add(new ColumnDefinition());
        loginTab = Button("登录", () => SetRegistration(false), true); registerTab = Button("注册", () => SetRegistration(true));
        loginTab.Margin = new Thickness(0, 0, 6, 18); registerTab.Margin = new Thickness(6, 0, 0, 18); tabs.Children.Add(loginTab); Grid.SetColumn(registerTab, 1); tabs.Children.Add(registerTab); loginPanel.Children.Add(tabs);
        loginPanel.Children.Add(Label("用户名")); username = Input("用户名"); username.MaxLength = 32; loginPanel.Children.Add(username);
        loginPanel.Children.Add(Label("密码")); password = new PasswordBox { Height = 44, Padding = new Thickness(12, 8, 12, 8), BorderBrush = Ink("#DADADA"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 6, 0, 18), MaxLength = 128, ToolTip = "至少 10 位" }; loginPanel.Children.Add(password);
        authButton = Button("登录", async () => await Authenticate(), true); authButton.IsDefault = true; loginPanel.Children.Add(authButton); page.Children.Add(loginPanel);
        signedInPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        page.Children.Add(signedInPanel); return page;
    }

    void ShowPage(string name) {
        if (name == "settings" && state.Token == "") { name = "account"; SetStatus("请先登录，再设置本机。"); }
        devicesPage.Visibility = name == "devices" ? Visibility.Visible : Visibility.Collapsed;
        settingsPage.Visibility = name == "settings" ? Visibility.Visible : Visibility.Collapsed;
        accountPage.Visibility = name == "account" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var entry in navigation) { entry.Value.Background = entry.Key == name ? Brushes.Black : Brushes.Transparent; entry.Value.Foreground = entry.Key == name ? Brushes.White : Ink("#303030"); entry.Value.BorderThickness = new Thickness(0); }
        pageTitle.Text = name == "devices" ? "我的设备" : name == "settings" ? "本机设置" : "我的账号";
        pageDescription.Text = name == "devices" ? "连接自己的另一台电脑。" : name == "settings" ? "选择本机允许的访问方式。" : "同一个账号，管理自己的设备。";
        bool loggedIn = state.Token != "";
        loginPanel.Visibility = loggedIn ? Visibility.Collapsed : Visibility.Visible;
        signedInPanel.Visibility = loggedIn ? Visibility.Visible : Visibility.Collapsed;
        accountLabel.Text = loggedIn ? state.Username : "登录 / 注册";
        if (loggedIn) {
            signedInPanel.Children.Clear(); signedInPanel.Children.Add(Text(state.Username, 30, true));
            var label = Text("已登录", 18); label.Margin = new Thickness(0, 10, 0, 26); signedInPanel.Children.Add(label);
            signedInPanel.Children.Add(Button("退出登录", async () => await Logout()));
        }
        authButton.IsDefault = name == "account" && !loggedIn;
        UpdateLocalCard();
    }

    void SetRegistration(bool value) {
        registering = value; password.Clear(); authTitle.Text = value ? "创建账号" : "欢迎回来"; authButton.Content = value ? "注册并登录" : "登录";
        loginTab.Background = value ? Brushes.White : Brushes.Black; loginTab.Foreground = value ? Brushes.Black : Brushes.White;
        registerTab.Background = value ? Brushes.Black : Brushes.White; registerTab.Foreground = value ? Brushes.White : Brushes.Black;
        SetStatus(value ? "用户名使用字母、数字或下划线，密码至少 10 位。" : "");
    }

    void UpdateLocalCard() {
        if (localState == null) return;
        localName.Text = deviceName == null ? Environment.MachineName : deviceName.Text;
        localState.Text = state.Token == "" ? "登录后绑定本机" : state.DeviceId == "" ? "尚未绑定" : "已绑定 · " + state.PeerId;
        if (unbindLocal != null) unbindLocal.Visibility = state.DeviceId != "" && state.OwnerId == state.UserId ? Visibility.Visible : Visibility.Collapsed;
    }

    async Task RefreshDevices() {
        if (state.Token == "" || refreshing || preview) return;
        refreshing = true;
        try {
            var response = await api.Call("/api/devices", null, state.Token);
            cachedDevices.Clear();
            foreach (var value in (System.Collections.IEnumerable)response["devices"]) cachedDevices.Add((Dictionary<string, object>)value);
            UpdateLocalCard(); RenderDevices();
        } finally { refreshing = false; }
    }

    void RenderDevices() {
        if (devices == null) return;
        devices.Children.Clear();
        var matches = cachedDevices.Where(d => (string)d["id"] != state.DeviceId && ((string)d["name"]).IndexOf(search == null ? "" : search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        if (matches.Count == 0) {
            var empty = new StackPanel { Margin = new Thickness(0, 30, 0, 10) };
            empty.Children.Add(Text(state.Token == "" ? "登录，查看你的设备" : cachedDevices.Count > 0 && search.Text.Trim() != "" ? "没有找到这台设备" : "还没有其他设备", 24, true));
            var tip = Text(state.Token == "" ? "在两台电脑登录同一个账号，即可开始连接。" : "在另一台电脑登录并绑定后，它会显示在这里。", 17); tip.Margin = new Thickness(0, 12, 0, 22); tip.MaxWidth = 420; tip.Foreground = Ink("#626262"); empty.Children.Add(tip);
            if (state.Token == "") { var login = Button("登录 / 注册", () => ShowPage("account"), true); login.HorizontalAlignment = HorizontalAlignment.Left; empty.Children.Add(login); }
            devices.Children.Add(empty); return;
        }
        foreach (var device in matches) devices.Children.Add(DeviceCard(device));
        ResizeCards();
    }

    Border DeviceCard(Dictionary<string, object> device) {
        string id = (string)device["id"]; bool online = Convert.ToBoolean(device["online"]);
        var permissions = (Dictionary<string, object>)device["permissions"];
        var panel = new StackPanel();
        var top = new DockPanel();
        var menuButton = Button("···", () => { }); menuButton.ToolTip = "更多操作"; menuButton.Padding = new Thickness(8, 0, 8, 2); menuButton.BorderThickness = new Thickness(0); menuButton.VerticalAlignment = VerticalAlignment.Top;
        var menu = new ContextMenu { FontFamily = InterfaceFont, FontSize = 18 };
        var remove = new MenuItem { Header = "解绑设备" }; remove.Click += async (s, e) => await Remove(id); menu.Items.Add(remove); menuButton.ContextMenu = menu;
        menuButton.Click += (s, e) => { menu.PlacementTarget = menuButton; menu.IsOpen = true; };
        DockPanel.SetDock(menuButton, Dock.Right); top.Children.Add(menuButton);
        var name = Text((string)device["name"], 22, true); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = device["name"]; top.Children.Add(name); panel.Children.Add(top);
        var onlineLabel = Text(online ? "在线" : "离线", 17); onlineLabel.Foreground = Ink(online ? "#262626" : "#747474"); onlineLabel.Margin = new Thickness(0, 8, 0, 22); panel.Children.Add(onlineLabel);
        var connect = Button("连接电脑", async () => await Connect(id, "remote"), true); connect.IsEnabled = online && Convert.ToBoolean(permissions["remote"]); connect.Tag = "remote"; panel.Children.Add(connect);
        var tools = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        for (int i = 0; i < 3; i++) tools.ColumnDefinitions.Add(new ColumnDefinition());
        var actions = new[] { new[] { "文件", "files" }, new[] { "终端", "terminal" }, new[] { "大屏", "virtual" } };
        for (int i = 0; i < actions.Length; i++) {
            string mode = actions[i][1]; var button = Button(actions[i][0], async () => await Connect(id, mode)); button.FontSize = 17; button.Padding = new Thickness(4, 8, 4, 8); button.Margin = new Thickness(i == 0 ? 0 : 5, 0, i == 2 ? 0 : 5, 0);
            button.IsEnabled = online && Convert.ToBoolean(permissions[mode == "virtual" ? "remote" : mode]); button.Tag = mode; Grid.SetColumn(button, i); tools.Children.Add(button);
        }
        panel.Children.Add(tools);
        var card = Surface(panel, 20); card.Margin = new Thickness(0, 0, 14, 14); card.Tag = id; return card;
    }

    void ResizeCards() {
        if (deviceScroll == null || devices == null) return;
        double available = deviceScroll.ActualWidth - (deviceScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 20 : 0);
        int columns = available >= 650 ? 2 : 1;
        foreach (var card in devices.Children.OfType<Border>()) card.Width = Math.Max(260, (available - columns * 14) / columns);
    }

    void ShowWorkspace() { ShowPage("devices"); RenderDevices(); }
    async Task Logout() {
        if (preview) return;
        try { await Heartbeat(false); await api.Call("/api/logout", new { }, state.Token); } catch { }
        state.Token = ""; Store.Save(state); cachedDevices.Clear(); password.Clear();
        ShowPage("account"); RenderDevices(); SetStatus("已退出。已有远控会话需要在被控端断开。");
    }

    static SolidColorBrush Ink(string value) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); }
    static TextBlock Text(string value, int size, bool strong = false) { return new TextBlock { Text = value, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap }; }
    static TextBlock Label(string value) { var label = Text(value, 18); label.Margin = new Thickness(0, 4, 0, 4); return label; }
    static TextBox Input(string hint) { return new TextBox { Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 6, 0, 16), Height = 44, MaxLength = 48, BorderBrush = Ink("#DADADA"), BorderThickness = new Thickness(1), ToolTip = hint }; }
    static CheckBox Check(string value, bool selected) { return new CheckBox { Content = value, IsChecked = selected, Margin = new Thickness(0, 16, 0, 2), FontSize = 18 }; }
    static Border Surface(UIElement child, double padding) { return new Border { Child = child, Background = Brushes.White, BorderBrush = Ink("#E0E0E0"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(padding) }; }
    static Button Button(string label, Action action, bool primary = false) {
        var button = new Button { Content = label, FontFamily = InterfaceFont, FontSize = 18, Padding = new Thickness(16, 10, 16, 10), Background = primary ? Brushes.Black : Brushes.White, Foreground = primary ? Brushes.White : Ink("#242424"), BorderBrush = Ink("#DADADA"), BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += (s, e) => action(); return button;
    }
    static Style ButtonStyle() {
        var style = new Style(typeof(Button)); var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        foreach (var pair in new[] { new object[] { Border.BackgroundProperty, "Background" }, new object[] { Border.BorderBrushProperty, "BorderBrush" }, new object[] { Border.BorderThicknessProperty, "BorderThickness" }, new object[] { Border.PaddingProperty, "Padding" } }) border.SetBinding((DependencyProperty)pair[0], new Binding((string)pair[1]) { RelativeSource = RelativeSource.TemplatedParent });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center); presenter.SetBinding(ContentPresenter.HorizontalAlignmentProperty, new Binding("HorizontalContentAlignment") { RelativeSource = RelativeSource.TemplatedParent });
        border.AppendChild(presenter); template.VisualTree = border; style.Setters.Add(new Setter(Control.TemplateProperty, template));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.78)); style.Triggers.Add(hover);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false }; disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.35)); style.Triggers.Add(disabled); return style;
    }
    void SetStatus(string value) { status.Text = value; status.ToolTip = value; status.Visibility = String.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible; }

 async Task CheckForUpdates(bool silent){
  if(preview||updateBusy||busy)return;updateBusy=true;updateButton.IsEnabled=false;
  try{
   var release=availableRelease??await Updater.Check(api.Origin);
   if(!Updater.Newer(release.version)){if(!silent)SetStatus("当前已是最新版本（"+Updater.CurrentVersion+"）。");return;}
   availableRelease=release;updateButton.Content="有新版本，点击更新";
   if(silent)return;
   if(MessageBox.Show("发现新版本 "+release.version+"。\n\n"+release.notes+"\n\n下载安装并保留账号与设备配置？安装时将关闭管理器。","澜翻远程更新",MessageBoxButton.YesNo,MessageBoxImage.Information)!=MessageBoxResult.Yes)return;
   string file=await Updater.Download(api.Origin,release,value=>SetStatus("正在下载更新："+value+"%"));
   SetStatus("校验通过，正在打开更新安装器。");Updater.Install(file,release);Application.Current.Shutdown();
  }catch(Exception ex){if(!silent)SetStatus("更新未完成："+(ex is System.Net.Http.HttpRequestException?"请检查网络后重试。":ex.Message));}
  finally{updateBusy=false;updateButton.IsEnabled=true;}
 }

 async Task Authenticate(){if(preview||busy)return;busy=true;authButton.IsEnabled=false;try{var result=await api.Call(registering?"/api/register":"/api/login",new{username=username.Text.Trim(),password=password.Password});var user=(Dictionary<string,object>)result["user"];state.Token=(string)result["token"];state.UserId=(string)user["id"];state.Username=(string)user["username"];password.Clear();Store.Save(state);ShowWorkspace();await Heartbeat();await RefreshDevices();SetStatus("已登录。配置本机后，其他同账号设备即可看到它。");}catch(Exception ex){SetStatus(ex.Message);}finally{busy=false;authButton.IsEnabled=true;}}
 Dictionary<string,bool> Permissions(){return new Dictionary<string,bool>{{"remote",remote.IsChecked==true},{"files",files.IsChecked==true},{"terminal",terminal.IsChecked==true}};}
 async Task ConfigureHost(){if(preview||busy)return;busy=true;try{
  if(String.IsNullOrWhiteSpace(deviceName.Text))throw new Exception("请输入本机名称。");
  if(state.OwnerId!=""&&state.OwnerId!=state.UserId)throw new Exception("本机已绑定另一个账号，请先在原账号解绑并清理本机配置。");
  var config=await api.Call("/api/config");state.Rendezvous=(string)config["rendezvous"];state.PublicKey=(string)config["publicKey"];if(state.PublicKey=="")throw new Exception("配对服务器公钥尚未准备好");state.Remote=remote.IsChecked==true;state.Files=files.IsChecked==true;state.Terminal=terminal.IsChecked==true;if(state.HostPassword=="")state.HostPassword=Store.Random(24);Store.Save(state);
  SetStatus("请在 Windows 管理员提示中确认配置。不会修改已有其他服务器的 RustDesk 安装。");await Elevated("--configure-host");state=Store.Load();if(!state.Configured)throw new Exception("引擎配置未完成");
  if(state.DeviceId==""){var bound=await api.Call("/api/devices/register",new{name=deviceName.Text.Trim(),peerId=state.PeerId,password=state.HostPassword,permissions=Permissions()},state.Token);state.DeviceId=(string)bound["id"];state.DeviceToken=(string)bound["deviceToken"];state.OwnerId=state.UserId;Store.Save(state);}
  else await api.Call("/api/devices/"+state.DeviceId+"/permissions",new{deviceToken=state.DeviceToken,permissions=Permissions()},state.Token);
  UpdateLocalCard();await Heartbeat();await RefreshDevices();SetStatus("本机已配置并绑定。安装虚拟显示驱动后，可在远控窗口的显示器菜单创建大屏。");
 }catch(Exception ex){SetStatus(ex.Message);}finally{busy=false;}}
 async Task ConfigureDriver(){if(preview||busy)return;busy=true;try{await Elevated("--install-driver");state=Store.Load();state.DriverRequested=true;Store.Save(state);SetStatus("已执行驱动安装。请在远控会话的显示器菜单检查虚拟显示器；可能需要 Windows 再次确认或重启。");}catch(Exception ex){SetStatus(ex.Message);}finally{busy=false;}}
 static async Task Elevated(string mode){var p=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,mode){UseShellExecute=true,Verb="runas"});await Task.Run(()=>p.WaitForExit());if(p.ExitCode!=0)throw new Exception("配置没有完成，请查看弹出的具体提示。");p.Dispose();}
 async Task Heartbeat(bool enabled=true){if(preview||state.Token==""||state.DeviceId==""||state.OwnerId!=state.UserId)return;await api.Call("/api/devices/"+state.DeviceId+"/heartbeat",new{deviceToken=state.DeviceToken,available=enabled&&Engine.Available()},state.Token);}
 async Task Connect(string id,string mode){if(preview)return;try{var result=await api.Call("/api/devices/"+id+"/connect",new{mode=mode},state.Token);Engine.Connect(mode,(string)result["peerId"],(string)result["password"]);SetStatus(mode=="virtual"?"已打开远控窗口：顶部显示器菜单 → 虚拟显示器 → 添加并选择分辨率。":"已发起直连。请以远控窗口的连接状态为准；直连失败时不会经服务器转发。");}catch(Exception ex){SetStatus(ex.Message);}}
 async Task Remove(string id){if(preview)return;if(MessageBox.Show("解绑会移除账号中的设备记录与后续授权。已开启的远控需在被控端断开；已获知口令的设备需通过被控端更换口令撤销。继续？","解绑设备",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;try{await api.Call("/api/devices/"+id+"/remove",new{},state.Token);if(id==state.DeviceId){state.DeviceId="";state.DeviceToken="";state.OwnerId="";Store.Save(state);}await RefreshDevices();}catch(Exception ex){SetStatus(ex.Message);}}

    public void PreparePreview(string page) {
        if (!preview) throw new InvalidOperationException("Preview is isolated from saved accounts");
        if (page != "guest") {
            deviceName.Text = "本机电脑（示意）";
            state.Token = "preview"; state.Username = "界面预览"; state.DeviceId = "preview-local"; state.PeerId = "123456789";
            cachedDevices.Clear();
            cachedDevices.Add(new Dictionary<string, object> { { "id", "preview-online" }, { "name", "书房电脑（示意）" }, { "online", true }, { "permissions", new Dictionary<string, object> { { "remote", true }, { "files", true }, { "terminal", false } } } });
            cachedDevices.Add(new Dictionary<string, object> { { "id", "preview-offline" }, { "name", "笔记本（示意）" }, { "online", false }, { "permissions", new Dictionary<string, object> { { "remote", true }, { "files", true }, { "terminal", true } } } });
            RenderDevices(); ShowPage(page == "settings" || page == "account" ? page : "devices");
        } else { ShowPage("account"); }
    }
    public void Screenshot(string file) {
        UpdateLayout(); var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(this);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using (var stream = File.Create(file)) png.Save(stream);
    }
    public static void SelfTest(string output) {
        var app = new Application(); var window = new MainWindow("http://127.0.0.1:1", false, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000 };
        window.Show(); window.Width = 920; window.Height = 640; window.UpdateLayout();
        window.ShowPage("settings"); if (window.accountPage.Visibility != Visibility.Visible) throw new Exception("Guest settings must require login");
        window.SetRegistration(true); if (!window.registering || (string)window.authButton.Content != "注册并登录") throw new Exception("Registration switch failed");
        window.PreparePreview("devices"); window.UpdateLayout();
        var cards = window.devices.Children.OfType<Border>().ToArray(); if (cards.Length != 2) throw new Exception("Device cards missing");
        var offline = (StackPanel)cards[1].Child; if (offline.Children.OfType<Button>().Any(b => b.IsEnabled)) throw new Exception("Offline connection enabled");
        var online = (StackPanel)cards[0].Child; var tools = online.Children.OfType<Grid>().Last(); if (tools.Children.OfType<Button>().Single(b => (string)b.Tag == "terminal").IsEnabled) throw new Exception("Terminal permission ignored");
        if (cards.Any(c => c.ActualWidth > window.deviceScroll.ActualWidth)) throw new Exception("Card overflows narrow layout");
        window.search.Text = "不存在的设备"; if (window.devices.Children.OfType<Border>().Any()) throw new Exception("Device search failed");
        window.search.Clear(); window.ShowPage("settings"); window.UpdateLayout(); if (window.settingsPage.Visibility != Visibility.Visible) throw new Exception("Settings navigation failed");
        File.WriteAllText(output, Store.Json.Serialize(new { ok = true, kind = "NATIVE_UI_FIXTURE", guestGuard = true, registrationSwitch = true, offlineDisabled = true, terminalPermission = true, narrowLayout = true, search = true, fonts = InterfaceFont.Source, realRemoteControlTested = false }));
        window.Close(); app.Shutdown();
    }
}
}
