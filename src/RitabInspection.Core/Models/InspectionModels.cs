using System.Text.Json.Serialization;

namespace RitabInspection.Core.Models;

public sealed record HardwareStatus(
    [property: JsonPropertyName("connected")] bool Connected,
    [property: JsonPropertyName("ready")] bool Ready,
    [property: JsonPropertyName("exposureBusy")] bool ExposureBusy,
    [property: JsonPropertyName("errorCode")] string ErrorCode = "0x0000",
    [property: JsonPropertyName("message")] string? Message = null);

public sealed record MeasurementItem(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("nominal")] double Nominal,
    [property: JsonPropertyName("measured")] double Measured,
    [property: JsonPropertyName("tolerance")] double Tolerance = 0.10,
    [property: JsonPropertyName("deviation")] double? Deviation = null,
    [property: JsonPropertyName("pass")] bool? Pass = null);

public sealed record ArchivePaths(
    [property: JsonPropertyName("depthTiff")] string DepthTiff,
    [property: JsonPropertyName("luminanceTiff")] string LuminanceTiff);

public sealed record FramePayload
{
    [JsonPropertyName("headModel")]
    public string HeadModel { get; init; } = "LJ-S640";

    [JsonPropertyName("scanId")]
    public string ScanId { get; init; } = "RTB-2026-001";

    [JsonPropertyName("faceId")]
    public int FaceId { get; init; } = 1;

    [JsonPropertyName("taktSeconds")]
    public double TaktSeconds { get; init; } = 0.30;

    [JsonPropertyName("source")]
    public string Source { get; init; } = "LIVE_BRIDGE";

    [JsonPropertyName("gridPreviewWidth")]
    public int GridPreviewWidth { get; init; } = 40;

    [JsonPropertyName("gridPreviewHeight")]
    public int GridPreviewHeight { get; init; } = 30;

    [JsonPropertyName("downsampledHeightGrid")]
    public double[] DownsampledHeightGrid { get; init; } = [];

    [JsonPropertyName("downsampledLuminanceGrid")]
    public int[] DownsampledLuminanceGrid { get; init; } = [];

    [JsonPropertyName("cameraImageBase64")]
    public string? CameraImageBase64 { get; init; }

    [JsonPropertyName("measurements")]
    public IReadOnlyList<MeasurementItem> Measurements { get; init; } = [];

    [JsonPropertyName("hardware")]
    public HardwareStatus? Hardware { get; init; }

    [JsonPropertyName("archivePaths")]
    public ArchivePaths? ArchivePaths { get; init; }

    [JsonPropertyName("device")]
    public RitabInspection.Core.Contracts.DeviceIdentity? Device { get; init; }

    [JsonPropertyName("jobId")]
    public string? JobId { get; init; }

    [JsonPropertyName("unit")]
    public string Unit { get; init; } = "mm";

    [JsonPropertyName("pointCount")]
    public int PointCount { get; init; }

    [JsonPropertyName("stepLevels")]
    public IReadOnlyList<RitabInspection.Core.Contracts.StepLevelInfo>? StepLevels { get; init; }

    [JsonPropertyName("timestampUtc")]
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record CadNominals(
    [property: JsonPropertyName("lengthMm")] double LengthMm,
    [property: JsonPropertyName("widthMm")] double WidthMm,
    [property: JsonPropertyName("thicknessMm")] double ThicknessMm,
    [property: JsonPropertyName("pocketDepthMm")] double PocketDepthMm,
    [property: JsonPropertyName("flatnessTolMm")] double FlatnessTolMm,
    [property: JsonPropertyName("dimTolMm")] double DimTolMm);

public sealed record CadReference(
    [property: JsonPropertyName("fileName")] string FileName,
    [property: JsonPropertyName("format")] string Format,
    [property: JsonPropertyName("fileSizeKb")] string FileSizeKb,
    [property: JsonPropertyName("extractedFromGeometry")] bool ExtractedFromGeometry,
    [property: JsonPropertyName("pointCount")] int PointCount,
    [property: JsonPropertyName("nominals")] CadNominals Nominals,
    [property: JsonPropertyName("loadedAtUtc")] DateTimeOffset LoadedAtUtc,
    [property: JsonPropertyName("jobId")] string? JobId = null,
    [property: JsonPropertyName("revision")] string? Revision = null,
    [property: JsonPropertyName("sha256")] string? Sha256 = null,
    [property: JsonPropertyName("declaredUnit")] string? DeclaredUnit = "mm",
    [property: JsonPropertyName("triangleCount")] int TriangleCount = 0,
    [property: JsonPropertyName("converterUsed")] string? ConverterUsed = null,
    [property: JsonPropertyName("cachedStlPath")] string? CachedStlPath = null);

public sealed record CsvGridResult(
    [property: JsonPropertyName("gridPreviewWidth")] int GridPreviewWidth,
    [property: JsonPropertyName("gridPreviewHeight")] int GridPreviewHeight,
    [property: JsonPropertyName("downsampledHeightGrid")] double[] DownsampledHeightGrid,
    [property: JsonPropertyName("maxValue")] double MaxValue,
    [property: JsonPropertyName("minValue")] double MinValue);

public sealed record ManualChecklist(
    [property: JsonPropertyName("h7_bores")] string? H7Bores = null,
    [property: JsonPropertyName("threads")] string? Threads = null,
    [property: JsonPropertyName("deburr")] string? Deburr = null,
    [property: JsonPropertyName("surface")] string? Surface = null);

public sealed record ConnectRequest(
    [property: JsonPropertyName("headModel")] string HeadModel = "LJ-S640",
    [property: JsonPropertyName("ipAddress")] string IpAddress = "192.168.0.10",
    [property: JsonPropertyName("port")] int Port = 24691);

public sealed record TriggerRequest(
    [property: JsonPropertyName("headModel")] string HeadModel = "LJ-S640",
    [property: JsonPropertyName("scanId")] string ScanId = "RTB-2026-001",
    [property: JsonPropertyName("faceId")] int FaceId = 1,
    [property: JsonPropertyName("partPresetKey")] string? PartPresetKey = "large_plate",
    [property: JsonPropertyName("cadReference")] CadReference? CadReference = null);

public sealed record EvaluateRequest(
    [property: JsonPropertyName("measurements")] IReadOnlyList<MeasurementItem> Measurements,
    [property: JsonPropertyName("cadReference")] CadReference? CadReference = null,
    [property: JsonPropertyName("partPresetKey")] string? PartPresetKey = "large_plate",
    [property: JsonPropertyName("manualChecklist")] ManualChecklist? ManualChecklist = null);

public sealed record EvaluateResponse(
    [property: JsonPropertyName("measurements")] IReadOnlyList<MeasurementItem> Measurements,
    [property: JsonPropertyName("allMetrologyPass")] bool AllMetrologyPass,
    [property: JsonPropertyName("maxAbsDeviationMm")] double MaxAbsDeviationMm,
    [property: JsonPropertyName("verdict")] string Verdict,
    [property: JsonPropertyName("manualCompleted")] int ManualCompleted,
    [property: JsonPropertyName("manualTotal")] int ManualTotal);

public sealed record SimulationRequest(
    [property: JsonPropertyName("headModel")] string HeadModel = "LJ-S640",
    [property: JsonPropertyName("scanId")] string ScanId = "RTB-2026-001",
    [property: JsonPropertyName("faceId")] int FaceId = 1,
    [property: JsonPropertyName("partPresetKey")] string? PartPresetKey = "large_plate",
    [property: JsonPropertyName("cadReference")] CadReference? CadReference = null,
    [property: JsonPropertyName("outOfSpec")] bool OutOfSpec = false);

public sealed record ModeSwitchRequest(
    [property: JsonPropertyName("sensorMode")] string SensorMode);

public sealed record ConnectResponse(
    [property: JsonPropertyName("connected")] bool Connected,
    [property: JsonPropertyName("sensorMode")] string SensorMode,
    [property: JsonPropertyName("headModel")] string HeadModel,
    [property: JsonPropertyName("ipAddress")] string IpAddress,
    [property: JsonPropertyName("port")] int Port,
    [property: JsonPropertyName("errorCode")] string ErrorCode,
    [property: JsonPropertyName("message")] string? Message = null);

public sealed record SensorStatusResponse(
    [property: JsonPropertyName("sensorMode")] string SensorMode,
    [property: JsonPropertyName("availableModes")] IReadOnlyList<string> AvailableModes,
    [property: JsonPropertyName("headModel")] string HeadModel,
    [property: JsonPropertyName("ipAddress")] string IpAddress,
    [property: JsonPropertyName("port")] int Port,
    [property: JsonPropertyName("hardware")] HardwareStatus Hardware,
    [property: JsonPropertyName("hasLatestFrame")] bool HasLatestFrame,
    [property: JsonPropertyName("nativeDllPresent")] bool NativeDllPresent,
    [property: JsonPropertyName("headSpecs")] IReadOnlyDictionary<string, HeadSpec> HeadSpecs,
    [property: JsonPropertyName("partPresets")] IReadOnlyDictionary<string, PartPreset> PartPresets);

public sealed record InspectionReport(
    [property: JsonPropertyName("reportType")] string ReportType,
    [property: JsonPropertyName("timestampUtc")] DateTimeOffset TimestampUtc,
    [property: JsonPropertyName("operationalMode")] string OperationalMode,
    [property: JsonPropertyName("sensorMode")] string? SensorMode,
    [property: JsonPropertyName("sensorHead")] string SensorHead,
    [property: JsonPropertyName("headLanEndpoint")] string HeadLanEndpoint,
    [property: JsonPropertyName("partSerial")] string PartSerial,
    [property: JsonPropertyName("faceId")] int FaceId,
    [property: JsonPropertyName("activeCadReference")] CadReference? ActiveCadReference,
    [property: JsonPropertyName("archivePaths")] ArchivePaths? ArchivePaths,
    [property: JsonPropertyName("verdict")] string Verdict,
    [property: JsonPropertyName("manualChecklist")] ManualChecklist? ManualChecklist,
    [property: JsonPropertyName("latestFrameTelemetry")] FramePayload? LatestFrameTelemetry);

public sealed record ExportReportResponse(
    [property: JsonPropertyName("savedPath")] string SavedPath,
    [property: JsonPropertyName("report")] InspectionReport Report);
