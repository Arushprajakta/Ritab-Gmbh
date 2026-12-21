using System.Net;
using RitabInspection.Core.Models;
using RitabInspection.Core.Services;

namespace RitabInspection.Core.Hardware;

/// <summary>
/// Direct Head-to-PC 1000BASE-T LAN driver wrapper for KEYENCE LJ-S320 / LJ-S640 via LJS8_IF.dll.
/// Gracefully reports missing native SDK DLLs or unimplemented buffer conversion instead of crashing the host.
/// </summary>
public sealed class KeyenceLjSDirectLanService : IKeyenceSensorService, IDisposable
{
    private const int DefaultDeviceId = 0;

    private readonly object _gate = new();
    private readonly ReportArchiveService _archive;

    private bool _sdkInitialized;
    private bool _connected;
    private string _headModel = "LJ-S640";
    private string _ipAddress = "192.168.0.10";
    private int _port = 24691;
    private string _lastErrorCode = "0x0000";
    private string? _lastMessage;
    public FramePayload? LatestFrame => null;

    public KeyenceLjSDirectLanService(ReportArchiveService archive)
    {
        _archive = archive;
    }

    public string ModeName => "DirectLan";

    public bool IsConnected { get { lock (_gate) return _connected; } }
    public string HeadModel { get { lock (_gate) return _headModel; } }
    public string IpAddress { get { lock (_gate) return _ipAddress; } }
    public int Port { get { lock (_gate) return _port; } }

    public HardwareStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new HardwareStatus(
                    Connected: _connected,
                    Ready: _connected && _lastErrorCode == "0x0000",
                    ExposureBusy: false,
                    ErrorCode: _lastErrorCode,
                    Message: _lastMessage);
            }
        }
    }

    public Task<HardwareStatus> ConnectAsync(ConnectRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!IPAddress.TryParse(request.IpAddress, out var parsedIp) ||
            parsedIp.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            throw new ArgumentException($"Invalid IPv4 sensor address: '{request.IpAddress}'.");
        }

        if (request.Port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(request.Port), "Port must be between 1 and 65535.");
        }

        var spec = HardwareCatalog.GetHeadSpec(request.HeadModel);

        lock (_gate)
        {
            _headModel = spec.Model;
            _ipAddress = parsedIp.ToString();
            _port = request.Port;

            try
            {
                if (!_sdkInitialized)
                {
                    var initRc = KeyenceLjsNativeMethods.LJS8IF_Initialize();
                    if (initRc != KeyenceLjsNativeMethods.RcOk)
                    {
                        _connected = false;
                        _lastErrorCode = $"0x{initRc:X4}";
                        _lastMessage = $"LJS8IF_Initialize failed with code {_lastErrorCode}.";
                        throw new InvalidOperationException(_lastMessage);
                    }
                    _sdkInitialized = true;
                }

                var cfg = new KeyenceLjsNativeMethods.EthernetConfig
                {
                    IpAddress = parsedIp.GetAddressBytes(),
                    CommandPort = (ushort)request.Port,
                    Reserved = [0, 0]
                };

                var openRc = KeyenceLjsNativeMethods.LJS8IF_EthernetOpen(DefaultDeviceId, ref cfg);
                if (openRc != KeyenceLjsNativeMethods.RcOk)
                {
                    _connected = false;
                    _lastErrorCode = $"0x{openRc:X4}";
                    _lastMessage = $"LJS8IF_EthernetOpen failed for {_ipAddress}:{_port} ({_lastErrorCode}).";
                    throw new InvalidOperationException(_lastMessage);
                }

                _connected = true;
                _lastErrorCode = "0x0000";
                _lastMessage = $"Direct LAN connected to {_headModel} at {_ipAddress}:{_port}.";
            }
            catch (DllNotFoundException ex)
            {
                _connected = false;
                _lastErrorCode = "0xDLL0";
                _lastMessage = $"KEYENCE native library '{KeyenceLjsNativeMethods.DllName}' not found. Copy the x64 SDK DLLs next to the executable or switch Sensor Mode to 'Simulated'.";
                throw new InvalidOperationException(_lastMessage, ex);
            }
            catch (BadImageFormatException ex)
            {
                _connected = false;
                _lastErrorCode = "0xARCH";
                _lastMessage = $"Architecture mismatch loading '{KeyenceLjsNativeMethods.DllName}'. Ensure x64 KEYENCE SDK DLLs are used.";
                throw new InvalidOperationException(_lastMessage, ex);
            }
        }

        return Task.FromResult(Status);
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_connected)
            {
                try
                {
                    KeyenceLjsNativeMethods.LJS8IF_CommunicationClose(DefaultDeviceId);
                }
                catch (DllNotFoundException)
                {
                    // Ignore when native DLL is absent during shutdown
                }
            }
            _connected = false;
            _lastMessage = "Direct LAN disconnected.";
        }

        return Task.CompletedTask;
    }

    public Task<FramePayload> TriggerAndAcquireAsync(TriggerRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_connected)
            {
                throw new InvalidOperationException("KEYENCE sensor head is not connected. Call /api/ljs/connect first.");
            }

            try
            {
                var triggerRc = KeyenceLjsNativeMethods.LJS8IF_Trigger(DefaultDeviceId);
                if (triggerRc != KeyenceLjsNativeMethods.RcOk)
                {
                    _lastErrorCode = $"0x{triggerRc:X4}";
                    _lastMessage = $"LJS8IF_Trigger failed with code {_lastErrorCode}.";
                    throw new InvalidOperationException(_lastMessage);
                }

                // Hook point: read 3200x3200 height + CMOS luminance buffers via LJS8IF_GetBatchSimpleArray
                // (or LjDevMeasure), write Face_<id>.tif / Face_<id>_luminance.tif using ArchivePaths below,
                // downsample to 40x30 preview grids, and populate Measurements.
                _ = _archive.BuildArchivePaths(request.ScanId, request.FaceId);
                throw new NotImplementedException(
                    "LJS8IF_Trigger succeeded, but 3200x3200 height/luminance buffer readout & TIFF export " +
                    "must be wired to your licensed KEYENCE LJ-S8000 SDK (LjDevCommunication / LjDevMeasure) version.");
            }
            catch (DllNotFoundException ex)
            {
                _connected = false;
                _lastErrorCode = "0xDLL0";
                _lastMessage = $"KEYENCE native library '{KeyenceLjsNativeMethods.DllName}' not found.";
                throw new InvalidOperationException(_lastMessage, ex);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_connected)
            {
                try { KeyenceLjsNativeMethods.LJS8IF_CommunicationClose(DefaultDeviceId); }
                catch (DllNotFoundException) { }
                _connected = false;
            }

            if (_sdkInitialized)
            {
                try { KeyenceLjsNativeMethods.LJS8IF_Finalize(); }
                catch (DllNotFoundException) { }
                _sdkInitialized = false;
            }
        }
    }
}
