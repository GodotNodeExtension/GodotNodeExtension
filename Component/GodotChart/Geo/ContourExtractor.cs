namespace GodotNodeExtension.Component.GodotChart;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Reads isolines and value bands out of a <see cref="IScalarField"/>: the algorithm behind a contour map
/// (elevation, pressure, temperature) and behind a banded colour map.
/// <para>
/// Marching squares: the field is sampled on a regular grid, and every grid cell whose corners straddle a level
/// contributes a segment, with the crossing point interpolated along the cell's edge. The extractor is pure
/// arithmetic over the field - no canvas, no viewport, no pixels - so it works in any frame and can be tested
/// against an analytic function.
/// </para>
/// <para>
/// The result is a set of segments, not of stitched polylines: a mark strokes them and the eye joins them. The
/// stitching (and with it, label placement along a line) is a later step.
/// </para>
/// </summary>
public static class ContourExtractor
{
    /// <summary>Samples per axis used when a caller does not say; 128 is a good precision/speed trade-off.</summary>
    public const int DefaultResolution = 128;

    /// <summary>
    /// The segments of one level.
    /// </summary>
    /// <param name="field">Field to read.</param>
    /// <param name="level">Value whose isoline is wanted.</param>
    /// <param name="resolution">Samples per axis; the cost is <c>resolution²</c> field samples.</param>
    /// <returns>
    /// Segments in frame coordinates - each a pair of points - or empty when the level does not cross the field.
    /// A cell with a corner that has no data is skipped, so a line breaks at the edge of a hole instead of
    /// cutting across it.
    /// </returns>
    public static IReadOnlyList<(Vector2 A, Vector2 B)> Lines(IScalarField field, double level,
                                                              int resolution = DefaultResolution)
    {
        ArgumentNullException.ThrowIfNull(field);
        var (grid, columns, rows, stepX, stepY) = Sample(field, resolution);
        var segments = new List<(Vector2 A, Vector2 B)>();

        for (int row = 0; row < rows - 1; row++)
        {
            for (int column = 0; column < columns - 1; column++)
            {
                bool has00 = Has(grid, columns, column, row, out double v00);
                bool has10 = Has(grid, columns, column + 1, row, out double v10);
                bool has01 = Has(grid, columns, column, row + 1, out double v01);
                bool has11 = Has(grid, columns, column + 1, row + 1, out double v11);
                if (!has00 || !has10 || !has01 || !has11) continue;

                double x0 = field.Domain.Position.X + (column * stepX);
                double y0 = field.Domain.Position.Y + (row * stepY);
                double x1 = x0 + stepX;
                double y1 = y0 + stepY;

                // The crossings on the four edges, each present only when the edge straddles the level.
                var crossings = new List<Vector2>(4);
                AddCrossing(crossings, v00, v10, x0, y0, x1, y0, level);
                AddCrossing(crossings, v01, v11, x0, y1, x1, y1, level);
                AddCrossing(crossings, v00, v01, x0, y0, x0, y1, level);
                AddCrossing(crossings, v10, v11, x1, y0, x1, y1, level);

                // Two crossings make a segment; a saddle (four) is drawn as the two pairs the sampling gives.
                for (int i = 1; i < crossings.Count; i += 2)
                    segments.Add((crossings[i - 1], crossings[i]));
            }
        }

        return segments;
    }

    /// <summary>
    /// The segments of several levels at once, each with the level it belongs to.
    /// </summary>
    /// <param name="field">Field to read.</param>
    /// <param name="levels">Values whose isolines are wanted.</param>
    /// <param name="resolution">Samples per axis.</param>
    public static IReadOnlyList<ContourLevel> Levels(IScalarField field, IReadOnlyList<double> levels,
                                                     int resolution = DefaultResolution)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(levels);

        var result = new List<ContourLevel>(levels.Count);
        foreach (double level in levels)
            result.Add(new ContourLevel(level, Lines(field, level, resolution)));
        return result;
    }

    /// <summary>
    /// The cells of the sampling grid whose value falls inside each band: the fill behind a banded colour map.
    /// </summary>
    /// <param name="field">Field to read.</param>
    /// <param name="breaks">Band boundaries, low to high; <c>n</c> boundaries make <c>n - 1</c> bands.</param>
    /// <param name="resolution">Samples per axis.</param>
    /// <returns>
    /// One entry per band, with the quads of the grid that belong to it. The bands are the grid's cells, not
    /// traced contours, so the edges are as smooth as <paramref name="resolution"/> allows (a later step may
    /// trace them instead).
    /// </returns>
    public static IReadOnlyList<ContourBand> Bands(IScalarField field, IReadOnlyList<double> breaks,
                                                   int resolution = DefaultResolution)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(breaks);
        if (breaks.Count < 2) return [];

        var (grid, columns, rows, stepX, stepY) = Sample(field, resolution);
        var cells = new List<Rect2>[breaks.Count - 1];
        for (int band = 0; band < cells.Length; band++) cells[band] = [];

        for (int row = 0; row < rows - 1; row++)
        {
            for (int column = 0; column < columns - 1; column++)
            {
                // The cell's value is the average of the corners it has: a cell touching a hole is skipped, so
                // "no data" stays a hole rather than becoming the lowest band.
                double sum = 0;
                int count = 0;
                for (int dy = 0; dy <= 1; dy++)
                for (int dx = 0; dx <= 1; dx++)
                {
                    if (!Has(grid, columns, column + dx, row + dy, out double value)) continue;
                    sum += value;
                    count++;
                }
                if (count < 4) continue;

                double average = sum / 4.0;
                int index = BandOf(breaks, average);
                if (index < 0) continue;

                var quad = new Rect2(
                    (float)(field.Domain.Position.X + (column * stepX)),
                    (float)(field.Domain.Position.Y + (row * stepY)),
                    (float)stepX, (float)stepY);
                cells[index].Add(quad);
            }
        }

        var bands = new List<ContourBand>(cells.Length);
        for (int band = 0; band < cells.Length; band++)
            bands.Add(new ContourBand(breaks[band], breaks[band + 1], cells[band]));
        return bands;
    }

    /// <summary>The band a value falls into, or -1 when it is outside every one of them.</summary>
    private static int BandOf(IReadOnlyList<double> breaks, double value)
    {
        for (int i = 0; i < breaks.Count - 1; i++)
        {
            // The last band takes its upper boundary; the others are half-open so a value on a break belongs
            // to the band above it, and no cell is counted twice.
            bool last = i == breaks.Count - 2;
            if (value < breaks[i]) continue;
            if (value < breaks[i + 1] || (last && value <= breaks[i + 1])) return i;
        }
        return -1;
    }

    /// <summary>Add the crossing of an edge, when the two values straddle the level.</summary>
    private static void AddCrossing(List<Vector2> crossings, double a, double b,
                                    double ax, double ay, double bx, double by, double level)
    {
        if ((a < level) == (b < level)) return;

        double t = b.Equals(a) ? 0.0 : (level - a) / (b - a);
        crossings.Add(new Vector2((float)(ax + ((bx - ax) * t)), (float)(ay + ((by - ay) * t))));
    }

    /// <summary>Sample the field onto a regular grid; NaN marks a sample the field has no value for.</summary>
    private static (double[] Grid, int Columns, int Rows, double StepX, double StepY) Sample(
        IScalarField field, int resolution)
    {
        int columns = Math.Max(2, resolution);
        int rows = Math.Max(2, resolution);
        double stepX = field.Domain.Size.X / (columns - 1);
        double stepY = field.Domain.Size.Y / (rows - 1);

        var grid = new double[columns * rows];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                double x = field.Domain.Position.X + (column * stepX);
                double y = field.Domain.Position.Y + (row * stepY);
                grid[(row * columns) + column] = field.TrySample(x, y, out double value) && double.IsFinite(value)
                    ? value
                    : double.NaN;
            }
        }
        return (grid, columns, rows, stepX, stepY);
    }

    private static bool Has(double[] grid, int columns, int column, int row, out double value)
    {
        value = grid[(row * columns) + column];
        return !double.IsNaN(value);
    }
}

/// <summary>One level of a contour map, with the segments that belong to it.</summary>
/// <param name="Value">The level.</param>
/// <param name="Segments">Its isoline, as segment pairs in frame coordinates.</param>
public sealed record ContourLevel(double Value, IReadOnlyList<(Vector2 A, Vector2 B)> Segments);

/// <summary>One band of a banded colour map, with the grid cells that belong to it.</summary>
/// <param name="Low">Lower boundary of the band.</param>
/// <param name="High">Upper boundary of the band.</param>
/// <param name="Cells">The grid cells whose value falls in the band, in frame coordinates.</param>
public sealed record ContourBand(double Low, double High, IReadOnlyList<Rect2> Cells);
