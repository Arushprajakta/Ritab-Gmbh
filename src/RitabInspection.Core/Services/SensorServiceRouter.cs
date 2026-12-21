using RitabInspection.Core.Hardware;
using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

/// <summary>
/// Runtime router allowing clean switching between Simulated and DirectLan sensor implementations.
/// </summary>
public sealed class SensorServiceRouter : IDisposable
{
    public static readonly IReadOnlyList<string> AvailableModes = ["Simulated", "DirectLan"];

    private readonly SimulatedKeyenceSensorService _simulated;
    private readonly KeyenceLjSDirectLanService _directLan;
    private readonly object _gate = new();
    private IKeyenceSensorService _active;

    public SensorServiceRouter(
        SimulatedKeyenceSensorService simulated,
        KeyenceLjSDirectLanService directLan,
        string? initialMode = "DirectLan")
    {
        _simulated = simulated;
        _directLan = directLan;
        _active = Resolve(initialMode);
    }

    public IKeyenceSensorService Active
    {
        get { lock (_gate) return _active; }
    }

    public string ActiveModeName => Active.ModeName;

    public async Task<IKeyenceSensorService> SwitchModeAsync(string modeName, CancellationToken cancellationToken = default)
    {
        IKeyenceSensorService next = Resolve(modeName);
        IKeyenceSensorService previous;

        lock (_gate)
        {
            if (ReferenceEquals(_active, next)) return _active;
            previous = _active;
        }

        if (previous.IsConnected)
        {
            await previous.DisconnectAsync(cancellationToken);
        }

        lock (_gate)
        {
            _active = next;
        }

        return next;
    }

    public SensorStatusResponse GetStatusSnapshot()
    {
        var svc = Active;
        return new SensorStatusResponse(
            SensorMode: svc.ModeName,
            AvailableModes: AvailableModes,
            HeadModel: svc.HeadModel,
            IpAddress: svc.IpAddress,
            Port: svc.Port,
            Hardware: svc.Status,
            HasLatestFrame: svc.LatestFrame is not null,
            NativeDllPresent: KeyenceLjsNativeMethods.IsNativeDllAvailable(),
            HeadSpecs: HardwareCatalog.HeadSpecs,
            PartPresets: HardwareCatalog.PartPresets);
    }

    private IKeyenceSensorService Resolve(string? modeName) =>
        string.Equals(modeName?.Trim(), "Simulated", StringComparison.OrdinalIgnoreCase)
            ? _simulated
            : _directLan;

    public void Dispose() => _directLan.Dispose();
}
