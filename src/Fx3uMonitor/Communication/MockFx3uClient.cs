using System.Globalization;
using Fx3uMonitor.MechatronicsQ2;

namespace Fx3uMonitor.Communication;

/// <summary>
/// 模擬三菱 PLC FX3U 的記憶體客戶端，供無實體 PLC 時進行介面操作與單元測試。
/// </summary>
public sealed class MockFx3uClient : IFx3uClient
{
    private readonly object _syncLock = new();
    private readonly bool[] _xStates = new bool[Fx3uSerialClient.PointCount];
    private readonly bool[] _yStates = new bool[Fx3uSerialClient.PointCount];
    private bool _isConnected;
    private string? _portName;
    private bool _disposed;
    private Q2WorkpieceKind _currentSimulatedWorkpiece = Q2WorkpieceKind.None;
    private bool _isEmergencyStopActive;

    public event Action<string>? TrafficLogged;

    public bool IsConnected
    {
        get
        {
            lock (_syncLock)
            {
                return _isConnected;
            }
        }
    }

    public string? PortName
    {
        get
        {
            lock (_syncLock)
            {
                return _portName;
            }
        }
    }

    public void Connect(string portName, int readTimeoutMs = 500, int writeTimeoutMs = 500)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new ArgumentException("COM Port 名稱不可為空。", nameof(portName));
        }

        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _portName = portName.Trim();
            _isConnected = true;
            TrafficLogged?.Invoke($"[MOCK] 已連線至模擬 PLC ({_portName})");
        }
    }

    public void Disconnect()
    {
        lock (_syncLock)
        {
            if (!_isConnected)
            {
                return;
            }

            string? port = _portName;
            _isConnected = false;
            _portName = null;
            TrafficLogged?.Invoke($"[MOCK] 已中斷模擬 PLC 連線 ({port})");
        }
    }

    public bool[] ReadY0ToY17()
    {
        lock (_syncLock)
        {
            EnsureConnected();
            byte[] cmd = Fx3uSerialClient.BuildReadCommand(Fx3uSerialClient.AddressY0ToY17, 2);
            TrafficLogged?.Invoke($"TX: {Fx3uSerialClient.FormatHex(cmd)}");
            TrafficLogged?.Invoke($"RX: {Fx3uSerialClient.FormatHex(BuildMockReadResponse(_yStates))}");
            return (bool[])_yStates.Clone();
        }
    }

    public bool[] ReadX0ToX17()
    {
        lock (_syncLock)
        {
            EnsureConnected();
            byte[] cmd = Fx3uSerialClient.BuildReadCommand(Fx3uSerialClient.AddressX0ToX17, 2);
            TrafficLogged?.Invoke($"TX: {Fx3uSerialClient.FormatHex(cmd)}");
            TrafficLogged?.Invoke($"RX: {Fx3uSerialClient.FormatHex(BuildMockReadResponse(_xStates))}");
            return (bool[])_xStates.Clone();
        }
    }

    public bool ForceY(int yIndex, bool turnOn)
    {
        if (yIndex is < 0 or >= Fx3uSerialClient.PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(yIndex), "Y 接點索引必須介於 0 到 15 之間。");
        }

        lock (_syncLock)
        {
            EnsureConnected();
            byte[] cmd = Fx3uSerialClient.BuildForceYCommand(yIndex, turnOn);
            TrafficLogged?.Invoke($"TX: {Fx3uSerialClient.FormatHex(cmd)}");
            _yStates[yIndex] = turnOn;
            TrafficLogged?.Invoke($"RX: {Fx3uSerialClient.Ack:X2}");
            return true;
        }
    }

    /// <summary>
    /// 設定模擬輸入點 X0~X17 狀態（測試或模擬用）。
    /// </summary>
    public void SetX(int xIndex, bool isOn)
    {
        if (xIndex is < 0 or >= Fx3uSerialClient.PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(xIndex), "X 接點索引必須介於 0 到 15 之間。");
        }

        lock (_syncLock)
        {
            _xStates[xIndex] = isOn;
            if (xIndex == MechatronicsQ2Map.X17)
            {
                _isEmergencyStopActive = !isOn;
            }
        }
    }

    /// <summary>
    /// 取得目前模擬投入的工件類型。
    /// </summary>
    public Q2WorkpieceKind CurrentSimulatedWorkpiece
    {
        get
        {
            lock (_syncLock)
            {
                return _currentSimulatedWorkpiece;
            }
        }
    }

    /// <summary>
    /// 取得目前模擬急停是否觸發中。
    /// </summary>
    public bool IsEmergencyStopActive
    {
        get
        {
            lock (_syncLock)
            {
                return _isEmergencyStopActive;
            }
        }
    }

    /// <summary>
    /// 投入指定類型工件（紅色正面 / 紅色反面 / 黑色），並同步更新感測器 X10 / X11 與推料端點。
    /// </summary>
    public void InjectWorkpiece(Q2WorkpieceKind workpiece)
    {
        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _currentSimulatedWorkpiece = workpiece;

            switch (workpiece)
            {
                case Q2WorkpieceKind.RedUpright:
                    _xStates[MechatronicsQ2Map.X10] = true;
                    _xStates[MechatronicsQ2Map.X11] = true;
                    break;
                case Q2WorkpieceKind.RedInverted:
                    _xStates[MechatronicsQ2Map.X10] = false;
                    _xStates[MechatronicsQ2Map.X11] = true;
                    break;
                case Q2WorkpieceKind.Black:
                    _xStates[MechatronicsQ2Map.X10] = false;
                    _xStates[MechatronicsQ2Map.X11] = false;
                    break;
                case Q2WorkpieceKind.None:
                    _xStates[MechatronicsQ2Map.X10] = false;
                    _xStates[MechatronicsQ2Map.X11] = false;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(workpiece), workpiece, "不支援的工件類型。");
            }

            TrafficLogged?.Invoke($"[MOCK] 投入模擬工件: {workpiece} (X10={_xStates[MechatronicsQ2Map.X10]}, X11={_xStates[MechatronicsQ2Map.X11]})");
        }
    }

    /// <summary>
    /// 投入紅色正面 (RedUpright) 模擬工件。
    /// </summary>
    public void SimulateRedUprightWorkpiece() => InjectWorkpiece(Q2WorkpieceKind.RedUpright);

    /// <summary>
    /// 投入紅色反面 (RedInverted) 模擬工件。
    /// </summary>
    public void SimulateRedInvertedWorkpiece() => InjectWorkpiece(Q2WorkpieceKind.RedInverted);

    /// <summary>
    /// 投入黑色 (Black) 模擬工件。
    /// </summary>
    public void SimulateBlackWorkpiece() => InjectWorkpiece(Q2WorkpieceKind.Black);

    /// <summary>
    /// 模擬觸發緊急停止（X17 NC 接點斷開為 false，並切斷驅動輸出）。
    /// </summary>
    public void TriggerEmergencyStop()
    {
        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _isEmergencyStopActive = true;
            _xStates[MechatronicsQ2Map.X17] = false;

            _yStates[MechatronicsQ2Map.Y0] = false;
            _yStates[MechatronicsQ2Map.Y1] = false;
            _yStates[MechatronicsQ2Map.Y2] = false;
            _yStates[MechatronicsQ2Map.Y3] = false;
            _yStates[MechatronicsQ2Map.Y4] = false;
            _yStates[MechatronicsQ2Map.Y6] = false;
            _yStates[MechatronicsQ2Map.Y7] = false;
            _yStates[MechatronicsQ2Map.Y15] = false;

            TrafficLogged?.Invoke("[MOCK] 觸發緊急停止 (X17=OFF)");
        }
    }

    /// <summary>
    /// 模擬解除緊急停止（X17 NC 接點恢復閉合為 true）。
    /// </summary>
    public void ReleaseEmergencyStop()
    {
        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _isEmergencyStopActive = false;
            _xStates[MechatronicsQ2Map.X17] = true;
            TrafficLogged?.Invoke("[MOCK] 解除緊急停止 (X17=ON)");
        }
    }

    /// <summary>
    /// 將模擬 PLC 輸入點重設為機械原點狀態（X1/X2/X6/X17=ON，其餘感測歸零）。
    /// </summary>
    public void ResetToMechanicalHome()
    {
        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Array.Clear(_xStates);
            _xStates[MechatronicsQ2Map.X1] = true;
            _xStates[MechatronicsQ2Map.X2] = true;
            _xStates[MechatronicsQ2Map.X6] = true;
            _xStates[MechatronicsQ2Map.X17] = true;
            _isEmergencyStopActive = false;
            _currentSimulatedWorkpiece = Q2WorkpieceKind.None;
            TrafficLogged?.Invoke("[MOCK] 重設為機械原點狀態");
        }
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _isConnected = false;
            _portName = null;
            _disposed = true;
        }
    }

    private void EnsureConnected()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_isConnected)
        {
            throw new InvalidOperationException("尚未連線至模擬 PLC。");
        }
    }

    private static byte[] BuildMockReadResponse(bool[] states)
    {
        int nibble0To3 = PackNibble(states, 0);
        int nibble4To7 = PackNibble(states, 4);
        int nibble10To13 = PackNibble(states, 8);
        int nibble14To17 = PackNibble(states, 12);

        string dataHex = string.Create(4, (nibble4To7, nibble0To3, nibble14To17, nibble10To13), static (span, n) =>
        {
            span[0] = n.nibble4To7.ToString("X1", CultureInfo.InvariantCulture)[0];
            span[1] = n.nibble0To3.ToString("X1", CultureInfo.InvariantCulture)[0];
            span[2] = n.nibble14To17.ToString("X1", CultureInfo.InvariantCulture)[0];
            span[3] = n.nibble10To13.ToString("X1", CultureInfo.InvariantCulture)[0];
        });

        var frame = new byte[8];
        frame[0] = Fx3uSerialClient.Stx;
        for (int i = 0; i < 4; i++)
        {
            frame[1 + i] = (byte)dataHex[i];
        }

        frame[5] = Fx3uSerialClient.Etx;
        (byte high, byte low) = Fx3uSerialClient.CalculateChecksum(frame.AsSpan(1, 5));
        frame[6] = high;
        frame[7] = low;
        return frame;
    }

    private static int PackNibble(bool[] states, int offset)
    {
        int value = 0;
        for (int bit = 0; bit < 4; bit++)
        {
            if (states[offset + bit])
            {
                value |= 1 << bit;
            }
        }

        return value;
    }
}
