using System.Text.Json;
using Fx3uMonitor.Communication;
using Fx3uMonitor.MechatronicsQ2;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Fx3uMonitor.Vision;

/// <summary>
/// 階段三：Google Teachable Machine 視覺辨識分頁面板。
/// 支援 111(黃燈 Y16)、222(紅燈 Y15)、000(不亮燈) 規則、虛實同動與入料槽工件管理。
/// </summary>
public sealed class TeachableMachineVisionPanel : UserControl
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private VirtualPhysicalTwinClient _twinClient;
    private readonly FeedingChuteManager _chuteManager;
    private VisionPlcCoordinator _coordinator;
    private readonly string _hostFolderPath;

    private WebView2 _webView = null!;
    private TextBox _txtModelUrl = null!;
    private Button _btnLoadModel = null!;
    private Label _lblModelStatus = null!;

    private Button _btnToggleWebcam = null!;
    private CheckBox _chkMirror = null!;
    private Button _btnSelectImage = null!;

    private Label _lblTopResult = null!;
    private Label _lblEvaluationSummary = null!;
    private Label _lblVirtualYellowLamp = null!;
    private Label _lblVirtualRedLamp = null!;
    private Label _lblTwinSyncStatus = null!;
    private TableLayoutPanel _predictionBarsPanel = null!;

    private CheckBox _chkEnablePlcLink = null!;
    private CheckBox _chkExclusiveMode = null!;
    private NumericUpDown _numThreshold = null!;
    private NumericUpDown _numStableFrames = null!;
    private Button _btnAutoAssignY = null!;
    private FlowLayoutPanel _ruleMappingsPanel = null!;

    private Label _lblChuteSummary = null!;
    private CheckBox _chkAutoAddToChute = null!;
    private FlowLayoutPanel _chuteVisualPanel = null!;
    private TextBox _txtVisionLog = null!;

    private readonly Dictionary<string, (ProgressBar Bar, Label PercentLabel)> _predictionRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ComboBox> _ruleCombos = new(StringComparer.OrdinalIgnoreCase);

    private bool _webViewReady;
    private bool _hostReady;
    private bool _modelLoaded;
    private bool _webcamRunning;
    private bool _autoLoadTriggered;
    private string? _lastLoggedSummary;
    private string? _lastAutoAddedLabel;

    public event Action? PlcOutputChanged;

    public TeachableMachineVisionPanel(VirtualPhysicalTwinClient twinClient, FeedingChuteManager chuteManager)
    {
        _twinClient = twinClient ?? throw new ArgumentNullException(nameof(twinClient));
        _chuteManager = chuteManager ?? throw new ArgumentNullException(nameof(chuteManager));
        _coordinator = CreateCoordinator(_twinClient);
        _hostFolderPath = Path.Combine(Path.GetTempPath(), "Fx3uMonitor_TMHost", Guid.NewGuid().ToString("N"));

        InitializeComponent();
        _chuteManager.ChuteChanged += OnChuteChanged;
        _twinClient.TwinStateUpdated += OnTwinStateUpdated;
        RefreshChuteVisual();
        RefreshVirtualLampIndicators();
        HandleCreated += OnPanelHandleCreated;
    }

    public void BindClient(VirtualPhysicalTwinClient twinClient)
    {
        _twinClient.TwinStateUpdated -= OnTwinStateUpdated;
        _twinClient = twinClient ?? throw new ArgumentNullException(nameof(twinClient));
        _twinClient.TwinStateUpdated += OnTwinStateUpdated;

        var oldRules = _coordinator.GetRules();
        double threshold = _coordinator.ConfidenceThreshold;
        int stableFrames = _coordinator.RequiredConsecutiveFrames;
        bool linkEnabled = _coordinator.IsPlcLinkEnabled;
        bool exclusive = _coordinator.ExclusiveOutputMode;

        _coordinator = new VisionPlcCoordinator(_twinClient)
        {
            ConfidenceThreshold = threshold,
            RequiredConsecutiveFrames = stableFrames,
            IsPlcLinkEnabled = linkEnabled,
            ExclusiveOutputMode = exclusive
        };

        foreach (VisionPlcRule rule in oldRules)
        {
            _coordinator.SetRuleMapping(rule.Label, rule.YPointIndex);
        }

        RefreshVirtualLampIndicators();
        AppendVisionLog("已同步切換虛實同動 PLC 通訊用戶端。");
    }

    private static VisionPlcCoordinator CreateCoordinator(IFx3uClient client) => new(client)
    {
        ConfidenceThreshold = 0.80,
        RequiredConsecutiveFrames = 3,
        IsPlcLinkEnabled = true,
        ExclusiveOutputMode = true
    };

    private void InitializeComponent()
    {
        Dock = DockStyle.Fill;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(8)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        root.Controls.Add(BuildModelBar(), 0, 0);

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));

        split.Controls.Add(BuildLeftCameraPane(), 0, 0);
        split.Controls.Add(BuildRightAnalysisPane(), 1, 0);

        root.Controls.Add(split, 0, 1);
        Controls.Add(root);
    }

    private Control BuildModelBar()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));

        var lblUrl = new Label
        {
            Text = "Teachable Machine 模型網址：",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 10, 6, 0)
        };

        _txtModelUrl = new TextBox
        {
            Text = TeachableMachineUrlHelper.DefaultModelUrl,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 6, 8, 6)
        };

        _btnLoadModel = new Button
        {
            Text = "載入模型",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 8, 4)
        };
        _btnLoadModel.Click += async (_, _) => await LoadModelFromInputAsync();

        _lblModelStatus = new Label
        {
            Text = "● 初始化視覺引擎中...",
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.DimGray
        };

        panel.Controls.Add(lblUrl, 0, 0);
        panel.Controls.Add(_txtModelUrl, 1, 0);
        panel.Controls.Add(_btnLoadModel, 2, 0);
        panel.Controls.Add(_lblModelStatus, 3, 0);
        return panel;
    }

    private Control BuildLeftCameraPane()
    {
        var grp = new GroupBox
        {
            Text = "影像輸入與即時預覽 (Webcam / 圖片)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

        _webView = new WebView2 { Dock = DockStyle.Fill };

        var controlsBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0)
        };

        _btnToggleWebcam = new Button
        {
            Text = "啟動攝影機",
            Width = 105,
            Height = 30,
            Enabled = false,
            Margin = new Padding(0, 0, 8, 0)
        };
        _btnToggleWebcam.Click += async (_, _) => await ToggleWebcamAsync();

        _chkMirror = new CheckBox
        {
            Text = "鏡像翻轉",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 6, 10, 0)
        };
        _chkMirror.CheckedChanged += async (_, _) =>
        {
            if (_hostReady)
            {
                string jsArg = _chkMirror.Checked ? "true" : "false";
                await _webView.CoreWebView2.ExecuteScriptAsync($"window.tmHost.setMirror({jsArg});");
            }
        };

        _btnSelectImage = new Button
        {
            Text = "選擇圖片測試...",
            Width = 125,
            Height = 30,
            Enabled = false
        };
        _btnSelectImage.Click += async (_, _) => await SelectAndPredictImageAsync();

        controlsBar.Controls.Add(_btnToggleWebcam);
        controlsBar.Controls.Add(_chkMirror);
        controlsBar.Controls.Add(_btnSelectImage);

        layout.Controls.Add(_webView, 0, 0);
        layout.Controls.Add(controlsBar, 0, 1);
        grp.Controls.Add(layout);
        return grp;
    }

    private Control BuildRightAnalysisPane()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 18));

        layout.Controls.Add(BuildPredictionGroup(), 0, 0);
        layout.Controls.Add(BuildPlcMappingGroup(), 0, 1);
        layout.Controls.Add(BuildFeedingChuteGroup(), 0, 2);
        layout.Controls.Add(BuildVisionLogGroup(), 0, 3);
        return layout;
    }

    private Control BuildPredictionGroup()
    {
        var grp = new GroupBox
        {
            Text = "辨識結果與虛實燈號狀態 (111=黃燈 / 222=紅燈 / 000=不亮燈)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var topRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1
        };
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));

        _lblTopResult = new Label
        {
            Text = "最高類別：--",
            Dock = DockStyle.Fill,
            Font = new Font("Microsoft JhengHei UI", 11f, FontStyle.Bold),
            ForeColor = Color.MidnightBlue,
            TextAlign = ContentAlignment.MiddleLeft
        };

        _lblVirtualYellowLamp = new Label
        {
            Text = "黃燈 (Y16)",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(3)
        };

        _lblVirtualRedLamp = new Label
        {
            Text = "紅燈 (Y15)",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(3)
        };

        _lblTwinSyncStatus = new Label
        {
            Text = "● 虛實同動待命",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.ForestGreen,
            Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Bold)
        };

        topRow.Controls.Add(_lblTopResult, 0, 0);
        topRow.Controls.Add(_lblVirtualYellowLamp, 1, 0);
        topRow.Controls.Add(_lblVirtualRedLamp, 2, 0);
        topRow.Controls.Add(_lblTwinSyncStatus, 3, 0);

        _lblEvaluationSummary = new Label
        {
            Text = "等待模型載入...",
            Dock = DockStyle.Fill,
            ForeColor = Color.DimGray,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft
        };

        _predictionBarsPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            AutoScroll = true
        };
        _predictionBarsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
        _predictionBarsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _predictionBarsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));

        layout.Controls.Add(topRow, 0, 0);
        layout.Controls.Add(_lblEvaluationSummary, 0, 1);
        layout.Controls.Add(_predictionBarsPanel, 0, 2);
        grp.Controls.Add(layout);
        return grp;
    }

    private Control BuildPlcMappingGroup()
    {
        var grp = new GroupBox
        {
            Text = "FX3U PLC 連動輸出設定",
            Dock = DockStyle.Fill,
            Padding = new Padding(8)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var row1 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        _chkEnablePlcLink = new CheckBox
        {
            Text = "啟用 PLC 連動輸出",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 2, 12, 0)
        };
        _chkEnablePlcLink.CheckedChanged += (_, _) =>
        {
            _coordinator.IsPlcLinkEnabled = _chkEnablePlcLink.Checked;
            AppendVisionLog(_chkEnablePlcLink.Checked ? "已啟用視覺→PLC Y接點連動。" : "已停用視覺→PLC Y接點連動。");
        };

        _chkExclusiveMode = new CheckBox
        {
            Text = "互斥輸出 (切換或 000 時自動滅燈)",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 2, 0, 0)
        };
        _chkExclusiveMode.CheckedChanged += (_, _) => _coordinator.ExclusiveOutputMode = _chkExclusiveMode.Checked;

        row1.Controls.Add(_chkEnablePlcLink);
        row1.Controls.Add(_chkExclusiveMode);

        var row2 = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        row2.Controls.Add(new Label { Text = "信心門檻 (%):", AutoSize = true, Margin = new Padding(0, 5, 4, 0) });
        _numThreshold = new NumericUpDown
        {
            Minimum = 50,
            Maximum = 99,
            Value = 80,
            Width = 54,
            Margin = new Padding(0, 1, 10, 0)
        };
        _numThreshold.ValueChanged += (_, _) => _coordinator.ConfidenceThreshold = (double)_numThreshold.Value / 100.0;

        row2.Controls.Add(new Label { Text = "穩定幀數:", AutoSize = true, Margin = new Padding(0, 5, 4, 0) });
        _numStableFrames = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 15,
            Value = 3,
            Width = 48,
            Margin = new Padding(0, 1, 10, 0)
        };
        _numStableFrames.ValueChanged += (_, _) => _coordinator.RequiredConsecutiveFrames = (int)_numStableFrames.Value;

        _btnAutoAssignY = new Button
        {
            Text = "套用預設燈號",
            Width = 110,
            Height = 25,
            Enabled = false
        };
        _btnAutoAssignY.Click += (_, _) => ApplyDefaultLampMappings();

        row2.Controls.Add(_numThreshold);
        row2.Controls.Add(_numStableFrames);
        row2.Controls.Add(_btnAutoAssignY);

        _ruleMappingsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true
        };

        layout.Controls.Add(row1, 0, 0);
        layout.Controls.Add(row2, 0, 1);
        layout.Controls.Add(_ruleMappingsPanel, 0, 2);
        grp.Controls.Add(layout);
        return grp;
    }

    private Control BuildFeedingChuteGroup()
    {
        var grp = new GroupBox
        {
            Text = "入料槽工件管理（支援手動與視覺自動入料）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var btnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        var btnAdd111 = new Button { Text = "+ 111 工件", Width = 88, Height = 26, Margin = new Padding(0, 1, 6, 0) };
        btnAdd111.Click += (_, _) => AddWorkpieceManual(FeedingWorkpieceKind.Yellow);

        var btnAdd222 = new Button { Text = "+ 222 工件", Width = 88, Height = 26, Margin = new Padding(0, 1, 6, 0) };
        btnAdd222.Click += (_, _) => AddWorkpieceManual(FeedingWorkpieceKind.Silver);

        var btnFeedNext = new Button { Text = "進料下一件", Width = 92, Height = 26, Margin = new Padding(0, 1, 6, 0) };
        btnFeedNext.Click += (_, _) => FeedNextFromChute();

        var btnClearChute = new Button { Text = "清空", Width = 54, Height = 26, Margin = new Padding(0, 1, 8, 0) };
        btnClearChute.Click += (_, _) =>
        {
            _chuteManager.Clear();
            AppendVisionLog("已清空入料槽。");
        };

        _chkAutoAddToChute = new CheckBox
        {
            Text = "視覺自動入料",
            AutoSize = true,
            Checked = false,
            Margin = new Padding(0, 4, 6, 0)
        };

        _lblChuteSummary = new Label
        {
            Text = "0/8 件",
            AutoSize = true,
            Margin = new Padding(4, 5, 0, 0),
            Font = new Font("Microsoft JhengHei UI", 9f, FontStyle.Bold)
        };

        btnBar.Controls.Add(btnAdd111);
        btnBar.Controls.Add(btnAdd222);
        btnBar.Controls.Add(btnFeedNext);
        btnBar.Controls.Add(btnClearChute);
        btnBar.Controls.Add(_chkAutoAddToChute);
        btnBar.Controls.Add(_lblChuteSummary);

        _chuteVisualPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoScroll = true,
            BackColor = Color.WhiteSmoke,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(4)
        };

        layout.Controls.Add(btnBar, 0, 0);
        layout.Controls.Add(_chuteVisualPanel, 0, 1);
        grp.Controls.Add(layout);
        return grp;
    }

    private Control BuildVisionLogGroup()
    {
        var grp = new GroupBox
        {
            Text = "視覺辨識與入料紀錄",
            Dock = DockStyle.Fill,
            Padding = new Padding(6)
        };

        _txtVisionLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.White,
            Font = new Font("Consolas", 8.5f)
        };

        grp.Controls.Add(_txtVisionLog);
        return grp;
    }

    private async void OnPanelHandleCreated(object? sender, EventArgs e)
    {
        if (_webViewReady)
        {
            return;
        }

        await InitializeWebViewAsync();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            Directory.CreateDirectory(_hostFolderPath);
            string htmlPath = Path.Combine(_hostFolderPath, "index.html");
            await File.WriteAllTextAsync(htmlPath, TeachableMachineHostHtml.BuildHtml());

            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Fx3uMonitor",
                "WebView2");
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await _webView.EnsureCoreWebView2Async(env);

            _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                TeachableMachineHostHtml.VirtualHostName,
                _hostFolderPath,
                CoreWebView2HostResourceAccessKind.Allow);

            _webView.CoreWebView2.PermissionRequested += (_, args) =>
            {
                if (args.PermissionKind == CoreWebView2PermissionKind.Camera)
                {
                    args.State = CoreWebView2PermissionState.Allow;
                }
            };

            _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            _webViewReady = true;
            _webView.CoreWebView2.Navigate($"https://{TeachableMachineHostHtml.VirtualHostName}/index.html");
        }
        catch (Exception ex)
        {
            _lblModelStatus.Text = "● WebView2 初始化失敗";
            _lblModelStatus.ForeColor = Color.Firebrick;
            AppendVisionLog($"[ERROR] WebView2 初始化失敗：{ex.Message}");
        }
    }

    private async Task LoadModelFromInputAsync()
    {
        if (!_hostReady)
        {
            MessageBox.Show(this, "視覺引擎尚未就緒，請稍候再試。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string normalizedUrl;
        try
        {
            normalizedUrl = TeachableMachineUrlHelper.NormalizeModelUrl(_txtModelUrl.Text);
            _txtModelUrl.Text = normalizedUrl;
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, "網址格式錯誤", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _btnLoadModel.Enabled = false;
        _lblModelStatus.Text = "● 載入模型中...";
        _lblModelStatus.ForeColor = Color.DarkOrange;
        AppendVisionLog($"開始載入模型：{normalizedUrl}");

        string serializedUrl = JsonSerializer.Serialize(normalizedUrl);
        await _webView.CoreWebView2.ExecuteScriptAsync($"window.tmHost.loadModel({serializedUrl});");
    }

    private async Task ToggleWebcamAsync()
    {
        if (!_hostReady || !_modelLoaded)
        {
            return;
        }

        if (_webcamRunning)
        {
            await _webView.CoreWebView2.ExecuteScriptAsync("window.tmHost.stopWebcam();");
        }
        else
        {
            string mirrorArg = _chkMirror.Checked ? "true" : "false";
            await _webView.CoreWebView2.ExecuteScriptAsync($"window.tmHost.startWebcam({mirrorArg});");
        }
    }

    private async Task SelectAndPredictImageAsync()
    {
        if (!_hostReady || !_modelLoaded)
        {
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "選擇要測試辨識的圖片",
            Filter = "圖片檔案 (*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.jpg;*.jpeg;*.png;*.bmp;*.webp|所有檔案 (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(dialog.FileName);
            string ext = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            string mime = ext switch
            {
                ".png" => "image/png",
                ".bmp" => "image/bmp",
                ".webp" => "image/webp",
                _ => "image/jpeg"
            };
            string dataUrl = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
            string serialized = JsonSerializer.Serialize(dataUrl);
            await _webView.CoreWebView2.ExecuteScriptAsync($"window.tmHost.predictImageDataUrl({serialized});");
        }
        catch (Exception ex)
        {
            AppendVisionLog($"[ERROR] 讀取圖片失敗：{ex.Message}");
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string json = e.TryGetWebMessageAsString();
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("type", out JsonElement typeProp))
            {
                return;
            }

            string? type = typeProp.GetString();
            switch (type)
            {
                case "hostReady":
                    _hostReady = true;
                    _lblModelStatus.Text = "● 引擎就緒，準備載入預設模型";
                    if (!_autoLoadTriggered)
                    {
                        _autoLoadTriggered = true;
                        _ = LoadModelFromInputAsync();
                    }
                    break;

                case "modelLoaded":
                    HandleModelLoaded(doc.RootElement);
                    break;

                case "webcamState":
                    bool running = doc.RootElement.TryGetProperty("running", out JsonElement runProp) && runProp.GetBoolean();
                    _webcamRunning = running;
                    _btnToggleWebcam.Text = running ? "停止攝影機" : "啟動攝影機";
                    if (!running)
                    {
                        _coordinator.ResetStabilityState();
                        _lastAutoAddedLabel = null;
                    }
                    break;

                case "prediction":
                    HandlePredictionMessage(doc.RootElement);
                    break;

                case "error":
                    string errMsg = doc.RootElement.TryGetProperty("message", out JsonElement msgProp)
                        ? msgProp.GetString() ?? "未知錯誤"
                        : "未知錯誤";
                    _btnLoadModel.Enabled = true;
                    _lblModelStatus.Text = "● 發生錯誤";
                    _lblModelStatus.ForeColor = Color.Firebrick;
                    AppendVisionLog($"[ERROR] {errMsg}");
                    break;
            }
        }
        catch (Exception ex)
        {
            AppendVisionLog($"[ERROR] 解析視覺訊息失敗：{ex.Message}");
        }
    }

    private void HandleModelLoaded(JsonElement root)
    {
        _btnLoadModel.Enabled = true;
        _modelLoaded = true;
        _btnToggleWebcam.Enabled = true;
        _btnSelectImage.Enabled = true;
        _btnAutoAssignY.Enabled = true;

        string modelName = root.TryGetProperty("modelName", out JsonElement nameProp)
            ? nameProp.GetString() ?? "tm-image-model"
            : "tm-image-model";

        int imageSize = root.TryGetProperty("imageSize", out JsonElement sizeProp) && sizeProp.TryGetInt32(out int sz)
            ? sz
            : 224;

        var labels = new List<string>();
        if (root.TryGetProperty("labels", out JsonElement labelsProp) && labelsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in labelsProp.EnumerateArray())
            {
                string? label = item.GetString();
                if (!string.IsNullOrWhiteSpace(label))
                {
                    labels.Add(label);
                }
            }
        }

        _coordinator.SetLabels(labels);
        RebuildPredictionBars(labels);
        RebuildRuleMappings(labels);

        _lblModelStatus.Text = $"● 已載入：{modelName} ({labels.Count} 類, {imageSize}px)";
        _lblModelStatus.ForeColor = Color.ForestGreen;
        _lblEvaluationSummary.Text = "模型已就緒，請啟動攝影機或選擇圖片測試。";
        AppendVisionLog($"模型載入成功：{modelName}，類別：[{string.Join(", ", labels)}]");
    }

    private void HandlePredictionMessage(JsonElement root)
    {
        string source = root.TryGetProperty("source", out JsonElement srcProp)
            ? srcProp.GetString() ?? "webcam"
            : "webcam";

        var items = new List<VisionPredictionItem>();
        if (root.TryGetProperty("predictions", out JsonElement predsProp) && predsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement el in predsProp.EnumerateArray())
            {
                string className = el.TryGetProperty("className", out JsonElement cProp) ? cProp.GetString() ?? "" : "";
                double prob = el.TryGetProperty("probability", out JsonElement pProp) ? pProp.GetDouble() : 0.0;
                if (!string.IsNullOrEmpty(className))
                {
                    items.Add(new VisionPredictionItem(className, Math.Clamp(prob, 0.0, 1.0)));
                }
            }
        }

        var result = new VisionInferenceResult(DateTimeOffset.Now, source, items);
        UpdatePredictionBars(items);

        bool isSingleImage = string.Equals(source, "image", StringComparison.OrdinalIgnoreCase);
        VisionEvaluationOutcome outcome = _coordinator.EvaluateAndApply(result, isSingleImage);

        // 若主要 PLC 尚未連線但處於虛實同動模式，仍同步更新虛擬雙生燈號
        if (outcome.IsStable && _coordinator.IsPlcLinkEnabled && !_twinClient.IsConnected && _twinClient.IsTwinSyncEnabled)
        {
            SyncVirtualTwinLampsOnly(outcome.TriggeredYIndex);
        }

        if (outcome.TopLabel is not null)
        {
            _lblTopResult.Text = $"最高類別：{outcome.TopLabel} ({outcome.TopProbability:P1})";
            _lblTopResult.ForeColor = outcome.MeetsThreshold ? Color.ForestGreen : Color.MidnightBlue;
        }
        else
        {
            _lblTopResult.Text = "最高類別：--";
            _lblTopResult.ForeColor = Color.DimGray;
        }

        _lblEvaluationSummary.Text = outcome.Summary;
        RefreshVirtualLampIndicators();

        if (outcome.IsStable && _chkAutoAddToChute.Checked && outcome.TriggeredLabel is not null)
        {
            if (isSingleImage || !string.Equals(_lastAutoAddedLabel, outcome.TriggeredLabel, StringComparison.OrdinalIgnoreCase))
            {
                _lastAutoAddedLabel = outcome.TriggeredLabel;
                if (_chuteManager.TryAddFromVisionLabel(outcome.TriggeredLabel, out _, out string chuteMsg))
                {
                    AppendVisionLog(chuteMsg);
                }
            }
        }

        if (outcome.PlcApplied)
        {
            PlcOutputChanged?.Invoke();
        }

        if (outcome.IsStable && !string.Equals(_lastLoggedSummary, outcome.Summary, StringComparison.Ordinal))
        {
            _lastLoggedSummary = outcome.Summary;
            AppendVisionLog(outcome.Summary);
        }
    }

    private void SyncVirtualTwinLampsOnly(int? targetY)
    {
        if (_coordinator.ExclusiveOutputMode)
        {
            foreach (int yIndex in _coordinator.GetRules().Where(r => r.YPointIndex.HasValue).Select(r => r.YPointIndex!.Value).Distinct())
            {
                if (targetY != yIndex)
                {
                    _twinClient.SetVirtualY(yIndex, false);
                }
            }
        }

        if (targetY.HasValue)
        {
            _twinClient.SetVirtualY(targetY.Value, true);
        }
    }

    private void AddWorkpieceManual(FeedingWorkpieceKind kind)
    {
        _chuteManager.TryAddWorkpiece(kind, "手動投入", out _, out string msg);
        AppendVisionLog(msg);
    }

    private void FeedNextFromChute()
    {
        if (_chuteManager.TryFeedNext(_twinClient.VirtualTwin, out FeedingChuteItem? fedItem, out string msg) && fedItem is not null)
        {
            AppendVisionLog(msg);
            if (_twinClient.IsConnected && _twinClient.IsTwinSyncEnabled)
            {
                int targetLamp = fedItem.Kind == FeedingWorkpieceKind.Yellow
                    ? MechatronicsQ2Map.Y16
                    : MechatronicsQ2Map.Y15;
                int otherLamp = fedItem.Kind == FeedingWorkpieceKind.Yellow
                    ? MechatronicsQ2Map.Y15
                    : MechatronicsQ2Map.Y16;
                _twinClient.ForceY(otherLamp, false);
                _twinClient.ForceY(targetLamp, true);
                PlcOutputChanged?.Invoke();
            }
            else if (_twinClient.IsTwinSyncEnabled)
            {
                int targetLamp = fedItem.Kind == FeedingWorkpieceKind.Yellow
                    ? MechatronicsQ2Map.Y16
                    : MechatronicsQ2Map.Y15;
                SyncVirtualTwinLampsOnly(targetLamp);
                RefreshVirtualLampIndicators();
            }
        }
        else
        {
            AppendVisionLog(msg);
        }
    }

    private void OnChuteChanged()
    {
        if (InvokeRequired)
        {
            BeginInvoke(RefreshChuteVisual);
        }
        else
        {
            RefreshChuteVisual();
        }
    }

    private void OnTwinStateUpdated(bool[] xStates, bool[] yStates)
    {
        if (InvokeRequired)
        {
            BeginInvoke(RefreshVirtualLampIndicators);
        }
        else
        {
            RefreshVirtualLampIndicators();
        }
    }

    private void RefreshVirtualLampIndicators()
    {
        bool[] yStates = _twinClient.GetVirtualYStates();
        bool yellowOn = yStates[MechatronicsQ2Map.Y16];
        bool redOn = yStates[MechatronicsQ2Map.Y15];

        _lblVirtualYellowLamp.BackColor = yellowOn ? Color.Gold : Color.Gainsboro;
        _lblVirtualYellowLamp.ForeColor = yellowOn ? Color.Black : Color.DimGray;
        _lblVirtualYellowLamp.Font = new Font("Microsoft JhengHei UI", 9f, yellowOn ? FontStyle.Bold : FontStyle.Regular);

        _lblVirtualRedLamp.BackColor = redOn ? Color.Crimson : Color.Gainsboro;
        _lblVirtualRedLamp.ForeColor = redOn ? Color.White : Color.DimGray;
        _lblVirtualRedLamp.Font = new Font("Microsoft JhengHei UI", 9f, redOn ? FontStyle.Bold : FontStyle.Regular);

        if (_twinClient.IsConnected && _twinClient.IsTwinSyncEnabled)
        {
            _lblTwinSyncStatus.Text = "● 虛實同動中";
            _lblTwinSyncStatus.ForeColor = Color.ForestGreen;
        }
        else if (_twinClient.IsTwinSyncEnabled)
        {
            _lblTwinSyncStatus.Text = "● 虛擬雙生運作";
            _lblTwinSyncStatus.ForeColor = Color.RoyalBlue;
        }
        else
        {
            _lblTwinSyncStatus.Text = "● 虛實同動已關閉";
            _lblTwinSyncStatus.ForeColor = Color.DimGray;
        }
    }

    private void RefreshChuteVisual()
    {
        var items = _chuteManager.GetItems();
        _lblChuteSummary.Text = $"{items.Count}/{_chuteManager.MaxCapacity} 件";

        _chuteVisualPanel.SuspendLayout();
        _chuteVisualPanel.Controls.Clear();

        if (items.Count == 0)
        {
            _chuteVisualPanel.Controls.Add(new Label
            {
                Text = "入料槽目前為空（可按上方按鈕或由視覺自動加入工件）",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(4, 8, 4, 4)
            });
        }
        else
        {
            foreach (FeedingChuteItem item in items)
            {
                bool isYellow = item.Kind == FeedingWorkpieceKind.Yellow;
                var badge = new Label
                {
                    Text = isYellow ? $"#{item.SequenceId} 111(黃)" : $"#{item.SequenceId} 222(紅)",
                    AutoSize = false,
                    Width = 90,
                    Height = 28,
                    TextAlign = ContentAlignment.MiddleCenter,
                    BackColor = isYellow ? Color.Gold : Color.Crimson,
                    ForeColor = isYellow ? Color.Black : Color.White,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Bold),
                    Margin = new Padding(3)
                };
                _chuteVisualPanel.Controls.Add(badge);
            }
        }

        _chuteVisualPanel.ResumeLayout();
    }

    private void RebuildPredictionBars(IReadOnlyList<string> labels)
    {
        _predictionBarsPanel.SuspendLayout();
        _predictionBarsPanel.Controls.Clear();
        _predictionBarsPanel.RowStyles.Clear();
        _predictionRows.Clear();

        _predictionBarsPanel.RowCount = labels.Count;
        for (int i = 0; i < labels.Count; i++)
        {
            string label = labels[i];
            _predictionBarsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

            var lblName = new Label
            {
                Text = label,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            var bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 1000,
                Value = 0,
                Dock = DockStyle.Fill,
                Margin = new Padding(4, 4, 4, 4)
            };
            var lblPct = new Label
            {
                Text = "0.0%",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight
            };

            _predictionBarsPanel.Controls.Add(lblName, 0, i);
            _predictionBarsPanel.Controls.Add(bar, 1, i);
            _predictionBarsPanel.Controls.Add(lblPct, 2, i);
            _predictionRows[label] = (bar, lblPct);
        }

        _predictionBarsPanel.ResumeLayout();
    }

    private void UpdatePredictionBars(IReadOnlyList<VisionPredictionItem> items)
    {
        foreach (VisionPredictionItem item in items)
        {
            if (_predictionRows.TryGetValue(item.ClassName, out var row))
            {
                int barValue = Math.Clamp((int)Math.Round(item.Probability * 1000), 0, 1000);
                row.Bar.Value = barValue;
                row.PercentLabel.Text = $"{item.Probability * 100:0.0}%";
            }
        }
    }

    private void RebuildRuleMappings(IReadOnlyList<string> labels)
    {
        _ruleMappingsPanel.SuspendLayout();
        _ruleMappingsPanel.Controls.Clear();
        _ruleCombos.Clear();

        var existingRules = _coordinator.GetRules().ToDictionary(r => r.Label, r => r.YPointIndex, StringComparer.OrdinalIgnoreCase);

        foreach (string label in labels)
        {
            var row = new FlowLayoutPanel
            {
                Width = 360,
                Height = 28,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0, 1, 0, 1)
            };

            var lbl = new Label
            {
                Text = $"類別 [{label}] →",
                Width = 135,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Margin = new Padding(0, 4, 6, 0)
            };

            var combo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 165
            };
            combo.Items.Add(new YPointChoice(null, "不輸出 (不亮燈)"));
            for (int y = 0; y < Fx3uSerialClient.PointCount; y++)
            {
                string suffix = y == MechatronicsQ2Map.Y16
                    ? " (YL 黃燈)"
                    : (y == MechatronicsQ2Map.Y15 ? " (RL 紅燈)" : string.Empty);
                combo.Items.Add(new YPointChoice(y, VisionPlcCoordinator.FormatYPointName(y) + suffix));
            }

            int? currentY = existingRules.TryGetValue(label, out int? yVal) ? yVal : null;
            combo.SelectedIndex = currentY.HasValue ? currentY.Value + 1 : 0;

            combo.SelectedIndexChanged += (_, _) =>
            {
                if (combo.SelectedItem is YPointChoice choice)
                {
                    _coordinator.SetRuleMapping(label, choice.YIndex);
                }
            };

            row.Controls.Add(lbl);
            row.Controls.Add(combo);
            _ruleMappingsPanel.Controls.Add(row);
            _ruleCombos[label] = combo;
        }

        _ruleMappingsPanel.ResumeLayout();
    }

    private void ApplyDefaultLampMappings()
    {
        foreach (VisionPlcRule rule in _coordinator.GetRules())
        {
            int? defaultY = VisionPlcCoordinator.GetBuiltInDefaultYPoint(rule.Label);
            _coordinator.SetRuleMapping(rule.Label, defaultY);
            if (_ruleCombos.TryGetValue(rule.Label, out ComboBox? combo))
            {
                combo.SelectedIndex = defaultY.HasValue ? defaultY.Value + 1 : 0;
            }
        }

        AppendVisionLog("已套用預設燈號對應：111/Yellow→黃燈(Y16)、222/Silver→紅燈(Y15)、000/NULL→不亮燈。");
    }

    private void AppendVisionLog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        _txtVisionLog.AppendText(line);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _chuteManager.ChuteChanged -= OnChuteChanged;
            _twinClient.TwinStateUpdated -= OnTwinStateUpdated;

            try
            {
                if (_hostReady && _webcamRunning && _webView?.CoreWebView2 is not null)
                {
                    _ = _webView.CoreWebView2.ExecuteScriptAsync("window.tmHost.stopWebcam();");
                }
            }
            catch
            {
                // 忽略關閉時的 WebView2 清理例外
            }

            try
            {
                if (Directory.Exists(_hostFolderPath))
                {
                    Directory.Delete(_hostFolderPath, recursive: true);
                }
            }
            catch
            {
                // 忽略暫存目錄刪除失敗
            }
        }

        base.Dispose(disposing);
    }

    private sealed record YPointChoice(int? YIndex, string DisplayText)
    {
        public override string ToString() => DisplayText;
    }
}
