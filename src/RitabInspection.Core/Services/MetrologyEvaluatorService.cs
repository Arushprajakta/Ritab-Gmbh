using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

/// <summary>
/// Evaluates dimensional measurements against Master CAD nominals (or preset envelopes)
/// and generates deterministic synthetic frames for Simulation Mode.
/// </summary>
public sealed class MetrologyEvaluatorService
{
    public CadNominals GetReferenceNominals(CadReference? cad, string? presetKey = "large_plate")
    {
        if (cad?.Nominals is not null)
        {
            return cad.Nominals;
        }

        var preset = HardwareCatalog.GetPartPreset(presetKey);
        return new CadNominals(
            preset.LengthMm,
            preset.WidthMm,
            preset.ThicknessMm,
            preset.PocketDepthMm,
            preset.FlatnessTolMm,
            preset.DimTolMm);
    }

    public EvaluateResponse Evaluate(EvaluateRequest request)
    {
        var refNom = GetReferenceNominals(request.CadReference, request.PartPresetKey);
        var hasCad = request.CadReference is not null;
        var evaluated = new List<MeasurementItem>(request.Measurements.Count);
        var allPass = true;
        var maxAbsDev = 0.0;

        foreach (var item in request.Measurements)
        {
            var nominal = item.Nominal;
            var tolerance = item.Tolerance > 0 ? item.Tolerance : refNom.DimTolMm;

            if (hasCad)
            {
                if (item.Name.Contains("Length", StringComparison.OrdinalIgnoreCase)) nominal = refNom.LengthMm;
                else if (item.Name.Contains("Width", StringComparison.OrdinalIgnoreCase)) nominal = refNom.WidthMm;
                else if (item.Name.Contains("Thickness", StringComparison.OrdinalIgnoreCase)) nominal = refNom.ThicknessMm;
                else if (item.Name.Contains("Pocket", StringComparison.OrdinalIgnoreCase)) nominal = refNom.PocketDepthMm;
                else if (item.Name.Contains("Flatness", StringComparison.OrdinalIgnoreCase))
                {
                    nominal = 0.0;
                    tolerance = refNom.FlatnessTolMm;
                }
            }

            var dev = Math.Round(item.Measured - nominal, 4);
            var pass = item.Pass.HasValue && !hasCad
                ? item.Pass.Value
                : Math.Abs(dev) <= tolerance;

            if (!pass) allPass = false;
            var absDev = Math.Abs(dev);
            if (absDev > maxAbsDev) maxAbsDev = absDev;

            evaluated.Add(item with
            {
                Nominal = nominal,
                Tolerance = tolerance,
                Deviation = dev,
                Pass = pass
            });
        }

        var (manualCompleted, anyManualFail) = InspectManualChecklist(request.ManualChecklist);
        var verdict = ComputeVerdict(evaluated.Count > 0, allPass, manualCompleted, anyManualFail);

        return new EvaluateResponse(
            Measurements: evaluated,
            AllMetrologyPass: evaluated.Count > 0 && allPass,
            MaxAbsDeviationMm: Math.Round(maxAbsDev, 4),
            Verdict: verdict,
            ManualCompleted: manualCompleted,
            ManualTotal: 4);
    }

    public FramePayload BuildSimulatedFrame(
        SimulationRequest request,
        HardwareStatus? hardwareStatus = null,
        ArchivePaths? archivePaths = null,
        string source = "SIMULATION",
        double jitterScale = 0.0)
    {
        var refNom = GetReferenceNominals(request.CadReference, request.PartPresetKey);
        var isOutOfSpec = request.OutOfSpec;
        var rng = jitterScale > 0 ? Random.Shared : null;
        double Jitter(double amp) => rng is null ? 0.0 : (rng.NextDouble() * 2.0 - 1.0) * amp * jitterScale;

        var lenDev = (isOutOfSpec ? 0.34 : 0.02) + Jitter(0.015);
        var widDev = (isOutOfSpec ? -0.26 : -0.01) + Jitter(0.015);
        var thkDev = (isOutOfSpec ? 0.14 : 0.01) + Jitter(0.008);
        var pktDev = (isOutOfSpec ? -0.22 : 0.01) + Jitter(0.010);
        var flatVal = Math.Max(
            0.0,
            Math.Round((isOutOfSpec ? refNom.FlatnessTolMm + 0.16 : refNom.FlatnessTolMm * 0.35) + Jitter(0.012), 3));

        const int gw = 40;
        const int gh = 30;
        var heightGrid = new double[gw * gh];
        var lumGrid = new int[gw * gh];

        for (var r = 0; r < gh; r++)
        {
            for (var c = 0; c < gw; c++)
            {
                var nx = (double)c / (gw - 1) - 0.5;
                var ny = (double)r / (gh - 1) - 0.5;
                var warp = (isOutOfSpec ? 0.32 : 0.04) * Math.Cos(nx * Math.PI) * Math.Cos(ny * Math.PI);
                var z = refNom.ThicknessMm + warp + Jitter(0.02);
                var lum = 188;

                if (Math.Abs(nx) < 0.28 && Math.Abs(ny) < 0.26)
                {
                    z -= refNom.PocketDepthMm;
                    lum = 138;
                }

                if (Math.Sqrt(nx * nx + ny * ny) < 0.11)
                {
                    z = 0.0;
                    lum = 22;
                }

                var idx = r * gw + c;
                heightGrid[idx] = Math.Round(Math.Max(0.0, z), 3);
                lumGrid[idx] = Math.Clamp(lum + (int)Math.Round(Jitter(6.0)), 0, 255);
            }
        }

        var rawMeasurements = new List<MeasurementItem>
        {
            new("Outer Length (X)", refNom.LengthMm, Math.Round(refNom.LengthMm + lenDev, 3), refNom.DimTolMm),
            new("Outer Width (Y)", refNom.WidthMm, Math.Round(refNom.WidthMm + widDev, 3), refNom.DimTolMm),
            new("Plate Thickness (Z)", refNom.ThicknessMm, Math.Round(refNom.ThicknessMm + thkDev, 3), 0.05),
            new("Pocket Step Depth", refNom.PocketDepthMm, Math.Round(refNom.PocketDepthMm + pktDev, 3), 0.08),
            new("Datum Flatness", 0.0, flatVal, refNom.FlatnessTolMm),
        };

        var evaluated = Evaluate(new EvaluateRequest(rawMeasurements, request.CadReference, request.PartPresetKey));

        return new FramePayload
        {
            HeadModel = HardwareCatalog.GetHeadSpec(request.HeadModel).Model,
            ScanId = string.IsNullOrWhiteSpace(request.ScanId) ? "RTB-2026-001" : request.ScanId.Trim(),
            FaceId = request.FaceId <= 0 ? 1 : request.FaceId,
            TaktSeconds = 0.30,
            Source = source,
            GridPreviewWidth = gw,
            GridPreviewHeight = gh,
            DownsampledHeightGrid = heightGrid,
            DownsampledLuminanceGrid = lumGrid,
            Measurements = evaluated.Measurements,
            Hardware = hardwareStatus,
            ArchivePaths = archivePaths,
            TimestampUtc = DateTimeOffset.UtcNow
        };
    }

    public static string ComputeVerdict(bool metrologyEvaluated, bool allMetrologyPass, int manualCompleted, bool anyManualFail)
    {
        if (!metrologyEvaluated) return "PENDING ACTUAL DATA";
        if (!allMetrologyPass || anyManualFail) return "FAIL — REJECT";
        if (manualCompleted < 4) return "PENDING MANUAL";
        return "PASS — RELEASE";
    }

    private static (int Completed, bool AnyFail) InspectManualChecklist(ManualChecklist? checklist)
    {
        if (checklist is null) return (0, false);
        string?[] values = [checklist.H7Bores, checklist.Threads, checklist.Deburr, checklist.Surface];
        var completed = values.Count(v => !string.IsNullOrWhiteSpace(v));
        var anyFail = values.Any(v => string.Equals(v, "NOGO", StringComparison.OrdinalIgnoreCase));
        return (completed, anyFail);
    }
}
