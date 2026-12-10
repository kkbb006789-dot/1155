using System.Globalization;
using System.IO.Ports;
using System.Text;

namespace Fx3uMonitor.Communication;

/// <summary>
/// 三菱 PLC FX3U Serial Port 通訊客戶端（9600, 7, Even, 1）。
/// 負責讀取 X0~X17、Y0~Y17 狀態與強制 Y0~Y17 ON/OFF 指令。
/// </summary>
public sealed class Fx3uSerialClient : IFx3uClient
{
    public const byte Stx = 0x02;
    public const byte Etx = 0x03;
    public const byte Ack = 0x06;
    public const byte Nak = 0x15;

    public const string AddressY0ToY17 = "00A0";
    public const string AddressX0ToX17 = "0080";
    public const int PointCount = 16;

    private readonly object _syncLock = new();
    private SerialPort? _serialPort;
    private bool _disposed;

    /// <summary>
    /// 通訊封包紀錄事件（TX/RX Hex 字串）。
    /// </summary>
    public event Action<string>? TrafficLogged;

    /// <summary>
    /// 取得目前是否已連線。
    /// </summary>
    public bool IsConnected
    {
        get
        {
            lock (_syncLock)
            {
                return _serialPort is { IsOpen: true };
            }
        }
    }

    /// <summary>
    /// 取得目前連線的 COM Port 名稱。
    /// </summary>
    public string? PortName
    {
        get
        {
            lock (_syncLock)
            {
                return _serialPort?.PortName;
            }
        }
    }

    /// <summary>
    /// 取得本機可用的 Serial Port 名稱清單。
    /// </summary>
    public static string[] GetAvailablePorts()
    {
        return SerialPort.GetPortNames()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// 開啟指定 COM Port 並套用 FX3U 通訊參數（9600, 7, Even, 1）。
    /// </summary>
    public void Connect(string portName, int readTimeoutMs = 500, int writeTimeoutMs = 500)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new ArgumentException("COM Port 名稱不可為空。", nameof(portName));
        }

        lock (_syncLock)
        {
            ThrowIfDisposed();
            DisconnectInternal();

            var port = new SerialPort(portName.Trim())
            {
                BaudRate = 9600,
                DataBits = 7,
                Parity = Parity.Even,
                StopBits = StopBits.One,
                Handshake = Handshake.None,
                ReadTimeout = readTimeoutMs,
                WriteTimeout = writeTimeoutMs
            };

            port.Open();
            port.DiscardInBuffer();
            port.DiscardOutBuffer();
            _serialPort = port;
            LogTraffic($"[INFO] 已連線至 {port.PortName} (9600, 7, Even, 1)");
        }
    }

    /// <summary>
    /// 關閉目前的 Serial Port 連線。
    /// </summary>
    public void Disconnect()
    {
        lock (_syncLock)
        {
            DisconnectInternal();
        }
    }

    /// <summary>
    /// 讀取 Y0~Y7 與 Y10~Y17 狀態（共 16 點）。
    /// </summary>
    public bool[] ReadY0ToY17()
    {
        byte[] command = BuildReadCommand(AddressY0ToY17, 2);
        byte[] response = SendAndReceiveFrame(command, expectedLength: 8);
        return ParseDeviceReadResponse(response);
    }

    /// <summary>
    /// 讀取 X0~X7 與 X10~X17 狀態（共 16 點）。
    /// </summary>
    public bool[] ReadX0ToX17()
    {
        byte[] command = BuildReadCommand(AddressX0ToX17, 2);
        byte[] response = SendAndReceiveFrame(command, expectedLength: 8);
        return ParseDeviceReadResponse(response);
    }

    /// <summary>
    /// 強制設定指定 Y 接點為 ON 或 OFF。
    /// </summary>
    /// <param name="yIndex">0~7 對應 Y0~Y7，8~15 對應 Y10~Y17。</param>
    /// <param name="turnOn">true 為強制 ON，false 為強制 OFF。</param>
    public bool ForceY(int yIndex, bool turnOn)
    {
        byte[] command = BuildForceYCommand(yIndex, turnOn);

        lock (_syncLock)
        {
            SerialPort port = EnsureConnectedPort();
            port.DiscardInBuffer();
            port.Write(command, 0, command.Length);
            LogTraffic($"TX: {FormatHex(command)}");

            int reply = port.ReadByte();
            LogTraffic($"RX: {reply:X2}");

            if (reply == Ack)
            {
                return true;
            }

            if (reply == Nak)
            {
                return false;
            }

            throw new InvalidDataException($"強制 Y 接點時收到非預期回應位元組: 0x{reply:X2}");
        }
    }

    /// <summary>
    /// 組裝讀取接點狀態的 FX3U 指令封包。
    /// 格式: STX(02) + '0'(30) + 4碼ASCII位址 + 2碼ASCII長度 + ETX(03) + 2碼Checksum
    /// </summary>
    public static byte[] BuildReadCommand(string hexAddress, int byteCount)
    {
        if (string.IsNullOrWhiteSpace(hexAddress) || hexAddress.Length != 4)
        {
            throw new ArgumentException("位址必須為 4 碼十六進位字串。", nameof(hexAddress));
        }

        if (byteCount is < 1 or > 255)
        {
            throw new ArgumentOutOfRangeException(nameof(byteCount), "讀取長度必須介於 1 到 255 之間。");
        }

        string payloadText = $"0{hexAddress.ToUpperInvariant()}{byteCount:X2}";
        return BuildFrame(Encoding.ASCII.GetBytes(payloadText));
    }

    /// <summary>
    /// 組裝強制 Y0~Y17 ON/OFF 的 FX3U 指令封包。
    /// 格式: STX(02) + ('7' ON / '8' OFF) + '0' + [0..F] + "05" + ETX(03) + 2碼Checksum
    /// </summary>
    public static byte[] BuildForceYCommand(int yIndex, bool turnOn)
    {
        if (yIndex is < 0 or >= PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(yIndex), "Y 接點索引必須介於 0 到 15 之間。");
        }

        char cmdChar = turnOn ? '7' : '8';
        string pointHex = yIndex.ToString("X1", CultureInfo.InvariantCulture);
        string payloadText = $"{cmdChar}0{pointHex}05";
        return BuildFrame(Encoding.ASCII.GetBytes(payloadText));
    }

    /// <summary>
    /// 解析讀取 X/Y 回傳的 8-byte 封包為 16 個接點狀態。
    /// 回傳資料順序: [0]=4~7, [1]=0~3, [2]=14~17, [3]=10~13。
    /// </summary>
    public static bool[] ParseDeviceReadResponse(byte[] frame, bool validateChecksum = true)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (frame.Length != 8)
        {
            throw new InvalidDataException($"回傳封包長度應為 8 bytes，實際為 {frame.Length} bytes。");
        }

        if (frame[0] != Stx || frame[5] != Etx)
        {
            throw new InvalidDataException($"回傳封包格式錯誤（STX/ETX 不符）: {FormatHex(frame)}");
        }

        if (validateChecksum)
        {
            (byte expectedHigh, byte expectedLow) = CalculateChecksum(frame.AsSpan(1, 5));
            if (frame[6] != expectedHigh || frame[7] != expectedLow)
            {
                throw new InvalidDataException(
                    $"Checksum 驗證失敗，預期 {((char)expectedHigh)}{((char)expectedLow)}，實際 {((char)frame[6])}{((char)frame[7])}。");
            }
        }

        int nibble4To7 = ParseAsciiHexNibble(frame[1]);
        int nibble0To3 = ParseAsciiHexNibble(frame[2]);
        int nibble14To17 = ParseAsciiHexNibble(frame[3]);
        int nibble10To13 = ParseAsciiHexNibble(frame[4]);

        var states = new bool[PointCount];
        FillNibbleBits(states, offset: 0, nibble0To3);
        FillNibbleBits(states, offset: 4, nibble4To7);
        FillNibbleBits(states, offset: 8, nibble10To13);
        FillNibbleBits(states, offset: 12, nibble14To17);
        return states;
    }

    /// <summary>
    /// 計算 FX3U 協定的 Checksum（加總 CMD 至 ETX 的所有位元組，取低位元組轉 2 碼大寫 ASCII Hex）。
    /// </summary>
    public static (byte High, byte Low) CalculateChecksum(ReadOnlySpan<byte> data)
    {
        int sum = 0;
        foreach (byte b in data)
        {
            sum += b;
        }

        string hex = (sum & 0xFF).ToString("X2", CultureInfo.InvariantCulture);
        return ((byte)hex[0], (byte)hex[1]);
    }

    /// <summary>
    /// 取得八進位接點名稱（例如 Y0~Y7, Y10~Y17）。
    /// </summary>
    public static string GetPointLabel(string prefix, int index)
    {
        if (index is < 0 or >= PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index), "索引必須介於 0 到 15 之間。");
        }

        int octalNumber = index < 8 ? index : index + 2;
        return $"{prefix}{octalNumber}";
    }

    /// <summary>
    /// 將位元組陣列格式化為空白分隔的十六進位字串。
    /// </summary>
    public static string FormatHex(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(bytes.Length * 3);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            DisconnectInternal();
            _disposed = true;
        }
    }

    private static byte[] BuildFrame(ReadOnlySpan<byte> payload)
    {
        var frame = new byte[1 + payload.Length + 1 + 2];
        frame[0] = Stx;
        payload.CopyTo(frame.AsSpan(1));
        frame[1 + payload.Length] = Etx;

        (byte high, byte low) = CalculateChecksum(frame.AsSpan(1, payload.Length + 1));
        frame[^2] = high;
        frame[^1] = low;
        return frame;
    }

    private static int ParseAsciiHexNibble(byte asciiByte)
    {
        char c = (char)asciiByte;
        return c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'A' and <= 'F' => c - 'A' + 10,
            >= 'a' and <= 'f' => c - 'a' + 10,
            _ => throw new InvalidDataException($"無效的 ASCII Hex 字元: 0x{asciiByte:X2}")
        };
    }

    private static void FillNibbleBits(bool[] states, int offset, int nibble)
    {
        for (int bit = 0; bit < 4; bit++)
        {
            states[offset + bit] = (nibble & (1 << bit)) != 0;
        }
    }

    private byte[] SendAndReceiveFrame(byte[] command, int expectedLength)
    {
        lock (_syncLock)
        {
            SerialPort port = EnsureConnectedPort();
            port.DiscardInBuffer();
            port.Write(command, 0, command.Length);
            LogTraffic($"TX: {FormatHex(command)}");

            var buffer = new byte[expectedLength];

            // 先對齊到 STX (0x02)
            while (true)
            {
                int first = port.ReadByte();
                if (first == Stx)
                {
                    buffer[0] = Stx;
                    break;
                }
            }

            int offset = 1;
            while (offset < expectedLength)
            {
                int read = port.Read(buffer, offset, expectedLength - offset);
                if (read <= 0)
                {
                    throw new TimeoutException("讀取 PLC 回傳封包逾時。");
                }

                offset += read;
            }

            LogTraffic($"RX: {FormatHex(buffer)}");
            return buffer;
        }
    }

    private SerialPort EnsureConnectedPort()
    {
        ThrowIfDisposed();
        if (_serialPort is not { IsOpen: true })
        {
            throw new InvalidOperationException("尚未連線至 PLC Serial Port。");
        }

        return _serialPort;
    }

    private void DisconnectInternal()
    {
        if (_serialPort is null)
        {
            return;
        }

        string portName = _serialPort.PortName;
        try
        {
            if (_serialPort.IsOpen)
            {
                _serialPort.Close();
            }
        }
        finally
        {
            _serialPort.Dispose();
            _serialPort = null;
            LogTraffic($"[INFO] 已中斷 {portName} 連線");
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private void LogTraffic(string message)
    {
        TrafficLogged?.Invoke(message);
    }
}
