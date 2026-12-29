using System;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.PaperDoll.Assets;
using GodotNodeExtension.Component.PaperDoll.Model;
using GodotNodeExtension.Component.PaperDoll.Render;
using SkiaSharp;
using static GdUnit4.Assertions;
using FileAccess = Godot.FileAccess;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// The imported kisekae body, drawn: it has to come out as a whole figure rather than as a limb, a
/// smear or a grey silhouette.
/// </summary>
/// <remarks>
/// <para>
/// Why this exists as a separate suite: every other check on the imported body works on numbers -
/// vertices, bones, palette entries - and all of them pass for a body that draws as a grey blob because
/// its colour slots resolve to nothing, or as a single leg because six of its seven slots were binned by
/// a draw-order mistake. The one thing that distinguishes those from a correct import is the pixels.
/// </para>
/// <para>
/// The cases skip themselves without a rendering device, so run them with one:
/// <c>python Tools/run_tests.py --suite res://Test/PaperDoll --render</c>.
/// </para>
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class KisekaeBodyRenderTest
{
    private const string AssetPath = "res://Test/PaperDoll/Fixtures/kisekae_body.json";

    private const int Width = 480;
    private const int Height = 840;

    /// <summary>
    /// The imported body's own skin colour, from its palette section - which is the template colour
    /// <c>#faddbc</c> with the application's repaint offset applied, not the template itself.
    /// </summary>
    private static readonly SKColor Skin = CharacterRenderer.FromPackedRgb(0xFADDBC);

    private static readonly SKColor Background = new(0xF2, 0xF2, 0xF2);

    [TestCase]
    public void TheImportedBodyDrawsAsAWholeFigure()
    {
        if (NoRenderingDevice(nameof(TheImportedBodyDrawsAsAWholeFigure)))
        {
            return;
        }

        if (!FileAccess.FileExists(AssetPath))
        {
            return;
        }

        using var handle = FileAccess.Open(AssetPath, FileAccess.ModeFlags.Read);
        var result = PaperDollAssets.LoadMany([handle!.GetAsText()]);
        var body = result.Body!;

        body.BodyParams.Apply(body.Skeleton);
        body.Skeleton.Solve();
        foreach (var renderable in body.Renderables)
        {
            renderable.Mesh.Solve(body.Skeleton);
        }

        var state = new CharacterState { BodyParams = body.BodyParams };
        var resolution = OutfitResolver.Resolve(body, result.Wardrobe!, state);

        var palette = CharacterPalette.CreateDefault();
        if (result.Palette is not null)
        {
            foreach (var (slot, colour) in result.Palette)
            {
                palette.Set(slot, colour);
            }
        }

        using var bitmap = new SKBitmap(Width, Height);
        using (var canvas = new SKCanvas(bitmap))
        {
            var style = new CharacterStyle { Background = Background, OutlineEnabled = false };
            var fit = CharacterRenderer.BuildFitTransform(
                FitMode.ShowAll, Width, Height, body.DesignWidth, body.DesignHeight);
            CharacterRenderer.Draw(canvas, resolution, palette.AsReadOnly(), fit, style);
            canvas.Flush();
        }

        var skin = 0;
        var ink = 0;
        var minX = Width;
        var maxX = -1;
        var minY = Height;
        var maxY = -1;

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                var isInk = MathF.Abs(pixel.Red - Background.Red) > 6
                    || MathF.Abs(pixel.Green - Background.Green) > 6
                    || MathF.Abs(pixel.Blue - Background.Blue) > 6;
                if (!isInk)
                {
                    continue;
                }

                ink++;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);

                if (Math.Abs(pixel.Red - Skin.Red) < 3
                    && Math.Abs(pixel.Green - Skin.Green) < 3
                    && Math.Abs(pixel.Blue - Skin.Blue) < 3)
                {
                    skin++;
                }
            }
        }

        // A body with no palette would draw entirely in the fallback grey, which is still ink: the share
        // of skin pixels is what tells the two apart.
        var skinShare = skin / (float)(Width * Height);
        AssertThat(skinShare > 0.15f)
            .OverrideFailureMessage(
                $"only {skinShare:P1} of the frame is the body's own skin colour; the palette or the " +
                "colour slots did not reach the renderer")
            .IsTrue();

        // And it is a figure, not a limb: the ink covers most of the frame's height.
        var vertical = (maxY - minY) / (float)Height;
        AssertThat(vertical > 0.75f)
            .OverrideFailureMessage(
                $"the figure only spans {vertical:P0} of the frame's height ({minY}..{maxY}); part of the " +
                "body is missing or drawn somewhere else")
            .IsTrue();

        var horizontal = (maxX - minX) / (float)Width;
        AssertThat(horizontal > 0.15f && horizontal < 0.95f)
            .OverrideFailureMessage(
                $"the figure spans {horizontal:P0} of the frame's width, which is either a sliver or a smear")
            .IsTrue();
    }

    /// <summary>Skip the case when there is no rendering device.</summary>
    /// <param name="caseName">Name to report in the skip line.</param>
    /// <returns>True when the case must be skipped.</returns>
    private static bool NoRenderingDevice(string caseName)
    {
        if (RenderingServer.GetRenderingDevice() is not null)
        {
            return false;
        }

        GD.Print($"[skip] {caseName}: no rendering device in this run");
        return true;
    }
}
