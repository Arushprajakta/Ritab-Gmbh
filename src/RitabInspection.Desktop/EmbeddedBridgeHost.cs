using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using RitabInspection.Core.Hardware;
using RitabInspection.Core.Models;
using RitabInspection.Core.Services;

namespace RitabInspection.Desktop;

/// <summary>
/// Hosts the ASP.NET Core API bridge, WebSocket hub, and static dashboard inside the WPF process.
/// No external server window or browser tab is required.
/// </summary>
public sealed class EmbeddedBridgeHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    public string BaseUrl { get; }
    public string ArchiveRoot { get; }
    public SensorServiceRouter Router { get; }

    private EmbeddedBridgeHost(WebApplication app, string baseUrl, string archiveRoot, SensorServiceRouter router)
    {
        _app = app;
        BaseUrl = baseUrl;
        ArchiveRoot = archiveRoot;
        Router = router;
    }

    public static async Task<EmbeddedBridgeHost> StartAsync(CancellationToken cancellationToken = default)
    {
        var port = PickAvailableLoopbackPort(preferredPort: 5080);
        var baseUrl = $"http://127.0.0.1:{port}";
        var contentRoot = AppContext.BaseDirectory;
        var webRoot = Path.Combine(contentRoot, "wwwroot");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = contentRoot,
            WebRootPath = webRoot
        });

        builder.WebHost.UseUrls(baseUrl);
        builder.Logging.ClearProviders();

        var initialSensorMode = builder.Configuration["Sensor:Mode"] ?? "DirectLan";
        var archiveRoot = builder.Configuration["Archive:RootPath"] ?? @"C:\RiTAB\Scans";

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
        builder.Services.AddSingleton<SimulatedKeyenceSensorService>();
        builder.Services.AddSingleton<KeyenceLjSDirectLanService>();
        builder.Services.AddSingleton(sp => new SensorServiceRouter(
            sp.GetRequiredService<SimulatedKeyenceSensorService>(),
            sp.GetRequiredService<KeyenceLjSDirectLanService>(),
            initialSensorMode));
        builder.Services.AddSingleton<DesktopTelemetryHub>();

        var app = builder.Build();
        app.UseCors();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });

        if (Directory.Exists(webRoot))
        {
            var provider = new PhysicalFileProvider(webRoot);
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
        }

        MapEndpoints(app);

        await app.StartAsync(cancellationToken);
        var router = app.Services.GetRequiredService<SensorServiceRouter>();
        return new EmbeddedBridgeHost(app, baseUrl, archiveRoot, router);
    }

    private static void MapEndpoints(WebApplication app)
    {
        app.MapGet("/api/health", (SensorServiceRouter router, DesktopTelemetryHub hub) => Results.Ok(new
        {
            status = "ok",
            host = "Desktop",
            sensorMode = router.ActiveModeName,
            wsClients = hub.ConnectedCount,
            timestampUtc = DateTimeOffset.UtcNow
        }));

        app.MapGet("/api/ljs/status", (SensorServiceRouter router) =>
            Results.Ok(router.GetStatusSnapshot()));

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
                parsed.AddressFamily != AddressFamily.InterNetwork)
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
            DesktopTelemetryHub hub,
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

        app.MapPost("/api/cad/parse", async (HttpRequest httpRequest, CadParserService parser, CancellationToken ct) =>
        {
            string fileName;
            long fileSizeBytes;
            string text;
            string? fallbackPresetKey = "large_plate";

            if (httpRequest.HasFormContentType)
            {
                var form = await httpRequest.ReadFormAsync(ct);
                var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
                if (file is null || file.Length == 0)
                {
                    return Results.BadRequest(new { error = "No CAD file uploaded." });
                }

                fileName = file.FileName;
                fileSizeBytes = file.Length;
                fallbackPresetKey = form["partPresetKey"].FirstOrDefault() ?? "large_plate";
                using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
                text = await reader.ReadToEndAsync(ct);
            }
            else
            {
                var body = await httpRequest.ReadFromJsonAsync<CadParseRequest>(ct);
                if (body is null || string.IsNullOrWhiteSpace(body.FileName))
                {
                    return Results.BadRequest(new { error = "Invalid CAD parse request." });
                }

                fileName = body.FileName;
                text = body.Content ?? string.Empty;
                fileSizeBytes = Encoding.UTF8.GetByteCount(text);
                fallbackPresetKey = body.PartPresetKey ?? "large_plate";
            }

            return Results.Ok(parser.ParseCadContent(fileName, fileSizeBytes, text, fallbackPresetKey));
        });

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

        app.MapGet("/api/bridge/source", () =>
        {
            var solutionRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            var candidates = new[]
            {
                Path.Combine(solutionRoot, "RitabInspection.Core", "Hardware", "KeyenceLjSDirectLanService.cs"),
                Path.Combine(solutionRoot, "RitabInspection.Desktop", "EmbeddedBridgeHost.cs")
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

            return Results.Ok(new { fileName = "KeyenceLjSDirectLanService.cs + EmbeddedBridgeHost.cs", code });
        });

        app.Map("/ws/telemetry", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var ws = await context.WebSockets.AcceptWebSocketAsync();
            var hub = context.RequestServices.GetRequiredService<DesktopTelemetryHub>();
            await hub.HandleClientAsync(ws, context.RequestAborted);
        });
    }

    private static int PickAvailableLoopbackPort(int preferredPort)
    {
        try
        {
            using var preferred = new TcpListener(IPAddress.Loopback, preferredPort);
            preferred.Start();
            preferred.Stop();
            return preferredPort;
        }
        catch (SocketException)
        {
            using var fallback = new TcpListener(IPAddress.Loopback, 0);
            fallback.Start();
            var port = ((IPEndPoint)fallback.LocalEndpoint).Port;
            fallback.Stop();
            return port;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private sealed record CadParseRequest(string FileName, string? Content, string? PartPresetKey = "large_plate");
}

public sealed class DesktopTelemetryHub
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ConcurrentDictionary<Guid, WebSocket> _clients = new();

    public int ConnectedCount => _clients.Count;

    public async Task HandleClientAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        _clients[id] = socket;
        var buffer = new byte[1024];

        try
        {
            while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                    break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            _clients.TryRemove(id, out _);
        }
    }

    public async Task BroadcastAsync<T>(T payload, CancellationToken cancellationToken = default)
    {
        if (_clients.IsEmpty) return;

        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (id, socket) in _clients)
        {
            if (socket.State != WebSocketState.Open)
            {
                _clients.TryRemove(id, out _);
                continue;
            }

            try
            {
                await socket.SendAsync(segment, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
            }
            catch
            {
                _clients.TryRemove(id, out _);
            }
        }
    }
}
