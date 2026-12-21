using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

/// <summary>
/// Parses STEP/STP (ASCII CARTESIAN_POINT), ASCII STL (vertex), JSON nominals, and CSV Z-height matrices.
/// </summary>
public sealed partial class CadParserService
{
    [GeneratedRegex(@"CARTESIAN_POINT\s*\([^,]*,\s*\(\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex StepCartesianPointRegex();

    [GeneratedRegex(@"vertex\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)", RegexOptions.IgnoreCase)]
    private static partial Regex AsciiStlVertexRegex();

    public sealed record BoundingBox(double LengthMm, double WidthMm, double ThicknessMm, int PointCount);

    public CadReference ParseCadContent(string fileName, long fileSizeBytes, string text, string? fallbackPresetKey = "large_plate")
    {
        var ext = Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(ext)) ext = "CAD";

        var preset = HardwareCatalog.GetPartPreset(fallbackPresetKey);
        var nominals = new CadNominals(
            preset.LengthMm,
            preset.WidthMm,
            preset.ThicknessMm,
            preset.PocketDepthMm,
            preset.FlatnessTolMm,
            preset.DimTolMm);

        var extracted = false;
        var pointCount = 0;

        if (ext == "JSON")
        {
            if (TryParseJsonNominals(text, nominals, out var jsonNominals))
            {
                nominals = jsonNominals;
                extracted = true;
            }
        }
        else if (ext is "STEP" or "STP")
        {
            var bbox = ExtractBoundingBox(text, StepCartesianPointRegex(), minPoints: 2);
            if (bbox is not null && bbox.LengthMm > 0 && bbox.WidthMm > 0)
            {
                nominals = nominals with
                {
                    LengthMm = bbox.LengthMm,
                    WidthMm = bbox.WidthMm,
                    ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                };
                extracted = true;
                pointCount = bbox.PointCount;
            }
        }
        else if (ext == "STL")
        {
            var bbox = ExtractBoundingBox(text, AsciiStlVertexRegex(), minPoints: 3);
            if (bbox is not null && bbox.LengthMm > 0 && bbox.WidthMm > 0)
            {
                nominals = nominals with
                {
                    LengthMm = bbox.LengthMm,
                    WidthMm = bbox.WidthMm,
                    ThicknessMm = bbox.ThicknessMm > 0 ? bbox.ThicknessMm : nominals.ThicknessMm
                };
                extracted = true;
                pointCount = bbox.PointCount;
            }
        }

        return new CadReference(
            FileName: Path.GetFileName(fileName),
            Format: ext,
            FileSizeKb: (fileSizeBytes / 1024.0).ToString("F1", CultureInfo.InvariantCulture),
            ExtractedFromGeometry: extracted,
            PointCount: pointCount,
            Nominals: nominals,
            LoadedAtUtc: DateTimeOffset.UtcNow);
    }

    public BoundingBox? ExtractStepBoundingBox(string text) =>
        ExtractBoundingBox(text, StepCartesianPointRegex(), minPoints: 2);

    public BoundingBox? ExtractAsciiStlBoundingBox(string text) =>
        ExtractBoundingBox(text, AsciiStlVertexRegex(), minPoints: 3);

    public CsvGridResult? ParseCsvGrid(string csvText)
    {
        if (string.IsNullOrWhiteSpace(csvText)) return null;

        var rows = new List<double[]>();
        foreach (var rawLine in csvText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;

            var values = new List<double>();
            foreach (var token in line.Split(','))
            {
                if (double.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var num) &&
                    double.IsFinite(num))
                {
                    values.Add(num);
                }
            }
            if (values.Count > 0) rows.Add([.. values]);
        }

        if (rows.Count == 0) return null;

        var height = rows.Count;
        var width = rows[0].Length;
        var grid = new double[width * height];
        var minVal = double.PositiveInfinity;
        var maxVal = double.NegativeInfinity;

        for (var r = 0; r < height; r++)
        {
            var row = rows[r];
            for (var c = 0; c < width; c++)
            {
                var val = c < row.Length ? row[c] : 0.0;
                grid[r * width + c] = val;
                if (val < minVal) minVal = val;
                if (val > maxVal) maxVal = val;
            }
        }

        return new CsvGridResult(
            GridPreviewWidth: width,
            GridPreviewHeight: height,
            DownsampledHeightGrid: grid,
            MaxValue: maxVal,
            MinValue: minVal);
    }

    private static BoundingBox? ExtractBoundingBox(string text, Regex regex, int minPoints)
    {
        var minX = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var minY = double.PositiveInfinity;
        var maxY = double.NegativeInfinity;
        var minZ = double.PositiveInfinity;
        var maxZ = double.NegativeInfinity;
        var count = 0;

        foreach (Match match in regex.Matches(text))
        {
            if (double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                double.TryParse(match.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var z) &&
                double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z))
            {
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
                count++;
            }
        }

        if (count < minPoints) return null;

        return new BoundingBox(
            LengthMm: Math.Round(maxX - minX, 3),
            WidthMm: Math.Round(maxY - minY, 3),
            ThicknessMm: Math.Round(maxZ - minZ, 3),
            PointCount: count);
    }

    private static bool TryParseJsonNominals(string jsonText, CadNominals baseNominals, out CadNominals result)
    {
        result = baseNominals;
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            if (root.TryGetProperty("nominals", out var nomElem) && nomElem.ValueKind == JsonValueKind.Object)
            {
                result = new CadNominals(
                    LengthMm: GetDouble(nomElem, "lengthMm", baseNominals.LengthMm),
                    WidthMm: GetDouble(nomElem, "widthMm", baseNominals.WidthMm),
                    ThicknessMm: GetDouble(nomElem, "thicknessMm", baseNominals.ThicknessMm),
                    PocketDepthMm: GetDouble(nomElem, "pocketDepthMm", baseNominals.PocketDepthMm),
                    FlatnessTolMm: GetDouble(nomElem, "flatnessTolMm", baseNominals.FlatnessTolMm),
                    DimTolMm: GetDouble(nomElem, "dimTolMm", baseNominals.DimTolMm));
                return true;
            }

            if (root.TryGetProperty("measurements", out var measElem) && measElem.ValueKind == JsonValueKind.Array)
            {
                var length = baseNominals.LengthMm;
                var width = baseNominals.WidthMm;
                var thickness = baseNominals.ThicknessMm;
                var pocket = baseNominals.PocketDepthMm;
                var found = false;

                foreach (var item in measElem.EnumerateArray())
                {
                    if (!item.TryGetProperty("name", out var nameElem)) continue;
                    var name = nameElem.GetString() ?? "";
                    var val = item.TryGetProperty("nominal", out var n) && n.TryGetDouble(out var nd)
                        ? nd
                        : item.TryGetProperty("measured", out var m) && m.TryGetDouble(out var md)
                            ? md
                            : double.NaN;
                    if (!double.IsFinite(val)) continue;

                    if (name.Contains("Length", StringComparison.OrdinalIgnoreCase)) { length = val; found = true; }
                    else if (name.Contains("Width", StringComparison.OrdinalIgnoreCase)) { width = val; found = true; }
                    else if (name.Contains("Thickness", StringComparison.OrdinalIgnoreCase)) { thickness = val; found = true; }
                    else if (name.Contains("Pocket", StringComparison.OrdinalIgnoreCase)) { pocket = val; found = true; }
                }

                if (found)
                {
                    result = baseNominals with
                    {
                        LengthMm = length,
                        WidthMm = width,
                        ThicknessMm = thickness,
                        PocketDepthMm = pocket
                    };
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static double GetDouble(JsonElement elem, string prop, double fallback) =>
        elem.TryGetProperty(prop, out var value) && value.TryGetDouble(out var d) && double.IsFinite(d)
            ? d
            : fallback;
}
