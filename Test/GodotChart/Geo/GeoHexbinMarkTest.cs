namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;
using System;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for <see cref="GeoHexbinMark"/>: the rows are binned into hexagonal cells (so
/// overlapping points become one shaded cell instead of a cloud), the aggregate decides what a cell's value is,
/// and the hit test reports the cell the pointer is in.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoHexbinMarkTest
{
    /// <summary>Four rows in one corner of the world and two in another: two cells, whatever the binning moves.</summary>
    private static List<DataRow> TwoClusters() =>
    [
        TestContexts.Row(("lon", 0.2), ("lat", 0.2), ("value", 2.0)),
        TestContexts.Row(("lon", 0.2), ("lat", 0.2), ("value", 4.0)),
        TestContexts.Row(("lon", 0.2), ("lat", 0.2), ("value", 6.0)),
        TestContexts.Row(("lon", 0.8), ("lat", 0.8), ("value", 10.0)),
    ];

    private static Chart ChartWith(FakeCanvas2D canvas, Mark mark, List<DataRow> rows)
    {
        var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Data(rows);
        chart.Mark(mark);
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat");
        chart.SetGeoViewport(0.5, 0.5, 0.0);
        return chart;
    }

    /// <summary>Draw the mark and report how many cells it filled (the frame draws a background, so it is subtracted).</summary>
    private static (int Cells, FakeCanvas2D Canvas) Draw(Mark mark, List<DataRow> rows)
    {
        var baselineCanvas = new FakeCanvas2D();
        using (var baseline = ChartWith(baselineCanvas, new GeoAreaMark { Features = [] }, rows))
            baseline.Render();

        var canvas = new FakeCanvas2D();
        using (var chart = ChartWith(canvas, mark, rows)) chart.Render();
        return (canvas.FillCount - baselineCanvas.FillCount, canvas);
    }

    [TestCase]
    public void PointsInOnePlaceMakeOneCell()
    {
        // Three rows at the same coordinate: one hexagon, not three overlapping dots.
        var (cells, canvas) = Draw(new GeoHexbinMark(), TwoClusters());

        AssertThat(cells).IsEqual(2);
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
    }

    [TestCase]
    public void TheAggregateDecidesTheCellValue()
    {
        // The three readings of the west cell (sizes 2, 4 and 6, mapped through the fixed 0..10 size scale):
        // count is 3 rows, sum is 0.2 + 0.4 + 0.6 = 1.2, and mean is 1.2 / 3 = 0.4. Reading raw sizes instead of
        // mapped ones, or swapping mean and sum, would change the exact labels asserted here.
        string? counted = CellLabel(new GeoHexbinMark(), TwoClusters());
        string? summed = CellLabel(new GeoHexbinMark { Aggregate = GeoHexbinAggregate.Sum }, TwoClusters());
        string? averaged = CellLabel(new GeoHexbinMark { Aggregate = GeoHexbinAggregate.Mean }, TwoClusters());

        AssertThat(counted).IsEqual("3 (3 row(s))");
        AssertThat(summed).IsEqual("1.2 (3 row(s))");
        AssertThat(averaged).IsEqual("0.4 (3 row(s))");
    }

    /// <summary>The label the mark reports for the cell the first cluster falls in.</summary>
    private static string? CellLabel(Mark mark, List<DataRow> rows)
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, mark, rows);
        chart.Encode(Channel.Size, "value");
        // A fixed domain makes the mapped sizes exact: 2, 4 and 6 become 0.2, 0.4 and 0.6.
        chart.Scale(Channel.Size, new LinearScale(0.0, 10.0));
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var inCluster = chart.GeoViewport!.Project(0.2, 0.2, plot);
        var hit = chart.HitTest(inCluster);
        return hit?.Label;
    }

    /// <summary>
    /// The cell colours are baked into the projected cells, so editing the colour scale's gradient in place has
    /// to rebuild them; otherwise the cells keep the old ramp while the legend shows the new one.
    /// </summary>
    [TestCase]
    public void EditingTheColourGradientRebuildsTheCells()
    {
        var canvas = new FakeCanvas2D();
        var scale = new SequentialColorScale(0.0, 10.0) { Gradient = [Colors.Black, Colors.White] };
        using var chart = ChartWith(canvas, new GeoHexbinMark(), TwoClusters());
        chart.Scale(Channel.Color, scale);
        chart.Render();
        int before = canvas.FillColors.Count;

        scale.Gradient = [Colors.Red, Colors.Blue];
        chart.Render();

        var fills = canvas.FillColors.Skip(before).Skip(1).ToList();   // the frame's background first
        AssertThat(fills.Count).IsEqual(2);
        AssertThat(fills.Any(color => color == scale.MapColor(3.0))).IsTrue();
        AssertThat(fills.Any(color => color == scale.MapColor(1.0))).IsTrue();
    }

    /// <summary>The ring width is read when the cell is drawn, so changing it does not need a new projection.</summary>
    [TestCase]
    public void ChangingTheStrokeWidthRedrawsTheCells()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoHexbinMark { StrokeWidth = 0f };
        using var chart = ChartWith(canvas, mark, TwoClusters());
        chart.Render();
        AssertThat(canvas.StrokeWidths.Count).IsEqual(0);

        mark.StrokeWidth = 2f;
        chart.Render();

        AssertThat(canvas.StrokeWidths.Count).IsEqual(2);
        AssertThat(canvas.StrokeWidths.All(width => width == 2f)).IsTrue();
    }

    [TestCase]
    public void NoRowsDrawNothing()
    {
        var (cells, _) = Draw(new GeoHexbinMark(), []);

        AssertThat(cells).IsEqual(0);
    }

    [TestCase]
    public void TheCellsTileTheirGridWithoutOverlappingCorners()
    {
        // The lattice and the drawn hexagon have to agree, and so do the two axes: a pointy-topped grid whose
        // cells are drawn flat-topped overlaps its neighbours at the corners (2R wide where √3·R of room is
        // wanted), and a lattice built without the frame's aspect spaces its rows for a world as tall as it is
        // wide. Either way the cells no longer tile - so every cell has to meet each of its six neighbours along
        // exactly one edge, both on a square world and on one twice as wide as it is tall.
        AssertThat(GridProblem(worldWidth: 1f, worldHeight: 1f)).IsEqual("");
        AssertThat(GridProblem(worldWidth: 2f, worldHeight: 1f)).IsEqual("");
    }

    /// <summary>
    /// What is wrong with the honeycomb of a frame that size, or an empty string when its cells tile the grid.
    /// </summary>
    private static string GridProblem(float worldWidth, float worldHeight)
    {
        var canvas = new FakeCanvas2D();
        using var chart = new Chart(canvas) { Width = 480f, Height = 320f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, worldWidth, worldHeight));
        chart.Data(TwoClusters());
        chart.Mark(new GeoHexbinMark());
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat");
        chart.SetGeoViewport(0.5, 0.5, 0.0);
        chart.Render();

        const double Radius = 0.05;
        var plot = chart.CurrentPlotArea!.Value;
        var viewport = chart.GeoViewport!;
        var frame = viewport.Frame;
        float screenRadius = (float)(Radius * viewport.WorldWidthPixels);

        Vector2 Centre(int q, int r)
        {
            var (u, v) = GeoHexbinMark.CentreOf(q, r, Radius, frame.Aspect);
            var (x, y) = frame.Denormalize(u, v);
            return viewport.Project(x, y, plot);
        }

        var origin = GeoHexbinMark.Hexagon(Centre(0, 0), screenRadius);
        foreach (var (q, r) in new[] { (1, 0), (1, -1), (0, -1), (-1, 0), (-1, 1), (0, 1) })
        {
            var centre = Centre(q, r);
            float apart = centre.DistanceTo(Centre(0, 0));
            float wanted = screenRadius * (float)Math.Sqrt(3.0);
            if (MathF.Abs(apart - wanted) > 0.5f)
                return $"cell ({q},{r}) sits {apart:F2}px from its neighbour, not the {wanted:F2}px its radius gives";

            int shared = 0;
            foreach (var corner in origin)
            {
                foreach (var candidate in GeoHexbinMark.Hexagon(centre, screenRadius))
                {
                    if (corner.DistanceTo(candidate) < 0.01f) shared++;
                }
            }
            if (shared != 2) return $"cell ({q},{r}) shares {shared} corner(s) with its neighbour, want 2";
        }
        return "";
    }
}
