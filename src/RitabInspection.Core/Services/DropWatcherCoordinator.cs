using RitabInspection.Core.Contracts;
using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

/// <summary>
/// Manages the background universal File-Drop watcher lifecycle so both Web and Desktop hosts
/// can start/stop watching any camera's export folder (.ply, .csv, .stl, .obj) and push frames live.
/// </summary>
public sealed class DropWatcherCoordinator : IAsyncDisposable
{
    private readonly PointCloudInspectionEngine _engine;
    private readonly MultiJobCadManager _cadManager;
    private readonly object _gate = new();

    private FileDropCameraSource? _source;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private string _watchFolder;
    private LengthUnit _inputUnit;
    private int _ingestedCount;
    private FramePayload? _latestDropFrame;

    public event Func<FramePayload, Task>? FrameIngested;

    public DropWatcherCoordinator(
        PointCloudInspectionEngine engine,
        MultiJobCadManager cadManager,
        string? defaultFolder = null,
        LengthUnit defaultUnit = LengthUnit.Millimeters)
    {
        _engine = engine;
        _cadManager = cadManager;
        _watchFolder = string.IsNullOrWhiteSpace(defaultFolder) ? @"C:\RiTAB\DropIn" : defaultFolder.Trim();
        _inputUnit = defaultUnit;
    }

    public bool IsRunning { get { lock (_gate) return _cts is not null && !_cts.IsCancellationRequested; } }
    public string WatchFolder { get { lock (_gate) return _watchFolder; } }
    public LengthUnit InputUnit { get { lock (_gate) return _inputUnit; } }
    public int IngestedCount { get { lock (_gate) return _ingestedCount; } }
    public FramePayload? LatestDropFrame { get { lock (_gate) return _latestDropFrame; } }

    public async Task StartAsync(string? folder = null, LengthUnit? unit = null, string headModel = "LJ-S640")
    {
        await StopAsync();

        FileDropCameraSource source;
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(folder)) _watchFolder = folder.Trim();
            if (unit.HasValue) _inputUnit = unit.Value;
            _cts = new CancellationTokenSource();
            cts = _cts;
            _source = new FileDropCameraSource(_watchFolder, inputUnit: _inputUnit);
            source = _source;
        }

        source.StartWatching(includeExisting: false);

        _loopTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var scan in source.StreamFramesAsync(cts.Token))
                {
                    var activeCad = _cadManager.ActiveModel;
                    var frame = _engine.AnalyzeScanFrame(scan, headModel, faceId: 1);
                    if (activeCad is not null && !string.IsNullOrWhiteSpace(frame.JobId) &&
                        !MultiJobCadManager.ValidateJobMatch(activeCad.JobId, frame.JobId))
                    {
                        continue;
                    }

                    lock (_gate)
                    {
                        _latestDropFrame = frame;
                        _ingestedCount++;
                    }

                    if (FrameIngested is { } handler)
                    {
                        await handler(frame);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }, cts.Token);
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        FileDropCameraSource? source;
        Task? loopTask;

        lock (_gate)
        {
            cts = _cts;
            source = _source;
            loopTask = _loopTask;
            _cts = null;
            _source = null;
            _loopTask = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync();
            cts.Dispose();
        }
        if (source is not null)
        {
            source.StopWatching();
            await source.DisposeAsync();
        }
        if (loopTask is not null)
        {
            try { await loopTask; } catch { }
        }
    }

    public object GetStatus() => new
    {
        running = IsRunning,
        watchFolder = WatchFolder,
        inputUnit = UnitConverter.ShortLabel(InputUnit),
        ingestedCount = IngestedCount,
        supportedExtensions = new[] { ".ply", ".xyz", ".asc", ".pts", ".csv", ".stl", ".obj", ".3mf", ".off", ".tif", ".tiff" }
    };

    public async ValueTask DisposeAsync() => await StopAsync();
}
