using System.Net;
using System.Text;
using System.Text.Json;
using RitabInspection.Core.Contracts;
using RitabInspection.Core.Hardware;
using RitabInspection.Core.Models;
using RitabInspection.Core.Services;
using RitabInspection.Web.Services;

var builder = WebApplication.CreateBuilder(args);

var initialSensorMode = builder.Configuration["Sensor:Mode"] ?? "DirectLan";
var archiveRoot = builder.Configuration["Archive:RootPath"] ?? @"C:\RiTAB\Scans";
var cadBaseDir = builder.Configuration["Cad:BaseDir"] ?? @"C:\RiTAB\Inspection";
var openScadPath = builder.Configuration["Cad:OpenScadPath"];
var freeCadCmdPath = builder.Configuration["Cad:FreeCadCmdPath"];
var dropFolder = builder.Configuration["DropWatcher:Folder"] ?? @"C:\RiTAB\DropIn";
var dropUnit = UnitConverter.ParseUnit(builder.Configuration["DropWatcher:InputUnit"], LengthUnit.Millimeters);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod());
});

builder.Services.AddSingleton(new ReportArchiveService(archiveRoot));
builder.Services.AddSingleton<CadParserService>();
builder.Services.AddSingleton<MetrologyEvaluatorService>();
builder.Services.AddSingleton(sp => new MultiJobCadManager(
    sp.GetRequiredService<CadParserService>(),
    cadBaseDir,
    openScadPath,
    freeCadCmdPath));
builder.Services.AddSingleton<PointCloudInspectionEngine>();
builder.Services.AddSingleton(sp => new DropWatcherCoordinator(
    sp.GetRequiredService<PointCloudInspectionEngine>(),
    sp.GetRequiredService<MultiJobCadManager>(),
    dropFolder,
    dropUnit));
builder.Services.AddSingleton<SimulatedKeyenceSensorService>();
builder.Services.AddSingleton<KeyenceLjSDirectLanService>();
builder.Services.AddSingleton(sp => new SensorServiceRouter(
    sp.GetRequiredService<SimulatedKeyenceSensorService>(),
    sp.GetRequiredService<KeyenceLjSDirectLanService>(),
    initialSensorMode));
builder.Services.AddSingleton<TelemetryWebSocketHub>();

var app = builder.Build();

var dropWatcher = app.Services.GetRequiredService<DropWatcherCoordinator>();
var wsHub = app.Services.GetRequiredService<TelemetryWebSocketHub>();
dropWatcher.FrameIngested += async frame => await wsHub.BroadcastAsync(frame);

app.UseCors();
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(30)
});
app.UseDefaultFiles();
app.UseStaticFiles();

// --- Sensor Status & Mode Endpoints ---
app.MapGet("/api/health", (SensorServiceRouter router, TelemetryWebSocketHub hub) => Results.Ok(new
{
    status = "ok",
    sensorMode = router.ActiveModeName,
    wsClients = hub.ConnectedCount,
    timestampUtc = DateTimeOffset.UtcNow
}));

app.MapGet("/api/ljs/status", (SensorServiceRouter router) =>
    Results.Ok(router.GetStatusSnapshot()));

app.MapGet("/api/capabilities", (MultiJobCadManager cad, DropWatcherCoordinator drop) => Results.Ok(new
{
    openScadAvailable = cad.OpenScadAvailable,
    openScadPath = cad.OpenScadPath,
    freeCadAvailable = cad.FreeCadAvailable,
    freeCadCmdPath = cad.FreeCadCmdPath,
    nativeKeyenceDllPresent = KeyenceLjsNativeMethods.IsNativeDllAvailable(),
    cadCacheDir = cad.CacheDir,
    supportedCadFormats = new[] { ".stl", ".obj", ".3mf", ".off", ".dxf", ".gltf", ".glb", ".ply", ".xyz", ".asc", ".pts", ".scad", ".step", ".stp", ".iges", ".igs", ".brep", ".json" },
    supportedScanFormats = new[] { ".ply", ".xyz", ".asc", ".pts", ".csv", ".stl", ".obj", ".3mf", ".off", ".png", ".jpg", ".bmp", ".json" },
    dropWatcher = drop.GetStatus()
}));

app.MapGet("/api/cad/jobs", (MultiJobCadManager cad) =>
    Results.Ok(cad.GetAllBindings()));

app.MapPost("/api/cad/parse", async (HttpRequest httpRequest, MultiJobCadManager cadManager, CancellationToken ct) =>
{
    string fileName;
    byte[] bytes;
    string? fallbackPresetKey = "large_plate";
    string? jobId = null;
    string? revision = null;
    var unit = LengthUnit.Millimeters;

    if (httpRequest.HasFormContentType)
    {
        var form = await httpRequest.ReadFormAsync(ct);
        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length == 0)
        {
            return Results.BadRequest(new { error = "No CAD file uploaded." });
        }

        fileName = file.FileName;
        fallbackPresetKey = form["partPresetKey"].FirstOrDefault() ?? "large_plate";
        jobId = form["jobId"].FirstOrDefault();
        revision = form["revision"].FirstOrDefault();
        unit = UnitConverter.ParseUnit(form["declaredUnit"].FirstOrDefault(), LengthUnit.Millimeters);

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        bytes = ms.ToArray();
    }
    else
    {
        var body = await httpRequest.ReadFromJsonAsync<CadParseJsonRequest>(ct);
        if (body is null || string.IsNullOrWhiteSpace(body.FileName))
        {
            return Results.BadRequest(new { error = "Invalid CAD parse request." });
        }

        fileName = body.FileName;
        bytes = Encoding.UTF8.GetBytes(body.Content ?? string.Empty);
        fallbackPresetKey = body.PartPresetKey ?? "large_plate";
        jobId = body.JobId;
        revision = body.Revision;
        unit = UnitConverter.ParseUnit(body.DeclaredUnit, LengthUnit.Millimeters);
    }

    try
    {
        var cad = await cadManager.LoadFromBytesAsync(fileName, bytes, jobId, revision, unit, fallbackPresetKey, ct);
        return Results.Ok(cad);
    }
    catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or NotSupportedException)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapPost("/api/product/parse-scan", async (
    HttpRequest httpRequest,
    PointCloudInspectionEngine engine,
    CancellationToken ct) =>
{
    if (!httpRequest.HasFormContentType)
    {
        return Results.BadRequest(new { error = "Expected multipart/form-data with 'file'." });
    }

    var form = await httpRequest.ReadFormAsync(ct);
    var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
    if (file is null || file.Length == 0)
    {
        return Results.BadRequest(new { error = "No scan file uploaded." });
    }

    var unit = UnitConverter.ParseUnit(form["declaredUnit"].FirstOrDefault(), LengthUnit.Millimeters);
    var headModel = form["headModel"].FirstOrDefault() ?? "LJ-S640";
    var presetKey = form["partPresetKey"].FirstOrDefault() ?? "large_plate";
    var faceId = int.TryParse(form["faceId"].FirstOrDefault(), out var f) ? f : 1;
    var jobId = form["jobId"].FirstOrDefault();
    CadReference? cadRef = null;
    var cadJson = form["cadReferenceJson"].FirstOrDefault();
    if (!string.IsNullOrWhiteSpace(cadJson))
    {
        try { cadRef = JsonSerializer.Deserialize<CadReference>(cadJson); } catch { }
    }

    using var ms = new MemoryStream();
    await file.CopyToAsync(ms, ct);
    var bytes = ms.ToArray();
    var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
    var scanId = Path.GetFileNameWithoutExtension(file.FileName);
    var device = new DeviceIdentity("UPLOAD", Environment.MachineName, ext.TrimStart('.').ToUpperInvariant(), file.FileName);

    try
    {
        ScanFrame3D? frame = ext switch
        {
            ".ply" => BuildScanFrame(scanId, device, MeshAndPointCloudParser.ParsePly(bytes, unit), jobId),
            ".xyz" or ".asc" or ".pts" => BuildScanFrame(scanId, device, MeshAndPointCloudParser.ParseXyzText(Encoding.UTF8.GetString(bytes), unit), jobId),
            ".csv" => BuildScanFrame(scanId, device, MeshAndPointCloudParser.ParseCsvAuto(Encoding.UTF8.GetString(bytes), unit), jobId),
            ".stl" => BuildMeshScanFrame(scanId, device, MeshAndPointCloudParser.ParseStl(bytes, unit), jobId),
            ".obj" => BuildMeshScanFrame(scanId, device, MeshAndPointCloudParser.ParseObj(Encoding.UTF8.GetString(bytes), unit), jobId),
            ".3mf" => BuildMeshScanFrame(scanId, device, MeshAndPointCloudParser.Parse3mf(bytes, unit), jobId),
            ".off" => BuildMeshScanFrame(scanId, device, MeshAndPointCloudParser.ParseOff(Encoding.UTF8.GetString(bytes), unit), jobId),
            _ => null
        };

        if (frame is null)
        {
            return Results.BadRequest(new { error = $"Scan format '{ext}' is not supported or contained no 3D points." });
        }

        return Results.Ok(engine.AnalyzeScanFrame(frame, headModel, faceId, cadRef, presetKey));
    }
    catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapGet("/api/drop/status", (DropWatcherCoordinator drop) => Results.Ok(drop.GetStatus()));

app.MapPost("/api/drop/start", async (DropStartRequest req, DropWatcherCoordinator drop) =>
{
    var unit = UnitConverter.ParseUnit(req.InputUnit, LengthUnit.Millimeters);
    await drop.StartAsync(req.Folder, unit, req.HeadModel ?? "LJ-S640");
    return Results.Ok(drop.GetStatus());
});

app.MapPost("/api/drop/stop", async (DropWatcherCoordinator drop) =>
{
    await drop.StopAsync();
    return Results.Ok(drop.GetStatus());
});

app.MapPost("/api/ljs/mode", async (ModeSwitchRequest req, SensorServiceRouter router, CancellationToken ct) =>
{
    if (!SensorServiceRouter.AvailableModes.Contains(req.SensorMode, StringComparer.OrdinalIgnoreCase))
    {
        return Results.BadRequest(new { error = $"Unsupported sensorMode '{req.SensorMode}'. Use 'Simulated' or 'DirectLan'." });
    }

    await router.SwitchModeAsync(req.SensorMode, ct);
    return Results.Ok(router.GetStatusSnapshot());
});

app.MapPost("/api/ljs/connect", async (ConnectRequest req, SensorServiceRouter router, CancellationToken ct) =>
{
    if (!IPAddress.TryParse(req.IpAddress, out var parsed) ||
        parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
    {
        return Results.BadRequest(new { error = $"Invalid IPv4 address '{req.IpAddress}'." });
    }

    if (req.Port is < 1 or > 65535)
    {
        return Results.BadRequest(new { error = "TCP port must be between 1 and 65535." });
    }

    try
    {
        var svc = router.Active;
        var hw = await svc.ConnectAsync(req, ct);
        return Results.Ok(new ConnectResponse(
            Connected: hw.Connected,
            SensorMode: svc.ModeName,
            HeadModel: svc.HeadModel,
            IpAddress: svc.IpAddress,
            Port: svc.Port,
            ErrorCode: hw.ErrorCode,
            Message: hw.Message));
    }
    catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
    {
        var svc = router.Active;
        return Results.Json(new
        {
            error = ex.Message,
            sensorMode = svc.ModeName,
            errorCode = svc.Status.ErrorCode
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/ljs/disconnect", async (SensorServiceRouter router, CancellationToken ct) =>
{
    await router.Active.DisconnectAsync(ct);
    return Results.Ok(router.GetStatusSnapshot());
});

app.MapPost("/api/ljs/trigger", async (
    TriggerRequest req,
    SensorServiceRouter router,
    TelemetryWebSocketHub hub,
    CancellationToken ct) =>
{
    try
    {
        var frame = await router.Active.TriggerAndAcquireAsync(req, ct);
        await hub.BroadcastAsync(frame, ct);
        return Results.Ok(frame);
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message, sensorMode = router.ActiveModeName });
    }
    catch (NotImplementedException ex)
    {
        return Results.Json(new { error = ex.Message, sensorMode = router.ActiveModeName },
            statusCode: StatusCodes.Status501NotImplemented);
    }
});

app.MapGet("/api/ljs/frame/latest", (SensorServiceRouter router) =>
    router.Active.LatestFrame is { } frame ? Results.Ok(frame) : Results.NoContent());

// --- CAD, CSV, Metrology & Simulation Endpoints ---
app.MapPost("/api/product/parse-csv", async (HttpRequest httpRequest, CadParserService parser, CancellationToken ct) =>
{
    string csvText;
    if (httpRequest.HasFormContentType)
    {
        var form = await httpRequest.ReadFormAsync(ct);
        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length == 0)
        {
            return Results.BadRequest(new { error = "No CSV file uploaded." });
        }

        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
        csvText = await reader.ReadToEndAsync(ct);
    }
    else
    {
        using var reader = new StreamReader(httpRequest.Body, Encoding.UTF8);
        csvText = await reader.ReadToEndAsync(ct);
    }

    var result = parser.ParseCsvGrid(csvText);
    return result is not null
        ? Results.Ok(result)
        : Results.BadRequest(new { error = "CSV file contains no valid numeric Z-height matrix." });
});

app.MapPost("/api/inspection/evaluate", (EvaluateRequest req, MetrologyEvaluatorService evaluator) =>
    Results.Ok(evaluator.Evaluate(req)));

app.MapPost("/api/inspection/simulate", (
    SimulationRequest req,
    MetrologyEvaluatorService evaluator,
    ReportArchiveService archive) =>
{
    var paths = archive.BuildArchivePaths(req.ScanId, req.FaceId);
    var frame = evaluator.BuildSimulatedFrame(
        req,
        hardwareStatus: null,
        archivePaths: paths,
        source: req.OutOfSpec ? "SIMULATION_OUT_OF_SPEC" : "SIMULATION_IN_SPEC");
    return Results.Ok(frame);
});

app.MapPost("/api/reports/export", async (
    InspectionReport report,
    ReportArchiveService archive,
    CancellationToken ct) =>
{
    var paths = archive.BuildArchivePaths(report.PartSerial, report.FaceId);
    var enriched = report with
    {
        ArchivePaths = report.ArchivePaths ?? paths,
        TimestampUtc = report.TimestampUtc == default ? DateTimeOffset.UtcNow : report.TimestampUtc
    };

    try
    {
        var savedPath = await archive.SaveReportAsync(enriched, ct);
        return Results.Ok(new ExportReportResponse(savedPath, enriched));
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        return Results.Json(new
        {
            error = $"Failed to save report to '{archive.ArchiveRoot}': {ex.Message}",
            report = enriched
        }, statusCode: StatusCodes.Status500InternalServerError);
    }
});

app.MapGet("/api/bridge/source", (IWebHostEnvironment env) =>
{
    var candidates = new[]
    {
        Path.Combine(env.ContentRootPath, "..", "RitabInspection.Core", "Hardware", "KeyenceLjSDirectLanService.cs"),
        Path.Combine(env.ContentRootPath, "Program.cs")
    };

    var parts = new List<string>();
    foreach (var path in candidates)
    {
        if (File.Exists(path))
        {
            parts.Add($"// ===== {Path.GetFileName(path)} =====\n{File.ReadAllText(path)}");
        }
    }

    var code = parts.Count > 0
        ? string.Join("\n\n", parts)
        : "// Source files not found next to published binary.";

    return Results.Ok(new { fileName = "KeyenceLjSDirectLanService.cs + Program.cs", code });
});

// --- WebSocket Telemetry Stream ---
app.Map("/ws/telemetry", async context =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    using var ws = await context.WebSockets.AcceptWebSocketAsync();
    var hub = context.RequestServices.GetRequiredService<TelemetryWebSocketHub>();
    await hub.HandleClientAsync(ws, context.RequestAborted);
});

app.Run();

static ScanFrame3D? BuildScanFrame(string id, DeviceIdentity device, MeshAndPointCloudParser.ParsedPointCloud cloud, string? jobId) =>
    cloud.Points.Count == 0
        ? null
        : new ScanFrame3D(id, DateTimeOffset.UtcNow, device, LengthUnit.Millimeters, cloud.Points, cloud.GridWidth, cloud.GridHeight, cloud.FormatDetail, jobId);

static ScanFrame3D? BuildMeshScanFrame(string id, DeviceIdentity device, MeshAndPointCloudParser.ParsedMesh mesh, string? jobId) =>
    mesh.Vertices.Count == 0
        ? null
        : new ScanFrame3D(id, DateTimeOffset.UtcNow, device, LengthUnit.Millimeters,
            mesh.Vertices.Select(v => new PointXYZ(v.X, v.Y, v.Z)).ToList(), null, null, mesh.FormatDetail, jobId);

public sealed record CadParseJsonRequest(
    string FileName,
    string? Content,
    string? PartPresetKey = "large_plate",
    string? JobId = null,
    string? Revision = null,
    string? DeclaredUnit = "mm");

public sealed record DropStartRequest(string? Folder = null, string? InputUnit = "mm", string? HeadModel = "LJ-S640");
