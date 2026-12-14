namespace GodotNodeExtension.Component.GodotChart.Geo;

using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Reads isolines out of a <see cref="IScalarField"/>: the algorithm behind a contour map (elevation, pressure,
/// temperature). A banded colour map is not traced here - a flat band is a colour-ramp decision, which the
/// shader-rendered field takes (see <see cref="GodotFieldRasterizer"/>).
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
public static partial class ContourExtractor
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

                // The standard marching-squares rule picks which edge crossings a cell connects: a saddle
                // pairs adjacent edges, using the centre (the four-corner average) to choose the pair, so the
                // two segments never cross inside the cell.
                double center = (v00 + v10 + v01 + v11) * 0.25;
                int count = CellConnections(v00 >= level, v10 >= level, v11 >= level, v01 >= level,
                                            center >= level, out var first, out var second);
                if (count > 0)
                    AddLineSegment(segments, first, v00, v10, v01, v11, x0, x1, y0, y1, level);
                if (count > 1)
                    AddLineSegment(segments, second, v00, v10, v01, v11, x0, x1, y0, y1, level);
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

    /// <summary>The four edges of a marching-squares cell, in a fixed order.</summary>
    private enum CellEdge
    {
        /// <summary>The edge between the bottom-left and bottom-right corners.</summary>
        Bottom,

        /// <summary>The edge between the top-left and top-right corners.</summary>
        Top,

        /// <summary>The edge between the bottom-left and top-left corners.</summary>
        Left,

        /// <summary>The edge between the bottom-right and top-right corners.</summary>
        Right,
    }

    /// <summary>
    /// The crossings a marching-squares cell connects. For an ordinary cell the two crossing edges are
    /// joined; for a saddle (two diagonally opposite corners at or above the level) the two pairs join
    /// <i>adjacent</i> edges, isolating the corners on the other side, which is the standard saddle rule.
    /// Whether the centre is at or above the level chooses the pair; the four-corner average is that centre.
    /// </summary>
    /// <param name="bottomLeft">Whether the bottom-left corner is at or above the level.</param>
    /// <param name="bottomRight">Whether the bottom-right corner is at or above the level.</param>
    /// <param name="topRight">Whether the top-right corner is at or above the level.</param>
    /// <param name="topLeft">Whether the top-left corner is at or above the level.</param>
    /// <param name="centerAbove">Whether the cell's centre is at or above the level.</param>
    /// <param name="first">Receives the first edge pair, when one is connected.</param>
    /// <param name="second">Receives the second edge pair, when one is connected.</param>
    /// <returns>How many edge pairs to connect (0, 1 or 2).</returns>
    private static int CellConnections(bool bottomLeft, bool bottomRight, bool topRight, bool topLeft,
                                       bool centerAbove,
                                       out (CellEdge A, CellEdge B) first, out (CellEdge A, CellEdge B) second)
    {
        first = default;
        second = default;
        int mask = (bottomLeft ? 1 : 0) | (bottomRight ? 2 : 0) | (topRight ? 4 : 0) | (topLeft ? 8 : 0);
        switch (mask)
        {
            case 1:
                first = (CellEdge.Bottom, CellEdge.Left);
                return 1;
            case 2:
                first = (CellEdge.Bottom, CellEdge.Right);
                return 1;
            case 3:
                first = (CellEdge.Left, CellEdge.Right);
                return 1;
            case 4:
                first = (CellEdge.Top, CellEdge.Right);
                return 1;
            case 6:
                first = (CellEdge.Bottom, CellEdge.Top);
                return 1;
            case 7:
                first = (CellEdge.Left, CellEdge.Top);
                return 1;
            case 8:
                first = (CellEdge.Top, CellEdge.Left);
                return 1;
            case 9:
                first = (CellEdge.Bottom, CellEdge.Top);
                return 1;
            case 11:
                first = (CellEdge.Right, CellEdge.Top);
                return 1;
            case 12:
                first = (CellEdge.Left, CellEdge.Right);
                return 1;
            case 13:
                first = (CellEdge.Bottom, CellEdge.Right);
                return 1;
            case 14:
                first = (CellEdge.Bottom, CellEdge.Left);
                return 1;
            case 5:
                if (centerAbove)
                {
                    first = (CellEdge.Bottom, CellEdge.Right);
                    second = (CellEdge.Top, CellEdge.Left);
                }
                else
                {
                    first = (CellEdge.Bottom, CellEdge.Left);
                    second = (CellEdge.Top, CellEdge.Right);
                }
                return 2;
            case 10:
                if (centerAbove)
                {
                    first = (CellEdge.Bottom, CellEdge.Left);
                    second = (CellEdge.Top, CellEdge.Right);
                }
                else
                {
                    first = (CellEdge.Bottom, CellEdge.Right);
                    second = (CellEdge.Top, CellEdge.Left);
                }
                return 2;
            default:
                return 0;
        }
    }

    /// <summary>
    /// Add one segment between two edges of a cell, each crossing where its corner values straddle the
    /// level (an edge that does not straddle has no crossing and adds nothing).
    /// </summary>
    private static void AddLineSegment(List<(Vector2 A, Vector2 B)> segments, (CellEdge A, CellEdge B) pair,
                                       double v00, double v10, double v01, double v11,
                                       double x0, double x1, double y0, double y1, double level)
    {
        var from = EdgeCrossing(pair.A, v00, v10, v01, v11, x0, x1, y0, y1, level);
        var to = EdgeCrossing(pair.B, v00, v10, v01, v11, x0, x1, y0, y1, level);
        if (from is { } a && to is { } b) segments.Add((a, b));
    }

    /// <summary>The crossing of one edge of a cell, or null when that edge does not straddle the level.</summary>
    private static Vector2? EdgeCrossing(CellEdge edge, double v00, double v10, double v01, double v11,
                                         double x0, double x1, double y0, double y1, double level)
        => edge switch
        {
            CellEdge.Bottom => Crossing(v00, v10, x0, y0, x1, y0, level),
            CellEdge.Top => Crossing(v01, v11, x0, y1, x1, y1, level),
            CellEdge.Left => Crossing(v00, v01, x0, y0, x0, y1, level),
            _ => Crossing(v10, v11, x1, y0, x1, y1, level),
        };

    /// <summary>The crossing of an edge, when the two values straddle the level.</summary>
    private static Vector2? Crossing(double a, double b, double ax, double ay, double bx, double by, double level)
    {
        if ((a < level) == (b < level)) return null;

        double t = b.Equals(a) ? 0.0 : (level - a) / (b - a);
        return new Vector2((float)(ax + ((bx - ax) * t)), (float)(ay + ((by - ay) * t)));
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
                // The last row/column is exactly at the domain edge; multiplication by the step can land one
                // ulp beyond it, which a raster reads as outside its domain and would silently erase the
                // contour's top and right edges. Clamp the sample onto the domain.
                double x = Math.Min(field.Domain.End.X,
                                    field.Domain.Position.X + (column * stepX));
                double y = Math.Min(field.Domain.End.Y,
                                    field.Domain.Position.Y + (row * stepY));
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

