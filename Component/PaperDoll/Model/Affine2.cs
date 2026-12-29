using System;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// A 2D affine transform stored in the same order as SkiaSharp's <c>SKMatrix</c> and Godot's
/// <c>Transform2D</c>, so a value can be handed to either backend without re-ordering fields.
/// </summary>
/// <remarks>
/// The matrix maps a column vector as:
/// <code>
/// | A  C  E |   | x |
/// | B  D  F | * | y |
/// | 0  0  1 |   | 1 |
/// </code>
/// <see cref="A"/>/<see cref="D"/> are the axis scales, <see cref="B"/>/<see cref="C"/> the skew
/// terms and <see cref="E"/>/<see cref="F"/> the translation.
/// </remarks>
public readonly struct Affine2 : IEquatable<Affine2>
{
    /// <summary>Scale on the x axis.</summary>
    public float A { get; init; }

    /// <summary>Skew of the y axis into x.</summary>
    public float B { get; init; }

    /// <summary>Skew of the x axis into y.</summary>
    public float C { get; init; }

    /// <summary>Scale on the y axis.</summary>
    public float D { get; init; }

    /// <summary>Translation on the x axis.</summary>
    public float E { get; init; }

    /// <summary>Translation on the y axis.</summary>
    public float F { get; init; }

    /// <summary>The identity transform.</summary>
    public static Affine2 Identity { get; } = new() { A = 1f, D = 1f };

    /// <summary>Creates a pure translation.</summary>
    /// <param name="x">Translation on the x axis.</param>
    /// <param name="y">Translation on the y axis.</param>
    /// <returns>The translation transform.</returns>
    public static Affine2 Translation(float x, float y) => new() { A = 1f, D = 1f, E = x, F = y };

    /// <summary>Creates a rotation about the origin.</summary>
    /// <param name="radians">Rotation angle in radians, counter-clockwise in a y-down space.</param>
    /// <returns>The rotation transform.</returns>
    public static Affine2 Rotation(float radians)
    {
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        return new Affine2 { A = cos, B = sin, C = -sin, D = cos };
    }

    /// <summary>Creates a scale about the origin.</summary>
    /// <param name="x">Scale on the x axis.</param>
    /// <param name="y">Scale on the y axis.</param>
    /// <returns>The scale transform.</returns>
    public static Affine2 Scale(float x, float y) => new() { A = x, D = y };

    /// <summary>Creates a scale about an arbitrary pivot, leaving the pivot fixed.</summary>
    /// <param name="pivot">The point that must not move.</param>
    /// <param name="x">Scale on the x axis.</param>
    /// <param name="y">Scale on the y axis.</param>
    /// <returns>The pivoted scale transform.</returns>
    public static Affine2 ScaleAround(Vec2 pivot, float x, float y)
        => Translation(pivot.X, pivot.Y).Multiply(Scale(x, y)).Multiply(Translation(-pivot.X, -pivot.Y));

    /// <summary>Creates a rotation about an arbitrary pivot, leaving the pivot fixed.</summary>
    /// <param name="pivot">The point that must not move.</param>
    /// <param name="radians">Rotation angle in radians.</param>
    /// <returns>The pivoted rotation transform.</returns>
    public static Affine2 RotationAround(Vec2 pivot, float radians)
        => Translation(pivot.X, pivot.Y).Multiply(Rotation(radians)).Multiply(Translation(-pivot.X, -pivot.Y));

    /// <summary>
    /// Composes two transforms so that <paramref name="inner"/> is applied first.
    /// The result is equivalent to the matrix product <c>this * inner</c>.
    /// </summary>
    /// <param name="inner">The transform applied to a point before this one.</param>
    /// <returns>The composed transform.</returns>
    public Affine2 Multiply(Affine2 inner) => new()
    {
        A = (A * inner.A) + (C * inner.B),
        B = (B * inner.A) + (D * inner.B),
        C = (A * inner.C) + (C * inner.D),
        D = (B * inner.C) + (D * inner.D),
        E = (A * inner.E) + (C * inner.F) + E,
        F = (B * inner.E) + (D * inner.F) + F,
    };

    /// <summary>Applies the transform to a point.</summary>
    /// <param name="point">The point to transform.</param>
    /// <returns>The transformed point.</returns>
    public Vec2 Transform(Vec2 point)
        => new((A * point.X) + (C * point.Y) + E, (B * point.X) + (D * point.Y) + F);

    /// <summary>Applies the linear part of the transform, ignoring translation.</summary>
    /// <param name="vector">The direction to transform.</param>
    /// <returns>The transformed direction.</returns>
    public Vec2 TransformVector(Vec2 vector) => new((A * vector.X) + (C * vector.Y), (B * vector.X) + (D * vector.Y));

    /// <summary>The determinant of the linear part; zero means the transform is not invertible.</summary>
    public float Determinant => (A * D) - (C * B);

    /// <summary>Inverts the transform.</summary>
    /// <returns>
    /// The inverse transform, or <see cref="Identity"/> when the determinant is degenerate
    /// (a zero-scale or collapsed transform has no inverse).
    /// </returns>
    public Affine2 Inverse()
    {
        var determinant = Determinant;
        if (MathF.Abs(determinant) < 1e-9f)
        {
            return Identity;
        }

        var inverse = 1f / determinant;
        return new Affine2
        {
            A = D * inverse,
            B = -B * inverse,
            C = -C * inverse,
            D = A * inverse,
            E = ((C * F) - (D * E)) * inverse,
            F = ((B * E) - (A * F)) * inverse,
        };
    }

    /// <summary>
    /// Reports whether this transform is the identity within a tolerance. The rest-pose invariant
    /// of the skeleton relies on this test: every bone's skin matrix must be the identity when the
    /// pose is reset.
    /// </summary>
    /// <param name="tolerance">Absolute tolerance applied to every component.</param>
    /// <returns>True when the transform is identity-like.</returns>
    public bool IsIdentity(float tolerance = 1e-4f)
        => MathF.Abs(A - 1f) < tolerance
        && MathF.Abs(D - 1f) < tolerance
        && MathF.Abs(B) < tolerance
        && MathF.Abs(C) < tolerance
        && MathF.Abs(E) < tolerance
        && MathF.Abs(F) < tolerance;

    /// <summary>The largest absolute component difference between two transforms.</summary>
    /// <param name="other">The transform to compare against.</param>
    /// <returns>The maximum absolute difference over the six components.</returns>
    public float MaxDifference(Affine2 other)
        => MathF.Max(
            MathF.Max(MathF.Abs(A - other.A), MathF.Abs(B - other.B)),
            MathF.Max(
                MathF.Max(MathF.Abs(C - other.C), MathF.Abs(D - other.D)),
                MathF.Max(MathF.Abs(E - other.E), MathF.Abs(F - other.F))));

    /// <inheritdoc/>
    public bool Equals(Affine2 other) => MaxDifference(other) == 0f;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Affine2 other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(A, B, C, D, E, F);

    /// <summary>Reports whether two transforms are component-wise equal.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>True when equal.</returns>
    public static bool operator ==(Affine2 left, Affine2 right) => left.Equals(right);

    /// <summary>Reports whether two transforms differ in any component.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>True when different.</returns>
    public static bool operator !=(Affine2 left, Affine2 right) => !left.Equals(right);

    /// <inheritdoc/>
    public override string ToString()
        => $"[{A:F4},{B:F4},{C:F4},{D:F4},{E:F2},{F:F2}]";
}
