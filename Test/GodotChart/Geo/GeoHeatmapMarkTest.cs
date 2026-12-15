namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;
using System.Collections.Generic;
using System.Globalization;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for <see cref="GeoHeatmapMark"/>: the rows are summed through a kernel into a density
/// field, so a cluster reads hotter than a lone point and a wider kernel carries further - which is what makes the
/// reading a surface rather than a set of dots.
/// <para>
/// What the picture itself looks like (the ramp, and the threshold that ends it) is checked on the real device:
/// the fake canvas a mark test uses refuses images on purpose, and a field mark paints an image.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoHeatmapMarkTest
{
    /// <summary>Three rows in one spot, and one 0.4 to the east, all on the same latitude.</summary>
    private static List<DataRow> Clusters() =>
    [
        TestContexts.Row(("lon", 0.30), ("lat", 0.50)),
        TestContexts.Row(("lon", 0.30), ("lat", 0.50)),
        TestContexts.Row(("lon", 0.30), ("lat", 0.50)),
        TestContexts.Row(("lon", 0.70), ("lat", 0.50)),
    ];

    /// <summary>
    /// The density a heat map reads at a frame coordinate: a field mark reports the value it sampled as the label
    /// of its hit test, and that number is what a test without a device can see of it. A place nothing reaches has
    /// no value at all, which for a density is the same statement as zero.
    /// </summary>
    private static double DensityAt(GeoHeatmapMark mark, List<DataRow> rows, double x, double y)
    {
        var canvas = new FakeCanvas2D { AcceptImages = true };
        using var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Data(rows);
        chart.Mark(mark);
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat");
        chart.SetGeoViewport(0.5, 0.5, 0.0);
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var hit = chart.HitTest(chart.GeoViewport!.Project(x, y, plot));
        return hit is null ? 0.0 : double.Parse(hit.Label!, CultureInfo.InvariantCulture);
    }

    [TestCase]
    public void AClusterOfRowsReadsHotterThanALoneOne()
    {
        // The density sums what reaches a point: three rows in one place are three kernels deep, one row is one.
        var mark = new GeoHeatmapMark { FieldRadius = 0.05 };

        double cluster = DensityAt(mark, Clusters(), 0.30, 0.50);
        double lone = DensityAt(mark, Clusters(), 0.70, 0.50);

        AssertThat(cluster > lone * 2.0).IsTrue();
    }

    [TestCase]
    public void AWiderKernelCarriesFurther()
    {
        // Halfway between the two clusters the wide kernel still has weight and the narrow one has none: that
        // distance is the difference between a surface and a pair of dots.
        double narrow = DensityAt(new GeoHeatmapMark { FieldRadius = 0.05 }, Clusters(), 0.50, 0.50);
        double wide = DensityAt(new GeoHeatmapMark { FieldRadius = 0.40 }, Clusters(), 0.50, 0.50);

        AssertThat(wide > narrow).IsTrue();
        AssertThat(wide > 0.0).IsTrue();
    }

    [TestCase]
    public void AHeatmapIsTheDensityReadingOfTheFieldFill()
    {
        // It is the field fill's own picture over a field built from the rows: the rows are summed rather than
        // interpolated between, and the threshold starts at none of the peak (paint the whole field).
        var mark = new GeoHeatmapMark();

        AssertThat(mark.Accumulate).IsTrue();
        AssertThat(mark.Threshold).IsEqual(0.0);
    }

    [TestCase]
    public void TheThresholdIsAFractionOfThePeak()
    {
        // What the threshold means, stated without a device: half of the hottest sample of the field is the cut,
        // and a sample at or above it is painted while one below it is not. The picture those pixels make is the
        // same rule - a pixel the mark does not paint is left transparent.
        var field = new RasterField(2, 1, [0.0, 10.0], new Rect2(0f, 0f, 1f, 1f));
        var whole = new GeoHeatmapMark { Threshold = 0.0 };
        var half = new GeoHeatmapMark { Threshold = 0.5 };

        AssertThat(whole.PaintsValue(field, 0.0)).IsTrue();     // no threshold: every value the field has is painted
        AssertThat(half.PaintsValue(field, 0.0)).IsFalse();     // below half of the peak of 10
        AssertThat(half.PaintsValue(field, 4.9)).IsFalse();
        AssertThat(half.PaintsValue(field, 5.0)).IsTrue();      // at the cut is still painted
        AssertThat(half.PaintsValue(field, 10.0)).IsTrue();
    }

    /// <summary>
    /// The peak is found by sampling the field, so the sampling resolution is part of what the cached peak
    /// means: a fine grid can see a hot sample a coarse one steps over.
    /// </summary>
    [TestCase]
    public void ChangingTheResolutionRecomputesThePeak()
    {
        // A single hot centre sample: a 2x2 sampling only lands on the four corners (all zero), while a 3x3
        // sampling lands on the centre as well.
        var field = new RasterField(3, 3, [0.0, 0.0, 0.0, 0.0, 10.0, 0.0, 0.0, 0.0, 0.0],
                                    new Rect2(0f, 0f, 1f, 1f));
        var mark = new GeoHeatmapMark { Threshold = 0.5, Resolution = 2 };

        AssertThat(mark.PaintsValue(field, 4.0)).IsTrue();    // no peak found above zero at this resolution
        mark.Resolution = 3;
        AssertThat(mark.PaintsValue(field, 4.0)).IsFalse();   // half of the peak of 10 is 5
    }

    /// <summary>The heat map inherits the field hit test: a pointer outside the field's domain is not a hit.</summary>
    [TestCase]
    public void APointerOutsideTheDensityFieldDoesNotHit()
    {
        var canvas = new FakeCanvas2D { AcceptImages = true };
        using var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Data(
        [
            TestContexts.Row(("lon", 0.30), ("lat", 0.30)),
            TestContexts.Row(("lon", 0.30), ("lat", 0.30)),
            TestContexts.Row(("lon", 0.70), ("lat", 0.70)),
        ]);
        chart.Mark(new GeoHeatmapMark { FieldRadius = 0.0 });
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat");
        chart.SetGeoViewport(0.5, 0.5, 0.0);
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var viewport = chart.GeoViewport!;
        AssertThat(chart.HitTest(viewport.Project(0.50, 0.50, plot))).IsNotNull();
        AssertThat(chart.HitTest(viewport.Project(0.95, 0.50, plot))).IsNull();
    }

    [TestCase]
    public void RowsWithoutCoordinatesReadNothing()
    {
        // A row with no latitude is not a point: the field it builds holds no samples at all, so nothing to hit.
        var canvas = new FakeCanvas2D();
        using var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Data([TestContexts.Row(("lon", 0.50))]);
        chart.Mark(new GeoHeatmapMark());
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat");
        chart.SetGeoViewport(0.5, 0.5, 0.0);
        chart.Render();

        AssertThat(chart.HitTest(new Vector2(chart.Width / 2f, chart.Height / 2f))).IsNull();
    }
}
