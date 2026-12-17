using Fx3uMonitor.Communication;
using Fx3uMonitor.MechatronicsQ2;

namespace Fx3uMonitor.Tests;

public class Q2StateMachineTests
{
    private static Q2StateMachine CreateHomedStateMachine(Q2MachineMode mode = Q2MachineMode.Auto)
    {
        var sm = new Q2StateMachine();
        sm.PerformHomeReturn();
        sm.SetMode(mode);
        return sm;
    }

    [Fact]
    public void MechatronicsQ2Map_ConstantsAndProperties_MatchExpectedIndices()
    {
        var map = new MechatronicsQ2Map();

        Assert.Equal(16, MechatronicsQ2Map.TotalPointCount);

        // X0~X17
        Assert.Equal(0, map.FeedExtendLimit);
        Assert.Equal(1, map.FeedRetractLimit);
        Assert.Equal(2, map.RotaryZeroLimit);
        Assert.Equal(3, map.RotaryPlus90Limit);
        Assert.Equal(4, map.RotaryMinus90Limit);
        Assert.Equal(5, map.VacuumPressureSwitch);
        Assert.Equal(6, map.LiftUpperLimit);
        Assert.Equal(7, map.LiftLowerLimit);
        Assert.Equal(8, map.PartDirectionSensor);
        Assert.Equal(9, map.PartColorSensor);
        Assert.Equal(10, map.SpareInputX12);
        Assert.Equal(11, map.Cos1WorkMode);
        Assert.Equal(12, map.Cos2StepMode);
        Assert.Equal(13, map.Cos2ContinuousMode);
        Assert.Equal(14, map.StartResetButton);
        Assert.Equal(15, map.EmergencyStop);
        Assert.True(map.EmergencyStopIsNormallyClosed);

        // Y0~Y17
        Assert.Equal(0, map.FeedExtendSol);
        Assert.Equal(1, map.DivertSol);
        Assert.Equal(2, map.ZeroAssist);
        Assert.Equal(3, map.RotaryPlus90);
        Assert.Equal(4, map.RotaryMinus90);
        Assert.Equal(5, map.VacuumSuction);
        Assert.Equal(6, map.VacuumRelease);
        Assert.Equal(7, map.LiftMotor);
        Assert.Equal(13, map.RedLamp);
        Assert.Equal(14, map.YellowLamp);
        Assert.Equal(15, map.GreenLamp);
    }

    [Fact]
    public void MechatronicsQ2Map_AddressNamesAndToIoMap_WorkCorrectly()
    {
        Assert.Equal("X0", MechatronicsQ2Map.GetXAddressName(0));
        Assert.Equal("X7", MechatronicsQ2Map.GetXAddressName(7));
        Assert.Equal("X10", MechatronicsQ2Map.GetXAddressName(8));
        Assert.Equal("X17", MechatronicsQ2Map.GetXAddressName(15));

        Assert.Equal("Y0", MechatronicsQ2Map.GetYAddressName(0));
        Assert.Equal("Y7", MechatronicsQ2Map.GetYAddressName(7));
        Assert.Equal("Y10", MechatronicsQ2Map.GetYAddressName(8));
        Assert.Equal("Y17", MechatronicsQ2Map.GetYAddressName(15));

        Assert.Throws<ArgumentOutOfRangeException>(() => MechatronicsQ2Map.GetXAddressName(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MechatronicsQ2Map.GetXAddressName(16));
        Assert.Throws<ArgumentOutOfRangeException>(() => MechatronicsQ2Map.GetYAddressName(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MechatronicsQ2Map.GetYAddressName(16));

        var map = new MechatronicsQ2Map();
        MechatronicsQ2IoMap io = map.ToIoMap();
        Assert.Equal(map.FeedExtendLimit, io.InputFeedExtendLimit);
        Assert.Equal(map.PartDirectionSensor, io.InputPartDirectionSensor);
        Assert.Equal(map.EmergencyStop, io.InputEmergencyStop);
        Assert.Equal(map.EmergencyStopIsNormallyClosed, io.EmergencyStopIsNormallyClosed);
        Assert.Equal(map.RedLamp, io.OutputRedLamp);
        Assert.Equal(map.YellowLamp, io.OutputYellowLamp);
        Assert.Equal(map.GreenLamp, io.OutputGreenLamp);
    }

    [Fact]
    public void RedUprightWorkpiece_StepByStep_SkipsPostureAdjustmentAndIncrementsGoodCount()
    {
        Q2StateMachine sm = CreateHomedStateMachine();

        Q2StateMachineSnapshot feeding = sm.FeedWorkpiece(Q2WorkpieceKind.RedUpright);
        Assert.Equal(Q2ProcessPhase.Feeding, feeding.Phase);
        Assert.Equal(Q2WorkpieceKind.RedUpright, feeding.CurrentWorkpiece);
        Assert.True(feeding.IsRunning);

        Q2StateMachineSnapshot inspecting = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.Inspecting, inspecting.Phase);
        Assert.Equal(Q2PostureState.Upright, inspecting.Posture);

        Q2StateMachineSnapshot picking = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.PickingAndPlacing, picking.Phase);

        Q2StateMachineSnapshot completed = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.Completed, completed.Phase);
        Assert.Equal(Q2PostureState.Upright, completed.Posture);
        Assert.False(completed.IsRunning);
        Assert.Equal(1, completed.GoodCount);
        Assert.Equal(1, completed.RedUprightCount);
        Assert.Equal(0, completed.RedInvertedCount);
        Assert.Equal(0, completed.BlackCount);
        Assert.Equal(0, completed.DivertedCount);
        Assert.Equal(1, completed.TotalProcessedCount);

        Q2StateMachineSnapshot standby = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.Standby, standby.Phase);
        Assert.Equal(Q2WorkpieceKind.None, standby.CurrentWorkpiece);
        Assert.Equal(Q2PostureState.Unknown, standby.Posture);
    }

    [Fact]
    public void RedInvertedWorkpiece_StepByStep_PerformsPostureAdjustmentAndIncrementsGoodCount()
    {
        Q2StateMachine sm = CreateHomedStateMachine();

        sm.FeedWorkpiece(Q2WorkpieceKind.RedInverted);

        Q2StateMachineSnapshot inspecting = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.Inspecting, inspecting.Phase);
        Assert.Equal(Q2PostureState.Inverted, inspecting.Posture);

        Q2StateMachineSnapshot adjusting = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.AdjustingPosture, adjusting.Phase);
        Assert.Equal(Q2PostureState.AdjustedToUpright, adjusting.Posture);

        Q2StateMachineSnapshot picking = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.PickingAndPlacing, picking.Phase);

        Q2StateMachineSnapshot completed = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.Completed, completed.Phase);
        Assert.Equal(Q2PostureState.AdjustedToUpright, completed.Posture);
        Assert.False(completed.IsRunning);
        Assert.Equal(1, completed.GoodCount);
        Assert.Equal(0, completed.RedUprightCount);
        Assert.Equal(1, completed.RedInvertedCount);
        Assert.Equal(0, completed.DivertedCount);
        Assert.Equal(1, completed.TotalProcessedCount);
    }

    [Fact]
    public void BlackWorkpiece_StepByStep_DivertsAndIncrementsDivertedCount()
    {
        Q2StateMachine sm = CreateHomedStateMachine();

        sm.FeedWorkpiece(Q2WorkpieceKind.Black);

        Q2StateMachineSnapshot inspecting = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.Inspecting, inspecting.Phase);
        Assert.Equal(Q2PostureState.Diverted, inspecting.Posture);

        Q2StateMachineSnapshot diverting = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.Diverting, diverting.Phase);

        Q2StateMachineSnapshot completed = sm.AdvanceStep();
        Assert.Equal(Q2ProcessPhase.Completed, completed.Phase);
        Assert.Equal(Q2PostureState.Diverted, completed.Posture);
        Assert.False(completed.IsRunning);
        Assert.Equal(0, completed.GoodCount);
        Assert.Equal(1, completed.DivertedCount);
        Assert.Equal(1, completed.BlackCount);
        Assert.Equal(1, completed.TotalProcessedCount);
    }

    [Fact]
    public void ProcessWorkpiece_MultipleWorkpiecesAndResetCounts_AccumulatesAndResetsProperly()
    {
        Q2StateMachine sm = CreateHomedStateMachine();

        sm.ProcessWorkpiece(Q2WorkpieceKind.RedUpright);
        sm.AdvanceStep(); // 回 Standby
        sm.ProcessWorkpiece(Q2WorkpieceKind.RedInverted);
        sm.AdvanceStep();
        sm.ProcessWorkpiece(Q2WorkpieceKind.RedInverted);
        sm.AdvanceStep();
        sm.ProcessWorkpiece(Q2WorkpieceKind.Black);

        Q2StateMachineSnapshot summary = sm.GetSnapshot();
        Assert.Equal(3, summary.GoodCount);
        Assert.Equal(1, summary.DivertedCount);
        Assert.Equal(1, summary.RedUprightCount);
        Assert.Equal(2, summary.RedInvertedCount);
        Assert.Equal(1, summary.BlackCount);
        Assert.Equal(4, summary.TotalProcessedCount);

        Q2StateMachineSnapshot reset = sm.ResetCounts();
        Assert.Equal(0, reset.GoodCount);
        Assert.Equal(0, reset.DivertedCount);
        Assert.Equal(0, reset.RedUprightCount);
        Assert.Equal(0, reset.RedInvertedCount);
        Assert.Equal(0, reset.BlackCount);
        Assert.Equal(0, reset.TotalProcessedCount);
    }

    [Fact]
    public void EmergencyStop_InterruptsCycleAndEnforcesHomingInterlockAfterRelease()
    {
        Q2StateMachine sm = CreateHomedStateMachine();

        // 流程進行中觸發急停
        sm.FeedWorkpiece(Q2WorkpieceKind.RedInverted);
        sm.AdvanceStep(); // Inspecting
        Q2StateMachineSnapshot estop = sm.TriggerEmergencyStop();

        Assert.True(estop.IsEmergencyStop);
        Assert.True(estop.RequiresHoming);
        Assert.False(estop.IsHomed);
        Assert.False(estop.IsRunning);
        Assert.Equal(Q2ProcessPhase.EmergencyStop, estop.Phase);

        // 急停未解除前禁止切換模式、執行原點復歸、投入工件或推進步序
        Assert.Throws<InvalidOperationException>(() => sm.SetMode(Q2MachineMode.Auto));
        Assert.Throws<InvalidOperationException>(() => sm.PerformHomeReturn());
        Assert.Throws<InvalidOperationException>(() => sm.FeedWorkpiece(Q2WorkpieceKind.RedUpright));
        Assert.Throws<InvalidOperationException>(() => sm.AdvanceStep());

        // 解除急停後進入 HomingRequired，仍受原點復歸互鎖限制
        Q2StateMachineSnapshot released = sm.ReleaseEmergencyStop();
        Assert.False(released.IsEmergencyStop);
        Assert.True(released.RequiresHoming);
        Assert.False(released.IsHomed);
        Assert.Equal(Q2ProcessPhase.HomingRequired, released.Phase);

        Assert.Throws<InvalidOperationException>(() => sm.SetMode(Q2MachineMode.Auto));
        Assert.Throws<InvalidOperationException>(() => sm.FeedWorkpiece(Q2WorkpieceKind.RedUpright));
        Assert.Throws<InvalidOperationException>(() => sm.AdvanceStep());

        // 完成原點復歸後才可恢復自動模式與進料作業
        Q2StateMachineSnapshot homed = sm.PerformHomeReturn();
        Assert.True(homed.IsHomed);
        Assert.False(homed.RequiresHoming);
        Assert.Equal(Q2ProcessPhase.Standby, homed.Phase);
        Assert.Equal(Q2WorkpieceKind.None, homed.CurrentWorkpiece);

        sm.SetMode(Q2MachineMode.Auto);
        Q2StateMachineSnapshot resumed = sm.ProcessWorkpiece(Q2WorkpieceKind.RedUpright);
        Assert.Equal(Q2ProcessPhase.Completed, resumed.Phase);
        Assert.Equal(1, resumed.GoodCount);
    }

    [Fact]
    public void MockFx3uClient_SimulatesWorkpiecesAndEmergencyStop_WithStateMachineIntegration()
    {
        using var mock = new MockFx3uClient();
        mock.Connect("MOCK");
        mock.ResetToMechanicalHome();

        var sm = new Q2StateMachine();
        sm.SyncEmergencyStopFromInputs(mock.ReadX0ToX17());
        sm.PerformHomeReturn();
        sm.SetMode(Q2MachineMode.Auto);

        // 1. 紅色正面
        mock.SimulateRedUprightWorkpiece();
        Assert.Equal(Q2WorkpieceKind.RedUpright, mock.CurrentSimulatedWorkpiece);
        Q2WorkpieceKind detectedRedUpright = sm.DetectWorkpieceFromInputs(mock.ReadX0ToX17());
        Assert.Equal(Q2WorkpieceKind.RedUpright, detectedRedUpright);
        sm.ProcessWorkpiece(detectedRedUpright);
        sm.AdvanceStep();

        // 2. 紅色反面
        mock.SimulateRedInvertedWorkpiece();
        Assert.Equal(Q2WorkpieceKind.RedInverted, mock.CurrentSimulatedWorkpiece);
        Q2WorkpieceKind detectedRedInverted = sm.DetectWorkpieceFromInputs(mock.ReadX0ToX17());
        Assert.Equal(Q2WorkpieceKind.RedInverted, detectedRedInverted);
        sm.ProcessWorkpiece(detectedRedInverted);
        sm.AdvanceStep();

        // 3. 黑色工件
        mock.SimulateBlackWorkpiece();
        Assert.Equal(Q2WorkpieceKind.Black, mock.CurrentSimulatedWorkpiece);
        Q2WorkpieceKind detectedBlack = sm.DetectWorkpieceFromInputs(mock.ReadX0ToX17());
        Assert.Equal(Q2WorkpieceKind.Black, detectedBlack);
        sm.ProcessWorkpiece(detectedBlack);

        Q2StateMachineSnapshot counts = sm.GetSnapshot();
        Assert.Equal(2, counts.GoodCount);
        Assert.Equal(1, counts.DivertedCount);
        Assert.Equal(1, counts.RedUprightCount);
        Assert.Equal(1, counts.RedInvertedCount);
        Assert.Equal(1, counts.BlackCount);

        // 4. Mock 急停連動測試
        mock.TriggerEmergencyStop();
        Assert.True(mock.IsEmergencyStopActive);
        Assert.False(mock.ReadX0ToX17()[MechatronicsQ2Map.X17]);
        Q2StateMachineSnapshot estop = sm.SyncEmergencyStopFromInputs(mock.ReadX0ToX17());
        Assert.Equal(Q2ProcessPhase.EmergencyStop, estop.Phase);
        Assert.True(estop.RequiresHoming);

        // 5. Mock 解除急停後，狀態機維持原點復歸互鎖
        mock.ReleaseEmergencyStop();
        Assert.False(mock.IsEmergencyStopActive);
        Assert.True(mock.ReadX0ToX17()[MechatronicsQ2Map.X17]);
        Q2StateMachineSnapshot released = sm.SyncEmergencyStopFromInputs(mock.ReadX0ToX17());
        Assert.Equal(Q2ProcessPhase.HomingRequired, released.Phase);
        Assert.True(released.RequiresHoming);
        Assert.Throws<InvalidOperationException>(() => sm.FeedWorkpiece(Q2WorkpieceKind.RedUpright));

        // 6. 重設為機械原點並復歸
        mock.ResetToMechanicalHome();
        Assert.Equal(Q2WorkpieceKind.None, mock.CurrentSimulatedWorkpiece);
        Q2StateMachineSnapshot homed = sm.PerformHomeReturn();
        Assert.Equal(Q2ProcessPhase.Standby, homed.Phase);
        Assert.True(homed.IsHomed);
    }

    [Fact]
    public void GuardClauses_ThrowExpectedExceptions()
    {
        var sm = new Q2StateMachine();

        // 未原點復歸前禁止切換 Auto 或進料
        Assert.Throws<InvalidOperationException>(() => sm.SetMode(Q2MachineMode.Auto));
        Assert.Throws<InvalidOperationException>(() => sm.FeedWorkpiece(Q2WorkpieceKind.RedUpright));

        sm.PerformHomeReturn();
        Assert.Throws<ArgumentException>(() => sm.FeedWorkpiece(Q2WorkpieceKind.None));
        Assert.Throws<InvalidOperationException>(() => sm.AdvanceStep());

        Assert.Throws<ArgumentNullException>(() => sm.DetectWorkpieceFromInputs(null!));
        Assert.Throws<ArgumentException>(() => sm.DetectWorkpieceFromInputs(new bool[8]));
        Assert.Throws<ArgumentNullException>(() => sm.SyncEmergencyStopFromInputs(null!));
        Assert.Throws<ArgumentException>(() => sm.SyncEmergencyStopFromInputs(new bool[8]));
    }
}
