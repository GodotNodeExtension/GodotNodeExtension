namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using System;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using static GodotNodeExtension.Tests.GodotChart.Support.Asserts;

/// <summary>
/// Behaviour specification for the field layer: reading a value out of a raster or a set of scattered samples
/// (<see cref="RasterField"/>, <see cref="ScatterField"/>, the interpolators) and turning a field into isolines
/// and bands (<see cref="ContourExtractor"/>). All of it is pure arithmetic over the field - no canvas, no
/// viewport - so the cases check it against analytic values.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoFieldTest
{

    /// <summary>A 2 x 2 raster over the unit square whose value is the horizontal coordinate: f(x, y) = x.</summary>
    private static RasterField PlaneField(double? noData = null)
        => new(columns: 2, rows: 2, values: [0.0, 1.0, 0.0, 1.0],
               domain: new Rect2(0f, 0f, 1f, 1f), noData: noData);

    // ── Fields ─────────────────────────────────────────────────────────────

    [TestCase]
    public void ARasterFieldReadsItsGridAndItsHoles()
    {
        var field = PlaneField();

        AssertThat(field.TrySample(0.0, 0.0, out double bottomLeft)).IsTrue();
        Approx(bottomLeft, 0.0);
        AssertThat(field.TrySample(1.0, 1.0, out double topRight)).IsTrue();
        Approx(topRight, 1.0);

        // Bilinear between the corners of the plane: the middle is the average of the four.
        AssertThat(field.TrySample(0.5, 0.5, out double middle)).IsTrue();
        Approx(middle, 0.5);

        // Outside the domain there is nothing to read.
        AssertThat(field.TrySample(1.5, 0.5, out _)).IsFalse();
        AssertThat(field.TrySample(0.5, -0.1, out _)).IsFalse();
    }

    [TestCase]
    public void ANoDataCellIsAHoleAndNotAValue()
    {
        // The left column of a 3 x 2 raster is missing, so the left half is a hole and the right half reads.
        var field = new RasterField(columns: 3, rows: 2,
                                    values: [double.NaN, 0.5, 1.0, double.NaN, 0.5, 1.0],
                                    domain: new Rect2(0f, 0f, 1f, 1f), noData: double.NaN);

        AssertThat(field.TrySample(0.0, 0.0, out _)).IsFalse();       // the missing corner itself
        AssertThat(field.TrySample(0.2, 0.5, out _)).IsFalse();       // and the cells that need it
        AssertThat(field.TrySample(0.75, 0.5, out double value)).IsTrue();
        Approx(value, 0.75);
    }

    [TestCase]
    public void ADensityFieldIsWeighedAndNotAFlatSum()
    {
        // Two samples of value 1 with a Gaussian kernel: the density falls off between them and is 1 on top of a
        // sample. Summed without the kernel it is 2 everywhere - a constant map, which is a density map that says
        // nothing and a contour map with nothing to draw.
        var field = new ScatterField([(0.0, 0.0, 1.0), (1.0, 0.0, 1.0)],
                                     interpolator: ScalarInterpolators.GaussianKernel(0.15),
                                     accumulate: true);

        AssertThat(field.TrySample(0.0, 0.0, out double onSample)).IsTrue();
        AssertThat(field.TrySample(0.5, 0.0, out double between)).IsTrue();

        Approx(onSample, 1.0, 1e-6);
        AssertThat(between > 0.0).IsTrue();
        AssertThat(between < 0.5).IsTrue();
    }

    [TestCase]
    public void AnInterpolatedFieldOutsideEveryReachFallsBackToTheNearestSample()
    {
        // A positive radius localises the interpolation only near the samples: outside every circle the
        // nearest sample stands in, so the field still covers its domain instead of ending at the reach.
        var field = new ScatterField([(0.0, 0.0, 10.0), (100.0, 0.0, 20.0)], radius: 5.0);

        AssertThat(field.TrySample(40.0, 0.0, out double value)).IsTrue();
        Approx(value, 10.0);
    }

    [TestCase]
    public void InverseDistanceReturnsTheSampleItSitsOn()
    {
        var field = new ScatterField([(0.0, 0.0, 10.0), (10.0, 0.0, 20.0)]);

        AssertThat(field.TrySample(0.0, 0.0, out double onSample)).IsTrue();
        Approx(onSample, 10.0);
        AssertThat(field.TrySample(10.0, 0.0, out double other)).IsTrue();
        Approx(other, 20.0);

        // Halfway between them the two pull equally, so the value is their average.
        AssertThat(field.TrySample(5.0, 0.0, out double middle)).IsTrue();
        Approx(middle, 15.0);
    }

    [TestCase]
    public void TheNearestInterpolatorReadsTheNearestSample()
    {
        var field = new ScatterField([(0.0, 0.0, 10.0), (10.0, 0.0, 20.0)],
                                     interpolator: ScalarInterpolators.Nearest);

        AssertThat(field.TrySample(3.9, 0.0, out double left)).IsTrue();
        Approx(left, 10.0);
        AssertThat(field.TrySample(6.1, 0.0, out double right)).IsTrue();
        Approx(right, 20.0);
    }

    [TestCase]
    public void DensityModeSumsWhatReachesThePoint()
    {
        // Two samples of one unit each, two units apart, with a reach of three: a point between them is reached
        // by both (sum 2), a point far away by none. An interpolator without a kernel weighs every sample it
        // reaches the same, which is what "the samples in reach" means; the Gaussian's falloff has its own case.
        var field = new ScatterField([(0.0, 0.0, 1.0), (2.0, 0.0, 1.0)], radius: 3.0, accumulate: true);

        AssertThat(field.TrySample(1.0, 0.0, out double between)).IsTrue();
        Approx(between, 2.0);
        AssertThat(field.TrySample(50.0, 50.0, out _)).IsFalse();
    }

    /// <summary>
    /// A local field's kernels reach one radius past the outermost sample; the default domain has to include
    /// that reach or the picture cuts every edge hotspot in half.
    /// </summary>
    [TestCase]
    public void ALocalFieldPadsItsDomainByTheRadius()
    {
        var field = new ScatterField([(0.0, 0.0, 1.0), (1.0, 1.0, 1.0)], radius: 0.25, accumulate: true);

        Approx(field.Domain.Position.X, -0.25);
        Approx(field.Domain.Position.Y, -0.25);
        Approx(field.Domain.Size.X, 1.5);
        Approx(field.Domain.Size.Y, 1.5);
    }

    // ── Regions (the banded fill) ──────────────────────────────────────────

    /// <summary>A raster of the unit square whose value is a function of the position.</summary>
    private static RasterField Raster(Func<double, double, double> value, int columns = 33, int rows = 33)
    {
        var values = new double[columns * rows];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                values[(row * columns) + column] =
                    value(column / (double)(columns - 1), row / (double)(rows - 1));
            }
        }
        return new RasterField(columns, rows, values, new Rect2(0f, 0f, 1f, 1f));
    }

    /// <summary>The signed area of a ring: positive when it runs counter-clockwise.</summary>
    private static double SignedArea(IReadOnlyList<Vector2> ring)
    {
        double area = 0.0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            area += ((double)ring[j].X * ring[i].Y) - ((double)ring[i].X * ring[j].Y);
        return area / 2.0;
    }

    /// <summary>Whether two segments cross properly (no shared endpoint).</summary>
    private static bool SegmentsCross((Vector2 A, Vector2 B) first, (Vector2 A, Vector2 B) second)
    {
        double d1 = Cross(first.A, first.B, second.A);
        double d2 = Cross(first.A, first.B, second.B);
        double d3 = Cross(second.A, second.B, first.A);
        double d4 = Cross(second.A, second.B, first.B);
        return ((d1 > 0) != (d2 > 0)) && ((d3 > 0) != (d4 > 0));
    }

    /// <summary>The 2D cross product of two vectors hanging off <paramref name="origin"/>.</summary>
    private static double Cross(Vector2 origin, Vector2 a, Vector2 b)
        => ((double)a.X - origin.X) * ((double)b.Y - origin.Y)
           - ((double)a.Y - origin.Y) * ((double)b.X - origin.X);

    [TestCase]
    public void TheRegionOfAPlaneIsTheHalfItKeeps()
    {
        // f(x, y) = x: everything at or above 0.5 is the right half of the square, closed along the domain edge.
        var rings = ContourExtractor.Regions(Raster((x, _) => x), 0.5, resolution: 33);

        AssertThat(rings.Count).IsEqual(1);
        Approx(Math.Abs(SignedArea(rings[0])), 0.5, 0.02);

        foreach (var point in rings[0])
        {
            AssertThat(point.X).IsGreater(0.49f);
            AssertThat(point.X).IsLess(1.01f);
        }
    }

    [TestCase]
    public void TheRegionOfAHillIsARingAroundItsTop()
    {
        // A cone whose apex is the middle of the square: the region above 0.5 is a disc of radius 0.5.
        var rings = ContourExtractor.Regions(Raster((x, y) => 1.0 - (Math.Sqrt(((x - 0.5) * (x - 0.5)) + ((y - 0.5) * (y - 0.5))))),
                                             0.5, resolution: 65);

        AssertThat(rings.Count).IsEqual(1);
        Approx(Math.Abs(SignedArea(rings[0])), Math.PI * 0.25, 0.03);
    }

    [TestCase]
    public void AHoleInTheRegionIsARingWoundTheOtherWay()
    {
        // High everywhere except a smaller square in the middle: two rings, and the fill's non-zero rule needs
        // them wound opposite ways to leave the middle empty.
        var rings = ContourExtractor.Regions(
            Raster((x, y) => x is > 0.4f and < 0.6f && y is > 0.4f and < 0.6f ? 0.0 : 1.0),
            0.5, resolution: 33);

        AssertThat(rings.Count).IsEqual(2);
        double first = SignedArea(rings[0]);
        double second = SignedArea(rings[1]);
        AssertThat(first * second < 0.0).IsTrue();

        // What the fill keeps is the outer ring minus the hole: the net area, not the sum of the rings.
        Approx(Math.Abs(first) - Math.Abs(second), 1.0 - 0.04, 0.03);
    }

    [TestCase]
    public void ARegionBelowTheLevelIsEmpty()
    {
        AssertThat(ContourExtractor.Regions(Raster((x, _) => x), 2.0, resolution: 17).Count).IsEqual(0);
    }

    [TestCase]
    public void ASaddleCellConnectsAdjacentEdgesInsteadOfCrossing()
    {
        // 2 x 2 checkerboard: the bottom-left and top-right corners are above the level, the other two
        // below, so the cell is a saddle. The standard pairing cuts off the two above corners with two
        // adjacent-edge segments; pairing opposite edges (bottom-top and left-right) would cross in the
        // middle.
        var field = new RasterField(2, 2, [0.9, 0.0, 0.0, 0.9], new Rect2(0f, 0f, 1f, 1f));

        var segments = ContourExtractor.Lines(field, 0.5, resolution: 2);
        AssertThat(segments.Count).IsEqual(2);
        AssertThat(SegmentsCross(segments[0], segments[1])).IsFalse();
        foreach (var (a, b) in segments)
        {
            bool bottomLeft = (Math.Abs(a.Y) < 1e-5 || Math.Abs(b.Y) < 1e-5)
                              && (Math.Abs(a.X) < 1e-5 || Math.Abs(b.X) < 1e-5);
            bool topRight = (Math.Abs(a.X - 1f) < 1e-5 || Math.Abs(b.X - 1f) < 1e-5)
                            && (Math.Abs(a.Y - 1f) < 1e-5 || Math.Abs(b.Y - 1f) < 1e-5);
            AssertThat(bottomLeft || topRight).IsTrue();
        }

        // The region above the level is the two diagonal corners, kept apart: two rings, each in its own
        // corner, with the two small triangle areas.
        var rings = ContourExtractor.Regions(field, 0.5, resolution: 2);
        AssertThat(rings.Count).IsEqual(2);
        double totalArea = 0.0;
        foreach (var ring in rings)
        {
            totalArea += Math.Abs(SignedArea(ring));
            bool bottomLeft = ring.All(p => p.X <= 0.5f && p.Y <= 0.5f);
            bool topRight = ring.All(p => p.X >= 0.5f && p.Y >= 0.5f);
            AssertThat(bottomLeft || topRight).IsTrue();
        }
        Approx(totalArea, 2.0 * 0.5 * (4.0 / 9.0) * (4.0 / 9.0), 0.03);
    }

    // ── Contours ───────────────────────────────────────────────────────────

    [TestCase]
    public void TheIsolineOfAPlaneIsTheLineWhereTheLevelIs()
    {
        var segments = ContourExtractor.Lines(PlaneField(), 0.5, resolution: 8);

        AssertThat(segments.Count > 0).IsTrue();
        // f(x, y) = x, so the level 0.5 is the vertical line x = 0.5 (within one sampling step).
        foreach (var (a, b) in segments)
        {
            Approx(a.X, 0.5, 1e-6);
            Approx(b.X, 0.5, 1e-6);
        }
    }

    [TestCase]
    public void ALevelOutsideTheFieldHasNoLine()
    {
        AssertThat(ContourExtractor.Lines(PlaneField(), 2.0, resolution: 8).Count).IsEqual(0);
        AssertThat(ContourExtractor.Lines(PlaneField(), -1.0, resolution: 8).Count).IsEqual(0);
    }

    [TestCase]
    public void ALineBreaksAtTheEdgeOfAHole()
    {
        // The plane with its middle column missing: the level 0.5 line would cross it, so the two sides of
        // the hole each keep a segment. The hole sits one column away from the crossings, so neither crossing
        // shares a cell with the missing column.
        var field = new RasterField(columns: 7, rows: 2,
                                    values: [0.0, 0.75, 0.75, double.NaN, 0.25, 0.25, 1.0,
                                             0.0, 0.75, 0.75, double.NaN, 0.25, 0.25, 1.0],
                                    domain: new Rect2(0f, 0f, 1f, 1f),
                                    noData: double.NaN);

        var segments = ContourExtractor.Lines(field, 0.5, resolution: 7);

        AssertThat(segments.Count > 0).IsTrue();
        bool left = false;
        bool right = false;
        // Nothing is drawn inside the hole: every segment endpoint stays outside the middle fifth.
        foreach (var (a, b) in segments)
        {
            AssertThat(a.X < 0.4 - 1e-6 || a.X > 0.6 + 1e-6).IsTrue();
            AssertThat(b.X < 0.4 - 1e-6 || b.X > 0.6 + 1e-6).IsTrue();
            if (a.X < 0.4 - 1e-6 && b.X < 0.4 - 1e-6) left = true;
            if (a.X > 0.6 + 1e-6 && b.X > 0.6 + 1e-6) right = true;
        }
        AssertThat(left).IsTrue();
        AssertThat(right).IsTrue();
        // The last sampling row is exactly at the domain edge; it must still produce a segment.
        AssertThat(segments.Any(s => Math.Abs(s.B.Y - 1f) < 1e-4)).IsTrue();
    }

    [TestCase]
    public void LevelsAreExtractedForEveryValueAskedFor()
    {
        var levels = ContourExtractor.Levels(PlaneField(), [0.25, 0.75], resolution: 8);

        AssertThat(levels.Count).IsEqual(2);
        Approx(levels[0].Value, 0.25);
        Approx(levels[1].Value, 0.75);
        AssertThat(levels.All(l => l.Segments.Count > 0)).IsTrue();
    }
}
