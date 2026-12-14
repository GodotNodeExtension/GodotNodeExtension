namespace GodotNodeExtension.Tests.GodotChart;

using GodotNodeExtension.Component.GodotChart.Geo;
using GodotNodeExtension.Component.GodotChart.Marks;
using System;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Component.GodotChart.Canvas;
using static GdUnit4.Assertions;

/// <summary>
/// The shader-rendered field on the engine's <b>real</b> device: the rasteriser turns a field into a texture -
/// the colour ramp and the magnification are the GPU's work - and a mark that is handed it draws that texture
/// instead of rastering the field itself.
/// <para>
/// What only a texture can show is checked here: the ramp really follows the gradient the page assigned (both
/// its ends), and a sample the field has no value for comes out transparent rather than being painted with the
/// lowest colour of the ramp. The CPU path the rasteriser falls back to is covered by the field and page suites.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GodotFieldRasterizerIntegrationTest
{
    /// <summary>What the page can choose and a CPU ramp cannot express: the field takes the gradient's own colours.</summary>
    private static readonly Color RampStart = new(0f, 1f, 0f);
    private static readonly Color RampEnd = new(1f, 0f, 1f);

    /// <summary>A field whose value rises to the east, with the western half missing.</summary>
    private static RasterField HalfField()
    {
        const int Columns = 16;
        const int Rows = 8;
        var values = new double[Columns * Rows];
        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Columns; column++)
                values[(row * Columns) + column] = column < Columns / 2 ? -999.0 : column;
        }
        return new RasterField(Columns, Rows, values, new Rect2(0f, 0f, 1f, 1f), noData: -999.0);
    }

    private static Gradient TwoStopRamp()
    {
        var gradient = new Gradient();
        gradient.SetOffset(0, 0f);
        gradient.SetColor(0, RampStart);
        gradient.SetOffset(1, 1f);
        gradient.SetColor(1, RampEnd);
        return gradient;
    }

    /// <summary>Waits for the engine to run a few frames.</summary>
    private static async Task WaitFramesAsync(int frames)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (int frame = 0; frame < frames; frame++)
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>Adds a rasteriser to the tree and waits for its off-screen surface to have been drawn.</summary>
    private static async Task<GodotFieldRasterizer> RasteriseAsync(IScalarField field)
    {
        var rasterizer = new GodotFieldRasterizer { Resolution = 64, Ramp = TwoStopRamp() };
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(rasterizer);
        rasterizer.SetField(field);

        var tree = (SceneTree)Engine.GetMainLoop();
        for (int frame = 0; frame < 3; frame++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        return rasterizer;
    }

    [TestCase]
    public async Task TheSurfaceCarriesTheRampAndLeavesHolesTransparent()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(TheSurfaceCarriesTheRampAndLeavesHolesTransparent))) return;

        var rasterizer = await RasteriseAsync(HalfField());
        try
        {
            AssertThat(rasterizer.IsAvailable).IsTrue();
            var image = rasterizer.Surface?.GetImage();
            AssertThat(image).IsNotNull();

            // The western half has no value: the shader paints nothing there, so the map under the field shows.
            AssertThat(image!.GetPixel(6, image.GetHeight() / 2).A).IsEqual(0f);
            // …and the eastern half follows the page's gradient, from its first stop to its last: where the
            // value is lowest the colour is the gradient's start (green), and where it is highest its end (magenta).
            int middle = image.GetHeight() / 2;
            var low = image.GetPixel((int)(image.GetWidth() * 0.55f), middle);
            var high = image.GetPixel(image.GetWidth() - 2, middle);
            AssertThat(low.G > low.R).IsTrue();
            AssertThat(high.R > high.G && high.B > high.G).IsTrue();
        }
        finally
        {
            rasterizer.GetParent()?.RemoveChild(rasterizer);
            rasterizer.Free();
        }
    }

    /// <summary>
    /// A field that already is a grid is published at its own resolution and in its own orientation: a raster's
    /// row 0 is its <b>bottom</b> one, while a texture's row 0 is its top, so an upload that forgets to flip it
    /// is a field standing on its head.
    /// </summary>
    [TestCase]
    public async Task AGridFieldIsPublishedAtItsOwnResolutionAndUpsideRight()
    {
        const string Case = nameof(AGridFieldIsPublishedAtItsOwnResolutionAndUpsideRight);
        if (ChartRenderHarness.NoRenderingDevice(Case)) return;

        // Four columns by two rows: the bottom row holds the ramp's low end, the top row its high end.
        var field = new RasterField(4, 2, [0.0, 0.0, 0.0, 0.0, 10.0, 10.0, 10.0, 10.0], new Rect2(0f, 0f, 1f, 1f));
        var rasterizer = await RasteriseAsync(field);
        try
        {
            var image = rasterizer.Surface?.GetImage();
            AssertThat(image).IsNotNull();

            // The surface is the quad the shader painted (the rasteriser's own resolution), and the two rows of
            // the field are stretched over it: what the case reads is which end of the ramp ends up on top.
            int middle = image!.GetWidth() / 2;
            var top = image.GetPixel(middle, 0);
            var bottom = image.GetPixel(middle, image.GetHeight() - 1);
            AssertThat(top.R > top.G && top.B > top.G).IsTrue();   // the gradient's end: the field's top row
            AssertThat(bottom.G > bottom.R).IsTrue();              // the gradient's start: the field's bottom row
        }
        finally
        {
            rasterizer.GetParent()?.RemoveChild(rasterizer);
            rasterizer.Free();
        }
    }

    [TestCase]
    public async Task ChangingPropertiesAfterEnteringTheTreeRepublishes()
    {
        const string Case = nameof(ChangingPropertiesAfterEnteringTheTreeRepublishes);
        if (ChartRenderHarness.NoRenderingDevice(Case)) return;

        var rasterizer = await RasteriseAsync(HalfField());
        try
        {
            AssertThat(rasterizer.IsAvailable).IsTrue();
            var initial = rasterizer.Surface;
            AssertThat(initial).IsNotNull();
            var initialImage = initial!.GetImage()!;
            int row = initialImage.GetHeight() / 2;

            // The ramp's stops are edited in place: the resource reference does not change, its content does.
            var ramp = rasterizer.Ramp!;
            ramp.SetColor(0, new Color(1f, 0f, 0f));
            ramp.SetColor(1, new Color(0f, 0f, 1f));
            await WaitFramesAsync(4);

            var recoloured = rasterizer.Surface;
            AssertThat(ReferenceEquals(recoloured, initial)).IsFalse();
            var recolouredImage = recoloured!.GetImage()!;
            var low = recolouredImage.GetPixel((int)(recolouredImage.GetWidth() * 0.55f), row);
            var high = recolouredImage.GetPixel(recolouredImage.GetWidth() - 2, row);
            AssertThat(low.R > low.G && low.R > low.B).IsTrue();
            AssertThat(high.B > high.R && high.B > high.G).IsTrue();

            // Opacity republishes a translucent picture.
            rasterizer.Opacity = 0.5f;
            await WaitFramesAsync(4);
            var translucent = rasterizer.Surface;
            AssertThat(ReferenceEquals(translucent, recoloured)).IsFalse();
            var translucentImage = translucent!.GetImage()!;
            var translucentPixel = translucentImage.GetPixel((int)(translucentImage.GetWidth() * 0.75f), row);
            AssertThat(translucentPixel.A > 0.1f && translucentPixel.A < 0.9f).IsTrue();

            // Resolution resizes the off-screen surface and republishes at the new size.
            rasterizer.Resolution = 32;
            await WaitFramesAsync(4);
            var resized = rasterizer.Surface;
            AssertThat(ReferenceEquals(resized, translucent)).IsFalse();
            AssertThat(resized!.GetImage()!.GetWidth()).IsEqual(32);
        }
        finally
        {
            rasterizer.GetParent()?.RemoveChild(rasterizer);
            rasterizer.Free();
        }
    }

    [TestCase]
    public async Task ChangingTheShaderAfterEnteringTheTreeRepaintsTheField()
    {
        const string Case = nameof(ChangingTheShaderAfterEnteringTheTreeRepaintsTheField);
        if (ChartRenderHarness.NoRenderingDevice(Case)) return;

        var rasterizer = await RasteriseAsync(HalfField());
        try
        {
            var before = rasterizer.Surface;
            var shader = new Shader
            {
                Code = "shader_type canvas_item;\nvoid fragment() { COLOR = vec4(1.0, 0.0, 0.0, 1.0); }",
            };
            rasterizer.Shader = shader;
            await WaitFramesAsync(4);

            var after = rasterizer.Surface;
            AssertThat(ReferenceEquals(after, before)).IsFalse();
            var image = after!.GetImage()!;
            var pixel = image.GetPixel(image.GetWidth() / 2, image.GetHeight() / 2);
            AssertThat(pixel.R > 0.9f && pixel.G < 0.1f && pixel.B < 0.1f).IsTrue();
        }
        finally
        {
            rasterizer.GetParent()?.RemoveChild(rasterizer);
            rasterizer.Free();
        }
    }

    [TestCase]
    public async Task ClearingTheFieldDropsThePublishedSurface()
    {
        const string Case = nameof(ClearingTheFieldDropsThePublishedSurface);
        if (ChartRenderHarness.NoRenderingDevice(Case)) return;

        var rasterizer = await RasteriseAsync(HalfField());
        try
        {
            AssertThat(rasterizer.IsAvailable).IsTrue();
            AssertThat(rasterizer.HasField).IsTrue();
            AssertThat(rasterizer.Surface is not null).IsTrue();

            rasterizer.SetField(null);
            AssertThat(rasterizer.Surface is null).IsTrue();
            AssertThat(rasterizer.IsAvailable).IsFalse();
            AssertThat(rasterizer.HasField).IsFalse();

            rasterizer.SetField(new RasterField(2, 2, [0.0, 0.0, 0.0, 0.0], new Rect2(0f, 0f, 0f, 0f)));
            AssertThat(rasterizer.Surface is null).IsTrue();
            AssertThat(rasterizer.IsAvailable).IsFalse();
            AssertThat(rasterizer.HasField).IsFalse();
        }
        finally
        {
            rasterizer.GetParent()?.RemoveChild(rasterizer);
            rasterizer.Free();
        }
    }

    /// <summary>
    /// The mark draws what the rasteriser published, not the field it was given: the two are deliberately
    /// different fields, so the colours on the canvas say which of the two reached it.
    /// </summary>
    [TestCase]
    public async Task TheMarkDrawsTheRasterisersTexture()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(TheMarkDrawsTheRasterisersTexture))) return;

        var rasterizer = await RasteriseAsync(HalfField());
        ICanvas2D? canvas = null;
        try
        {
            const int Width = 120;
            const int Height = 90;
            canvas = Canvas2DFactory.Create(Width, Height);
            using var chart = new Chart(canvas) { Width = Width, Height = Height };
            chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
            chart.Mark(new GeoFieldFillMark
            {
                // A flat field: without the rasteriser this would paint one colour, so the ramp on the canvas
                // can only have come from the rasteriser's texture.
                Field = new RasterField(2, 2, [1.0, 1.0, 1.0, 1.0], new Rect2(0f, 0f, 1f, 1f)),
                Opacity = 1f,
                Rasterizer = rasterizer,
            });
            canvas.BeginFrame();
            chart.Render();

            // The chart lays itself out on the first pass; the second draws with a viewport framed on the
            // field's own extent, so the whole domain lands inside the plot instead of off its edge.
            var plot = chart.CurrentPlotArea!.Value;
            chart.FitGeoBounds(0.0, 0.0, 1.0, 1.0, plot);
            chart.Render();
            canvas.EndFrame();

            var image = canvas.Texture?.GetImage();
            AssertThat(image).IsNotNull();
            var viewport = chart.GeoViewport!;

            // The domain's own screen positions: the western half of the texture is a hole (nothing painted),
            // the eastern half carries the rasteriser's ramp instead of the flat colour of the mark's field.
            var inHole = viewport.Project(0.1, 0.5, plot);
            var painted = viewport.Project(0.9, 0.5, plot);
            // The theme colour is the background painted over a cleared surface, so the comparison is a
            // tolerance and not an exact match: what the case says is "the hole is the map's own background",
            // not "the hole is 8-bit identical to the theme".
            var hole = image!.GetPixel((int)inHole.X, (int)inHole.Y);
            var background = ChartTheme.Dark().BackgroundColor;
            AssertThat(MathF.Abs(hole.R - background.R) < 0.02f
                       && MathF.Abs(hole.G - background.G) < 0.02f
                       && MathF.Abs(hole.B - background.B) < 0.02f).IsTrue();
            var east = image.GetPixel((int)painted.X, (int)painted.Y);
            AssertThat(east.R > east.G && east.B > east.G).IsTrue();
        }
        finally
        {
            canvas?.Dispose();
            rasterizer.GetParent()?.RemoveChild(rasterizer);
            rasterizer.Free();
        }
    }
}
