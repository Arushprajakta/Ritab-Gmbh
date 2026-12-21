using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using RitabInspection.Core.Contracts;

namespace RitabInspection.Core.Services;

/// <summary>
/// Tier 4 vendor-agnostic camera adapter: watches a drop folder for .ply, .csv, .stl, .obj
/// (and recognizes .tif/.tiff for future LibTiff.Net decoding).
/// Ignores in-flight .tmp writes and waits until files are unlocked and non-empty.
/// Works with ANY camera brand (Orbbec, KEYENCE, Basler, Cognex, LMI Gocator, SICK, RealSense, etc.).
/// </summary>
public sealed class FileDropCameraSource : ICameraSource
{
    private readonly string _watchDirectory;
    private readonly DeviceIdentity _device;
    private readonly LengthUnit _inputUnit;
    private FileSystemWatcher? _watcher;
    private readonly Channel<string> _queue = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = false });
    private readonly ConcurrentDictionary<string, byte> _seen = new(StringComparer.OrdinalIgnoreCase);

    public string WatchDirectory => _watchDirectory;
    public LengthUnit InputUnit => _inputUnit;
    public string SourceName => $"FileDrop:{_watchDirectory}";
    public bool IsWatching => _watcher?.EnableRaisingEvents == true;

    public FileDropCameraSource(
        string watchDirectory,
        DeviceIdentity? device = null,
        LengthUnit inputUnit = LengthUnit.Millimeters)
    {
        _watchDirectory = string.IsNullOrWhiteSpace(watchDirectory) ? @"C:\RiTAB\DropIn" : watchDirectory.Trim();
        _device = device ?? new DeviceIdentity(
            SourceId: "FILE_DROP",
            HardwareSerialOrMac: Environment.MachineName,
            Vendor: "UNIVERSAL",
            Model: "FileDropWatcher");
        _inputUnit = inputUnit;
    }

    public void StartWatching(bool includeExisting = false)
    {
        Directory.CreateDirectory(_watchDirectory);

        if (includeExisting)
        {
            foreach (var existing in Directory.EnumerateFiles(_watchDirectory))
            {
                if (IsSupportedExtension(Path.GetExtension(existing)))
                {
                    _queue.Writer.TryWrite(existing);
                }
            }
        }

        if (_watcher is null)
        {
            _watcher = new FileSystemWatcher(_watchDirectory)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
                EnableRaisingEvents = false
            };
            _watcher.Created += OnFileReady;
            _watcher.Renamed += OnFileReady;
        }

        _watcher.EnableRaisingEvents = true;
    }

    public void StopWatching()
    {
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
        }
    }

    private void OnFileReady(object sender, FileSystemEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.FullPath)) return;
        var ext = Path.GetExtension(e.FullPath);
        if (ext.Equals(".tmp", StringComparison.OrdinalIgnoreCase)) return;
        if (!IsSupportedExtension(ext)) return;
        _queue.Writer.TryWrite(e.FullPath);
    }

    public async IAsyncEnumerable<ScanFrame3D> StreamFramesAsync(
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        StartWatching(includeExisting: false);

        await foreach (var path in _queue.Reader.ReadAllAsync(ct))
        {
            if (!_seen.TryAdd(path, 0)) continue;
            if (!await WaitForUnlockedFileAsync(path, ct)) continue;

            ScanFrame3D? frame = null;
            try
            {
                frame = await ParseFileAsync(path, _inputUnit, _device, ct);
            }
            catch
            {
                // Ignore malformed/unsupported drop file so watcher stays alive
            }

            if (frame is not null)
            {
                yield return frame;
            }
        }
    }

    public static async Task<ScanFrame3D?> ParseFileAsync(
        string path,
        LengthUnit declaredUnit,
        DeviceIdentity device,
        CancellationToken ct = default)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var frameId = Path.GetFileNameWithoutExtension(path);
        var bytes = await File.ReadAllBytesAsync(path, ct);

        return ext switch
        {
            ".ply" => BuildFrame(frameId, ext, device, MeshAndPointCloudParser.ParsePly(bytes, declaredUnit)),
            ".xyz" or ".asc" or ".pts" => BuildFrame(frameId, ext, device, MeshAndPointCloudParser.ParseXyzText(
                System.Text.Encoding.UTF8.GetString(bytes), declaredUnit)),
            ".csv" => BuildFrame(frameId, ext, device, MeshAndPointCloudParser.ParseCsvAuto(
                System.Text.Encoding.UTF8.GetString(bytes), declaredUnit)),
            ".stl" => BuildFrameFromMesh(frameId, ext, device, MeshAndPointCloudParser.ParseStl(bytes, declaredUnit)),
            ".obj" => BuildFrameFromMesh(frameId, ext, device, MeshAndPointCloudParser.ParseObj(
                System.Text.Encoding.UTF8.GetString(bytes), declaredUnit)),
            ".3mf" => BuildFrameFromMesh(frameId, ext, device, MeshAndPointCloudParser.Parse3mf(bytes, declaredUnit)),
            ".off" => BuildFrameFromMesh(frameId, ext, device, MeshAndPointCloudParser.ParseOff(
                System.Text.Encoding.UTF8.GetString(bytes), declaredUnit)),
            ".tif" or ".tiff" => null, // Requires BitMiracle.LibTiff.NET decoder for 16/32-bit depth TIFF
            _ => null
        };
    }

    public static bool IsSupportedExtension(string ext) =>
        ext.Equals(".ply", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".xyz", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".asc", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".pts", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".csv", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".stl", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".obj", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".3mf", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".off", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".tif", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".tiff", StringComparison.OrdinalIgnoreCase);

    private static ScanFrame3D? BuildFrame(
        string frameId, string ext, DeviceIdentity device, MeshAndPointCloudParser.ParsedPointCloud cloud) =>
        cloud.Points.Count == 0
            ? null
            : new ScanFrame3D(frameId, DateTimeOffset.UtcNow, device, LengthUnit.Millimeters,
                cloud.Points, cloud.GridWidth, cloud.GridHeight, cloud.FormatDetail);

    private static ScanFrame3D? BuildFrameFromMesh(
        string frameId, string ext, DeviceIdentity device, MeshAndPointCloudParser.ParsedMesh mesh) =>
        mesh.Vertices.Count == 0
            ? null
            : new ScanFrame3D(frameId, DateTimeOffset.UtcNow, device, LengthUnit.Millimeters,
                mesh.Vertices.Select(v => new PointXYZ(v.X, v.Y, v.Z)).ToList(),
                null, null, mesh.FormatDetail);

    private static async Task<bool> WaitForUnlockedFileAsync(string path, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 25; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return stream.Length > 0;
            }
            catch (IOException)
            {
                await Task.Delay(50, ct);
            }
        }
        return false;
    }

    public ValueTask DisposeAsync()
    {
        _watcher?.Dispose();
        _queue.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}
