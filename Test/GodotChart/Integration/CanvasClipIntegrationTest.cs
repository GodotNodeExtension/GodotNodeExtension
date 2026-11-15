namespace GodotNodeExtension.Tests.GodotChart;

using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Component.GodotChart.Canvas;
using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;
using static GdUnit4.Assertions;

/// <summary>
/// Path clipping on the engine's <b>real</b> backend. A clip is what keeps a layer inside the shape it belongs
/// to - a field on the land - and what makes the edge of that layer a vector edge instead of the pixels of a
/// mask. Both are only visible in the pixels, so these cases read the surface back: the fake canvas the mark
/// suites drive records calls, it never rasterises.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class CanvasClipIntegrationTest
{
    private const int Size = 64;

    /// <summary>The middle half of the surface, in pixels: the clip every case here draws against.</summary>
    private static readonly Rect2 Middle = new(16, 16, 32, 32);

    [TestCase]
    public void AClipPathKeepsWhatIsInsideAndDropsWhatIsOutside()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(AClipPathKeepsWhatIsInsideAndDropsWhatIsOutside))) return;

        ICanvas2D? canvas = null;
        try
        {
            canvas = Canvas2DFactory.Create(Size, Size);
            AssertThat(canvas.Capabilities.SupportsPathClipping).IsTrue();

            canvas.BeginFrame();
            Paint(canvas, Colors.Red, 0, 0, Size, Size);

            // Clip to the middle and paint the whole surface again: only the middle may change.
            using (canvas.SaveScope())
            {
                using var clip = canvas.CreatePath().Rect(Middle.Position.X, Middle.Position.Y,
                                                          Middle.Size.X, Middle.Size.Y);
                canvas.ClipPath(clip);
                Paint(canvas, Colors.Blue, 0, 0, Size, Size);
            }
            canvas.EndFrame();

            var image = Surface(canvas);
            AssertThat(image.GetPixel(2, 2).IsEqualApprox(Colors.Red)).IsTrue();
            AssertThat(image.GetPixel(Size / 2, Size / 2).IsEqualApprox(Colors.Blue)).IsTrue();
        }
        finally
        {
            canvas?.Dispose();
        }
    }

    [TestCase]
    public void RestoreUndoesTheClip()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(RestoreUndoesTheClip))) return;

        ICanvas2D? canvas = null;
        try
        {
            canvas = Canvas2DFactory.Create(Size, Size);

            canvas.BeginFrame();
            Paint(canvas, Colors.Red, 0, 0, Size, Size);
            using (canvas.SaveScope())
            {
                using var clip = canvas.CreatePath().Rect(Middle.Position.X, Middle.Position.Y,
                                                          Middle.Size.X, Middle.Size.Y);
                canvas.ClipPath(clip);
                Paint(canvas, Colors.Blue, 0, 0, Size, Size);
            }

            // After the scope the clip is gone: a paint that covers the surface covers all of it again.
            Paint(canvas, Colors.Green, 0, 0, Size, Size);
            canvas.EndFrame();

            var image = Surface(canvas);
            AssertThat(image.GetPixel(2, 2).IsEqualApprox(Colors.Green)).IsTrue();
            AssertThat(image.GetPixel(Size / 2, Size / 2).IsEqualApprox(Colors.Green)).IsTrue();
        }
        finally
        {
            canvas?.Dispose();
        }
    }

    /// <summary>
    /// A field confined to half the frame by <see cref="GeoFieldFillMark.ClipFeatures"/>: it paints inside the
    /// geometry and leaves the rest alone, and the boundary between the two is a <b>blended</b> pixel - which is
    /// the vector edge, antialiased, rather than the step a mask at raster resolution leaves. (The mask path
    /// itself is specified by <c>GeoFieldCoverageTest</c>: it is what a backend without path clipping gets.)
    /// </summary>
    [TestCase]
    public void TheFieldStopsOnAnAntialiasedClipEdge()
    {
        const string Case = nameof(TheFieldStopsOnAnAntialiasedClipEdge);
        if (ChartRenderHarness.NoRenderingDevice(Case)) return;

        const int Width = 120;
        const int Height = 90;
        ICanvas2D? canvas = null;
        try
        {
            canvas = Canvas2DFactory.Create(Width, Height);
            using var chart = new Chart(canvas) { Width = Width, Height = Height };
            chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
            chart.Mark(new GeoFieldFillMark
            {
                Field = new RasterField(columns: 2, rows: 2, values: [0.0, 1.0, 0.0, 1.0],
                                        domain: new Rect2(0f, 0f, 1f, 1f)),
                Opacity = 1f,
                ClipFeatures =
                [
                    new GeoGeometryBuilder().Polygon((0.0, 0.0), (0.5, 0.0), (0.5, 1.0), (0.0, 1.0))
                                            .Feature("left", "left"),
                ],
            });
            chart.SetGeoViewport(0.5, 0.5, 8.0);

            canvas.BeginFrame();
            chart.Render();

            // The chart lays itself out on the first pass; the second draws with a viewport framed on the field's
            // own extent, so the clip boundary lands in the middle of the plot instead of somewhere off it.
            var plot = chart.CurrentPlotArea!.Value;
            chart.FitGeoBounds(0.0, 0.0, 1.0, 1.0, plot);
            chart.Render();
            canvas.EndFrame();

            var image = Surface(canvas);
            var viewport = chart.GeoViewport!;
            var inside = viewport.Project(0.25, 0.5, plot);      // well inside the clipped half
            var outside = viewport.Project(0.75, 0.5, plot);     // well outside it
            float edgeX = viewport.Project(0.5, 0.5, plot).X;    // the clip boundary

            var insidePixel = image.GetPixel((int)inside.X, (int)inside.Y);
            var outsidePixel = image.GetPixel((int)outside.X, (int)outside.Y);
            AssertThat(insidePixel.IsEqualApprox(outsidePixel)).IsFalse();

            // The boundary column, and its neighbours: an antialiased edge puts at least one pixel between the
            // field's colour and the background's - a hard step has none.
            int blends = 0;
            for (int column = Mathf.FloorToInt(edgeX) - 2; column <= Mathf.CeilToInt(edgeX) + 2; column++)
            {
                if (column < 0 || column >= image.GetWidth()) continue;
                var pixel = image.GetPixel(column, (int)inside.Y);
                if (!pixel.IsEqualApprox(insidePixel) && !pixel.IsEqualApprox(outsidePixel)) blends++;
            }
            AssertThat(blends).IsGreater(0);
        }
        finally
        {
            canvas?.Dispose();
        }
    }

    /// <summary>Fill a rectangle of the surface with one colour.</summary>
    private static void Paint(ICanvas2D canvas, Color colour, float x, float y, float w, float h)
    {
        using var paint = canvas.CreatePaint().SetColor(colour);
        using var path = canvas.CreatePath().Rect(x, y, w, h);
        canvas.Fill(path, paint);
    }

    /// <summary>The pixels the surface holds, or a failed assertion - a null texture is a broken test, not a
    /// difference to compare.</summary>
    private static Image Surface(ICanvas2D canvas)
    {
        var image = canvas.Texture?.GetImage();
        AssertThat(image).IsNotNull();
        return image!;
    }
}
