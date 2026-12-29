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
/// Contract of the project-owned male reference figure: its structure, its three shape controls and
/// the pixels those controls are supposed to change.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MaleReferenceAssetTest
{
    private const string BodyPath = "res://Example/PaperDoll/Assets/Male/male_reference.json";
    private const int Width = 800;
    private const int Height = 1200;
    private static readonly SKColor Background = new(0xF4, 0xF1, 0xEA);

    [TestCase]
    public void TheReferenceLoadsWithItsDesignedControlsAndNoWardrobe()
    {
        var result = LoadReference();

        AssertThat(result.Body!.Name).IsEqual("StudioMaleReference");
        AssertThat(result.Body.Skeleton.Bones.Count).IsEqual(19);
        AssertThat(result.Body.Skeleton.Joints.Count).IsEqual(10);
        AssertThat(result.Body.Renderables.Count).IsEqual(33);
        AssertThat(result.Body.Slots.Count).IsEqual(15);
        AssertThat(GarmentSlotCount(result.Body)).IsEqual(0);
        AssertThat(result.Body.BodyParams.Definitions.Count).IsEqual(3);
        AssertThat(result.Wardrobe!.All.Count).IsEqual(0);
        AssertThat(result.Body.FindRenderable("body.A")!.StrokeEnabled).IsTrue();
        AssertThat(result.Body.FindRenderable("shade.03-pectoral.L")!.StrokeEnabled).IsFalse();

        var height = Definition(result.Body, "height");
        AssertThat(height.Min).IsEqual(0.88f);
        AssertThat(height.Max).IsEqual(1.06f);
        AssertThat(height.Default).IsEqual(1.0f);
        var weight = Definition(result.Body, "weight");
        AssertThat(weight.Min).IsEqual(0.86f);
        AssertThat(weight.Max).IsEqual(1.14f);
        var face = Definition(result.Body, "faceRoundness");
        AssertThat(face.Min).IsEqual(0.82f);
        AssertThat(face.Max).IsEqual(1.18f);
        AssertThat(result.Body.BodyParams.Validate(result.Body.Skeleton, result.Body.Name).Count).IsEqual(0);
    }

    [TestCase]
    public void DefaultParametersLeaveEveryVertexAtRest()
    {
        var body = LoadReference().Body!;
        Shape(body, 1f, 1f, 1f);

        foreach (var renderable in body.Renderables)
        {
            var rest = renderable.Mesh.Rest;
            var deformed = renderable.Mesh.Deformed;
            for (var index = 0; index < rest.Length; index++)
            {
                AssertThat(deformed[index].DistanceTo(rest[index]))
                    .OverrideFailureMessage($"{renderable.Id} vertex {index} moved at the default values")
                    .IsLess(0.01f);
            }
        }
    }

    [TestCase]
    public void HeightMovesTheCrownAndKeepsFeetGroundedWithinTheCanvas()
    {
        var body = LoadReference().Body!;
        Shape(body, 1f, 1f, 1f);
        var rest = Bounds(body, renderable => true);

        Shape(body, 0.88f, 1f, 1f);
        var shortBody = Bounds(body, renderable => true);
        AssertThat(shortBody.Min.Y > rest.Min.Y + 50f).IsTrue();
        AssertThat(MathF.Abs(shortBody.Max.Y - rest.Max.Y) < 0.5f).IsTrue();

        Shape(body, 1.06f, 1f, 1f);
        var tallBody = Bounds(body, renderable => true);
        AssertThat(tallBody.Min.Y < rest.Min.Y - 20f).IsTrue();
        AssertThat(tallBody.Min.Y >= 0f).IsTrue();
        AssertThat(MathF.Abs(tallBody.Max.Y - rest.Max.Y) < 0.5f).IsTrue();
    }

    [TestCase]
    public void WeightWidensTheBodyWithoutScalingTheHeadAsMuch()
    {
        var body = LoadReference().Body!;
        Shape(body, 1f, 0.86f, 1f);
        var narrow = Bounds(body, renderable => true);
        var narrowHead = Bounds(body, renderable => renderable.Id == "hair.A");

        Shape(body, 1f, 1.14f, 1f);
        var wide = Bounds(body, renderable => true);
        var wideHead = Bounds(body, renderable => renderable.Id == "hair.A");

        var bodyGrowth = (wide.Max.X - wide.Min.X) / (narrow.Max.X - narrow.Min.X);
        var headGrowth = (wideHead.Max.X - wideHead.Min.X) / (narrowHead.Max.X - narrowHead.Min.X);
        AssertThat(bodyGrowth > 1.20f).IsTrue();
        AssertThat(MathF.Abs(headGrowth - 1f) < 0.06f).IsTrue();
    }

    [TestCase]
    public void FaceRoundnessChangesTheJawButNotUpperFaceFeatures()
    {
        var body = LoadReference().Body!;
        Shape(body, 1f, 1f, 1f);
        var restHead = HeadBounds(body);
        var restWidth = WidthAtY(HeadMesh(body), 350f);

        Shape(body, 1f, 1f, 0.82f);
        var narrowWidth = WidthAtY(HeadMesh(body), 350f);
        var narrowChin = HeadBounds(body).Max.Y;
        AssertAtRest(body, "hair.A");
        AssertAtRest(body, "eye.white.L.A");
        AssertAtRest(body, "eye.iris.R.A");
        AssertAtRest(body, "brow.R.A");

        Shape(body, 1f, 1f, 1.18f);
        var wideWidth = WidthAtY(HeadMesh(body), 350f);
        var wideChin = HeadBounds(body).Max.Y;
        AssertAtRest(body, "hair.A");
        AssertAtRest(body, "eye.white.L.A");
        AssertAtRest(body, "nose.A");

        AssertThat(narrowWidth < restWidth - 4f).IsTrue();
        AssertThat(wideWidth > restWidth + 4f).IsTrue();
        AssertThat(narrowChin > restHead.Max.Y).IsTrue();
        AssertThat(wideChin < restHead.Max.Y).IsTrue();
    }

    [TestCase]
    public void AllExtremeCombinationsStayFiniteInsideTheDesignSpace()
    {
        var body = LoadReference().Body!;
        float[] heights = [0.88f, 1.06f];
        float[] weights = [0.86f, 1.14f];
        float[] faces = [0.82f, 1.18f];
        foreach (var height in heights)
        {
            foreach (var weight in weights)
            {
                foreach (var face in faces)
                {
                    Shape(body, height, weight, face);
                    foreach (var renderable in body.Renderables)
                    {
                        foreach (var point in renderable.Mesh.Deformed)
                        {
                            AssertThat(float.IsFinite(point.X) && float.IsFinite(point.Y)).IsTrue();
                            AssertThat(point.X >= 0f && point.X <= 1000f).IsTrue();
                            AssertThat(point.Y >= 0f && point.Y <= 1500f).IsTrue();
                        }
                    }
                }
            }
        }
    }

    [TestCase]
    public void RenderedReferenceHasReadableSkinHairEyesAndMouth()
    {
        var result = LoadReference();
        var body = result.Body!;
        Shape(body, 1f, 1f, 1f);
        var state = new CharacterState { BodyParams = body.BodyParams };
        var resolution = OutfitResolver.Resolve(body, new Wardrobe(), state);
        var palette = CharacterPalette.CreateDefault();
        foreach (var (slot, packed) in result.Palette!)
        {
            palette.Set(slot, packed);
        }

        using var bitmap = new SKBitmap(Width, Height);
        using (var canvas = new SKCanvas(bitmap))
        {
            var fit = CharacterRenderer.BuildFitTransform(
                FitMode.ShowAll, Width, Height, body.DesignWidth, body.DesignHeight);
            CharacterRenderer.Draw(
                canvas, resolution, palette.AsReadOnly(), fit, new CharacterStyle { Background = Background });
            canvas.Flush();
        }

        var skin = CountNear(bitmap, palette.Get("skin"), 3);
        var hair = CountNear(bitmap, palette.Get("hair"), 3);
        var iris = CountNear(bitmap, palette.Get("iris"), 3);
        var pupil = CountNear(bitmap, palette.Get("pupil"), 3);
        var eyeWhite = CountNear(bitmap, palette.Get("eye.white"), 3);
        var mouth = CountNear(bitmap, palette.Get("mouth"), 3);
        AssertThat(skin > 5000).OverrideFailureMessage($"skin={skin}").IsTrue();
        AssertThat(hair > 300).OverrideFailureMessage($"hair={hair}").IsTrue();
        AssertThat(iris > 20).OverrideFailureMessage($"iris={iris}").IsTrue();
        AssertThat(pupil > 10).OverrideFailureMessage($"pupil={pupil}").IsTrue();
        AssertThat(eyeWhite > 20).OverrideFailureMessage($"eyeWhite={eyeWhite}").IsTrue();
        AssertThat(mouth > 5).OverrideFailureMessage($"mouth={mouth}").IsTrue();
        AssertThat(bitmap.GetPixel(3, 3)).IsEqual(Background);
    }

    private static DollLoadResult LoadReference()
    {
        AssertThat(FileAccess.FileExists(BodyPath)).IsTrue();
        using var bodyFile = FileAccess.Open(BodyPath, FileAccess.ModeFlags.Read);
        var result = PaperDollAssets.LoadMany([bodyFile!.GetAsText()]);
        AssertThat(result.Succeeded)
            .OverrideFailureMessage(result.DescribeIssues() is { Length: > 0 } issues ? issues : "asset load failed")
            .IsTrue();
        AssertThat(result.Issues.Count).IsEqual(0);
        return result;
    }

    private static BodyParamDef Definition(BaseBody body, string name)
    {
        foreach (var definition in body.BodyParams.Definitions)
        {
            if (definition.Name == name)
            {
                return definition;
            }
        }

        throw new InvalidOperationException($"Missing body parameter {name}.");
    }

    private static int GarmentSlotCount(BaseBody body)
    {
        var count = 0;
        foreach (var slot in body.Slots)
        {
            if (slot.Kind == SlotKind.Garment)
            {
                count++;
            }
        }

        return count;
    }

    private static void Shape(BaseBody body, float height, float weight, float face)
    {
        body.BodyParams.Set("height", height);
        body.BodyParams.Set("weight", weight);
        body.BodyParams.Set("faceRoundness", face);
        body.BodyParams.Apply(body.Skeleton);
        body.Skeleton.Solve();
        foreach (var renderable in body.Renderables)
        {
            renderable.Mesh.Solve(body.Skeleton);
        }
    }

    private static Bounds2 Bounds(BaseBody body, Func<Renderable, bool> include)
    {
        var min = new Vec2(float.MaxValue, float.MaxValue);
        var max = new Vec2(float.MinValue, float.MinValue);
        foreach (var renderable in body.Renderables)
        {
            if (!include(renderable))
            {
                continue;
            }

            foreach (var point in renderable.Mesh.Deformed)
            {
                min = new Vec2(MathF.Min(min.X, point.X), MathF.Min(min.Y, point.Y));
                max = new Vec2(MathF.Max(max.X, point.X), MathF.Max(max.Y, point.Y));
            }
        }

        return new Bounds2(min, max);
    }

    private static SkinnedMesh HeadMesh(BaseBody body)
    {
        var main = body.FindRenderable("body.A");
        AssertThat(main is not null).IsTrue();
        return main!.Mesh;
    }

    private static Bounds2 HeadBounds(BaseBody body)
    {
        var mesh = HeadMesh(body);
        var min = new Vec2(float.MaxValue, float.MaxValue);
        var max = new Vec2(float.MinValue, float.MinValue);
        for (var index = 0; index < mesh.Rest.Length; index++)
        {
            if (mesh.Rest[index].Y > 394f)
            {
                continue;
            }

            var point = mesh.Deformed[index];
            min = new Vec2(MathF.Min(min.X, point.X), MathF.Min(min.Y, point.Y));
            max = new Vec2(MathF.Max(max.X, point.X), MathF.Max(max.Y, point.Y));
        }

        return new Bounds2(min, max);
    }

    private static float WidthAtY(SkinnedMesh mesh, float y)
    {
        var points = mesh.Deformed;
        var minimum = float.MaxValue;
        var maximum = float.MinValue;
        for (var index = 0; index < points.Length; index++)
        {
            var a = points[index];
            var b = points[(index + 1) % points.Length];
            if (MathF.Min(a.Y, b.Y) > y || MathF.Max(a.Y, b.Y) < y || MathF.Abs(a.Y - b.Y) < 1e-6f)
            {
                continue;
            }

            var x = a.X + ((b.X - a.X) * ((y - a.Y) / (b.Y - a.Y)));
            minimum = MathF.Min(minimum, x);
            maximum = MathF.Max(maximum, x);
        }

        return maximum - minimum;
    }

    private static void AssertAtRest(BaseBody body, string id)
    {
        var renderable = body.FindRenderable(id);
        AssertThat(renderable is not null).IsTrue();
        var rest = renderable!.Mesh.Rest;
        var deformed = renderable.Mesh.Deformed;
        for (var index = 0; index < rest.Length; index++)
        {
            AssertThat(deformed[index].DistanceTo(rest[index]) < 1e-4f).IsTrue();
        }
    }

    private static int CountNear(SKBitmap bitmap, int packed, int tolerance)
    {
        var target = CharacterRenderer.FromPackedRgb(packed);
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (Math.Abs(pixel.Red - target.Red) <= tolerance
                    && Math.Abs(pixel.Green - target.Green) <= tolerance
                    && Math.Abs(pixel.Blue - target.Blue) <= tolerance)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
