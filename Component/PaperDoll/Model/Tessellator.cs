using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// Triangulates a rest-pose polygon while keeping every input vertex, and extracts the outline edges
/// that a renderer needs for stroking.
/// </summary>
/// <remarks>
/// <para>
/// Ear clipping was chosen over a full constrained-Delaunay implementation because the vertex set is
/// fixed at import time and the meshes are small. It needs three counter-intuitive details to be
/// correct, each of which cost a debugging round while developing the reference implementation:
/// </para>
/// <list type="number">
/// <item>
/// Convexity must be tested with the <i>sine of the turn angle</i>, not a raw cross product: the
/// cross product scales with edge length squared, so in a coordinate space measured in hundreds of
/// units it classifies an entire straight edge as reflex.
/// </item>
/// <item>
/// Collinear vertices must be <b>allowed</b> to form an ear. Every evenly spaced sample along a
/// straight edge is collinear; rejecting them all leaves zero convex vertices and the algorithm
/// deadlocks. Accepting them produces zero-area triangles, which the renderer skips.
/// </item>
/// <item>
/// The "is any vertex inside this candidate ear" test must use the <i>perpendicular distance</i> to
/// each edge, for the same scale reason as above. Points lying exactly on an ear's edge must not
/// block it.
/// </item>
/// </list>
/// </remarks>
public static class Tessellator
{
    private const float SineTolerance = 1e-4f;
    private const float ReflexTolerance = 1e-4f;
    private const float OnEdgeTolerance = 1e-3f;

    /// <summary>The result of triangulating a polygon.</summary>
    /// <param name="Triangles">Triangle indices, three per triangle; degenerate triangles included.</param>
    /// <param name="StalledVertexCount">
    /// Number of vertices the clipper could not consume. Non-zero means the polygon was
    /// self-intersecting or otherwise degenerate; the caller should report it rather than silently
    /// rendering a partial fill.
    /// </param>
    public readonly record struct Result(int[] Triangles, int StalledVertexCount);

    /// <summary>
    /// Triangulates a polygon, keeping every vertex of the input.
    /// </summary>
    /// <param name="polygon">The outline in the rest pose.</param>
    /// <param name="isClosed">True for a closed polygon, false for an open strip.</param>
    /// <returns>The triangulation and the number of unconsumed vertices.</returns>
    public static Result Triangulate(IReadOnlyList<Vec2> polygon, bool isClosed)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        var count = polygon.Count;
        if (count < 3)
        {
            return new Result([], count);
        }

        if (!isClosed)
        {
            var fan = new List<int>((count - 2) * 3);
            for (var i = 1; i + 1 < count; i++)
            {
                fan.Add(0);
                fan.Add(i);
                fan.Add(i + 1);
            }

            return new Result([.. fan], 0);
        }

        // Normalise the winding so that convex vertices have a positive turn angle.
        var remaining = new List<int>(count);
        if (SignedArea(polygon) < 0f)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                remaining.Add(i);
            }
        }
        else
        {
            for (var i = 0; i < count; i++)
            {
                remaining.Add(i);
            }
        }

        var triangles = new List<int>((count - 2) * 3);
        var guard = (count * count) + 1000;

        while (remaining.Count > 3 && guard-- > 0)
        {
            var clipped = false;
            for (var i = 0; i < remaining.Count; i++)
            {
                var a = remaining[(i - 1 + remaining.Count) % remaining.Count];
                var b = remaining[i];
                var c = remaining[(i + 1) % remaining.Count];
                if (!IsEar(polygon, remaining, a, b, c))
                {
                    continue;
                }

                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
                remaining.RemoveAt(i);
                clipped = true;
                break;
            }

            if (!clipped)
            {
                break;
            }
        }

        if (remaining.Count == 3)
        {
            triangles.Add(remaining[0]);
            triangles.Add(remaining[1]);
            triangles.Add(remaining[2]);
        }

        var stalled = remaining.Count <= 3 ? 0 : remaining.Count;
        return new Result([.. triangles], stalled);
    }

    /// <summary>
    /// Extracts the boundary edges of a triangulated mesh: the edges that belong to exactly one
    /// triangle. Stroking these gives a silhouette that follows the deformation, because
    /// <c>DrawVertices</c> cannot stroke a triangle mesh itself.
    /// </summary>
    /// <param name="triangles">Triangle indices, three per triangle.</param>
    /// <returns>Index pairs, two entries per boundary edge.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="triangles"/> is null.</exception>
    public static int[] ExtractOutlineEdges(IReadOnlyList<int> triangles)
    {
        ArgumentNullException.ThrowIfNull(triangles);
        var edgeUse = new Dictionary<long, int>();
        var edges = new List<(int A, int B)>();

        void Register(int u, int v)
        {
            if (u == v)
            {
                return;
            }

            var low = Math.Min(u, v);
            var high = Math.Max(u, v);
            var key = ((long)low << 32) | (uint)high;
            edgeUse[key] = edgeUse.TryGetValue(key, out var uses) ? uses + 1 : 1;
            edges.Add((low, high));
        }

        for (var t = 0; t + 2 < triangles.Count; t += 3)
        {
            Register(triangles[t], triangles[t + 1]);
            Register(triangles[t + 1], triangles[t + 2]);
            Register(triangles[t + 2], triangles[t]);
        }

        var outline = new List<int>();
        var emitted = new HashSet<long>();
        foreach (var (a, b) in edges)
        {
            var key = ((long)a << 32) | (uint)b;
            if (edgeUse[key] != 1 || !emitted.Add(key))
            {
                continue;
            }

            outline.Add(a);
            outline.Add(b);
        }

        return [.. outline];
    }

    /// <summary>Computes the signed area of a polygon; positive means counter-clockwise on screen.</summary>
    /// <param name="polygon">The polygon outline.</param>
    /// <returns>The signed area, or 0 for fewer than three vertices.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="polygon"/> is null.</exception>
    public static float SignedArea(IReadOnlyList<Vec2> polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        if (polygon.Count < 3)
        {
            return 0f;
        }

        var area = 0f;
        for (var i = 0; i < polygon.Count; i++)
        {
            var current = polygon[i];
            var next = polygon[(i + 1) % polygon.Count];
            area += (current.X * next.Y) - (next.X * current.Y);
        }

        return area * 0.5f;
    }

    /// <summary>Reports whether the polygon's vertices wind counter-clockwise on screen.</summary>
    /// <param name="polygon">The polygon outline.</param>
    /// <returns>True when the signed area is positive.</returns>
    public static bool IsCounterClockwise(IReadOnlyList<Vec2> polygon) => SignedArea(polygon) > 0f;

    /// <summary>
    /// Reports the smallest dimension of the polygon's axis-aligned bounding box. Used by asset
    /// validation to flag meshes that are too thin to triangulate reliably.
    /// </summary>
    /// <param name="polygon">The polygon outline.</param>
    /// <returns>The smaller of the bounding box width and height.</returns>
    public static float MinimumExtent(IReadOnlyList<Vec2> polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        if (polygon.Count == 0)
        {
            return 0f;
        }

        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var point in polygon)
        {
            minX = MathF.Min(minX, point.X);
            minY = MathF.Min(minY, point.Y);
            maxX = MathF.Max(maxX, point.X);
            maxY = MathF.Max(maxY, point.Y);
        }

        return MathF.Min(maxX - minX, maxY - minY);
    }

    private static float SineOfTurn(Vec2 a, Vec2 b, Vec2 c)
    {
        var first = b - a;
        var second = c - b;
        var firstLength = first.Length;
        var secondLength = second.Length;
        if (firstLength < 1e-6f || secondLength < 1e-6f)
        {
            return 0f;
        }

        return ((first.X * second.Y) - (first.Y * second.X)) / (firstLength * secondLength);
    }

    private static bool IsEar(IReadOnlyList<Vec2> polygon, List<int> remaining, int a, int b, int c)
    {
        // A collinear vertex is allowed here on purpose: it becomes a zero-area ear. Refusing it
        // deadlocks the clipper on any outline that carries evenly spaced points along a straight
        // edge, which every resampled outline does.
        if (SineOfTurn(polygon[a], polygon[b], polygon[c]) < -ReflexTolerance)
        {
            return false;
        }

        var pa = polygon[a];
        var pb = polygon[b];
        var pc = polygon[c];
        foreach (var index in remaining)
        {
            if (index == a || index == b || index == c)
            {
                continue;
            }

            if (IsStrictlyInside(polygon[index], pa, pb, pc))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsStrictlyInside(Vec2 point, Vec2 a, Vec2 b, Vec2 c)
        => IsInsideEdge(point, a, b)
        && IsInsideEdge(point, b, c)
        && IsInsideEdge(point, c, a);

    private static bool IsInsideEdge(Vec2 point, Vec2 from, Vec2 to)
    {
        var edge = to - from;
        var length = edge.Length;
        if (length < 1e-6f)
        {
            return false;
        }

        // Signed perpendicular distance, so the tolerance is expressed in design units rather than
        // in squared units.
        var distance = ((edge.X * (point.Y - from.Y)) - (edge.Y * (point.X - from.X))) / length;
        return distance > OnEdgeTolerance;
    }
}
