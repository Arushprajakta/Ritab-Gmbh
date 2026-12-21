using RitabInspection.Core.Models;
using RitabInspection.Core.Services;
using Xunit;

namespace RitabInspection.Tests;

public sealed class InspectionCoreTests
{
    [Fact]
    public void CadParser_ExtractsStepBoundingBox()
    {
        const string step = """
            ISO-10303-21;
            DATA;
            #1 = CARTESIAN_POINT('', (0.0, 0.0, 0.0));
            #2 = CARTESIAN_POINT('', (1200.5, 800.25, 25.0));
            ENDSEC;
            """;

        var parser = new CadParserService();
        var cad = parser.ParseCadContent("bracket.step", step.Length, step);

        Assert.True(cad.ExtractedFromGeometry);
        Assert.Equal("STEP", cad.Format);
        Assert.Equal(1200.5, cad.Nominals.LengthMm);
        Assert.Equal(800.25, cad.Nominals.WidthMm);
        Assert.Equal(25.0, cad.Nominals.ThicknessMm);
        Assert.Equal(2, cad.PointCount);
    }

    [Fact]
    public void CadParser_ExtractsAsciiStlBoundingBox()
    {
        const string stl = """
            solid test
              facet normal 0 0 1
                outer loop
                  vertex 10 20 0
                  vertex 610 20 0
                  vertex 610 420 30
                endloop
              endfacet
            endsolid test
            """;

        var parser = new CadParserService();
        var cad = parser.ParseCadContent("part.stl", stl.Length, stl);

        Assert.True(cad.ExtractedFromGeometry);
        Assert.Equal("STL", cad.Format);
        Assert.Equal(600.0, cad.Nominals.LengthMm);
        Assert.Equal(400.0, cad.Nominals.WidthMm);
        Assert.Equal(30.0, cad.Nominals.ThicknessMm);
        Assert.Equal(3, cad.PointCount);
    }

    [Fact]
    public void CadParser_ParsesCsvHeightGrid()
    {
        const string csv = "0.0, 10.5, 20.0\n1.0, 15.0, 22.5\n";
        var parser = new CadParserService();
        var grid = parser.ParseCsvGrid(csv);

        Assert.NotNull(grid);
        Assert.Equal(3, grid!.GridPreviewWidth);
        Assert.Equal(2, grid.GridPreviewHeight);
        Assert.Equal(6, grid.DownsampledHeightGrid.Length);
        Assert.Equal(0.0, grid.MinValue);
        Assert.Equal(22.5, grid.MaxValue);
    }

    [Fact]
    public void MetrologyEvaluator_ReturnsPassReleaseWhenAllChecksPass()
    {
        var evaluator = new MetrologyEvaluatorService();
        var cad = new CadReference(
            "master.json",
            "JSON",
            "1.0",
            true,
            0,
            new CadNominals(1000, 500, 20, 5, 0.15, 0.10),
            DateTimeOffset.UtcNow);

        var result = evaluator.Evaluate(new EvaluateRequest(
            Measurements:
            [
                new("Outer Length (X)", 1000, 1000.02, 0.10),
                new("Outer Width (Y)", 500, 499.98, 0.10),
                new("Plate Thickness (Z)", 20, 20.01, 0.05),
                new("Datum Flatness", 0, 0.05, 0.15)
            ],
            CadReference: cad,
            ManualChecklist: new ManualChecklist("GO", "GO", "GO", "GO")));

        Assert.True(result.AllMetrologyPass);
        Assert.Equal("PASS — RELEASE", result.Verdict);
        Assert.Equal(4, result.ManualCompleted);
    }

    [Fact]
    public void MetrologyEvaluator_ReturnsFailOnOutOfSpecSimulation()
    {
        var evaluator = new MetrologyEvaluatorService();
        var frame = evaluator.BuildSimulatedFrame(new SimulationRequest(OutOfSpec: true));
        var eval = evaluator.Evaluate(new EvaluateRequest(frame.Measurements));

        Assert.False(eval.AllMetrologyPass);
        Assert.Equal("FAIL — REJECT", eval.Verdict);
        Assert.Equal(40 * 30, frame.DownsampledHeightGrid.Length);
    }

    [Fact]
    public async Task SimulatedSensor_ConnectTriggerDisconnectLifecycleWorks()
    {
        var evaluator = new MetrologyEvaluatorService();
        var archive = new ReportArchiveService(Path.Combine(Path.GetTempPath(), "ritab-test-scans"));
        var sensor = new SimulatedKeyenceSensorService(evaluator, archive);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sensor.TriggerAndAcquireAsync(new TriggerRequest()));

        var status = await sensor.ConnectAsync(new ConnectRequest("LJ-S320", "192.168.0.55", 24691));
        Assert.True(status.Connected);
        Assert.True(status.Ready);
        Assert.Equal("LJ-S320", sensor.HeadModel);

        var frame = await sensor.TriggerAndAcquireAsync(new TriggerRequest("LJ-S320", "RTB/TEST:01", 2));
        Assert.NotNull(sensor.LatestFrame);
        Assert.Equal(40 * 30, frame.DownsampledHeightGrid.Length);
        Assert.DoesNotContain("/", Path.GetFileName(Path.GetDirectoryName(frame.ArchivePaths!.DepthTiff)!));

        await sensor.DisconnectAsync();
        Assert.False(sensor.IsConnected);
    }

    [Fact]
    public void ReportArchive_SanitizesUnsafeSerialSegments()
    {
        var safe = ReportArchiveService.SanitizeSegment("../../weird:serial*name");
        Assert.DoesNotContain("..", safe);
        Assert.DoesNotContain("/", safe);
        Assert.DoesNotContain(":", safe);
    }
}
