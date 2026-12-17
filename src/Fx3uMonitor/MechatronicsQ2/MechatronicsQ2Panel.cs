using Fx3uMonitor.Communication;

namespace Fx3uMonitor.MechatronicsQ2;

/// <summary>
/// 機電整合丙級第二題（方向判別與姿勢調整）操作與監控分頁面板。
/// 對應 COS1/COS2/ST-RST/EMS 開關、RL/GL/YL 指示燈與凹槽方向/計數顯示。
/// </summary>
public sealed class MechatronicsQ2Panel : UserControl
{
    private MechatronicsQ2Controller _controller;
    private IFx3uClient _client;

    private Label _lblEstopBanner = null!;
    private Label _lblDirectionValue = null!;
    private Label _lblVacuumHoldValue = null!;
    private Label _lblStepValue = null!;
    private Label _lblHomeValue = null!;
    private Label _lblLeftCount = null!;
    private Label _lblRightCount = null!;
    private Label _lblTotalCount = null!;

    private Label _lblRedLamp = null!;
    private Label _lblYellowLamp = null!;
    private Label _lblGreenLamp = null!;

    private Label _lblCos1Status = null!;
    private Label _lblCos2Status = null!;
    private Button _btnStartReset = null!;
    private Button _btnResetCount = null!;

    private GroupBox _grpMockHelpers = null!;
    private bool[] _latestXStates = new bool[Fx3uSerialClient.PointCount];
    private bool[] _latestYStates = new bool[Fx3uSerialClient.PointCount];
    private bool _mockEstopTriggered;

    public event Action? StateChangedRequested;

    public MechatronicsQ2Panel(IFx3uClient client, MechatronicsQ2Controller controller)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        InitializeComponent();
        RefreshView(_controller.GetSnapshot(), _latestYStates);
    }

    public MechatronicsQ2Panel(IFx3uClient client, MechatronicsQ2Controller controller, Q2StateMachine stateMachine)
        : this(client, controller)
    {
        _ = stateMachine;
    }

    public void BindClient(IFx3uClient client, MechatronicsQ2Controller controller)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _mockEstopTriggered = false;
        RefreshView(_controller.GetSnapshot(), _latestYStates);
    }

    public void BindClient(IFx3uClient client, MechatronicsQ2Controller controller, Q2StateMachine stateMachine)
    {
        _ = stateMachine;
        BindClient(client, controller);
    }

    public void UpdateLatestInputs(bool[] xStates)
    {
        _latestXStates = xStates;
    }

    public void RefreshView(Q2StatusSnapshot snapshot, Q2StateMachineSnapshot stateMachineSnapshot, bool[] yStates)
    {
        _ = stateMachineSnapshot;
        RefreshView(snapshot, yStates);
    }

    public void RefreshView(Q2StatusSnapshot snapshot, bool[] yStates)
    {
        _latestYStates = yStates;
        bool connected = _client.IsConnected;
        bool isMock = _client is MockFx3uClient;
        var io = _controller.IoMap;

        if (snapshot.IsEmergencyStop)
        {
            string holdText = snapshot.IsHoldingPart ? "（吸盤 C+ 保持吸取中，料件不掉落）" : "（電磁閥與馬達已斷電）";
            _lblEstopBanner.Text = $"⚠ EMS 緊急停止觸發中 {holdText} — 解除 EMS 後請切至復歸模式並按 ST/RST";
            _lblEstopBanner.BackColor = Color.Firebrick;
            _lblEstopBanner.ForeColor = Color.White;
        }
        else
        {
            _lblEstopBanner.Text = connected
                ? "● EMS 安全接點正常 (NC 閉合)"
                : "● 未連線至 PLC";
            _lblEstopBanner.BackColor = connected ? Color.Honeydew : Color.Gainsboro;
            _lblEstopBanner.ForeColor = connected ? Color.DarkGreen : Color.DimGray;
        }

        _lblDirectionValue.Text = snapshot.CurrentDirection switch
        {
            PartGrooveDirection.LeftSide => "左側凹槽 (s1=ON → B1 +90°)",
            PartGrooveDirection.RightSide => "右側凹槽 (s1=OFF → B2 -90°)",
            _ => "未判別"
        };

        _lblVacuumHoldValue.Text = snapshot.IsHoldingPart ? "吸取保持中 (ps1/C+ ON)" : "未吸取";
        _lblVacuumHoldValue.ForeColor = snapshot.IsHoldingPart ? Color.DarkBlue : Color.DimGray;

        _lblStepValue.Text = snapshot.WaitingStepTrigger
            ? $"{FormatStepName(snapshot.Step)} [調機暫停 #]"
            : FormatStepName(snapshot.Step);
        _lblHomeValue.Text = snapshot.IsAtMechanicalHome ? "機械原點就緒" : "未在機械原點";
        _lblHomeValue.ForeColor = snapshot.IsAtMechanicalHome ? Color.ForestGreen : Color.DarkOrange;

        _lblLeftCount.Text = snapshot.LeftGrooveCount.ToString();
        _lblRightCount.Text = snapshot.RightGrooveCount.ToString();
        _lblTotalCount.Text = snapshot.TotalCount.ToString();

        UpdateLampLabel(_lblRedLamp, "RL 紅燈 (運轉)", yStates[io.OutputRedLamp], Color.Crimson);
        UpdateLampLabel(_lblYellowLamp, "YL 黃燈 (復歸閃爍)", yStates[io.OutputYellowLamp], Color.Gold);
        UpdateLampLabel(_lblGreenLamp, "GL 綠燈 (待機)", yStates[io.OutputGreenLamp], Color.LimeGreen);

        _lblCos1Status.Text = snapshot.Cos1Mode == Q2Cos1Mode.WorkMode ? "COS1：工作模式" : "COS1：復歸模式";
        _lblCos2Status.Text = snapshot.Cos2Function switch
        {
            Q2Cos2Function.SingleCycle => "COS2：單一循環",
            Q2Cos2Function.ContinuousCycle => $"COS2：連續循環 ({snapshot.CycleCompletedCount}/4)",
            Q2Cos2Function.StepDebug => "COS2：指定功能 (調機 #)",
            _ => "COS2"
        };

        _btnStartReset.Enabled = connected && !snapshot.IsEmergencyStop;
        _btnStartReset.Text = snapshot.Cos1Mode == Q2Cos1Mode.HomingMode
            ? "ST/RST (執行復歸)"
            : (snapshot.WaitingStepTrigger ? "ST/RST (下一步 #)" : "ST/RST (啟動運轉)");

        _grpMockHelpers.Enabled = connected && isMock;
        _grpMockHelpers.Visible = isMock;
    }

    private void InitializeComponent()
    {
        Dock = DockStyle.Fill;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(8)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lblEstopBanner = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold),
            BorderStyle = BorderStyle.FixedSingle
        };

        layout.Controls.Add(_lblEstopBanner, 0, 0);
        layout.Controls.Add(BuildStatusGroup(), 0, 1);
        layout.Controls.Add(BuildCounterGroup(), 0, 2);
        layout.Controls.Add(BuildPanelControlsGroup(), 0, 3);
        layout.Controls.Add(BuildMockGroup(), 0, 4);

        Controls.Add(layout);
    }

    private GroupBox BuildStatusGroup()
    {
        var group = new GroupBox { Text = "料件方向、吸盤狀態與步進階段", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2 };
        for (int c = 0; c < 4; c++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(CreateHeaderLabel("料件凹槽方向 (s1 / X10)"), 0, 0);
        grid.Controls.Add(CreateHeaderLabel("真空吸盤 (ps1 / C+)"), 1, 0);
        grid.Controls.Add(CreateHeaderLabel("目前動作步序"), 2, 0);
        grid.Controls.Add(CreateHeaderLabel("機械原點狀態"), 3, 0);

        _lblDirectionValue = CreateValueLabel("未判別");
        _lblVacuumHoldValue = CreateValueLabel("未吸取");
        _lblStepValue = CreateValueLabel("待機");
        _lblHomeValue = CreateValueLabel("未在機械原點");

        grid.Controls.Add(_lblDirectionValue, 0, 1);
        grid.Controls.Add(_lblVacuumHoldValue, 1, 1);
        grid.Controls.Add(_lblStepValue, 2, 1);
        grid.Controls.Add(_lblHomeValue, 3, 1);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildCounterGroup()
    {
        var group = new GroupBox { Text = "排料計數 (轉至 0° 凹槽朝後排出)", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19f));

        _lblLeftCount = CreateCounterLabel("0", Color.ForestGreen);
        _lblRightCount = CreateCounterLabel("0", Color.RoyalBlue);
        _lblTotalCount = CreateCounterLabel("0", Color.DimGray);

        grid.Controls.Add(WrapCounter("左側凹槽件數", _lblLeftCount), 0, 0);
        grid.Controls.Add(WrapCounter("右側凹槽件數", _lblRightCount), 1, 0);
        grid.Controls.Add(WrapCounter("總完成件數", _lblTotalCount), 2, 0);

        _btnResetCount = new Button { Text = "計數歸零", Dock = DockStyle.Fill, Margin = new Padding(8, 10, 4, 10) };
        _btnResetCount.Click += (_, _) =>
        {
            _controller.ResetCounts();
            StateChangedRequested?.Invoke();
        };
        grid.Controls.Add(_btnResetCount, 3, 0);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildPanelControlsGroup()
    {
        var group = new GroupBox { Text = "控制面板狀態 (COS1 / COS2 / ST-RST / RL / YL / GL)", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 52f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 48f));

        var topFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };
        _lblCos1Status = new Label { Text = "COS1：復歸模式", Width = 160, Height = 30, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold) };
        _lblCos2Status = new Label { Text = "COS2：單一循環", Width = 210, Height = 30, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold) };
        _btnStartReset = new Button { Text = "ST/RST (啟動/復歸)", Width = 180, Height = 34, BackColor = Color.LightSteelBlue };
        _btnStartReset.Click += (_, _) =>
        {
            try
            {
                _controller.PressStartReset(_latestXStates, _latestYStates);
                StateChangedRequested?.Invoke();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "操作提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        topFlow.Controls.AddRange([_lblCos1Status, _lblCos2Status, _btnStartReset]);

        var lampFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };
        _lblRedLamp = CreateLampPill("RL 紅燈 (運轉)");
        _lblYellowLamp = CreateLampPill("YL 黃燈 (復歸閃爍)");
        _lblGreenLamp = CreateLampPill("GL 綠燈 (待機)");
        lampFlow.Controls.AddRange([_lblRedLamp, _lblYellowLamp, _lblGreenLamp]);

        layout.Controls.Add(topFlow, 0, 0);
        layout.Controls.Add(lampFlow, 0, 1);
        group.Controls.Add(layout);
        return group;
    }

    private GroupBox BuildMockGroup()
    {
        _grpMockHelpers = new GroupBox
        {
            Text = "Mock 模擬切換與感測器快捷面板（無實體 PLC 時用於模擬 COS1 / COS2 / 料件 / EMS）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8)
        };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };

        var btnSetHome = new Button { Text = "切復歸模式並回原點", Width = 145, Height = 32, Margin = new Padding(4) };
        var btnModeSingle = new Button { Text = "工作：單一循環", Width = 120, Height = 32, Margin = new Padding(4) };
        var btnModeContinuous = new Button { Text = "工作：連續循環(4)", Width = 135, Height = 32, Margin = new Padding(4) };
        var btnModeDebug = new Button { Text = "工作：調機(#)", Width = 120, Height = 32, Margin = new Padding(4) };
        var btnSimLeft = new Button { Text = "模擬：左側凹槽件", Width = 130, Height = 32, Margin = new Padding(4) };
        var btnSimRight = new Button { Text = "模擬：右側凹槽件", Width = 130, Height = 32, Margin = new Padding(4) };
        var btnToggleEstop = new Button { Text = "切換急停 EMS", Width = 120, Height = 32, Margin = new Padding(4), BackColor = Color.LightCoral };

        btnSetHome.Click += (_, _) => SetMockHomeAndMode(workMode: false, stepDebug: false, continuous: false);
        btnModeSingle.Click += (_, _) => SetMockHomeAndMode(workMode: true, stepDebug: false, continuous: false);
        btnModeContinuous.Click += (_, _) => SetMockHomeAndMode(workMode: true, stepDebug: false, continuous: true);
        btnModeDebug.Click += (_, _) => SetMockHomeAndMode(workMode: true, stepDebug: true, continuous: false);
        btnSimLeft.Click += (_, _) => _ = SimulateCycleAsync(leftGroove: true);
        btnSimRight.Click += (_, _) => _ = SimulateCycleAsync(leftGroove: false);
        btnToggleEstop.Click += (_, _) => ToggleMockEmergencyStop();

        flow.Controls.AddRange([btnSetHome, btnModeSingle, btnModeContinuous, btnModeDebug, btnSimLeft, btnSimRight, btnToggleEstop]);
        _grpMockHelpers.Controls.Add(flow);
        return _grpMockHelpers;
    }

    private void SetMockHomeAndMode(bool workMode, bool stepDebug, bool continuous)
    {
        if (_client is not MockFx3uClient mock)
        {
            return;
        }

        var io = _controller.IoMap;
        mock.SetX(io.InputEmergencyStop, !_mockEstopTriggered);
        mock.SetX(io.InputFeedRetractLimit, true);
        mock.SetX(io.InputLiftUpperLimit, true);
        mock.SetX(io.InputRotaryZeroLimit, true);
        mock.SetX(io.InputVacuumPressureSwitch, false);
        mock.SetX(io.InputCos1WorkMode, workMode);
        mock.SetX(io.InputCos2StepMode, stepDebug);
        mock.SetX(io.InputCos2ContinuousMode, continuous);
        StateChangedRequested?.Invoke();
    }

    private async Task SimulateCycleAsync(bool leftGroove)
    {
        if (_client is not MockFx3uClient mock)
        {
            return;
        }

        var io = _controller.IoMap;
        mock.SetX(io.InputPartDirectionSensor, leftGroove);
        mock.SetX(io.InputFeedRetractLimit, false);
        mock.SetX(io.InputFeedExtendLimit, true);
        StateChangedRequested?.Invoke();
        await Task.Delay(250);

        mock.SetX(io.InputFeedExtendLimit, false);
        mock.SetX(io.InputFeedRetractLimit, true);
        StateChangedRequested?.Invoke();
        await Task.Delay(250);

        mock.SetX(io.InputRotaryZeroLimit, false);
        mock.SetX(leftGroove ? io.InputRotaryPlus90Limit : io.InputRotaryMinus90Limit, true);
        StateChangedRequested?.Invoke();
        await Task.Delay(250);

        mock.SetX(io.InputLiftUpperLimit, false);
        mock.SetX(io.InputLiftLowerLimit, true);
        mock.SetX(io.InputVacuumPressureSwitch, true);
        StateChangedRequested?.Invoke();
        await Task.Delay(250);

        mock.SetX(io.InputLiftLowerLimit, false);
        mock.SetX(io.InputLiftUpperLimit, true);
        StateChangedRequested?.Invoke();
        await Task.Delay(250);

        mock.SetX(io.InputRotaryPlus90Limit, false);
        mock.SetX(io.InputRotaryMinus90Limit, false);
        mock.SetX(io.InputRotaryZeroLimit, true);
        StateChangedRequested?.Invoke();
        await Task.Delay(250);

        mock.SetX(io.InputLiftUpperLimit, false);
        mock.SetX(io.InputLiftLowerLimit, true);
        mock.SetX(io.InputVacuumPressureSwitch, false);
        StateChangedRequested?.Invoke();
        await Task.Delay(250);

        mock.SetX(io.InputLiftLowerLimit, false);
        mock.SetX(io.InputLiftUpperLimit, true);
        StateChangedRequested?.Invoke();
    }

    private void ToggleMockEmergencyStop()
    {
        if (_client is not MockFx3uClient mock)
        {
            return;
        }

        _mockEstopTriggered = !_mockEstopTriggered;
        mock.SetX(_controller.IoMap.InputEmergencyStop, !_mockEstopTriggered);
        StateChangedRequested?.Invoke();
    }

    private static Label CreateLampPill(string text) => new()
    {
        Text = text,
        Width = 175,
        Height = 30,
        TextAlign = ContentAlignment.MiddleCenter,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 12, 0),
        Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Bold)
    };

    private static void UpdateLampLabel(Label label, string text, bool isOn, Color onColor)
    {
        label.Text = isOn ? $"● {text}" : $"○ {text}";
        label.BackColor = isOn ? onColor : Color.FromArgb(60, 60, 60);
        label.ForeColor = isOn && onColor == Color.Gold ? Color.Black : Color.White;
    }

    private static Label CreateHeaderLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Bold)
    };

    private static Label CreateValueLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        BorderStyle = BorderStyle.FixedSingle,
        Font = new Font("Microsoft JhengHei UI", 10f, FontStyle.Bold),
        Margin = new Padding(4)
    };

    private static Label CreateCounterLabel(string text, Color color) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = color,
        Font = new Font("Consolas", 18f, FontStyle.Bold)
    };

    private static Panel WrapCounter(string caption, Label valueLabel)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(new Label { Text = caption, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter }, 0, 0);
        panel.Controls.Add(valueLabel, 0, 1);
        return panel;
    }

    private static string FormatStepName(Q2Step step) => step switch
    {
        Q2Step.Standby => "待機狀態 (GL 亮)",
        Q2Step.Homing => "復歸模式執行中 (YL 閃爍)",
        Q2Step.FeedExtend => "推料缸 A 伸出判別 s1 (#)",
        Q2Step.FeedRetract => "推料缸 A 縮回至 a0",
        Q2Step.RotaryToPick => "迴轉缸 B 轉至吸取角 (#)",
        Q2Step.LiftDownAndPick => "升降下降吸取 C+ (#)",
        Q2Step.LiftUpWithPart => "升降吸料回上位 d0",
        Q2Step.RotaryToZero => "迴轉缸轉回 0° (凹槽朝後 #)",
        Q2Step.LiftDownAndRelease => "升降下降放料 C- (#)",
        Q2Step.LiftUpComplete => "升降回上位完成排料",
        Q2Step.EmergencyStop => "緊急停止鎖定 (EMS)",
        _ => step.ToString()
    };
}
