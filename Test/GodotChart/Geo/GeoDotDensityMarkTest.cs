namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for <see cref="GeoDotDensityMark"/>: one dot per unit of a region's value, every dot
/// inside its own region (and outside its holes), a seed that makes the arrangement reproducible, a budget that
/// stops a map asking for a million dots, and a hit test that reports the region with its value and its dots.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoDotDensityMarkTest
{
    /// <summary>Two unit squares side by side, named for the join.</summary>
    private static List<GeoFeature> Cells() =>
    [
        new GeoGeometryBuilder().Polygon((0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)).Feature("west", "west"),
        new GeoGeometryBuilder().Polygon((1.0, 0.0), (2.0, 0.0), (2.0, 1.0), (1.0, 1.0)).Feature("east", "east"),
    ];

    /// <summary>Ten units in the west cell and four in the east one.</summary>
    private static List<DataRow> Rows() =>
    [
        TestContexts.Row(("name", "west"), ("value", 10.0)),
        TestContexts.Row(("name", "east"), ("value", 4.0)),
    ];

    /// <summary>A unit square with a square hole in the middle.</summary>
    private static GeoFeature FrameWithHole() =>
        new GeoGeometryBuilder()
            .Polygon((0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0))
            .Hole((0.25, 0.25), (0.75, 0.25), (0.75, 0.75), (0.25, 0.75))
            .Feature("frame", "frame");

    /// <summary>The row of the holed frame: 200 units, enough dots to fill it.</summary>
    private static List<DataRow> FrameRows() =>
    [
        TestContexts.Row(("name", "frame"), ("value", 200.0)),
    ];

    private static Chart ChartWith(FakeCanvas2D canvas, Mark mark, List<DataRow> rows)
    {
        var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 2.0, 1.0));
        chart.Data(rows);
        chart.Mark(mark);
        chart.Encode(Channel.Size, "value");
        chart.SetGeoViewport(1.0, 0.5, 0.0);
        return chart;
    }

    /// <summary>Draw a dot map of the two cells and hand back what it drew.</summary>
    private static FakeCanvas2D Draw(Mark mark, List<DataRow>? rows = null)
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, mark, rows ?? Rows());
        chart.Render();
        return canvas;
    }

    [TestCase]
    public void OneDotPerUnitOfEachRegionsValue()
    {
        AssertThat(Draw(new GeoDotDensityMark { Features = Cells(), Unit = 1.0 }).Circles.Count).IsEqual(14);
        // Five units per dot: ten is two dots and four is one, rounded to the nearest whole dot.
        AssertThat(Draw(new GeoDotDensityMark { Features = Cells(), Unit = 5.0 }).Circles.Count).IsEqual(3);
    }

    [TestCase]
    public void EveryDotStaysInItsOwnRegion()
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, new GeoDotDensityMark { Features = Cells(), Unit = 1.0 }, Rows());
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        float divider = chart.GeoViewport!.Project(1.0, 0.0, plot).X;
        int west = 0, east = 0;
        foreach (var (centreX, _, _) in canvas.Circles)
        {
            if (centreX < divider) west++;
            else east++;
        }

        // The counts, not just the total: the ten dots of the west cell are in the west cell.
        AssertThat(west).IsEqual(10);
        AssertThat(east).IsEqual(4);
    }

    [TestCase]
    public void TheSameSeedDrawsTheSameDots()
    {
        var first = Draw(new GeoDotDensityMark { Features = Cells(), Unit = 1.0, Seed = 7 });
        var again = Draw(new GeoDotDensityMark { Features = Cells(), Unit = 1.0, Seed = 7 });
        var other = Draw(new GeoDotDensityMark { Features = Cells(), Unit = 1.0, Seed = 8 });

        AssertThat(first.Circles.Count).IsEqual(14);
        for (int i = 0; i < first.Circles.Count; i++)
        {
            AssertThat(again.Circles[i].Cx).IsEqual(first.Circles[i].Cx);
            AssertThat(again.Circles[i].Cy).IsEqual(first.Circles[i].Cy);
        }
        AssertThat(other.Circles.Count).IsEqual(14);
        bool anyDifferent = false;
        for (int i = 0; i < first.Circles.Count; i++)
        {
            if (other.Circles[i].Cx != first.Circles[i].Cx) anyDifferent = true;
        }
        AssertThat(anyDifferent).IsTrue();
    }

    [TestCase]
    public void ADotNeverLandsInAHole()
    {
        // A square with a square hole in the middle: the dots fill the frame and none of them falls through it.
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, new GeoDotDensityMark { Features = [FrameWithHole()], Unit = 1.0 },
                                    FrameRows());
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var viewport = chart.GeoViewport!;
        var low = viewport.Project(0.25, 0.25, plot);
        var high = viewport.Project(0.75, 0.75, plot);
        float left = Mathf.Min(low.X, high.X), right = Mathf.Max(low.X, high.X);
        float top = Mathf.Min(low.Y, high.Y), bottom = Mathf.Max(low.Y, high.Y);
        AssertThat(canvas.Circles.Count).IsGreater(100);
        foreach (var (centreX, centreY, _) in canvas.Circles)
        {
            bool inHole = centreX > left && centreX < right && centreY > top && centreY < bottom;
            AssertThat(inHole).IsFalse();
        }
    }

    /// <summary>The hit geometry has to carry the holes too, or the empty centre of a frame answers the pointer.</summary>
    [TestCase]
    public void TheHitTestRejectsTheHoleOfARegion()
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, new GeoDotDensityMark { Features = [FrameWithHole()], Unit = 1.0 },
                                    FrameRows());
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var viewport = chart.GeoViewport!;

        // The middle of the hole: the region is painted around it, not over it.
        AssertThat(chart.HitTest(viewport.Project(0.5, 0.5, plot))).IsNull();

        // Still inside the frame, clear of the hole: the region answers.
        var hit = chart.HitTest(viewport.Project(0.1, 0.5, plot));
        AssertThat(hit).IsNotNull();
        AssertThat(hit!.Label!.Contains("frame", System.StringComparison.Ordinal)).IsTrue();
    }

    [TestCase]
    public void AUnitOfZeroDrawsNothing()
    {
        var canvas = Draw(new GeoDotDensityMark { Features = Cells(), Unit = 0.0 });

        AssertThat(canvas.Circles.Count).IsEqual(0);
    }

    /// <summary>
    /// The dot colour and radius are read while drawing rather than baked into the cached dots, so changing
    /// them after a render has to reach the next frame without rebuilding the placement.
    /// </summary>
    [TestCase]
    public void ChangingTheDotStyleRedrawsTheDots()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoDotDensityMark
        {
            Features = Cells(),
            Unit = 1.0,
            DotColor = Colors.Blue,
            DotRadius = 1f,
        };
        using var chart = ChartWith(canvas, mark, Rows());
        chart.Render();
        AssertThat(canvas.Circles.Count).IsEqual(14);
        AssertThat(canvas.Circles.All(circle => circle.Radius == 1f)).IsTrue();

        int fillsBefore = canvas.FillColors.Count;
        mark.DotColor = Colors.Red;
        mark.DotRadius = 4f;
        chart.Render();

        AssertThat(canvas.Circles.Count).IsEqual(28);
        AssertThat(canvas.Circles.Skip(14).All(circle => circle.Radius == 4f)).IsTrue();
        AssertThat(canvas.FillColors.Skip(fillsBefore).Any(color => color == Colors.Red)).IsTrue();
    }

    [TestCase]
    public void TheDotBudgetStopsTheMap()
    {
        var rows = new List<DataRow> { TestContexts.Row(("name", "west"), ("value", 1_000_000.0)) };
        var canvas = Draw(new GeoDotDensityMark { Features = Cells(), Unit = 1.0, MaxDots = 25 }, rows);

        AssertThat(canvas.Circles.Count).IsEqual(25);
    }

    [TestCase]
    public void TheHitTestReportsTheRegionWithItsDots()
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, new GeoDotDensityMark { Features = Cells(), Unit = 1.0 }, Rows());
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var viewport = chart.GeoViewport!;
        var hit = chart.HitTest(viewport.Project(0.5, 0.5, plot));
        AssertThat(hit).IsNotNull();
        AssertThat(hit!.Label!.Contains("west", System.StringComparison.Ordinal)).IsTrue();
        AssertThat(hit.Label.Contains("10 dot(s)", System.StringComparison.Ordinal)).IsTrue();

        // Above both cells: nothing there.
        AssertThat(chart.HitTest(viewport.Project(0.5, 1.5, plot))).IsNull();
    }
}
