using System.ComponentModel;
using System.Drawing.Drawing2D;
using Fx3uMonitor.Communication;
using Fx3uMonitor.MechatronicsQ2;
using Fx3uMonitor.Vision;

namespace Fx3uMonitor;

public sealed class Form1 : Form
{
    private const int PollingIntervalMs = 200;

    private IFx3uClient _client;
    private VirtualPhysicalTwinClient _twinClient;
    private readonly FeedingChuteManager _feedingChute = new();
    private readonly MechatronicsQ2Map _q2Map = new();
    private Q2StateMachine _q2StateMachine;
    private MechatronicsQ2Controller _q2Controller;
    private MechatronicsQ2Panel _q2Panel = null!;
    private TeachableMachineVisionPanel _visionPanel = null!;
    private readonly System.Windows.Forms.Timer _pollTimer = new();

    private readonly LampIndicator[] _xLamps = new LampIndicator[Fx3uSerialClient.PointCount];
    private readonly LampIndicator[] _yLamps = new LampIndicator[Fx3uSerialClient.PointCount];
    private readonly Button[] _yButtons = new Button[Fx3uSerialClient.PointCount];
    private readonly bool[] _currentYStates = new bool[Fx3uSerialClient.PointCount];

    private ComboBox _cboPorts = null!;
    private Button _btnRefreshPorts = null!;
    private CheckBox _chkMockMode = null!;
    private CheckBox _chkTwinSync = null!;
    private Button _btnConnect = null!;
    private Label _lblStatus = null!;
    private CheckBox _chkShowPollLog = null!;
    private TextBox _txtLog = null!;

    private bool _isPolling;
    private bool _suppressPollLog = true;

    public Form1() : this(new Fx3uSerialClient())
    {
    }

    public Form1(IFx3uClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _twinClient = new VirtualPhysicalTwinClient(_client);
        _q2StateMachine = new Q2StateMachine(_q2Map);
        _q2Controller = new MechatronicsQ2Controller(_twinClient, _q2Map.ToIoMap());
        InitializeComponent();
        _client.TrafficLogged += OnClientTrafficLogged;
        _pollTimer.Interval = PollingIntervalMs;
        _pollTimer.Tick += OnPollTimerTick;

        RefreshComPorts();
        UpdateUiConnectionState(connected: false);
    }

    private void InitializeComponent()
    {
        Text = "三菱 PLC FX3U 機台監控介面（階段一 + 機丙第二題 + 視覺辨識）";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(960, 720);
        MinimumSize = new Size(920, 660);
        Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Regular);

        var outerLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(10)
        };
        outerLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        outerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var tabControl = new TabControl { Dock = DockStyle.Fill };

        var tabStep1 = new TabPage("階段一：FX3U I/O 監控");
        var step1Layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(6)
        };
        step1Layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
        step1Layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
        step1Layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 140));
        step1Layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        step1Layout.Controls.Add(BuildLampGroup("讀取 X 接點狀態 (X0~X7, X10~X17)", "X", _xLamps), 0, 0);
        step1Layout.Controls.Add(BuildLampGroup("讀取 Y 接點狀態 (Y0~Y7, Y10~Y17)", "Y", _yLamps), 0, 1);
        step1Layout.Controls.Add(BuildOutputButtonGroup(), 0, 2);
        step1Layout.Controls.Add(BuildLogGroup(), 0, 3);
        tabStep1.Controls.Add(step1Layout);

        var tabStep2 = new TabPage("階段二：機丙第二題（顏色與姿勢控制）");
        _q2Panel = new MechatronicsQ2Panel(_client, _q2Controller, _q2StateMachine);
        _q2Panel.StateChangedRequested += () => _ = PollOnceAsync();
        tabStep2.Controls.Add(_q2Panel);

        var tabStep3 = new TabPage("階段三：視覺辨識 (Teachable Machine)");
        _visionPanel = new TeachableMachineVisionPanel(_twinClient, _feedingChute);
        _visionPanel.PlcOutputChanged += () => _ = PollOnceAsync();
        tabStep3.Controls.Add(_visionPanel);

        tabControl.TabPages.Add(tabStep1);
        tabControl.TabPages.Add(tabStep2);
        tabControl.TabPages.Add(tabStep3);

        outerLayout.Controls.Add(BuildConnectionPanel(), 0, 0);
        outerLayout.Controls.Add(tabControl, 0, 1);

        Controls.Add(outerLayout);
    }

    private Control BuildConnectionPanel()
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0)
        };

        var lblPort = new Label
        {
            Text = "COM Port:",
            AutoSize = true,
            Margin = new Padding(0, 8, 6, 0)
        };

        _cboPorts = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 110,
            Margin = new Padding(0, 4, 8, 0)
        };

        _btnRefreshPorts = new Button
        {
            Text = "重新整理",
            Width = 84,
            Height = 30,
            Margin = new Padding(0, 3, 10, 0)
        };
        _btnRefreshPorts.Click += (_, _) => RefreshComPorts();

        _chkMockMode = new CheckBox
        {
            Text = "模擬模式 (Mock)",
            AutoSize = true,
            Checked = _client is MockFx3uClient,
            Margin = new Padding(0, 7, 10, 0)
        };
        _chkMockMode.CheckedChanged += OnMockModeCheckedChanged;

        _chkTwinSync = new CheckBox
        {
            Text = "虛實同動",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 7, 10, 0)
        };
        _chkTwinSync.CheckedChanged += (_, _) => _twinClient.IsTwinSyncEnabled = _chkTwinSync.Checked;

        _btnConnect = new Button
        {
            Text = "連線",
            Width = 90,
            Height = 30,
            Margin = new Padding(0, 3, 12, 0)
        };
        _btnConnect.Click += OnConnectButtonClick;

        _lblStatus = new Label
        {
            Text = "● 未連線 (9600, 7, E, 1)",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(6, 8, 0, 0)
        };

        panel.Controls.AddRange([lblPort, _cboPorts, _btnRefreshPorts, _chkMockMode, _chkTwinSync, _btnConnect, _lblStatus]);
        return panel;
    }

    private static GroupBox BuildLampGroup(string title, string prefix, LampIndicator[] targetArray)
    {
        var group = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 6, 8, 6)
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 8,
            RowCount = 2
        };

        for (int col = 0; col < 8; col++)
        {
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5f));
        }

        table.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        for (int i = 0; i < Fx3uSerialClient.PointCount; i++)
        {
            var lamp = new LampIndicator
            {
                LabelText = Fx3uSerialClient.GetPointLabel(prefix, i),
                Dock = DockStyle.Fill,
                Margin = new Padding(3)
            };
            targetArray[i] = lamp;
            table.Controls.Add(lamp, i % 8, i / 8);
        }

        group.Controls.Add(table);
        return group;
    }

    private GroupBox BuildOutputButtonGroup()
    {
        var group = new GroupBox
        {
            Text = "輸出強制控制 Y0~Y7, Y10~Y17 (依目前讀取狀態自動切換 ON / OFF)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 6, 8, 6)
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 8,
            RowCount = 2
        };

        for (int col = 0; col < 8; col++)
        {
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5f));
        }

        table.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        for (int i = 0; i < Fx3uSerialClient.PointCount; i++)
        {
            int pointIndex = i;
            string label = Fx3uSerialClient.GetPointLabel("Y", pointIndex);
            var button = new Button
            {
                Text = $"{label} (OFF)",
                Dock = DockStyle.Fill,
                Margin = new Padding(4),
                Tag = pointIndex,
                UseVisualStyleBackColor = false,
                BackColor = SystemColors.Control
            };
            button.Click += OnYButtonClick;
            _yButtons[i] = button;
            table.Controls.Add(button, i % 8, i / 8);
        }

        group.Controls.Add(table);
        return group;
    }

    private GroupBox BuildLogGroup()
    {
        var group = new GroupBox
        {
            Text = "通訊紀錄 (TX / RX)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 6, 8, 6)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight
        };

        _chkShowPollLog = new CheckBox
        {
            Text = "顯示定時輪詢封包",
            AutoSize = true,
            Checked = false,
            Margin = new Padding(0, 3, 12, 0)
        };
        _chkShowPollLog.CheckedChanged += (_, _) => _suppressPollLog = !_chkShowPollLog.Checked;

        var btnClear = new Button
        {
            Text = "清除紀錄",
            Width = 80,
            Height = 24
        };
        btnClear.Click += (_, _) => _txtLog.Clear();

        toolbar.Controls.AddRange([_chkShowPollLog, btnClear]);

        _txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 9f, FontStyle.Regular),
            BackColor = Color.FromArgb(24, 24, 24),
            ForeColor = Color.Gainsboro
        };

        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(_txtLog, 0, 1);
        group.Controls.Add(layout);
        return group;
    }

    private void RefreshComPorts()
    {
        string? previous = _cboPorts.SelectedItem as string;
        _cboPorts.Items.Clear();

        if (_chkMockMode.Checked)
        {
            _cboPorts.Items.Add("MOCK");
            _cboPorts.SelectedIndex = 0;
            return;
        }

        string[] ports = Fx3uSerialClient.GetAvailablePorts();
        _cboPorts.Items.AddRange(ports);

        if (ports.Length > 0)
        {
            int idx = previous is not null ? Array.IndexOf(ports, previous) : -1;
            _cboPorts.SelectedIndex = idx >= 0 ? idx : 0;
        }
    }

    private void OnMockModeCheckedChanged(object? sender, EventArgs e)
    {
        if (_client.IsConnected)
        {
            return;
        }

        _client.TrafficLogged -= OnClientTrafficLogged;
        _twinClient.Dispose();
        _client = _chkMockMode.Checked ? new MockFx3uClient() : new Fx3uSerialClient();
        _twinClient = new VirtualPhysicalTwinClient(_client)
        {
            IsTwinSyncEnabled = _chkTwinSync.Checked
        };
        _client.TrafficLogged += OnClientTrafficLogged;
        _q2StateMachine = new Q2StateMachine(_q2Map);
        _q2Controller = new MechatronicsQ2Controller(_twinClient, _q2Map.ToIoMap());
        _q2Panel.BindClient(_client, _q2Controller, _q2StateMachine);
        _visionPanel.BindClient(_twinClient);
        RefreshComPorts();
        UpdateUiConnectionState(connected: false);
    }

    private void OnConnectButtonClick(object? sender, EventArgs e)
    {
        if (_client.IsConnected)
        {
            _pollTimer.Stop();
            _client.Disconnect();
            ResetIndicators();
            UpdateUiConnectionState(connected: false);
            return;
        }

        string? portName = _cboPorts.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(portName))
        {
            MessageBox.Show(this, "請先選擇可用的 COM Port。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            _client.Connect(portName);
            UpdateUiConnectionState(connected: true);
            _pollTimer.Start();
            _ = PollOnceAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"連線失敗：{ex.Message}", "錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
            UpdateUiConnectionState(connected: false);
        }
    }

    private async void OnPollTimerTick(object? sender, EventArgs e)
    {
        await PollOnceAsync();
    }

    private async Task PollOnceAsync()
    {
        if (_isPolling || !_client.IsConnected)
        {
            return;
        }

        _isPolling = true;
        try
        {
            var (xStates, yStates, q2Snapshot, smSnapshot) = await Task.Run(() =>
            {
                bool[] x = _twinClient.ReadX0ToX17();
                bool[] y = _twinClient.ReadY0ToY17();
                _q2StateMachine.SyncEmergencyStopFromInputs(x);
                Q2StatusSnapshot snapshot = _q2Controller.UpdateFromInputs(x, y);
                Q2StateMachineSnapshot stateMachineSnapshot = _q2StateMachine.GetSnapshot();
                bool[] latestY = _twinClient.ReadY0ToY17();
                return (x, latestY, snapshot, stateMachineSnapshot);
            });

            if (!IsDisposed && _client.IsConnected)
            {
                ApplyStates(xStates, yStates);
                _q2Panel.UpdateLatestInputs(xStates);
                _q2Panel.RefreshView(q2Snapshot, smSnapshot, yStates);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] 輪詢失敗: {ex.Message}");
        }
        finally
        {
            _isPolling = false;
        }
    }

    private async void OnYButtonClick(object? sender, EventArgs e)
    {
        if (sender is not Button button || button.Tag is not int yIndex)
        {
            return;
        }

        if (!_client.IsConnected)
        {
            MessageBox.Show(this, "請先連線至 FX3U PLC。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // 依畫面上目前讀取到的 Y 狀態決定發送 ON 或 OFF
        bool targetState = !_currentYStates[yIndex];
        string label = Fx3uSerialClient.GetPointLabel("Y", yIndex);
        button.Enabled = false;

        try
        {
            var (accepted, yStates) = await Task.Run(() =>
            {
                bool ok = _client.ForceY(yIndex, targetState);
                bool[] latestY = _client.ReadY0ToY17();
                return (ok, latestY);
            });

            if (!accepted)
            {
                AppendLog($"[WARN] PLC 回應 NAK，{label} 強制 {(targetState ? "ON" : "OFF")} 未被接受");
            }

            ApplyYStates(yStates);
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] 強制 {label} 失敗: {ex.Message}");
            MessageBox.Show(this, $"控制 {label} 失敗：{ex.Message}", "通訊錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (!IsDisposed)
            {
                button.Enabled = _client.IsConnected;
            }
        }
    }

    private void ApplyStates(bool[] xStates, bool[] yStates)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            Invoke(() => ApplyStates(xStates, yStates));
            return;
        }

        for (int i = 0; i < Fx3uSerialClient.PointCount; i++)
        {
            _xLamps[i].IsOn = xStates[i];
        }

        ApplyYStates(yStates);
    }

    private void ApplyYStates(bool[] yStates)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            Invoke(() => ApplyYStates(yStates));
            return;
        }

        for (int i = 0; i < Fx3uSerialClient.PointCount; i++)
        {
            bool isOn = yStates[i];
            _currentYStates[i] = isOn;
            _yLamps[i].IsOn = isOn;

            string label = Fx3uSerialClient.GetPointLabel("Y", i);
            _yButtons[i].Text = isOn ? $"{label} (ON)" : $"{label} (OFF)";
            _yButtons[i].BackColor = isOn ? Color.LightGreen : SystemColors.Control;
        }
    }

    private void ResetIndicators()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            Invoke(ResetIndicators);
            return;
        }

        for (int i = 0; i < Fx3uSerialClient.PointCount; i++)
        {
            _xLamps[i].IsOn = false;
            _yLamps[i].IsOn = false;
            _currentYStates[i] = false;
            string label = Fx3uSerialClient.GetPointLabel("Y", i);
            _yButtons[i].Text = $"{label} (OFF)";
            _yButtons[i].BackColor = SystemColors.Control;
        }
    }

    private void UpdateUiConnectionState(bool connected)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            Invoke(() => UpdateUiConnectionState(connected));
            return;
        }

        _cboPorts.Enabled = !connected && !_chkMockMode.Checked;
        _btnRefreshPorts.Enabled = !connected && !_chkMockMode.Checked;
        _chkMockMode.Enabled = !connected;
        _btnConnect.Text = connected ? "斷線" : "連線";
        _lblStatus.Text = connected
            ? $"● 已連線 ({_client.PortName} | 9600, 7, E, 1)"
            : "● 未連線 (9600, 7, E, 1)";
        _lblStatus.ForeColor = connected ? Color.ForestGreen : Color.DimGray;

        foreach (Button btn in _yButtons)
        {
            btn.Enabled = connected;
        }

        _q2Panel.RefreshView(_q2Controller.GetSnapshot(), _q2StateMachine.GetSnapshot(), _currentYStates);
    }

    private void OnClientTrafficLogged(string message)
    {
        if (_suppressPollLog && (message.StartsWith("TX: 02 30", StringComparison.Ordinal) ||
                                 (message.StartsWith("RX: 02", StringComparison.Ordinal) && message.Length >= 27)))
        {
            return;
        }

        AppendLog(message);
    }

    private void AppendLog(string message)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            Invoke(() => AppendLog(message));
            return;
        }

        string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}";
        _txtLog.AppendText(line);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _pollTimer.Stop();
        _pollTimer.Dispose();
        _client.TrafficLogged -= OnClientTrafficLogged;
        _client.Dispose();
        base.OnFormClosing(e);
    }

    /// <summary>
    /// 簡易工控指示燈控制項：ON 為亮綠色，OFF 為熄滅暗灰色。
    /// </summary>
    private sealed class LampIndicator : Control
    {
        private bool _isOn;
        private string _labelText = string.Empty;

        public LampIndicator()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsOn
        {
            get => _isOn;
            set
            {
                if (_isOn == value)
                {
                    return;
                }

                _isOn = value;
                Invalidate();
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string LabelText
        {
            get => _labelText;
            set
            {
                _labelText = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            const int diameter = 22;
            int circleX = 6;
            int circleY = (Height - diameter) / 2;

            Color fillColor = _isOn ? Color.LimeGreen : Color.FromArgb(64, 64, 64);
            Color borderColor = _isOn ? Color.DarkGreen : Color.FromArgb(40, 40, 40);

            using (var brush = new SolidBrush(fillColor))
            using (var pen = new Pen(borderColor, 1.5f))
            {
                e.Graphics.FillEllipse(brush, circleX, circleY, diameter, diameter);
                e.Graphics.DrawEllipse(pen, circleX, circleY, diameter, diameter);
            }

            var textRect = new Rectangle(circleX + diameter + 6, 0, Width - (circleX + diameter + 8), Height);
            TextRenderer.DrawText(
                e.Graphics,
                _labelText,
                Font,
                textRect,
                ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }
}
