using Fx3uMonitor.Communication;
using Fx3uMonitor.MechatronicsQ2;

namespace Fx3uMonitor.Tests;

public class MechatronicsQ2Tests
{
    private static (MockFx3uClient Mock, MechatronicsQ2Controller Controller, MechatronicsQ2IoMap Io) CreateConnectedSetup(
        Func<DateTime>? utcNowProvider = null,
        TimeSpan? minHomingBlinkDuration = null)
    {
        var mock = new MockFx3uClient();
        mock.Connect("MOCK");
        var io = new MechatronicsQ2IoMap();

        // 預設機械原點 + EMS (NC=true)
        mock.SetX(io.InputEmergencyStop, true);
        mock.SetX(io.InputFeedRetractLimit, true);
        mock.SetX(io.InputRotaryZeroLimit, true);
        mock.SetX(io.InputLiftUpperLimit, true);
        mock.SetX(io.InputVacuumPressureSwitch, false);

        var controller = new MechatronicsQ2Controller(
            mock,
            io,
            utcNowProvider,
            minHomingBlinkDuration ?? TimeSpan.Zero);
        return (mock, controller, io);
    }

    private static Q2StatusSnapshot Tick(MockFx3uClient mock, MechatronicsQ2Controller controller)
    {
        return controller.UpdateFromInputs(mock.ReadX0ToX17(), mock.ReadY0ToY17());
    }

    private static void RunSinglePartCycle(MockFx3uClient mock, MechatronicsQ2Controller controller, MechatronicsQ2IoMap io, bool leftGroove)
    {
        // 1. 推料缸伸出至 a1 並判別 s1
        mock.SetX(io.InputPartDirectionSensor, leftGroove);
        mock.SetX(io.InputFeedRetractLimit, false);
        mock.SetX(io.InputFeedExtendLimit, true);
        Tick(mock, controller);

        // 2. 推料缸縮回至 a0
        mock.SetX(io.InputFeedExtendLimit, false);
        mock.SetX(io.InputFeedRetractLimit, true);
        Tick(mock, controller);

        // 3. 迴轉缸轉至 +90° (左側) 或 -90° (右側)
        mock.SetX(io.InputRotaryZeroLimit, false);
        mock.SetX(leftGroove ? io.InputRotaryPlus90Limit : io.InputRotaryMinus90Limit, true);
        Tick(mock, controller);

        // 4. 升降下降至 d1 並確認真空 ps1 吸取
        mock.SetX(io.InputLiftUpperLimit, false);
        mock.SetX(io.InputLiftLowerLimit, true);
        mock.SetX(io.InputVacuumPressureSwitch, true);
        Tick(mock, controller);

        // 5. 升降上升至 d0
        mock.SetX(io.InputLiftLowerLimit, false);
        mock.SetX(io.InputLiftUpperLimit, true);
        Tick(mock, controller);

        // 6. 迴轉缸轉回 0° (b0)
        mock.SetX(io.InputRotaryPlus90Limit, false);
        mock.SetX(io.InputRotaryMinus90Limit, false);
        mock.SetX(io.InputRotaryZeroLimit, true);
        Tick(mock, controller);

        // 7. 升降下降至 d1 放料 (ps1=false)
        mock.SetX(io.InputLiftUpperLimit, false);
        mock.SetX(io.InputLiftLowerLimit, true);
        mock.SetX(io.InputVacuumPressureSwitch, false);
        Tick(mock, controller);

        // 8. 升降回上位 d0 完成排料
        mock.SetX(io.InputLiftLowerLimit, false);
        mock.SetX(io.InputLiftUpperLimit, true);
        Tick(mock, controller);
    }

    [Fact]
    public void Standby_TurnsGreenLampOnAndRedYellowOff()
    {
        var (mock, controller, io) = CreateConnectedSetup();
        using (mock)
        {
            Q2StatusSnapshot s = Tick(mock, controller);
            bool[] y = mock.ReadY0ToY17();

            Assert.Equal(Q2Step.Standby, s.Step);
            Assert.True(s.IsAtMechanicalHome);
            Assert.True(y[io.OutputGreenLamp]);
            Assert.False(y[io.OutputRedLamp]);
            Assert.False(y[io.OutputYellowLamp]);
        }
    }

    [Fact]
    public void SingleCycle_LeftGroove_UsesPlus90AndReturnsToStandby()
    {
        var (mock, controller, io) = CreateConnectedSetup();
        using (mock)
        {
            mock.SetX(io.InputCos1WorkMode, true);
            Tick(mock, controller);

            controller.PressStartReset(mock.ReadX0ToX17(), mock.ReadY0ToY17());
            bool[] yRunning = mock.ReadY0ToY17();
            Assert.True(yRunning[io.OutputRedLamp]);
            Assert.False(yRunning[io.OutputGreenLamp]);

            RunSinglePartCycle(mock, controller, io, leftGroove: true);

            Q2StatusSnapshot done = controller.GetSnapshot();
            bool[] yDone = mock.ReadY0ToY17();
            Assert.Equal(Q2Step.Standby, done.Step);
            Assert.Equal(1, done.LeftGrooveCount);
            Assert.Equal(0, done.RightGrooveCount);
            Assert.True(yDone[io.OutputGreenLamp]);
            Assert.False(yDone[io.OutputRedLamp]);
        }
    }

    [Fact]
    public void SingleCycle_RightGroove_UsesMinus90AndIncrementsRightCount()
    {
        var (mock, controller, io) = CreateConnectedSetup();
        using (mock)
        {
            mock.SetX(io.InputCos1WorkMode, true);
            Tick(mock, controller);

            controller.PressStartReset(mock.ReadX0ToX17(), mock.ReadY0ToY17());
            RunSinglePartCycle(mock, controller, io, leftGroove: false);

            Q2StatusSnapshot done = controller.GetSnapshot();
            Assert.Equal(Q2Step.Standby, done.Step);
            Assert.Equal(0, done.LeftGrooveCount);
            Assert.Equal(1, done.RightGrooveCount);
        }
    }

    [Fact]
    public void ContinuousCycle_CompletesFourPartsAndStopsInStandby()
    {
        var (mock, controller, io) = CreateConnectedSetup();
        using (mock)
        {
            mock.SetX(io.InputCos1WorkMode, true);
            mock.SetX(io.InputCos2ContinuousMode, true);
            Tick(mock, controller);

            controller.PressStartReset(mock.ReadX0ToX17(), mock.ReadY0ToY17());

            // 執行中切換 COS2 功能應無效
            mock.SetX(io.InputCos2ContinuousMode, false);

            RunSinglePartCycle(mock, controller, io, leftGroove: true);
            Assert.Equal(Q2Step.FeedExtend, controller.GetSnapshot().Step);

            RunSinglePartCycle(mock, controller, io, leftGroove: false);
            Assert.Equal(Q2Step.FeedExtend, controller.GetSnapshot().Step);

            RunSinglePartCycle(mock, controller, io, leftGroove: true);
            Assert.Equal(Q2Step.FeedExtend, controller.GetSnapshot().Step);

            RunSinglePartCycle(mock, controller, io, leftGroove: false);

            Q2StatusSnapshot done = controller.GetSnapshot();
            Assert.Equal(Q2Step.Standby, done.Step);
            Assert.Equal(2, done.LeftGrooveCount);
            Assert.Equal(2, done.RightGrooveCount);
            Assert.Equal(4, done.TotalCount);
            Assert.True(mock.ReadY0ToY17()[io.OutputGreenLamp]);
            Assert.False(mock.ReadY0ToY17()[io.OutputRedLamp]);
        }
    }

    [Fact]
    public void StepDebugMode_PausesAtHashStepsUntilStartResetPressed()
    {
        var (mock, controller, io) = CreateConnectedSetup();
        using (mock)
        {
            mock.SetX(io.InputCos1WorkMode, true);
            mock.SetX(io.InputCos2StepMode, true);
            Tick(mock, controller);

            // 按下啟動進入 # 步序1 (FeedExtend) 並暫停
            Q2StatusSnapshot s1 = controller.PressStartReset(mock.ReadX0ToX17(), mock.ReadY0ToY17());
            Assert.Equal(Q2Step.FeedExtend, s1.Step);
            Assert.True(s1.WaitingStepTrigger);

            // 未再按 ST/RST 前不應伸出推料缸
            Tick(mock, controller);
            Assert.False(mock.ReadY0ToY17()[io.OutputFeedExtendSol]);

            // 再按一次 ST/RST 才執行推料伸出
            controller.PressStartReset(mock.ReadX0ToX17(), mock.ReadY0ToY17());
            mock.SetX(io.InputFeedRetractLimit, false);
            mock.SetX(io.InputFeedExtendLimit, true);
            Tick(mock, controller);
            mock.SetX(io.InputFeedExtendLimit, false);
            mock.SetX(io.InputFeedRetractLimit, true);
            Q2StatusSnapshot s2 = Tick(mock, controller);

            Assert.Equal(Q2Step.RotaryToPick, s2.Step);
            Assert.True(s2.WaitingStepTrigger);
        }
    }

    [Fact]
    public void EmergencyStop_WhileHoldingPart_CutsMotorsAndSolenoidsButKeepsVacuumSuctionOn()
    {
        var (mock, controller, io) = CreateConnectedSetup();
        using (mock)
        {
            mock.SetX(io.InputCos1WorkMode, true);
            Tick(mock, controller);
            controller.PressStartReset(mock.ReadX0ToX17(), mock.ReadY0ToY17());

            // 推進到吸盤已吸取料件 (ps1=true)
            mock.SetX(io.InputPartDirectionSensor, true);
            mock.SetX(io.InputFeedExtendLimit, true);
            Tick(mock, controller);
            mock.SetX(io.InputFeedExtendLimit, false);
            mock.SetX(io.InputFeedRetractLimit, true);
            Tick(mock, controller);
            mock.SetX(io.InputRotaryZeroLimit, false);
            mock.SetX(io.InputRotaryPlus90Limit, true);
            Tick(mock, controller);
            mock.SetX(io.InputLiftUpperLimit, false);
            mock.SetX(io.InputLiftLowerLimit, true);
            mock.SetX(io.InputVacuumPressureSwitch, true);
            Tick(mock, controller);

            // 觸發急停 EMS (NC=false)
            mock.SetX(io.InputEmergencyStop, false);
            Q2StatusSnapshot sEstop = Tick(mock, controller);

            Assert.True(sEstop.IsEmergencyStop);
            Assert.True(sEstop.IsHoldingPart);
            Assert.Equal(Q2Step.EmergencyStop, sEstop.Step);

            bool[] y = mock.ReadY0ToY17();
            Assert.False(y[io.OutputFeedExtendSol]);
            Assert.False(y[io.OutputRotaryPlus90]);
            Assert.False(y[io.OutputRotaryMinus90]);
            Assert.False(y[io.OutputLiftMotor]);
            Assert.False(y[io.OutputRedLamp]);
            // 關鍵規範：吸盤吸取料件時急停必須繼續保持 C+ ON 不可掉落
            Assert.True(y[io.OutputVacuumSuction]);

            // 解除急停前按 ST/RST 無效
            Assert.Throws<InvalidOperationException>(() =>
                controller.PressStartReset(mock.ReadX0ToX17(), mock.ReadY0ToY17()));
        }
    }

    [Fact]
    public void HomingMode_BlinksYellowLampHalfSecondForThreeSecondsThenEntersStandby()
    {
        DateTime fakeNow = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var (mock, controller, io) = CreateConnectedSetup(
            utcNowProvider: () => fakeNow,
            minHomingBlinkDuration: TimeSpan.FromSeconds(3));

        using (mock)
        {
            mock.SetX(io.InputCos1WorkMode, false); // 復歸模式
            Tick(mock, controller);

            controller.PressStartReset(mock.ReadX0ToX17(), mock.ReadY0ToY17());
            Assert.Equal(Q2Step.Homing, controller.GetSnapshot().Step);
            Assert.True(mock.ReadY0ToY17()[io.OutputYellowLamp]);

            // 0.5 秒後閃滅
            fakeNow = fakeNow.AddMilliseconds(500);
            Tick(mock, controller);
            Assert.False(mock.ReadY0ToY17()[io.OutputYellowLamp]);

            // 1.0 秒後閃亮
            fakeNow = fakeNow.AddMilliseconds(500);
            Tick(mock, controller);
            Assert.True(mock.ReadY0ToY17()[io.OutputYellowLamp]);

            // 滿 3.0 秒且在原點極限 -> 進入 Standby，YL 滅、GL 亮
            fakeNow = fakeNow.AddSeconds(2);
            Q2StatusSnapshot done = Tick(mock, controller);
            Assert.Equal(Q2Step.Standby, done.Step);
            Assert.True(done.IsAtMechanicalHome);
            Assert.False(mock.ReadY0ToY17()[io.OutputYellowLamp]);
            Assert.True(mock.ReadY0ToY17()[io.OutputGreenLamp]);
        }
    }
}
