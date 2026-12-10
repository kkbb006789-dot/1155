namespace Fx3uMonitor.Communication;

/// <summary>
/// 三菱 PLC FX3U 通訊客戶端介面，供真實 Serial Port 實作與 Mock 模擬實作共用。
/// </summary>
public interface IFx3uClient : IDisposable
{
    /// <summary>
    /// 通訊封包紀錄事件（TX/RX Hex 字串或連線資訊）。
    /// </summary>
    event Action<string>? TrafficLogged;

    /// <summary>
    /// 取得目前是否已連線。
    /// </summary>
    bool IsConnected { get; }

    /// <summary>
    /// 取得目前連線的 Port 名稱。
    /// </summary>
    string? PortName { get; }

    /// <summary>
    /// 連線至指定 COM Port。
    /// </summary>
    void Connect(string portName, int readTimeoutMs = 500, int writeTimeoutMs = 500);

    /// <summary>
    /// 關閉目前連線。
    /// </summary>
    void Disconnect();

    /// <summary>
    /// 讀取 Y0~Y7 與 Y10~Y17 狀態（共 16 點）。
    /// </summary>
    bool[] ReadY0ToY17();

    /// <summary>
    /// 讀取 X0~X7 與 X10~X17 狀態（共 16 點）。
    /// </summary>
    bool[] ReadX0ToX17();

    /// <summary>
    /// 強制設定指定 Y 接點為 ON 或 OFF。
    /// </summary>
    /// <param name="yIndex">0~7 對應 Y0~Y7，8~15 對應 Y10~Y17。</param>
    /// <param name="turnOn">true 為強制 ON，false 為強制 OFF。</param>
    bool ForceY(int yIndex, bool turnOn);
}
