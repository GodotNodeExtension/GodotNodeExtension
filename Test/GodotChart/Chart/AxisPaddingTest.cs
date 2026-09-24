namespace GodotNodeExtension.Tests.GodotChart;

using System;
using System.Collections.Generic;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Component.GodotChart.Canvas;
using GodotNodeExtension.Component.GodotChart.Marks;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// The two axis framing steps that run between the fit and the sticky margin (<c>Chart.Scales.cs</c>, order:
/// fit -> <c>ApplyMarkExtents</c> -> <c>ApplyAxisPadding</c> -> sticky margin -> locks -> zoom windows):
/// <see cref="Mark.PlotExtentPixels"/>, the width a mark draws <i>out of</i> its data position, and
/// <see cref="Chart.AutoScalePadding"/>, the switch that keeps a chart whose marks draw no width off the axis
/// line.
/// <para>
/// Two things about it differ from <see cref="AxisConfig.AutoScaleMargin"/> by design: the room is decided by
/// the chart (a boolean and what the marks declare - there is no number to fill in), and it moves the domain
/// so the <i>data</i> does not touch the axis, while a margin is a band the axis holds around the data so its
/// ticks do not jitter. The acceptance criterion is the reported bug: the dot at the smallest and the largest
/// value used to be centred on the plot edge with half of it clipped away.
/// </para>
/// <para>
/// The numbers are hand-checkable. Over x = 1, 2, 3 and y = 5, 9, 7 the fit produces X = 1..3 (no zero
/// baseline on X) and Y = 0..10 (a value axis keeps zero, and 9 is rounded out to the next tick step of 2).
/// An extent is converted into data units with the edge of the chart - 400 x 300 here, since the plot
/// rectangle is not known while the scales are fitted.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class AxisPaddingTest
{
    /// <summary>
    /// How much of a symbol may still be cut by the plot edge, in pixels. The framing measures against the plot
    /// the chart <i>reserves</i> (its edge minus the axis padding) because the real plot rectangle is only
    /// known after the layout has measured the labels (see <c>Chart.ReservedPlotPixels</c>), so a chart whose
    /// title, legend or wide labels take more room than that can still clip a fraction of a large symbol. On
    /// the charts below - no title, no legend, labels that fit their padding - there is nothing left over.
    /// </summary>
    private const float ResidualPixels = 0.5f;

    /// <summary>The radius the scatter cases draw with when the size channel is not bound.</summary>
    private const float DotRadius = 6f;

    /// <summary>Tolerance of the domain comparisons: an extent is a float divided by the chart's plot.</summary>
    private const double Tolerance = 1e-6;

    /// <summary>Data of the scatter cases: the outermost points sit on the fitted ends of X (1 and 3).</summary>
    private static List<DataRow> Scatter() =>
    [
        TestContexts.Row(("x", 1.0), ("y", 5.0), ("size", 9.0)),
        TestContexts.Row(("x", 2.0), ("y", 9.0), ("size", 2.0)),
        TestContexts.Row(("x", 3.0), ("y", 7.0), ("size", 5.0)),
    ];

    /// <summary>A chart over <see cref="Scatter"/> with one mark, 400 x 300 like the other scale suites.</summary>
    /// <param name="canvas">Canvas to draw on.</param>
    /// <param name="mark">The mark the chart draws.</param>
    /// <param name="sizeChannel">Whether the size channel is bound (a bubble) or not (a scatter).</param>
    /// <param name="padding">Value of the chart's <see cref="Chart.AutoScalePadding"/>.</param>
    /// <param name="width">Chart width in pixels.</param>
    /// <param name="height">Chart height in pixels.</param>
    private static Chart ScatterChart(FakeCanvas2D canvas, Mark mark, bool sizeChannel = true,
                                      bool padding = false, float width = 400f, float height = 300f)
    {
        var chart = new Chart(canvas) { Width = width, Height = height, AutoScalePadding = padding };
        chart.Data(Scatter());
        chart.Encode(Channel.X, "x");
        chart.Encode(Channel.Y, "y");
        if (sizeChannel) chart.Encode(Channel.Size, "size");
        chart.Mark(mark);
        return chart;
    }

    /// <summary>The chart's window on a channel, asserting it has a numeric one.</summary>
    private static (double Min, double Max) Domain(Chart chart, Channel channel)
    {
        AssertThat(chart.TryGetDomain(channel, out double min, out double max)).IsTrue();
        return (min, max);
    }

    /// <summary>Compare a computed domain bound against the hand-computed one.</summary>
    private static void Approx(double actual, double expected, double tolerance = Tolerance)
        => AssertThat(Math.Abs(actual - expected) <= tolerance).IsTrue();

    /// <summary>Screen position of one data point: the scales map it, the plot maps the result.</summary>
    private static (double X, double Y) ScreenOf(Chart chart, PlotArea plot, double x, double y)
    {
        var (xMin, xMax) = Domain(chart, Channel.X);
        var (yMin, yMax) = Domain(chart, Channel.Y);
        return (plot.MapX((x - xMin) / (xMax - xMin)), plot.MapY((y - yMin) / (yMax - yMin)));
    }

    // ── What the marks declare ──────────────────────────────────────────────

    /// <summary>
    /// The width each mark declares it draws outside its data position. This is what the fit reads, so a wrong
    /// answer is either a clipped symbol (too small) or a gap between the data and the axis (too large).
    /// </summary>
    [TestCase]
    public void TheMarksDeclareTheWidthTheyDrawOutsideTheirData()
    {
        // A point: the largest radius the size channel can ask for, over the radius it draws without one.
        var point = new PointMark();
        float themed = ChartTheme.Default.PointSizeMin + ChartTheme.Default.PointSizeRange;
        AssertThat(point.PlotExtentOn(Channel.X)).IsEqual(MathF.Max(point.DefaultRadius, themed));
        AssertThat(point.PlotExtentOn(Channel.Y)).IsEqual(point.PlotExtentOn(Channel.X));

        // The mark's own bounds win over the theme's when they are set.
        var bubble = new PointMark { MinRadius = 6f, RadiusRange = 14f };
        AssertThat(bubble.PlotExtentOn(Channel.Y)).IsEqual(20f);

        // A lollipop's head, and nothing for the stem it sits on.
        AssertThat(new LollipopMark().PlotExtentOn(Channel.Y)).IsEqual(new LollipopMark().DotRadius);

        // A milestone marker reaches along the event axis only: its Y comes from a lane scale, never from a
        // value, so the lane axis has no width to make room for.
        var milestone = new MilestoneMark();
        AssertThat(milestone.PlotExtentOn(Channel.X)).IsEqual(milestone.MarkerRadius);
        AssertThat(milestone.PlotExtentOn(Channel.Y)).IsEqual(0f);

        // Marks that occupy their slot (a bar's band, a cell, a band's own width) and a line stroked along the
        // data put nothing on an edge: they are the charts the option is for, not marks with a width.
        AssertThat(new IntervalMark().PlotExtentOn(Channel.X)).IsEqual(0f);
        AssertThat(new LineMark().PlotExtentOn(Channel.X)).IsEqual(0f);
        AssertThat(new ProbeMark().PlotExtentOn(Channel.Y)).IsEqual(0f);
    }

    // ── A mark with a drawn width is never cut off ──────────────────────────

    /// <summary>
    /// The acceptance criterion of the feature, and the bug it was reported for: the dots at the smallest and
    /// the largest X used to be centred <i>on</i> the plot edge, so the outline clipped half of them away. The
    /// fit now moves the axis out by the radius they draw with.
    /// </summary>
    [TestCase]
    public void ADotOnTheEdgeOfTheDataKeepsItsOutlineInsideThePlot()
    {
        var chart = ScatterChart(new FakeCanvas2D(), new PointMark { MinRadius = DotRadius, RadiusRange = 0f });
        chart.Render();
        var plot = chart.CurrentPlotArea!.Value;

        // The outermost rows, drawn with the radius the mark declares (MinRadius + mapped * 0): the fitted
        // domain is 0.97..3.03 on X and -0.2..10.2 on Y, i.e. the radius converted over 400/300px on each side.
        foreach (var (x, y) in new[] { (1.0, 5.0), (3.0, 7.0) })
        {
            var (cx, cy) = ScreenOf(chart, plot, x, y);
            AssertThat(cx - DotRadius).IsGreaterEqual(plot.X - ResidualPixels);
            AssertThat(cx + DotRadius).IsLessEqual(plot.X + plot.Width + ResidualPixels);
            AssertThat(cy - DotRadius).IsGreaterEqual(plot.Y - ResidualPixels);
            AssertThat(cy + DotRadius).IsLessEqual(plot.Y + plot.Height + ResidualPixels);
        }
    }

    /// <summary>
    /// A bubble is the case the report was about: its radius follows the size channel, so the mark declares the
    /// largest radius it can draw (<c>MinRadius + RadiusRange</c>) and the axis is widened by that much - not
    /// by the radius of the row that happens to sit at the edge, which the fit cannot know yet.
    /// </summary>
    [TestCase]
    public void ABubbleOnTheEdgeOfTheDataPushesTheAxisOutByItsLargestRadius()
    {
        var chart = ScatterChart(new FakeCanvas2D(), new PointMark { MinRadius = 6f, RadiusRange = 14f });
        chart.Render();
        var plot = chart.CurrentPlotArea!.Value;

        // The largest bubble of the table (20px of radius) sits on the fitted ends of both axes: x = 1 (its
        // size is the top of the fitted size range) and y = 5 (the smallest value). The axis moved out by at
        // least the radius converted over the chart - 20px of a 2-unit span across, of a 10-unit span up.
        var (xMin, _) = Domain(chart, Channel.X);
        var (yMin, _) = Domain(chart, Channel.Y);
        AssertThat(1.0 - xMin >= 20.0 * 2.0 / 400.0).IsTrue();
        AssertThat(0.0 - yMin >= 20.0 * 10.0 / 300.0).IsTrue();

        var (cx, cy) = ScreenOf(chart, plot, 1.0, 5.0);
        AssertThat(cx - 20.0).IsGreaterEqual(plot.X - ResidualPixels);
        AssertThat(cx + 20.0).IsLessEqual(plot.X + plot.Width + ResidualPixels);
        AssertThat(cy - 20.0).IsGreaterEqual(plot.Y - ResidualPixels);
        AssertThat(cy + 20.0).IsLessEqual(plot.Y + plot.Height + ResidualPixels);
    }

    // ── The option: a chart that has no width of its own ────────────────────

    /// <summary>
    /// The regression guard for every chart that asks for nothing: with the option off (its default) and a mark
    /// that draws no width outside its data, the fitted domains are the data's own range - X exactly 1..3 and Y
    /// exactly 0..10, the same numbers as before the framing steps existed.
    /// </summary>
    [TestCase]
    public void AMarkWithoutADrawnWidthKeepsTheFittedDomainBitForBit()
    {
        var chart = ScatterChart(new FakeCanvas2D(), new ProbeMark());
        chart.Render();

        var (xMin, xMax) = Domain(chart, Channel.X);
        var (yMin, yMax) = Domain(chart, Channel.Y);
        AssertThat(xMin).IsEqual(1.0);
        AssertThat(xMax).IsEqual(3.0);
        AssertThat(yMin).IsEqual(0.0);
        AssertThat(yMax).IsEqual(10.0);
    }

    /// <summary>
    /// The option itself, on a chart whose marks draw no width (a line, an area): both ends of every fitted
    /// axis move by <c>max(2% of the span, 4px in data units)</c>. On this chart the 2% is the larger of the
    /// two on both axes.
    /// </summary>
    [TestCase]
    public void TheOptionPadsAnAxisWithoutDrawnWidthByTwoPercentOfItsSpan()
    {
        var chart = ScatterChart(new FakeCanvas2D(), new ProbeMark(), padding: true);
        chart.Render();

        // X: 2% of the 2-unit span is 0.04, the 4px floor over 400px only 0.02.
        var (xMin, xMax) = Domain(chart, Channel.X);
        Approx(xMin, 0.96);
        Approx(xMax, 3.04);

        // Y: 2% of the 10-unit span is 0.2, the 4px floor over 300px 0.133.
        var (yMin, yMax) = Domain(chart, Channel.Y);
        Approx(yMin, -0.2);
        Approx(yMax, 10.2);
    }

    /// <summary>
    /// The other half of the same rule: on a chart narrow enough that 2% of the span is less than 4px, the
    /// pixel floor decides - 2% of a narrow axis is a hairline, while 4px is a visible standoff.
    /// </summary>
    [TestCase]
    public void TheFourPixelFloorDecidesOnANarrowChart()
    {
        var chart = ScatterChart(new FakeCanvas2D(), new ProbeMark(), padding: true, width: 220f, height: 140f);
        chart.Render();

        // The plot the chart reserves is 150px across (220 minus the 50/20 axis padding) and 80px up (140
        // minus 20/40): 4px is 0.0533 of the 2-unit X span and 0.5 of the 10-unit Y span, both more than 2%.
        var (xMin, xMax) = Domain(chart, Channel.X);
        Approx(xMin, 1.0 - 4.0 * 2.0 / 150.0);
        Approx(xMax, 3.0 + 4.0 * 2.0 / 150.0);

        var (yMin, yMax) = Domain(chart, Channel.Y);
        Approx(yMin, -0.5);
        Approx(yMax, 10.5);
    }

    /// <summary>
    /// The option is per axis on <see cref="AxisConfig"/> (and one switch for the whole chart on
    /// <see cref="Chart.AutoScalePadding"/>): configuring the Y axis alone leaves X exactly on the data, which
    /// is what a chart that wants breathing space on one axis only asks for.
    /// </summary>
    [TestCase]
    public void TheAxisConfigSwitchPadsItsOwnAxisOnly()
    {
        var chart = ScatterChart(new FakeCanvas2D(), new ProbeMark());
        chart.YAxis(new AxisConfig { AutoScalePadding = true });
        chart.Render();

        var (xMin, xMax) = Domain(chart, Channel.X);
        AssertThat(xMin).IsEqual(1.0);
        AssertThat(xMax).IsEqual(3.0);

        var (yMin, yMax) = Domain(chart, Channel.Y);
        Approx(yMin, -0.2);
        Approx(yMax, 10.2);
    }

    /// <summary>
    /// The extent of a symbol and the option are two reasons to widen one axis, and an axis is widened once:
    /// the larger of the two decides, so a scatter chart looks the same whether or not the padding is on. A sum
    /// would leave a gap between the data and the axis that nothing asks for.
    /// </summary>
    [TestCase]
    public void AMarkExtentAndTheOptionDoNotAddUp()
    {
        var off = ScatterChart(new FakeCanvas2D(), new PointMark { MinRadius = 30f, RadiusRange = 0f });
        var on = ScatterChart(new FakeCanvas2D(), new PointMark { MinRadius = 30f, RadiusRange = 0f },
                              padding: true);
        off.Render();
        on.Render();

        // A 30px radius is larger than the 0.15 the option would ask for on a 2-unit span, and the two charts
        // agree on the domain it produces - down to the last bit.
        var (offMin, offMax) = Domain(off, Channel.X);
        var (onMin, onMax) = Domain(on, Channel.X);
        AssertThat(onMin).IsEqual(offMin);
        AssertThat(onMax).IsEqual(offMax);
        AssertThat(1.0 - offMin >= 30.0 * 2.0 / 400.0).IsTrue();
    }

    // ── What outranks the framing ───────────────────────────────────────────

    /// <summary>
    /// A pinned domain is the host's decision and a category axis has no ends to widen: neither is touched by
    /// either step. The Y axis of the same chart is padded, so this is about the skip and not about the whole
    /// chart staying put.
    /// </summary>
    [TestCase]
    public void APinnedDomainAndACategoryAxisAreLeftAlone()
    {
        var bars = new Chart(new FakeCanvas2D()) { Width = 400f, Height = 300f, AutoScalePadding = true };
        bars.Data([TestContexts.Row(("cat", "A"), ("value", 10.0)),
                   TestContexts.Row(("cat", "B"), ("value", 20.0))]);
        bars.Encode(Channel.X, "cat");
        bars.Encode(Channel.Y, "value");
        bars.Mark(new IntervalMark());
        bars.Render();

        // An ordinal axis has no numeric window at all - nothing to pad, and nothing the reader could compare.
        AssertThat(bars.TryGetDomain(Channel.X, out _, out _)).IsFalse();
        var (barMin, barMax) = Domain(bars, Channel.Y);
        Approx(barMin, -0.4);
        Approx(barMax, 20.4);

        // A pinned X domain is what the host asked for, down to the last bit.
        var pinned = ScatterChart(new FakeCanvas2D(), new ProbeMark(), padding: true);
        pinned.ScaleDomain(Channel.X, 0, 4);
        pinned.Render();
        var (pinMin, pinMax) = Domain(pinned, Channel.X);
        AssertThat(pinMin).IsEqual(0.0);
        AssertThat(pinMax).IsEqual(4.0);
    }

    /// <summary>
    /// A scale the host installed by hand is not an automatically fitted one, so the framing leaves it alone
    /// while the auto-fitted axis next to it still moves.
    /// </summary>
    [TestCase]
    public void AHandInstalledScaleIsNotFramed()
    {
        var chart = ScatterChart(new FakeCanvas2D(), new ProbeMark(), padding: true);
        chart.Scale(Channel.X, new LinearScale(2, 8));
        chart.Render();

        var (xMin, xMax) = Domain(chart, Channel.X);
        AssertThat(xMin).IsEqual(2.0);
        AssertThat(xMax).IsEqual(8.0);

        var (yMin, yMax) = Domain(chart, Channel.Y);
        Approx(yMin, -0.2);
        Approx(yMax, 10.2);
    }

    /// <summary>
    /// A gesture outranks the automatic framing: once the reader has framed the axis, a rebuild must not widen
    /// it back - the window they set is the window they get, exactly as it is for the sticky margin.
    /// </summary>
    [TestCase]
    public void AZoomWindowOutranksThePadding()
    {
        var chart = ScatterChart(new FakeCanvas2D(), new ProbeMark(), padding: true);
        chart.Render();

        AssertThat(chart.ZoomDomain(Channel.X, 0.5)).IsTrue();
        var (zoomMin, zoomMax) = Domain(chart, Channel.X);

        chart.Render();
        var (afterMin, afterMax) = Domain(chart, Channel.X);
        AssertThat(afterMin).IsEqual(zoomMin);
        AssertThat(afterMax).IsEqual(zoomMax);

        // Narrower than the fitted 1..3 span: the window is the one the gesture asked for, with no padding
        // applied on top of it.
        AssertThat(zoomMax - zoomMin < 2.0).IsTrue();
    }

    // ── The view's export reaches the axes ──────────────────────────────────

    /// <summary>
    /// <see cref="ChartView"/> is how a scene uses the feature (nothing here needs code), and its one switch
    /// has to reach <i>every</i> automatically fitted axis - the X axis included, which is the axis that had no
    /// way at all to keep the data off its edge before (<see cref="ChartView.YAxisAutoScaleMargin"/> only ever
    /// reached the value axes).
    /// </summary>
    [TestCase]
    public void TheViewSwitchReachesBothAxes()
    {
        var view = new ChartView
        {
            Size = new Vector2(320f, 200f),
            Kind = ChartKind.Line,
            XField = "x",
            YField = "value",
            CanvasFactory = (_, _) => new FakeCanvas2D(),
            AutoScalePadding = true,
        };
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(view);
        try
        {
            var rows = new List<DataRow>
            {
                TestContexts.Row(("x", 0.0), ("value", 10.0)),
                TestContexts.Row(("x", 1.0), ("value", 20.0)),
            };
            view.SetData(rows);
            for (int frame = 0; frame < 2; frame++)
            {
                view._Process(0.016f);
                foreach (var child in view.GetChildren(includeInternal: true))
                    if (child is Canvas2DControl surface) surface._Process(0.016f);
            }

            AssertThat(view.Chart is not null).IsTrue();
            // X is 0..1, so 2% of its span is 0.02 - more than the 4px over the 250px the view's chart
            // reserves for its plot. The tolerance covers the canvas size the view reports.
            AssertThat(view.Chart!.TryGetDomain(Channel.X, out double xMin, out double xMax)).IsTrue();
            Approx(xMin, -0.02, 1e-3);
            Approx(xMax, 1.02, 1e-3);

            // Y fits 0..20, so 2% of its span (0.4) is the answer, padded or floored.
            AssertThat(view.Chart.TryGetDomain(Channel.Y, out double yMin, out double yMax)).IsTrue();
            AssertThat(yMin < 0.0).IsTrue();
            AssertThat(yMax > 20.0).IsTrue();
        }
        finally
        {
            try
            {
                view.GetParent()?.RemoveChild(view);
            }
            finally
            {
                view.Free();
            }
        }
    }
}
