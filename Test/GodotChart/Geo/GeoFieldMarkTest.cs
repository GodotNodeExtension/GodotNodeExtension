namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;
using Godot;
using GdUnit4;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Component.GodotChart.Canvas;
using GodotNodeExtension.Tests.Support;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for the two field marks over an explicit raster field: the contour strokes one shape
/// per level (and none outside the field), and the hit test samples the field at the pointer.
/// <para>
/// The fill paints the field as an <b>image</b> (one sample per pixel). The fake canvas refuses images by default
/// (<c>LoadImage</c> throws); the image-specific cases opt in with <c>AcceptImages</c> and read the recorded
/// RGBA buffer, while the contour/band cases stay image-free.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoFieldMarkTest
{
    /// <summary>A raster over the unit square whose value is the horizontal coordinate: f(x, y) = x.</summary>
    private static RasterField Plane()
        => new(columns: 2, rows: 2, values: [0.0, 1.0, 0.0, 1.0], domain: new Rect2(0f, 0f, 1f, 1f));

    /// <summary>A raster over the unit square whose value is the same everywhere.</summary>
    private static RasterField ConstantPlane()
        => new(columns: 2, rows: 2, values: [1.0, 1.0, 1.0, 1.0], domain: new Rect2(0f, 0f, 1f, 1f));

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

    /// <summary>
    /// A field built from rows must follow the Size encoding: changing the chart-level encode is a data change even
    /// though the row list itself is the same object.
    /// </summary>
    [TestCase]
    public void ChangingTheSizeEncodeRebuildsTheField()
    {
        var probe = new FieldProbeMark();
        using var chart = ChartWith(new FakeCanvas2D(), probe);
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat").Encode(Channel.Size, "value");
        chart.Data([
            new DataRow(4).Set("lon", 0.2).Set("lat", 0.2).Set("value", 0.0).Set("other", 100.0),
            new DataRow(4).Set("lon", 0.8).Set("lat", 0.2).Set("value", 0.0).Set("other", 100.0),
            new DataRow(4).Set("lon", 0.2).Set("lat", 0.8).Set("value", 10.0).Set("other", 100.0),
            new DataRow(4).Set("lon", 0.8).Set("lat", 0.8).Set("value", 10.0).Set("other", 100.0),
        ]);
        chart.Render();

        var first = probe.LastField;
        AssertThat(first).IsNotNull();
        AssertThat(first!.TrySample(0.5, 0.5, out double before)).IsTrue();
        AssertThat(before).IsLess(6);   // the value field: 0/0/10/10

        chart.Encode(Channel.Size, "other");
        chart.Render();

        var second = probe.LastField;
        AssertThat(second).IsNotNull();
        AssertThat(object.ReferenceEquals(first, second)).IsFalse();
        AssertThat(second!.TrySample(0.5, 0.5, out double after)).IsTrue();
        AssertThat(after).IsGreater(90);   // the other field: 100 everywhere
    }

    /// <summary>
    /// The same for the position encodings: the built field has to use the new X/Y fields, not the coordinates the
    /// first render cached.
    /// </summary>
    [TestCase]
    public void ChangingThePositionEncodeRebuildsTheField()
    {
        var probe = new FieldProbeMark();
        using var chart = ChartWith(new FakeCanvas2D(), probe);
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat").Encode(Channel.Size, "value");
        chart.Data([
            new DataRow(5).Set("lon", 0.2).Set("lat", 0.2).Set("altLon", 0.8).Set("altLat", 0.8).Set("value", 1.0),
            new DataRow(5).Set("lon", 0.8).Set("lat", 0.2).Set("altLon", 0.2).Set("altLat", 0.8).Set("value", 2.0),
            new DataRow(5).Set("lon", 0.2).Set("lat", 0.8).Set("altLon", 0.8).Set("altLat", 0.2).Set("value", 3.0),
            new DataRow(5).Set("lon", 0.8).Set("lat", 0.8).Set("altLon", 0.2).Set("altLat", 0.2).Set("value", 4.0),
        ]);
        chart.Render();

        var first = probe.LastField;
        AssertThat(first).IsNotNull();
        AssertThat(first!.TrySample(0.2, 0.2, out double before)).IsTrue();

        chart.Encode(Channel.X, "altLon").Encode(Channel.Y, "altLat");
        chart.Render();

        var second = probe.LastField;
        AssertThat(second).IsNotNull();
        AssertThat(object.ReferenceEquals(first, second)).IsFalse();
        AssertThat(second!.TrySample(0.2, 0.2, out double after)).IsTrue();
        AssertThat(after != before).IsTrue();
    }

    /// <summary>Four points over the unit square, all carrying the same field value.</summary>
    private static DataRow[] FlatFieldRows(double value) =>
    [
        new DataRow(3).Set("lon", 0.2).Set("lat", 0.2).Set("value", value),
        new DataRow(3).Set("lon", 0.8).Set("lat", 0.2).Set("value", value),
        new DataRow(3).Set("lon", 0.2).Set("lat", 0.8).Set("value", value),
        new DataRow(3).Set("lon", 0.8).Set("lat", 0.8).Set("value", value),
    ];

    /// <summary>Left half of the unit square, the geometry a masked field is first clipped to.</summary>
    private static GeoFeature LeftHalf() =>
        new GeoGeometryBuilder().Polygon((0.0, 0.0), (0.5, 0.0), (0.5, 1.0), (0.0, 1.0)).Feature("left", "left");

    /// <summary>Right half of the unit square, the replacement geometry.</summary>
    private static GeoFeature RightHalf() =>
        new GeoGeometryBuilder().Polygon((0.5, 0.0), (1.0, 0.0), (1.0, 1.0), (0.5, 1.0)).Feature("right", "right");

    /// <summary>Alpha of one pixel in a recorded RGBA image.</summary>
    private static byte AlphaAt(byte[] rgba, int width, int x, int y) => rgba[((y * width) + x) * 4 + 3];

    /// <summary>The fallback colour is baked into the pixels, so changing it has to rebuild the image.</summary>
    [TestCase]
    public void ChangingTheFallbackColourRebuildsTheFieldImage()
    {
        var canvas = new FakeCanvas2D { AcceptImages = true };
        var mark = new GeoFieldFillMark();
        using var chart = ChartWith(canvas, mark);
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat").Encode(Channel.Size, "value");
        chart.Data(FlatFieldRows(1.0));
        chart.Render();
        AssertThat(canvas.LoadedImages.Count).IsEqual(1);

        mark.FillColor = Colors.Red;
        chart.Render();

        AssertThat(canvas.LoadedImages.Count).IsEqual(2);
        byte[] pixels = canvas.LoadedImages[1];
        AssertThat(pixels[0]).IsEqual((byte)255);
        AssertThat(pixels[1]).IsEqual((byte)0);
        AssertThat(pixels[2]).IsEqual((byte)0);
    }

    /// <summary>A colour scale can be edited in place; its stops are part of the image's identity.</summary>
    [TestCase]
    public void EditingTheColourScaleRebuildsTheFieldImage()
    {
        var canvas = new FakeCanvas2D { AcceptImages = true };
        var mark = new GeoFieldFillMark();
        var scale = new SequentialColorScale(0, 1) { Gradient = [Colors.Black, Colors.White] };
        using var chart = ChartWith(canvas, mark);
        chart.Scale(Channel.Color, scale);
        chart.Encode(Channel.X, "lon").Encode(Channel.Y, "lat").Encode(Channel.Size, "value");
        chart.Data(FlatFieldRows(1.0));
        chart.Render();
        AssertThat(canvas.LoadedImages.Count).IsEqual(1);
        AssertThat(canvas.LoadedImages[0][0]).IsEqual((byte)255);   // the white end of the ramp

        scale.Gradient = [Colors.Red, Colors.Blue];
        chart.Render();

        AssertThat(canvas.LoadedImages.Count).IsEqual(2);
        byte[] pixels = canvas.LoadedImages[1];
        AssertThat(pixels[0]).IsEqual((byte)0);
        AssertThat(pixels[1]).IsEqual((byte)0);
        AssertThat(pixels[2]).IsEqual((byte)255);   // the blue end of the new ramp
    }

    /// <summary>LoadImage expects premultiplied RGBA; a translucent fallback colour must be multiplied.</summary>
    [TestCase]
    public void TheFieldImageWritesPremultipliedPixels()
    {
        var canvas = new FakeCanvas2D { AcceptImages = true };
        var mark = new GeoFieldFillMark
        {
            Field = ConstantPlane(),
            FillColor = new Color(1f, 0f, 0f, 0.5f),
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        AssertThat(canvas.LoadedImages.Count).IsEqual(1);
        byte[] pixels = canvas.LoadedImages[0];
        AssertThat(pixels[3]).IsEqual((byte)127);   // alpha 0.5
        AssertThat(pixels[0]).IsEqual((byte)127);   // red premultiplied by that alpha
        AssertThat(pixels[1]).IsEqual((byte)0);
        AssertThat(pixels[2]).IsEqual((byte)0);
    }

    /// <summary>
    /// A backend without path clipping bakes the clip geometry into the field image. Replacing that geometry has to
    /// invalidate the image even though both geometries are "masked" and the image size is unchanged.
    /// </summary>
    [TestCase]
    public void ReplacingTheClipGeometryRebuildsTheMaskedImage()
    {
        var canvas = new FakeCanvas2D
        {
            AcceptImages = true,
            Capabilities = new CanvasCapabilities(
                SupportsGradients: true,
                SupportsClipping: true,
                SupportsTransforms: true,
                IsGpuBacked: false,
                SupportsLineDash: true,
                SupportsImages: true,
                SupportsSurfaceCapture: true,
                SupportsPathClipping: false),
        };
        var mark = new GeoFieldFillMark
        {
            Field = Plane(),
            ClipFeatures = [LeftHalf()],
            Resolution = 16,
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        AssertThat(canvas.LoadedImages.Count).IsEqual(1);
        int width = canvas.LoadedImageSizes[0].Width;
        AssertThat(AlphaAt(canvas.LoadedImages[0], width, 0, 0)).IsEqual((byte)255);
        AssertThat(AlphaAt(canvas.LoadedImages[0], width, width - 1, 0)).IsEqual((byte)0);

        mark.ClipFeatures = [RightHalf()];
        chart.Render();

        AssertThat(canvas.LoadedImages.Count).IsEqual(2);
        int secondWidth = canvas.LoadedImageSizes[1].Width;
        AssertThat(AlphaAt(canvas.LoadedImages[1], secondWidth, 0, 0)).IsEqual((byte)0);
        AssertThat(AlphaAt(canvas.LoadedImages[1], secondWidth, secondWidth - 1, 0)).IsEqual((byte)255);
    }

    /// <summary>
    /// The contour segments are extracted through the clip geometry, so replacing that geometry has to drop the
    /// cached segments: otherwise the new clip's contour is the old one, and its hit test stays where the old
    /// line was.
    /// </summary>
    [TestCase]
    public void ReplacingTheContourClipRecomputesTheSegments()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoContourMark
        {
            Field = Plane(),
            Levels = [0.25],
            Resolution = 16,
            ClipFeatures = [LeftHalf()],
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();
        AssertThat(canvas.StrokeCount).IsEqual(1);

        var plot = chart.CurrentPlotArea!.Value;
        var onLine = chart.GeoViewport!.Project(0.25, 0.5, plot);
        AssertThat(chart.HitTest(onLine)).IsNotNull();

        mark.ClipFeatures = [RightHalf()];
        chart.Render();

        AssertThat(canvas.StrokeCount).IsEqual(1);   // the new clip keeps no segment of this level
        AssertThat(chart.HitTest(onLine)).IsNull();
    }

    /// <summary>Clearing the clip has to bring back the segments it was hiding.</summary>
    [TestCase]
    public void ClearingTheContourClipRecomputesTheSegments()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoContourMark
        {
            Field = Plane(),
            Levels = [0.25],
            Resolution = 16,
            ClipFeatures = [RightHalf()],
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();
        AssertThat(canvas.StrokeCount).IsEqual(0);

        var plot = chart.CurrentPlotArea!.Value;
        var onLine = chart.GeoViewport!.Project(0.25, 0.5, plot);
        AssertThat(chart.HitTest(onLine)).IsNull();

        mark.ClipFeatures = [];
        chart.Render();

        AssertThat(canvas.StrokeCount).IsEqual(1);
        AssertThat(chart.HitTest(onLine)).IsNotNull();
    }

    /// <summary>Adding a clip has to hide the segments it excludes, not reuse the unclipped cache.</summary>
    [TestCase]
    public void AddingAContourClipRecomputesTheSegments()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoContourMark
        {
            Field = Plane(),
            Levels = [0.25],
            Resolution = 16,
            ClipFeatures = [],
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();
        AssertThat(canvas.StrokeCount).IsEqual(1);

        var plot = chart.CurrentPlotArea!.Value;
        var onLine = chart.GeoViewport!.Project(0.25, 0.5, plot);
        AssertThat(chart.HitTest(onLine)).IsNotNull();

        mark.ClipFeatures = [RightHalf()];
        chart.Render();

        AssertThat(canvas.StrokeCount).IsEqual(1);
        AssertThat(chart.HitTest(onLine)).IsNull();
    }

    /// <summary>
    /// A field only exists inside its own domain and only paints where the clip geometry covers it: a pointer
    /// outside either is empty plot, not a field value.
    /// </summary>
    [TestCase]
    public void AFieldHitOutsideItsDomainOrClipIsNull()
    {
        var canvas = new FakeCanvas2D { AcceptImages = true };
        var mark = new GeoFieldFillMark
        {
            Field = Plane(),
            ClipFeatures = [LeftHalf()],
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var viewport = chart.GeoViewport!;

        AssertThat(chart.HitTest(viewport.Project(0.25, 0.5, plot))).IsNotNull();   // inside domain and clip
        AssertThat(chart.HitTest(viewport.Project(0.75, 0.5, plot))).IsNull();      // in the domain, outside clip
        AssertThat(chart.HitTest(viewport.Project(1.5, 0.5, plot))).IsNull();       // outside the domain
    }

    /// <summary>
    /// A backend without path clipping cannot apply the band mark's clip. The bands then cover the whole field
    /// domain, and the mark has to say so once instead of leaving the limitation silent.
    /// </summary>
    [TestCase]
    public void TheBandMarkWarnsOnceWhenTheBackendCannotClipPaths()
    {
        var log = EngineMessageLog.Attach();
        try
        {
            var canvas = new FakeCanvas2D
            {
                Capabilities = new CanvasCapabilities(
                    SupportsGradients: true,
                    SupportsClipping: true,
                    SupportsTransforms: true,
                    IsGpuBacked: false,
                    SupportsLineDash: true,
                    SupportsImages: true,
                    SupportsSurfaceCapture: true,
                    SupportsPathClipping: false),
            };
            var mark = new GeoFieldBandMark
            {
                Field = Plane(),
                Breaks = [0.5],
                Resolution = 16,
                ClipFeatures = [LeftHalf()],
            };
            using var chart = ChartWith(canvas, mark);
            chart.Render();
            int markFills = canvas.FillCount - FillsOfAnEmptyChart();
            chart.Render();

            AssertThat(canvas.ClipPathCount).IsEqual(0);
            AssertThat(canvas.SaveRestoreBalanced).IsTrue();
            var warnings = log.WarningsContaining(nameof(GeoFieldBandMark));
            AssertThat(warnings.Length).IsEqual(1);
            AssertThat(warnings[0].Contains("ClipFeatures", System.StringComparison.Ordinal)).IsTrue();
            AssertThat(markFills).IsEqual(2);
        }
        finally
        {
            log.Detach();
        }
    }

    /// <summary>Field mark that builds the field from the rows and records it, without drawing anything.</summary>
    private sealed class FieldProbeMark : GeoFieldFillMark
    {
        public IScalarField? LastField { get; private set; }

        /// <inheritdoc />
        public override void Render(MarkContext ctx) => LastField = ResolveField(ctx);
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
