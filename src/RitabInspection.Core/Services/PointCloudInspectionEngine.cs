using RitabInspection.Core.Contracts;
using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

/// <summary>
/// Pure C# 3D point-cloud inspection engine:
/// - Computes normalized millimeter bounding extents (X/Y/Z)
/// - Projects arbitrary 3D point clouds into a 40x30 Z-height preview grid + luminance proxy
/// - Detects dominant Z step levels (useful for step calibration blocks & pockets)
/// - Evaluates measurements against Master CAD nominals & tolerances
/// </summary>
public sealed class PointCloudInspectionEngine
{
    private readonly MetrologyEvaluatorService _evaluator;

    public PointCloudInspectionEngine(MetrologyEvaluatorService evaluator)
    {
        _evaluator = evaluator;
    }

    public FramePayload AnalyzeScanFrame(
        ScanFrame3D frame,
        string headModel = "LJ-S640",
        int faceId = 1,
        CadReference? cadReference = null,
        string? partPresetKey = "large_plate")
    {
        var points = frame.Points;
        if (points.Count == 0)
            throw new InvalidDataException($"Scan frame '{frame.FrameId}' contains no valid 3D points.");

        var bbox = MeshAndPointCloudParser.ComputeBoundingBox(points)
            ?? throw new InvalidDataException($"Scan frame '{frame.FrameId}' contains only non-finite coordinates.");

        const int gw = 40;
        const int gh = 30;
        var heightGrid = new double[gw * gh];
        var lumGrid = new int[gw * gh];
        var hitCount = new int[gw * gh];

        var spanX = Math.Max(1e-3, bbox.MaxX - bbox.MinX);
        var spanY = Math.Max(1e-3, bbox.MaxY - bbox.MinY);
        var spanZ = Math.Max(1e-3, bbox.MaxZ - bbox.MinZ);

        foreach (var p in points)
        {
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) continue;
            var gx = Math.Clamp((int)(((p.X - bbox.MinX) / spanX) * (gw - 1)), 0, gw - 1);
            var gy = Math.Clamp((int)(((p.Y - bbox.MinY) / spanY) * (gh - 1)), 0, gh - 1);
            var idx = gy * gw + gx;
            var relZ = p.Z - bbox.MinZ;
            if (hitCount[idx] == 0 || relZ > heightGrid[idx])
            {
                heightGrid[idx] = Math.Round(relZ, 3);
            }
            hitCount[idx]++;
        }

        for (var i = 0; i < heightGrid.Length; i++)
        {
            if (hitCount[i] == 0)
            {
                heightGrid[i] = 0.0;
                lumGrid[i] = 18;
            }
            else
            {
                var norm = Math.Clamp(heightGrid[i] / spanZ, 0.0, 1.0);
                lumGrid[i] = (int)Math.Round(65 + norm * 170);
            }
        }

        var stepLevels = DetectStepLevels(points, bbox.MinZ, bbox.MaxZ);
        var refNom = _evaluator.GetReferenceNominals(cadReference, partPresetKey);

        var rawMeasurements = new List<MeasurementItem>
        {
            new("Outer Length (X)", refNom.LengthMm, bbox.LengthMm, refNom.DimTolMm),
            new("Outer Width (Y)", refNom.WidthMm, bbox.WidthMm, refNom.DimTolMm),
            new("Plate Thickness (Z)", refNom.ThicknessMm, bbox.ThicknessMm, 0.05),
        };

        if (stepLevels.Count >= 2)
        {
            var topStepDelta = stepLevels[^1].DeltaFromBaseMm - stepLevels[^2].DeltaFromBaseMm;
            rawMeasurements.Add(new MeasurementItem(
                "Pocket / Step ΔZ", refNom.PocketDepthMm, Math.Round(topStepDelta, 3), 0.10));
        }

        // Rough Z-flatness estimate across occupied top-band cells
        var topBandMin = bbox.ThicknessMm * 0.85;
        var topValues = heightGrid.Where((z, i) => hitCount[i] > 0 && z >= topBandMin).ToList();
        var flatnessSpan = topValues.Count >= 2
            ? Math.Round(topValues.Max() - topValues.Min(), 3)
            : 0.0;
        rawMeasurements.Add(new MeasurementItem("Datum Flatness", 0.0, flatnessSpan, refNom.FlatnessTolMm));

        var evaluated = _evaluator.Evaluate(new EvaluateRequest(rawMeasurements, cadReference, partPresetKey));

        return new FramePayload
        {
            HeadModel = string.IsNullOrWhiteSpace(headModel) ? "LJ-S640" : headModel,
            ScanId = frame.FrameId,
            FaceId = faceId <= 0 ? 1 : faceId,
            TaktSeconds = 0.0,
            Source = $"{frame.Device.Vendor.ToUpperInvariant()}_{frame.SourceFormat?.TrimStart('.').ToUpperInvariant() ?? "3D"}",
            GridPreviewWidth = gw,
            GridPreviewHeight = gh,
            DownsampledHeightGrid = heightGrid,
            DownsampledLuminanceGrid = lumGrid,
            Measurements = evaluated.Measurements,
            Device = frame.Device,
            JobId = frame.JobId ?? cadReference?.JobId,
            Unit = UnitConverter.ShortLabel(frame.Unit),
            PointCount = points.Count,
            StepLevels = stepLevels,
            TimestampUtc = frame.CapturedAtUtc
        };
    }

    public static IReadOnlyList<StepLevelInfo> DetectStepLevels(
        IReadOnlyList<PointXYZ> points,
        double minZ,
        double maxZ,
        int bins = 64,
        int maxLevels = 6)
    {
        var span = maxZ - minZ;
        if (points.Count < 8 || span < 0.05) return [];

        var hist = new int[bins];
        var sumZ = new double[bins];

        foreach (var p in points)
        {
            if (!float.IsFinite(p.Z)) continue;
            var b = Math.Clamp((int)(((p.Z - minZ) / span) * (bins - 1)), 0, bins - 1);
            hist[b]++;
            sumZ[b] += p.Z;
        }

        var minCount = Math.Max(2, (int)(points.Count * 0.025));
        var peaks = new List<(int Bin, int Count, double MeanZ)>();

        for (var i = 0; i < bins; i++)
        {
            if (hist[i] < minCount) continue;
            var left = i > 0 ? hist[i - 1] : 0;
            var right = i + 1 < bins ? hist[i + 1] : 0;
            if (hist[i] >= left && hist[i] >= right)
            {
                peaks.Add((i, hist[i], sumZ[i] / hist[i]));
            }
        }

        var selected = peaks
            .OrderByDescending(p => p.Count)
            .Take(maxLevels)
            .OrderBy(p => p.MeanZ)
            .ToList();

        var levels = new List<StepLevelInfo>(selected.Count);
        for (var i = 0; i < selected.Count; i++)
        {
            var pk = selected[i];
            levels.Add(new StepLevelInfo(
                LevelIndex: i,
                HeightMm: Math.Round(pk.MeanZ, 3),
                DeltaFromBaseMm: Math.Round(pk.MeanZ - minZ, 3),
                PointSharePct: Math.Round((pk.Count * 100.0) / points.Count, 1)));
        }
        return levels;
    }
}
