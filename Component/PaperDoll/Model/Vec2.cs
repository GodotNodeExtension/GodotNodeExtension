using System;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// A 2D point or direction in the doll's design space. The design space is 1000x1400 units with the
/// origin at the centre of the feet, so the y axis grows downwards through the body — the same
/// convention Flash-authored doll art uses, which keeps imported art axis-aligned.
/// </summary>
public readonly struct Vec2 : IEquatable<Vec2>
{
    /// <summary>The x coordinate.</summary>
    public float X { get; init; }

    /// <summary>The y coordinate.</summary>
    public float Y { get; init; }

    /// <summary>The origin.</summary>
    public static Vec2 Zero { get; }

    /// <summary>Creates a point from its coordinates.</summary>
    /// <param name="x">The x coordinate.</param>
    /// <param name="y">The y coordinate.</param>
    public Vec2(float x, float y)
    {
        X = x;
        Y = y;
    }

    /// <summary>Adds two points.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>The component-wise sum.</returns>
    public static Vec2 operator +(Vec2 left, Vec2 right) => new(left.X + right.X, left.Y + right.Y);

    /// <summary>Subtracts two points.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>The component-wise difference.</returns>
    public static Vec2 operator -(Vec2 left, Vec2 right) => new(left.X - right.X, left.Y - right.Y);

    /// <summary>Negates a point.</summary>
    /// <param name="value">The value to negate.</param>
    /// <returns>The negated point.</returns>
    public static Vec2 operator -(Vec2 value) => new(-value.X, -value.Y);

    /// <summary>Scales a point by a scalar.</summary>
    /// <param name="value">The point.</param>
    /// <param name="scale">The scalar.</param>
    /// <returns>The scaled point.</returns>
    public static Vec2 operator *(Vec2 value, float scale) => new(value.X * scale, value.Y * scale);

    /// <summary>Scales a point by a scalar.</summary>
    /// <param name="scale">The scalar.</param>
    /// <param name="value">The point.</param>
    /// <returns>The scaled point.</returns>
    public static Vec2 operator *(float scale, Vec2 value) => value * scale;

    /// <summary>Divides a point by a scalar.</summary>
    /// <param name="value">The point.</param>
    /// <param name="divisor">The scalar divisor.</param>
    /// <returns>The divided point.</returns>
    public static Vec2 operator /(Vec2 value, float divisor) => new(value.X / divisor, value.Y / divisor);

    /// <summary>The Euclidean length.</summary>
    public float Length => MathF.Sqrt((X * X) + (Y * Y));

    /// <summary>The squared length, avoiding a square root.</summary>
    public float SqrLength => (X * X) + (Y * Y);

    /// <summary>Returns the unit-length direction, or <see cref="Zero"/> for a degenerate vector.</summary>
    public Vec2 Normalized
    {
        get
        {
            var length = Length;
            return length < 1e-9f ? Zero : new Vec2(X / length, Y / length);
        }
    }

    /// <summary>Returns a vector perpendicular to this one, rotated a quarter turn.</summary>
    public Vec2 Perpendicular => new(-Y, X);

    /// <summary>Dot product.</summary>
    /// <param name="other">The other vector.</param>
    /// <returns>The dot product.</returns>
    public float Dot(Vec2 other) => (X * other.X) + (Y * other.Y);

    /// <summary>2D cross product (the z component of the 3D cross product).</summary>
    /// <param name="other">The other vector.</param>
    /// <returns>The signed area of the parallelogram spanned by the two vectors.</returns>
    public float Cross(Vec2 other) => (X * other.Y) - (Y * other.X);

    /// <summary>Distance between two points.</summary>
    /// <param name="other">The other point.</param>
    /// <returns>The Euclidean distance.</returns>
    public float DistanceTo(Vec2 other) => (this - other).Length;

    /// <summary>Linearly interpolates towards another point.</summary>
    /// <param name="other">The target point.</param>
    /// <param name="t">Interpolation factor, normally in the 0..1 range.</param>
    /// <returns>The interpolated point.</returns>
    public Vec2 Lerp(Vec2 other, float t) => new(X + ((other.X - X) * t), Y + ((other.Y - Y) * t));

    /// <summary>Rotates the point about the origin.</summary>
    /// <param name="radians">Rotation angle in radians.</param>
    /// <returns>The rotated point.</returns>
    public Vec2 Rotated(float radians)
    {
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        return new Vec2((X * cos) - (Y * sin), (X * sin) + (Y * cos));
    }

    /// <summary>
    /// Computes the shortest distance from this point to the segment <paramref name="a"/>-<paramref name="b"/>.
    /// This is the envelope metric used to derive automatic skin weights.
    /// </summary>
    /// <param name="a">Segment start.</param>
    /// <param name="b">Segment end.</param>
    /// <returns>The distance to the closest point on the segment.</returns>
    public float DistanceToSegment(Vec2 a, Vec2 b)
    {
        var ab = b - a;
        var lengthSquared = ab.SqrLength;
        if (lengthSquared < 1e-9f)
        {
            return DistanceTo(a);
        }

        var t = Math.Clamp((this - a).Dot(ab) / lengthSquared, 0f, 1f);
        return DistanceTo(a + (ab * t));
    }

    /// <summary>
    /// Projects this point onto the segment <paramref name="a"/>-<paramref name="b"/> and returns the
    /// normalised position along the segment clamped to 0..1.
    /// </summary>
    /// <param name="a">Segment start.</param>
    /// <param name="b">Segment end.</param>
    /// <returns>0 at the start of the segment, 1 at the end.</returns>
    public float ProjectOntoSegment(Vec2 a, Vec2 b)
    {
        var ab = b - a;
        var lengthSquared = ab.SqrLength;
        if (lengthSquared < 1e-9f)
        {
            return 0f;
        }

        return Math.Clamp((this - a).Dot(ab) / lengthSquared, 0f, 1f);
    }

    /// <inheritdoc/>
    public bool Equals(Vec2 other) => X.Equals(other.X) && Y.Equals(other.Y);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Vec2 other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(X, Y);

    /// <summary>Reports whether two points are component-wise equal.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>True when equal.</returns>
    public static bool operator ==(Vec2 left, Vec2 right) => left.Equals(right);

    /// <summary>Reports whether two points differ in any component.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>True when different.</returns>
    public static bool operator !=(Vec2 left, Vec2 right) => !left.Equals(right);

    /// <inheritdoc/>
    public override string ToString() => $"({X:F2},{Y:F2})";
}
