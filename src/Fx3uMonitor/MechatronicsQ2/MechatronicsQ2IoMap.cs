namespace Fx3uMonitor.MechatronicsQ2;

/// <summary>
/// 機電整合丙級第二題官方 I/O 配置表（X0~X17 與 Y0~Y17）。
/// 索引 0~7 對應 X0~X7 / Y0~Y7；索引 8~15 對應 X10~X17 / Y10~Y17。
/// </summary>
public sealed class MechatronicsQ2IoMap
{
    public bool EmergencyStopIsNormallyClosed { get; init; } = true;

    // 輸入點 (X0~X17)
    public int InputFeedExtendLimit { get; init; } = 0;         // X0: a1 推料缸前端點
    public int InputFeedRetractLimit { get; init; } = 1;        // X1: a0 推料缸後端點
    public int InputRotaryZeroLimit { get; init; } = 2;         // X2: b0 迴轉缸 0° 端點
    public int InputRotaryPlus90Limit { get; init; } = 3;       // X3: b1 迴轉缸 +90° 端點
    public int InputRotaryMinus90Limit { get; init; } = 4;      // X4: b2 迴轉缸 -90° 端點
    public int InputVacuumPressureSwitch { get; init; } = 5;    // X5: ps1 真空壓力開關
    public int InputLiftUpperLimit { get; init; } = 6;          // X6: d0 升降模組上端點
    public int InputLiftLowerLimit { get; init; } = 7;          // X7: d1 升降模組下端點

    public int InputPartDirectionSensor { get; init; } = 8;     // X10: s1 料件方向感測器 (true=左側凹槽, false=右側凹槽)
    public int InputCos1WorkMode { get; init; } = 11;           // X13: COS1 (false=復歸模式, true=工作模式)
    public int InputCos2StepMode { get; init; } = 12;           // X14: COS2_L (true=指定功能/調機)
    public int InputCos2ContinuousMode { get; init; } = 13;     // X15: COS2_R (true=連續循環)
    public int InputStartResetButton { get; init; } = 14;       // X16: ST/RST 啟動鈕/復歸鈕
    public int InputEmergencyStop { get; init; } = 15;          // X17: EMS 緊急停止開關 (NC)

    // 輸出點 (Y0~Y17)
    public int OutputFeedExtendSol { get; init; } = 0;          // Y0: A 推料缸伸出
    public int OutputZeroAssist { get; init; } = 2;             // Y2: R2 轉至 0° 輔助定位機構
    public int OutputRotaryPlus90 { get; init; } = 3;           // Y3: B1 迴轉缸轉至 0°/+90°
    public int OutputRotaryMinus90 { get; init; } = 4;          // Y4: B2 迴轉缸轉至 0°/-90°
    public int OutputVacuumSuction { get; init; } = 5;          // Y5: C+ 真空吸盤吸
    public int OutputVacuumRelease { get; init; } = 6;          // Y6: C- 真空吸盤放
    public int OutputLiftMotor { get; init; } = 7;              // Y7: R1 升降模組馬達旋轉 (M+)

    public int OutputRedLamp { get; init; } = 13;               // Y15: RL 紅燈 (運轉燈)
    public int OutputYellowLamp { get; init; } = 14;            // Y16: YL 黃燈 (復歸燈 0.5s 閃爍)
    public int OutputGreenLamp { get; init; } = 15;             // Y17: GL 綠燈 (待機燈)
}
