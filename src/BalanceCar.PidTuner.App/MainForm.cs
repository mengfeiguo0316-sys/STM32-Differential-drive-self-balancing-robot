using System.Drawing;
using System.Globalization;
using System.IO.Ports;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using BalanceCar.PidTuner.App;
using BalanceCar.PidTuner.Core.Diagnostics;
using BalanceCar.PidTuner.Core.Protocol;
using BalanceCar.PidTuner.Core.Session;
using BalanceCar.PidTuner.Transport;
using BalanceCar.PidTuner.Ui;

namespace BalanceCar.PidTuner;

/// <summary>
/// 主界面：顶部连接栏；左侧按控制环分页的参数区；右侧接收数据；底部收发日志。
/// 串口/BLE 都在后台，UI 只通过 Post 更新。协议层（TunerSession）与界面无关。
/// </summary>
public sealed class MainForm : Form
{
    // get 的回复在 9600 下约 170 ms（38400 下约 45 ms）；留足余量，避免蓝牙抖动误判超时。
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMilliseconds(1500);
    private const int MaxLogEntries = 2000;
    private const int MaxRxLines = 800;

    private static readonly Color OkColor = Color.FromArgb(22, 132, 60);
    private static readonly Color ErrColor = Color.FromArgb(190, 36, 36);
    private static readonly Color WarnColor = Color.FromArgb(186, 112, 0);
    private static readonly Color MutedColor = Color.FromArgb(105, 105, 105);
    private static readonly Color TextColor = Color.FromArgb(48, 48, 48);
    private static readonly Color CardColor = Color.White;
    private static readonly Color PageColor = Color.FromArgb(246, 247, 249);

    private readonly TunerSession _session = new();
    private readonly SerialTransport _serial = new();
    private readonly BleTransport _ble = new();
    private readonly List<Control> _serialControls = new();
    private readonly List<Control> _bleControls = new();
    private readonly List<Control> _topOrder = new();
    private FlowLayoutPanel _topFlow;
    private readonly List<ParameterRow> _rows = new();
    private readonly Dictionary<string, ParameterRow> _rowsByKey = new(StringComparer.Ordinal);
    private readonly List<LogEntry> _log = new();
    private readonly List<PortItem> _portItems = new();
    private readonly ToolTip _toolTip = new();

    private AppSettings _settings = new();
    private bool _busy;
    private bool _closing;
    private bool _suppressEditorEvents;
    private bool _bleMode;
    private bool _scanning;
    private DateTime _connectedAtUtc = DateTime.MinValue;
    private bool _noDataHintShown;
    private IReadOnlyList<BleDeviceInfo> _bleDevices = Array.Empty<BleDeviceInfo>();

    private ComboBox _modeCombo;
    private ComboBox _portCombo;
    private ComboBox _baudCombo;
    private ComboBox _dataBitsCombo;
    private ComboBox _parityCombo;
    private ComboBox _stopBitsCombo;
    private ComboBox _bleDeviceCombo;
    private Button _refreshButton;
    private Button _scanButton;
    private Button _diagButton;
    private Button _connectButton;
    private Label _statusLabel;

    // 遥控页
    private TabControl _tabs;
    private TabPage _remoteTab;
    private JoystickPad _joystick;
    private System.Windows.Forms.Timer _remoteTimer;
    private Button _remoteStartButton;
    private Button _remoteStopButton;
    private TrackBar _speedLimitBar;
    private TrackBar _turnLimitBar;
    private Label _speedLimitLabel;
    private Label _turnLimitLabel;
    private Label _remoteStatusLabel;
    private CheckBox _remoteStopOnBlur;
    private bool _remoteEnabled;
    private bool _remoteBusy;
    private bool _remoteSentOnce;
    private float _lastSpeed;
    private float _lastTurn;

    private Button _readAllButton;
    private Button _defaultsButton;
    private Button _saveButton;
    private Button _loadButton;
    private Label _commandStatusLabel;

    private ListBox _rxList;
    private Button _rxClearButton;
    private CheckBox _rxPauseCheck;

    private SplitContainer _mainSplit;
    private SplitContainer _workSplit;

    private RadioButton _textRadio;
    private RadioButton _hexRadio;
    private CheckBox _pauseScrollCheck;
    private Button _clearLogButton;
    private Button _exportLogButton;
    private ListView _logList;

    private System.Windows.Forms.Timer _uiTimer;

    private IByteTransport ActiveTransport => _bleMode ? _ble : (IByteTransport)_serial;

    public MainForm()
    {
        _settings = AppSettingsStore.Load();
        InitializeComponent();
        WireTransports();
        WireSession();

        _session.WriteBytes = WriteToActiveTransport;

        _uiTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _uiTimer.Tick += OnUiTimerTick;
        _uiTimer.Start();

        FormClosing += OnFormClosing;
    }

    // ======================================================================
    // 界面
    // ======================================================================

    private void InitializeComponent()
    {
        SuspendLayout();

        Text = "Balance_car PID 调参";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1080, 680);
        Size = new Size(1320, 820);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = PageColor;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = PageColor,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        root.Controls.Add(BuildTopBar(), 0, 0);

        var mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
            BackColor = PageColor,
        };
        _mainSplit = mainSplit;
        mainSplit.Panel1.Controls.Add(BuildWorkPanel());
        mainSplit.Panel2.Controls.Add(BuildLogPanel());
        root.Controls.Add(mainSplit, 0, 1);

        Controls.Add(root);

        ApplySettings();
        RefreshPorts();

        _remoteTimer = new System.Windows.Forms.Timer { Interval = 50 };
        _remoteTimer.Tick += OnRemoteTimerTick;

        ResumeLayout(true);

        Load += (_, _) =>
        {
            PerformLayout();
            SetSplitterDistance(_mainSplit, vertical: false, desiredFirst: _mainSplit.Height - 260, minSecond: 140);
            SetSplitterDistance(
                _workSplit,
                vertical: true,
                desiredFirst: Math.Clamp((int)((_workSplit?.Width ?? 1200) * 0.44), 460, 840),
                minSecond: 300);
            UpdateLogColumnWidths();
        };
    }

    private Control BuildTopBar()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = CardColor,
            Padding = new Padding(12, 8, 12, 8),
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = CardColor,
        };

        flow.Controls.Add(MakeLabel("连接方式"));
        _modeCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 110,
            Margin = new Padding(2, 3, 12, 3),
        };
        _modeCombo.Items.AddRange(new object[] { "蓝牙 (BLE)", "串口 (COM)" });
        _modeCombo.SelectedIndexChanged += async (_, _) => await OnModeChangedAsync();
        flow.Controls.Add(_modeCombo);

        // ---- 串口模式控件 ----
        Control comLabel = MakeLabel("COM");
        _serialControls.Add(comLabel);
        flow.Controls.Add(comLabel);

        _portCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 190,
            Margin = new Padding(2, 3, 6, 3),
        };
        _serialControls.Add(_portCombo);
        flow.Controls.Add(_portCombo);

        _refreshButton = MakeButton("刷新", 56, (_, _) => RefreshPorts());
        _serialControls.Add(_refreshButton);
        flow.Controls.Add(_refreshButton);

        Control baudLabel = MakeLabel("波特率");
        _serialControls.Add(baudLabel);
        flow.Controls.Add(baudLabel);

        _baudCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDown,
            Width = 84,
            Margin = new Padding(2, 3, 8, 3),
        };
        _baudCombo.Items.AddRange(new object[] { "9600", "19200", "38400", "57600", "115200", "230400", "460800" });
        _toolTip.SetToolTip(_baudCombo, "必须与模块 UART、固件 USART3 一致。当前按 230400 配置。");
        _serialControls.Add(_baudCombo);
        flow.Controls.Add(_baudCombo);

        Control dataBitsLabel = MakeLabel("数据位");
        _serialControls.Add(dataBitsLabel);
        flow.Controls.Add(dataBitsLabel);

        _dataBitsCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 52,
            Margin = new Padding(2, 3, 8, 3),
        };
        _dataBitsCombo.Items.AddRange(new object[] { "8", "7", "6", "5" });
        _dataBitsCombo.SelectedIndex = 0;
        _serialControls.Add(_dataBitsCombo);
        flow.Controls.Add(_dataBitsCombo);

        Control parityLabel = MakeLabel("校验");
        _serialControls.Add(parityLabel);
        flow.Controls.Add(parityLabel);

        _parityCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 70,
            Margin = new Padding(2, 3, 8, 3),
        };
        _parityCombo.Items.AddRange(new object[] { "None", "Even", "Odd" });
        _parityCombo.SelectedIndex = 0;
        _serialControls.Add(_parityCombo);
        flow.Controls.Add(_parityCombo);

        Control stopBitsLabel = MakeLabel("停止位");
        _serialControls.Add(stopBitsLabel);
        flow.Controls.Add(stopBitsLabel);

        _stopBitsCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 52,
            Margin = new Padding(2, 3, 8, 3),
        };
        _stopBitsCombo.Items.AddRange(new object[] { "1", "2" });
        _stopBitsCombo.SelectedIndex = 0;
        _serialControls.Add(_stopBitsCombo);
        flow.Controls.Add(_stopBitsCombo);

        // ---- BLE 模式控件 ----
        Control deviceLabel = MakeLabel("设备");
        _bleControls.Add(deviceLabel);
        flow.Controls.Add(deviceLabel);

        _bleDeviceCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 300,
            Margin = new Padding(2, 3, 6, 3),
        };
        _bleControls.Add(_bleDeviceCombo);
        flow.Controls.Add(_bleDeviceCombo);

        _scanButton = MakeButton("扫描", 64, async (_, _) => await ScanBleAsync(false));
        _bleControls.Add(_scanButton);
        flow.Controls.Add(_scanButton);

        _diagButton = MakeButton("诊断", 64, async (_, _) => await RunDiagnoseAsync());
        _toolTip.SetToolTip(
            _diagButton,
            "依次用 FFE1(无响应写)、FFE1(有响应写)、FFE2 各发一条 get，看哪条通道有回音。\r\n" +
            "把模块 TXD/RXD 短接后再点一次，可以单独验证模块。");
        _bleControls.Add(_diagButton);
        flow.Controls.Add(_diagButton);

        _connectButton = MakeButton("连接", 88, OnConnectClicked);
        _connectButton.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        _connectButton.Margin = new Padding(14, 3, 8, 3);
        flow.Controls.Add(_connectButton);

        _statusLabel = new Label
        {
            Text = "未连接",
            AutoSize = true,
            ForeColor = MutedColor,
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            Margin = new Padding(4, 8, 0, 3),
        };
        flow.Controls.Add(_statusLabel);

        panel.Controls.Add(flow);
        _topFlow = flow;
        _topOrder.Clear();
        _topOrder.AddRange(flow.Controls.Cast<Control>());
        return panel;
    }

    private Control BuildWorkPanel()
    {
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            BackColor = PageColor,
        };
        split.Panel1.Controls.Add(BuildParamsPanel());
        split.Panel2.Controls.Add(BuildReceivePanel());
        _workSplit = split;
        return split;
    }

    private Control BuildParamsPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = CardColor,
            Padding = new Padding(10, 8, 10, 8),
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold),
            Padding = new Point(14, 4),
        };

        _tabs = tabs;

        tabs.TabPages.Add(BuildLoopPage("直立环", PidParameterCatalog.GroupUpright, false));
        tabs.TabPages.Add(BuildLoopPage("速度环", PidParameterCatalog.GroupVelocity, false));
        tabs.TabPages.Add(BuildLoopPage("转向环", PidParameterCatalog.GroupTurn, true));

        _remoteTab = BuildRemotePage();
        tabs.TabPages.Add(_remoteTab);
        tabs.SelectedIndexChanged += OnTabsSelectedIndexChanged;

        panel.Controls.Add(tabs, 0, 0);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 6, 0, 0),
        };

        _readAllButton = MakeButton("读取全部参数", 116, async (_, _) => await ReadAllParametersAsync());
        buttons.Controls.Add(_readAllButton);

        _defaultsButton = MakeButton("恢复默认", 88, async (_, _) => await RestoreDefaultsAsync());
        buttons.Controls.Add(_defaultsButton);

        _saveButton = MakeButton("保存配置", 88, (_, _) => SaveLocalProfile());
        buttons.Controls.Add(_saveButton);

        _loadButton = MakeButton("载入配置", 88, (_, _) => LoadLocalProfile());
        buttons.Controls.Add(_loadButton);

        panel.Controls.Add(buttons, 0, 1);

        _commandStatusLabel = new Label
        {
            Text = "未连接",
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 22,
            ForeColor = MutedColor,
            Margin = new Padding(2, 4, 0, 0),
        };
        panel.Controls.Add(_commandStatusLabel, 0, 2);

        return panel;
    }

    private TabPage BuildLoopPage(string title, string groupId, bool notConnected)
    {
        var page = new TabPage(title)
        {
            BackColor = CardColor,
            Padding = new Padding(8),
        };

        List<PidParameterDefinition> definitions = PidParameterCatalog.All
            .Where(definition => definition.GroupId == groupId)
            .ToList();

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 26 + definitions.Count * 34 + (notConnected ? 42 : 0),
            ColumnCount = 5,
            RowCount = definitions.Count + (notConnected ? 2 : 1),
            BackColor = CardColor,
        };
        AddParamColumns(table);
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
        foreach (PidParameterDefinition _ in definitions)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
        }

        if (notConnected)
        {
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        AddHeaderCell(table, 0, "参数");
        AddHeaderCell(table, 1, "待发送值");
        AddHeaderCell(table, 2, string.Empty);
        AddHeaderCell(table, 3, "最近发送");
        AddHeaderCell(table, 4, "小车回读");

        int rowIndex = 1;
        foreach (PidParameterDefinition definition in definitions)
        {
            AddParamRow(table, rowIndex, definition);
            rowIndex++;
        }

        if (notConnected)
        {
            var note = new Label
            {
                Text = "bt：0 = 定点旋转（t_yaw 生效），1 = 蓝牙转向（t_turn 生效）。",
                ForeColor = MutedColor,
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0),
            };
            table.Controls.Add(note, 0, rowIndex);
            table.SetColumnSpan(note, 5);
        }

        page.Controls.Add(table);
        return page;
    }

    // ───────────────────────── 遥控页 ─────────────────────────

    private TabPage BuildRemotePage()
    {
        var page = new TabPage("遥控") { BackColor = CardColor, Padding = new Padding(8) };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = CardColor,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _joystick = new JoystickPad
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 6, 14, 6),
            PadEnabled = false,
        };
        _joystick.ValueChanged += (_, _) => UpdateRemotePreview();
        layout.Controls.Add(_joystick, 0, 0);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            BackColor = CardColor,
            Padding = new Padding(4, 2, 0, 0),
        };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _speedLimitLabel = new Label
        {
            Text = "前进/后退上限：300 mm/s",
            AutoSize = true,
            ForeColor = TextColor,
            Margin = new Padding(2, 8, 0, 2),
        };
        right.Controls.Add(_speedLimitLabel);

        _speedLimitBar = new TrackBar
        {
            Minimum = 0,
            Maximum = 800,
            Value = 300,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Dock = DockStyle.Fill,
            SmallChange = 10,
            LargeChange = 50,
            Margin = new Padding(0, 0, 0, 4),
        };
        _speedLimitBar.ValueChanged += (_, _) => UpdateRemotePreview();
        right.Controls.Add(_speedLimitBar);

        _turnLimitLabel = new Label
        {
            Text = "转向上限：40（t_turn）",
            AutoSize = true,
            ForeColor = TextColor,
            Margin = new Padding(2, 6, 0, 2),
        };
        right.Controls.Add(_turnLimitLabel);

        _turnLimitBar = new TrackBar
        {
            Minimum = 0,
            Maximum = 60,
            Value = 40,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Dock = DockStyle.Fill,
            SmallChange = 1,
            LargeChange = 5,
            Margin = new Padding(0, 0, 0, 6),
        };
        _turnLimitBar.ValueChanged += (_, _) => UpdateRemotePreview();
        right.Controls.Add(_turnLimitBar);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 6, 0, 0),
        };

        _remoteStartButton = MakeButton("启用遥控", 96, async (_, _) => await StartRemoteAsync());
        buttons.Controls.Add(_remoteStartButton);

        _remoteStopButton = MakeButton("急停", 80, async (_, _) => await StopRemoteAsync("手动急停"));
        _remoteStopButton.Enabled = false;
        buttons.Controls.Add(_remoteStopButton);

        _remoteStopOnBlur = new CheckBox
        {
            Text = "失焦/切页即停",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(10, 8, 0, 0),
        };
        buttons.Controls.Add(_remoteStopOnBlur);
        right.Controls.Add(buttons);

        _remoteStatusLabel = new Label
        {
            Text = "未启用",
            AutoSize = true,
            ForeColor = MutedColor,
            Margin = new Padding(2, 10, 0, 0),
        };
        right.Controls.Add(_remoteStatusLabel);

        var hint = new Label
        {
            Text = "拖动圆盘或按方向键（上=前进，右=右转），松手立即回中并发送 0。\r\n" +
                   "启用时先下发 bt=1（蓝牙转向），转向直接由 t_turn 给油门；\r\n" +
                   "回定点旋转请去「转向环」页把 bt 设 0。\r\n" +
                   "安全：先架空车轮确认前后/左右符号，再落地。",
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = WarnColor,
            Margin = new Padding(2, 12, 0, 0),
        };
        right.Controls.Add(hint);

        layout.Controls.Add(right, 1, 0);
        page.Controls.Add(layout);

        UpdateRemotePreview();
        return page;
    }

    private void OnTabsSelectedIndexChanged(object sender, EventArgs e)
    {
        if (!_remoteEnabled || !_remoteStopOnBlur.Checked)
        {
            return;
        }

        if (_tabs.SelectedTab != _remoteTab)
        {
            _ = StopRemoteAsync("切到其它页");
        }
    }

    private async Task StartRemoteAsync()
    {
        if (!ActiveTransport.IsOpen)
        {
            SetCommandStatus("先连接再遥控", WarnColor);
            return;
        }

        SetBusy(true, "启用遥控…");
        try
        {
            // bt=1 才会用 t_turn 做转向（见固件 PID_Control 的 Bluetooth_Control 分支）。
            CommandResult switchResult = await _session.ExecuteAsync(
                TunerCommand.Set(new PidAssignment("bt", 1)),
                TimeSpan.FromMilliseconds(800));

            if (switchResult.Outcome != CommandOutcome.Ok)
            {
                SetCommandStatus("启用失败：" + switchResult.Message, ErrColor);
                return;
            }

            _remoteEnabled = true;
            _remoteSentOnce = false;
            _joystick.PadEnabled = true;
            _remoteStartButton.Enabled = false;
            _remoteStopButton.Enabled = true;
            _remoteTimer.Start();
            UpdateRemotePreview();
            SetCommandStatus("遥控已启用（bt=1）", OkColor);
            AppendLog(LogEntry.Info("遥控已启用：bt=1，开始按 20 Hz 下发 v_speed / t_turn。"));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task StopRemoteAsync(string reason)
    {
        bool wasEnabled = _remoteEnabled;
        _remoteEnabled = false;
        _remoteTimer.Stop();
        _joystick.PadEnabled = false;
        _remoteStartButton.Enabled = ActiveTransport.IsOpen;
        _remoteStopButton.Enabled = false;
        _remoteStatusLabel.Text = "已停止：" + reason;
        _remoteStatusLabel.ForeColor = MutedColor;

        if (!wasEnabled)
        {
            return;
        }

        AppendLog(LogEntry.Info("遥控停止：" + reason));

        if (ActiveTransport.IsOpen)
        {
            await SendRemoteAsync(0f, 0f);
        }
    }

    private async void OnRemoteTimerTick(object sender, EventArgs e)
    {
        if (!_remoteEnabled)
        {
            return;
        }

        if (!ActiveTransport.IsOpen)
        {
            await StopRemoteAsync("连接已断开");
            return;
        }

        if (_remoteBusy)
        {
            return;
        }

        float speed = _joystick.Value.Y * _speedLimitBar.Value;
        float turn = _joystick.Value.X * _turnLimitBar.Value;

        // 只在上次实际下发的值有明显变化时才发（回中时一定会发一次 0）。
        if (_remoteSentOnce && Math.Abs(speed - _lastSpeed) < 1f && Math.Abs(turn - _lastTurn) < 0.5f)
        {
            return;
        }

        await SendRemoteAsync(speed, turn);
        UpdateRemotePreview();
    }

    private async Task SendRemoteAsync(float speed, float turn)
    {
        if (_remoteBusy || !ActiveTransport.IsOpen)
        {
            return;
        }

        _remoteBusy = true;
        try
        {
            var command = TunerCommand.Set(new[]
            {
                new PidAssignment("v_speed", MathF.Round(speed, 1)),
                new PidAssignment("t_turn", MathF.Round(turn, 1)),
            });

            CommandResult result = await _session.ExecuteAsync(command, TimeSpan.FromMilliseconds(400));
            _lastSpeed = speed;
            _lastTurn = turn;
            _remoteSentOnce = true;

            if (result.Outcome != CommandOutcome.Ok && _remoteEnabled)
            {
                _remoteStatusLabel.Text = "未确认：" + result.Message;
                _remoteStatusLabel.ForeColor = WarnColor;
            }
        }
        catch (Exception ex)
        {
            if (_remoteEnabled)
            {
                _remoteStatusLabel.Text = "发送异常：" + ex.Message;
                _remoteStatusLabel.ForeColor = ErrColor;
            }
        }
        finally
        {
            _remoteBusy = false;
        }
    }

    private void UpdateRemotePreview()
    {
        if (_speedLimitBar == null || _remoteStatusLabel == null)
        {
            return;
        }

        _speedLimitLabel.Text = "前进/后退上限：" + _speedLimitBar.Value + " mm/s";
        _turnLimitLabel.Text = "转向上限：" + _turnLimitBar.Value + "（t_turn）";

        if (!_remoteEnabled)
        {
            _remoteStatusLabel.Text = "未启用";
            _remoteStatusLabel.ForeColor = MutedColor;
            return;
        }

        float speed = _joystick.Value.Y * _speedLimitBar.Value;
        float turn = _joystick.Value.X * _turnLimitBar.Value;
        _remoteStatusLabel.Text = "发送中：v_speed=" + speed.ToString("0.0", CultureInfo.InvariantCulture)
                                  + "   t_turn=" + turn.ToString("0.0", CultureInfo.InvariantCulture);
        _remoteStatusLabel.ForeColor = OkColor;
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);

        if (_remoteEnabled && _remoteStopOnBlur.Checked)
        {
            _ = StopRemoteAsync("窗口失焦");
        }
    }

    private static void AddParamColumns(TableLayoutPanel table)
    {
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 13F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18.5F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18.5F));
    }

    private void AddParamRow(TableLayoutPanel table, int rowIndex, PidParameterDefinition definition)
    {
        var name = new Label
        {
            Text = definition.ShortName + "  (" + definition.Key + ")",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
        };
        table.Controls.Add(name, 0, rowIndex);

        var editor = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Font = new Font("Consolas", 9.75F),
            TextAlign = HorizontalAlignment.Right,
            Margin = new Padding(2, 5, 6, 5),
        };
        editor.TextChanged += (_, _) =>
        {
            if (!_suppressEditorEvents && _rowsByKey.TryGetValue(definition.Key, out ParameterRow existing))
            {
                existing.MarkDirty();
            }
        };
        table.Controls.Add(editor, 1, rowIndex);

        var send = MakeButton("发送", 54, null);
        send.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        send.Margin = new Padding(2, 4, 6, 4);
        table.Controls.Add(send, 2, rowIndex);

        var lastSent = new Label
        {
            Text = "—",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = MutedColor,
        };
        table.Controls.Add(lastSent, 3, rowIndex);

        var readback = new Label
        {
            Text = "—",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = MutedColor,
        };
        table.Controls.Add(readback, 4, rowIndex);

        var paramRow = new ParameterRow(definition, editor, send, lastSent, readback);
        send.Click += async (_, _) => await SendRowAsync(paramRow);

        _rows.Add(paramRow);
        _rowsByKey[definition.Key] = paramRow;
    }

    private Control BuildReceivePanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = CardColor,
            Padding = new Padding(0),
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = CardColor,
            Padding = new Padding(8, 4, 8, 4),
        };

        var title = new Label
        {
            Text = "接收数据",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold),
            Margin = new Padding(2, 7, 12, 0),
        };
        bar.Controls.Add(title);

        _rxPauseCheck = new CheckBox { Text = "暂停", AutoSize = true, Margin = new Padding(2, 7, 8, 0) };
        bar.Controls.Add(_rxPauseCheck);

        _rxClearButton = MakeButton("清空", 54, (_, _) =>
        {
            _rxList.Items.Clear();
        });
        bar.Controls.Add(_rxClearButton);

        panel.Controls.Add(bar, 0, 0);

        _rxList = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            Font = new Font("Consolas", 9F),
            BorderStyle = BorderStyle.None,
            BackColor = CardColor,
        };
        panel.Controls.Add(_rxList, 0, 1);

        return panel;
    }

    private Control BuildLogPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = CardColor,
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = CardColor,
            Padding = new Padding(10, 4, 10, 2),
        };

        _textRadio = new RadioButton { Text = "文本", AutoSize = true, Checked = true, Margin = new Padding(2, 7, 4, 0) };
        _textRadio.CheckedChanged += (_, _) => { if (_textRadio.Checked) RebuildLogList(); };
        bar.Controls.Add(_textRadio);

        _hexRadio = new RadioButton { Text = "十六进制", AutoSize = true, Margin = new Padding(2, 7, 12, 0) };
        _hexRadio.CheckedChanged += (_, _) => { if (_hexRadio.Checked) RebuildLogList(); };
        bar.Controls.Add(_hexRadio);

        _pauseScrollCheck = new CheckBox { Text = "暂停滚动", AutoSize = true, Margin = new Padding(2, 7, 12, 0) };
        bar.Controls.Add(_pauseScrollCheck);

        _clearLogButton = MakeButton("清空", 54, (_, _) => ClearLog());
        bar.Controls.Add(_clearLogButton);

        _exportLogButton = MakeButton("导出…", 66, (_, _) => ExportLog());
        bar.Controls.Add(_exportLogButton);

        panel.Controls.Add(bar, 0, 0);

        _logList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            Font = new Font("Consolas", 8.5F),
            BorderStyle = BorderStyle.None,
        };
        _logList.Columns.Add("时间", 96);
        _logList.Columns.Add("方向", 56);
        _logList.Columns.Add("内容", 900);
        _logList.Resize += (_, _) => UpdateLogColumnWidths();
        panel.Controls.Add(_logList, 0, 1);

        return panel;
    }

    private void UpdateLogColumnWidths()
    {
        if (_logList == null || _logList.Columns.Count < 3)
        {
            return;
        }

        int width = _logList.ClientSize.Width - 96 - 56 - 4;
        if (width > 200)
        {
            _logList.Columns[2].Width = width;
        }
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Margin = new Padding(4, 9, 4, 3),
    };

    private static Button MakeButton(string text, int width, EventHandler onClick)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = 28,
            Margin = new Padding(2, 3, 4, 3),
            UseVisualStyleBackColor = true,
        };

        if (onClick != null)
        {
            button.Click += onClick;
        }

        return button;
    }

    private static void AddHeaderCell(TableLayoutPanel table, int column, string text)
    {
        table.Controls.Add(
            new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = MutedColor,
                Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
                Margin = new Padding(0, 2, 4, 2),
            },
            column,
            0);
    }

    private static void SetSplitterDistance(SplitContainer split, bool vertical, int desiredFirst, int minSecond)
    {
        if (split == null)
        {
            return;
        }

        try
        {
            int total = vertical ? split.Width : split.Height;
            int max = total - split.SplitterWidth - minSecond;
            if (max <= 20)
            {
                return;
            }

            split.SplitterDistance = Math.Max(20, Math.Min(desiredFirst, max));
        }
        catch (ArgumentOutOfRangeException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    // ======================================================================
    // 连接方式
    // ======================================================================

    private void WireTransports()
    {
        _serial.DataReceived += chunk => _session.Feed(chunk);
        _serial.Faulted += (message, _) => Post(() => HandleTransportFault(message));
        _serial.Closed += () => Post(HandleTransportClosed);

        _ble.DataReceived += chunk => _session.Feed(chunk);
        _ble.Faulted += (message, _) => Post(() => HandleTransportFault(message));
        _ble.Closed += () => Post(HandleTransportClosed);
    }

    private void WireSession()
    {
        _session.Sent += bytes => Post(() => AppendLog(LogEntry.Tx(bytes)));
        _session.Received += bytes => Post(() => AppendLog(LogEntry.Rx(bytes)));

        _session.LineReceived += line => Post(() =>
        {
            // 所有成行的数据都显示：调试固件的 hb、回显、以及无法识别的内容也要看得见。
            AppendReceiveLine(line.Raw);
        });

        _session.ReportReceived += report => Post(() => HandleReport(report));
        _session.Notice += notice => Post(() => AppendLog(LogEntry.Info(notice)));
    }

    private bool WriteToActiveTransport(byte[] bytes)
    {
        try
        {
            ActiveTransport.Write(bytes);
            return true;
        }
        catch (Exception ex)
        {
            Post(() => AppendLog(LogEntry.Info("写入失败：" + ex.Message)));
            return false;
        }
    }

    private async Task OnModeChangedAsync()
    {
        if (_modeCombo == null || _modeCombo.SelectedIndex < 0)
        {
            return;
        }

        try
        {
            _bleMode = _modeCombo.SelectedIndex == 0;
            ApplyModeUi();

            if (_bleMode && _bleDeviceCombo.Items.Count == 0 && !ActiveTransport.IsOpen)
            {
                await ScanBleAsync(true);
            }
        }
        catch (Exception ex)
        {
            AppendLog(LogEntry.Info("切换连接方式失败：" + ex.Message));
        }
    }

    private void ApplyModeUi()
    {
        foreach (Control control in _serialControls)
        {
            control.Visible = !_bleMode;
        }

        foreach (Control control in _bleControls)
        {
            control.Visible = _bleMode;
        }

        // 显隐切换后按固定顺序重排，避免 FlowLayoutPanel 把控件顺序打乱。
        if (_topFlow != null && _topOrder.Count == _topFlow.Controls.Count)
        {
            for (int i = 0; i < _topOrder.Count; i++)
            {
                _topFlow.Controls.SetChildIndex(_topOrder[i], i);
            }
        }

        _connectButton.Text = ActiveTransport.IsOpen ? "断开" : "连接";
    }

    private void RefreshPorts()
    {
        string previous = SelectedPortName();
        if (string.IsNullOrEmpty(previous))
        {
            previous = _settings.PortName;
        }

        string[] ports;
        try
        {
            ports = SerialPort.GetPortNames();
        }
        catch (Exception)
        {
            ports = Array.Empty<string>();
        }

        Array.Sort(ports, ComparePortNames);

        IReadOnlyList<BluetoothSerialPort> bluetoothPorts = BluetoothPortRegistry.GetSerialPorts();
        var bluetoothByPort = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (BluetoothSerialPort bluetoothPort in bluetoothPorts)
        {
            bluetoothByPort[bluetoothPort.PortName] = bluetoothPort.DeviceName;
        }

        _portItems.Clear();
        foreach (string port in ports)
        {
            bool isBluetooth = bluetoothByPort.ContainsKey(port);
            bluetoothByPort.TryGetValue(port, out string deviceName);
            _portItems.Add(new PortItem(port, isBluetooth, deviceName));
        }

        _portCombo.BeginUpdate();
        try
        {
            _portCombo.Items.Clear();
            foreach (PortItem item in _portItems)
            {
                _portCombo.Items.Add(item.Display);
            }
        }
        finally
        {
            _portCombo.EndUpdate();
        }

        int index = _portItems.FindIndex(item =>
            string.Equals(item.PortName, previous, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            index = _portItems.FindIndex(item => item.IsWheeltec);
        }

        if (index < 0)
        {
            List<PortItem> bluetoothItems = _portItems.Where(item => item.IsBluetooth).ToList();
            if (bluetoothItems.Count == 1)
            {
                index = _portItems.IndexOf(bluetoothItems[0]);
            }
        }

        if (index < 0 && _portItems.Count > 0)
        {
            index = _portItems.Count - 1;
        }

        if (index >= 0)
        {
            _portCombo.SelectedIndex = index;
        }
    }

    private static int ComparePortNames(string left, string right)
    {
        static int Number(string name)
        {
            int i = 0;
            while (i < name.Length && !char.IsDigit(name[i]))
            {
                i++;
            }

            return int.TryParse(name.AsSpan(i), out int value) ? value : int.MaxValue;
        }

        int result = Number(left).CompareTo(Number(right));
        return result != 0 ? result : string.CompareOrdinal(left, right);
    }

    private string SelectedPortName()
    {
        int index = _portCombo?.SelectedIndex ?? -1;
        if (index >= 0 && index < _portItems.Count)
        {
            return _portItems[index].PortName;
        }

        string text = _portCombo?.Text ?? string.Empty;
        int cut = text.IndexOfAny(new[] { '（', ' ', '\t' });
        return cut > 0 ? text[..cut] : text;
    }

    private async Task ScanBleAsync(bool automatic)
    {
        if (_scanning)
        {
            return;
        }

        _scanning = true;
        _scanButton.Enabled = false;
        SetCommandStatus(automatic ? "正在扫描…" : "正在扫描…", MutedColor);

        try
        {
            _bleDevices = await BleScanner.ScanAsync(TimeSpan.FromSeconds(6));

            _bleDeviceCombo.BeginUpdate();
            try
            {
                _bleDeviceCombo.Items.Clear();
                foreach (BleDeviceInfo device in _bleDevices)
                {
                    _bleDeviceCombo.Items.Add(device.Display);
                }
            }
            finally
            {
                _bleDeviceCombo.EndUpdate();
            }

            int index = -1;
            if (!string.IsNullOrWhiteSpace(_settings.BleDeviceName))
            {
                index = _bleDevices.ToList().FindIndex(device =>
                    string.Equals(device.Name, _settings.BleDeviceName, StringComparison.OrdinalIgnoreCase));
            }

            if (index < 0)
            {
                index = _bleDevices.ToList().FindIndex(device =>
                    device.Name.Contains("WHEELTEC", StringComparison.OrdinalIgnoreCase));
            }

            _bleDeviceCombo.SelectedIndex = index;

            if (index >= 0)
            {
                SetCommandStatus("已选中 " + _bleDevices[index].Name, OkColor);
            }
            else
            {
                SetCommandStatus(_bleDevices.Count == 0 ? "没有扫描到设备" : "没有找到 WHEELTEC", WarnColor);
            }
        }
        catch (Exception ex)
        {
            SetCommandStatus("扫描失败：" + ex.Message, ErrColor);
        }
        finally
        {
            _scanning = false;
            _scanButton.Enabled = true;
        }
    }

    private async void OnConnectClicked(object sender, EventArgs e)
    {
        if (_closing)
        {
            return;
        }

        if (ActiveTransport.IsOpen)
        {
            ActiveTransport.Close();
            return;
        }

        if (_bleMode)
        {
            await ConnectBleAsync();
            return;
        }

        SerialSettings settings;
        try
        {
            settings = ReadSerialSettings();
        }
        catch (SerialTransportException ex)
        {
            MessageBox.Show(this, ex.Message, "串口参数", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _connectButton.Enabled = false;
        try
        {
            _serial.Open(settings);
        }
        catch (Exception ex)
        {
            SetConnectionStatus("连接失败", ErrColor);
            MessageBox.Show(this, ex.Message, "无法连接", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        finally
        {
            _connectButton.Enabled = true;
        }

        AfterConnected(settings.ToString());
    }

    private async Task ConnectBleAsync()
    {
        int index = _bleDeviceCombo.SelectedIndex;
        if (index < 0 || index >= _bleDevices.Count)
        {
            MessageBox.Show(this, "请先点“扫描”，选中 WHEELTEC-IOS 再连接。", "选择设备", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        BleDeviceInfo device = _bleDevices[index];
        _connectButton.Enabled = false;
        SetCommandStatus("正在连接 " + device.Name + " …", MutedColor);

        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await _ble.OpenAsync(device.Address, device.Name, cancellation.Token);
        }
        catch (Exception ex)
        {
            SetCommandStatus("连接失败", ErrColor);
            MessageBox.Show(this, ex.Message, "无法连接", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        finally
        {
            _connectButton.Enabled = true;
        }

        AfterConnected(device.Name);
    }

    private void AfterConnected(string description)
    {
        SetConnectedUi(true, description);
        ResetReceiveView();
        SetCommandStatus("已连接，正在读取参数…", MutedColor);

        _ = ReadAllParametersAsync();
    }

    /// <summary>
    /// 逐条写通道做一次"有没有回音"的诊断：FFE1 无响应写 / FFE1 有响应写 / FFE2。
    /// 正常接线时用来看"模块有没有把命令交给单片机"；把模块 TXD/RXD 短接后再点，可单独验证模块。
    /// </summary>
    private async Task RunDiagnoseAsync()
    {
        if (!_ble.IsOpen)
        {
            SetCommandStatus("先连上 WHEELTEC 再诊断", WarnColor);
            return;
        }

        SetBusy(true, "诊断中…");
        try
        {
            var report = new List<string>();
            long total = 0;
            var channels = new (string Label, int Channel)[]
            {
                ("FFE1 无响应写", 0),
                ("FFE1 有响应写", 1),
                ("FFE2 无响应写", 2),
            };

            byte[] probe = Encoding.ASCII.GetBytes("get\r\n");

            foreach ((string label, int channel) in channels)
            {
                if (channel == 2 && !_ble.HasSecondaryChannel)
                {
                    report.Add(label + "：模块无此通道");
                    continue;
                }

                long before = _session.ReceivedByteCount;
                string status = await _ble.ProbeWriteAsync(probe, channel);
                await Task.Delay(1200);
                long got = _session.ReceivedByteCount - before;
                total += got;
                report.Add(label + "：" + status + "，回 " + got + " 字节");

                if (got > 0)
                {
                    break;
                }
            }

            AppendLog(LogEntry.Info("诊断：" + string.Join("｜", report)));

            if (total > 0)
            {
                SetCommandStatus("诊断：有数据回来，通道可用", OkColor);
                return;
            }

            SetCommandStatus("诊断：三条通道都没回音", ErrColor);
            AppendLog(LogEntry.Info(
                "三条写通道都没有回音。分两步判断：" +
                "① 正常接线时无回音 → 模块没把命令交给单片机，或单片机没回：查 PB11/PB10 是否交叉、是否共地、模块 UART 波特率是否与固件一致；" +
                "② 把模块 TXD 与 RXD 直接短接后再点“诊断” → 若还是没有回音，说明模块自身不转发（模块问题）。"));
        }
        catch (Exception ex)
        {
            SetCommandStatus("诊断异常", ErrColor);
            AppendLog(LogEntry.Info("诊断异常：" + ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private SerialSettings ReadSerialSettings()
    {
        string portName = SelectedPortName();
        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new SerialTransportException("请先选择 COM 口。");
        }

        if (!int.TryParse(_baudCombo.Text.Trim(), out int baudRate) || baudRate < 1200 || baudRate > 4000000)
        {
            throw new SerialTransportException("波特率不合法。");
        }

        if (!int.TryParse(_dataBitsCombo.Text, out int dataBits) || dataBits < 5 || dataBits > 8)
        {
            throw new SerialTransportException("数据位不合法。");
        }

        return new SerialSettings
        {
            PortName = portName,
            BaudRate = baudRate,
            DataBits = dataBits,
            Parity = ParseParity(_parityCombo.Text),
            StopBits = ParseStopBits(_stopBitsCombo.Text),
            Handshake = Handshake.None,
        };
    }

    private static Parity ParseParity(string text) => text switch
    {
        "Even" => Parity.Even,
        "Odd" => Parity.Odd,
        _ => Parity.None,
    };

    private static StopBits ParseStopBits(string text) => text switch
    {
        "2" => StopBits.Two,
        _ => StopBits.One,
    };

    private void SetConnectedUi(bool connected, string description = null)
    {
        _modeCombo.Enabled = !connected;
        _portCombo.Enabled = !connected;
        _baudCombo.Enabled = !connected;
        _dataBitsCombo.Enabled = !connected;
        _parityCombo.Enabled = !connected;
        _stopBitsCombo.Enabled = !connected;
        _refreshButton.Enabled = !connected;
        _bleDeviceCombo.Enabled = !connected;
        _scanButton.Enabled = !connected;
        _connectButton.Text = connected ? "断开" : "连接";

        if (connected && !string.IsNullOrEmpty(description))
        {
            SetConnectionStatus("已连接 " + description, OkColor);
        }
        else
        {
            SetConnectionStatus("未连接", MutedColor);
        }

        UpdateCommandButtons();
    }

    private void HandleTransportFault(string message)
    {
        SetConnectionStatus("连接异常", ErrColor);
        SetCommandStatus(message, ErrColor);
        AppendLog(LogEntry.Info(message));
    }

    private void HandleTransportClosed()
    {
        _session.NotifyDisconnected();
        SetConnectedUi(false);
        SetCommandStatus("连接已断开", WarnColor);
        AppendLog(LogEntry.Info("链路已关闭"));

        // 断线不能让遥控定时器继续跑（它会在下一个 tick 发现链路关闭并自我停止）。
        if (_remoteEnabled)
        {
            _ = StopRemoteAsync("连接已断开");
        }
    }

    private void SetConnectionStatus(string text, Color color)
    {
        _statusLabel.Text = text;
        _statusLabel.ForeColor = color;
    }

    private void SetCommandStatus(string text, Color color)
    {
        _commandStatusLabel.Text = text;
        _commandStatusLabel.ForeColor = color;
    }

    private void UpdateCommandButtons()
    {
        bool connected = ActiveTransport.IsOpen;
        foreach (ParameterRow row in _rows)
        {
            row.SendButton.Enabled = connected && !_busy;
        }

        _readAllButton.Enabled = connected && !_busy;
        _defaultsButton.Enabled = connected && !_busy;
        _saveButton.Enabled = !_busy;
        _loadButton.Enabled = !_busy;
        _diagButton.Enabled = _ble.IsOpen && !_busy;

        if (_remoteStartButton != null)
        {
            _remoteStartButton.Enabled = connected && !_busy && !_remoteEnabled;
            _remoteStopButton.Enabled = _remoteEnabled;
        }
    }

    private void SetBusy(bool busy, string message = null)
    {
        _busy = busy;
        UpdateCommandButtons();

        if (message != null)
        {
            SetCommandStatus(message, MutedColor);
        }
    }

    // ======================================================================
    // 参数读写
    // ======================================================================

    private async Task SendRowAsync(ParameterRow row)
    {
        if (_closing || _busy || !ActiveTransport.IsOpen)
        {
            return;
        }

        if (!row.TryReadEditorValue(out double value, out string error))
        {
            SetCommandStatus(row.Definition.Key + "：" + error, ErrColor);
            row.Editor.Focus();
            return;
        }

        TunerCommand command;
        try
        {
            command = TunerCommand.Set(new PidAssignment(row.Definition.Key, value));
        }
        catch (ArgumentException ex)
        {
            SetCommandStatus(ex.Message, ErrColor);
            return;
        }

        SetBusy(true, "发送 " + command.Text);
        try
        {
            CommandResult result = await _session.ExecuteAsync(command, CommandTimeout);
            if (_closing)
            {
                return;
            }

            string formatted = PidValueFormatter.Format(row.Definition, value);
            switch (result.Outcome)
            {
                case CommandOutcome.Ok:
                    row.SetLastSent(value, true);
                    row.MarkClean();
                    SetCommandStatus("已确认 " + row.Definition.Key + "=" + formatted, OkColor);
                    break;

                case CommandOutcome.Err:
                    row.SetLastSentRejected(value);
                    SetCommandStatus("固件拒绝：" + row.Definition.Key + "=" + formatted, ErrColor);
                    break;

                case CommandOutcome.Timeout:
                    row.SetLastSent(value, false);
                    SetCommandStatus("已发送，未确认", WarnColor);
                    break;

                default:
                    SetCommandStatus(result.Message, ErrColor);
                    break;
            }
        }
        catch (Exception ex)
        {
            SetCommandStatus("发送异常", ErrColor);
            AppendLog(LogEntry.Info("发送异常：" + ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ReadAllParametersAsync()
    {
        if (_closing || _busy || !ActiveTransport.IsOpen)
        {
            return;
        }

        SetBusy(true, "读取参数…");
        try
        {
            CommandResult result = await _session.ExecuteAsync(TunerCommand.Get(), CommandTimeout);
            if (_closing)
            {
                return;
            }

            switch (result.Outcome)
            {
                case CommandOutcome.Ok:
                    SetCommandStatus("已读取 " + (result.Report?.Count ?? 0) + " 个参数", OkColor);
                    break;

                case CommandOutcome.Timeout:
                    SetCommandStatus("已发送，未确认（超时）", WarnColor);
                    break;

                default:
                    SetCommandStatus(result.Message, ErrColor);
                    break;
            }
        }
        catch (Exception ex)
        {
            SetCommandStatus("读取异常", ErrColor);
            AppendLog(LogEntry.Info("读取异常：" + ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RestoreDefaultsAsync()
    {
        if (_closing || _busy || !ActiveTransport.IsOpen)
        {
            return;
        }

        DialogResult confirm = MessageBox.Show(
            this,
            "恢复固件默认值，并清零速度环积分。\r\n请先架空车轮或扶稳车体。确定继续吗？",
            "恢复默认",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirm != DialogResult.OK)
        {
            return;
        }

        SetBusy(true, "发送 default …");
        try
        {
            CommandResult result = await _session.ExecuteAsync(TunerCommand.Default(), CommandTimeout);
            if (_closing)
            {
                return;
            }

            if (result.Outcome == CommandOutcome.Ok)
            {
                SetCommandStatus("已恢复默认", OkColor);
                SetBusy(false);
                await ReadAllParametersAsync();
                return;
            }

            SetCommandStatus(result.Outcome == CommandOutcome.Timeout ? "已发送，未确认" : result.Message,
                result.Outcome == CommandOutcome.Timeout ? WarnColor : ErrColor);
        }
        catch (Exception ex)
        {
            SetCommandStatus("发送异常", ErrColor);
            AppendLog(LogEntry.Info("发送 default 异常：" + ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void HandleReport(PidParameterSet report)
    {
        if (report == null)
        {
            return;
        }

        foreach (ParameterRow row in _rows)
        {
            if (!report.TryGet(row.Definition.Key, out double value))
            {
                continue;
            }

            row.SetReadback(value);

            if (!row.Dirty)
            {
                _suppressEditorEvents = true;
                try
                {
                    row.Editor.Text = PidValueFormatter.Format(row.Definition, value);
                }
                finally
                {
                    _suppressEditorEvents = false;
                }

                row.MarkClean();
            }
        }
    }

    // ======================================================================
    // 接收数据 / 日志
    // ======================================================================

    private void ResetReceiveView()
    {
        _rxList.Items.Clear();
        _log.Clear();
        _logList.Items.Clear();
        _connectedAtUtc = DateTime.UtcNow;
        _noDataHintShown = false;
    }

    private void AppendReceiveLine(string text)
    {
        if (_rxList == null || _closing)
        {
            return;
        }

        _rxList.Items.Add(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + text);

        while (_rxList.Items.Count > MaxRxLines)
        {
            _rxList.Items.RemoveAt(0);
        }

        if (!_rxPauseCheck.Checked && _rxList.Items.Count > 0)
        {
            _rxList.TopIndex = _rxList.Items.Count - 1;
        }
    }

    private void AppendLog(LogEntry entry)
    {
        if (_closing || _logList == null)
        {
            return;
        }

        _log.Add(entry);
        if (_log.Count > MaxLogEntries)
        {
            _log.RemoveRange(0, _log.Count - MaxLogEntries);
        }

        AddLogItem(entry);

        if (_logList.Items.Count > MaxLogEntries)
        {
            _logList.Items.RemoveAt(0);
        }

        if (!_pauseScrollCheck.Checked && _logList.Items.Count > 0)
        {
            _logList.EnsureVisible(_logList.Items.Count - 1);
        }
    }

    private void AddLogItem(LogEntry entry)
    {
        bool hex = _hexRadio != null && _hexRadio.Checked;
        var item = new ListViewItem(new[]
        {
            entry.Time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
            entry.Direction,
            hex ? entry.RenderHex() : entry.RenderText(),
        })
        {
            ForeColor = entry.Direction switch
            {
                "TX" => Color.FromArgb(0, 70, 160),
                "RX" => Color.FromArgb(0, 110, 70),
                _ => MutedColor,
            },
        };

        _logList.Items.Add(item);
    }

    private void RebuildLogList()
    {
        if (_logList == null)
        {
            return;
        }

        _logList.BeginUpdate();
        try
        {
            _logList.Items.Clear();
            foreach (LogEntry entry in _log)
            {
                AddLogItem(entry);
            }
        }
        finally
        {
            _logList.EndUpdate();
        }

        if (_logList.Items.Count > 0)
        {
            _logList.EnsureVisible(_logList.Items.Count - 1);
        }
    }

    private void ClearLog()
    {
        _log.Clear();
        _logList.Items.Clear();
    }

    private void ExportLog()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "导出收发日志",
            Filter = "文本日志 (*.txt)|*.txt|所有文件 (*.*)|*.*",
            FileName = "BalanceCar-log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var builder = new StringBuilder();
        builder.AppendLine("# Balance_car PID 调参 收发日志");
        builder.AppendLine("# " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        builder.AppendLine();

        foreach (LogEntry entry in _log)
        {
            string time = entry.Time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            if (entry.Bytes == null)
            {
                builder.AppendLine("[" + time + "] " + entry.Message);
                continue;
            }

            builder.AppendLine("[" + time + "] " + entry.Direction + "  " + ByteFormatter.ToEscapedText(entry.Bytes));
            builder.AppendLine("            HEX " + ByteFormatter.ToHex(entry.Bytes));
        }

        try
        {
            File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(true));
            SetCommandStatus("日志已导出", OkColor);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "导出失败：" + ex.Message, "导出", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ======================================================================
    // 本地配置
    // ======================================================================

    private void SaveLocalProfile()
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (ParameterRow row in _rows)
        {
            if (row.TryReadEditorValue(out double value, out _))
            {
                values[row.Definition.Key] = value;
            }
        }

        if (values.Count == 0)
        {
            SetCommandStatus("没有可保存的数值", WarnColor);
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "保存参数配置（只存本机，不写小车）",
            Filter = "参数配置 (*.json)|*.json|所有文件 (*.*)|*.*",
            FileName = "BalanceCar-PID-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var profile = new SavedParameterProfile { SavedAtLocal = DateTime.Now, Values = values };
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true }));
            SetCommandStatus("已保存 " + values.Count + " 个参数", OkColor);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存失败：" + ex.Message, "保存", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadLocalProfile()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "载入参数配置（只填编辑框）",
            Filter = "参数配置 (*.json)|*.json|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        SavedParameterProfile profile;
        try
        {
            profile = JsonSerializer.Deserialize<SavedParameterProfile>(File.ReadAllText(dialog.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "读取失败：" + ex.Message, "载入", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (profile?.Values == null || profile.Values.Count == 0)
        {
            SetCommandStatus("文件里没有参数", WarnColor);
            return;
        }

        int applied = 0;
        foreach (KeyValuePair<string, double> pair in profile.Values)
        {
            if (!_rowsByKey.TryGetValue(pair.Key, out ParameterRow row) ||
                !PidValueValidator.TryValidate(row.Definition, pair.Value, out _))
            {
                continue;
            }

            _suppressEditorEvents = true;
            try
            {
                row.Editor.Text = PidValueFormatter.Format(row.Definition, pair.Value);
            }
            finally
            {
                _suppressEditorEvents = false;
            }

            row.MarkDirty();
            applied++;
        }

        SetCommandStatus("已载入 " + applied + " 个参数，点“发送”写入", WarnColor);
    }

    // ======================================================================
    // 生命周期
    // ======================================================================

    private void ApplySettings()
    {
        _baudCombo.Text = _settings.BaudRate.ToString(CultureInfo.InvariantCulture);
        _dataBitsCombo.Text = _settings.DataBits.ToString(CultureInfo.InvariantCulture);
        _parityCombo.Text = string.IsNullOrWhiteSpace(_settings.Parity) ? "None" : _settings.Parity;
        _stopBitsCombo.Text = string.IsNullOrWhiteSpace(_settings.StopBits) ? "1" : _settings.StopBits;

        _modeCombo.SelectedIndex = _settings.BleMode ? 0 : 1;
        _bleMode = _settings.BleMode;
        ApplyModeUi();
    }

    private void OnUiTimerTick(object sender, EventArgs e)
    {
        if (_closing || _noDataHintShown || !ActiveTransport.IsOpen)
        {
            return;
        }

        if (_session.ReceivedByteCount == 0 &&
            _connectedAtUtc != DateTime.MinValue &&
            (DateTime.UtcNow - _connectedAtUtc).TotalSeconds > 3)
        {
            _noDataHintShown = true;
            SetCommandStatus("3 秒没有收到任何数据：检查接线与固件 USART3", WarnColor);
            AppendLog(LogEntry.Info(
                "连接后 3 s 没有收到任何字节。确认模块 TXD→PB11、RXD→PB10 且共地，" +
                "固件在跑 USART3 的调参任务（app_task_PID_Tuner）。"));
        }
    }

    private void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        _closing = true;
        _uiTimer?.Stop();
        _remoteTimer?.Stop();
        _remoteEnabled = false;

        if (ActiveTransport.IsOpen)
        {
            try
            {
                // 关窗时尽量把车停下，别让它保持最后一帧的速度/转向。
                ActiveTransport.Write(TunerCommand
                    .Set(new[] { new PidAssignment("v_speed", 0), new PidAssignment("t_turn", 0) })
                    .Bytes);
            }
            catch (Exception)
            {
            }
        }

        try
        {
            _session.NotifyDisconnected();
            _serial.Dispose();
            _ble.Dispose();
        }
        catch (Exception)
        {
        }

        _settings = new AppSettings
        {
            PortName = SelectedPortName(),
            BaudRate = int.TryParse(_baudCombo?.Text, out int baud) ? baud : _settings.BaudRate,
            DataBits = int.TryParse(_dataBitsCombo?.Text, out int bits) ? bits : _settings.DataBits,
            Parity = _parityCombo?.Text ?? _settings.Parity,
            StopBits = _stopBitsCombo?.Text ?? _settings.StopBits,
            BleMode = _bleMode,
            HexView = _hexRadio?.Checked ?? false,
            BleDeviceName = _bleDevices.Count > 0 && _bleDeviceCombo != null && _bleDeviceCombo.SelectedIndex >= 0
                ? _bleDevices[_bleDeviceCombo.SelectedIndex].Name
                : _settings.BleDeviceName,
        };

        AppSettingsStore.Save(_settings);
    }

    private void Post(Action action)
    {
        if (_closing || IsDisposed)
        {
            return;
        }

        try
        {
            if (InvokeRequired)
            {
                BeginInvoke(action);
            }
            else
            {
                action();
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _uiTimer?.Dispose();
            _toolTip?.Dispose();
        }

        base.Dispose(disposing);
    }

    // ======================================================================
    // 内部类型
    // ======================================================================

    private sealed class PortItem
    {
        public PortItem(string portName, bool isBluetooth, string bluetoothName)
        {
            PortName = portName;
            IsBluetooth = isBluetooth;
            BluetoothName = bluetoothName;
        }

        public string PortName { get; }

        public bool IsBluetooth { get; }

        public string BluetoothName { get; }

        public bool IsWheeltec =>
            IsBluetooth &&
            !string.IsNullOrEmpty(BluetoothName) &&
            BluetoothName.Contains("WHEELTEC", StringComparison.OrdinalIgnoreCase);

        public string Display
        {
            get
            {
                if (!IsBluetooth)
                {
                    return PortName;
                }

                return string.IsNullOrEmpty(BluetoothName)
                    ? PortName + "（蓝牙）"
                    : PortName + "（蓝牙：" + BluetoothName + "）";
            }
        }
    }

    private sealed class LogEntry
    {
        public DateTime Time { get; private init; }

        public string Direction { get; private init; }

        public byte[] Bytes { get; private init; }

        public string Message { get; private init; }

        public static LogEntry Tx(byte[] bytes) => new()
        {
            Time = DateTime.Now,
            Direction = "TX",
            Bytes = bytes,
        };

        public static LogEntry Rx(byte[] bytes) => new()
        {
            Time = DateTime.Now,
            Direction = "RX",
            Bytes = bytes,
        };

        public static LogEntry Info(string message) => new()
        {
            Time = DateTime.Now,
            Direction = "INFO",
            Message = message,
        };

        public string RenderText() => Bytes != null ? ByteFormatter.ToEscapedText(Bytes) : Message;

        public string RenderHex() => Bytes != null ? ByteFormatter.ToHex(Bytes) : Message;
    }

    private sealed class SavedParameterProfile
    {
        public string Format { get; set; } = "BalanceCar.PidTuner/parameters/1";

        public DateTime SavedAtLocal { get; set; }

        public Dictionary<string, double> Values { get; set; } = new();
    }
}
