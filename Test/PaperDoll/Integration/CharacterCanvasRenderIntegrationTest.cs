using System;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.PaperDoll;
using GodotNodeExtension.Component.PaperDoll.Render;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// Pixel-level verification that a <see cref="CharacterCanvas"/> draws its doll *inside its own
/// rectangle*, on the real rendering device.
/// </summary>
/// <remarks>
/// <para>
/// Why this suite exists: the canvas rasterises into a Skia surface that may be a multiple of the
/// control's size (supersampling) and then presents it. Presenting it at its natural size draws the
/// doll that many times too large and shifted out of the control's rectangle - and because a
/// <see cref="Control"/> does not clip by default, the overflow lands on the rest of the page instead
/// of looking like a bug. Nothing below the presentation step can see this: the Skia tests check what
/// the surface contains (<see cref="CharacterRendererTest"/>), and the layout tests check node sizes.
/// Only the pixels the engine actually put on screen can tell the two apart.
/// </para>
/// <para>
/// The suites skip themselves without a rendering device, so run them with one:
/// <c>python Tools/run_tests.py --suite res://Test/PaperDoll --render</c>.
/// </para>
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class CharacterCanvasRenderIntegrationTest
{
    private const string BodyAsset = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_doll.json";
    private const string WardrobeAsset = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_wardrobe.json";

    /// <summary>The viewport the fixture renders into; large enough to see spilling.</summary>
    private static readonly Vector2I ViewSize = new(600, 600);

    /// <summary>The doll control's rectangle inside that viewport, deliberately off-centre.</summary>
    private static readonly Vector2 CanvasOrigin = new(40f, 60f);
    private static readonly Vector2 CanvasSize = new(360f, 420f);

    /// <summary>Background of the area around the canvas, chosen to be nothing like skin.</summary>
    private static readonly Color Surrounding = new(0.10f, 0.35f, 0.20f);

    /// <summary>The doll's skin colour as the shipped palette defines it.</summary>
    private static readonly Color Skin = new(0.949f, 0.843f, 0.741f); // 0xF2D7BD

    /// <summary>How far a channel may differ from <see cref="Skin"/> and still count as the doll.</summary>
    private const float SkinTolerance = 0.06f;

    /// <summary>How many frames to let the surface upload and the draw happen.</summary>
    private const int FramesToSettle = 12;

    [TestCase]
    public async Task TheDollIsDrawnInsideTheCanvasAndNowhereElse()
    {
        if (NoRenderingDevice(nameof(TheDollIsDrawnInsideTheCanvasAndNowhereElse)))
        {
            return;
        }

        if (!HasSceneTree())
        {
            return;
        }

        var tree = (SceneTree)Engine.GetMainLoop();
        var viewport = new SubViewport
        {
            Size = ViewSize,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            TransparentBg = false,
        };

        tree.Root.AddChild(viewport);

        try
        {
            viewport.AddChild(new ColorRect { Color = Surrounding, Size = ViewSize });

            var canvas = new CharacterCanvas
            {
                Position = CanvasOrigin,
                Size = CanvasSize,
                BodyAssetPaths = [BodyAsset],
                WardrobeAssetPaths = [WardrobeAsset],
                Fit = FitMode.ShowAll,
                Supersample = 2,
            };

            viewport.AddChild(canvas);

            // Supersampling is the configuration that exposes the bug, so the fixture asserts it is
            // actually on: at 1 the surface and the control are the same size and the wrong call happens
            // to look right.
            AssertThat(canvas.Supersample).IsEqual(2);
            AssertThat(canvas.Body is not null).IsTrue();

            for (var frame = 0; frame < FramesToSettle; frame++)
            {
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }

            Image image = viewport.GetTexture().GetImage();

            var insideSkin = 0;
            var outsideSkin = 0;
            var outsideFirst = Vector2I.Zero;

            for (var y = 0; y < image.GetHeight(); y++)
            {
                for (var x = 0; x < image.GetWidth(); x++)
                {
                    if (!IsSkin(image.GetPixel(x, y)))
                    {
                        continue;
                    }

                    var inside = x >= CanvasOrigin.X && x < CanvasOrigin.X + CanvasSize.X
                        && y >= CanvasOrigin.Y && y < CanvasOrigin.Y + CanvasSize.Y;

                    if (inside)
                    {
                        insideSkin++;
                    }
                    else
                    {
                        if (outsideSkin == 0)
                        {
                            outsideFirst = new Vector2I(x, y);
                        }

                        outsideSkin++;
                    }
                }
            }

            // Guard against a vacuous pass in the other direction: if the doll were not drawn at all,
            // "no skin outside the canvas" would hold trivially.
            AssertThat(insideSkin > 500)
                .OverrideFailureMessage($"only {insideSkin} doll pixels inside the canvas; nothing was drawn")
                .IsTrue();

            AssertThat(outsideSkin).OverrideFailureMessage(
                $"{outsideSkin} doll pixels outside the canvas rectangle, first at {outsideFirst}: " +
                "the Skia surface is supersampled, so it has to be presented scaled into the control's " +
                "own rect rather than blitted at its natural size")
                .IsEqual(0);
        }
        finally
        {
            viewport.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    /// <summary>Reports whether a pixel is the doll's skin colour, within tolerance.</summary>
    /// <param name="pixel">The pixel to test.</param>
    /// <returns>True when the pixel reads as skin.</returns>
    private static bool IsSkin(Color pixel)
        => MathF.Abs(pixel.R - Skin.R) < SkinTolerance
        && MathF.Abs(pixel.G - Skin.G) < SkinTolerance
        && MathF.Abs(pixel.B - Skin.B) < SkinTolerance;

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

    /// <summary>Skip the case when there is no scene tree to render into.</summary>
    /// <returns>True when the case must be skipped.</returns>
    private static bool HasSceneTree()
    {
        if (Engine.GetMainLoop() is SceneTree)
        {
            return true;
        }

        GD.Print("[skip] the render fixture needs a SceneTree; none in this run");
        return false;
    }
}
