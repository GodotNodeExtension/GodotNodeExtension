namespace GodotNodeExtension.Tests.GodotChart.Geo;

using System.Collections.Generic;
using GdUnit4;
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
        // The two readings disagree for the same cell: the count reading is the number of rows in it, the mean
        // reading is the mean of their values (mapped through the size scale). Both say how many rows the cell
        // holds, which is what the label carries beside the value.
        string? counted = CellLabel(new GeoHexbinMark(), TwoClusters());
        string? averaged = CellLabel(new GeoHexbinMark { Aggregate = GeoHexbinAggregate.Mean }, TwoClusters());

        AssertThat(counted).IsNotNull();
        AssertThat(averaged).IsNotNull();
        if (counted is null || averaged is null) return;

        AssertThat(counted).IsNotEqual(averaged);
        AssertThat(counted.Contains("3 row")).IsTrue();
        AssertThat(averaged.Contains("3 row")).IsTrue();
    }

    /// <summary>The label the mark reports for the cell the first cluster falls in.</summary>
    private static string? CellLabel(Mark mark, List<DataRow> rows)
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, mark, rows);
        chart.Encode(Channel.Size, "value");
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var inCluster = chart.GeoViewport!.Project(0.2, 0.2, plot);
        var hit = chart.HitTest(inCluster);
        return hit?.Label;
    }

    [TestCase]
    public void NoRowsDrawNothing()
    {
        var (cells, _) = Draw(new GeoHexbinMark(), []);

        AssertThat(cells).IsEqual(0);
    }
}
