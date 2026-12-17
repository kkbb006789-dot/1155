using Fx3uMonitor.Communication;

namespace Fx3uMonitor.Vision;

/// <summary>
/// 虛實同動包裝器：將實體（或主要）PLC 的讀取與 ForceY 控制同步鏡像至虛擬 <see cref="MockFx3uClient"/>。
/// </summary>
public sealed class VirtualPhysicalTwinClient : IFx3uClient
{
    private readonly IFx3uClient _primaryClient;
    private readonly MockFx3uClient _virtualTwin;
    private readonly bool _ownsVirtualTwin;
    private bool _isTwinSyncEnabled = true;

    public VirtualPhysicalTwinClient(IFx3uClient primaryClient, MockFx3uClient? virtualTwin = null)
    {
        _primaryClient = primaryClient ?? throw new ArgumentNullException(nameof(primaryClient));
        if (virtualTwin is not null)
        {
            _virtualTwin = virtualTwin;
            _ownsVirtualTwin = false;
        }
        else
        {
            _virtualTwin = new MockFx3uClient();
            _virtualTwin.Connect("VIRTUAL-TWIN");
            _ownsVirtualTwin = true;
        }
    }

    public IFx3uClient PrimaryClient => _primaryClient;

    public MockFx3uClient VirtualTwin => _virtualTwin;

    public bool IsTwinSyncEnabled
    {
        get => _isTwinSyncEnabled;
        set => _isTwinSyncEnabled = value;
    }

    public event Action<string>? TrafficLogged
    {
        add => _primaryClient.TrafficLogged += value;
        remove => _primaryClient.TrafficLogged -= value;
    }

    public event Action<bool[], bool[]>? TwinStateUpdated;

    public bool IsConnected => _primaryClient.IsConnected;

    public string? PortName => _primaryClient.PortName;

    public void Connect(string portName, int readTimeoutMs = 500, int writeTimeoutMs = 500)
    {
        _primaryClient.Connect(portName, readTimeoutMs, writeTimeoutMs);
        if (_isTwinSyncEnabled && !_virtualTwin.IsConnected)
        {
            _virtualTwin.Connect("VIRTUAL-TWIN");
        }
    }

    public void Disconnect()
    {
        _primaryClient.Disconnect();
    }

    public bool[] ReadY0ToY17()
    {
        bool[] states = _primaryClient.ReadY0ToY17();
        if (_isTwinSyncEnabled && !ReferenceEquals(_primaryClient, _virtualTwin))
        {
            EnsureVirtualConnected();
            for (int i = 0; i < states.Length; i++)
            {
                _virtualTwin.ForceY(i, states[i]);
            }

            TwinStateUpdated?.Invoke(_virtualTwin.ReadX0ToX17(), states);
        }

        return states;
    }

    public bool[] ReadX0ToX17()
    {
        bool[] states = _primaryClient.ReadX0ToX17();
        if (_isTwinSyncEnabled && !ReferenceEquals(_primaryClient, _virtualTwin))
        {
            EnsureVirtualConnected();
            for (int i = 0; i < states.Length; i++)
            {
                _virtualTwin.SetX(i, states[i]);
            }

            TwinStateUpdated?.Invoke(states, _virtualTwin.ReadY0ToY17());
        }

        return states;
    }

    public bool ForceY(int yIndex, bool turnOn)
    {
        bool result = _primaryClient.ForceY(yIndex, turnOn);
        if (result && _isTwinSyncEnabled && !ReferenceEquals(_primaryClient, _virtualTwin))
        {
            EnsureVirtualConnected();
            _virtualTwin.ForceY(yIndex, turnOn);
            TwinStateUpdated?.Invoke(_virtualTwin.ReadX0ToX17(), _virtualTwin.ReadY0ToY17());
        }

        return result;
    }

    public bool[] GetVirtualYStates()
    {
        EnsureVirtualConnected();
        return _virtualTwin.ReadY0ToY17();
    }

    public void SetVirtualY(int yIndex, bool turnOn)
    {
        EnsureVirtualConnected();
        _virtualTwin.ForceY(yIndex, turnOn);
        TwinStateUpdated?.Invoke(_virtualTwin.ReadX0ToX17(), _virtualTwin.ReadY0ToY17());
    }

    private void EnsureVirtualConnected()
    {
        if (!_virtualTwin.IsConnected)
        {
            _virtualTwin.Connect("VIRTUAL-TWIN");
        }
    }

    public void Dispose()
    {
        _primaryClient.Dispose();
        if (_ownsVirtualTwin)
        {
            _virtualTwin.Dispose();
        }
    }
}
