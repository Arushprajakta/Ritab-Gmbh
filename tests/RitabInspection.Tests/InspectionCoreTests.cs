using RitabInspection.Core.Contracts;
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

    [Fact]
    public void MeshParser_ParsesBinaryStlAndNormalizesInchesToMm()
    {
        var bytes = new byte[84 + 50];
        Array.Copy(BitConverter.GetBytes(1u), 0, bytes, 80, 4);
        // 1 triangle spanning (0,0,0) -> (2,0,0) -> (2,1,0.5) inches
        void WriteFloat(int offset, float value) => Array.Copy(BitConverter.GetBytes(value), 0, bytes, offset, 4);
        WriteFloat(84 + 12, 0f); WriteFloat(84 + 16, 0f); WriteFloat(84 + 20, 0f);
        WriteFloat(84 + 24, 2f); WriteFloat(84 + 28, 0f); WriteFloat(84 + 32, 0f);
        WriteFloat(84 + 36, 2f); WriteFloat(84 + 40, 1f); WriteFloat(84 + 44, 0.5f);

        var mesh = MeshAndPointCloudParser.ParseStl(bytes, LengthUnit.Inches);
        var bbox = MeshAndPointCloudParser.ComputeBoundingBox(mesh.Vertices);

        Assert.Equal("STL_BINARY", mesh.FormatDetail);
        Assert.Single(mesh.Faces);
        Assert.NotNull(bbox);
        Assert.Equal(50.8, bbox!.LengthMm, precision: 2);
        Assert.Equal(25.4, bbox.WidthMm, precision: 2);
        Assert.Equal(12.7, bbox.ThicknessMm, precision: 2);
    }

    [Fact]
    public void MeshParser_ParsesObjAndAsciiPly()
    {
        const string obj = """
            v 0 0 0
            v 100 0 0
            v 100 50 0
            v 0 50 10
            f 1 2 3 4
            """;
        var objMesh = MeshAndPointCloudParser.ParseObj(obj, LengthUnit.Millimeters);
        Assert.Equal(2, objMesh.Faces.Count);
        var objBbox = MeshAndPointCloudParser.ComputeBoundingBox(objMesh.Vertices);
        Assert.Equal(100.0, objBbox!.LengthMm);

        const string ply = """
            ply
            format ascii 1.0
            element vertex 4
            property float x
            property float y
            property float z
            end_header
            0 0 0
            100 0 0
            100 50 25
            0 50 25
            """;
        var cloud = MeshAndPointCloudParser.ParsePly(System.Text.Encoding.ASCII.GetBytes(ply));
        Assert.Equal("PLY_ASCII", cloud.FormatDetail);
        Assert.Equal(4, cloud.Points.Count);
    }

    [Fact]
    public void PointCloudEngine_DetectsStepBlockLevels()
    {
        var pts = new List<PointXYZ>();
        for (var i = 0; i < 40; i++)
        {
            pts.Add(new PointXYZ(i, 0, 0f));
            pts.Add(new PointXYZ(i, 10, 6.35f));
            pts.Add(new PointXYZ(i, 20, 12.7f));
            pts.Add(new PointXYZ(i, 30, 19.05f));
        }

        var engine = new PointCloudInspectionEngine(new MetrologyEvaluatorService());
        var frame = engine.AnalyzeScanFrame(new ScanFrame3D(
            "4STEP",
            DateTimeOffset.UtcNow,
            new DeviceIdentity("TEST", "SN001", "ORBBEC", "Gemini335Lg"),
            LengthUnit.Millimeters,
            pts,
            SourceFormat: ".ply"));

        Assert.Equal(40 * 30, frame.DownsampledHeightGrid.Length);
        Assert.NotNull(frame.StepLevels);
        Assert.True(frame.StepLevels!.Count >= 4);
    }

    [Fact]
    public void MeshParser_Parses3mfOffDxfXyzAndGltf()
    {
        // .off mesh
        const string off = """
            OFF
            4 1 0
            0 0 0
            50 0 0
            50 25 0
            0 25 10
            4 0 1 2 3
            """;
        var offMesh = MeshAndPointCloudParser.ParseOff(off);
        Assert.Equal(2, offMesh.Faces.Count);
        Assert.Equal(50.0, MeshAndPointCloudParser.ComputeBoundingBox(offMesh.Vertices)!.LengthMm);

        // .xyz point cloud
        const string xyz = "0 0 0\n200 100 15\n";
        var xyzCloud = MeshAndPointCloudParser.ParseXyzText(xyz);
        Assert.Equal(2, xyzCloud.Points.Count);
        Assert.Equal(200.0, MeshAndPointCloudParser.ComputeBoundingBox(xyzCloud.Points)!.LengthMm);

        // .dxf entities (LINE + CIRCLE)
        const string dxf = "0\nSECTION\n2\nENTITIES\n0\nLINE\n10\n0\n20\n0\n11\n300\n21\n150\n0\nCIRCLE\n10\n150\n20\n75\n40\n20\n0\nENDSEC\n";
        var dxfBox = MeshAndPointCloudParser.ParseDxfBoundingBox(dxf);
        Assert.NotNull(dxfBox);
        Assert.Equal(300.0, dxfBox!.LengthMm);
        Assert.Equal(150.0, dxfBox.WidthMm);

        // .gltf accessor bounds
        const string gltf = """
            {"accessors":[{"min":[0,0,0],"max":[120,60,30],"count":8}],"meshes":[{"primitives":[{"attributes":{"POSITION":0}}]}]}
            """;
        var gltfBox = MeshAndPointCloudParser.ParseGltfBoundingBox(gltf);
        Assert.NotNull(gltfBox);
        Assert.Equal(120.0, gltfBox!.LengthMm);
        Assert.Equal(30.0, gltfBox.ThicknessMm);

        // .3mf ZIP archive with embedded unit="inch"
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("3D/3dmodel.model");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("""
                <model unit="inch">
                  <resources><object id="1"><mesh>
                    <vertices>
                      <vertex x="0" y="0" z="0"/>
                      <vertex x="2" y="0" z="0"/>
                      <vertex x="2" y="1" z="0.5"/>
                    </vertices>
                    <triangles><triangle v1="0" v2="1" v3="2"/></triangles>
                  </mesh></object></resources>
                </model>
                """);
        }
        var m3f = MeshAndPointCloudParser.Parse3mf(ms.ToArray());
        Assert.Equal("3MF(in)", m3f.FormatDetail);
        Assert.Equal(50.8, MeshAndPointCloudParser.ComputeBoundingBox(m3f.Vertices)!.LengthMm, precision: 2);
    }
}
