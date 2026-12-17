namespace Fx3uMonitor.MechatronicsQ2;

/// <summary>
/// 第二題工件類型（顏色與正反面）。
/// </summary>
public enum Q2WorkpieceKind
{
    None,
    RedUpright,   // 紅色正面
    RedInverted,  // 紅色反面
    Black         // 黑色
}

/// <summary>
/// 工件姿勢狀態。
/// </summary>
public enum Q2PostureState
{
    Unknown,
    Upright,            // 正面朝上
    Inverted,           // 反面朝上（需進行姿勢調整）
    AdjustedToUpright,  // 已完成姿勢調整為正面
    Diverted            // 已分流排出
}

/// <summary>
/// 機台操作模式。
/// </summary>
public enum Q2MachineMode
{
    Manual, // 手動模式
    Auto,   // 自動模式
    Homing  // 原點復歸模式
}

/// <summary>
/// 第二題狀態機步進階段。
/// </summary>
public enum Q2ProcessPhase
{
    Standby,           // 待機中
    Homing,            // 原點復歸中
    Feeding,           // 進料推料中
    Inspecting,        // 顏色與正反面判別中
    AdjustingPosture,  // 紅色反面姿勢調整中
    PickingAndPlacing, // 紅色良品吸取搬運排料中
    Diverting,         // 黑色工件分流排出中
    Completed,         // 單件流程完成
    EmergencyStop,     // 急停觸發中
    HomingRequired     // 急停已解除，須先執行原點復歸
}

/// <summary>
/// <see cref="Q2StateMachine"/> 的不可變狀態快照，供 UI 顯示與單元測試斷言。
/// </summary>
public sealed record Q2StateMachineSnapshot(
    Q2MachineMode Mode,
    Q2ProcessPhase Phase,
    Q2WorkpieceKind CurrentWorkpiece,
    Q2PostureState Posture,
    bool IsHomed,
    bool IsEmergencyStop,
    bool RequiresHoming,
    bool IsRunning,
    int GoodCount,
    int DivertedCount,
    int RedUprightCount,
    int RedInvertedCount,
    int BlackCount,
    string StatusMessage)
{
    public int TotalProcessedCount => GoodCount + DivertedCount;
}

/// <summary>
/// 機電整合丙級第二題狀態機：封裝顏色判別（紅色正面/紅色反面/黑色）、
/// 姿勢調整、良品/分流計數與急停原點復歸互鎖。
/// </summary>
public sealed class Q2StateMachine
{
    private readonly MechatronicsQ2Map _map;
    private readonly object _syncLock = new();

    private Q2MachineMode _mode = Q2MachineMode.Manual;
    private Q2ProcessPhase _phase = Q2ProcessPhase.Standby;
    private Q2WorkpieceKind _currentWorkpiece = Q2WorkpieceKind.None;
    private Q2PostureState _posture = Q2PostureState.Unknown;
    private bool _isHomed;
    private bool _isEmergencyStop;
    private bool _requiresHoming = true;
    private bool _isRunning;
    private int _goodCount;
    private int _divertedCount;
    private int _redUprightCount;
    private int _redInvertedCount;
    private int _blackCount;
    private string _statusMessage = "尚未原點復歸，請先執行原點復歸。";

    public Q2StateMachine(MechatronicsQ2Map? map = null)
    {
        _map = map ?? new MechatronicsQ2Map();
    }

    public MechatronicsQ2Map Map => _map;

    /// <summary>
    /// 取得目前狀態機快照。
    /// </summary>
    public Q2StateMachineSnapshot GetSnapshot()
    {
        lock (_syncLock)
        {
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 切換操作模式（手動 / 自動 / 原點復歸）。急停中禁止切換模式。
    /// </summary>
    public Q2StateMachineSnapshot SetMode(Q2MachineMode mode)
    {
        lock (_syncLock)
        {
            if (_isEmergencyStop)
            {
                throw new InvalidOperationException("急停觸發中，無法切換操作模式。");
            }

            if (mode == Q2MachineMode.Auto && (_requiresHoming || !_isHomed))
            {
                throw new InvalidOperationException("尚未完成原點復歸，無法切換至自動模式。");
            }

            _mode = mode;
            _statusMessage = mode switch
            {
                Q2MachineMode.Manual => "已切換至手動模式。",
                Q2MachineMode.Auto => "已切換至自動模式。",
                Q2MachineMode.Homing => "已切換至原點復歸模式。",
                _ => _statusMessage
            };
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 執行原點復歸。急停未解除時禁止復歸。
    /// </summary>
    public Q2StateMachineSnapshot PerformHomeReturn()
    {
        lock (_syncLock)
        {
            if (_isEmergencyStop)
            {
                throw new InvalidOperationException("急停未解除前，無法執行原點復歸。");
            }

            _mode = Q2MachineMode.Homing;
            _phase = Q2ProcessPhase.Homing;
            _currentWorkpiece = Q2WorkpieceKind.None;
            _posture = Q2PostureState.Unknown;
            _isRunning = false;

            _isHomed = true;
            _requiresHoming = false;
            _phase = Q2ProcessPhase.Standby;
            _statusMessage = "原點復歸完成，系統待機中。";
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 觸發急停：立即中斷現行流程並鎖定原點復歸互鎖。
    /// </summary>
    public Q2StateMachineSnapshot TriggerEmergencyStop()
    {
        lock (_syncLock)
        {
            _isEmergencyStop = true;
            _isHomed = false;
            _requiresHoming = true;
            _isRunning = false;
            _phase = Q2ProcessPhase.EmergencyStop;
            _statusMessage = "EMS 急停觸發中，所有動作已中斷。";
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 解除急停：解除後仍維持原點復歸互鎖，必須執行 <see cref="PerformHomeReturn"/> 後才能繼續作業。
    /// </summary>
    public Q2StateMachineSnapshot ReleaseEmergencyStop()
    {
        lock (_syncLock)
        {
            if (!_isEmergencyStop)
            {
                return BuildSnapshotUnsafe();
            }

            _isEmergencyStop = false;
            _isHomed = false;
            _requiresHoming = true;
            _isRunning = false;
            _phase = Q2ProcessPhase.HomingRequired;
            _statusMessage = "EMS 急停已解除，請切換至復歸模式並執行原點復歸。";
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 依 PLC 輸入點位 X0~X17 同步急停接點狀態。
    /// </summary>
    public Q2StateMachineSnapshot SyncEmergencyStopFromInputs(bool[] xStates)
    {
        ArgumentNullException.ThrowIfNull(xStates);
        if (xStates.Length < MechatronicsQ2Map.TotalPointCount)
        {
            throw new ArgumentException("X 點位陣列長度不足 16 點。", nameof(xStates));
        }

        bool emsNormal = xStates[_map.EmergencyStop];
        bool estopTriggered = _map.EmergencyStopIsNormallyClosed ? !emsNormal : emsNormal;

        lock (_syncLock)
        {
            if (estopTriggered)
            {
                if (!_isEmergencyStop)
                {
                    TriggerEmergencyStop();
                }
            }
            else if (_isEmergencyStop)
            {
                ReleaseEmergencyStop();
            }

            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 依感測器輸入 (X10 方向/正反面, X11 顏色) 判別工件類型。
    /// </summary>
    public Q2WorkpieceKind DetectWorkpieceFromInputs(bool[] xStates)
    {
        ArgumentNullException.ThrowIfNull(xStates);
        if (xStates.Length < MechatronicsQ2Map.TotalPointCount)
        {
            throw new ArgumentException("X 點位陣列長度不足 16 點。", nameof(xStates));
        }

        bool isRed = xStates[_map.PartColorSensor];
        if (!isRed)
        {
            return Q2WorkpieceKind.Black;
        }

        bool isUpright = xStates[_map.PartDirectionSensor];
        return isUpright ? Q2WorkpieceKind.RedUpright : Q2WorkpieceKind.RedInverted;
    }

    /// <summary>
    /// 投入工件並啟動單件分步流程（需已解除急停且完成原點復歸）。
    /// </summary>
    public Q2StateMachineSnapshot FeedWorkpiece(Q2WorkpieceKind workpiece)
    {
        if (workpiece == Q2WorkpieceKind.None)
        {
            throw new ArgumentException("投入工件不可為 None。", nameof(workpiece));
        }

        lock (_syncLock)
        {
            EnsureReadyForOperationUnsafe();

            _currentWorkpiece = workpiece;
            _posture = Q2PostureState.Unknown;
            _isRunning = true;
            _phase = Q2ProcessPhase.Feeding;
            _statusMessage = $"已投入工件 ({FormatWorkpieceName(workpiece)})，進料中。";
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 依序推進目前工件的單一步進階段，直至完成計數並回到待機。
    /// </summary>
    public Q2StateMachineSnapshot AdvanceStep()
    {
        lock (_syncLock)
        {
            EnsureReadyForOperationUnsafe();

            if (_currentWorkpiece == Q2WorkpieceKind.None)
            {
                throw new InvalidOperationException("目前無處理中的工件，請先呼叫 FeedWorkpiece。");
            }

            switch (_phase)
            {
                case Q2ProcessPhase.Feeding:
                    _phase = Q2ProcessPhase.Inspecting;
                    _posture = _currentWorkpiece switch
                    {
                        Q2WorkpieceKind.RedUpright => Q2PostureState.Upright,
                        Q2WorkpieceKind.RedInverted => Q2PostureState.Inverted,
                        Q2WorkpieceKind.Black => Q2PostureState.Diverted,
                        _ => Q2PostureState.Unknown
                    };
                    _statusMessage = $"感測判別完成：{FormatWorkpieceName(_currentWorkpiece)}。";
                    break;

                case Q2ProcessPhase.Inspecting:
                    if (_currentWorkpiece == Q2WorkpieceKind.RedInverted)
                    {
                        _phase = Q2ProcessPhase.AdjustingPosture;
                        _posture = Q2PostureState.AdjustedToUpright;
                        _statusMessage = "紅色反面工件執行姿勢調整（翻轉為正面）。";
                    }
                    else if (_currentWorkpiece == Q2WorkpieceKind.RedUpright)
                    {
                        _phase = Q2ProcessPhase.PickingAndPlacing;
                        _statusMessage = "紅色正面工件直接吸取搬運至良品出料區。";
                    }
                    else
                    {
                        _phase = Q2ProcessPhase.Diverting;
                        _statusMessage = "黑色工件啟動分流機構排出。";
                    }
                    break;

                case Q2ProcessPhase.AdjustingPosture:
                    _phase = Q2ProcessPhase.PickingAndPlacing;
                    _statusMessage = "姿勢調整完成，吸取搬運至良品出料區。";
                    break;

                case Q2ProcessPhase.PickingAndPlacing:
                case Q2ProcessPhase.Diverting:
                    CompleteCurrentWorkpieceUnsafe();
                    break;

                case Q2ProcessPhase.Completed:
                    _currentWorkpiece = Q2WorkpieceKind.None;
                    _posture = Q2PostureState.Unknown;
                    _isRunning = false;
                    _phase = Q2ProcessPhase.Standby;
                    _statusMessage = "單件循環完成，回到待機狀態。";
                    break;

                default:
                    throw new InvalidOperationException($"目前階段 {_phase} 無法推進步序。");
            }

            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 一次完成單一工件的判別、姿勢調整/分流與計數（適用於自動循環或快速測試）。
    /// </summary>
    public Q2StateMachineSnapshot ProcessWorkpiece(Q2WorkpieceKind workpiece)
    {
        FeedWorkpiece(workpiece);
        while (true)
        {
            Q2StateMachineSnapshot snapshot = AdvanceStep();
            if (snapshot.Phase == Q2ProcessPhase.Completed)
            {
                return snapshot;
            }
        }
    }

    /// <summary>
    /// 歸零所有工件計數器。
    /// </summary>
    public Q2StateMachineSnapshot ResetCounts()
    {
        lock (_syncLock)
        {
            _goodCount = 0;
            _divertedCount = 0;
            _redUprightCount = 0;
            _redInvertedCount = 0;
            _blackCount = 0;
            _statusMessage = "計數器已歸零。";
            return BuildSnapshotUnsafe();
        }
    }

    private void CompleteCurrentWorkpieceUnsafe()
    {
        switch (_currentWorkpiece)
        {
            case Q2WorkpieceKind.RedUpright:
                _goodCount++;
                _redUprightCount++;
                _posture = Q2PostureState.Upright;
                _statusMessage = "紅色正面工件排料完成（良品 +1）。";
                break;

            case Q2WorkpieceKind.RedInverted:
                _goodCount++;
                _redInvertedCount++;
                _posture = Q2PostureState.AdjustedToUpright;
                _statusMessage = "紅色反面工件經姿勢調整後排料完成（良品 +1）。";
                break;

            case Q2WorkpieceKind.Black:
                _divertedCount++;
                _blackCount++;
                _posture = Q2PostureState.Diverted;
                _statusMessage = "黑色工件分流完成（分流 +1）。";
                break;
        }

        _isRunning = false;
        _phase = Q2ProcessPhase.Completed;
    }

    private void EnsureReadyForOperationUnsafe()
    {
        if (_isEmergencyStop)
        {
            throw new InvalidOperationException("急停觸發中，禁止執行作業。");
        }

        if (_requiresHoming || !_isHomed)
        {
            throw new InvalidOperationException("急停解除或尚未原點復歸，必須先執行原點復歸。");
        }
    }

    private Q2StateMachineSnapshot BuildSnapshotUnsafe() => new(
        _mode,
        _phase,
        _currentWorkpiece,
        _posture,
        _isHomed,
        _isEmergencyStop,
        _requiresHoming,
        _isRunning,
        _goodCount,
        _divertedCount,
        _redUprightCount,
        _redInvertedCount,
        _blackCount,
        _statusMessage);

    private static string FormatWorkpieceName(Q2WorkpieceKind workpiece) => workpiece switch
    {
        Q2WorkpieceKind.RedUpright => "紅色正面",
        Q2WorkpieceKind.RedInverted => "紅色反面",
        Q2WorkpieceKind.Black => "黑色",
        _ => "無"
    };
}
