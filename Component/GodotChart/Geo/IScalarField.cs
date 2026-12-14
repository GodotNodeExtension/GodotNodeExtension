namespace GodotNodeExtension.Component.GodotChart.Geo;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// A scalar field: a value for every point of a rectangle, or none where the field has no data.
/// <para>
/// This is the layer under the field marks (a colour ramp, a contour, a density map): the input of a heat map
/// or an isoline chart is not a table of shapes but a function of position - temperature, pressure, elevation,
/// density - and every one of those marks is a different way of drawing the same field. The field works in
/// frame coordinates and knows nothing about pixels, so it can be sampled, contoured and tested on its own.
/// </para>
/// </summary>
public interface IScalarField
{
    /// <summary>The rectangle the field covers, in frame coordinates.</summary>
    Rect2 Domain { get; }

    /// <summary>
    /// Sample the field at a point. False means "no data here" - a hole the marks leave unpainted and the
    /// contour extractor does not interpolate across.
    /// </summary>
    /// <param name="x">Horizontal frame coordinate.</param>
    /// <param name="y">Vertical frame coordinate.</param>
    /// <param name="value">The value, when the method returns true.</param>
    bool TrySample(double x, double y, out double value);
}

/// <summary>
/// A field built from scattered samples: points with a value each, read through an interpolator. With
/// <see cref="Accumulate"/> set the values are summed instead of interpolated, which turns a set of points into
/// a density field - the input of a heat map.
/// </summary>
public sealed class ScatterField : IScalarField
{
    private readonly List<(double X, double Y, double Value)> _samples;
    private readonly IScalarInterpolator _interpolator;

    /// <summary>Build a field over the samples.</summary>
    /// <param name="samples">Points with a value each, in frame coordinates.</param>
    /// <param name="domain">Rectangle to cover; null (the default) uses the samples' own bounding box, padded by the radius.</param>
    /// <param name="interpolator">How a value between the samples is read; null uses inverse distance weighting.</param>
    /// <param name="radius">
    /// Reach of one sample, in frame units. 0 (the default) reaches everywhere. In density mode
    /// (<paramref name="accumulate"/>) a positive radius makes the field local: a point outside every
    /// sample's reach has no value. In the interpolating mode a point within reach reads only the samples
    /// that reach it, while a point outside every reach falls back to the nearest sample over the whole
    /// data set - so the field still covers its domain everywhere, and the radius only makes the values
    /// near the samples local.
    /// </param>
    /// <param name="accumulate">
    /// True sums the samples that reach a point instead of interpolating them: the density mode. The value is
    /// then a count-like quantity, not a magnitude to interpolate.
    /// </param>
    public ScatterField(IReadOnlyList<(double X, double Y, double Value)> samples,
                        Rect2? domain = null,
                        IScalarInterpolator? interpolator = null,
                        double radius = 0,
                        bool accumulate = false)
    {
        ArgumentNullException.ThrowIfNull(samples);
        _samples = [.. samples];
        _interpolator = interpolator ?? ScalarInterpolators.InverseDistance();
        Radius = radius;
        Accumulate = accumulate;
        Rect2 bounds = BoundsOf(_samples);
        // A local field's kernels extend one radius past the outermost sample; clipping the domain to the
        // bare sample box would cut those kernels in half (the heatmap's edge hotspots).
        Domain = domain ?? (_samples.Count > 0 && radius > 0
            ? new Rect2(bounds.Position.X - (float)radius, bounds.Position.Y - (float)radius,
                        bounds.Size.X + (float)(2 * radius), bounds.Size.Y + (float)(2 * radius))
            : bounds);
    }

    /// <summary>
    /// Reach of one sample in frame units; 0 means everywhere. In density mode it bounds which samples reach
    /// a point; when interpolating, a point outside every reach falls back to the nearest sample, so the
    /// field still covers its whole domain (see <see cref="TrySample"/>).
    /// </summary>
    public double Radius { get; }

    /// <summary>Whether the samples are summed (density) instead of interpolated.</summary>
    public bool Accumulate { get; }

    /// <inheritdoc />
    public Rect2 Domain { get; }

    /// <inheritdoc />
    public bool TrySample(double x, double y, out double value)
    {
        value = 0;
        if (_samples.Count == 0) return false;

        if (Accumulate)
        {
            double reach = Radius > 0 ? Radius : double.PositiveInfinity;
            double sum = 0;
            bool any = false;
            foreach (var (sx, sy, sample) in _samples)
            {
                double dx = x - sx;
                double dy = y - sy;
                double distance = Math.Sqrt((dx * dx) + (dy * dy));
                if (distance > reach) continue;

                // A density is the samples *weighed*: a kernel falls off with distance (that is what makes the
                // map readable), the default window is worth one everywhere it reaches.
                double weight = _interpolator.Weight(distance);
                if (!(weight > 0)) continue;
                sum += sample * weight;
                any = true;
            }
            value = sum;
            return any;
        }

        if (Radius > 0)
        {
            double reach = Radius;
            var near = new List<(double X, double Y, double Value)>();
            foreach (var sample in _samples)
            {
                double dx = x - sample.X;
                double dy = y - sample.Y;
                if ((dx * dx) + (dy * dy) <= reach * reach) near.Add(sample);
            }
            if (near.Count == 0)
            {
                // Nothing in reach: the nearest sample stands in, so an interpolated field covers the whole
                // domain instead of stopping at the edge of every sample's circle.
                return ScalarInterpolators.Nearest.TryInterpolate(_samples, x, y, out value);
            }
            return _interpolator.TryInterpolate(near, x, y, out value);
        }

        return _interpolator.TryInterpolate(_samples, x, y, out value);
    }

    /// <summary>
    /// The bounding box of the samples. Deliberately not grown by the radius: a field whose extent follows the
    /// samples' reach spreads in a circle around every one of them and past the data.
    /// </summary>
    private static Rect2 BoundsOf(List<(double X, double Y, double Value)> samples)
    {
        if (samples.Count == 0) return new Rect2(0f, 0f, 0f, 0f);

        double minX = samples[0].X, maxX = minX, minY = samples[0].Y, maxY = minY;
        foreach (var (x, y, _) in samples)
        {
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        return new Rect2((float)minX, (float)minY, (float)(maxX - minX), (float)(maxY - minY));
    }
}

/// <summary>
/// A field that already is a grid of samples, and knows it: a texture for a GPU is then the data itself, at the
/// data's own resolution, instead of a re-sampling of it (<see cref="GodotFieldRasterizer"/> publishes one).
/// </summary>
public interface IGridScalarField : IScalarField
{
    /// <summary>Samples per row.</summary>
    int Columns { get; }

    /// <summary>Number of rows; row 0 is the bottom one, like the raster it came from.</summary>
    int Rows { get; }
}

/// <summary>
/// A field sampled on a regular grid: weather model output, a height map, anything already rasterised. Values
/// are read by nearest neighbour or bilinear interpolation; a value equal to <see cref="NoData"/> (when one is
/// set) reads as "no data".
/// </summary>
public sealed class RasterField : IGridScalarField
{
    private readonly double[] _values;
    private readonly int _columns;
    private readonly int _rows;

    /// <summary>Build a raster field.</summary>
    /// <param name="columns">Samples per row.</param>
    /// <param name="rows">Number of rows.</param>
    /// <param name="values">The samples, row by row (row 0 is the bottom one).</param>
    /// <param name="domain">Rectangle the grid covers, in frame coordinates.</param>
    /// <param name="noData">Value that means "no data", or null when every value counts.</param>
    /// <param name="mode">How a point between the samples is read.</param>
    public RasterField(int columns, int rows, double[] values, Rect2 domain,
                       double? noData = null, RasterSampleMode mode = RasterSampleMode.Bilinear)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns), columns, "A raster needs at least one column.");
        if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows), rows, "A raster needs at least one row.");
        if (values.Length < columns * rows)
            throw new ArgumentException("Not enough values for the given grid.", nameof(values));

        _values = values;
        _columns = columns;
        _rows = rows;
        Domain = domain;
        NoData = noData;
        Mode = mode;
    }

    /// <inheritdoc />
    public int Columns => _columns;

    /// <inheritdoc />
    public int Rows => _rows;

    /// <summary>Value that means "no data", or null when every value counts.</summary>
    public double? NoData { get; }

    /// <summary>How a point between the samples is read.</summary>
    public RasterSampleMode Mode { get; set; }

    /// <inheritdoc />
    public Rect2 Domain { get; }

    /// <inheritdoc />
    public bool TrySample(double x, double y, out double value)
    {
        value = 0;
        if (Domain.Size.X <= 0f || Domain.Size.Y <= 0f) return false;

        double u = (x - Domain.Position.X) / Domain.Size.X * (_columns - 1);
        double v = (y - Domain.Position.Y) / Domain.Size.Y * (_rows - 1);
        if (u < 0 || v < 0 || u > _columns - 1 || v > _rows - 1) return false;

        if (Mode == RasterSampleMode.Nearest)
        {
            int column = (int)Math.Round(u);
            int row = (int)Math.Round(v);
            return TryCell(column, row, out value);
        }

        int c0 = (int)Math.Floor(u);
        int r0 = (int)Math.Floor(v);
        int c1 = Math.Min(c0 + 1, _columns - 1);
        int r1 = Math.Min(r0 + 1, _rows - 1);
        double fx = u - c0;
        double fy = v - r0;

        if (!TryCell(c0, r0, out double v00) || !TryCell(c1, r0, out double v10) ||
            !TryCell(c0, r1, out double v01) || !TryCell(c1, r1, out double v11))
        {
            // A missing corner has no interpolated value: no data is a hole, not a zero.
            return false;
        }

        double bottom = v00 + ((v10 - v00) * fx);
        double top = v01 + ((v11 - v01) * fx);
        value = bottom + ((top - bottom) * fy);
        return true;
    }

    private bool TryCell(int column, int row, out double value)
    {
        value = _values[(row * _columns) + column];
        return NoData is not { } missing || !value.Equals(missing);
    }
}

/// <summary>How a <see cref="RasterField"/> reads a point between its samples.</summary>
public enum RasterSampleMode
{
    /// <summary>The nearest sample.</summary>
    Nearest,

    /// <summary>Bilinear interpolation of the four surrounding samples (the default).</summary>
    Bilinear,
}

/// <summary>
/// Reads a value between scattered samples. Implementations are pure functions of the samples, so a field can
/// be sampled and contoured without a canvas.
/// </summary>
public interface IScalarInterpolator
{
    /// <summary>
    /// Interpolate the samples at a point.
    /// </summary>
    /// <param name="samples">Samples to read from (never empty).</param>
    /// <param name="x">Horizontal frame coordinate.</param>
    /// <param name="y">Vertical frame coordinate.</param>
    /// <param name="value">The interpolated value, when the method returns true.</param>
    bool TryInterpolate(IReadOnlyList<(double X, double Y, double Value)> samples,
                        double x, double y, out double value);

    /// <summary>
    /// How much a sample at this distance contributes when a field <b>sums</b> its samples instead of
    /// interpolating them (the density mode, see <see cref="ScatterField"/>'s <c>accumulate</c>).
    /// <para>
    /// The default is a hard window - one inside the field's reach, nothing outside - which is what "count the
    /// samples that reach this point" means. A kernel overrides it with the smooth falloff that turns a set of
    /// stations into a density map: without one, every sample is worth exactly the same wherever it is, and the
    /// sum is a constant across the whole domain.
    /// </para>
    /// </summary>
    /// <param name="distance">Distance from the sample to the point being read, in frame units.</param>
    double Weight(double distance) => 1.0;
}

/// <summary>The interpolators a <see cref="ScatterField"/> can be built with.</summary>
public static class ScalarInterpolators
{
    /// <summary>The nearest sample's value: fast, and stair-stepped between the samples.</summary>
    public static IScalarInterpolator Nearest { get; } = new NearestInterpolator();

    /// <summary>
    /// Inverse distance weighting (the default): every sample pulls the value by 1/distance^power. At a sample
    /// it returns that sample's own value. A very uneven set of samples shows the "bullseye" pattern this
    /// method is known for - a raster field avoids it where the data allows.
    /// </summary>
    /// <param name="power">Distance exponent; 2 (the default) is the usual choice.</param>
    /// <param name="radius">Reach of a sample, in frame units; 0 reaches everywhere.</param>
    public static IScalarInterpolator InverseDistance(double power = 2, double radius = 0)
        => new InverseDistanceInterpolator(power, radius);

    /// <summary>
    /// A Gaussian kernel: samples contribute by exp(-d²/2σ²). Used for density fields (with
    /// <see cref="ScatterField"/>'s density mode), where the bandwidth is the smoothing the map should have.
    /// </summary>
    /// <param name="bandwidth">Standard deviation σ, in frame units.</param>
    public static IScalarInterpolator GaussianKernel(double bandwidth)
        => new GaussianKernelInterpolator(bandwidth);
}

/// <summary>The nearest sample's value.</summary>
internal sealed class NearestInterpolator : IScalarInterpolator
{
    /// <inheritdoc />
    public bool TryInterpolate(IReadOnlyList<(double X, double Y, double Value)> samples,
                               double x, double y, out double value)
    {
        value = 0;
        if (samples.Count == 0) return false;

        double best = double.MaxValue;
        foreach (var (sx, sy, sample) in samples)
        {
            double distance = ((x - sx) * (x - sx)) + ((y - sy) * (y - sy));
            if (distance >= best) continue;
            best = distance;
            value = sample;
        }
        return true;
    }
}

/// <summary>Inverse distance weighting; see <see cref="ScalarInterpolators.InverseDistance"/>.</summary>
internal sealed class InverseDistanceInterpolator(double power, double radius) : IScalarInterpolator
{
    /// <inheritdoc />
    public bool TryInterpolate(IReadOnlyList<(double X, double Y, double Value)> samples,
                               double x, double y, out double value)
    {
        value = 0;
        if (samples.Count == 0) return false;

        double reach = radius > 0 ? radius : double.PositiveInfinity;
        double weightSum = 0;
        double valueSum = 0;
        foreach (var (sx, sy, sample) in samples)
        {
            double dx = x - sx;
            double dy = y - sy;
            double distance = Math.Sqrt((dx * dx) + (dy * dy));

            // A point sitting on a sample is that sample: the limit of 1/d^power is not a number to compute.
            if (distance <= 1e-9) { value = sample; return true; }
            if (distance > reach) continue;

            double weight = 1.0 / Math.Pow(distance, power);
            weightSum += weight;
            valueSum += weight * sample;
        }

        if (!(weightSum > 0)) return false;
        value = valueSum / weightSum;
        return true;
    }
}

/// <summary>A Gaussian kernel; see <see cref="ScalarInterpolators.GaussianKernel"/>.</summary>
internal sealed class GaussianKernelInterpolator(double bandwidth) : IScalarInterpolator
{
    /// <inheritdoc />
    public double Weight(double distance)
    {
        double sigma = bandwidth > 0 ? bandwidth : 1.0;
        return Math.Exp(-((distance * distance) / (2.0 * sigma * sigma)));
    }

    /// <inheritdoc />
    public bool TryInterpolate(IReadOnlyList<(double X, double Y, double Value)> samples,
                               double x, double y, out double value)
    {
        value = 0;
        if (samples.Count == 0) return false;

        double sigma = bandwidth > 0 ? bandwidth : 1.0;
        double weightSum = 0;
        double valueSum = 0;
        foreach (var (sx, sy, sample) in samples)
        {
            double dx = x - sx;
            double dy = y - sy;
            double weight = Math.Exp(-(((dx * dx) + (dy * dy)) / (2.0 * sigma * sigma)));
            if (weight <= 1e-9) continue;
            weightSum += weight;
            valueSum += weight * sample;
        }

        if (!(weightSum > 0)) return false;
        value = valueSum / weightSum;
        return true;
    }
}
