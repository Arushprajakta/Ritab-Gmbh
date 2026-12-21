using System.Numerics;
using System.Text.Json.Serialization;

namespace RitabInspection.Core.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LengthUnit
{
    Millimeters,
    Inches,
    Meters
}

public static class UnitConverter
{
    public static float ToMillimetersFactor(LengthUnit unit) => unit switch
    {
        LengthUnit.Millimeters => 1f,
        LengthUnit.Inches => 25.4f,
        LengthUnit.Meters => 1000f,
        _ => 1f
    };

    public static LengthUnit ParseUnit(string? text, LengthUnit fallback = LengthUnit.Millimeters)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        return text.Trim().ToLowerInvariant() switch
        {
            "mm" or "millimeter" or "millimeters" => LengthUnit.Millimeters,
            "in" or "inch" or "inches" => LengthUnit.Inches,
            "m" or "meter" or "meters" => LengthUnit.Meters,
            _ => fallback
        };
    }

    public static string ShortLabel(LengthUnit unit) => unit switch
    {
        LengthUnit.Inches => "in",
        LengthUnit.Meters => "m",
        _ => "mm"
    };
}

public sealed record DeviceIdentity(
    [property: JsonPropertyName("sourceId")] string SourceId,
    [property: JsonPropertyName("hardwareSerialOrMac")] string HardwareSerialOrMac,
    [property: JsonPropertyName("vendor")] string Vendor,
    [property: JsonPropertyName("model")] string Model);

public readonly record struct PointXYZ(float X, float Y, float Z);

public sealed record ScanFrame3D(
    string FrameId,
    DateTimeOffset CapturedAtUtc,
    DeviceIdentity Device,
    LengthUnit Unit,
    IReadOnlyList<PointXYZ> Points,
    int? Width = null,
    int? Height = null,
    string? SourceFormat = null,
    string? JobId = null);

public sealed record TriangleFace(int V0, int V1, int V2);

public sealed record CadJobBinding(
    [property: JsonPropertyName("jobId")] string JobId,
    [property: JsonPropertyName("revision")] string Revision,
    [property: JsonPropertyName("sourceFile")] string SourceFile,
    [property: JsonPropertyName("sourceFormat")] string SourceFormat,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("declaredUnit")] LengthUnit DeclaredUnit,
    [property: JsonPropertyName("cachedStlPath")] string? CachedStlPath,
    [property: JsonPropertyName("lengthMm")] double LengthMm,
    [property: JsonPropertyName("widthMm")] double WidthMm,
    [property: JsonPropertyName("thicknessMm")] double ThicknessMm,
    [property: JsonPropertyName("triangleCount")] int TriangleCount,
    [property: JsonPropertyName("vertexCount")] int VertexCount,
    [property: JsonPropertyName("converterUsed")] string ConverterUsed,
    [property: JsonPropertyName("boundAtUtc")] DateTimeOffset BoundAtUtc);

public sealed record ReferenceModel(
    string JobId,
    string Revision,
    string SourceFile,
    string Sha256,
    string? CachedStlPath,
    LengthUnit Unit,
    IReadOnlyList<Vector3> Vertices,
    IReadOnlyList<TriangleFace> Faces);

public sealed record CadBoundingBox(
    double MinX,
    double MaxX,
    double MinY,
    double MaxY,
    double MinZ,
    double MaxZ,
    int PointCount)
{
    public double LengthMm => Math.Round(MaxX - MinX, 3);
    public double WidthMm => Math.Round(MaxY - MinY, 3);
    public double ThicknessMm => Math.Round(MaxZ - MinZ, 3);
}

public sealed record StepLevelInfo(
    [property: JsonPropertyName("levelIndex")] int LevelIndex,
    [property: JsonPropertyName("heightMm")] double HeightMm,
    [property: JsonPropertyName("deltaFromBaseMm")] double DeltaFromBaseMm,
    [property: JsonPropertyName("pointSharePct")] double PointSharePct);

public interface ICameraSource : IAsyncDisposable
{
    string SourceName { get; }
    IAsyncEnumerable<ScanFrame3D> StreamFramesAsync(CancellationToken ct = default);
}

public interface ICadLoader
{
    bool CanLoad(string filePath);
    Task<ReferenceModel> LoadAsync(string filePath, LengthUnit targetUnit = LengthUnit.Millimeters, CancellationToken ct = default);
}
