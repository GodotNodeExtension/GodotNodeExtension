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
/// Behaviour specification for <see cref="GeoPathMark"/>: one stroke per line of the geometry, the width from
/// the size channel, the colour from the joined row, the geometry-layer mode (no colour channel), and the hit
/// test that measures the distance to the polyline.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoPathMarkTest
{
    /// <summary>Two routes through the framed window, as line features.</summary>
    private static List<GeoFeature> Routes()
    {
        var builder = new GeoGeometryBuilder();
        return
        [
            builder.Line((0, 40), (8, 45), (16, 50)).Feature("A", "A"),
            builder.Line((5, 55), (12, 52), (18, 58)).Feature("B", "B"),
        ];
    }

    private static Chart ChartWith(FakeCanvas2D canvas, Mark mark, List<DataRow> rows, bool shade = true)
    {
        var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 24.0, 80.0));
        chart.Data(rows);
        chart.Mark(mark);
        if (shade) chart.Encode(Channel.Color, "value");
        chart.Encode(Channel.Size, "value");
        chart.SetGeoViewport(12.0, 50.0, 2.0);
        return chart;
    }

    /// <summary>Draw one chart and report what the mark itself stroked (the frame draws a background).</summary>
    private static (int Strokes, FakeCanvas2D Canvas) Draw(Mark mark, List<DataRow> rows, bool shade = true)
    {
        var baselineCanvas = new FakeCanvas2D();
        using (var baseline = ChartWith(baselineCanvas, new GeoAreaMark { Features = [] }, rows, shade))
            baseline.Render();

        var canvas = new FakeCanvas2D();
        using (var chart = ChartWith(canvas, mark, rows, shade)) chart.Render();
        return (canvas.StrokeCount - baselineCanvas.StrokeCount, canvas);
    }

    [TestCase]
    public void EveryLineOfEveryFeatureIsStroked()
    {
        var mark = new GeoPathMark { Features = Routes(), Missing = GeoJoinMissing.Silent };
        var rows = new List<DataRow>
        {
            TestContexts.Row(("name", "A"), ("value", 30.0)),
            TestContexts.Row(("name", "B"), ("value", 70.0)),
        };

        var (strokes, canvas) = Draw(mark, rows);

        AssertThat(strokes).IsEqual(2);
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
    }

    [TestCase]
    public void TheSizeChannelDrivesTheWidth()
    {
        var mark = new GeoPathMark { Features = Routes(), MinWidth = 2f, MaxWidth = 18f,
                                     Missing = GeoJoinMissing.Silent };
        var rows = new List<DataRow>
        {
            TestContexts.Row(("name", "A"), ("value", 10.0)),
            TestContexts.Row(("name", "B"), ("value", 90.0)),
        };

        var (_, canvas) = Draw(mark, rows);

        AssertThat(canvas.StrokeWidths.Count).IsEqual(2);
        AssertThat(canvas.StrokeWidths[0]).IsEqual(2f);
        AssertThat(canvas.StrokeWidths[1]).IsEqual(18f);
    }

    [TestCase]
    public void WithoutAColourChannelTheLinesAreTheGeometryLayer()
    {
        var mark = new GeoPathMark { Features = Routes(), Missing = GeoJoinMissing.Silent };
        var rows = new List<DataRow> { TestContexts.Row(("name", "A"), ("value", 10.0)) };

        var (strokes, canvas) = Draw(mark, rows, shade: false);

        // One line per feature, all of them in the mark's own outline colour: the network a data layer sits on.
        AssertThat(strokes).IsEqual(2);
        AssertThat(canvas.StrokeColors[0]).IsEqual(mark.LineColor);
    }

    [TestCase]
    public void ARowWithoutAColourIsDrawnInTheLineColour()
    {
        var mark = new GeoPathMark { Features = Routes(), Missing = GeoJoinMissing.Silent };
        var rows = new List<DataRow> { TestContexts.Row(("name", "A"), ("value", 10.0)) };

        var (strokes, canvas) = Draw(mark, rows);

        AssertThat(strokes).IsEqual(2);
        AssertThat(canvas.StrokeColors[1]).IsEqual(mark.LineColor);
    }

    [TestCase]
    public void AHitLandsOnTheLine()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoPathMark { Features = Routes(), Missing = GeoJoinMissing.Silent };
        var rows = new List<DataRow>
        {
            TestContexts.Row(("name", "A"), ("value", 30.0)),
            TestContexts.Row(("name", "B"), ("value", 70.0)),
        };
        using var chart = ChartWith(canvas, mark, rows);
        chart.Render();

        var viewport = chart.GeoViewport!;
        var plot = chart.CurrentPlotArea!.Value;
        var onLine = viewport.Project(8.0, 45.0, plot);
        var awayFromIt = viewport.Project(20.0, 42.0, plot);

        var hit = chart.HitTest(onLine);
        AssertThat(hit is not null).IsTrue();
        AssertThat(hit!.MarkType).IsEqual(nameof(GeoPathMark));
        AssertThat(chart.HitTest(awayFromIt) is null).IsTrue();
    }

    /// <summary>
    /// The line colours are baked into the projected lines, so editing an identity scale's fallback palette in
    /// place has to rebuild them; otherwise the lines keep the old palette.
    /// </summary>
    [TestCase]
    public void EditingTheColourPaletteRebuildsTheLines()
    {
        var canvas = new FakeCanvas2D();
        var scale = new IdentityColorScale { Palette = [Colors.Red, Colors.Blue] };
        scale.Fit(new object[] { 30.0, 70.0 });
        var rows = new List<DataRow>
        {
            TestContexts.Row(("name", "A"), ("value", 30.0)),
            TestContexts.Row(("name", "B"), ("value", 70.0)),
        };
        var mark = new GeoPathMark { Features = Routes(), Missing = GeoJoinMissing.Silent };
        using var chart = ChartWith(canvas, mark, rows);
        chart.Scale(Channel.Color, scale);
        chart.Render();
        int before = canvas.StrokeColors.Count;

        scale.Palette = [Colors.Green, Colors.Yellow];
        chart.Render();

        var strokes = canvas.StrokeColors.Skip(before).ToList();
        AssertThat(strokes.Count).IsEqual(2);
        AssertThat(strokes.Any(color => color == scale.MapColor(30.0))).IsTrue();
        AssertThat(strokes.Any(color => color == scale.MapColor(70.0))).IsTrue();
    }
}
