using System;
using System.Globalization;
using System.IO;
using System.IO.IsolatedStorage;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using Microsoft.Phone.Controls;
using Microsoft.Phone.Shell;

namespace LumiaSecondScreen
{
    /// <summary>
    /// Native Silverlight UI: a Pivot-based main menu, settings, safe-area options and help.
    /// The viewer uses the platform WebBrowser so the phone receives frames from the PC host.
    /// </summary>
    public partial class MainPage : PhoneApplicationPage
    {
        // Placeholder defaults for a new installation. Paste the address shown by the
        // desktop host into the Settings tab (it contains http://IP:47890/?k=PAIRINGCODE).
        private const string DefaultHost = "http://192.168.1.100:47890/?k=PAIRINGCODE&native=1";
        private const string FallbackHost = "http://192.168.1.101:47890/?k=PAIRINGCODE&native=1";
        private const string IntroDetail = "请确认电脑上的「Lumia 副屏」正在运行，并且手机和电脑连接同一个 Wi-Fi。";

        private Grid _root;
        private Pivot _pivot;
        private PivotItem _homeItem;
        private PivotItem _settingsItem;
        private PivotItem _safeItem;
        private PivotItem _helpItem;

        private Grid _viewer;
        private WebBrowser _browser;
        private Image _nativeFrame;
        private Border _overlay;
        private StackPanel _overlayPanel;
        private TextBlock _title;
        private TextBlock _detail;
        private ProgressBar _progress;
        private Button _retry;
        private Button _returnButton;
        private StackPanel _setupPanel;
        private TextBox _settingsAddressBox;
        private TextBox _viewerAddressBox;
        private Button _menuButton;

        private TextBlock _homeStatus;
        private TextBlock _homeHost;
        private TextBlock _homeSummary;
        private TextBlock _settingsStatus;
        private TextBlock _safetyStatus;
        private CheckBox _autoConnectCheck;
        private CheckBox _keepAwakeCheck;
        private CheckBox _nativeViewerCheck;
        private RadioButton _safeOff;
        private RadioButton _safeStandard;
        private RadioButton _safeWide;

        private System.Windows.Threading.DispatcherTimer _watchdog;

        private string _hostUrl = DefaultHost;
        private bool _autoConnect;
        private bool _keepAwake = true;
        private int _safeArea;
        private string[] _urls = new[] { DefaultHost, FallbackHost };
        private int _attempt;
        private int _lastPivotIndex;
        private bool _ready;
        private bool _viewerActive;
        private bool _browserReady;
        private bool _activated;
        private bool _nativeTrialPending;
        private bool _useNativeViewer = true;
        private bool _nativeActive;
        private bool _nativeConnected;
        private bool _nativeTouching;
        private int _nativeGeneration;
        private int _nativeRequestSerial;
        private DateTime _nativeLastMoveUtc = DateTime.MinValue;
        private WebClient _nativeDownload;

        public MainPage()
        {
            InitializeComponent();
            LoadSettings();
            Touch.FrameReported += OnNativeTouchFrame;
            OrientationChanged += OnPageOrientationChanged;
            SupportedOrientations = SupportedPageOrientation.PortraitOrLandscape;
            Background = ThemeBrush("PhoneBackgroundBrush", Color.FromArgb(255, 0, 0, 0));

            _root = new Grid();
            _root.Background = Background;

            _homeStatus = MakeText("● 就绪", 19, FontWeights.SemiBold, AccentBrush, 0);
            _homeHost = MakeText("", 15, FontWeights.Normal, SubtleBrush, 4);
            _homeHost.TextWrapping = TextWrapping.Wrap;
            _homeSummary = MakeText("", 16, FontWeights.Normal, ForegroundBrush, 8);
            _homeSummary.TextWrapping = TextWrapping.Wrap;
            _settingsStatus = MakeText("", 14, FontWeights.Normal, SubtleBrush, 8);
            _settingsStatus.TextWrapping = TextWrapping.Wrap;
            _safetyStatus = MakeText("", 16, FontWeights.SemiBold, AccentBrush, 10);

            _homeItem = new PivotItem { Header = "主页" };
            _homeItem.Content = BuildHome();
            _settingsItem = new PivotItem { Header = "设置" };
            _settingsItem.Content = BuildSettings();
            _safeItem = new PivotItem { Header = "安全区" };
            _safeItem.Content = BuildSafeArea();
            _helpItem = new PivotItem { Header = "帮助" };
            _helpItem.Content = BuildHelp();

            _pivot = new Pivot();
            _pivot.Items.Add(_homeItem);
            _pivot.Items.Add(_settingsItem);
            _pivot.Items.Add(_safeItem);
            _pivot.Items.Add(_helpItem);
            _pivot.SelectedIndex = 0;
            _root.Children.Add(_pivot);

            _viewer = BuildViewer();
            _root.Children.Add(_viewer);
            _viewer.Visibility = Visibility.Collapsed;

            _watchdog = new System.Windows.Threading.DispatcherTimer();
            _watchdog.Interval = TimeSpan.FromSeconds(8);
            _watchdog.Tick += OnWatchdogTick;

            Content = _root;
            Loaded += OnLoaded;
            _ready = true;
            RefreshSettingsUi();
        }

        private static Color Rgb(byte r, byte g, byte b)
        {
            return System.Windows.Media.Color.FromArgb(255, r, g, b);
        }

        private static Brush ThemeBrush(string key, Color fallback)
        {
            try
            {
                Brush brush = Application.Current.Resources[key] as Brush;
                if (brush != null) return brush;
            }
            catch { }
            return new SolidColorBrush(fallback);
        }

        private Brush ForegroundBrush { get { return ThemeBrush("PhoneForegroundBrush", Rgb(255, 255, 255)); } }
        private Brush SubtleBrush { get { return ThemeBrush("PhoneSubtleBrush", Rgb(170, 170, 170)); } }
        private Brush AccentBrush { get { return ThemeBrush("PhoneAccentBrush", Rgb(27, 161, 226)); } }

        private TextBlock MakeText(string text, double size, FontWeight weight, Brush brush, double topMargin)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = weight,
                Foreground = brush,
                Margin = new Thickness(0, topMargin, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            return block;
        }

        private Button MakeButton(string text, double height, double fontSize, RoutedEventHandler click)
        {
            var button = new Button
            {
                Content = text,
                Height = height,
                FontSize = fontSize,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 14, 0, 0)
            };
            if (click != null) button.Click += click;
            return button;
        }

        private ScrollViewer MakePage(StackPanel panel)
        {
            panel.Margin = new Thickness(18, 2, 18, 28);
            return new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        private UIElement BuildHome()
        {
            var panel = new StackPanel();
            panel.Children.Add(MakeText("LUMIA 副屏", 42, FontWeights.Light, ForegroundBrush, 0));
            panel.Children.Add(MakeText("电脑的窗口，随身的副屏", 15, FontWeights.Normal, SubtleBrush, 0));
            panel.Children.Add(_homeStatus);
            panel.Children.Add(_homeHost);
            panel.Children.Add(MakeButton("开始副屏", 98, 30, OnStartClick));
            panel.Children.Add(_homeSummary);
            panel.Children.Add(MakeButton("更改电脑地址", 62, 18, delegate { _pivot.SelectedIndex = 1; }));
            panel.Children.Add(MakeButton("屏幕安全区选项", 62, 18, delegate { _pivot.SelectedIndex = 2; }));
            panel.Children.Add(MakeButton("使用帮助", 62, 18, delegate { _pivot.SelectedIndex = 3; }));
            panel.Children.Add(MakeText(
                "提示：进入副屏会自动隐藏顶部状态栏和底部三个虚拟导航键，按返回键或点右上角「菜单」可回到主菜单。电脑端开启触控回传后，轻触或滑动画面即可操作电脑。",
                14, FontWeights.Normal, SubtleBrush, 20));
            return MakePage(panel);
        }

        private UIElement BuildSettings()
        {
            var panel = new StackPanel();
            panel.Children.Add(MakeText("设置", 36, FontWeights.Light, ForegroundBrush, 0));
            panel.Children.Add(MakeText("电脑配对地址", 20, FontWeights.SemiBold, ForegroundBrush, 18));
            panel.Children.Add(MakeText("在电脑端主机窗口点击「复制」，把完整地址粘贴到这里（包含 http:// 和 k= 配对码）。",
                14, FontWeights.Normal, SubtleBrush, 4));
            _settingsAddressBox = new TextBox
            {
                Text = _hostUrl,
                FontSize = 18,
                AcceptsReturn = false,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            };
            panel.Children.Add(_settingsAddressBox);
            panel.Children.Add(MakeButton("保存地址", 64, 20, OnSaveAddressClick));
            panel.Children.Add(MakeButton("恢复默认地址", 58, 17, OnDefaultAddressClick));
            panel.Children.Add(_settingsStatus);

            panel.Children.Add(MakeText("体验选项", 20, FontWeights.SemiBold, ForegroundBrush, 26));
            _autoConnectCheck = new CheckBox
            {
                Content = "打开应用后直接进入副屏",
                IsChecked = _autoConnect,
                FontSize = 18,
                Margin = new Thickness(-8, 10, 0, 0)
            };
            _autoConnectCheck.Checked += OnAutoConnectChanged;
            _autoConnectCheck.Unchecked += OnAutoConnectChanged;
            panel.Children.Add(_autoConnectCheck);

            _nativeViewerCheck = new CheckBox
            {
                Content = "使用原生画面渲染（更流畅）",
                IsChecked = _useNativeViewer,
                FontSize = 18,
                Margin = new Thickness(-8, 2, 0, 0)
            };
            _nativeViewerCheck.Checked += OnNativeViewerChanged;
            _nativeViewerCheck.Unchecked += OnNativeViewerChanged;
            panel.Children.Add(_nativeViewerCheck);

            _keepAwakeCheck = new CheckBox
            {
                Content = "副屏显示时保持屏幕常亮",
                IsChecked = _keepAwake,
                FontSize = 18,
                Margin = new Thickness(-8, 2, 0, 0)
            };
            _keepAwakeCheck.Checked += OnKeepAwakeChanged;
            _keepAwakeCheck.Unchecked += OnKeepAwakeChanged;
            panel.Children.Add(_keepAwakeCheck);

            panel.Children.Add(MakeText(
                "地址、开关和安全区选项会自动保存到手机，卸载应用时会被清除。",
                14, FontWeights.Normal, SubtleBrush, 20));
            return MakePage(panel);
        }

        private UIElement BuildSafeArea()
        {
            var panel = new StackPanel();
            panel.Children.Add(MakeText("安全区", 36, FontWeights.Light, ForegroundBrush, 0));
            panel.Children.Add(MakeText(
                "给画面四周留出安全边距，避免被屏幕边缘、保护壳或系统栏遮挡。Lumia 640 没有刘海或曲面屏，通常选“关闭”即可。",
                16, FontWeights.Normal, ForegroundBrush, 12));

            _safeOff = new RadioButton
            {
                Content = "关闭 · 画面铺满屏幕",
                GroupName = "SafeAreaMode",
                IsChecked = _safeArea == 0,
                FontSize = 19,
                Margin = new Thickness(-8, 20, 0, 0)
            };
            _safeOff.Checked += OnSafeAreaChanged;
            panel.Children.Add(_safeOff);

            _safeStandard = new RadioButton
            {
                Content = "标准 · 四周留白 16",
                GroupName = "SafeAreaMode",
                IsChecked = _safeArea == 16,
                FontSize = 19,
                Margin = new Thickness(-8, 4, 0, 0)
            };
            _safeStandard.Checked += OnSafeAreaChanged;
            panel.Children.Add(_safeStandard);

            _safeWide = new RadioButton
            {
                Content = "宽 · 四周留白 32",
                GroupName = "SafeAreaMode",
                IsChecked = _safeArea == 32,
                FontSize = 19,
                Margin = new Thickness(-8, 4, 0, 0)
            };
            _safeWide.Checked += OnSafeAreaChanged;
            panel.Children.Add(_safeWide);

            panel.Children.Add(_safetyStatus);
            panel.Children.Add(MakeText(
                "安全区只影响副屏画面与悬浮“菜单”按钮的位置；主菜单、设置和帮助始终使用系统原生界面。",
                14, FontWeights.Normal, SubtleBrush, 16));
            return MakePage(panel);
        }

        private UIElement BuildHelp()
        {
            var panel = new StackPanel();
            panel.Children.Add(MakeText("使用帮助", 36, FontWeights.Light, ForegroundBrush, 0));
            panel.Children.Add(MakeText("三步开始", 22, FontWeights.SemiBold, ForegroundBrush, 18));
            panel.Children.Add(MakeText("1. 在电脑上打开「Lumia 副屏」主机程序。\n2. 确认 Lumia 和电脑连接同一个 Wi-Fi。\n3. 回到本应用主页，点「开始副屏」。", 17, FontWeights.Normal, ForegroundBrush, 6));
            panel.Children.Add(MakeText("在副屏中操作", 22, FontWeights.SemiBold, ForegroundBrush, 22));
            panel.Children.Add(MakeText("• 进入副屏后自动隐藏顶部状态栏和底部返回/开始/搜索三个虚拟导航键；回到主菜单时恢复。\n• 按手机返回键：回到主菜单。\n• 右上角「菜单」按钮：回到主菜单。\n• 电脑端开启触控回传后：轻触/滑动手机画面可操作电脑。", 17, FontWeights.Normal, ForegroundBrush, 6));
            panel.Children.Add(MakeText("连不上电脑", 22, FontWeights.SemiBold, ForegroundBrush, 22));
            panel.Children.Add(MakeText("1. 确认电脑主机窗口正在运行且未显示「服务已停止」。\n2. 在「设置」里粘贴电脑窗口当前显示的完整配对地址。\n3. 确认电脑防火墙允许主机通讯，且手机仍连接同一个 Wi-Fi。", 17, FontWeights.Normal, ForegroundBrush, 6));
            panel.Children.Add(MakeText("关于", 22, FontWeights.SemiBold, ForegroundBrush, 22));
            panel.Children.Add(MakeText("Lumia 副屏 1.2 · Windows Phone 8.1 Silverlight\n电脑端画面通过局域网实时显示；手机端保持屏幕常亮，不传输音频。", 15, FontWeights.Normal, SubtleBrush, 6));
            return MakePage(panel);
        }

        private Grid BuildViewer()
        {
            _viewer = new Grid();
            _viewer.Background = ThemeBrush("PhoneBackgroundBrush", Rgb(0, 0, 0));

            _browser = new WebBrowser
            {
                Visibility = Visibility.Collapsed,
                Background = new SolidColorBrush(Rgb(0, 0, 0)),
                IsScriptEnabled = true,
                IsGeolocationEnabled = false,
                Opacity = 1
            };
            _browser.LoadCompleted += OnBrowserLoadCompleted;
            _browser.NavigationFailed += OnBrowserNavigationFailed;
            _viewer.Children.Add(_browser);

            _nativeFrame = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Visibility = Visibility.Collapsed
            };
            _viewer.Children.Add(_nativeFrame);

            _overlay = new Border
            {
                Background = ThemeBrush("PhoneBackgroundBrush", Rgb(6, 11, 20)),
                Visibility = Visibility.Visible
            };
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            var panel = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Width = 350,
                Margin = new Thickness(12, 26, 12, 20)
            };
            _overlayPanel = panel;
            scroll.Content = panel;
            _overlay.Child = scroll;

            var logo = new Border
            {
                Width = 72, Height = 72, CornerRadius = new CornerRadius(18),
                Background = AccentBrush, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 16)
            };
            logo.Child = new TextBlock
            {
                Text = "L", FontSize = 42, Foreground = new SolidColorBrush(Rgb(255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            panel.Children.Add(logo);
            panel.Children.Add(MakeText("LUMIA 副屏", 17, FontWeights.SemiBold, AccentBrush, 0));
            var title = MakeText("正在连接电脑…", 29, FontWeights.Light, ForegroundBrush, 6);
            title.TextAlignment = TextAlignment.Center;
            panel.Children.Add(title);
            _title = title;
            var detail = MakeText(IntroDetail, 15, FontWeights.Normal, SubtleBrush, 6);
            detail.TextAlignment = TextAlignment.Center;
            detail.LineHeight = 23;
            panel.Children.Add(detail);
            _detail = detail;
            var progress = new ProgressBar
            {
                IsIndeterminate = true, Height = 5, Width = 190,
                Margin = new Thickness(0, 14, 0, 8)
            };
            panel.Children.Add(progress);
            _progress = progress;

            var retry = MakeButton("重新连接", 66, 20, OnRetryClick);
            retry.Visibility = Visibility.Collapsed;
            panel.Children.Add(retry);
            _retry = retry;

            var setup = new StackPanel { Visibility = Visibility.Collapsed };
            setup.Children.Add(MakeText("电脑配对地址（在电脑主机窗口点「复制」）", 14, FontWeights.Normal, SubtleBrush, 8));
            _viewerAddressBox = new TextBox
            {
                Text = _hostUrl, FontSize = 17, AcceptsReturn = false, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };
            setup.Children.Add(_viewerAddressBox);
            setup.Children.Add(MakeButton("连接电脑", 64, 20, OnViewerConnectClick));
            panel.Children.Add(setup);
            _setupPanel = setup;

            var returnHome = MakeButton("返回主菜单", 58, 17, delegate { ReturnToMenu(); });
            panel.Children.Add(returnHome);
            _returnButton = returnHome;

            _viewer.Children.Add(_overlay);

            var menu = new Button
            {
                Content = "菜单", FontSize = 15, MinWidth = 92, Height = 58, Padding = new Thickness(6, 0, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed, Opacity = 0.72,
                Margin = new Thickness(0, 8, 8, 0)
            };
            menu.Click += delegate { ReturnToMenu(); };
            _menuButton = menu;
            _viewer.Children.Add(menu);

            return _viewer;
        }

        private void LoadSettings()
        {
            try
            {
                var storage = IsolatedStorageSettings.ApplicationSettings;
                object value;
                if (storage.TryGetValue("HostUrl", out value))
                {
                    string normalized = NormalizeHost(value as string);
                    if (normalized != null) _hostUrl = normalized;
                }
                if (storage.TryGetValue("AutoConnect", out value) && value is bool) _autoConnect = (bool)value;
                if (storage.TryGetValue("KeepAwake", out value) && value is bool) _keepAwake = (bool)value;
                if (storage.TryGetValue("UseNativeViewer", out value) && value is bool) _useNativeViewer = (bool)value;
                if (!storage.TryGetValue("NativeViewerTrial", out value)) _nativeTrialPending = true;
                if (storage.TryGetValue("SafeArea", out value) && value is int)
                {
                    int inset = (int)value;
                    if (inset == 0 || inset == 16 || inset == 32) _safeArea = inset;
                }
            }
            catch { }
            try
            {
                var store = IsolatedStorageFile.GetUserStoreForApplication();
                if (store.FileExists("host.txt"))
                {
                    string imported;
                    using (var reader = new StreamReader(store.OpenFile("host.txt", FileMode.Open, FileAccess.Read)))
                    {
                        imported = reader.ReadToEnd().Trim();
                    }
                    string normalized = NormalizeHost(imported);
                    if (normalized != null)
                    {
                        _hostUrl = normalized;
                        _autoConnect = true;
                        _useNativeViewer = true;
                        SaveSettings();
                    }
                    store.DeleteFile("host.txt");
                }
            }
            catch { }
            NativeLog("LoadSettings auto=" + _autoConnect + " native=" + _useNativeViewer + " trialPending=" + _nativeTrialPending + " urlHost=" + GetNativeHostForLog());
        }

        private void SaveSettings()
        {
            try
            {
                var storage = IsolatedStorageSettings.ApplicationSettings;
                storage["HostUrl"] = _hostUrl;
                storage["AutoConnect"] = _autoConnect;
                storage["KeepAwake"] = _keepAwake;
                storage["UseNativeViewer"] = _useNativeViewer;
                storage["SafeArea"] = _safeArea;
                storage.Save();
            }
            catch { }
        }

        private static string NormalizeHost(string value)
        {
            string text = (value ?? "").Trim();
            if (text.Length == 0) return null;
            if (!text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                text = "http://" + text;
            }
            Uri uri;
            if (!Uri.TryCreate(text, UriKind.Absolute, out uri)) return null;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
            if (string.IsNullOrEmpty(uri.Host)) return null;
            return text;
        }

        private void RefreshSettingsUi()
        {
            if (_settingsAddressBox != null)
            {
                _settingsAddressBox.Text = _hostUrl;
                if (_autoConnectCheck != null) _autoConnectCheck.IsChecked = _autoConnect;
                if (_keepAwakeCheck != null) _keepAwakeCheck.IsChecked = _keepAwake;
                if (_nativeViewerCheck != null) _nativeViewerCheck.IsChecked = _useNativeViewer;
                if (_safeOff != null) _safeOff.IsChecked = _safeArea == 0;
                if (_safeStandard != null) _safeStandard.IsChecked = _safeArea == 16;
                if (_safeWide != null) _safeWide.IsChecked = _safeArea == 32;
            }
            if (_safetyStatus != null)
            {
                _safetyStatus.Text = _safeArea == 0 ? "当前：关闭（铺满屏幕）"
                    : _safeArea == 16 ? "当前：标准（四周留白 16）" : "当前：宽（四周留白 32）";
            }
            UpdateHomeSummary();
        }

        private void UpdateHomeSummary()
        {
            if (_homeStatus == null) return;
            _homeStatus.Text = _viewerActive ? "● 正在副屏显示" : "● 就绪";
            _homeHost.Text = "电脑地址：" + _hostUrl;
            _homeSummary.Text = "安全区：" + (_safeArea == 0 ? "关闭" : _safeArea == 16 ? "标准" : "宽")
                + "   ·   保持常亮：" + (_keepAwake ? "开" : "关")
                + "   ·   原生渲染：" + (_useNativeViewer ? "开" : "关")
                + "   ·   启动后自动进入：" + (_autoConnect ? "开" : "关");
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplyFullScreen(false);
            NativeLog("OnLoaded activated=" + _activated + " auto=" + _autoConnect + " native=" + _useNativeViewer + " trial=" + _nativeTrialPending);
            if (_activated) return;
            _activated = true;
            if (_nativeTrialPending)
            {
                try
                {
                    var storage = IsolatedStorageSettings.ApplicationSettings;
                    storage["NativeViewerTrial"] = true;
                    storage.Save();
                }
                catch { }
                _nativeTrialPending = false;
                StartViewer();
                return;
            }
            if (_autoConnect)
            {
                StartViewer();
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            _watchdog.Stop();
            StopNativeViewer();
            try { PhoneApplicationService.Current.UserIdleDetectionMode = IdleDetectionMode.Enabled; } catch { }
            base.OnNavigatedFrom(e);
        }

        protected override void OnBackKeyPress(System.ComponentModel.CancelEventArgs e)
        {
            if (_viewerActive)
            {
                e.Cancel = true;
                ReturnToMenu();
                return;
            }
            if (_pivot.SelectedIndex != 0)
            {
                e.Cancel = true;
                _pivot.SelectedIndex = 0;
                return;
            }
            base.OnBackKeyPress(e);
        }

        private void OnStartClick(object sender, RoutedEventArgs e)
        {
            StartViewer();
        }

        private void OnSaveAddressClick(object sender, RoutedEventArgs e)
        {
            string normalized = NormalizeHost(_settingsAddressBox.Text);
            if (normalized == null)
            {
                _settingsStatus.Text = "地址格式不正确：请粘贴以 http:// 开头的完整地址，包括配对码。";
                return;
            }
            _hostUrl = normalized;
            _settingsAddressBox.Text = normalized;
            if (_viewerAddressBox != null) _viewerAddressBox.Text = normalized;
            if (_hostUrl == DefaultHost) _urls = new[] { DefaultHost, FallbackHost };
            else _urls = new[] { _hostUrl };
            SaveSettings();
            _settingsStatus.Text = "地址已保存。";
            UpdateHomeSummary();
        }

        private void OnDefaultAddressClick(object sender, RoutedEventArgs e)
        {
            _hostUrl = DefaultHost;
            _settingsAddressBox.Text = _hostUrl;
            if (_viewerAddressBox != null) _viewerAddressBox.Text = _hostUrl;
            _urls = new[] { DefaultHost, FallbackHost };
            SaveSettings();
            _settingsStatus.Text = "已恢复默认地址。";
            UpdateHomeSummary();
        }

        private void OnAutoConnectChanged(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            _autoConnect = _autoConnectCheck.IsChecked == true;
            SaveSettings();
            UpdateHomeSummary();
        }

        private void OnKeepAwakeChanged(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            _keepAwake = _keepAwakeCheck.IsChecked == true;
            ApplyIdleDetection();
            SaveSettings();
            UpdateHomeSummary();
        }

        private void OnNativeViewerChanged(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            _useNativeViewer = _nativeViewerCheck.IsChecked == true;
            SaveSettings();
            UpdateHomeSummary();
        }

        private void OnSafeAreaChanged(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            if (_safeStandard.IsChecked == true) _safeArea = 16;
            else if (_safeWide.IsChecked == true) _safeArea = 32;
            else _safeArea = 0;
            ApplySafeArea();
            SaveSettings();
            if (_safetyStatus != null)
            {
                _safetyStatus.Text = _safeArea == 0 ? "当前：关闭（铺满屏幕）"
                    : _safeArea == 16 ? "当前：标准（四周留白 16）" : "当前：宽（四周留白 32）";
            }
            UpdateHomeSummary();
        }

        private void ApplySafeArea()
        {
            if (_browser == null) return;
            Thickness inset = new Thickness(_safeArea);
            _browser.Margin = inset;
            if (_nativeFrame != null) _nativeFrame.Margin = inset;
            _overlay.Margin = inset;
            _menuButton.Margin = new Thickness(0, _safeArea + 8, _safeArea + 8, 0);
        }

        private void ApplyIdleDetection()
        {
            try
            {
                PhoneApplicationService.Current.UserIdleDetectionMode =
                    _viewerActive && _keepAwake ? IdleDetectionMode.Disabled : IdleDetectionMode.Enabled;
            }
            catch { }
        }

        private void ApplyFullScreen(bool fullScreen)
        {
            try
            {
                PhoneApplicationFrame frame = Application.Current.RootVisual as PhoneApplicationFrame;
                if (frame != null) frame.FullScreen = fullScreen;
            }
            catch { }
            try { SystemTray.IsVisible = !fullScreen; } catch { }
        }

        private void StartViewer()
        {
            _lastPivotIndex = _pivot.SelectedIndex;
            _viewerActive = true;
            ApplyFullScreen(true);
            _pivot.Visibility = Visibility.Collapsed;
            _viewer.Visibility = Visibility.Visible;
            _browserReady = false;
            _attempt = 0;
            _browser.Visibility = Visibility.Collapsed;
            _menuButton.Visibility = Visibility.Collapsed;
            _overlay.Visibility = Visibility.Visible;
            _setupPanel.Visibility = Visibility.Collapsed;
            _retry.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Visible;
            _title.Text = "正在连接电脑…";
            _detail.Text = IntroDetail;
            _overlayPanel.Visibility = Visibility.Visible;
            ApplySafeArea();
            ApplyIdleDetection();
            UpdateHomeSummary();
            _urls = _hostUrl == DefaultHost ? new[] { DefaultHost, FallbackHost } : new[] { _hostUrl };
            _attempt = 0;
            if (_useNativeViewer)
            {
                StartNativeViewer();
                return;
            }
            TryNext();
        }

        private void ReturnToMenu()
        {
            _watchdog.Stop();
            StopNativeViewer();
            _viewerActive = false;
            _browserReady = false;
            _overlay.Visibility = Visibility.Collapsed;
            _menuButton.Visibility = Visibility.Collapsed;
            try { _browser.Visibility = Visibility.Collapsed; _browser.Navigate(new Uri("about:blank", UriKind.Absolute)); } catch { }
            _viewer.Visibility = Visibility.Collapsed;
            _pivot.Visibility = Visibility.Visible;
            _pivot.SelectedIndex = _lastPivotIndex;
            ApplyFullScreen(false);
            ApplyIdleDetection();
            UpdateHomeSummary();
        }

        private void TryNext()
        {
            if (!_viewerActive) return;
            if (_browserReady) return;
            if (_attempt >= _urls.Length)
            {
                ShowSetup("无法连接电脑", "请确认电脑端正在运行，手机已连接 Wi-Fi，或在设置中粘贴电脑窗口里的最新地址。");
                return;
            }
            string next = _urls[_attempt];
            _attempt++;
            _watchdog.Stop();
            _watchdog.Start();
            try
            {
                _browser.Navigate(new Uri(next, UriKind.Absolute));
            }
            catch
            {
                _watchdog.Stop();
                TryNext();
            }
        }

        private void OnBrowserLoadCompleted(object sender, NavigationEventArgs e)
        {
            if (!_viewerActive) return;
            if (e.Uri != null && e.Uri.Scheme != "http" && e.Uri.Scheme != "https") return;
            _watchdog.Stop();
            _browserReady = true;
            _overlay.Visibility = Visibility.Collapsed;
            _browser.Visibility = Visibility.Visible;
            _menuButton.Visibility = Visibility.Visible;
        }

        private void OnBrowserNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            _watchdog.Stop();
            if (e.Uri != null && e.Uri.Scheme != "http" && e.Uri.Scheme != "https") return;
            if (_viewerActive && !_browserReady) TryNext();
        }

        private void OnWatchdogTick(object sender, EventArgs e)
        {
            _watchdog.Stop();
            if (_viewerActive && !_browserReady) TryNext();
        }

        private void ShowSetup(string title, string detail)
        {
            _watchdog.Stop();
            _browser.Visibility = Visibility.Collapsed;
            _menuButton.Visibility = Visibility.Collapsed;
            _overlay.Visibility = Visibility.Visible;
            _title.Text = title;
            _detail.Text = detail;
            _progress.Visibility = Visibility.Collapsed;
            _retry.Visibility = Visibility.Collapsed;
            _setupPanel.Visibility = Visibility.Visible;
            _viewerAddressBox.Text = _hostUrl;
        }

        private void OnRetryClick(object sender, RoutedEventArgs e)
        {
            if (_useNativeViewer)
            {
                StartViewer();
                return;
            }
            _browserReady = false;
            _attempt = 0;
            _overlay.Visibility = Visibility.Visible;
            _setupPanel.Visibility = Visibility.Collapsed;
            _retry.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Visible;
            _title.Text = "正在连接电脑…";
            _detail.Text = IntroDetail;
            TryNext();
        }

        private void OnViewerConnectClick(object sender, RoutedEventArgs e)
        {
            string normalized = NormalizeHost(_viewerAddressBox.Text);
            if (normalized == null)
            {
                _title.Text = "地址格式不正确";
                _detail.Text = "请粘贴电脑端显示的完整地址，包括 http:// 和 k= 后面的配对码。";
                return;
            }
            _hostUrl = normalized;
            _urls = new[] { _hostUrl };
            SaveSettings();
            UpdateHomeSummary();
            if (_useNativeViewer)
            {
                StartViewer();
                return;
            }
            _browserReady = false;
            _attempt = 0;
            _overlay.Visibility = Visibility.Visible;
            _setupPanel.Visibility = Visibility.Collapsed;
            _retry.Visibility = Visibility.Collapsed;
            _progress.Visibility = Visibility.Visible;
            _title.Text = "正在连接电脑…";
            _detail.Text = IntroDetail;
            TryNext();
        }
    }
}
