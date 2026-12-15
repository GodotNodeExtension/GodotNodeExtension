namespace GodotNodeExtension.Component.GodotChart.Geo;

using System;
using System.Collections.Generic;
using System.Text.Json;

/// <summary>
/// Reads <b>TopoJSON</b> into <see cref="GeoFeature"/> values: the topology-preserving form of GeoJSON, where a
/// shared boundary is stored once as an <i>arc</i> and every object refers to it by index.
/// <para>
/// The conversion is the whole of it. A document's arcs are decoded - positions are delta-encoded and quantised
/// when the document carries a <c>transform</c>, an arc is shared by every object that names it, and a negative
/// index means "that arc, reversed" - and each object's geometry is assembled from them into the rings, lines and
/// points the rest of the library already draws. So a page reads a <c>.topojson</c> file with the same call as a
/// <c>.geojson</c> one (<see cref="GeoJsonReader.ParseFile"/>), and a row joins to it by <c>id</c> or by the
/// <c>name</c> property exactly as it does to GeoJSON.
/// </para>
/// <para>
/// What it does not do: it does not keep the topology itself - no shared-boundary repair, no simplification - and
/// it does not lay objects over one another, so a document whose objects overlap becomes features that overlap.
/// </para>
/// </summary>
internal static class TopoJsonReader
{
    /// <summary>Whether a parsed document is a Topology; nothing else decides how a file is read.</summary>
    /// <param name="root">Root of the document.</param>
    /// <returns>True for a TopoJSON document.</returns>
    internal static bool IsTopology(JsonElement root)
        => root.ValueKind == JsonValueKind.Object
           && root.TryGetProperty("type", out var type)
           && type.ValueKind == JsonValueKind.String
           && string.Equals(type.GetString(), "Topology", StringComparison.Ordinal);

    /// <summary>Convert a Topology into features, collecting what could not be read.</summary>
    /// <param name="root">Root of the Topology document.</param>
    /// <param name="issues">Collection that receives one line per problem found, or null to discard them.</param>
    /// <returns>The features, in object order (and, inside an object, in geometry order).</returns>
    internal static List<GeoFeature> Convert(JsonElement root, ICollection<string>? issues)
    {
        var quantise = Quantise.Of(root, issues);
        var arcs = ReadArcs(root, quantise, issues);
        var features = new List<GeoFeature>();

        if (!root.TryGetProperty("objects", out var objects) || objects.ValueKind != JsonValueKind.Object)
        {
            issues?.Add("Topology without an objects object");
            return features;
        }

        foreach (var entry in objects.EnumerateObject())
            AddObject(features, entry.Name, entry.Value, arcs, quantise, issues);

        return features;
    }

    // ── The document ───────────────────────────────────────────

    /// <summary>
    /// Walk one object of <c>objects</c> - or one member of a <c>GeometryCollection</c> - into features. A
    /// collection is flattened (its members carry their own properties), so a Topology of regions reads exactly
    /// like the GeoJSON file it was made from.
    /// </summary>
    private static void AddObject(List<GeoFeature> features, string? nameFallback, JsonElement geometry,
                                  List<IReadOnlyList<GeoPoint>> arcs, Quantise quantise, ICollection<string>? issues)
    {
        if (geometry.ValueKind == JsonValueKind.Null) return;

        string? type = TypeOf(geometry);
        if (type is null)
        {
            issues?.Add("an object without a type");
            return;
        }

        if (string.Equals(type, "GeometryCollection", StringComparison.Ordinal))
        {
            if (!geometry.TryGetProperty("geometries", out var members) || members.ValueKind != JsonValueKind.Array)
            {
                issues?.Add("a GeometryCollection without a geometries array");
                return;
            }
            // The collection's own key names nothing: each member is its own region (its id or name is its key).
            foreach (var member in members.EnumerateArray())
                AddObject(features, null, member, arcs, quantise, issues);
            return;
        }

        var built = Build(geometry, type, arcs, quantise, issues);
        if (built is null) return;

        var properties = ReadProperties(geometry, issues);
        string? name = properties.TryGetValue("name", out object? named) ? GeoJsonReader.KeyText(named) : null;
        // A single-geometry object is named by its key ("land" is how such a document calls its one object).
        string? id = geometry.TryGetProperty("id", out var idElement) ? GeoJsonReader.ReadId(idElement) : null;
        features.Add(new GeoFeature(id ?? nameFallback, name, built, properties));
    }

    /// <summary>The geometry of one object, in the shapes the library draws, or null when it cannot be read.</summary>
    private static GeoGeometry? Build(JsonElement geometry, string type, List<IReadOnlyList<GeoPoint>> arcs,
                                      Quantise quantise, ICollection<string>? issues)
    {
        switch (type)
        {
            case "Point":
            case "MultiPoint":
            {
                var points = ReadPositions(geometry, quantise, issues, type);
                if (points.Count == 0) return null;
                var parts = new List<GeoRing>(points.Count);
                foreach (var point in points) parts.Add(new GeoRing([point], false));
                return new GeoGeometry(GeoShapeKind.Point, parts);
            }

            case "LineString":
            case "MultiLineString":
            {
                if (!TryArcs(geometry, out var arcList))
                {
                    issues?.Add($"{type}: arcs must be an array of arc indices");
                    return null;
                }
                var lines = new List<GeoRing>();
                bool multipleLines = string.Equals(type, "MultiLineString", StringComparison.Ordinal);
                var linesToRead = multipleLines ? ArcArrays(arcList) : [arcList];
                foreach (var lineArcs in linesToRead)
                {
                    var points = ReadArcPath(lineArcs, arcs, issues, type);
                    if (points.Count < 2)
                    {
                        issues?.Add($"{type}: a line needs at least two points, {points.Count} found");
                        continue;
                    }
                    lines.Add(new GeoRing(points, false));
                }
                return lines.Count == 0 ? null : new GeoGeometry(GeoShapeKind.LineString, lines);
            }

            case "Polygon":
            case "MultiPolygon":
            {
                if (!TryArcs(geometry, out var arcList))
                {
                    issues?.Add($"{type}: arcs must be an array of arc indices");
                    return null;
                }
                bool multiple = string.Equals(type, "MultiPolygon", StringComparison.Ordinal);
                var polygons = multiple ? ArcArrays(arcList) : [arcList];
                var parts = new List<GeoRing>();
                foreach (var polygon in polygons) parts.AddRange(ReadPolygon(polygon, arcs, issues, type));
                if (parts.Count == 0) return null;
                return new GeoGeometry(multiple ? GeoShapeKind.MultiPolygon : GeoShapeKind.Polygon, parts);
            }

            default:
                issues?.Add($"unsupported TopoJSON type '{type}'");
                return null;
        }
    }

    /// <summary>
    /// The rings of one polygon: the first one is its outer ring, the rest are its holes. A polygon whose
    /// outer ring cannot be read is skipped as a whole, so a later ring is never promoted to outer.
    /// </summary>
    private static List<GeoRing> ReadPolygon(JsonElement ringsElement, List<IReadOnlyList<GeoPoint>> arcs,
                                             ICollection<string>? issues, string where)
    {
        var rings = new List<GeoRing>();
        if (ringsElement.ValueKind != JsonValueKind.Array)
        {
            issues?.Add($"{where}: a polygon needs an array of arcs");
            return rings;
        }

        int index = 0;
        bool hasOuter = false;
        foreach (var ring in ringsElement.EnumerateArray())
        {
            int ringIndex = index++;
            var points = ReadArcPath(ring, arcs, issues, where);
            if (points.Count < 3)
            {
                issues?.Add($"{where}: a ring needs at least three points, {points.Count} found");
                if (ringIndex == 0) return [];
                continue;
            }
            if (ringIndex == 0) hasOuter = true;
            rings.Add(new GeoRing(points, ringIndex > 0));
        }
        return hasOuter ? rings : [];
    }

    /// <summary>
    /// One ring or line from its arc indices: a negative index is that arc reversed (<c>~i == -i - 1</c>), and
    /// the point two arcs share is written into the path once.
    /// </summary>
    private static List<GeoPoint> ReadArcPath(JsonElement indices, List<IReadOnlyList<GeoPoint>> arcs,
                                              ICollection<string>? issues, string where)
    {
        var points = new List<GeoPoint>();
        if (indices.ValueKind != JsonValueKind.Array) return points;

        foreach (var element in indices.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out int index))
            {
                issues?.Add($"{where}: an arc index must be a whole number");
                continue;
            }

            bool reversed = index < 0;
            if (reversed) index = ~index;
            if (index >= arcs.Count)
            {
                issues?.Add($"{where}: arc {index} does not exist ({arcs.Count} in the document)");
                continue;
            }
            Append(points, arcs[index], reversed);
        }
        return points;
    }

    /// <summary>Append one arc to a path, skipping the end it shares with the path so far.</summary>
    private static void Append(List<GeoPoint> points, IReadOnlyList<GeoPoint> arc, bool reversed)
    {
        if (reversed)
        {
            for (int i = arc.Count - 1; i >= 0; i--)
            {
                if (i == arc.Count - 1 && points.Count > 0) continue;
                points.Add(arc[i]);
            }
            return;
        }

        for (int i = 0; i < arc.Count; i++)
        {
            if (i == 0 && points.Count > 0) continue;
            points.Add(arc[i]);
        }
    }

    /// <summary>The document's arc table, decoded into frame coordinates.</summary>
    private static List<IReadOnlyList<GeoPoint>> ReadArcs(JsonElement root, Quantise quantise,
                                                          ICollection<string>? issues)
    {
        var arcs = new List<IReadOnlyList<GeoPoint>>();
        if (!root.TryGetProperty("arcs", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            issues?.Add("Topology without an arcs array");
            return arcs;
        }

        int index = 0;
        foreach (var arc in array.EnumerateArray())
            arcs.Add(DecodeArc(arc, quantise, issues, $"arc {index++}"));
        return arcs;
    }

    /// <summary>One arc: positions are deltas of the previous one (absolute in an unquantised document).</summary>
    private static List<GeoPoint> DecodeArc(JsonElement arc, Quantise quantise, ICollection<string>? issues,
                                            string where)
    {
        var points = new List<GeoPoint>();
        if (arc.ValueKind != JsonValueKind.Array)
        {
            issues?.Add($"{where}: an arc must be an array of positions");
            return points;
        }

        double x = 0, y = 0;
        foreach (var position in arc.EnumerateArray())
        {
            var delta = ReadPair(position, issues, where);
            if (delta is null) continue;
            if (quantise.Scaled)
            {
                x += delta.Value.X;
                y += delta.Value.Y;
            }
            else
            {
                x = delta.Value.X;
                y = delta.Value.Y;
            }
            points.Add(quantise.Point(x, y));
        }
        return points;
    }

    /// <summary><c>coordinates</c> of a point or multi point: a list of <c>[x, y]</c> pairs.</summary>
    private static List<GeoPoint> ReadPositions(JsonElement geometry, Quantise quantise, ICollection<string>? issues,
                                               string where)
    {
        var points = new List<GeoPoint>();
        if (!geometry.TryGetProperty("coordinates", out var coordinates)
            || coordinates.ValueKind != JsonValueKind.Array)
        {
            issues?.Add($"{where}: a point needs coordinates");
            return points;
        }

        // A Point is one pair, a MultiPoint a list of them: the first element tells which.
        bool nested = coordinates.GetArrayLength() > 0
                      && coordinates[0].ValueKind == JsonValueKind.Array;
        if (!nested)
        {
            var single = ReadPair(coordinates, issues, where);
            if (single is not null) points.Add(quantise.Point(single.Value.X, single.Value.Y));
            return points;
        }

        foreach (var element in coordinates.EnumerateArray())
        {
            var pair = ReadPair(element, issues, where);
            if (pair is not null) points.Add(quantise.Point(pair.Value.X, pair.Value.Y));
        }
        return points;
    }

    /// <summary>Read <c>[x, y]</c>, or null (with a note) when it is not two finite numbers.</summary>
    private static (double X, double Y)? ReadPair(JsonElement element, ICollection<string>? issues, string where)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() < 2)
        {
            issues?.Add($"{where}: a position needs two numbers");
            return null;
        }

        double x = ReadNumber(element[0]);
        double y = ReadNumber(element[1]);
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            issues?.Add($"{where}: a position is not a finite number");
            return null;
        }
        return (x, y);
    }

    private static double ReadNumber(JsonElement element)
        => element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out double value)
            ? value
            : double.NaN;

    /// <summary>The <c>type</c> of an object, or null when it has none.</summary>
    private static string? TypeOf(JsonElement geometry)
        => geometry.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
            ? type.GetString()
            : null;

    /// <summary>The object's <c>arcs</c> member, when it has one.</summary>
    private static bool TryArcs(JsonElement geometry, out JsonElement arcs)
        => geometry.TryGetProperty("arcs", out arcs) && arcs.ValueKind == JsonValueKind.Array;

    /// <summary>The elements of an <c>arcs</c> member, one array per line or per polygon.</summary>
    private static List<JsonElement> ArcArrays(JsonElement arcs)
    {
        var list = new List<JsonElement>(arcs.GetArrayLength());
        foreach (var element in arcs.EnumerateArray()) list.Add(element);
        return list;
    }

    /// <summary>The object's properties, read the way the GeoJSON reader reads them.</summary>
    private static Dictionary<string, object?> ReadProperties(JsonElement geometry, ICollection<string>? issues)
    {
        var properties = new Dictionary<string, object?>();
        if (!geometry.TryGetProperty("properties", out var source) || source.ValueKind != JsonValueKind.Object)
            return properties;

        foreach (var entry in source.EnumerateObject())
            properties[entry.Name] = GeoJsonReader.ReadProperty(entry.Value, issues);
        return properties;
    }

    /// <summary>
    /// A document's quantising transform: positions are stored as integers and read back as
    /// <c>translate + scale * value</c>. A document without one stores frame coordinates as they are.
    /// </summary>
    private readonly record struct Quantise(bool Scaled, double ScaleX, double ScaleY, double MoveX, double MoveY)
    {
        /// <summary>Read the transform, or the identity when the document has none.</summary>
        internal static Quantise Of(JsonElement root, ICollection<string>? issues)
        {
            if (!root.TryGetProperty("transform", out var transform) || transform.ValueKind != JsonValueKind.Object)
                return default;

            if (!transform.TryGetProperty("scale", out var scale) || scale.ValueKind != JsonValueKind.Array
                || scale.GetArrayLength() < 2
                || !transform.TryGetProperty("translate", out var move) || move.ValueKind != JsonValueKind.Array
                || move.GetArrayLength() < 2)
            {
                issues?.Add("transform without a scale and a translate of two numbers");
                return default;
            }

            double scaleX = ReadNumber(scale[0]);
            double scaleY = ReadNumber(scale[1]);
            double moveX = ReadNumber(move[0]);
            double moveY = ReadNumber(move[1]);
            if (!double.IsFinite(scaleX) || !double.IsFinite(scaleY)
                || !double.IsFinite(moveX) || !double.IsFinite(moveY))
            {
                issues?.Add("transform holds a value that is not a finite number");
                return default;
            }
            return new Quantise(true, scaleX, scaleY, moveX, moveY);
        }

        /// <summary>Frame coordinates of a stored pair.</summary>
        internal GeoPoint Point(double x, double y)
            => Scaled ? new GeoPoint(MoveX + (ScaleX * x), MoveY + (ScaleY * y)) : new GeoPoint(x, y);
    }
}
