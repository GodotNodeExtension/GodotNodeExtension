using System;
using GdUnit4;
using GodotNodeExtension.Component.PaperDoll.Assets;
using GodotNodeExtension.Component.PaperDoll.Model;
using GodotNodeExtension.Component.PaperDoll.Render;
using SkiaSharp;
using static GdUnit4.Assertions;
using FileAccess = Godot.FileAccess;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// The hand-written sample is the first figure a user sees, so its rest silhouette must be one connected
/// person rather than detached body pieces.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class SampleDollSilhouetteTest
{
    private const string AssetPath = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_doll.json";
    private const int Width = 500;
    private const int Height = 700;

    private static readonly SKColor Background = new(0xF4, 0xF1, 0xEA);

    [TestCase]
    public void EveryLimitingJointOfTheAdultSampleIsBridgedByBothMeshes()
    {
        var body = LoadBody();

        AssertShared(body, "neck", "head.A", "torso.A", new Vec2(500f, 685f));
        AssertShared(body, "left shoulder", "arm.L.A", "torso.A", new Vec2(548f, 800f));
        AssertShared(body, "right shoulder", "arm.R.A", "torso.A", new Vec2(452f, 800f));
        AssertShared(body, "left hip", "leg.L.A", "torso.A", new Vec2(535f, 1177f));
        AssertShared(body, "right hip", "leg.R.A", "torso.A", new Vec2(465f, 1177f));
    }

    [TestCase]
    public void RenderingTheAdultSampleHasNoBackgroundAtTheOldNeckAndHipGaps()
    {
        var body = LoadBody();
        using var bitmap = RenderBare(body);

        // Each of these was background before the torso carried a neck and the legs tucked under it.
        AssertPainted(bitmap, new Vec2(500f, 700f), "neck");
        AssertPainted(bitmap, new Vec2(500f, 800f), "upper neck");
        AssertPainted(bitmap, new Vec2(500f, 850f), "neck base");
        AssertPainted(bitmap, new Vec2(535f, 1185f), "left hip");
        AssertPainted(bitmap, new Vec2(465f, 1185f), "right hip");

        // The frame still has a background: a full-canvas fill would make every pixel pass the checks above.
        var corner = bitmap.GetPixel(5, 5);
        AssertThat(corner).IsEqual(Background);
    }

    private static BaseBody LoadBody()
    {
        AssertThat(FileAccess.FileExists(AssetPath)).IsTrue();
        using var handle = FileAccess.Open(AssetPath, FileAccess.ModeFlags.Read);
        var result = PaperDollAssets.LoadMany([handle!.GetAsText()]);
        AssertThat(result.Succeeded)
            .OverrideFailureMessage(result.DescribeIssues() is { Length: > 0 } issues
                ? issues
                : "The sample loaded without reporting an issue, but no usable body was produced.")
            .IsTrue();
        return result.Body!;
    }

    private static void AssertShared(BaseBody body, string joint, string firstId, string secondId, Vec2 point)
    {
        var first = body.FindRenderable(firstId);
        var second = body.FindRenderable(secondId);
        AssertThat(first is not null).IsTrue();
        AssertThat(second is not null).IsTrue();

        var inFirst = Geometry.ContainsPoint(first!.Mesh.Rest, point);
        var inSecond = Geometry.ContainsPoint(second!.Mesh.Rest, point);
        AssertThat(inFirst && inSecond)
            .OverrideFailureMessage(
                $"{joint}: {firstId} contains={inFirst}, {secondId} contains={inSecond}; " +
                "the two meshes must overlap at their joint")
            .IsTrue();
    }

    private static SKBitmap RenderBare(BaseBody body)
    {
        body.BodyParams.Apply(body.Skeleton);
        body.Skeleton.Solve();
        foreach (var renderable in body.Renderables)
        {
            renderable.Mesh.Solve(body.Skeleton);
        }

        var state = new CharacterState { BodyParams = body.BodyParams };
        var resolution = OutfitResolver.Resolve(body, new Wardrobe(), state);
        var palette = CharacterPalette.CreateDefault();
        var style = new CharacterStyle
        {
            Background = Background,
            PaintBackground = true,
            OutlineEnabled = true,
        };
        var fit = CharacterRenderer.BuildFitTransform(
            FitMode.ShowAll, Width, Height, body.DesignWidth, body.DesignHeight);

        var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        CharacterRenderer.Draw(canvas, resolution, palette.AsReadOnly(), fit, style);
        canvas.Flush();
        return bitmap;
    }

    private static void AssertPainted(SKBitmap bitmap, Vec2 designPoint, string region)
    {
        var x = (int)MathF.Round(designPoint.X * Width / 1000f);
        var y = (int)MathF.Round(designPoint.Y * Height / 1400f);
        var pixel = bitmap.GetPixel(x, y);
        var difference = Math.Max(
            Math.Abs(pixel.Red - Background.Red),
            Math.Max(Math.Abs(pixel.Green - Background.Green), Math.Abs(pixel.Blue - Background.Blue)));
        AssertThat(difference)
            .OverrideFailureMessage($"{region}: design point {designPoint} mapped to ({x}, {y}) and rendered as background")
            .IsGreater(0);
    }
}
