namespace Fx3uMonitor.MechatronicsQ2;

public enum Q2Cos1Mode
{
    HomingMode, // 復歸模式 (COS1 = OFF)
    WorkMode    // 工作模式 (COS1 = ON)
}

public enum Q2Cos2Function
{
    SingleCycle,     // 單一循環 (COS2_L=0, COS2_R=0)
    ContinuousCycle, // 連續循環 (COS2_R=1, 最多 4 個工件)
    StepDebug        // 指定功能 / 調機功能 (COS2_L=1, 遇 # 步序暫停)
}

public enum Q2Step
{
    Standby,              // 待機狀態 (GL 亮, RL 滅)
    Homing,               // 復歸中 (YL 0.5s 閃爍)
    FeedExtend,           // # 步序1: 推料缸 A 伸出至 a1 並偵測 s1
    FeedRetract,          // 推料缸 A 縮回至 a0
    RotaryToPick,         // # 步序2: 迴轉缸 B 轉至吸取角度 (+90° 或 -90°)
    LiftDownAndPick,      // # 步序3: 升降 D 下降至 d1 並開啟 C+ 吸取 (確認 ps1)
    LiftUpWithPart,       // 升降 D 上升至 d0
    RotaryToZero,         // # 步序4: 迴轉缸 B 轉回 0° (凹槽朝後)
    LiftDownAndRelease,   // # 步序5: 升降 D 下降至 d1，C- 放料至出料斜坡
    LiftUpComplete,       // 升降 D 回到上位 d0，完成單件排料
    EmergencyStop         // 緊急停止 (馬達/電磁閥斷電，吸盤若有吸料保持 C+)
}

public enum PartGrooveDirection
{
    Unknown,
    LeftSide,   // s1 = ON (凹槽在左側)
    RightSide   // s1 = OFF (凹槽在右側)
}

public sealed record Q2StatusSnapshot(
    Q2Cos1Mode Cos1Mode,
    Q2Cos2Function Cos2Function,
    Q2Step Step,
    bool IsAtMechanicalHome,
    bool IsEmergencyStop,
    bool IsHoldingPart,
    bool WaitingStepTrigger,
    bool YellowLampState,
    PartGrooveDirection CurrentDirection,
    int LeftGrooveCount,
    int RightGrooveCount,
    int CycleCompletedCount)
{
    public int TotalCount => LeftGrooveCount + RightGrooveCount;
}
