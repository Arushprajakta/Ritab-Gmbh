using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RitabInspection.Core.Contracts;

namespace RitabInspection.Core.Services;

/// <summary>
/// Zero-dependency pure C# parsers for Binary/ASCII STL, OBJ, 3MF, OFF, DXF, glTF/GLB,
/// ASCII/Binary PLY, XYZ/ASC/PTS, and CSV XYZ/matrix point clouds.
/// Normalizes all geometry to millimeters via <see cref="UnitConverter"/>.
/// </summary>
public static partial class MeshAndPointCloudParser
{
    [GeneratedRegex(@"vertex\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)", RegexOptions.IgnoreCase)]
    private static partial Regex AsciiStlVertexRegex();

    public sealed record ParsedMesh(
        List<Vector3> Vertices,
        List<TriangleFace> Faces,
        string FormatDetail);

    public sealed record ParsedPointCloud(
        List<PointXYZ> Points,
        int? GridWidth,
        int? GridHeight,
        string FormatDetail);

    public static ParsedMesh ParseStl(byte[] bytes, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        if (bytes.Length >= 84)
        {
            var triCount = BitConverter.ToUInt32(bytes, 80);
            var expectedSize = 84L + (triCount * 50L);
            if (bytes.Length == expectedSize)
            {
                return ParseBinaryStl(bytes, triCount, declaredUnit);
            }
        }

        var text = Encoding.UTF8.GetString(bytes);
        return ParseAsciiStl(text, declaredUnit);
    }

    public static ParsedMesh ParseStlFile(string path, LengthUnit declaredUnit = LengthUnit.Millimeters) =>
        ParseStl(File.ReadAllBytes(path), declaredUnit);

    public static ParsedMesh ParseBinaryStl(byte[] bytes, uint triCount, LengthUnit declaredUnit)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        var vertices = new List<Vector3>((int)Math.Min(triCount * 3L, 2_000_000L));
        var faces = new List<TriangleFace>((int)Math.Min(triCount, 1_000_000L));

        using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms);
        br.ReadBytes(80); // header
        br.ReadUInt32();  // triCount

        for (uint i = 0; i < triCount; i++)
        {
            br.ReadSingle(); br.ReadSingle(); br.ReadSingle(); // normal
            var baseIdx = vertices.Count;
            for (var v = 0; v < 3; v++)
            {
                var x = br.ReadSingle() * scale;
                var y = br.ReadSingle() * scale;
                var z = br.ReadSingle() * scale;
                vertices.Add(new Vector3(x, y, z));
            }
            faces.Add(new TriangleFace(baseIdx, baseIdx + 1, baseIdx + 2));
            br.ReadUInt16(); // attribute byte count
        }

        return new ParsedMesh(vertices, faces, "STL_BINARY");
    }

    public static ParsedMesh ParseAsciiStl(string text, LengthUnit declaredUnit)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        var vertices = new List<Vector3>();
        var faces = new List<TriangleFace>();

        foreach (Match match in AsciiStlVertexRegex().Matches(text))
        {
            if (TryParseFloat(match.Groups[1].Value, out var x) &&
                TryParseFloat(match.Groups[2].Value, out var y) &&
                TryParseFloat(match.Groups[3].Value, out var z))
            {
                vertices.Add(new Vector3(x * scale, y * scale, z * scale));
                if (vertices.Count % 3 == 0)
                {
                    var b = vertices.Count - 3;
                    faces.Add(new TriangleFace(b, b + 1, b + 2));
                }
            }
        }

        return new ParsedMesh(vertices, faces, "STL_ASCII");
    }

    public static ParsedMesh ParseObj(string text, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        var vertices = new List<Vector3>();
        var faces = new List<TriangleFace>();

        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            if (line.StartsWith("v ", StringComparison.Ordinal))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 4 &&
                    TryParseFloat(parts[1], out var x) &&
                    TryParseFloat(parts[2], out var y) &&
                    TryParseFloat(parts[3], out var z))
                {
                    vertices.Add(new Vector3(x * scale, y * scale, z * scale));
                }
            }
            else if (line.StartsWith("f ", StringComparison.Ordinal))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 4) continue;

                var indices = new List<int>(parts.Length - 1);
                for (var i = 1; i < parts.Length; i++)
                {
                    var token = parts[i].Split('/')[0];
                    if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
                        continue;
                    var resolved = idx < 0 ? vertices.Count + idx : idx - 1;
                    if (resolved >= 0 && resolved < vertices.Count)
                    {
                        indices.Add(resolved);
                    }
                }

                for (var i = 1; i + 1 < indices.Count; i++)
                {
                    faces.Add(new TriangleFace(indices[0], indices[i], indices[i + 1]));
                }
            }
        }

        return new ParsedMesh(vertices, faces, "OBJ");
    }

    public static ParsedMesh Parse3mf(byte[] bytes, LengthUnit fallbackUnit = LengthUnit.Millimeters)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

        var modelEntries = zip.Entries
            .Where(e => e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName.Length)
            .ToList();

        if (modelEntries.Count == 0)
            throw new InvalidDataException("Invalid 3MF archive: no '.model' XML entry found.");

        var vertices = new List<Vector3>();
        var faces = new List<TriangleFace>();
        var unitDetected = fallbackUnit;

        foreach (var entry in modelEntries)
        {
            using var es = entry.Open();
            var doc = XDocument.Load(es);
            var root = doc.Root;
            if (root is null) continue;

            var unitAttr = root.Attribute("unit")?.Value?.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(unitAttr))
            {
                unitDetected = unitAttr switch
                {
                    "inch" or "inches" => LengthUnit.Inches,
                    "meter" or "meters" => LengthUnit.Meters,
                    "millimeter" or "millimeters" => LengthUnit.Millimeters,
                    _ => unitDetected
                };
            }

            var scale = unitAttr switch
            {
                "centimeter" => 10f,
                "micron" or "micrometer" => 0.001f,
                "foot" => 304.8f,
                _ => UnitConverter.ToMillimetersFactor(unitDetected)
            };

            foreach (var meshElem in root.Descendants().Where(x => x.Name.LocalName == "mesh"))
            {
                var baseIdx = vertices.Count;
                var vertsElem = meshElem.Elements().FirstOrDefault(x => x.Name.LocalName == "vertices");
                if (vertsElem is not null)
                {
                    foreach (var v in vertsElem.Elements().Where(x => x.Name.LocalName == "vertex"))
                    {
                        if (TryParseFloat(v.Attribute("x")?.Value ?? "", out var x) &&
                            TryParseFloat(v.Attribute("y")?.Value ?? "", out var y) &&
                            TryParseFloat(v.Attribute("z")?.Value ?? "", out var z))
                        {
                            vertices.Add(new Vector3(x * scale, y * scale, z * scale));
                        }
                    }
                }

                var trisElem = meshElem.Elements().FirstOrDefault(x => x.Name.LocalName == "triangles");
                if (trisElem is not null)
                {
                    foreach (var t in trisElem.Elements().Where(x => x.Name.LocalName == "triangle"))
                    {
                        if (int.TryParse(t.Attribute("v1")?.Value, out var v1) &&
                            int.TryParse(t.Attribute("v2")?.Value, out var v2) &&
                            int.TryParse(t.Attribute("v3")?.Value, out var v3))
                        {
                            faces.Add(new TriangleFace(baseIdx + v1, baseIdx + v2, baseIdx + v3));
                        }
                    }
                }
            }
        }

        return new ParsedMesh(vertices, faces, $"3MF({UnitConverter.ShortLabel(unitDetected)})");
    }

    public static ParsedMesh ParseOff(string text, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('#')[0].Trim())
            .Where(l => l.Length > 0)
            .ToList();

        if (lines.Count < 2)
            throw new InvalidDataException("Invalid OFF file: too few lines.");

        var idx = 0;
        if (lines[0].StartsWith("OFF", StringComparison.OrdinalIgnoreCase))
        {
            idx = 1;
            // Handle "OFF 8 6 0" on a single line
            var firstParts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (firstParts.Length >= 3 && int.TryParse(firstParts[1], out _))
            {
                lines[0] = string.Join(' ', firstParts.Skip(1));
                idx = 0;
            }
        }

        var counts = lines[idx++].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (counts.Length < 2 || !int.TryParse(counts[0], out var vCount) || !int.TryParse(counts[1], out var fCount))
            throw new InvalidDataException("Invalid OFF header counts.");

        var vertices = new List<Vector3>(vCount);
        for (var i = 0; i < vCount && idx < lines.Count; i++, idx++)
        {
            var p = lines[idx].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 3 &&
                TryParseFloat(p[0], out var x) &&
                TryParseFloat(p[1], out var y) &&
                TryParseFloat(p[2], out var z))
            {
                vertices.Add(new Vector3(x * scale, y * scale, z * scale));
            }
        }

        var faces = new List<TriangleFace>(fCount);
        for (var i = 0; i < fCount && idx < lines.Count; i++, idx++)
        {
            var p = lines[idx].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 4 || !int.TryParse(p[0], out var n) || n < 3 || p.Length < n + 1) continue;

            var faceIdx = new List<int>(n);
            for (var k = 1; k <= n; k++)
            {
                if (int.TryParse(p[k], out var vi) && vi >= 0 && vi < vertices.Count)
                    faceIdx.Add(vi);
            }
            for (var k = 1; k + 1 < faceIdx.Count; k++)
            {
                faces.Add(new TriangleFace(faceIdx[0], faceIdx[k], faceIdx[k + 1]));
            }
        }

        return new ParsedMesh(vertices, faces, "OFF");
    }

    public static ParsedPointCloud ParseXyzText(string text, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        var points = new List<PointXYZ>();

        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("//", StringComparison.Ordinal)) continue;

            var parts = line.Split([' ', '\t', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;

            if (TryParseFloat(parts[0], out var x) &&
                TryParseFloat(parts[1], out var y) &&
                TryParseFloat(parts[2], out var z))
            {
                points.Add(new PointXYZ(x * scale, y * scale, z * scale));
            }
        }

        return new ParsedPointCloud(points, null, null, "XYZ_TEXT");
    }

    public static CadBoundingBox? ParseDxfBoundingBox(string text, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        var lines = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
        var count = 0;

        void Expand(double x, double y, double z)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y)) return;
            if (!double.IsFinite(z)) z = 0;
            x *= scale; y *= scale; z *= scale;
            if (x < minX) minX = x; if (x > maxX) maxX = x;
            if (y < minY) minY = y; if (y > maxY) maxY = y;
            if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            count++;
        }

        var inEntities = false;
        string currentEntity = "";
        double? cx = null, cy = null, cz = null, r = null;

        void FlushEntity()
        {
            if (currentEntity == "CIRCLE" && cx.HasValue && cy.HasValue && r.HasValue)
            {
                Expand(cx.Value - r.Value, cy.Value - r.Value, cz ?? 0);
                Expand(cx.Value + r.Value, cy.Value + r.Value, cz ?? 0);
            }
            else if (cx.HasValue && cy.HasValue)
            {
                Expand(cx.Value, cy.Value, cz ?? 0);
            }
            cx = cy = cz = r = null;
        }

        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            var code = lines[i].Trim();
            var value = lines[i + 1].Trim();

            if (code == "2" && value.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase))
            {
                inEntities = true;
                continue;
            }
            if (inEntities && code == "0" && value.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase))
            {
                FlushEntity();
                break;
            }
            if (!inEntities) continue;

            if (code == "0")
            {
                FlushEntity();
                currentEntity = value.ToUpperInvariant();
                continue;
            }

            if (currentEntity is "POINT" or "LINE" or "LWPOLYLINE" or "VERTEX" or "CIRCLE" or "ARC")
            {
                if (code == "10" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x10))
                {
                    if (currentEntity == "LWPOLYLINE" && cx.HasValue && cy.HasValue)
                    {
                        Expand(cx.Value, cy.Value, cz ?? 0);
                        cy = null;
                    }
                    cx = x10;
                }
                else if (code == "20" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y20))
                    cy = y20;
                else if (code == "30" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var z30))
                    cz = z30;
                else if (code == "11" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x11))
                {
                    if (cx.HasValue && cy.HasValue)
                    {
                        Expand(cx.Value, cy.Value, cz ?? 0);
                        cy = null;
                    }
                    cx = x11;
                }
                else if (code == "21" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y21))
                {
                    if (cx.HasValue) Expand(cx.Value, y21, cz ?? 0);
                    cx = null;
                }
                else if (code == "31" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var z31))
                    cz = z31;
                else if (code == "40" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var rad))
                    r = rad;
            }
        }

        return count == 0 ? null : new CadBoundingBox(minX, maxX, minY, maxY, minZ, maxZ, count);
    }

    public static CadBoundingBox? ParseGltfBoundingBox(string jsonText, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        using var doc = JsonDocument.Parse(jsonText);
        var root = doc.RootElement;
        if (!root.TryGetProperty("accessors", out var accessors) || !root.TryGetProperty("meshes", out var meshes))
            return null;

        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
        var found = 0;

        foreach (var mesh in meshes.EnumerateArray())
        {
            if (!mesh.TryGetProperty("primitives", out var primitives)) continue;
            foreach (var prim in primitives.EnumerateArray())
            {
                if (!prim.TryGetProperty("attributes", out var attrs) || !attrs.TryGetProperty("POSITION", out var posIdxElem))
                    continue;
                var idx = posIdxElem.GetInt32();
                if (idx < 0 || idx >= accessors.GetArrayLength()) continue;
                var acc = accessors[idx];
                if (!acc.TryGetProperty("min", out var mn) || !acc.TryGetProperty("max", out var mx)) continue;
                if (mn.GetArrayLength() < 3 || mx.GetArrayLength() < 3) continue;

                var lx = mn[0].GetDouble() * scale; var ly = mn[1].GetDouble() * scale; var lz = mn[2].GetDouble() * scale;
                var hx = mx[0].GetDouble() * scale; var hy = mx[1].GetDouble() * scale; var hz = mx[2].GetDouble() * scale;
                if (lx < minX) minX = lx; if (hx > maxX) maxX = hx;
                if (ly < minY) minY = ly; if (hy > maxY) maxY = hy;
                if (lz < minZ) minZ = lz; if (hz > maxZ) maxZ = hz;
                found += acc.TryGetProperty("count", out var c) ? c.GetInt32() : 2;
            }
        }

        return found == 0 ? null : new CadBoundingBox(minX, maxX, minY, maxY, minZ, maxZ, found);
    }

    public static CadBoundingBox? ParseGlbBoundingBox(byte[] bytes, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        if (bytes.Length < 20)
            throw new InvalidDataException("Invalid GLB file: header too short.");

        var magic = BitConverter.ToUInt32(bytes, 0);
        if (magic != 0x46546C67u) // "glTF"
            throw new InvalidDataException("Invalid GLB file: bad magic header.");

        var chunkLength = BitConverter.ToUInt32(bytes, 12);
        var chunkType = BitConverter.ToUInt32(bytes, 16);
        if (chunkType != 0x4E4F534Au || 20L + chunkLength > bytes.Length) // "JSON"
            throw new InvalidDataException("Invalid GLB file: missing JSON chunk.");

        var jsonText = Encoding.UTF8.GetString(bytes, 20, (int)chunkLength);
        return ParseGltfBoundingBox(jsonText, declaredUnit);
    }

    public static ParsedPointCloud ParsePly(byte[] bytes, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        var headerEndOffset = FindPlyHeaderEnd(bytes, out var headerText);
        if (headerEndOffset < 0)
        {
            throw new InvalidDataException("Invalid PLY file: missing 'end_header'.");
        }

        var isBinaryLe = false;
        var isBinaryBe = false;
        var vertexCount = 0;
        var inVertexElement = false;
        var vertexProps = new List<(string Name, string Type)>();

        foreach (var rawLine in headerText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("format ", StringComparison.OrdinalIgnoreCase))
            {
                if (line.Contains("binary_little_endian", StringComparison.OrdinalIgnoreCase)) isBinaryLe = true;
                else if (line.Contains("binary_big_endian", StringComparison.OrdinalIgnoreCase)) isBinaryBe = true;
            }
            else if (line.StartsWith("element ", StringComparison.OrdinalIgnoreCase))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                inVertexElement = p.Length >= 3 && p[1].Equals("vertex", StringComparison.OrdinalIgnoreCase);
                if (inVertexElement && int.TryParse(p[2], out var vc))
                {
                    vertexCount = vc;
                }
            }
            else if (inVertexElement && line.StartsWith("property ", StringComparison.OrdinalIgnoreCase))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 3 && !p[1].Equals("list", StringComparison.OrdinalIgnoreCase))
                {
                    vertexProps.Add((p[2].ToLowerInvariant(), p[1].ToLowerInvariant()));
                }
            }
        }

        if (isBinaryBe)
        {
            throw new NotSupportedException("PLY binary_big_endian is not supported yet; export as binary_little_endian or ASCII PLY.");
        }

        if (isBinaryLe)
        {
            return ParseBinaryLittleEndianPly(bytes, headerEndOffset, vertexCount, vertexProps, scale);
        }

        var bodyText = Encoding.ASCII.GetString(bytes, headerEndOffset, bytes.Length - headerEndOffset);
        return ParseAsciiPlyBody(bodyText, vertexCount, vertexProps, scale);
    }

    public static ParsedPointCloud ParseCsvAuto(string csvText, LengthUnit declaredUnit = LengthUnit.Millimeters)
    {
        var scale = UnitConverter.ToMillimetersFactor(declaredUnit);
        var rows = new List<float[]>();

        foreach (var rawLine in csvText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#' || char.IsLetter(line[0])) continue;

            var parts = line.Split([',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var vals = new List<float>(parts.Length);
            foreach (var part in parts)
            {
                if (TryParseFloat(part.Trim(), out var v)) vals.Add(v);
            }
            if (vals.Count > 0) rows.Add([.. vals]);
        }

        if (rows.Count == 0)
        {
            return new ParsedPointCloud([], null, null, "CSV_EMPTY");
        }

        // If every row has exactly 3 columns and >= 4 rows, treat as XYZ point cloud list
        var isXyzList = rows.Count >= 4 && rows[0].Length == 3 && rows.Take(Math.Min(20, rows.Count)).All(r => r.Length == 3);
        if (isXyzList)
        {
            var pts = new List<PointXYZ>(rows.Count);
            foreach (var r in rows)
            {
                pts.Add(new PointXYZ(r[0] * scale, r[1] * scale, r[2] * scale));
            }
            return new ParsedPointCloud(pts, null, null, "CSV_XYZ");
        }

        // Otherwise treat as 2D Z-height matrix (index X/Y mapped to unit mm cells, Z scaled)
        var gh = rows.Count;
        var gw = rows[0].Length;
        var points = new List<PointXYZ>(gw * gh);
        for (var r = 0; r < gh; r++)
        {
            var row = rows[r];
            for (var c = 0; c < gw; c++)
            {
                var z = (c < row.Length ? row[c] : 0f) * scale;
                points.Add(new PointXYZ(c * scale, r * scale, z));
            }
        }
        return new ParsedPointCloud(points, gw, gh, "CSV_MATRIX");
    }

    public static CadBoundingBox? ComputeBoundingBox(IEnumerable<Vector3> vertices)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
        var count = 0;

        foreach (var v in vertices)
        {
            if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z)) continue;
            if (v.X < minX) minX = v.X; if (v.X > maxX) maxX = v.X;
            if (v.Y < minY) minY = v.Y; if (v.Y > maxY) maxY = v.Y;
            if (v.Z < minZ) minZ = v.Z; if (v.Z > maxZ) maxZ = v.Z;
            count++;
        }

        return count == 0 ? null : new CadBoundingBox(minX, maxX, minY, maxY, minZ, maxZ, count);
    }

    public static CadBoundingBox? ComputeBoundingBox(IEnumerable<PointXYZ> points)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
        var count = 0;

        foreach (var p in points)
        {
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) continue;
            if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
            if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
            count++;
        }

        return count == 0 ? null : new CadBoundingBox(minX, maxX, minY, maxY, minZ, maxZ, count);
    }

    private static ParsedPointCloud ParseAsciiPlyBody(
        string body,
        int expectedVertexCount,
        List<(string Name, string Type)> props,
        float scale)
    {
        var ix = props.FindIndex(p => p.Name == "x");
        var iy = props.FindIndex(p => p.Name == "y");
        var iz = props.FindIndex(p => p.Name == "z");
        if (ix < 0) ix = 0;
        if (iy < 0) iy = 1;
        if (iz < 0) iz = 2;

        var points = new List<PointXYZ>(expectedVertexCount > 0 ? Math.Min(expectedVertexCount, 500_000) : 1024);
        var limit = expectedVertexCount > 0 ? expectedVertexCount : int.MaxValue;

        foreach (var rawLine in body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (points.Count >= limit) break;
            var parts = rawLine.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= Math.Max(ix, Math.Max(iy, iz))) continue;

            if (TryParseFloat(parts[ix], out var x) &&
                TryParseFloat(parts[iy], out var y) &&
                TryParseFloat(parts[iz], out var z))
            {
                points.Add(new PointXYZ(x * scale, y * scale, z * scale));
            }
        }

        return new ParsedPointCloud(points, null, null, "PLY_ASCII");
    }

    private static ParsedPointCloud ParseBinaryLittleEndianPly(
        byte[] bytes,
        int offset,
        int vertexCount,
        List<(string Name, string Type)> props,
        float scale)
    {
        var ix = props.FindIndex(p => p.Name == "x");
        var iy = props.FindIndex(p => p.Name == "y");
        var iz = props.FindIndex(p => p.Name == "z");
        if (ix < 0 || iy < 0 || iz < 0 || vertexCount <= 0)
        {
            throw new InvalidDataException("Binary PLY header is missing vertex x/y/z float properties.");
        }

        var stride = props.Sum(p => PlyPropertySize(p.Type));
        var propOffsets = new int[props.Count];
        var acc = 0;
        for (var i = 0; i < props.Count; i++)
        {
            propOffsets[i] = acc;
            acc += PlyPropertySize(props[i].Type);
        }

        var points = new List<PointXYZ>(Math.Min(vertexCount, 500_000));
        var maxRead = Math.Min(vertexCount, (bytes.Length - offset) / Math.Max(1, stride));

        for (var v = 0; v < maxRead; v++)
        {
            var baseOff = offset + v * stride;
            var x = ReadPlyFloat(bytes, baseOff + propOffsets[ix], props[ix].Type) * scale;
            var y = ReadPlyFloat(bytes, baseOff + propOffsets[iy], props[iy].Type) * scale;
            var z = ReadPlyFloat(bytes, baseOff + propOffsets[iz], props[iz].Type) * scale;
            if (float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z))
            {
                points.Add(new PointXYZ(x, y, z));
            }
        }

        return new ParsedPointCloud(points, null, null, "PLY_BINARY_LE");
    }

    private static int FindPlyHeaderEnd(byte[] bytes, out string headerText)
    {
        var marker = Encoding.ASCII.GetBytes("end_header");
        var maxScan = Math.Min(bytes.Length, 16_384);
        for (var i = 0; i <= maxScan - marker.Length; i++)
        {
            var match = true;
            for (var j = 0; j < marker.Length; j++)
            {
                if (bytes[i + j] != marker[j]) { match = false; break; }
            }
            if (!match) continue;

            var end = i + marker.Length;
            while (end < bytes.Length && (bytes[end] == '\r' || bytes[end] == '\n'))
            {
                end++;
            }
            headerText = Encoding.ASCII.GetString(bytes, 0, i);
            return end;
        }

        headerText = string.Empty;
        return -1;
    }

    private static int PlyPropertySize(string type) => type switch
    {
        "char" or "uchar" or "int8" or "uint8" => 1,
        "short" or "ushort" or "int16" or "uint16" => 2,
        "int" or "uint" or "int32" or "uint32" or "float" or "float32" => 4,
        "double" or "float64" => 8,
        _ => 4
    };

    private static float ReadPlyFloat(byte[] bytes, int offset, string type) => type switch
    {
        "double" or "float64" => (float)BitConverter.ToDouble(bytes, offset),
        "int" or "int32" => BitConverter.ToInt32(bytes, offset),
        "uint" or "uint32" => BitConverter.ToUInt32(bytes, offset),
        "short" or "int16" => BitConverter.ToInt16(bytes, offset),
        "ushort" or "uint16" => BitConverter.ToUInt16(bytes, offset),
        "char" or "int8" => (sbyte)bytes[offset],
        "uchar" or "uint8" => bytes[offset],
        _ => BitConverter.ToSingle(bytes, offset)
    };

    private static bool TryParseFloat(string s, out float value) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
}
