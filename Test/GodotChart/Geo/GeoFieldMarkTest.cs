namespace GodotNodeExtension.Tests.GodotChart.Geo;

using Godot;
using GdUnit4;
using GodotNodeExtension.Component.GodotChart;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for the two field marks over an explicit raster field: the contour strokes one shape
/// per level (and none outside the field), and the hit test samples the field at the pointer.
/// <para>
/// The fill paints the field as an <b>image</b> (one sample per pixel), and the fake canvas a mark test uses
/// refuses images on purpose (<c>LoadImage</c> throws): what the fill draws - the ramp, the smooth edges - is
/// therefore checked on the real backend by the page suite, which reads the texture of every section.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoFieldMarkTest
{
    /// <summary>A raster over the unit square whose value is the horizontal coordinate: f(x, y) = x.</summary>
    private static RasterField Plane()
        => new(columns: 2, rows: 2, values: [0.0, 1.0, 0.0, 1.0], domain: new Rect2(0f, 0f, 1f, 1f));

    private static Chart ChartWith(FakeCanvas2D canvas, Mark mark)
    {
        var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Mark(mark);
        chart.SetGeoViewport(0.5, 0.5, 8.0);
        return chart;
    }

    /// <summary>Draw the mark and report what it asked the canvas for.</summary>
    private static FakeCanvas2D Draw(Mark mark)
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, mark);
        chart.Render();
        return canvas;
    }

    [TestCase]
    public void TheContourStrokesOneShapePerLevel()
    {
        var canvas = Draw(new GeoContourMark { Field = Plane(), Levels = [0.25, 0.75], Resolution = 16 });

        AssertThat(canvas.StrokeCount).IsEqual(2);
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
    }

    [TestCase]
    public void TheContourDerivesFiveLevelsWhenNoneAreGiven()
    {
        var canvas = Draw(new GeoContourMark { Field = Plane(), Resolution = 16 });

        AssertThat(canvas.StrokeCount).IsEqual(5);
    }

    [TestCase]
    public void ALevelOutsideTheFieldDrawsNothing()
    {
        var canvas = Draw(new GeoContourMark { Field = Plane(), Levels = [2.0, -1.0], Resolution = 16 });

        AssertThat(canvas.StrokeCount).IsEqual(0);
    }

    /// <summary>
    /// A field mark with no field handed to it builds one from the rows: their coordinates are the samples and
    /// the size channel is the value, interpolated over the samples' own extent. The contour mark is the one to
    /// ask, because it draws what the field says without rasterising an image (which the fake canvas refuses).
    /// </summary>
    [TestCase]
    public void AFieldMarkBuildsItsFieldFromTheRows()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoContourMark { Levels = [0.25, 0.5, 0.75], Resolution = 32 };
        mark.Encode(Channel.X, "lon").Encode(Channel.Y, "lat").Encode(Channel.Size, "value");
        using var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Mark(mark);
        // Zoom 0 on a unit plane: the plot is a little wider than the world, so the whole field is in view (a
        // high zoom shows a window narrower than the samples are apart, and then there is nothing to draw).
        chart.SetGeoViewport(0.5, 0.5, 0.0);
        chart.Data([
            new DataRow(3).Set("lon", 0.2).Set("lat", 0.2).Set("value", 0.0),
            new DataRow(3).Set("lon", 0.8).Set("lat", 0.2).Set("value", 1.0),
            new DataRow(3).Set("lon", 0.2).Set("lat", 0.8).Set("value", 0.0),
            new DataRow(3).Set("lon", 0.8).Set("lat", 0.8).Set("value", 1.0),
        ]);
        chart.Render();

        AssertThat(canvas.StrokeCount).IsEqual(3);
    }

    /// <summary>How many fills the chart itself makes (a background): the baseline a mark's own fills are read against.</summary>
    private static int FillsOfAnEmptyChart()
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, new GeoAreaMark { Features = [] });
        chart.Render();
        return canvas.FillCount;
    }

    [TestCase]
    public void TheBandMarkFillsOneClassPerBreak()
    {
        // One fill for the values below the first break (the domain rectangle), then one per class above a break:
        // the classes are painted in ascending order, so the smallest region is the one drawn last.
        var canvas = new FakeCanvas2D();
        var mark = new GeoFieldBandMark { Field = Plane(), Breaks = [0.25, 0.5, 0.75], Resolution = 16 };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        // The chart paints a background of its own; what the mark fills is what is counted here.
        AssertThat(canvas.FillCount - FillsOfAnEmptyChart()).IsEqual(4);
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
    }

    [TestCase]
    public void TheBandMarkClipsToItsGeometryWithAPath()
    {
        // A banded map's field ends at the coast, and the clip is a path: the bands keep their vector edges.
        var canvas = new FakeCanvas2D();
        var mark = new GeoFieldBandMark
        {
            Field = Plane(),
            Breaks = [0.5],
            Resolution = 16,
            ClipFeatures =
            [
                new GeoGeometryBuilder().Polygon((0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)).Feature("all", "all"),
            ],
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        AssertThat(canvas.ClipPathCount).IsEqual(1);
        AssertThat(canvas.SaveRestoreBalanced).IsTrue();
        AssertThat(canvas.FillCount - FillsOfAnEmptyChart()).IsEqual(2);
    }

    [TestCase]
    public void TheBandMarkPaintsTheClassesOfAClassedScale()
    {
        // A classed scale is the scale a banded map is drawn from: each band takes the colour of its own class. The
        // value read for a band is inside it, not on its break - a class scale puts a boundary value in the class
        // above, and reading the lowest band at its break would paint it with the colour of its neighbour.
        var canvas = new FakeCanvas2D();
        var mark = new GeoFieldBandMark { Field = Plane(), Breaks = [0.5], Resolution = 16 };
        using var chart = ChartWith(canvas, mark);
        chart.Scale(Channel.Color, new ClassColorScale(0.0, 1.0, [0.5], [Colors.Red, Colors.Blue]));
        chart.Render();

        AssertThat(canvas.FillColors.Contains(Colors.Red)).IsTrue();    // the class below the break
        AssertThat(canvas.FillColors.Contains(Colors.Blue)).IsTrue();   // and the one above it
    }

    [TestCase]
    public void AHitSamplesTheField()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoContourMark { Field = Plane(), Levels = [0.5], Resolution = 32 };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var inside = chart.GeoViewport!.Project(0.5, 0.5, plot);

        // The level 0.5 is the vertical line x = 0.5, so the pointer on it hits and reports the level.
        var hit = chart.HitTest(inside);
        AssertThat(hit is not null).IsTrue();
        AssertThat(hit!.MarkType).IsEqual(nameof(GeoContourMark));
        AssertThat(hit.Label!.Contains("0.5", System.StringComparison.Ordinal)).IsTrue();
    }
}
