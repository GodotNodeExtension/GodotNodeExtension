using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>Geometric helpers shared by asset import and automatic skin binding.</summary>
public static class Geometry
{
    /// <summary>Distance below which two consecutive points are treated as the same point.</summary>
    private const float DuplicateTolerance = 1e-4f;

    /// <summary>
    /// Densifies a polyline so that no edge is longer than <paramref name="maxEdge"/>, and removes
    /// consecutive duplicate points.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both halves of this are load-bearing. The densification exists because mesh density must be
    /// driven by <i>deformation</i> needs rather than by outline shape: an outline that only carries
    /// its four corners has no vertices to interpolate across a joint, so it creases instead of
    /// bending. A good threshold is a quarter to an eighth of the shortest bone the mesh spans.
    /// </para>
    /// <para>
    /// The de-duplication exists because a closed outline visits each corner twice — once as the end
    /// of one edge and once as the start of the next. A repeated point produces a zero-length edge,
    /// which makes the tessellator degrade and makes index-based vertex pairing wrong.
    /// </para>
    /// </remarks>
    /// <param name="polyline">The source points.</param>
    /// <param name="isClosed">True for a closed outline, false for an open strip.</param>
    /// <param name="maxEdge">The largest allowed edge length in design units.</param>
    /// <returns>The densified, de-duplicated point list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="polyline"/> is null.</exception>
    public static Vec2[] Resample(IReadOnlyList<Vec2> polyline, bool isClosed, float maxEdge)
    {
        ArgumentNullException.ThrowIfNull(polyline);
        if (polyline.Count < 2)
        {
            return [.. polyline];
        }

        if (maxEdge <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEdge), maxEdge, "maxEdge must be positive.");
        }

        var count = polyline.Count;
        var raw = new List<Vec2>(count * 2);
        var last = isClosed ? count : count - 1;
        for (var i = 0; i < last; i++)
        {
            var from = polyline[i];
            var to = polyline[(i + 1) % count];
            var delta = to - from;
            var length = delta.Length;
            raw.Add(from);
            if (length <= maxEdge)
            {
                continue;
            }

            var steps = (int)MathF.Ceiling(length / maxEdge);
            for (var step = 1; step < steps; step++)
            {
                raw.Add(from + (delta * ((float)step / steps)));
            }
        }

        if (!isClosed)
        {
            raw.Add(polyline[count - 1]);
        }

        var result = new List<Vec2>(raw.Count);
        foreach (var point in raw)
        {
            if (result.Count == 0 || (result[^1] - point).Length > DuplicateTolerance)
            {
                result.Add(point);
            }
        }

        if (isClosed)
        {
            while (result.Count > 1 && (result[0] - result[^1]).Length <= DuplicateTolerance)
            {
                result.RemoveAt(result.Count - 1);
            }
        }

        return [.. result];
    }

    /// <summary>Computes the axis-aligned bounding box of a point set.</summary>
    /// <param name="points">The points to measure.</param>
    /// <returns>The bounding box, or a zero box when the input is empty.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="points"/> is null.</exception>
    public static Bounds2 Bounds(IReadOnlyList<Vec2> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0)
        {
            return default;
        }

        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var point in points)
        {
            minX = MathF.Min(minX, point.X);
            minY = MathF.Min(minY, point.Y);
            maxX = MathF.Max(maxX, point.X);
            maxY = MathF.Max(maxY, point.Y);
        }

        return new Bounds2(new Vec2(minX, minY), new Vec2(maxX, maxY));
    }

    /// <summary>
    /// Reports whether a point lies inside a polygon, using the crossing-number rule. Used by
    /// hit testing so a click can select the body part under the cursor.
    /// </summary>
    /// <param name="polygon">The polygon outline.</param>
    /// <param name="point">The point to test.</param>
    /// <returns>True when the point is inside.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="polygon"/> is null.</exception>
    public static bool ContainsPoint(IReadOnlyList<Vec2> polygon, Vec2 point)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        if (polygon.Count < 3)
        {
            return false;
        }

        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var current = polygon[i];
            var previous = polygon[j];
            var straddles = (current.Y > point.Y) != (previous.Y > point.Y);
            if (!straddles)
            {
                continue;
            }

            var denominator = previous.Y - current.Y;
            if (MathF.Abs(denominator) < 1e-9f)
            {
                continue;
            }

            var crossingX = ((previous.X - current.X) * (point.Y - current.Y) / denominator) + current.X;
            if (point.X < crossingX)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>
    /// Reports whether a point lies inside a polygon given as a span.
    /// </summary>
    /// <remarks>
    /// A separate overload rather than a conversion at the call site because hit testing runs against
    /// a deformed mesh, which exposes its solved positions as a span and would otherwise have to be
    /// copied to a list on every click.
    /// </remarks>
    /// <param name="polygon">The polygon outline.</param>
    /// <param name="point">The point to test.</param>
    /// <returns>True when the point is inside.</returns>
    public static bool ContainsPoint(ReadOnlySpan<Vec2> polygon, Vec2 point)
    {
        if (polygon.Length < 3)
        {
            return false;
        }

        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var current = polygon[i];
            var previous = polygon[j];
            var straddles = (current.Y > point.Y) != (previous.Y > point.Y);
            if (!straddles)
            {
                continue;
            }

            var denominator = previous.Y - current.Y;
            if (MathF.Abs(denominator) < 1e-9f)
            {
                continue;
            }

            var crossingX = ((previous.X - current.X) * (point.Y - current.Y) / denominator) + current.X;
            if (point.X < crossingX)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Mirrors a point across a vertical axis.</summary>
    /// <param name="point">The point to mirror.</param>
    /// <param name="axisX">The x coordinate of the mirror axis.</param>
    /// <returns>The mirrored point.</returns>
    public static Vec2 Mirror(Vec2 point, float axisX) => new((2f * axisX) - point.X, point.Y);
}

/// <summary>An axis-aligned rectangle in design space.</summary>
/// <param name="Min">The corner with the smallest coordinates.</param>
/// <param name="Max">The corner with the largest coordinates.</param>
public readonly record struct Bounds2(Vec2 Min, Vec2 Max)
{
    /// <summary>The width of the box.</summary>
    public float Width => Max.X - Min.X;

    /// <summary>The height of the box.</summary>
    public float Height => Max.Y - Min.Y;

    /// <summary>The centre of the box.</summary>
    public Vec2 Center => new((Min.X + Max.X) * 0.5f, (Min.Y + Max.Y) * 0.5f);

    /// <summary>Reports whether a point lies within the box.</summary>
    /// <param name="point">The point to test.</param>
    /// <returns>True when inside.</returns>
    public bool Contains(Vec2 point)
        => point.X >= Min.X && point.X <= Max.X && point.Y >= Min.Y && point.Y <= Max.Y;

    /// <summary>Returns a copy grown by a margin on every side.</summary>
    /// <param name="margin">The margin in design units.</param>
    /// <returns>The inflated box.</returns>
    public Bounds2 Inflate(float margin)
        => new(new Vec2(Min.X - margin, Min.Y - margin), new Vec2(Max.X + margin, Max.Y + margin));

    /// <summary>Returns the smallest box containing both boxes.</summary>
    /// <param name="other">The other box.</param>
    /// <returns>The union box.</returns>
    public Bounds2 Union(Bounds2 other)
        => new(
            new Vec2(MathF.Min(Min.X, other.Min.X), MathF.Min(Min.Y, other.Min.Y)),
            new Vec2(MathF.Max(Max.X, other.Max.X), MathF.Max(Max.Y, other.Max.Y)));

    /// <summary>Reports whether two boxes overlap.</summary>
    /// <param name="other">The other box.</param>
    /// <returns>True when the boxes intersect.</returns>
    public bool Intersects(Bounds2 other)
        => Min.X <= other.Max.X && Max.X >= other.Min.X && Min.Y <= other.Max.Y && Max.Y >= other.Min.Y;

    /// <inheritdoc/>
    public override string ToString() => $"[{Min}..{Max}]";
}
