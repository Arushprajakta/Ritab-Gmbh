namespace RitabInspection.Core.Models;

/// <summary>
/// Optical specifications for KEYENCE LJ-S8000 sensor heads (catalog pp. 29-32).
/// </summary>
public sealed record HeadSpec(
    string Model,
    double StandoffMm,
    double FovXMm,
    double FovYMm,
    string ZRangeStr,
    int PitchUm,
    int RepeatZUm,
    int RepeatXyUm);

/// <summary>
/// Fallback workpiece envelope used when no Master CAD file is loaded.
/// </summary>
public sealed record PartPreset(
    string Key,
    string Label,
    double LengthMm,
    double WidthMm,
    double ThicknessMm,
    double PocketDepthMm,
    double FlatnessTolMm,
    double DimTolMm);

public static class HardwareCatalog
{
    public static readonly IReadOnlyDictionary<string, HeadSpec> HeadSpecs =
        new Dictionary<string, HeadSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["LJ-S640"] = new("LJ-S640", 1116.0, 640.0, 640.0, "+180/-250 mm", 200, 10, 25),
            ["LJ-S320"] = new("LJ-S320", 470.5, 295.0, 320.0, "+100/-120 mm", 100, 5, 10),
        };

    public static readonly IReadOnlyDictionary<string, PartPreset> PartPresets =
        new Dictionary<string, PartPreset>(StringComparer.OrdinalIgnoreCase)
        {
            ["large_plate"] = new("large_plate", "2000 × 1500 × 20 mm", 2000.0, 1500.0, 20.0, 4.50, 0.15, 0.10),
            ["medium_housing"] = new("medium_housing", "1200 × 800 × 25 mm", 1200.0, 800.0, 25.0, 6.00, 0.10, 0.08),
            ["small_bracket"] = new("small_bracket", "600 × 400 × 30 mm", 600.0, 400.0, 30.0, 8.00, 0.08, 0.05),
        };

    public static HeadSpec GetHeadSpec(string? model) =>
        !string.IsNullOrWhiteSpace(model) && HeadSpecs.TryGetValue(model.Trim(), out var spec)
            ? spec
            : HeadSpecs["LJ-S640"];

    public static PartPreset GetPartPreset(string? key) =>
        !string.IsNullOrWhiteSpace(key) && PartPresets.TryGetValue(key.Trim(), out var preset)
            ? preset
            : PartPresets["large_plate"];
}
