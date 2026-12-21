using System.Text.Json;
using System.Text.RegularExpressions;
using RitabInspection.Core.Models;

namespace RitabInspection.Core.Services;

/// <summary>
/// Builds sanitized scan archive paths and persists JSON QC inspection reports.
/// </summary>
public sealed partial class ReportArchiveService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _archiveRoot;

    [GeneratedRegex(@"[^a-zA-Z0-9._-]+")]
    private static partial Regex UnsafeSegmentRegex();

    public ReportArchiveService(string? archiveRoot = null)
    {
        _archiveRoot = string.IsNullOrWhiteSpace(archiveRoot)
            ? @"C:\RiTAB\Scans"
            : archiveRoot.Trim();
    }

    public string ArchiveRoot => _archiveRoot;

    public static string SanitizeSegment(string? value, string fallback = "RTB-2026-001")
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var cleaned = UnsafeSegmentRegex().Replace(value.Trim(), "_").Trim('_', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    public ArchivePaths BuildArchivePaths(string? partSerial, int faceId)
    {
        var serial = SanitizeSegment(partSerial);
        var safeFace = Math.Clamp(faceId, 1, 99);
        var folder = Path.Combine(_archiveRoot, serial);
        return new ArchivePaths(
            DepthTiff: Path.Combine(folder, $"Face_{safeFace}.tif"),
            LuminanceTiff: Path.Combine(folder, $"Face_{safeFace}_luminance.tif"));
    }

    public async Task<string> SaveReportAsync(InspectionReport report, CancellationToken cancellationToken = default)
    {
        var serial = SanitizeSegment(report.PartSerial);
        var folder = Path.Combine(_archiveRoot, serial);
        Directory.CreateDirectory(folder);

        var stamp = report.TimestampUtc.UtcDateTime.ToString("yyyyMMdd_HHmmss");
        var fileName = $"RiTAB_QC_{serial}_Face{Math.Clamp(report.FaceId, 1, 99)}_{stamp}.json";
        var fullPath = Path.Combine(folder, fileName);

        var json = JsonSerializer.Serialize(report, JsonOptions);
        await File.WriteAllTextAsync(fullPath, json, cancellationToken);
        return fullPath;
    }
}
