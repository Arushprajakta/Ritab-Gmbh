using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RitabInspection.Core.Contracts;
using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

/// <summary>
/// Multi-job CAD registry and universal loader keyed by JobId + Revision + SHA-256 content hash.
/// Tier 1: Binary/ASCII .stl, .obj, .ply, .json (in-process, zero dependencies).
/// Tier 2: .scad -> headless OpenSCAD CLI -> cached binary/ASCII .stl.
/// Tier 3: .step/.stp/.iges/.igs/.brep -> optional FreeCADCmd.exe -> cached .stl,
///         with automatic ASCII CARTESIAN_POINT bounding-box fallback when FreeCAD is absent.
/// </summary>
public sealed class MultiJobCadManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _baseDir;
    private readonly string _cacheDir;
    private readonly string _manifestPath;
    private readonly string? _openScadPath;
    private readonly string? _freeCadCmdPath;
    private readonly CadParserService _legacyParser;
    private readonly SemaphoreSlim _convertLock = new(1, 1);
    private readonly ConcurrentDictionary<string, CadJobBinding> _bindings = new(StringComparer.OrdinalIgnoreCase);
    private ReferenceModel? _activeModel;

    public MultiJobCadManager(
        CadParserService legacyParser,
        string? baseDir = null,
        string? openScadPath = null,
        string? freeCadCmdPath = null)
    {
        _legacyParser = legacyParser;
        _baseDir = string.IsNullOrWhiteSpace(baseDir) ? @"C:\RiTAB\Inspection" : baseDir.Trim();
        _cacheDir = Path.Combine(_baseDir, "Cache");
        _manifestPath = Path.Combine(_baseDir, "job-cad-manifest.json");
        _openScadPath = DetectToolPath(openScadPath, [
            @"C:\Program Files\OpenSCAD\openscad.exe",
            @"C:\Program Files (x86)\OpenSCAD\openscad.exe"
        ], "openscad.exe");
        _freeCadCmdPath = DetectToolPath(freeCadCmdPath, [
            @"C:\Program Files\FreeCAD 1.0\bin\FreeCADCmd.exe",
            @"C:\Program Files\FreeCAD 0.21\bin\FreeCADCmd.exe",
            @"C:\Program Files\FreeCAD 0.20\bin\FreeCADCmd.exe"
        ], "FreeCADCmd.exe");

        TryEnsureDirectories();
        LoadManifest();
    }

    public string BaseDir => _baseDir;
    public string CacheDir => _cacheDir;
    public string? OpenScadPath => _openScadPath;
    public string? FreeCadCmdPath => _freeCadCmdPath;
    public bool OpenScadAvailable => !string.IsNullOrWhiteSpace(_openScadPath) && File.Exists(_openScadPath);
    public bool FreeCadAvailable => !string.IsNullOrWhiteSpace(_freeCadCmdPath) && File.Exists(_freeCadCmdPath);
    public ReferenceModel? ActiveModel => _activeModel;

    public IReadOnlyList<CadJobBinding> GetAllBindings() =>
        _bindings.Values.OrderByDescending(b => b.BoundAtUtc).ToList();

    public bool TryGetBinding(string jobId, string revision, out CadJobBinding? binding) =>
        _bindings.TryGetValue(MakeJobKey(jobId, revision), out binding);

    public static bool ValidateJobMatch(string? activeJobId, string? frameJobId)
    {
        if (string.IsNullOrWhiteSpace(activeJobId) || string.IsNullOrWhiteSpace(frameJobId)) return true;
        return string.Equals(activeJobId.Trim(), frameJobId.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Loads a CAD file uploaded as raw bytes (HTTP upload / drag-and-drop), binds it to JobId + Revision,
    /// deduplicates cached meshes by SHA-256, and returns a normalized millimeter CadReference.
    /// </summary>
    public async Task<CadReference> LoadFromBytesAsync(
        string fileName,
        byte[] contentBytes,
        string? jobId = null,
        string? revision = null,
        LengthUnit declaredUnit = LengthUnit.Millimeters,
        string? fallbackPresetKey = "large_plate",
        CancellationToken ct = default)
    {
        if (contentBytes.Length == 0)
            throw new InvalidDataException("CAD file is empty.");

        var safeFileName = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? "model.cad" : fileName);
        var ext = Path.GetExtension(safeFileName).ToLowerInvariant();
        var fmt = ext.TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(fmt)) fmt = "CAD";

        var sha256 = Convert.ToHexString(SHA256.HashData(contentBytes));
        var resolvedJobId = string.IsNullOrWhiteSpace(jobId) ? Path.GetFileNameWithoutExtension(safeFileName) : jobId.Trim();
        var resolvedRev = string.IsNullOrWhiteSpace(revision) ? "R0" : revision.Trim();

        var preset = HardwareCatalog.GetPartPreset(fallbackPresetKey);
        var nominals = new CadNominals(
            preset.LengthMm, preset.WidthMm, preset.ThicknessMm,
            preset.PocketDepthMm, preset.FlatnessTolMm, preset.DimTolMm);

        var extracted = false;
        var pointCount = 0;
        var triCount = 0;
        var converterUsed = "PRESET_FALLBACK";
        string? cachedStlPath = null;
        List<Vector3> vertices = [];
        List<TriangleFace> faces = [];

        TryEnsureDirectories();
        await _convertLock.WaitAsync(ct);
        try
        {
            if (ext == ".stl")
            {
                var mesh = MeshAndPointCloudParser.ParseStl(contentBytes, declaredUnit);
                vertices = mesh.Vertices;
                faces = mesh.Faces;
                triCount = faces.Count;
                pointCount = vertices.Count;
                converterUsed = mesh.FormatDetail;
                if (MeshAndPointCloudParser.ComputeBoundingBox(vertices) is { } bbox && bbox.LengthMm > 0)
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm,
                        WidthMm = bbox.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    extracted = true;
                }
            }
            else if (ext == ".obj")
            {
                var mesh = MeshAndPointCloudParser.ParseObj(Encoding.UTF8.GetString(contentBytes), declaredUnit);
                vertices = mesh.Vertices;
                faces = mesh.Faces;
                triCount = faces.Count;
                pointCount = vertices.Count;
                converterUsed = mesh.FormatDetail;
                if (MeshAndPointCloudParser.ComputeBoundingBox(vertices) is { } bbox && bbox.LengthMm > 0)
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm,
                        WidthMm = bbox.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    extracted = true;
                }
            }
            else if (ext == ".3mf")
            {
                var mesh = MeshAndPointCloudParser.Parse3mf(contentBytes, declaredUnit);
                vertices = mesh.Vertices;
                faces = mesh.Faces;
                triCount = faces.Count;
                pointCount = vertices.Count;
                converterUsed = mesh.FormatDetail;
                if (MeshAndPointCloudParser.ComputeBoundingBox(vertices) is { } bbox && bbox.LengthMm > 0)
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm,
                        WidthMm = bbox.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    extracted = true;
                }
            }
            else if (ext == ".off")
            {
                var mesh = MeshAndPointCloudParser.ParseOff(Encoding.UTF8.GetString(contentBytes), declaredUnit);
                vertices = mesh.Vertices;
                faces = mesh.Faces;
                triCount = faces.Count;
                pointCount = vertices.Count;
                converterUsed = mesh.FormatDetail;
                if (MeshAndPointCloudParser.ComputeBoundingBox(vertices) is { } bbox && bbox.LengthMm > 0)
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm,
                        WidthMm = bbox.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    extracted = true;
                }
            }
            else if (ext is ".xyz" or ".asc" or ".pts")
            {
                var cloud = MeshAndPointCloudParser.ParseXyzText(Encoding.UTF8.GetString(contentBytes), declaredUnit);
                vertices = cloud.Points.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList();
                pointCount = vertices.Count;
                converterUsed = cloud.FormatDetail;
                if (MeshAndPointCloudParser.ComputeBoundingBox(vertices) is { } bbox && bbox.LengthMm > 0)
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm,
                        WidthMm = bbox.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    extracted = true;
                }
            }
            else if (ext == ".dxf")
            {
                var bbox = MeshAndPointCloudParser.ParseDxfBoundingBox(Encoding.UTF8.GetString(contentBytes), declaredUnit);
                if (bbox is not null && (bbox.LengthMm > 0 || bbox.WidthMm > 0))
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm > 0 ? bbox.LengthMm : nominals.LengthMm,
                        WidthMm = bbox.WidthMm > 0 ? bbox.WidthMm : nominals.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    pointCount = bbox.PointCount;
                    extracted = true;
                    converterUsed = "DXF_ENTITIES";
                }
            }
            else if (ext is ".gltf" or ".glb")
            {
                var bbox = ext == ".glb"
                    ? MeshAndPointCloudParser.ParseGlbBoundingBox(contentBytes, declaredUnit)
                    : MeshAndPointCloudParser.ParseGltfBoundingBox(Encoding.UTF8.GetString(contentBytes), declaredUnit);
                if (bbox is not null && bbox.LengthMm > 0)
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm,
                        WidthMm = bbox.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    pointCount = bbox.PointCount;
                    extracted = true;
                    converterUsed = ext == ".glb" ? "GLB_BOUNDS" : "GLTF_BOUNDS";
                }
            }
            else if (ext == ".ply")
            {
                var cloud = MeshAndPointCloudParser.ParsePly(contentBytes, declaredUnit);
                vertices = cloud.Points.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList();
                pointCount = vertices.Count;
                converterUsed = cloud.FormatDetail;
                if (MeshAndPointCloudParser.ComputeBoundingBox(vertices) is { } bbox && bbox.LengthMm > 0)
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm,
                        WidthMm = bbox.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    extracted = true;
                }
            }
            else if (ext == ".scad")
            {
                if (!OpenScadAvailable)
                {
                    throw new InvalidOperationException(
                        "OpenSCAD (openscad.exe) not found. Install OpenSCAD or export the .scad file to .stl first.");
                }

                cachedStlPath = Path.Combine(_cacheDir, $"{sha256}.stl");
                var sourceCopy = Path.Combine(_cacheDir, $"{sha256}.scad");
                if (!File.Exists(cachedStlPath) || new FileInfo(cachedStlPath).Length == 0)
                {
                    await File.WriteAllBytesAsync(sourceCopy, contentBytes, ct);
                    var tmpStl = cachedStlPath + ".tmp";
                    await RunProcessAsync(_openScadPath!, $"-o \"{tmpStl}\" \"{sourceCopy}\"", ct);
                    if (!File.Exists(tmpStl) || new FileInfo(tmpStl).Length == 0)
                        throw new InvalidOperationException("OpenSCAD finished without producing an STL file.");
                    File.Move(tmpStl, cachedStlPath, overwrite: true);
                }

                var mesh = MeshAndPointCloudParser.ParseStlFile(cachedStlPath, declaredUnit);
                vertices = mesh.Vertices;
                faces = mesh.Faces;
                triCount = faces.Count;
                pointCount = vertices.Count;
                converterUsed = $"OPENSCAD_CLI -> {mesh.FormatDetail}";
                if (MeshAndPointCloudParser.ComputeBoundingBox(vertices) is { } bbox && bbox.LengthMm > 0)
                {
                    nominals = nominals with
                    {
                        LengthMm = bbox.LengthMm,
                        WidthMm = bbox.WidthMm,
                        ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                    };
                    extracted = true;
                }
            }
            else if (ext is ".step" or ".stp" or ".iges" or ".igs" or ".brep")
            {
                if (FreeCadAvailable)
                {
                    cachedStlPath = Path.Combine(_cacheDir, $"{sha256}.stl");
                    var sourceCopy = Path.Combine(_cacheDir, $"{sha256}{ext}");
                    if (!File.Exists(cachedStlPath) || new FileInfo(cachedStlPath).Length == 0)
                    {
                        await File.WriteAllBytesAsync(sourceCopy, contentBytes, ct);
                        var tmpStl = cachedStlPath + ".tmp";
                        var py = $"import Part, Mesh; s=Part.Shape(); s.read(r'{sourceCopy}'); Mesh.export([s], r'{tmpStl}')";
                        await RunProcessAsync(_freeCadCmdPath!, $"-c \"{py}\"", ct);
                        if (File.Exists(tmpStl) && new FileInfo(tmpStl).Length > 0)
                        {
                            File.Move(tmpStl, cachedStlPath, overwrite: true);
                        }
                    }

                    if (File.Exists(cachedStlPath) && new FileInfo(cachedStlPath).Length > 0)
                    {
                        var mesh = MeshAndPointCloudParser.ParseStlFile(cachedStlPath, declaredUnit);
                        vertices = mesh.Vertices;
                        faces = mesh.Faces;
                        triCount = faces.Count;
                        pointCount = vertices.Count;
                        converterUsed = $"FREECAD_CLI -> {mesh.FormatDetail}";
                        if (MeshAndPointCloudParser.ComputeBoundingBox(vertices) is { } bbox && bbox.LengthMm > 0)
                        {
                            nominals = nominals with
                            {
                                LengthMm = bbox.LengthMm,
                                WidthMm = bbox.WidthMm,
                                ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                            };
                            extracted = true;
                        }
                    }
                }

                if (!extracted)
                {
                    var text = Encoding.UTF8.GetString(contentBytes);
                    var legacy = _legacyParser.ParseCadContent(safeFileName, contentBytes.Length, text, fallbackPresetKey);
                    var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
                    nominals = legacy.Nominals with
                    {
                        LengthMm = Math.Round(legacy.Nominals.LengthMm * scale, 3),
                        WidthMm = Math.Round(legacy.Nominals.WidthMm * scale, 3),
                        ThicknessMm = Math.Round(legacy.Nominals.ThicknessMm * scale, 3)
                    };
                    extracted = legacy.ExtractedFromGeometry;
                    pointCount = legacy.PointCount;
                    converterUsed = extracted ? "STEP_ASCII_BBOX" : "PRESET_FALLBACK";
                }
            }
            else if (ext == ".json")
            {
                var legacy = _legacyParser.ParseCadContent(
                    safeFileName, contentBytes.Length, Encoding.UTF8.GetString(contentBytes), fallbackPresetKey);
                nominals = legacy.Nominals;
                extracted = legacy.ExtractedFromGeometry;
                converterUsed = "JSON_NOMINALS";
            }

            if (vertices.Count > 0)
            {
                _activeModel = new ReferenceModel(
                    resolvedJobId, resolvedRev, safeFileName, sha256,
                    cachedStlPath, LengthUnit.Millimeters, vertices, faces);
            }

            var binding = new CadJobBinding(
                JobId: resolvedJobId,
                Revision: resolvedRev,
                SourceFile: safeFileName,
                SourceFormat: fmt,
                Sha256: sha256,
                DeclaredUnit: declaredUnit,
                CachedStlPath: cachedStlPath,
                LengthMm: nominals.LengthMm,
                WidthMm: nominals.WidthMm,
                ThicknessMm: nominals.ThicknessMm,
                TriangleCount: triCount,
                VertexCount: pointCount,
                ConverterUsed: converterUsed,
                BoundAtUtc: DateTimeOffset.UtcNow);

            _bindings[MakeJobKey(resolvedJobId, resolvedRev)] = binding;
            await TrySaveManifestAsync(ct);

            return new CadReference(
                FileName: safeFileName,
                Format: fmt,
                FileSizeKb: (contentBytes.Length / 1024.0).ToString("F1", CultureInfo.InvariantCulture),
                ExtractedFromGeometry: extracted,
                PointCount: pointCount,
                Nominals: nominals,
                LoadedAtUtc: binding.BoundAtUtc,
                JobId: resolvedJobId,
                Revision: resolvedRev,
                Sha256: sha256,
                DeclaredUnit: UnitConverter.ShortLabel(declaredUnit),
                TriangleCount: triCount,
                ConverterUsed: converterUsed,
                CachedStlPath: cachedStlPath);
        }
        finally
        {
            _convertLock.Release();
        }
    }

    private static string MakeJobKey(string jobId, string revision) =>
        $"{jobId.Trim()}::{revision.Trim()}";

    private static string? DetectToolPath(string? configured, string[] defaults, string exeName)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        foreach (var path in defaults)
        {
            if (File.Exists(path)) return path;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), exeName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }

        return null;
    }

    private static async Task RunProcessAsync(string exe, string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to launch converter: {exe}");
        await proc.WaitForExitAsync(ct);

        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(ct);
            throw new InvalidOperationException($"Converter exited with code {proc.ExitCode}: {err.Trim()}");
        }
    }

    private void TryEnsureDirectories()
    {
        try
        {
            Directory.CreateDirectory(_baseDir);
            Directory.CreateDirectory(_cacheDir);
        }
        catch { }
    }

    private void LoadManifest()
    {
        try
        {
            if (!File.Exists(_manifestPath)) return;
            var json = File.ReadAllText(_manifestPath);
            var items = JsonSerializer.Deserialize<List<CadJobBinding>>(json, JsonOptions);
            if (items is null) return;
            foreach (var item in items)
            {
                _bindings[MakeJobKey(item.JobId, item.Revision)] = item;
            }
        }
        catch { }
    }

    private async Task TrySaveManifestAsync(CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(_baseDir);
            var tmp = _manifestPath + ".tmp";
            var json = JsonSerializer.Serialize(_bindings.Values.OrderBy(b => b.JobId).ThenBy(b => b.Revision), JsonOptions);
            await File.WriteAllTextAsync(tmp, json, ct);
            File.Move(tmp, _manifestPath, overwrite: true);
        }
        catch { }
    }
}
