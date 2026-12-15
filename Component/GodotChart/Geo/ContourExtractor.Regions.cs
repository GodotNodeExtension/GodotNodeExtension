namespace GodotNodeExtension.Component.GodotChart.Geo;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// The banded half of the contour extractor: the region of a field at or above a level, as closed rings. What a
/// banded map fills, it fills with these - see <see cref="Regions"/>.
/// </summary>
public static partial class ContourExtractor
{
    /// <summary>
    /// The region of the field at or above a level, as closed rings in frame coordinates.
    /// </summary>
    /// <remarks>
    /// These rings are what a banded map fills: a class is the region above its lower break, and painting the
    /// classes from the lowest break upwards leaves flat colour bands whose edges are the isolines themselves.
    /// Because the edges are geometry, they come out as vector edges - a raster of the same map would round every
    /// one of them to its own pixels.
    /// <para>
    /// An outer ring and a hole come back wound opposite ways, so filling all of the rings into one path paints the
    /// region and leaves its holes empty (a fill uses the non-zero rule, see <c>ICanvas2D.Fill</c>). A region that
    /// reaches the edge of the domain is closed along that edge: the field ends somewhere, and what lies beyond it
    /// is not part of the region.
    /// </para>
    /// </remarks>
    /// <param name="field">Field to read.</param>
    /// <param name="level">Value a point of the region is at or above.</param>
    /// <param name="resolution">Samples per axis; the cost is <c>resolution²</c> field samples plus one segment per
    /// grid cell that straddles the level.</param>
    public static IReadOnlyList<IReadOnlyList<Vector2>> Regions(IScalarField field, double level,
                                                               int resolution = DefaultResolution)
    {
        ArgumentNullException.ThrowIfNull(field);
        var (grid, columns, rows, stepX, stepY) = Sample(field, resolution);
        if (columns < 2 || rows < 2 || !(field.Domain.Size.X > 0f) || !(field.Domain.Size.Y > 0f)) return [];

        // The grid is padded with one ring of cells below the level: a region that reaches the domain's edge is
        // then closed inside the grid, and every chain comes back as a whole ring instead of an open one the
        // caller would have to close along the edge itself.
        double below = level - (Math.Abs(level) * 1e-9) - 1e-9;
        int width = columns + 2;
        int height = rows + 2;
        var values = new double[width * height];
        var above = new bool[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool inDomain = x > 0 && y > 0 && x <= columns && y <= rows;
                double value = inDomain ? grid[((y - 1) * columns) + (x - 1)] : below;
                if (!double.IsFinite(value)) value = below;   // a hole belongs to no region
                values[(y * width) + x] = value;
                above[(y * width) + x] = value >= level;
            }
        }

        // Every crossing is keyed by the grid edge it sits on, which is what makes the stitching exact: the two
        // cells sharing an edge produce the same key, and no floating-point comparison decides how rings join.
        var points = new Dictionary<long, Vector2>();
        var segments = new List<(long A, long B)>();

        for (int y = 0; y < height - 1; y++)
        {
            for (int x = 0; x < width - 1; x++)
            {
                bool bl = above[(y * width) + x];
                bool br = above[(y * width) + x + 1];
                bool tl = above[((y + 1) * width) + x];
                bool tr = above[((y + 1) * width) + x + 1];
                if (bl == br && br == tl && tl == tr) continue;   // the cell lies wholly on one side

                // The crossings on the four edges, each present only when that edge straddles the level.
                var crossings = new List<long>(4);
                if (bl != br) crossings.Add(EdgeOf(y, x, vertical: false));
                if (tl != tr) crossings.Add(EdgeOf(y + 1, x, vertical: false));
                if (bl != tl) crossings.Add(EdgeOf(y, x, vertical: true));
                if (br != tr) crossings.Add(EdgeOf(y, x + 1, vertical: true));

                foreach (long key in crossings)
                {
                    if (points.ContainsKey(key)) continue;
                    var (ax, ay, bx, by) = EdgeEnds(key, field.Domain, stepX, stepY);
                    double valueA = values[ValueIndexAt(key, second: false, width)];
                    double valueB = values[ValueIndexAt(key, second: true, width)];
                    double t = valueB.Equals(valueA) ? 0.0 : (level - valueA) / (valueB - valueA);
                    var crossing = new Vector2((float)(ax + ((bx - ax) * t)), (float)(ay + ((by - ay) * t)));

                    // A crossing on an edge of the padded ring is clamped onto the domain: the padding is there to
                    // close a region, not to extend it - the field ends at its own edge, so the region does too.
                    points[key] = crossing.Clamp(field.Domain.Position, field.Domain.End);
                }

                double center = (values[(y * width) + x] + values[(y * width) + x + 1]
                                 + values[((y + 1) * width) + x] + values[((y + 1) * width) + x + 1]) * 0.25;
                int count = CellConnections(bl, br, tr, tl, center >= level, out var first, out var second);
                if (count > 0) AddRegionSegment(segments, first, y, x);
                if (count > 1) AddRegionSegment(segments, second, y, x);
            }
        }

        if (segments.Count == 0) return [];

        // Each crossing is shared by exactly two segments, so the segments form closed rings: a ring is a walk
        // that comes back to the crossing it started from.
        var at = new Dictionary<long, List<int>>();
        for (int i = 0; i < segments.Count; i++)
        {
            foreach (long key in new[] { segments[i].A, segments[i].B })
            {
                if (!at.TryGetValue(key, out var list)) { list = []; at[key] = list; }
                list.Add(i);
            }
        }

        var rings = new List<List<Vector2>>();
        var used = new bool[segments.Count];
        for (int start = 0; start < segments.Count; start++)
        {
            if (used[start]) continue;

            var keys = new List<long> { segments[start].A };
            int current = start;
            long node = segments[start].A;
            bool closed = false;
            while (true)
            {
                used[current] = true;
                node = segments[current].A == node ? segments[current].B : segments[current].A;
                if (node == keys[0]) { closed = true; break; }
                keys.Add(node);

                var both = at[node];
                int next = both[0] == current ? both[1] : both[0];
                if (used[next]) break;   // a chain that never closed: dropped rather than half drawn
                current = next;
            }

            if (!closed || keys.Count < 3) continue;
            var ring = new List<Vector2>(keys.Count);
            foreach (long key in keys) ring.Add(points[key]);
            rings.Add(ring);
        }

        // The winding is what makes a hole a hole: the region above the level is wound counter-clockwise
        // (positive signed area) and a ring whose inside is below the level is wound the other way. The
        // stitching direction depends on the cell pairing, so orient by the resulting signed area instead of
        // assuming the walk happened to start in one direction.
        var oriented = new List<IReadOnlyList<Vector2>>(rings.Count);
        foreach (var ring in rings)
        {
            bool insideAbove = KeepsAbove(field, level, ring, stepX, stepY);
            double area = SignedArea(ring);
            if (area > 0.0 != insideAbove) ring.Reverse();
            oriented.Add(ring);
        }
        return oriented;
    }

    /// <summary>Add one ring segment between two edges of the cell at (x, y).</summary>
    private static void AddRegionSegment(List<(long A, long B)> segments,
                                         (CellEdge A, CellEdge B) pair, int y, int x)
        => segments.Add((EdgeKey(pair.A, y, x), EdgeKey(pair.B, y, x)));

    /// <summary>The key of one edge of the cell at (x, y).</summary>
    private static long EdgeKey(CellEdge edge, int y, int x)
        => edge switch
        {
            CellEdge.Bottom => EdgeOf(y, x, vertical: false),
            CellEdge.Top => EdgeOf(y + 1, x, vertical: false),
            CellEdge.Left => EdgeOf(y, x, vertical: true),
            _ => EdgeOf(y, x + 1, vertical: true),
        };

    /// <summary>Key of a grid edge: the horizontal one below the cell at (x, y), or that cell's left edge.</summary>
    private static long EdgeOf(int y, int x, bool vertical) => ((long)y << 32) | ((long)x << 1) | (vertical ? 1L : 0L);

    /// <summary>The two corners of a keyed edge, as frame coordinates. The padding sits one step outside.</summary>
    private static (double AX, double AY, double BX, double BY) EdgeEnds(
        long key, Rect2 domain, double stepX, double stepY)
    {
        int y = (int)(key >> 32);
        int x = (int)((key >> 1) & 0x7FFFFFFF);
        double x0 = domain.Position.X + ((x - 1) * stepX);
        double y0 = domain.Position.Y + ((y - 1) * stepY);
        return (key & 1L) != 0L ? (x0, y0, x0, y0 + stepY) : (x0, y0, x0 + stepX, y0);
    }

    /// <summary>Index in the padded value grid of one end of a keyed edge.</summary>
    private static int ValueIndexAt(long key, bool second, int width)
    {
        int y = (int)(key >> 32);
        int x = (int)((key >> 1) & 0x7FFFFFFF);
        int index = (y * width) + x;
        if (!second) return index;
        return index + (((key & 1L) != 0L) ? width : 1);
    }

    /// <summary>The signed shoelace area of a ring: positive when its walk is counter-clockwise.</summary>
    private static double SignedArea(List<Vector2> ring)
    {
        double area = 0.0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            area += ((double)ring[j].X * ring[i].Y) - ((double)ring[i].X * ring[j].Y);
        return area / 2.0;
    }

    /// <summary>
    /// Whether the side a ring keeps is at or above the level, read where it is certain: a hair to the right of
    /// the ring's leftmost corner, which is inside the ring whatever its shape.
    /// </summary>
    private static bool KeepsAbove(IScalarField field, double level, List<Vector2> ring,
                                   double stepX, double stepY)
    {
        int leftmost = 0;
        for (int i = 1; i < ring.Count; i++)
            if (ring[i].X < ring[leftmost].X) leftmost = i;

        double reach = Math.Max(0.25 * Math.Min(stepX, stepY), 1e-6);
        if (field.TrySample(ring[leftmost].X + reach, ring[leftmost].Y, out double value) &&
            double.IsFinite(value))
        {
            return value >= level;
        }

        // A probe that lands nowhere (the corner sits on a hole): fall back to the winding the padding left us -
        // a ring that runs counter-clockwise keeps its inside on the left.
        double area = 0.0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            area += ((double)ring[j].X * ring[i].Y) - ((double)ring[i].X * ring[j].Y);
        return area > 0.0;
    }
}
