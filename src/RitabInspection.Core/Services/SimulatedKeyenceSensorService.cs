using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

/// <summary>
/// Software mock sensor implementation for development and bench testing without physical KEYENCE hardware.
/// </summary>
public sealed class SimulatedKeyenceSensorService : IKeyenceSensorService
{
    private readonly MetrologyEvaluatorService _evaluator;
    private readonly ReportArchiveService _archive;
    private readonly object _gate = new();
    private int _shotCounter;

    private bool _connected;
    private string _headModel = "LJ-S640";
    private string _ipAddress = "192.168.0.10";
    private int _port = 24691;
    private FramePayload? _latestFrame;

    public SimulatedKeyenceSensorService(MetrologyEvaluatorService evaluator, ReportArchiveService archive)
    {
        _evaluator = evaluator;
        _archive = archive;
    }

    public string ModeName => "Simulated";

    public bool IsConnected { get { lock (_gate) return _connected; } }
    public string HeadModel { get { lock (_gate) return _headModel; } }
    public string IpAddress { get { lock (_gate) return _ipAddress; } }
    public int Port { get { lock (_gate) return _port; } }
    public FramePayload? LatestFrame { get { lock (_gate) return _latestFrame; } }

    public HardwareStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new HardwareStatus(
                    Connected: _connected,
                    Ready: _connected,
                    ExposureBusy: false,
                    ErrorCode: "0x0000",
                    Message: _connected
                        ? $"Simulated {_headModel} ready ({_ipAddress}:{_port})"
                        : "Simulated sensor offline");
            }
        }
    }

    public Task<HardwareStatus> ConnectAsync(ConnectRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var spec = HardwareCatalog.GetHeadSpec(request.HeadModel);

        lock (_gate)
        {
            _headModel = spec.Model;
            _ipAddress = string.IsNullOrWhiteSpace(request.IpAddress) ? "192.168.0.10" : request.IpAddress.Trim();
            _port = request.Port is >= 1 and <= 65535 ? request.Port : 24691;
            _connected = true;
        }

        return Task.FromResult(Status);
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _connected = false;
        }

        return Task.CompletedTask;
    }

    public async Task<FramePayload> TriggerAndAcquireAsync(TriggerRequest request, CancellationToken cancellationToken = default)
    {
        string headModel;
        string ip;
        int port;
        int shot;

        lock (_gate)
        {
            if (!_connected)
            {
                throw new InvalidOperationException("Simulated sensor is not connected. Call /api/ljs/connect first.");
            }

            _headModel = HardwareCatalog.GetHeadSpec(request.HeadModel).Model;
            headModel = _headModel;
            ip = _ipAddress;
            port = _port;
            shot = Interlocked.Increment(ref _shotCounter);
        }

        // Brief realistic simulated exposure delay
        await Task.Delay(80, cancellationToken);

        var outOfSpec = shot % 5 == 0;
        var archivePaths = _archive.BuildArchivePaths(request.ScanId, request.FaceId);
        var readyStatus = new HardwareStatus(
            Connected: true,
            Ready: true,
            ExposureBusy: false,
            ErrorCode: "0x0000",
            Message: $"Simulated frame #{shot} ({ip}:{port})");

        var frame = _evaluator.BuildSimulatedFrame(
            new SimulationRequest(
                HeadModel: headModel,
                ScanId: request.ScanId,
                FaceId: request.FaceId,
                PartPresetKey: request.PartPresetKey,
                CadReference: request.CadReference,
                OutOfSpec: outOfSpec),
            hardwareStatus: readyStatus,
            archivePaths: archivePaths,
            source: outOfSpec ? "SIM_LAN_TRIGGER_OOS" : "SIM_LAN_TRIGGER",
            jitterScale: 1.0);

        lock (_gate)
        {
            _latestFrame = frame;
        }

        return frame;
    }
}
