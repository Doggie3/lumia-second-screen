using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Networking;
using Windows.Networking.Sockets;
using Windows.Phone.UI.Input;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System.Display;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace LumiaH264Probe
{
    public sealed class MainPage : Page
    {
        private sealed class QueuedSample
        {
            public MediaStreamSample Sample;
            public bool KeyFrame;
        }

        private const string Host = "192.168.1.100";
        private const string Port = "47890";
        private const string Token = "PAIRINGCODE";
        private const string DefaultAddress = "http://" + Host + ":" + Port + "/?k=" + Token;

        private readonly TextBlock _viewerStatus = new TextBlock
        {
            Text = "H264 正在连接...",
            FontSize = 20,
            Foreground = new SolidColorBrush(Colors.White),
            Margin = new Thickness(12)
        };
        private readonly MediaElement _display = new MediaElement
        {
            AreTransportControlsEnabled = false,
            AutoPlay = false,
            RealTimePlayback = true,
            Stretch = Stretch.Uniform,
            Visibility = Visibility.Collapsed
        };
        private readonly TextBox _settingsAddressBox = new TextBox
        {
            FontSize = 18,
            AcceptsReturn = false,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };
        private readonly TextBlock _homeStatus = new TextBlock
        {
            FontSize = 19,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 90, 200, 250)),
            Margin = new Thickness(0, 16, 0, 0)
        };
        private readonly TextBlock _homeHost = new TextBlock { FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Opacity = 0.76 };
        private readonly TextBlock _homeSummary = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBlock _homeMessage = new TextBlock { FontSize = 15, Foreground = new SolidColorBrush(Colors.OrangeRed), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBlock _settingsStatus = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Opacity = 0.76 };
        private readonly TextBlock _safetyStatus = new TextBlock { FontSize = 16, Foreground = new SolidColorBrush(Color.FromArgb(255, 90, 200, 250)), Margin = new Thickness(0, 10, 0, 0) };
        private CheckBox _autoConnectCheck;
        private CheckBox _keepAwakeCheck;
        private RadioButton _safeOff;
        private RadioButton _safeStandard;
        private RadioButton _safeWide;
        private Pivot _pivot;
        private Button _menuButton;
        private string _hostUrl = DefaultAddress;
        private bool _autoConnect = true;
        private bool _keepAwake = true;
        private int _safeArea;
        private bool _ready;
        private readonly DisplayRequest _displayRequest = new DisplayRequest();
        private readonly SemaphoreSlim _touchGate = new SemaphoreSlim(1, 1);
        private static readonly HttpClient TouchClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        private Border _statusPanel;
        private bool _displayRequestActive;
        private bool _viewerActive;
        private int _connectionGeneration;

        private static readonly SemaphoreSlim LogGate = new SemaphoreSlim(1, 1);
        private readonly object _gate = new object();
        private readonly Queue<QueuedSample> _samples = new Queue<QueuedSample>();
        private readonly MemoryStream _rx = new MemoryStream();
        private readonly MemoryStream _au = new MemoryStream();
        private readonly MemoryStream _headers = new MemoryStream();
        private MediaStreamSource _source;
        private MediaStreamSourceSampleRequest _pendingRequest;
        private MediaStreamSourceSampleRequestDeferral _pendingDeferral;
        private StreamSocket _socket;
        private string _streamHost = Host;
        private string _streamPort = Port;
        private string _streamToken = Token;
        private ulong _sampleIndex;
        private bool _keyFrame;
        private bool _needKeyFrame;
        private DateTime _playbackStartUtc;
        private bool _headersDone;
        private bool _statusStarted;
        private bool _pointerActive;
        private uint _pointerId;
        private DateTime _lastMoveUtc = DateTime.MinValue;
        private double _lastTouchX;
        private double _lastTouchY;

        public MainPage()
        {
            LoadSettings();
            BuildUi();
            HardwareButtons.BackPressed += OnHardwareBackPressed;
            _ready = true;
            ApplySafeArea();
            UpdateHomeSummary();
            if (_autoConnect) StartViewer(_hostUrl);
        }

        private void BuildUi()
        {
            var root = new Grid { Background = new SolidColorBrush(Colors.Black) };
            root.Children.Add(_display);
            _statusPanel = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                Child = _viewerStatus
            };
            root.Children.Add(_statusPanel);
            _menuButton = new Button
            {
                Content = "菜单",
                FontSize = 15,
                MinWidth = 92,
                Height = 58,
                Padding = new Thickness(6, 0, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Opacity = 0.72,
                Margin = new Thickness(0, 8, 8, 0)
            };
            _menuButton.Click += delegate { ReturnToSetup(""); };
            root.Children.Add(_menuButton);

            _pivot = new Pivot();
            _pivot.Items.Add(new PivotItem { Header = "主页", Content = BuildHome() });
            _pivot.Items.Add(new PivotItem { Header = "设置", Content = BuildSettings() });
            _pivot.Items.Add(new PivotItem { Header = "安全区", Content = BuildSafeArea() });
            _pivot.Items.Add(new PivotItem { Header = "帮助", Content = BuildHelp() });
            _pivot.SelectedIndex = 0;
            root.Children.Add(_pivot);
            Content = root;
            Background = new SolidColorBrush(Colors.Black);

            _display.MediaOpened += delegate
            {
                if (!_viewerActive) return;
                _viewerStatus.Text = "H264 MediaOpened";
                Log("MediaOpened");
                _statusPanel.Visibility = Visibility.Collapsed;
                _menuButton.Visibility = Visibility.Visible;
                _display.Play();
                Log("Play called from MediaOpened (inline)");
                StartStatusLoop();
            };
            _display.MediaFailed += delegate(object sender, ExceptionRoutedEventArgs args)
            {
                Log("MediaFailed: " + args.ErrorMessage);
                if (_viewerActive) ReturnToSetup("视频解码失败：" + args.ErrorMessage);
            };
            _display.MediaEnded += delegate { Log("MediaEnded"); };
            _display.PointerPressed += OnPointerPressed;
            _display.PointerMoved += OnPointerMoved;
            _display.PointerReleased += OnPointerReleased;
            _display.PointerCanceled += OnPointerCanceled;
            _display.PointerCaptureLost += OnPointerCanceled;
            Log("constructor");
        }

        private static TextBlock MakeText(string text, double size, FontWeight weight, double topMargin)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = weight,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, topMargin, 0, 0)
            };
        }

        private static Button MakeButton(string text, double height, double fontSize, RoutedEventHandler click)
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

        private static ScrollViewer MakePage(StackPanel panel)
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
            panel.Children.Add(MakeText("LUMIA 副屏", 42, FontWeights.Light, 0));
            panel.Children.Add(MakeText("电脑的窗口，随身的副屏", 15, FontWeights.Normal, 0));
            panel.Children.Add(_homeStatus);
            panel.Children.Add(_homeHost);
            panel.Children.Add(MakeButton("开始副屏", 98, 30, OnStartClick));
            panel.Children.Add(_homeSummary);
            panel.Children.Add(MakeButton("更改电脑地址", 62, 18, delegate { _pivot.SelectedIndex = 1; }));
            panel.Children.Add(MakeButton("屏幕安全区选项", 62, 18, delegate { _pivot.SelectedIndex = 2; }));
            panel.Children.Add(MakeButton("使用帮助", 62, 18, delegate { _pivot.SelectedIndex = 3; }));
            panel.Children.Add(_homeMessage);
            panel.Children.Add(MakeText(
                "提示：进入副屏后全屏显示；按手机返回键回到主界面。电脑端开启触控回传后，轻触或滑动画面即可操作电脑。",
                14, FontWeights.Normal, 20));
            return MakePage(panel);
        }

        private UIElement BuildSettings()
        {
            var panel = new StackPanel();
            panel.Children.Add(MakeText("设置", 36, FontWeights.Light, 0));
            panel.Children.Add(MakeText("电脑配对地址", 20, FontWeights.SemiBold, 18));
            panel.Children.Add(MakeText("在电脑端主机窗口点击「复制」，把完整地址粘贴到这里（包含 http:// 和 k= 配对码）。",
                14, FontWeights.Normal, 4));
            _settingsAddressBox.Text = _hostUrl;
            panel.Children.Add(_settingsAddressBox);
            panel.Children.Add(MakeButton("保存地址", 64, 20, OnSaveAddressClick));
            panel.Children.Add(MakeButton("恢复默认地址", 58, 17, OnDefaultAddressClick));
            panel.Children.Add(_settingsStatus);

            panel.Children.Add(MakeText("体验选项", 20, FontWeights.SemiBold, 26));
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
                "地址、开关和安全区选项会自动保存到手机，卸载应用时会被清除。本 App 使用 H.264 硬件解码播放。",
                14, FontWeights.Normal, 20));
            return MakePage(panel);
        }

        private UIElement BuildSafeArea()
        {
            var panel = new StackPanel();
            panel.Children.Add(MakeText("安全区", 36, FontWeights.Light, 0));
            panel.Children.Add(MakeText(
                "给画面四周留出安全边距，避免被屏幕边缘、保护壳或系统栏遮挡。Lumia 640 通常选“关闭”即可。",
                16, FontWeights.Normal, 12));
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
                "安全区只影响副屏画面；主菜单、设置和帮助始终使用系统原生界面。",
                14, FontWeights.Normal, 16));
            return MakePage(panel);
        }

        private UIElement BuildHelp()
        {
            var panel = new StackPanel();
            panel.Children.Add(MakeText("使用帮助", 36, FontWeights.Light, 0));
            panel.Children.Add(MakeText("三步开始", 22, FontWeights.SemiBold, 18));
            panel.Children.Add(MakeText("1. 在电脑上打开「Lumia 副屏」主机程序。\n2. 确认 Lumia 和电脑在同一个局域网。\n3. 回到本应用「主页」，点「开始副屏」。", 17, FontWeights.Normal, 6));
            panel.Children.Add(MakeText("在副屏中操作", 22, FontWeights.SemiBold, 22));
            panel.Children.Add(MakeText("• 进入副屏后全屏显示，隐藏顶部状态栏和底部导航键。\n• 按手机返回键：回到主菜单。\n• 电脑端开启触控回传后：轻触/滑动手机画面可操作电脑。", 17, FontWeights.Normal, 6));
            panel.Children.Add(MakeText("连不上电脑", 22, FontWeights.SemiBold, 22));
            panel.Children.Add(MakeText("1. 确认电脑主机窗口正在运行。\n2. 在「设置」里粘贴电脑窗口当前显示的完整配对地址。\n3. 确认手机和电脑在同一局域网，且主机已选择「扩展显示器」来源。", 17, FontWeights.Normal, 6));
            panel.Children.Add(MakeText("关于", 22, FontWeights.SemiBold, 22));
            panel.Children.Add(MakeText("Lumia 副屏 H.264 · Windows Phone 8.1 WinRT\nH.264 硬件解码，单连接低延迟传输；不传输音频。", 15, FontWeights.Normal, 6));
            return MakePage(panel);
        }
        private bool TryMapPointer(PointerRoutedEventArgs args, out double x, out double y)
        {
            x = 0; y = 0;
            double vw = _display.NaturalVideoWidth;
            double vh = _display.NaturalVideoHeight;
            double dw = _display.ActualWidth;
            double dh = _display.ActualHeight;
            if (vw <= 0 || vh <= 0 || dw <= 0 || dh <= 0) return false;
            double aspect = vw / vh;
            double w, h, left, top;
            if (dw / dh > aspect) { h = dh; w = dh * aspect; left = (dw - w) / 2; top = 0; }
            else { w = dw; h = dw / aspect; left = 0; top = (dh - h) / 2; }
            var position = args.GetCurrentPoint(_display).Position;
            x = (position.X - left) / w;
            y = (position.Y - top) / h;
            return x >= 0 && x <= 1 && y >= 0 && y <= 1;
        }

        private void OnPointerPressed(object sender, PointerRoutedEventArgs args)
        {
            if (!_viewerActive || _pointerActive) return;
            double x, y;
            if (!TryMapPointer(args, out x, out y)) return;
            _pointerActive = true;
            _pointerId = args.Pointer.PointerId;
            _lastMoveUtc = DateTime.MinValue;
            _lastTouchX = x; _lastTouchY = y;
            try { _display.CapturePointer(args.Pointer); } catch { }
            QueueTouch("down", x, y);
            args.Handled = true;
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs args)
        {
            if (!_viewerActive || !_pointerActive || args.Pointer.PointerId != _pointerId) return;
            DateTime now = DateTime.UtcNow;
            if ((now - _lastMoveUtc).TotalMilliseconds < 32) return;
            double x, y;
            if (!TryMapPointer(args, out x, out y)) return;
            _lastMoveUtc = now;
            _lastTouchX = x; _lastTouchY = y;
            QueueTouch("move", x, y);
            args.Handled = true;
        }

        private void OnPointerReleased(object sender, PointerRoutedEventArgs args)
        {
            if (!_pointerActive || args.Pointer.PointerId != _pointerId) return;
            double x, y;
            if (TryMapPointer(args, out x, out y)) { _lastTouchX = x; _lastTouchY = y; }
            _pointerActive = false;
            QueueTouch("up", _lastTouchX, _lastTouchY);
            args.Handled = true;
        }

        private void OnPointerCanceled(object sender, PointerRoutedEventArgs args)
        {
            if (!_pointerActive || args.Pointer.PointerId != _pointerId) return;
            _pointerActive = false;
            QueueTouch("cancel", _lastTouchX, _lastTouchY);
        }

        private async void QueueTouch(string action, double x, double y)
        {
            if (action == "move" && _touchGate.CurrentCount == 0) return;
            await _touchGate.WaitAsync();
            try
            {
                if (x < 0) x = 0; if (x > 1) x = 1;
                if (y < 0) y = 0; if (y > 1) y = 1;
                string url = "http://" + _streamHost + ":" + _streamPort + "/touch?k=" + Uri.EscapeDataString(_streamToken);
                string body = "x=" + x.ToString("F5", CultureInfo.InvariantCulture)
                    + "&y=" + y.ToString("F5", CultureInfo.InvariantCulture)
                    + "&action=" + action;
                using (var content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded"))
                {
                    using (var response = await TouchClient.PostAsync(url, content)) { }
                }
                if (action == "down" || action == "up") Log("touch " + action + " " + x.ToString("F3") + "," + y.ToString("F3"));
            }
            catch { }
            finally { _touchGate.Release(); }
        }

        private static void Log(string message)
        {
            var ignored = WriteLogAsync(message);
        }

        private static async Task WriteLogAsync(string message)
        {
            await LogGate.WaitAsync();
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    "h264-probe.log", CreationCollisionOption.OpenIfExists);
                await FileIO.AppendTextAsync(file, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + "\n");
            }
            catch { }
            finally { LogGate.Release(); }
        }

        private void LoadSettings()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                object value;
                if (values.TryGetValue("HostUrl", out value))
                {
                    string normalized = NormalizeAddress(value as string);
                    if (normalized != null) _hostUrl = normalized;
                }
                if (values.TryGetValue("AutoConnect", out value) && value is bool) _autoConnect = (bool)value;
                if (values.TryGetValue("KeepAwake", out value) && value is bool) _keepAwake = (bool)value;
                if (values.TryGetValue("SafeArea", out value) && value is int)
                {
                    int inset = (int)value;
                    if (inset == 0 || inset == 16 || inset == 32) _safeArea = inset;
                }
            }
            catch { }
        }

        private void SaveSettings()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                values["HostUrl"] = _hostUrl;
                values["AutoConnect"] = _autoConnect;
                values["KeepAwake"] = _keepAwake;
                values["SafeArea"] = _safeArea;
            }
            catch { }
        }

        private void UpdateHomeSummary()
        {
            if (_homeStatus == null) return;
            _homeStatus.Text = _viewerActive ? "● 正在副屏显示" : "● 就绪";
            _homeHost.Text = "电脑地址：" + _hostUrl;
            _homeSummary.Text = "安全区：" + (_safeArea == 0 ? "关闭" : _safeArea == 16 ? "标准" : "宽")
                + "   ·   保持常亮：" + (_keepAwake ? "开" : "关")
                + "   ·   启动后自动进入：" + (_autoConnect ? "开" : "关");
            if (_safetyStatus != null)
            {
                _safetyStatus.Text = _safeArea == 0 ? "当前：关闭（铺满屏幕）"
                    : _safeArea == 16 ? "当前：标准（四周留白 16）" : "当前：宽（四周留白 32）";
            }
        }

        private void OnStartClick(object sender, RoutedEventArgs e)
        {
            _homeMessage.Text = "";
            string address = NormalizeAddress(_hostUrl);
            if (address == null)
            {
                _homeMessage.Text = "主机地址不完整，请先到「设置」粘贴主机窗口显示的完整配对地址。";
                return;
            }
            StartViewer(address);
        }

        private void OnSaveAddressClick(object sender, RoutedEventArgs e)
        {
            string normalized = NormalizeAddress(_settingsAddressBox.Text);
            if (normalized == null)
            {
                _settingsStatus.Text = "地址格式不正确：请粘贴以 http:// 开头的完整地址，包括配对码。";
                return;
            }
            _hostUrl = normalized;
            _settingsAddressBox.Text = normalized;
            SaveSettings();
            _settingsStatus.Text = "地址已保存。";
            UpdateHomeSummary();
        }

        private void OnDefaultAddressClick(object sender, RoutedEventArgs e)
        {
            _hostUrl = DefaultAddress;
            _settingsAddressBox.Text = DefaultAddress;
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
            if (_viewerActive)
            {
                if (_keepAwake && !_displayRequestActive)
                {
                    try { _displayRequest.RequestActive(); _displayRequestActive = true; } catch { }
                }
                else if (!_keepAwake && _displayRequestActive)
                {
                    try { _displayRequest.RequestRelease(); } catch { }
                    _displayRequestActive = false;
                }
            }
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
            UpdateHomeSummary();
        }

        private void ApplySafeArea()
        {
            if (_display == null) return;
            _display.Margin = new Thickness(_safeArea);
            if (_menuButton != null) _menuButton.Margin = new Thickness(0, _safeArea + 8, _safeArea + 8, 0);
        }
        private static string NormalizeAddress(string text)
        {
            string value = (text ?? "").Trim();
            if (value.Length == 0) return null;
            if (!value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                value = "http://" + value;
            }
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri)) return null;
            if (uri.Scheme != "http" && uri.Scheme != "https") return null;
            if (string.IsNullOrEmpty(uri.Host) || string.IsNullOrEmpty(QueryValue(uri, "k"))) return null;
            return value;
        }

        private static string QueryValue(Uri uri, string key)
        {
            string query = (uri.Query ?? "").TrimStart('?');
            foreach (string pair in query.Split('&'))
            {
                int eq = pair.IndexOf('=');
                string name = eq >= 0 ? pair.Substring(0, eq) : pair;
                if (name != key) continue;
                string value = eq >= 0 ? pair.Substring(eq + 1) : "";
                try { return Uri.UnescapeDataString(value); } catch { return value; }
            }
            return "";
        }

        private void StartViewer(string address)
        {
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri))
            {
                _homeMessage.Text = "地址无效。";
                return;
            }
            string token = QueryValue(uri, "k");
            if (string.IsNullOrEmpty(token)) { _homeMessage.Text = "地址缺少配对码 k=。"; return; }

            _connectionGeneration++;
            int generation = _connectionGeneration;
            _streamHost = uri.Host;
            _streamPort = uri.Port.ToString();
            _streamToken = token;
            _viewerActive = true;
            _homeMessage.Text = "";
            _pivot.Visibility = Visibility.Collapsed;
            _display.Visibility = Visibility.Visible;
            _menuButton.Visibility = Visibility.Collapsed;
            _statusPanel.Visibility = Visibility.Visible;
            _viewerStatus.Text = "H264 正在连接...";
            UpdateHomeSummary();
            if (_keepAwake && !_displayRequestActive)
            {
                try { _displayRequest.RequestActive(); _displayRequestActive = true; } catch { }
            }

            ResetParser();
            try
            {
                VideoEncodingProperties props = VideoEncodingProperties.CreateH264();
                props.Width = 300;
                props.Height = 534;
                props.ProfileId = H264ProfileIds.High;
                props.Bitrate = 500000;
                _source = new MediaStreamSource(new VideoStreamDescriptor(props));
                _source.BufferTime = TimeSpan.Zero;
                _source.CanSeek = false;
                _source.Duration = TimeSpan.Zero;
                _source.SampleRequested += OnSampleRequested;
                _display.SetMediaStreamSource(_source);
                _display.Play();
                Log("media source set; connecting " + _streamHost + ":" + _streamPort);
                ConnectAndReadAsync(generation);
            }
            catch (Exception ex)
            {
                Log("StartViewer exception: " + ex.Message);
                ReturnToSetup("开始播放失败：" + ex.Message);
            }
        }

        private void ResetParser()
        {
            lock (_gate)
            {
                if (_pendingRequest != null)
                {
                    try { _pendingRequest.Sample = null; _pendingDeferral.Complete(); } catch { }
                    _pendingRequest = null;
                    _pendingDeferral = null;
                }
                _samples.Clear();
            }
            _rx.SetLength(0);
            _au.SetLength(0);
            _headers.SetLength(0);
            _sampleIndex = 0;
            _keyFrame = false;
            _needKeyFrame = false;
            _playbackStartUtc = DateTime.UtcNow;
            _headersDone = false;
        }

        private async void ConnectAndReadAsync(int generation)
        {
            try
            {
                _socket = new StreamSocket();
                await _socket.ConnectAsync(new HostName(_streamHost), _streamPort);
                if (generation != _connectionGeneration) return;
                Log("socket connected");
                using (var writer = new DataWriter(_socket.OutputStream))
                {
                    writer.UnicodeEncoding = Windows.Storage.Streams.UnicodeEncoding.Utf8;
                    writer.WriteString("GET /live.h264?k=" + _streamToken + " HTTP/1.0\r\nHost: " + _streamHost + ":" + _streamPort + "\r\nConnection: close\r\n\r\n");
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                }
                Log("HTTP request sent");
                using (var reader = new DataReader(_socket.InputStream))
                {
                    reader.InputStreamOptions = InputStreamOptions.Partial;
                    var chunk = new byte[32768];
                    while (generation == _connectionGeneration)
                    {
                        uint loaded = await reader.LoadAsync((uint)chunk.Length);
                        if (generation != _connectionGeneration) return;
                        if (loaded == 0) { Log("stream ended"); break; }
                        var data = new byte[loaded];
                        reader.ReadBytes(data);
                        ProcessWireData(data);
                    }
                }
            }
            catch (Exception ex)
            {
                if (generation != _connectionGeneration) return;
                Log("LiveProbe exception: " + ex.GetType().Name + ": " + ex.Message);
                ReturnToSetup("连接主机失败：" + ex.Message);
            }
        }

        private void ProcessWireData(byte[] data)
        {
            if (!_headersDone)
            {
                _headers.Write(data, 0, data.Length);
                byte[] hb = _headers.ToArray();
                int hlen = hb.Length;
                int split = FindHeaderEnd(hb, hlen);
                if (split < 0) return;
                _headersDone = true;
                Log("HTTP header: " + Encoding.UTF8.GetString(hb, 0, split).Split('\n')[0].Trim());
                int bodyStart = split + 4;
                if (hlen > bodyStart) _rx.Write(hb, bodyStart, hlen - bodyStart);
            }
            else
            {
                _rx.Write(data, 0, data.Length);
            }
            ProcessAnnexB();
        }

        private void ProcessAnnexB()
        {
            byte[] data = _rx.ToArray();
            int length = data.Length;
            int position = 0;
            int keepStart = 0;
            while (true)
            {
                int start = FindStartCode(data, position, length);
                if (start < 0)
                {
                    keepStart = position;
                    break;
                }
                int headerStart = start + (data[start + 2] == 1 ? 3 : 4);
                int next = FindStartCode(data, headerStart, length);
                if (next < 0)
                {
                    keepStart = start;
                    break;
                }
                int nalLength = next - headerStart;
                while (nalLength > 0 && data[headerStart + nalLength - 1] == 0) nalLength--;
                if (nalLength > 0) ProcessNal(data, headerStart, nalLength);
                position = next;
            }
            if (keepStart > 0)
            {
                int remainder = length - keepStart;
                _rx.SetLength(0);
                _rx.Write(data, keepStart, remainder);
            }
        }

        private void ProcessNal(byte[] data, int start, int length)
        {
            int type = data[start] & 0x1F;
            if (type == 9)
            {
                if (_au.Length > 0) FinishAccessUnit();
                return;
            }
            if (type == 12) return;
            byte[] prefix = { 0, 0, 0, 1 };
            _au.Write(prefix, 0, 4);
            _au.Write(data, start, length);
            if (type == 5) _keyFrame = true;
        }

        private void FinishAccessUnit()
        {
            byte[] data = _au.ToArray();
            _au.SetLength(0);
            _au.Position = 0;
            bool key = _keyFrame;
            _keyFrame = false;
            if (!_viewerActive) return;
            ulong index = _sampleIndex++;
            if (_needKeyFrame)
            {
                if (!key) return;
                _needKeyFrame = false;
            }
            MediaStreamSample sample = MediaStreamSample.CreateFromBuffer(
                data.AsBuffer(), DateTime.UtcNow - _playbackStartUtc);
            sample.Duration = TimeSpan.FromMilliseconds(1000.0 / 30.0);
            sample.KeyFrame = key;
            lock (_gate)
            {
                if (_pendingRequest != null)
                {
                    _pendingRequest.Sample = sample;
                    _pendingDeferral.Complete();
                    _pendingRequest = null;
                    _pendingDeferral = null;
                }
                else
                {
                    _samples.Enqueue(new QueuedSample { Sample = sample, KeyFrame = key });
                    if (_samples.Count > 8)
                    {
                        QueuedSample[] queued = _samples.ToArray();
                        int lastKey = -1;
                        for (int i = queued.Length - 1; i >= 0; i--)
                        {
                            if (queued[i].KeyFrame) { lastKey = i; break; }
                        }
                        _samples.Clear();
                        if (lastKey >= 0)
                        {
                            for (int i = lastKey; i < queued.Length; i++) _samples.Enqueue(queued[i]);
                            Log("latency trim to keyframe; dropped=" + lastKey);
                        }
                        else
                        {
                            _needKeyFrame = true;
                            Log("latency trim; waiting for next keyframe");
                        }
                    }
                }
            }
            if (index < 12) Log("sample " + index + " key=" + key + " bytes=" + data.Length + " queued=" + _samples.Count);
        }

        private void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
        {
            if (!_viewerActive)
            {
                args.Request.Sample = null;
                return;
            }
            lock (_gate)
            {
                if (_samples.Count > 0)
                {
                    args.Request.Sample = _samples.Dequeue().Sample;
                }
                else
                {
                    _pendingRequest = args.Request;
                    _pendingDeferral = args.Request.GetDeferral();
                }
            }
        }

        private void StartStatusLoop()
        {
            if (_statusStarted) return;
            _statusStarted = true;
            StatusLoopAsync();
        }

        private async void StatusLoopAsync()
        {
            while (true)
            {
                await Task.Delay(2000);
                if (!_viewerActive) continue;
                int queued;
                lock (_gate) queued = _samples.Count;
                try
                {
                    Log("status samples=" + _sampleIndex + " queued=" + queued + " state=" + _display.CurrentState
                        + " natural=" + _display.NaturalVideoWidth + "x" + _display.NaturalVideoHeight);
                }
                catch { }
            }
        }

        private void OnHardwareBackPressed(object sender, BackPressedEventArgs args)
        {
            if (_viewerActive)
            {
                args.Handled = true;
                ReturnToSetup("");
            }
        }

        private void ReturnToSetup(string message)
        {
            if (_pointerActive)
            {
                _pointerActive = false;
                QueueTouch("cancel", _lastTouchX, _lastTouchY);
            }
            _connectionGeneration++;
            _viewerActive = false;
            StreamSocket socket = _socket;
            _socket = null;
            if (socket != null)
            {
                try { socket.Dispose(); } catch { }
            }
            try
            {
                _display.IsFullWindow = false;
                _display.Stop();
                if (_source != null)
                {
                    _source.SampleRequested -= OnSampleRequested;
                    _source = null;
                }
            }
            catch { }
            lock (_gate)
            {
                if (_pendingRequest != null)
                {
                    try { _pendingRequest.Sample = null; _pendingDeferral.Complete(); } catch { }
                    _pendingRequest = null;
                    _pendingDeferral = null;
                }
                _samples.Clear();
            }
            _display.Visibility = Visibility.Collapsed;
            _statusPanel.Visibility = Visibility.Collapsed;
            _menuButton.Visibility = Visibility.Collapsed;
            _pivot.Visibility = Visibility.Visible;
            _pivot.SelectedIndex = 0;
            _homeMessage.Text = message ?? "";
            if (_displayRequestActive)
            {
                try { _displayRequest.RequestRelease(); } catch { }
                _displayRequestActive = false;
            }
            UpdateHomeSummary();
            Log("returned to setup");
        }

        private static int FindHeaderEnd(byte[] data, int length)
        {
            for (int i = 0; i <= length - 4; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            }
            return -1;
        }

        private static int FindStartCode(byte[] data, int from, int length)
        {
            for (int i = from; i <= length - 4; i++)
            {
                if (data[i] == 0 && data[i + 1] == 0)
                {
                    if (data[i + 2] == 1) return i;
                    if (data[i + 2] == 0 && data[i + 3] == 1) return i;
                }
            }
            return -1;
        }
    }
}
