using Fx3uMonitor.Communication;

namespace Fx3uMonitor.MechatronicsQ2;

/// <summary>
/// 機電整合丙級第二題（方向判別與姿勢調整）控制器。
/// 支援復歸模式、單一循環、連續循環（最多 4 件）、調機（# 步序暫停）與急停吸盤保持。
/// </summary>
public sealed class MechatronicsQ2Controller
{
    public const int MaxContinuousParts = 4;

    private readonly IFx3uClient _client;
    private readonly MechatronicsQ2IoMap _io;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeSpan _minHomingBlinkDuration;
    private readonly object _syncLock = new();

    private Q2Cos1Mode _cos1Mode = Q2Cos1Mode.HomingMode;
    private Q2Cos2Function _cos2Function = Q2Cos2Function.SingleCycle;
    private Q2Step _step = Q2Step.Standby;
    private bool _isAtMechanicalHome;
    private bool _isEmergencyStop;
    private bool _isHoldingPart;
    private bool _waitingStepTrigger;
    private bool _yellowLampState;
    private PartGrooveDirection _currentDirection = PartGrooveDirection.Unknown;
    private int _leftGrooveCount;
    private int _rightGrooveCount;
    private int _cycleCompletedCount;

    private bool _prevStartButton;
    private DateTime _homingStartedUtc;
    private DateTime _lastBlinkToggleUtc;

    public MechatronicsQ2Controller(
        IFx3uClient client,
        MechatronicsQ2IoMap? ioMap = null,
        Func<DateTime>? utcNowProvider = null,
        TimeSpan? minHomingBlinkDuration = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _io = ioMap ?? new MechatronicsQ2IoMap();
        _utcNow = utcNowProvider ?? (() => DateTime.UtcNow);
        _minHomingBlinkDuration = minHomingBlinkDuration ?? TimeSpan.FromSeconds(3);
    }

    public MechatronicsQ2IoMap IoMap => _io;

    public Q2StatusSnapshot GetSnapshot()
    {
        lock (_syncLock)
        {
            return BuildSnapshotUnsafe();
        }
    }

    public void ResetCounts()
    {
        lock (_syncLock)
        {
            _leftGrooveCount = 0;
            _rightGrooveCount = 0;
            _cycleCompletedCount = 0;
        }
    }

    /// <summary>
    /// 由 UI 或面板按下 ST/RST 鈕（等同觸發一次 X16 啟動/復歸）。
    /// </summary>
    public Q2StatusSnapshot PressStartReset(bool[] xStates, bool[] yStates)
    {
        ArgumentNullException.ThrowIfNull(xStates);
        ArgumentNullException.ThrowIfNull(yStates);

        lock (_syncLock)
        {
            if (IsEmergencyStopActive(xStates) || _isEmergencyStop)
            {
                throw new InvalidOperationException("急停未解除前，壓按 ST/RST 無效。");
            }

            EnsureConnected();
            HandleStartResetPressed(xStates, yStates);
            return BuildSnapshotUnsafe();
        }
    }

    /// <summary>
    /// 依據最新 X/Y 狀態更新模式、步進流程、指示燈與急停互鎖。
    /// </summary>
    public Q2StatusSnapshot UpdateFromInputs(bool[] xStates, bool[] yStates)
    {
        ArgumentNullException.ThrowIfNull(xStates);
        ArgumentNullException.ThrowIfNull(yStates);

        lock (_syncLock)
        {
            bool estopActive = IsEmergencyStopActive(xStates);
            if (estopActive)
            {
                HandleEmergencyStop(xStates, yStates);
                _prevStartButton = xStates[_io.InputStartResetButton];
                return BuildSnapshotUnsafe();
            }

            if (_isEmergencyStop && !estopActive)
            {
                // 解除急停後須切換至復歸模式重新原點復歸
                _isEmergencyStop = false;
                _isAtMechanicalHome = false;
                _waitingStepTrigger = false;
                _step = Q2Step.Standby;
            }

            // 動作執行中切換 COS2 功能無效
            if (_step is Q2Step.Standby or Q2Step.Homing)
            {
                _cos1Mode = xStates[_io.InputCos1WorkMode] ? Q2Cos1Mode.WorkMode : Q2Cos1Mode.HomingMode;
                _cos2Function = ReadCos2Function(xStates);
            }
            else
            {
                _cos1Mode = xStates[_io.InputCos1WorkMode] ? Q2Cos1Mode.WorkMode : Q2Cos1Mode.HomingMode;
            }

            bool startPressedNow = xStates[_io.InputStartResetButton];
            bool risingEdge = startPressedNow && !_prevStartButton;
            _prevStartButton = startPressedNow;

            if (!_client.IsConnected)
            {
                return BuildSnapshotUnsafe();
            }

            if (risingEdge)
            {
                HandleStartResetPressed(xStates, yStates);
            }

            switch (_step)
            {
                case Q2Step.Standby:
                    UpdateStandbyLamps(xStates, yStates);
                    break;

                case Q2Step.Homing:
                    ProcessHoming(xStates, yStates);
                    break;

                case Q2Step.FeedExtend:
                    ProcessFeedExtend(xStates);
                    break;

                case Q2Step.FeedRetract:
                    ProcessFeedRetract(xStates);
                    break;

                case Q2Step.RotaryToPick:
                    ProcessRotaryToPick(xStates);
                    break;

                case Q2Step.LiftDownAndPick:
                    ProcessLiftDownAndPick(xStates);
                    break;

                case Q2Step.LiftUpWithPart:
                    ProcessLiftUpWithPart(xStates);
                    break;

                case Q2Step.RotaryToZero:
                    ProcessRotaryToZero(xStates);
                    break;

                case Q2Step.LiftDownAndRelease:
                    ProcessLiftDownAndRelease(xStates);
                    break;

                case Q2Step.LiftUpComplete:
                    ProcessLiftUpComplete(xStates);
                    break;
            }

            return BuildSnapshotUnsafe();
        }
    }

    private void HandleStartResetPressed(bool[] xStates, bool[] yStates)
    {
        if (_cos1Mode == Q2Cos1Mode.HomingMode)
        {
            if (_step != Q2Step.Homing)
            {
                BeginHoming(yStates);
            }

            return;
        }

        // 工作模式：若在調機暫停點 (#)，再按一次 ST/RST 繼續下一步
        if (_cos2Function == Q2Cos2Function.StepDebug && _waitingStepTrigger)
        {
            _waitingStepTrigger = false;
            return;
        }

        if (_step == Q2Step.Standby)
        {
            if (!_isAtMechanicalHome && !IsMechanicalHomeSensorsSatisfied(xStates))
            {
                throw new InvalidOperationException("尚未回到機械原點，無法啟動工作模式。");
            }

            _isAtMechanicalHome = true;
            _cycleCompletedCount = 0;
            _currentDirection = PartGrooveDirection.Unknown;
            SetLampOutputs(red: true, yellow: false, green: false);
            EnterStepWithOptionalDebugPause(Q2Step.FeedExtend);
        }
    }

    private void BeginHoming(bool[] yStates)
    {
        _isAtMechanicalHome = false;
        _waitingStepTrigger = false;
        _step = Q2Step.Homing;
        _homingStartedUtc = _utcNow();
        _lastBlinkToggleUtc = _homingStartedUtc;
        _yellowLampState = true;

        // 停止工作輸出並開始復歸
        _client.ForceY(_io.OutputFeedExtendSol, false);
        _client.ForceY(_io.OutputRotaryPlus90, false);
        _client.ForceY(_io.OutputRotaryMinus90, false);
        _client.ForceY(_io.OutputZeroAssist, false);
        _client.ForceY(_io.OutputVacuumSuction, false);
        _client.ForceY(_io.OutputVacuumRelease, false);
        _isHoldingPart = false;

        if (!yStates[_io.OutputYellowLamp])
        {
            _client.ForceY(_io.OutputYellowLamp, true);
        }

        _client.ForceY(_io.OutputRedLamp, false);
        _client.ForceY(_io.OutputGreenLamp, false);
    }

    private void ProcessHoming(bool[] xStates, bool[] yStates)
    {
        DateTime now = _utcNow();
        if (now - _lastBlinkToggleUtc >= TimeSpan.FromMilliseconds(500))
        {
            _yellowLampState = !_yellowLampState;
            _lastBlinkToggleUtc = now;
            _client.ForceY(_io.OutputYellowLamp, _yellowLampState);
        }

        // 依序安全回原點：若升降未在上位先升起，推料缸縮回，迴轉缸回 0°
        if (!xStates[_io.InputLiftUpperLimit])
        {
            if (!yStates[_io.OutputLiftMotor])
            {
                _client.ForceY(_io.OutputLiftMotor, true);
            }

            return;
        }

        if (yStates[_io.OutputLiftMotor])
        {
            _client.ForceY(_io.OutputLiftMotor, false);
        }

        bool homeReached = IsMechanicalHomeSensorsSatisfied(xStates);
        bool blinkDurationMet = now - _homingStartedUtc >= _minHomingBlinkDuration;
        if (!homeReached || !blinkDurationMet)
        {
            return;
        }

        _isAtMechanicalHome = true;
        _yellowLampState = false;
        _step = Q2Step.Standby;
        SetLampOutputs(red: false, yellow: false, green: true);
    }

    private void ProcessFeedExtend(bool[] xStates)
    {
        if (_waitingStepTrigger)
        {
            return;
        }

        _client.ForceY(_io.OutputFeedExtendSol, true);
        if (!xStates[_io.InputFeedExtendLimit])
        {
            return;
        }

        _currentDirection = xStates[_io.InputPartDirectionSensor]
            ? PartGrooveDirection.LeftSide
            : PartGrooveDirection.RightSide;

        _client.ForceY(_io.OutputFeedExtendSol, false);
        _step = Q2Step.FeedRetract;
    }

    private void ProcessFeedRetract(bool[] xStates)
    {
        if (!xStates[_io.InputFeedRetractLimit])
        {
            return;
        }

        EnterStepWithOptionalDebugPause(Q2Step.RotaryToPick);
    }

    private void ProcessRotaryToPick(bool[] xStates)
    {
        if (_waitingStepTrigger)
        {
            return;
        }

        bool goPlus90 = _currentDirection == PartGrooveDirection.LeftSide;
        _client.ForceY(_io.OutputRotaryPlus90, goPlus90);
        _client.ForceY(_io.OutputRotaryMinus90, !goPlus90);

        bool targetReached = goPlus90
            ? xStates[_io.InputRotaryPlus90Limit]
            : xStates[_io.InputRotaryMinus90Limit];

        if (!targetReached)
        {
            return;
        }

        EnterStepWithOptionalDebugPause(Q2Step.LiftDownAndPick);
    }

    private void ProcessLiftDownAndPick(bool[] xStates)
    {
        if (_waitingStepTrigger)
        {
            return;
        }

        if (!xStates[_io.InputLiftLowerLimit])
        {
            _client.ForceY(_io.OutputLiftMotor, true);
            return;
        }

        _client.ForceY(_io.OutputLiftMotor, false);
        _client.ForceY(_io.OutputVacuumRelease, false);
        _client.ForceY(_io.OutputVacuumSuction, true);

        if (!xStates[_io.InputVacuumPressureSwitch])
        {
            return;
        }

        _isHoldingPart = true;
        _step = Q2Step.LiftUpWithPart;
    }

    private void ProcessLiftUpWithPart(bool[] xStates)
    {
        if (!xStates[_io.InputLiftUpperLimit])
        {
            _client.ForceY(_io.OutputLiftMotor, true);
            return;
        }

        _client.ForceY(_io.OutputLiftMotor, false);
        EnterStepWithOptionalDebugPause(Q2Step.RotaryToZero);
    }

    private void ProcessRotaryToZero(bool[] xStates)
    {
        if (_waitingStepTrigger)
        {
            return;
        }

        _client.ForceY(_io.OutputRotaryPlus90, false);
        _client.ForceY(_io.OutputRotaryMinus90, false);
        _client.ForceY(_io.OutputZeroAssist, true);

        if (!xStates[_io.InputRotaryZeroLimit])
        {
            return;
        }

        _client.ForceY(_io.OutputZeroAssist, false);
        EnterStepWithOptionalDebugPause(Q2Step.LiftDownAndRelease);
    }

    private void ProcessLiftDownAndRelease(bool[] xStates)
    {
        if (_waitingStepTrigger)
        {
            return;
        }

        if (!xStates[_io.InputLiftLowerLimit])
        {
            _client.ForceY(_io.OutputLiftMotor, true);
            return;
        }

        _client.ForceY(_io.OutputLiftMotor, false);
        _client.ForceY(_io.OutputVacuumSuction, false);
        _client.ForceY(_io.OutputVacuumRelease, true);
        _isHoldingPart = false;
        _step = Q2Step.LiftUpComplete;
    }

    private void ProcessLiftUpComplete(bool[] xStates)
    {
        _client.ForceY(_io.OutputVacuumRelease, false);

        if (!xStates[_io.InputLiftUpperLimit])
        {
            _client.ForceY(_io.OutputLiftMotor, true);
            return;
        }

        _client.ForceY(_io.OutputLiftMotor, false);

        if (_currentDirection == PartGrooveDirection.LeftSide)
        {
            _leftGrooveCount++;
        }
        else if (_currentDirection == PartGrooveDirection.RightSide)
        {
            _rightGrooveCount++;
        }

        _cycleCompletedCount++;

        if (_cos2Function == Q2Cos2Function.ContinuousCycle && _cycleCompletedCount < MaxContinuousParts)
        {
            _currentDirection = PartGrooveDirection.Unknown;
            EnterStepWithOptionalDebugPause(Q2Step.FeedExtend);
            return;
        }

        _step = Q2Step.Standby;
        _isAtMechanicalHome = true;
        SetLampOutputs(red: false, yellow: false, green: true);
    }

    private void HandleEmergencyStop(bool[] xStates, bool[] yStates)
    {
        _isEmergencyStop = true;
        _isAtMechanicalHome = false;
        _waitingStepTrigger = false;
        _yellowLampState = false;
        _step = Q2Step.EmergencyStop;

        if (!_client.IsConnected)
        {
            return;
        }

        // 電磁閥與馬達皆斷電
        ForceOffIfOn(yStates, _io.OutputFeedExtendSol);
        ForceOffIfOn(yStates, _io.OutputZeroAssist);
        ForceOffIfOn(yStates, _io.OutputRotaryPlus90);
        ForceOffIfOn(yStates, _io.OutputRotaryMinus90);
        ForceOffIfOn(yStates, _io.OutputVacuumRelease);
        ForceOffIfOn(yStates, _io.OutputLiftMotor);
        ForceOffIfOn(yStates, _io.OutputRedLamp);
        ForceOffIfOn(yStates, _io.OutputYellowLamp);
        ForceOffIfOn(yStates, _io.OutputGreenLamp);

        // 關鍵互鎖：如吸盤有吸取料件，必須繼續吸取不可掉落
        bool holding = _isHoldingPart || xStates[_io.InputVacuumPressureSwitch];
        _isHoldingPart = holding;
        if (holding)
        {
            if (!yStates[_io.OutputVacuumSuction])
            {
                _client.ForceY(_io.OutputVacuumSuction, true);
            }
        }
        else
        {
            ForceOffIfOn(yStates, _io.OutputVacuumSuction);
        }
    }

    private void UpdateStandbyLamps(bool[] xStates, bool[] yStates)
    {
        bool atHome = IsMechanicalHomeSensorsSatisfied(xStates);
        _isAtMechanicalHome = atHome;

        if (atHome)
        {
            if (!yStates[_io.OutputGreenLamp])
            {
                _client.ForceY(_io.OutputGreenLamp, true);
            }

            ForceOffIfOn(yStates, _io.OutputRedLamp);
            ForceOffIfOn(yStates, _io.OutputYellowLamp);
        }
    }

    private void EnterStepWithOptionalDebugPause(Q2Step nextStep)
    {
        _step = nextStep;
        _waitingStepTrigger = _cos2Function == Q2Cos2Function.StepDebug;
    }

    private bool IsMechanicalHomeSensorsSatisfied(bool[] xStates)
    {
        return xStates[_io.InputFeedRetractLimit]
               && xStates[_io.InputLiftUpperLimit]
               && !xStates[_io.InputVacuumPressureSwitch];
    }

    private bool IsEmergencyStopActive(bool[] xStates)
    {
        bool raw = xStates[_io.InputEmergencyStop];
        return _io.EmergencyStopIsNormallyClosed ? !raw : raw;
    }

    private Q2Cos2Function ReadCos2Function(bool[] xStates)
    {
        if (xStates[_io.InputCos2StepMode])
        {
            return Q2Cos2Function.StepDebug;
        }

        return xStates[_io.InputCos2ContinuousMode]
            ? Q2Cos2Function.ContinuousCycle
            : Q2Cos2Function.SingleCycle;
    }

    private void ForceOffIfOn(bool[] yStates, int yIndex)
    {
        if (yStates[yIndex])
        {
            _client.ForceY(yIndex, false);
        }
    }

    private void SetLampOutputs(bool red, bool yellow, bool green)
    {
        _client.ForceY(_io.OutputRedLamp, red);
        _client.ForceY(_io.OutputYellowLamp, yellow);
        _client.ForceY(_io.OutputGreenLamp, green);
    }

    private void EnsureConnected()
    {
        if (!_client.IsConnected)
        {
            throw new InvalidOperationException("尚未連線至 FX3U PLC。");
        }
    }

    private Q2StatusSnapshot BuildSnapshotUnsafe()
    {
        return new Q2StatusSnapshot(
            _cos1Mode,
            _cos2Function,
            _step,
            _isAtMechanicalHome,
            _isEmergencyStop,
            _isHoldingPart,
            _waitingStepTrigger,
            _yellowLampState,
            _currentDirection,
            _leftGrooveCount,
            _rightGrooveCount,
            _cycleCompletedCount);
    }
}
