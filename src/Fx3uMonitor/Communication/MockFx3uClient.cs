using System.Globalization;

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
