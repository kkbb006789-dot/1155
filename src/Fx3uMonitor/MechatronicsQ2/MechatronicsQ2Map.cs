namespace Fx3uMonitor.MechatronicsQ2;

/// <summary>
/// 機電整合丙級第二題 PLC 點位映射表（X0~X17 與 Y0~Y17）。
/// 索引 0~7 對應 X0~X7 / Y0~Y7；索引 8~15 對應 X10~X17 / Y10~Y17。
/// </summary>
public sealed class MechatronicsQ2Map
{
    public const int TotalPointCount = 16;

    // ===== 輸入點位常數 (X0~X17) =====
    public const int X0 = 0;   // a1: 推料缸前端點
    public const int X1 = 1;   // a0: 推料缸後端點
    public const int X2 = 2;   // b0: 迴轉缸 0° 端點
    public const int X3 = 3;   // b1: 迴轉缸 +90° 端點
    public const int X4 = 4;   // b2: 迴轉缸 -90° 端點
    public const int X5 = 5;   // ps1: 真空壓力開關
    public const int X6 = 6;   // d0: 升降模組上端點
    public const int X7 = 7;   // d1: 升降模組下端點
    public const int X10 = 8;  // s1: 料件方向/正面感測 (true=正面/左側凹槽, false=反面/右側凹槽)
    public const int X11 = 9;  // s2: 料件顏色感測 (true=紅色, false=黑色)
    public const int X12 = 10; // 預留感測點位
    public const int X13 = 11; // COS1: false=復歸模式, true=工作模式
    public const int X14 = 12; // COS2_L: true=指定功能/調機
    public const int X15 = 13; // COS2_R: true=連續循環
    public const int X16 = 14; // ST/RST: 啟動/復歸按鈕
    public const int X17 = 15; // EMS: 緊急停止開關 (NC 接點，正常為 true，觸發為 false)

    // ===== 輸出點位常數 (Y0~Y17) =====
    public const int Y0 = 0;   // A: 推料缸伸出電磁閥
    public const int Y1 = 1;   // D_DIV: 黑色工件分流/推除電磁閥
    public const int Y2 = 2;   // R2: 轉至 0° 輔助定位機構
    public const int Y3 = 3;   // B1: 迴轉缸轉至 +90°
    public const int Y4 = 4;   // B2: 迴轉缸轉至 -90°
    public const int Y5 = 5;   // C+: 真空吸盤吸取
    public const int Y6 = 6;   // C-: 真空吸盤釋放
    public const int Y7 = 7;   // R1: 升降模組馬達旋轉 (M+)
    public const int Y10 = 8;  // 預留輸出點位
    public const int Y11 = 9;  // 預留輸出點位
    public const int Y12 = 10; // 預留輸出點位
    public const int Y13 = 11; // 預留輸出點位
    public const int Y14 = 12; // 預留輸出點位
    public const int Y15 = 13; // RL: 紅燈 (運轉燈)
    public const int Y16 = 14; // YL: 黃燈 (復歸燈)
    public const int Y17 = 15; // GL: 綠燈 (待機燈)

    // ===== 語意化輸入屬性 (X0~X17) =====
    public int FeedExtendLimit { get; init; } = X0;
    public int FeedRetractLimit { get; init; } = X1;
    public int RotaryZeroLimit { get; init; } = X2;
    public int RotaryPlus90Limit { get; init; } = X3;
    public int RotaryMinus90Limit { get; init; } = X4;
    public int VacuumPressureSwitch { get; init; } = X5;
    public int LiftUpperLimit { get; init; } = X6;
    public int LiftLowerLimit { get; init; } = X7;
    public int PartDirectionSensor { get; init; } = X10;
    public int PartColorSensor { get; init; } = X11;
    public int SpareInputX12 { get; init; } = X12;
    public int Cos1WorkMode { get; init; } = X13;
    public int Cos2StepMode { get; init; } = X14;
    public int Cos2ContinuousMode { get; init; } = X15;
    public int StartResetButton { get; init; } = X16;
    public int EmergencyStop { get; init; } = X17;
    public bool EmergencyStopIsNormallyClosed { get; init; } = true;

    // ===== 語意化輸出屬性 (Y0~Y17) =====
    public int FeedExtendSol { get; init; } = Y0;
    public int DivertSol { get; init; } = Y1;
    public int ZeroAssist { get; init; } = Y2;
    public int RotaryPlus90 { get; init; } = Y3;
    public int RotaryMinus90 { get; init; } = Y4;
    public int VacuumSuction { get; init; } = Y5;
    public int VacuumRelease { get; init; } = Y6;
    public int LiftMotor { get; init; } = Y7;
    public int RedLamp { get; init; } = Y15;
    public int YellowLamp { get; init; } = Y16;
    public int GreenLamp { get; init; } = Y17;

    /// <summary>
    /// 取得 X 點位代號字串（如 "X0"~"X7"、"X10"~"X17"）。
    /// </summary>
    public static string GetXAddressName(int xIndex)
    {
        ValidatePointIndex(xIndex, nameof(xIndex));
        return xIndex < 8 ? $"X{xIndex}" : $"X1{xIndex - 8}";
    }

    /// <summary>
    /// 取得 Y 點位代號字串（如 "Y0"~"Y7"、"Y10"~"Y17"）。
    /// </summary>
    public static string GetYAddressName(int yIndex)
    {
        ValidatePointIndex(yIndex, nameof(yIndex));
        return yIndex < 8 ? $"Y{yIndex}" : $"Y1{yIndex - 8}";
    }

    /// <summary>
    /// 轉換為既有控制器使用的 <see cref="MechatronicsQ2IoMap"/>。
    /// </summary>
    public MechatronicsQ2IoMap ToIoMap() => new()
    {
        EmergencyStopIsNormallyClosed = EmergencyStopIsNormallyClosed,
        InputFeedExtendLimit = FeedExtendLimit,
        InputFeedRetractLimit = FeedRetractLimit,
        InputRotaryZeroLimit = RotaryZeroLimit,
        InputRotaryPlus90Limit = RotaryPlus90Limit,
        InputRotaryMinus90Limit = RotaryMinus90Limit,
        InputVacuumPressureSwitch = VacuumPressureSwitch,
        InputLiftUpperLimit = LiftUpperLimit,
        InputLiftLowerLimit = LiftLowerLimit,
        InputPartDirectionSensor = PartDirectionSensor,
        InputCos1WorkMode = Cos1WorkMode,
        InputCos2StepMode = Cos2StepMode,
        InputCos2ContinuousMode = Cos2ContinuousMode,
        InputStartResetButton = StartResetButton,
        InputEmergencyStop = EmergencyStop,
        OutputFeedExtendSol = FeedExtendSol,
        OutputZeroAssist = ZeroAssist,
        OutputRotaryPlus90 = RotaryPlus90,
        OutputRotaryMinus90 = RotaryMinus90,
        OutputVacuumSuction = VacuumSuction,
        OutputVacuumRelease = VacuumRelease,
        OutputLiftMotor = LiftMotor,
        OutputRedLamp = RedLamp,
        OutputYellowLamp = YellowLamp,
        OutputGreenLamp = GreenLamp
    };

    private static void ValidatePointIndex(int index, string paramName)
    {
        if (index is < 0 or >= TotalPointCount)
        {
            throw new ArgumentOutOfRangeException(paramName, "點位索引必須介於 0 到 15 之間。");
        }
    }
}
