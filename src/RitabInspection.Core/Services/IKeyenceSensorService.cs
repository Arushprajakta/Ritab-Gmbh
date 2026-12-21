using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

public interface IKeyenceSensorService
{
    string ModeName { get; }
    bool IsConnected { get; }
    string HeadModel { get; }
    string IpAddress { get; }
    int Port { get; }
    HardwareStatus Status { get; }
    FramePayload? LatestFrame { get; }

    Task<HardwareStatus> ConnectAsync(ConnectRequest request, CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
    Task<FramePayload> TriggerAndAcquireAsync(TriggerRequest request, CancellationToken cancellationToken = default);
}
