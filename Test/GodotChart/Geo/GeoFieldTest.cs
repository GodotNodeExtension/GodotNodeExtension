namespace GodotNodeExtension.Tests.GodotChart.Geo;

using System;
using System.Linq;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using static GdUnit4.Assertions;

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
    /// <summary>Assert two doubles are within <paramref name="eps"/> (IsEqual is exact for doubles).</summary>
    private static void Approx(double actual, double expected, double eps = 1e-9)
        => AssertThat(Math.Abs(actual - expected) <= eps).IsTrue();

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
        // The plane with its middle column missing: the level 0.5 line runs down the middle, which is the hole.
        var field = new RasterField(columns: 5, rows: 2,
                                    values: [0.0, 0.25, double.NaN, 0.75, 1.0,
                                             0.0, 0.25, double.NaN, 0.75, 1.0],
                                    domain: new Rect2(0f, 0f, 1f, 1f),
                                    noData: double.NaN);

        var segments = ContourExtractor.Lines(field, 0.5, resolution: 5);

        // Nothing is drawn inside the hole: every segment endpoint stays outside the middle fifth.
        foreach (var (a, b) in segments)
        {
            AssertThat(a.X < 0.4 - 1e-6 || a.X > 0.6 + 1e-6).IsTrue();
            AssertThat(b.X < 0.4 - 1e-6 || b.X > 0.6 + 1e-6).IsTrue();
        }
    }

    [TestCase]
    public void BandsAreCutAtTheirBreaks()
    {
        var bands = ContourExtractor.Bands(PlaneField(), [0.0, 0.5, 1.0], resolution: 8);

        // Two breaks make three boundaries and therefore two bands, each carrying the grid cells whose value
        // falls inside it (the band's own value is the average of its cells' corners, so the partition is exact
        // by construction - the count is the part of the contract a caller relies on).
        AssertThat(bands.Count).IsEqual(2);
        Approx(bands[0].Low, 0.0);
        Approx(bands[0].High, 0.5);
        Approx(bands[1].Low, 0.5);
        Approx(bands[1].High, 1.0);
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
