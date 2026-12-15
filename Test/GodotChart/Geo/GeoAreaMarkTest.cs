namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;
using System;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Component.GodotChart.Canvas;
using GodotNodeExtension.Tests.Support;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for <see cref="GeoAreaMark"/>: shading regions by the row that joins to them,
/// the visible "no data" fill, the geometry-layer mode (no colour channel: outlines only), holes, and the
/// hit test that turns a pointer position back into a row.
/// <para>
/// The cases drive the mark through a <see cref="Chart"/>, so the plot rectangle, the scales and the
/// viewport are the ones a real chart hands out: a hit test at a screen position is then comparing against
/// exactly what was drawn.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoAreaMarkTest
{
    /// <summary>
    /// A plane frame of 0..100 units, so the geometry below is readable as pixels: the cases centre the
    /// viewport on the middle of a 0..100 square, whose hole sits where the chart's centre is.
    /// </summary>
    private static Chart ChartWith(ICanvas2D canvas, GeoAreaMark mark, List<DataRow> rows, bool shade = true)
    {
        var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 100.0, 100.0));
        // No legend: the cases count the mark's own fills, and a categorical colour channel would add a
        // swatch per value (the legend itself is covered elsewhere).
        chart.Legend(new LegendConfig { Position = LegendPosition.None });
        chart.Data(rows);
        chart.Mark(mark);
        chart.Encode(Channel.X, "cat");
        chart.Encode(Channel.Y, "value");
        if (shade) chart.Encode(Channel.Color, "value");
        chart.SetGeoViewport(50.0, 50.0, ZoomForAbout120Units());
        return chart;
    }

    /// <summary>
    /// Draw one chart and report what the mark itself added: the same chart without a mark draws the
    /// background (and whatever else a frame always draws), which is not what these cases are about.
    /// </summary>
    private static (int Fills, int Strokes, FakeCanvas2D Canvas) Draw(GeoAreaMark mark, List<DataRow> rows,
                                                                     bool shade = true)
    {
        var baselineCanvas = new FakeCanvas2D();
        using (var baseline = ChartWith(baselineCanvas, new GeoAreaMark { Features = [], RowField = "cat" },
                                        rows, shade))
        {
            baseline.Render();
        }

        var canvas = new FakeCanvas2D();
        using (var chart = ChartWith(canvas, mark, rows, shade)) chart.Render();
        return (canvas.FillCount - baselineCanvas.FillCount,
                canvas.StrokeCount - baselineCanvas.StrokeCount,
                canvas);
    }

    /// <summary>Zoom that shows roughly a quarter more than the 100 unit square across a 400 px plot.</summary>
    private static double ZoomForAbout120Units() => Math.Log2(100.0 / 120.0 * 400.0 / 256.0);

    /// <summary>Two square regions in the frame's units, side by side.</summary>
    private static List<GeoFeature> TwoAreas()
    {
        var builder = new GeoGeometryBuilder();
        return
        [
            builder.Polygon((10, 35), (50, 35), (50, 65), (10, 65)).Feature("A", "A"),
            builder.Polygon((55, 35), (95, 35), (95, 65), (55, 65)).Feature("B", "B"),
        ];
    }

    /// <summary>One big square with a small square hole where the chart's centre is.</summary>
    private static List<GeoFeature> Donut() =>
    [
        new GeoGeometryBuilder()
            .Polygon((10, 10), (90, 10), (90, 90), (10, 90))
            .Hole((45, 45), (45, 55), (55, 55), (55, 45))
            .Feature("A", "A"),
    ];

    private static List<DataRow> TwoRows() =>
    [
        TestContexts.Row(("cat", "A"), ("value", 10.0)),
        TestContexts.Row(("cat", "B"), ("value", 90.0)),
    ];

    /// <summary>A screen position inside region A, well away from its edges.</summary>
    private static Vector2 InsideA() => new(150f, 150f);

    // ── Shading ────────────────────────────────────────────────────────────

    [TestCase]
    public void EveryRegionIsFilledWithTheColourOfItsRow()
    {
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat" };

        var (fills, _, canvas) = Draw(mark, TwoRows());

        AssertThat(fills).IsEqual(2);
        // The frame fills the background first: the two regions are the fills after it.
        var regionFills = canvas.FillColors.Skip(1).ToList();
        AssertThat(regionFills.Count).IsEqual(2);
        AssertThat(regionFills[0]).IsNotEqual(regionFills[1]); // the value shades them
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
    }

    [TestCase]
    public void ARegionWithoutARowIsFilledWithTheNoDataColour()
    {
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat", Missing = GeoJoinMissing.Silent };

        var (fills, _, canvas) = Draw(mark, [TestContexts.Row(("cat", "A"), ("value", 10.0))]);

        AssertThat(fills).IsEqual(2);
        AssertThat(canvas.FillColors.Any(c => c == mark.NoDataColor)).IsTrue();
    }

    [TestCase]
    public void WithoutAColourChannelOnlyTheOutlinesAreDrawn()
    {
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat" };

        var (fills, strokes, canvas) = Draw(mark, TwoRows(), shade: false);

        // The geometry layer of a two-stage map: no fill at all, one outline per region.
        AssertThat(fills).IsEqual(0);
        AssertThat(strokes).IsEqual(2);
        AssertThat(canvas.StrokeColors.Any(c => c == mark.OutlineColor)).IsTrue();
    }

    [TestCase]
    public void AZeroBorderDrawsNoOutline()
    {
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat", StrokeWidth = 0f };

        var (fills, strokes, _) = Draw(mark, TwoRows());

        AssertThat(fills).IsEqual(2);
        AssertThat(strokes).IsEqual(0);
    }

    // ── Holes ──────────────────────────────────────────────────────────────

    [TestCase]
    public void AHoleIsNeitherFilledNorHit()
    {
        var canvas = new PathRecordingCanvas();
        var mark = new GeoAreaMark { Features = Donut(), RowField = "cat" };
        using var chart = ChartWith(canvas, mark, [TestContexts.Row(("cat", "A"), ("value", 10.0))]);
        chart.Render();

        var centre = new Vector2(200f, 150f);          // the hole sits here
        var inRing = centre + new Vector2(-60f, 0f);   // inside the square, outside the hole

        AssertThat(chart.HitTest(centre) is null).IsTrue();
        var hit = chart.HitTest(inRing);
        AssertThat(hit is not null).IsTrue();
        AssertThat(hit!.RowIndex).IsEqual(0);

        // The hole is carved out of the fill as well: the region's path has its outer ring and its hole ring
        // wound the opposite ways, so under the non-zero fill rule the centre has no winding while the square
        // itself does.
        var filled = canvas.Fills.Where(fill => fill.Rings.Count > 1).ToList();
        AssertThat(filled.Count).IsEqual(1);
        var region = filled[0];
        AssertThat(Winding(region.Rings, centre.X, centre.Y)).IsEqual(0);
        AssertThat(Winding(region.Rings, inRing.X, inRing.Y) != 0).IsTrue();
    }

    // ── Hit testing ────────────────────────────────────────────────────────

    [TestCase]
    public void AHitReportsTheJoinedRowAndTheMarkItCameFrom()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat" };
        using var chart = ChartWith(canvas, mark, TwoRows());
        chart.Render();

        var hit = chart.HitTest(InsideA());

        AssertThat(hit is not null).IsTrue();
        AssertThat(hit!.RowIndex).IsEqual(0);
        AssertThat(hit.Row!.Get<string>("cat")).IsEqual("A");
        AssertThat(hit.Label).Contains("A");
        AssertThat(hit.MarkType).IsEqual(nameof(GeoAreaMark));
    }

    [TestCase]
    public void ARegionWithoutARowStillHits()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat", Missing = GeoJoinMissing.Silent };
        using var chart = ChartWith(canvas, mark, [TestContexts.Row(("cat", "A"), ("value", 10.0))]);
        chart.Render();

        // The screen position of region B: no row joined to it, and it is still a region.
        var hit = chart.HitTest(new Vector2(330f, 150f));

        AssertThat(hit is not null).IsTrue();
        AssertThat(hit!.Row is null).IsTrue();
        AssertThat(hit.RowIndex).IsEqual(-1);
    }

    [TestCase]
    public void MovingTheMapMovesTheRegions()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat" };
        using var chart = ChartWith(canvas, mark, TwoRows());
        chart.Render();
        AssertThat(chart.HitTest(InsideA()) is not null).IsTrue();

        chart.SetGeoViewport(95.0, 95.0, chart.GeoViewport!.ZoomLevel);
        chart.Render();

        AssertThat(chart.HitTest(InsideA()) is null).IsTrue();
    }

    [TestCase]
    public void ShadeOffDrawsOutlinesEvenWhenAColourChannelIsBound()
    {
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat", Shade = false };

        var (fills, strokes, canvas) = Draw(mark, TwoRows());

        // The geometry layer of a two-stage map: the colour channel is bound (the legend has something to
        // show) and the mark still paints only the outlines.
        AssertThat(fills).IsEqual(0);
        AssertThat(strokes).IsEqual(2);
        AssertThat(canvas.StrokeColors.Any(c => c == mark.OutlineColor)).IsTrue();
    }

    /// <summary>
    /// The region fills are baked into the projected regions, so editing the colour scale's palette in place has
    /// to rebuild them instead of painting the old palette.
    /// </summary>
    [TestCase]
    public void EditingTheColourPaletteRebuildsTheRegions()
    {
        var canvas = new FakeCanvas2D();
        var scale = new ColorScale { Palette = [Colors.Red, Colors.Blue] };
        scale.Fit(new object[] { 10.0, 90.0 });
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat" };
        using var chart = ChartWith(canvas, mark, TwoRows());
        chart.Scale(Channel.Color, scale);
        chart.Render();
        int before = canvas.FillColors.Count;

        scale.Palette = [Colors.Green, Colors.Yellow];
        chart.Render();

        var fills = canvas.FillColors.Skip(before).Skip(1).ToList();   // the frame's background first
        AssertThat(fills.Count).IsEqual(2);
        AssertThat(fills.Any(color => color == scale.MapColor(10.0))).IsTrue();
        AssertThat(fills.Any(color => color == scale.MapColor(90.0))).IsTrue();
    }

    /// <summary>The border width is read while drawing, so changing it after a render needs no new projection.</summary>
    [TestCase]
    public void ChangingTheStrokeWidthRedrawsTheRegions()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat", StrokeWidth = 0f };
        using var chart = ChartWith(canvas, mark, TwoRows());
        chart.Render();
        AssertThat(canvas.StrokeWidths.Count).IsEqual(0);

        mark.StrokeWidth = 3f;
        chart.Render();

        AssertThat(canvas.StrokeWidths.Count).IsEqual(2);
        AssertThat(canvas.StrokeWidths.All(width => width == 3f)).IsTrue();
    }

    // ── What the join left behind ──────────────────────────────────────────

    [TestCase]
    public void AMismatchedJoinIsReportedOnce()
    {
        var log = EngineMessageLog.Attach();
        try
        {
            var canvas = new FakeCanvas2D();
            var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat" };
            using var chart = ChartWith(canvas, mark, [TestContexts.Row(("cat", "Nowhere"), ("value", 10.0))]);

            chart.Render();
            chart.Render(); // the projection is rebuilt per layout change; the warning is not repeated

            var warnings = log.WarningsContaining(nameof(GeoAreaMark));
            AssertThat(warnings.Length).IsEqual(1);
            AssertThat(warnings[0].Contains("no-data", StringComparison.Ordinal)).IsTrue();
        }
        finally
        {
            log.Detach();
        }
    }

    [TestCase]
    public void SilentDoesNotReport()
    {
        var log = EngineMessageLog.Attach();
        try
        {
            var canvas = new FakeCanvas2D();
            var mark = new GeoAreaMark { Features = TwoAreas(), RowField = "cat", Missing = GeoJoinMissing.Silent };
            using var chart = ChartWith(canvas, mark, [TestContexts.Row(("cat", "Nowhere"), ("value", 10.0))]);

            chart.Render();

            AssertThat(log.WarningsContaining(nameof(GeoAreaMark)).Length).IsEqual(0);
        }
        finally
        {
            log.Detach();
        }
    }

    // ── Fill-path probe ────────────────────────────────────────────────────

    /// <summary>Cross product of the edge <paramref name="a"/>-<paramref name="b"/> with the point.</summary>
    private static float Cross((float X, float Y) a, (float X, float Y) b, float x, float y)
        => ((b.X - a.X) * (y - a.Y)) - ((x - a.X) * (b.Y - a.Y));

    /// <summary>The non-zero winding number of one point over the rings of a recorded fill path.</summary>
    private static int Winding(IReadOnlyList<List<(float X, float Y)>> rings, float x, float y)
    {
        int winding = 0;
        foreach (var ring in rings)
        {
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                var a = ring[j];
                var b = ring[i];
                if (a.Y <= y)
                {
                    if (b.Y > y && Cross(a, b, x, y) > 0) winding++;
                }
                else if (b.Y <= y && Cross(a, b, x, y) < 0)
                {
                    winding--;
                }
            }
        }
        return winding;
    }

    /// <summary>One recorded Fill(): the path's rings and the colour it was painted with.</summary>
    private sealed record RecordedFill(List<List<(float X, float Y)>> Rings, Color Color);

    /// <summary>
    /// A canvas that records every Fill() together with the rings its path was built from, which is what lets a
    /// case assert that a hole is carved out of a fill instead of counting fills. It is local to this suite on
    /// purpose: the shared fake canvas deliberately holds no geometry.
    /// </summary>
    private sealed class PathRecordingCanvas : Canvas2DBase
    {
        public List<RecordedFill> Fills { get; } = [];

        public override CanvasCapabilities Capabilities => new(
            SupportsGradients: true,
            SupportsClipping: true,
            SupportsTransforms: true,
            IsGpuBacked: false,
            SupportsLineDash: true);

        public override void Resize(int width, int height) { }
        public override void BeginFrame() { }
        public override void EndFrame() { }
        public override void Clear(Color color) { }
        public override IPath2D CreatePath() => new RecordingPath();
        public override IPaint2D CreatePaint() => new RecordingPaint();
        public override void Stroke(IPath2D path, IPaint2D paint) { }

        public override void Fill(IPath2D path, IPaint2D paint)
        {
            if (path is not RecordingPath recording) return;
            Fills.Add(new RecordedFill(recording.Snapshot(),
                paint is RecordingPaint recorded ? recorded.Color : Colors.White));
        }

        public override TextMetrics MeasureText(string text, FontSettings font) => new(0f, 0f);
        public override void DrawText(string text, float x, float y, FontSettings font, IPaint2D paint) { }
    }

    /// <summary>Records the rings a path builder receives, in call order.</summary>
    private sealed class RecordingPath : IPath2D
    {
        private readonly List<List<(float X, float Y)>> _rings = [];
        private List<(float X, float Y)>? _current;

        public List<List<(float X, float Y)>> Snapshot()
        {
            var copy = new List<List<(float X, float Y)>>(_rings.Count);
            foreach (var ring in _rings) copy.Add([.. ring]);
            return copy;
        }

        public IPath2D MoveTo(float x, float y)
        {
            _current = [(x, y)];
            _rings.Add(_current);
            return this;
        }

        public IPath2D LineTo(float x, float y)
        {
            if (_current is null)
            {
                MoveTo(x, y);
            }
            else
            {
                _current.Add((x, y));
            }
            return this;
        }

        public IPath2D CubicTo(float cx1, float cy1, float cx2, float cy2, float x, float y) => LineTo(x, y);
        public IPath2D QuadTo(float cx, float cy, float x, float y) => LineTo(x, y);
        public IPath2D ArcTo(float cx, float cy, float radius, float startAngle, float endAngle,
                             bool clockwise = false) => this;

        public IPath2D Rect(float x, float y, float w, float h)
        {
            MoveTo(x, y);
            _current!.Add((x + w, y));
            _current.Add((x + w, y + h));
            _current.Add((x, y + h));
            return Close();
        }

        public IPath2D RoundRect(float x, float y, float w, float h, float radius) => Rect(x, y, w, h);

        public IPath2D Circle(float cx, float cy, float radius)
        {
            MoveTo(cx + radius, cy);
            _current!.Add((cx, cy + radius));
            _current.Add((cx - radius, cy));
            _current.Add((cx, cy - radius));
            return Close();
        }

        public IPath2D Close() => this;

        public IPath2D Reset()
        {
            _rings.Clear();
            _current = null;
            return this;
        }

        public void Dispose() { }
    }

    /// <summary>Records the last colour set on the paint.</summary>
    private sealed class RecordingPaint : IPaint2D
    {
        public Color Color { get; private set; } = Colors.White;

        public IPaint2D SetColor(Color color) { Color = color; return this; }
        public IPaint2D SetStrokeWidth(float width) => this;
        public IPaint2D SetAntiAlias(bool aa) => this;
        public IPaint2D SetLineCap(LineCap cap) => this;
        public IPaint2D SetLineJoin(LineJoin join) => this;
        public IPaint2D SetMiterLimit(float limit) => this;
        public IPaint2D SetLineDash(float[] pattern, float offset = 0f) => this;
        public IPaint2D SetOpacity(float alpha) => this;
        public IPaint2D SetLinearGradient(float x0, float y0, float x1, float y1, GradientStop[] stops) => this;
        public IPaint2D SetRadialGradient(float cx, float cy, float radius, GradientStop[] stops) => this;
        public void Dispose() { }
    }
}
