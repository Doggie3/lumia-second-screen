using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LumiaSecondScreen;

internal sealed class MainForm : Form
{
    private readonly AppSettings _settings;
    private readonly CaptureEngine _capture = new();
    private readonly FrameHub _hub = new();
    private readonly InputInjector _injector;
    private readonly BridgeServer _server;
    private readonly string? _relayPython;
    private Process? _relayProcess;
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 250 };
    private readonly ToolTip _toolTip = new();
    private readonly CancellationTokenSource _formCts = new();
    private NotifyIcon? _trayIcon;
    private ContextMenuStrip? _trayMenu;
    private bool _allowExit;

    private ComboBox _sourceCombo = null!;
    private Button _refreshButton = null!;
    private Button _scaleButton = null!;
    private ComboBox _orientationCombo = null!;
    private NumericUpDown _fpsNumeric = null!;
    private TrackBar _qualityTrack = null!;
    private Label _qualityValue = null!;
    private CheckBox _cursorCheck = null!;
    private CheckBox _inputCheck = null!;
    private TextBox _urlTextBox = null!;
    private Button _copyButton = null!;
    private Button _toggleButton = null!;
    private Button _previewButton = null!;
    private Label _logLine = null!;
    private PictureBox _preview = null!;
    private Label _previewEmpty = null!;
    private Label _statsLine = null!;
    private Label _connectionLine = null!;
    private Label _errorLine = null!;
    private Label _networkLine = null!;
    private Label _geometryLabel = null!;
    private TagLabel _statusPill = null!;

    private volatile CaptureSettings _currentSettings;
    private readonly List<SourceOption> _sourceOptions = new();
    private bool _loadingUi = true;
    private volatile bool _running;
    private CancellationTokenSource? _captureCts;
    private Task? _captureTask;
    private volatile string? _lastError;
    private volatile string _logMessage = "";
    private string _sourceDisplayName = "整个屏幕（主显示器）";
    private long _outgoingSequence;
    private long _previewSequence = -1;
    private long _lastStatsTick;
    private long _lastStatsSequence;
    private long _lastFrameSeenTick;
    private double _fps;
    private string _accessUrl = "";
    private readonly List<string> _lanUrls = new();
    private string _appliedSourceKey = "screen";
    private IntPtr _appliedSourceHandle;
    private bool _installingDisplay;
    private bool _changingDisplayScale;

    public MainForm()
    {
        _settings = AppSettings.Load();
        VirtualDisplayPowerService.Set(true, message => _logMessage = message);
        _currentSettings = new CaptureSettings(CaptureSourceKind.PrimaryScreen, IntPtr.Zero, "", OrientationMode.FollowPhone, false,
            _settings.Fps, _settings.Quality, _settings.ShowCursor, _settings.InputEnabled);
        _injector = new InputInjector(_capture);
        _relayPython = _settings.UsePythonRelay ? FindRelayPython(_settings) : null;
        _server = new BridgeServer(
            _settings.Token, _hub,
            () => _currentSettings,
            BuildServerStatus,
            touch => _injector.Handle(touch),
            message => _logMessage = message,
            OnClientStateChanged,
            useRelay: _relayPython is not null);

        BuildUi();
        LoadSettingsIntoUi();
        _loadingUi = false;
        ApplyUiToRuntime();

        _uiTimer.Tick += (_, _) => UpdateStatusUi();
        _uiTimer.Start();
        SetupTray();
        Shown += (_, _) =>
        {
            if (!_running) StartService();
            UpdateStatusUi();
        };
    }

    private void BuildUi()
    {
        Text = "Lumia 副屏";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1080, 712);
        MinimumSize = new Size(1096, 750);
        MaximumSize = new Size(1096, 750);
        BackColor = UiTheme.Background;
        ForeColor = UiTheme.Text;
        Font = UiTheme.Font(9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        Icon = SystemIcons.Application;

        // Header
        var accentBar = new Panel { BackColor = UiTheme.Accent, Location = new Point(26, 25), Size = new Size(4, 42) };
        var brand = new Label
        {
            Text = "LUMIA 副屏", Font = UiTheme.Font(23f, FontStyle.Bold), ForeColor = UiTheme.Text,
            BackColor = UiTheme.Background, Location = new Point(42, 19), Size = new Size(420, 45),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        var subtitle = new Label
        {
            Text = "LUMIA 640 LTE   ·   WINDOWS PHONE 8.1   ·   720 × 1280",
            Font = UiTheme.Font(8.5f), ForeColor = UiTheme.Muted, BackColor = UiTheme.Background,
            Location = new Point(44, 65), Size = new Size(600, 22), TextAlign = ContentAlignment.MiddleLeft,
        };
        _statusPill = new TagLabel
        {
            Text = "●  等待手机连接", Font = UiTheme.Font(9.5f, FontStyle.Bold),
            ForeColor = UiTheme.Accent, BackColor = UiTheme.InfoBack,
            BorderColor = Color.FromArgb(34, 86, 110), Location = new Point(818, 32), Size = new Size(236, 34),
            Radius = 17, TextAlign = ContentAlignment.MiddleCenter,
        };
        Controls.AddRange(new Control[] { accentBar, brand, subtitle, _statusPill });

        var left = new CardPanel { Location = new Point(26, 104), Size = new Size(432, 576) };
        var right = new CardPanel { Location = new Point(478, 104), Size = new Size(576, 576) };
        Controls.Add(left);
        Controls.Add(right);

        // Left: source and quality
        AddLabel(left, "显示来源", 22, 18, 200, 22, 10f, FontStyle.Bold, UiTheme.Text);
        _sourceCombo = new ComboBox
        {
            Location = new Point(22, 46), Size = new Size(324, 32), DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat, BackColor = UiTheme.Input, ForeColor = UiTheme.Text,
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 24, IntegralHeight = false, DropDownHeight = 300,
        };
        _sourceCombo.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using var background = new SolidBrush(selected ? Color.FromArgb(17, 94, 119) : UiTheme.Input);
            e.Graphics.FillRectangle(background, e.Bounds);
            string text = _sourceCombo.GetItemText(_sourceCombo.Items[e.Index]);
            TextRenderer.DrawText(e.Graphics, text, _sourceCombo.Font, new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height),
                UiTheme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        _sourceCombo.SelectedIndexChanged += (_, _) => OnSourceSelectionChanged();
        left.Controls.Add(_sourceCombo);
        _refreshButton = UiTheme.MakeButton("刷新", small: true);
        _refreshButton.Location = new Point(352, 45);
        _refreshButton.Size = new Size(58, 34);
        _refreshButton.Click += (_, _) => OnRefreshSources();
        left.Controls.Add(_refreshButton);
        AddLabel(left, "① 窗口投射　② 扩展显示器", 22, 84, 236, 20, 8.5f, FontStyle.Regular, UiTheme.Muted);
        _scaleButton = UiTheme.MakeButton("缩放 150%", small: true);
        _scaleButton.Location = new Point(264, 80);
        _scaleButton.Size = new Size(146, 26);
        _scaleButton.Visible = false;
        _scaleButton.Click += async (_, _) => await OnDisplayScaleClickedAsync();
        left.Controls.Add(_scaleButton);
        AddDivider(left, 116);

        AddLabel(left, "画面方向", 22, 132, 200, 22, 10f, FontStyle.Bold, UiTheme.Text);
        _orientationCombo = new ComboBox
        {
            Location = new Point(22, 159), Size = new Size(388, 32), DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat, BackColor = UiTheme.Input, ForeColor = UiTheme.Text,
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 24, IntegralHeight = false,
        };
        _orientationCombo.Items.AddRange(new object[]
        {
            "自动 · 跟随手机旋转",
            "竖屏 · 720 × 1280",
            "横屏 · 1280 × 720",
        });
        _orientationCombo.DrawItem += (_, e) => DrawComboItem(_orientationCombo, e);
        _orientationCombo.SelectedIndexChanged += (_, _) => OnControlSettingChanged();
        left.Controls.Add(_orientationCombo);

        AddLabel(left, "帧率上限", 22, 203, 130, 22, 10f, FontStyle.Bold, UiTheme.Text);
        _fpsNumeric = new NumericUpDown
        {
            Location = new Point(22, 230), Size = new Size(82, 29), Minimum = 5, Maximum = 30, Value = 15,
            BackColor = UiTheme.Input, ForeColor = UiTheme.Text, BorderStyle = BorderStyle.FixedSingle,
            Font = UiTheme.Font(10f), TextAlign = HorizontalAlignment.Center,
        };
        _fpsNumeric.ValueChanged += (_, _) => OnControlSettingChanged();
        left.Controls.Add(_fpsNumeric);
        AddLabel(left, "帧/秒", 112, 233, 60, 22, 9f, FontStyle.Regular, UiTheme.Muted);

        AddLabel(left, "JPEG 画质", 190, 203, 160, 22, 10f, FontStyle.Bold, UiTheme.Text);
        _qualityTrack = new TrackBar
        {
            Location = new Point(181, 226), Size = new Size(188, 32), Minimum = 35, Maximum = 95, Value = 62,
            TickStyle = TickStyle.None, BackColor = UiTheme.Card, LargeChange = 10, SmallChange = 1,
            AutoSize = false,
        };
        _qualityTrack.ValueChanged += (_, _) => OnControlSettingChanged();
        left.Controls.Add(_qualityTrack);
        _qualityValue = AddLabel(left, "62", 376, 233, 38, 22, 10f, FontStyle.Bold, UiTheme.Accent, ContentAlignment.MiddleRight);

        _cursorCheck = new CheckBox
        {
            Text = "在画面中显示电脑鼠标指针", Location = new Point(22, 273), Size = new Size(388, 24),
            ForeColor = UiTheme.Text, BackColor = UiTheme.Card, FlatStyle = FlatStyle.Flat, AutoSize = false,
        };
        _cursorCheck.FlatAppearance.BorderColor = UiTheme.Dim;
        _cursorCheck.CheckedChanged += (_, _) => OnControlSettingChanged();
        left.Controls.Add(_cursorCheck);
        _inputCheck = new CheckBox
        {
            Text = "允许手机轻触操作电脑（实验性，默认关闭）", Location = new Point(22, 301), Size = new Size(388, 24),
            ForeColor = UiTheme.Text, BackColor = UiTheme.Card, FlatStyle = FlatStyle.Flat, AutoSize = false,
        };
        _inputCheck.FlatAppearance.BorderColor = UiTheme.Dim;
        _inputCheck.CheckedChanged += (_, _) => OnControlSettingChanged();
        left.Controls.Add(_inputCheck);
        AddDivider(left, 338);

        AddLabel(left, "手机配对地址", 22, 352, 250, 22, 10f, FontStyle.Bold, UiTheme.Text);
        _urlTextBox = new TextBox
        {
            Location = new Point(22, 379), Size = new Size(318, 30), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle,
            BackColor = UiTheme.Input, ForeColor = Color.FromArgb(165, 243, 252), Font = new Font("Consolas", 10f),
            ShortcutsEnabled = true, TabStop = false,
        };
        left.Controls.Add(_urlTextBox);
        _copyButton = UiTheme.MakeButton("复制", small: true);
        _copyButton.Location = new Point(350, 376);
        _copyButton.Size = new Size(60, 34);
        _copyButton.Click += (_, _) => CopyAddress();
        left.Controls.Add(_copyButton);
        AddLabel(left, "在手机浏览器打开这个地址；或打开已安装的 Lumia 副屏 App。", 22, 413, 388, 20, 8.5f, FontStyle.Regular, UiTheme.Muted);

        _toggleButton = UiTheme.MakeButton("停止副屏", accent: true);
        _toggleButton.Location = new Point(22, 451);
        _toggleButton.Size = new Size(388, 45);
        _toggleButton.Click += async (_, _) => await OnToggleServiceAsync();
        left.Controls.Add(_toggleButton);
        _previewButton = UiTheme.MakeButton("在电脑浏览器中预览画面", small: true);
        _previewButton.Location = new Point(22, 508);
        _previewButton.Size = new Size(210, 32);
        _previewButton.Click += (_, _) => OpenPreviewInBrowser();
        left.Controls.Add(_previewButton);
        _logLine = AddLabel(left, "", 244, 511, 166, 28, 8.5f, FontStyle.Regular, UiTheme.Muted, ContentAlignment.MiddleRight);
        _logLine.AutoEllipsis = true;
        _logLine.Text = "准备启动…";

        _toolTip.SetToolTip(_inputCheck, "开启后，在手机画面上轻触或滑动会把鼠标点击发送回电脑。仅在可信网络中使用。");
        _toolTip.SetToolTip(_sourceCombo, "窗口投射：选择主屏或电脑窗口（原有功能）。扩展显示器：选择虚拟屏，把手机当作第二扩展屏。");
        _toolTip.SetToolTip(_scaleButton, "点击切换虚拟屏的 Windows 显示缩放：100% → 125% → 150% → 175% → 200%");
        _toolTip.SetToolTip(_copyButton, "复制包含配对码的完整地址。");

        // Right: live preview and telemetry
        AddLabel(right, "实时预览", 22, 18, 200, 22, 10f, FontStyle.Bold, UiTheme.Text);
        _geometryLabel = AddLabel(right, "720 × 1280", 336, 19, 218, 22, 9f, FontStyle.Regular, UiTheme.Muted, ContentAlignment.MiddleRight);

        var previewFrame = new Panel
        {
            Location = new Point(22, 52), Size = new Size(532, 392), BackColor = UiTheme.Preview,
            Padding = Padding.Empty,
        };
        previewFrame.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(33, 50, 73), 1);
            e.Graphics.DrawRectangle(pen, 0, 0, previewFrame.Width - 1, previewFrame.Height - 1);
        };
        right.Controls.Add(previewFrame);
        _preview = new PictureBox
        {
            Location = new Point(1, 1), Size = new Size(530, 390), BackColor = UiTheme.Preview,
            SizeMode = PictureBoxSizeMode.Zoom, TabStop = false,
        };
        previewFrame.Controls.Add(_preview);
        _previewEmpty = new Label
        {
            Text = "等待第一帧画面…", Font = UiTheme.Font(10f), ForeColor = UiTheme.Muted,
            BackColor = UiTheme.Preview, TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(1, 165), Size = new Size(530, 34),
        };
        previewFrame.Controls.Add(_previewEmpty);
        _previewEmpty.BringToFront();

        _statsLine = AddLabel(right, "0.0 fps   ·   已发送 0 帧   ·   0 个观看端", 22, 459, 532, 26, 10.5f, FontStyle.Bold, UiTheme.Text);
        _connectionLine = AddLabel(right, "等待手机连接", 22, 491, 532, 24, 9.5f, FontStyle.Regular, UiTheme.Muted);
        _connectionLine.AutoEllipsis = true;
        _errorLine = AddLabel(right, "配对码保护已开启", 22, 520, 532, 22, 9f, FontStyle.Regular, UiTheme.Muted);
        _errorLine.AutoEllipsis = true;
        _networkLine = AddLabel(right, "", 22, 545, 532, 20, 8.5f, FontStyle.Regular, UiTheme.Dim);

        // Footer
        var footer = new Label
        {
            Text = "仅局域网可访问  ·  每次画面均带配对码校验  ·  建议让手机与电脑连接同一个 Wi-Fi",
            Font = UiTheme.Font(8.5f), ForeColor = UiTheme.Dim, BackColor = UiTheme.Background,
            Location = new Point(26, 686), Size = new Size(1024, 20), TextAlign = ContentAlignment.MiddleLeft,
        };
        Controls.Add(footer);
    }

    private static Label AddLabel(Control parent, string text, int x, int y, int w, int h,
        float size, FontStyle style, Color color, ContentAlignment align = ContentAlignment.MiddleLeft)
    {
        var label = new Label
        {
            Text = text, Location = new Point(x, y), Size = new Size(w, h), AutoSize = false,
            Font = UiTheme.Font(size, style), ForeColor = color, BackColor = parent.BackColor,
            TextAlign = align, UseMnemonic = false,
        };
        parent.Controls.Add(label);
        return label;
    }

    private static void AddDivider(Control parent, int y)
    {
        parent.Controls.Add(new Panel { Location = new Point(22, y), Size = new Size(388, 1), BackColor = UiTheme.Divider });
    }

    private static void DrawComboItem(ComboBox combo, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var background = new SolidBrush(selected ? Color.FromArgb(17, 94, 119) : UiTheme.Input);
        e.Graphics.FillRectangle(background, e.Bounds);
        string text = combo.GetItemText(combo.Items[e.Index]);
        TextRenderer.DrawText(e.Graphics, text, combo.Font,
            new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height),
            UiTheme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void LoadSettingsIntoUi()
    {
        _loadingUi = true;
        try
        {
            string preferred = _settings.SourceKind is "window" or "display" ? _settings.SourceIdentity : "screen";
            RefreshSourceList(preferred, IntPtr.Zero);
            _orientationCombo.SelectedIndex = Math.Clamp(_settings.Orientation, 0, 2);
            _fpsNumeric.Value = Math.Clamp(_settings.Fps, 5, 30);
            _qualityTrack.Value = Math.Clamp(_settings.Quality, 35, 95);
            _qualityValue.Text = _qualityTrack.Value.ToString();
            _cursorCheck.Checked = _settings.ShowCursor;
            _inputCheck.Checked = _settings.InputEnabled;
            RefreshNetworkAddresses();
            _urlTextBox.Text = _accessUrl;
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private void RefreshNetworkAddresses()
    {
        _lanUrls.Clear();
        try
        {
            var candidates = new List<(int Priority, IPAddress Address)>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is not (NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet
                    or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
                    or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit)) continue;
                string descriptor = (ni.Name + " " + ni.Description).ToLowerInvariant();
                if (descriptor.Contains("vpn") || descriptor.Contains("radmin") || descriptor.Contains("tap-")
                    || descriptor.Contains("wintun") || descriptor.Contains("virtual") || descriptor.Contains("loopback")) continue;
                int priority = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1;
                foreach (var unicast in ni.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivateLanAddress(unicast.Address))
                    {
                        candidates.Add((priority, unicast.Address));
                    }
                }
            }
            foreach (var address in candidates.OrderBy(c => c.Priority).Select(c => c.Address).Distinct())
            {
                _lanUrls.Add(address.ToString());
            }
        }
        catch
        {
            // Keep the loopback hint below if enumeration fails.
        }
        if (_lanUrls.Count == 0) _lanUrls.Add("127.0.0.1");
        _accessUrl = $"http://{_lanUrls[0]}:{BridgeServer.DefaultPort}/?k={_settings.Token}";
    }

    private static bool IsPrivateLanAddress(IPAddress address)
    {
        byte[] b = address.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31));
    }

    private void RefreshSourceList(string? preferredKey = null, IntPtr preferredHandle = default)
    {
        var options = new List<SourceOption>
        {
            new()
            {
                Kind = SourceOptionKind.PrimaryScreen, Key = "screen", Title = "整个屏幕（主显示器）",
                ProcessName = "Desktop", Bounds = DisplayCatalog.PrimaryBounds,
            },
        };
        var extended = DisplayCatalog.GetScreens()
            .Where(screen => !screen.Primary)
            .OrderBy(screen => screen.Bounds.Left)
            .ThenBy(screen => screen.Bounds.Top)
            .ToList();
        foreach (var screen in extended)
        {
            options.Add(new SourceOption
            {
                Kind = SourceOptionKind.ExtendedDisplay,
                Key = "display:" + screen.DeviceName,
                Title = $"扩展显示器 · {screen.Bounds.Width} × {screen.Bounds.Height}（{DisplayCatalog.ShortName(screen.DeviceName)}）",
                ProcessName = "Display",
                Bounds = screen.Bounds,
                DisplayDeviceName = screen.DeviceName,
            });
        }
        if (extended.Count == 0)
        {
            // A selectable offer keeps the virtual-display setup discoverable
            // without taking away the original window-projection sources.
            options.Add(new SourceOption
            {
                Kind = SourceOptionKind.InstallVirtualDisplay,
                Key = "display:install",
                Title = "② 扩展显示器（点此安装虚拟显示驱动）",
                ProcessName = "Setup",
            });
        }
        foreach (var window in WindowCatalog.GetWindows())
        {
            options.Add(new SourceOption
            {
                Kind = SourceOptionKind.Window, Handle = window.Handle, Key = window.Key,
                Title = window.Title, ProcessName = window.ProcessName, Bounds = window.Bounds,
            });
        }

        int selected = 0;
        if (preferredKey is not null && preferredKey != "screen")
        {
            if (preferredHandle != IntPtr.Zero)
            {
                int byHandle = options.FindIndex(o => o.IsWindow && o.Handle == preferredHandle);
                if (byHandle > 0) selected = byHandle;
                else selected = options.FindIndex(o => o.Key == preferredKey);
            }
            else
            {
                selected = options.FindIndex(o => o.Key == preferredKey);
            }
            if (selected < 0)
            {
                // The virtual display device name can change after a reboot.
                // Prefer another extended display over falling back to primary.
                if (preferredKey.StartsWith("display:", StringComparison.Ordinal))
                {
                    selected = options.FindIndex(o => o.IsExtendedDisplay);
                }
                if (selected < 0) selected = 0;
            }
        }

        _sourceOptions.Clear();
        _sourceOptions.AddRange(options);
        _sourceCombo.BeginUpdate();
        _sourceCombo.Items.Clear();
        foreach (var option in _sourceOptions) _sourceCombo.Items.Add(option);
        _sourceCombo.SelectedIndex = Math.Clamp(selected, 0, _sourceOptions.Count - 1);
        _sourceCombo.EndUpdate();
    }

    private void OnRefreshSources()
    {
        var previous = _sourceCombo.SelectedItem as SourceOption;
        _loadingUi = true;
        try { RefreshSourceList(previous?.Key ?? "screen", previous is { IsWindow: true } ? previous.Handle : IntPtr.Zero); }
        finally { _loadingUi = false; }
        if (_sourceCombo.SelectedItem is not SourceOption refreshed || !refreshed.IsInstallOffer)
        {
            ApplyUiToRuntime();
        }
        _logMessage = "已刷新可投射的窗口和显示器列表";
    }

    private void OnSourceSelectionChanged()
    {
        if (_loadingUi) return;
        if (_sourceCombo.SelectedItem is SourceOption option && option.IsInstallOffer)
        {
            _ = OfferVirtualDisplayInstallAsync();
            return;
        }
        ApplyUiToRuntime();
    }

    private void OnControlSettingChanged()
    {
        if (_loadingUi) return;
        _qualityValue.Text = _qualityTrack.Value.ToString();
        ApplyUiToRuntime();
    }

    private CaptureSettings BuildSettingsFromUi()
    {
        if (_sourceCombo.SelectedItem is not SourceOption option || option.IsInstallOffer) return _currentSettings;
        OrientationMode orientation = _orientationCombo.SelectedIndex switch
        {
            1 => OrientationMode.Portrait,
            2 => OrientationMode.Landscape,
            _ => OrientationMode.FollowPhone,
        };
        bool sourceLandscape = option.Bounds.Width >= option.Bounds.Height;
        if (option.IsWindow && NativeMethods.IsWindow(option.Handle) && NativeMethods.GetWindowRect(option.Handle, out var rect))
        {
            sourceLandscape = rect.Width >= rect.Height;
        }
        bool landscape = orientation switch
        {
            OrientationMode.Portrait => false,
            OrientationMode.Landscape => true,
            _ => _server.ClientLandscape ?? sourceLandscape,
        };
        CaptureSourceKind sourceKind = option.Kind switch
        {
            SourceOptionKind.Window => CaptureSourceKind.Window,
            SourceOptionKind.ExtendedDisplay => CaptureSourceKind.ExtendedDisplay,
            _ => CaptureSourceKind.PrimaryScreen,
        };
        return new CaptureSettings(
            sourceKind, option.Handle, option.DisplayDeviceName, orientation, landscape,
            (int)_fpsNumeric.Value, _qualityTrack.Value, _cursorCheck.Checked, _inputCheck.Checked);
    }

    private void ApplyUiToRuntime()
    {
        if (_loadingUi || _sourceCombo is null) return;
        if (_sourceCombo.SelectedItem is not SourceOption selected || selected.IsInstallOffer) return;
        var next = BuildSettingsFromUi();
        _currentSettings = next;
        _capture.UpdateSettings(next);
        _settings.SourceKind = next.SourceKind switch
        {
            CaptureSourceKind.Window => "window",
            CaptureSourceKind.ExtendedDisplay => "display",
            _ => "screen",
        };
        _settings.SourceIdentity = selected.Key;
        _sourceDisplayName = selected.Title;
        _appliedSourceKey = selected.Key;
        _appliedSourceHandle = selected.Handle;
        _settings.Orientation = (int)next.Orientation;
        _settings.Fps = next.MaxFps;
        _settings.Quality = next.JpegQuality;
        _settings.ShowCursor = next.ShowCursor;
        _settings.InputEnabled = next.InputEnabled;
        if (selected.IsExtendedDisplay &&
            (string.Equals(selected.DisplayDeviceName, _settings.VirtualDisplayDeviceName, StringComparison.OrdinalIgnoreCase) ||
             (selected.Bounds.Width == 720 && selected.Bounds.Height == 1280)))
        {
            _settings.VirtualDisplayDeviceName = selected.DisplayDeviceName;
        }
        UpdateDisplayScaleButton();
    }

    private static readonly int[] DisplayScaleSteps = [100, 125, 150, 175, 200];

    private bool IsVirtualDisplaySelected(out SourceOption option)
    {
        option = null!;
        if (_sourceCombo.SelectedItem is not SourceOption selected) return false;
        if (!selected.IsExtendedDisplay) return false;
        bool knownVirtual = !string.IsNullOrEmpty(_settings.VirtualDisplayDeviceName) &&
            string.Equals(selected.DisplayDeviceName, _settings.VirtualDisplayDeviceName, StringComparison.OrdinalIgnoreCase);
        bool defaultShape = selected.Bounds.Width == 720 && selected.Bounds.Height == 1280;
        if (!knownVirtual && !defaultShape) return false;
        option = selected;
        return true;
    }

    private void UpdateDisplayScaleButton()
    {
        if (_scaleButton is null) return;
        bool show = IsVirtualDisplaySelected(out _);
        _scaleButton.Visible = show;
        if (show) _scaleButton.Text = $"缩放 {_settings.DisplayScale}%";
    }

    private async Task OnDisplayScaleClickedAsync()
    {
        if (_changingDisplayScale || !IsVirtualDisplaySelected(out var option)) return;
        int index = Array.IndexOf(DisplayScaleSteps, _settings.DisplayScale);
        int next = index < 0 ? 150 : DisplayScaleSteps[(index + 1) % DisplayScaleSteps.Length];
        _changingDisplayScale = true;
        _scaleButton.Enabled = false;
        _scaleButton.Text = "正在调整…";
        try
        {
            var result = await DisplayScaleService.SetAsync(option.DisplayDeviceName, next);
            if (!result.Success)
            {
                MessageBox.Show(this, "调整扩展屏缩放失败：\n\n" + result.Message,
                    "扩展显示器缩放", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _settings.DisplayScale = next;
            _logMessage = $"扩展屏缩放已设为 {next}%";
            _loadingUi = true;
            try { RefreshSourceList(option.Key, IntPtr.Zero); }
            finally { _loadingUi = false; }
            ApplyUiToRuntime();
            UpdateStatusUi();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "调整扩展屏缩放失败：\n\n" + ex.Message,
                "扩展显示器缩放", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _scaleButton.Enabled = true;
            _changingDisplayScale = false;
            UpdateDisplayScaleButton();
        }
    }

    private async Task OfferVirtualDisplayInstallAsync()
    {
        if (_installingDisplay) return;
        var answer = MessageBox.Show(this,
            "「扩展显示器」需要先安装一次性的虚拟显示驱动。\n\n" +
            "驱动：Virtual Display Driver（开源，MIT 许可，已签名）\n" +
            "随本软件附带；安装需要管理员权限，Windows 会弹出 UAC 确认。\n\n" +
            "安装只追加一块 720 × 1280 的虚拟显示器，不会改动你原有的窗口投射设置。\n\n" +
            "现在安装并启用「扩展显示器」吗？",
            "启用扩展显示器", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
        if (answer != DialogResult.Yes)
        {
            RestoreAppliedSourceSelection();
            return;
        }
        await InstallVirtualDisplayAsync();
    }

    private void RestoreAppliedSourceSelection()
    {
        _loadingUi = true;
        try { RefreshSourceList(_appliedSourceKey, _appliedSourceHandle); }
        finally { _loadingUi = false; }
    }

    private async Task InstallVirtualDisplayAsync()
    {
        if (_installingDisplay) return;
        _installingDisplay = true;
        var existingDisplays = DisplayCatalog.GetScreens().Select(screen => screen.DeviceName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var previousCursor = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        _sourceCombo.Enabled = false;
        _refreshButton.Enabled = false;
        _logMessage = "正在安装虚拟显示驱动（请在弹出的 UAC 窗口点“是”）…";
        UpdateStatusUi();
        try
        {
            var result = await VirtualDisplayInstaller.InstallAsync();
            if (!result.Success)
            {
                RestoreAppliedSourceSelection();
                _logMessage = "虚拟显示驱动安装未完成";
                MessageBox.Show(this, "虚拟显示驱动未安装成功。\n\n" + result.Message,
                    "扩展显示器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Screen? added = null;
            for (int attempt = 0; attempt < 20 && added is null; attempt++)
            {
                added = FindNewPortraitDisplay(existingDisplays);
                if (added is null) await Task.Delay(400);
            }

            if (added is null)
            {
                RestoreAppliedSourceSelection();
                _logMessage = "驱动已安装，等待 Windows 启用虚拟屏";
                MessageBox.Show(this,
                    "驱动已经安装，但 Windows 还没有启用新的虚拟显示器。\n\n" +
                    "请打开 Windows“设置 → 系统 → 显示”，确认虚拟屏（VDD by MTT）已设置为“扩展这些显示器”，" +
                    "然后回到本软件点“刷新”并在显示来源里选择它。\n\n" +
                    "为保留你原有的屏幕配置，本软件不会自动切换投影模式或改动现有布局。",
                    "扩展显示器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _settings.VirtualDisplayDeviceName = added.DeviceName;
            var scaleResult = await DisplayScaleService.SetAsync(added.DeviceName, _settings.DisplayScale);
            if (!scaleResult.Success)
            {
                _logMessage = "已添加虚拟屏；缩放由 Windows 保持默认（" + scaleResult.Message + "）";
            }

            _loadingUi = true;
            try { RefreshSourceList("display:" + added.DeviceName, IntPtr.Zero); }
            finally { _loadingUi = false; }
            ApplyUiToRuntime();
            _logMessage = "扩展显示器已添加并选中：" + _sourceDisplayName;
            MessageBox.Show(this,
                "扩展显示器已添加并选中。\n\n" +
                "现在可以把任意窗口拖到这块“扩展显示器”，手机显示的就是它；原来的窗口投射和已有主显示器保持不变。\n\n" +
                "如果排列不对，可以在 Windows“显示设置”里调整虚拟屏的位置（建议放在已有的两块屏幕之后）。",
                "扩展显示器", MessageBoxButtons.OK, MessageBoxIcon.Information);
            UpdateStatusUi();
        }
        catch (Exception ex)
        {
            RestoreAppliedSourceSelection();
            _logMessage = "安装扩展显示器时出错";
            MessageBox.Show(this, "安装扩展显示器失败：\n\n" + ex.Message,
                "扩展显示器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _sourceCombo.Enabled = true;
            _refreshButton.Enabled = true;
            Cursor.Current = previousCursor;
            _installingDisplay = false;
        }
    }

    private static Screen? FindNewPortraitDisplay(HashSet<string> existing)
    {
        return DisplayCatalog.GetScreens().FirstOrDefault(screen =>
            !screen.Primary && !existing.Contains(screen.DeviceName) &&
            screen.Bounds.Width == 720 && screen.Bounds.Height == 1280);
    }

    private void OnClientStateChanged()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(ApplyUiToRuntime)); } catch { }
    }

    private BridgeStatus BuildServerStatus()
    {
        var latest = _hub.Latest;
        var geometry = _capture.LastOutputGeometry;
        return new BridgeStatus
        {
            App = "LumiaSecondScreen",
            Version = "1.0.0",
            Sequence = latest?.Sequence ?? 0,
            Width = latest?.Width ?? geometry.Width,
            Height = latest?.Height ?? geometry.Height,
            Landscape = latest?.Height > 0 ? latest.Width > latest.Height : geometry.Landscape,
            Source = _sourceDisplayName,
            Fps = Math.Round(_fps, 1),
            LastCaptureMs = latest?.CaptureMilliseconds ?? 0,
            InputEnabled = _currentSettings.InputEnabled,
            LastError = _lastError,
        };
    }

    private void StartService()
    {
        if (_running) return;
        ApplyUiToRuntime();
        try
        {
            _server.Start();
            StartRelay();
            _captureCts = new CancellationTokenSource();
            _captureTask = Task.Run(() => CaptureLoopAsync(_captureCts.Token));
            _running = true;
            _lastError = null;
            _lastStatsTick = 0;
            _logMessage = "副屏已启动，等待手机连接";
        }
        catch (Exception ex)
        {
            StopRelay();
            try { _server.StopAsync().Wait(1200); } catch { }
            _captureCts?.Dispose();
            _captureCts = null;
            _running = false;
            _lastError = ex.Message;
            _logMessage = "启动失败";
            MessageBox.Show(this, "副屏服务启动失败：\r\n\r\n" + ex.Message +
                "\r\n\r\n请确认 TCP 端口 47890 没有被其他程序占用。", "Lumia 副屏",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        UpdateRunningUi();
    }

    private async Task StopServiceAsync()
    {
        if (!_running) return;
        _running = false;
        UpdateRunningUi();
        try
        {
            _captureCts?.Cancel();
            _injector.Release();
            StopRelay();
            await _server.StopAsync().ConfigureAwait(true);
            if (_captureTask is not null)
            {
                try { await _captureTask.ConfigureAwait(true); } catch (OperationCanceledException) { }
            }
        }
        catch (Exception ex)
        {
            _logMessage = "停止服务时出现异常：" + ex.Message;
        }
        finally
        {
            _captureCts?.Dispose();
            _captureCts = null;
            _captureTask = null;
            _logMessage = "副屏已停止";
            UpdateRunningUi();
        }
    }

    private async Task OnToggleServiceAsync()
    {
        _toggleButton.Enabled = false;
        try
        {
            if (_running) await StopServiceAsync();
            else StartService();
        }
        finally
        {
            _toggleButton.Enabled = true;
            UpdateStatusUi();
        }
    }

    private void UpdateRunningUi()
    {
        if (_toggleButton is null) return;
        _toggleButton.Text = _running ? "停止副屏" : "启动副屏";
        _toggleButton.BackColor = _running ? Color.FromArgb(33, 48, 70) : UiTheme.Accent;
        _toggleButton.ForeColor = _running ? UiTheme.Text : UiTheme.AccentText;
        _toggleButton.FlatAppearance.BorderSize = _running ? 1 : 0;
        _toggleButton.FlatAppearance.BorderColor = Color.FromArgb(52, 73, 103);
        _toggleButton.FlatAppearance.MouseOverBackColor = _running ? Color.FromArgb(44, 64, 92) : Color.FromArgb(103, 232, 249);
    }

    private async Task CaptureLoopAsync(CancellationToken cancellationToken)
    {
        ulong lastHash = 0;
        bool hasLastHash = false;
        long lastBroadcastTick = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            long start = Stopwatch.GetTimestamp();
            var settings = _currentSettings;
            CaptureResult result;
            long captureStart = Stopwatch.GetTimestamp();
            try
            {
                _capture.UpdateSettings(settings);
                result = _capture.Capture();
            }
            catch (Exception ex)
            {
                result = new CaptureResult { Error = "采集线程异常：" + ex.Message };
            }
            double captureMs = (Stopwatch.GetTimestamp() - captureStart) * 1000.0 / Stopwatch.Frequency;

            if (result.Frame is CaptureFrame frame)
            {
                if (_lastError is not null) _lastError = null;
                ulong hash = Fnv1a(frame.Jpeg);
                long now = Environment.TickCount64;
                bool changed = !hasLastHash || hash != lastHash || now - lastBroadcastTick >= 1000;
                if (changed)
                {
                    long sequence = Interlocked.Increment(ref _outgoingSequence);
                    _hub.Publish(new FramePacket
                    {
                        Sequence = sequence, Jpeg = frame.Jpeg, Width = frame.OutputWidth, Height = frame.OutputHeight,
                        TimestampUtc = DateTime.UtcNow, CaptureMilliseconds = captureMs,
                    });
                    lastHash = hash;
                    hasLastHash = true;
                    lastBroadcastTick = now;
                }
            }
            else if (result.Error is not null)
            {
                if (!string.Equals(_lastError, result.Error, StringComparison.Ordinal))
                {
                    _lastError = result.Error;
                    _logMessage = result.Error;
                }
            }

            int fps = Math.Clamp(settings.MaxFps, 5, 30);
            int budgetMs = 1000 / fps;
            double elapsedMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            int delay = Math.Max(2, (int)Math.Ceiling(budgetMs - elapsedMs));
            try { await Task.Delay(delay, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static ulong Fnv1a(byte[] data)
    {
        ulong hash = 14695981039346656037UL;
        unchecked
        {
            foreach (byte b in data)
            {
                hash ^= b;
                hash *= 1099511628211UL;
            }
        }
        return hash;
    }

    private void UpdateStatusUi()
    {
        if (IsDisposed) return;
        var latest = _hub.Latest;
        long now = Environment.TickCount64;
        if (latest is not null)
        {
            if (latest.Sequence != _previewSequence)
            {
                _previewSequence = latest.Sequence;
                _lastFrameSeenTick = now;
                try
                {
                    using var memory = new MemoryStream(latest.Jpeg);
                    using var decoded = Image.FromStream(memory);
                    var bitmap = new Bitmap(decoded);
                    var old = _preview.Image;
                    _preview.Image = bitmap;
                    old?.Dispose();
                    _previewEmpty.Visible = false;
                }
                catch
                {
                    // A malformed preview frame must never take down the UI timer.
                }
            }
            string direction = latest.Width > latest.Height ? "横屏" : "竖屏";
            _geometryLabel.Text = $"{latest.Width} × {latest.Height}  ·  {direction}";
        }

        if (_lastStatsTick == 0)
        {
            _lastStatsTick = now;
            _lastStatsSequence = latest?.Sequence ?? 0;
        }
        else if (now - _lastStatsTick >= 450)
        {
            long seq = latest?.Sequence ?? 0;
            _fps = (seq - _lastStatsSequence) * 1000.0 / (now - _lastStatsTick);
            _lastStatsSequence = seq;
            _lastStatsTick = now;
        }
        if (!_running || now - _lastFrameSeenTick > 1800) _fps = 0;

        long shownSequence = latest?.Sequence ?? 0;
        int viewerCount = _server.ViewerCount;
        _statsLine.Text = $"{_fps:0.0} fps   ·   已发送 {shownSequence} 帧   ·   {viewerCount} 个观看端   ·   手机拉取 {_server.SnapshotRequestFps:0.0} fps";

        if (_running && viewerCount > 0 && latest is not null)
        {
            _statusPill.Text = "●  手机已连接";
            _statusPill.ForeColor = UiTheme.Success;
            _statusPill.BackColor = UiTheme.SuccessBack;
            _statusPill.BorderColor = Color.FromArgb(27, 110, 91);
            string via = _relayPython is not null ? "局域网" : (_server.LastClientRemote ?? "局域网");
            _connectionLine.Text = $"手机已连接  ·  {via}  ·  {_currentSettings.MaxFps} fps / 画质 {_currentSettings.JpegQuality}";
            _connectionLine.ForeColor = UiTheme.Success;
        }
        else if (_running)
        {
            _statusPill.Text = "●  等待手机连接";
            _statusPill.ForeColor = UiTheme.Accent;
            _statusPill.BackColor = UiTheme.InfoBack;
            _statusPill.BorderColor = Color.FromArgb(34, 86, 110);
            _connectionLine.Text = "等待手机连接 · 请用手机打开上面的配对地址";
            _connectionLine.ForeColor = UiTheme.Muted;
        }
        else
        {
            _statusPill.Text = "●  服务已停止";
            _statusPill.ForeColor = UiTheme.Muted;
            _statusPill.BackColor = UiTheme.StoppedBack;
            _statusPill.BorderColor = Color.FromArgb(69, 82, 104);
            _connectionLine.Text = "副屏服务已停止";
            _connectionLine.ForeColor = UiTheme.Muted;
        }

        if (!string.IsNullOrEmpty(_lastError))
        {
            _errorLine.Text = "采集提示：" + _lastError;
            _errorLine.ForeColor = UiTheme.Warning;
        }
        else if (!_running)
        {
            _errorLine.Text = "点击「启动副屏」即可继续";
            _errorLine.ForeColor = UiTheme.Muted;
        }
        else if (_currentSettings.InputEnabled)
        {
            _errorLine.Text = "触控回传已开启 · 在手机画面上轻触即可点击电脑";
            _errorLine.ForeColor = UiTheme.Accent;
        }
        else
        {
            _errorLine.Text = "仅显示画面 · 配对码保护已开启 · 触控回传可手动开启";
            _errorLine.ForeColor = UiTheme.Muted;
        }

        string transport = _relayPython is not null ? "LAN 转发" : "自动发现";
        _networkLine.Text = $"监听 0.0.0.0:{_server.Port}  ·  {transport}  ·  来源：{_sourceDisplayName}";
        _logLine.Text = string.IsNullOrEmpty(_logMessage) ? "" : _logMessage;
        _urlTextBox.Text = _accessUrl;
        if (!_running && _toggleButton.Enabled)
        {
            // Keep state label responsive without disturbing focus or button hover.
        }
    }

    private void CopyAddress()
    {
        try
        {
            Clipboard.SetText(_accessUrl);
            _logMessage = "已复制配对地址";
        }
        catch
        {
            _logMessage = "复制失败，请手动选择地址";
        }
        UpdateStatusUi();
    }

    private static string? FindRelayPython(AppSettings settings)
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "bridge_relay.py"))) return null;
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.RelayPython)) candidates.Add(settings.RelayPython);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(local, "Python", "pythoncore-3.14-64", "python.exe"));
        candidates.Add(Path.Combine(local, "Python", "pythoncore-3.12-64", "python.exe"));
        candidates.Add(Path.Combine(local, "Programs", "Python", "Python312", "python.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    private void StartRelay()
    {
        if (_relayPython is null) return;
        string script = Path.Combine(AppContext.BaseDirectory, "bridge_relay.py");
        var startInfo = new ProcessStartInfo
        {
            FileName = _relayPython,
            Arguments = $"\"{script}\" --listen-port {BridgeServer.DefaultPort} --upstream-port {BridgeServer.InternalPort}",
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 LAN 转发器");
        if (process.WaitForExit(600))
        {
            string detail = "";
            try { detail = process.StandardError.ReadToEnd().Trim(); } catch { }
            process.Dispose();
            throw new InvalidOperationException("LAN 转发器启动失败" + (detail.Length > 0 ? "：" + detail : "，外部端口可能被占用"));
        }
        _relayProcess = process;
    }

    private void StopRelay()
    {
        var process = _relayProcess;
        _relayProcess = null;
        if (process is null) return;
        try
        {
            if (!process.HasExited) process.Kill(true);
            process.WaitForExit(1000);
        }
        catch { }
        finally { process.Dispose(); }
    }

    private void OpenPreviewInBrowser()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_accessUrl) { UseShellExecute = true });
            _logMessage = "已打开本机预览";
        }
        catch (Exception ex)
        {
            _logMessage = "无法打开浏览器：" + ex.Message;
        }
    }

    private void SetupTray()
    {
        _trayMenu = new ContextMenuStrip();
        var showItem = new ToolStripMenuItem("显示 Lumia 副屏窗口");
        showItem.Click += (_, _) => ShowFromTray();
        var exitItem = new ToolStripMenuItem("彻底退出副屏");
        exitItem.Click += (_, _) =>
        {
            _allowExit = true;
            Close();
        };
        _trayMenu.Items.Add(showItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(exitItem);
        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Lumia 副屏",
            ContextMenuStrip = _trayMenu,
            Visible = true,
        };
        _trayIcon.DoubleClick += (_, _) => ShowFromTray();
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            try
            {
                _trayIcon?.ShowBalloonTip(1800, "Lumia 副屏仍在运行",
                    "副屏服务没有停止。双击托盘图标可以重新打开窗口；右键托盘图标可彻底退出。", ToolTipIcon.Info);
            }
            catch { }
            return;
        }
        _trayIcon?.Dispose();
        _trayMenu?.Dispose();
        _uiTimer.Stop();
        try { _formCts.Cancel(); } catch { }
        _captureCts?.Cancel();
        _injector.Release();
        StopRelay();
        try { _server.StopAsync().Wait(1600); } catch { }
        try { _captureTask?.Wait(900); } catch { }
        try { _settings.Save(); } catch { }
        try
        {
            var old = _preview.Image;
            _preview.Image = null;
            old?.Dispose();
        }
        catch { }
        _capture.Dispose();
        VirtualDisplayPowerService.Set(false, message => { });
        _uiTimer.Dispose();
        _toolTip.Dispose();
        _formCts.Dispose();
        base.OnFormClosing(e);
    }
}
