namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;
using System.Collections.Generic;
using GdUnit4;
using GodotNodeExtension.Component.GodotChart;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for <see cref="GeoGraphMark"/>: one stroke per edge and one fill per node, an arrow
/// only where the edge has a direction, the geometry-layer contract (nothing is hit-tested), and the table a
/// page has - rows with a coordinate are the nodes, rows with a source and a target are the edges - turned into
/// a graph by the chart.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoGraphMarkTest
{
    /// <summary>Three nodes in a triangle, joined both ways on one edge and one way on the others.</summary>
    private static GeoGraph Triangle() => new GeoGraphBuilder()
        .Node("a", 0.2, 0.2, "A")
        .Node("b", 0.8, 0.3, "B")
        .Node("c", 0.5, 0.8, "C")
        .Edge("a", "b", 3.0, directed: true)
        .Edge("b", "c")
        .Edge("c", "a")
        .Build();

    private static Chart ChartWith(FakeCanvas2D canvas, Mark mark)
    {
        var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Mark(mark);
        chart.SetGeoViewport(0.5, 0.5, 0.0);
        return chart;
    }

    /// <summary>Draw the mark and report what it asked the canvas for (the frame draws a background of its own).</summary>
    private static (int Strokes, int Fills, FakeCanvas2D Canvas) Draw(Mark mark, List<DataRow>? rows = null)
    {
        var baselineCanvas = new FakeCanvas2D();
        using (var baseline = ChartWith(baselineCanvas, new GeoAreaMark { Features = [] }))
        {
            if (rows is not null) baseline.Data(rows);
            baseline.Render();
        }

        var canvas = new FakeCanvas2D();
        using (var chart = ChartWith(canvas, mark))
        {
            if (rows is not null) chart.Data(rows);
            chart.Render();
        }
        return (canvas.StrokeCount - baselineCanvas.StrokeCount,
                canvas.FillCount - baselineCanvas.FillCount, canvas);
    }

    [TestCase]
    public void EveryEdgeIsStrokedAndEveryNodeIsFilled()
    {
        // Three edges, but the directed one needs its arrow too: the head is a second stroke on that edge.
        var (strokes, fills, canvas) = Draw(new GeoGraphMark { Graph = Triangle() });

        AssertThat(strokes).IsEqual(4);
        AssertThat(fills).IsEqual(3);
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
    }

    [TestCase]
    public void WithoutDirectionsNoArrowIsDrawn()
    {
        var undirected = new GeoGraphBuilder()
            .Node("a", 0.2, 0.2).Node("b", 0.8, 0.3).Node("c", 0.5, 0.8)
            .Edge("a", "b").Edge("b", "c").Edge("c", "a")
            .Build();

        var (strokes, fills, _) = Draw(new GeoGraphMark { Graph = undirected });

        AssertThat(strokes).IsEqual(3);
        AssertThat(fills).IsEqual(3);
    }

    [TestCase]
    public void ANodeOfNoRadiusIsNotDrawn()
    {
        var (strokes, fills, _) = Draw(new GeoGraphMark { Graph = Triangle(), NodeRadius = 0f });

        AssertThat(strokes).IsEqual(4);
        AssertThat(fills).IsEqual(0);
    }

    [TestCase]
    public void TheGeometryLayerIsNotHitTested()
    {
        // The layers a page puts over the graph are what a reader interacts with; the graph itself answers
        // nothing, which is the contract every geometry-layer mark keeps.
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, new GeoGraphMark { Graph = Triangle() });
        chart.Render();

        var node = chart.GeoViewport!.Project(0.5, 0.8, chart.CurrentPlotArea!.Value);
        AssertThat(chart.HitTest(node)).IsNull();
    }

    [TestCase]
    public void TwoTablesBecomeOneGraph()
    {
        // What a page with one table gets is the chart's convention (the render case covers that path); this
        // case pins the reading of the two tables themselves: a node row needs an id and a coordinate, an edge
        // row needs two ids and may carry the value it measures.
        var nodes = new List<DataRow>
        {
            TestContexts.Row(("id", "a"), ("lon", 0.2), ("lat", 0.2), ("name", "A")),
            TestContexts.Row(("id", "b"), ("lon", 0.8), ("lat", 0.3)),
            TestContexts.Row(("id", "c"), ("lon", 0.5), ("lat", 0.8)),
            TestContexts.Row(("id", "d"), ("lon", 0.9), ("lat", 0.9)),   // no edge reaches it: still a node
        };
        var edges = new List<DataRow>
        {
            TestContexts.Row(("source", "a"), ("target", "b"), ("value", 3.0)),
            TestContexts.Row(("source", "b"), ("target", "c"), ("value", 2.0)),
        };

        var graph = GeoGraphBuilder.FromRows(nodes, edges, idField: "id", xField: "lon", yField: "lat",
                                             nameField: "name", weightField: "value");

        AssertThat(graph.Nodes.Count).IsEqual(4);
        AssertThat(graph.Edges.Count).IsEqual(2);
        AssertThat(graph.Edges[0].Weight).IsEqual(3.0);
        AssertThat(graph.Nodes[0].Label).IsEqual("A");

        var (strokes, fills, _) = Draw(new GeoGraphMark { Graph = graph });
        AssertThat(strokes).IsEqual(2);
        AssertThat(fills).IsEqual(4);
    }
}
