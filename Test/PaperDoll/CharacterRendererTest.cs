using System;
using System.Collections.Generic;
using GodotNodeExtension.Component.PaperDoll.Model;
using GodotNodeExtension.Component.PaperDoll.Render;
using GdUnit4;
using SkiaSharp;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// Behaviour specification for the Skia rendering tier: how the design space is fitted to a surface,
/// which layer wins a pixel, and that a palette entry actually reaches the bitmap.
/// </summary>
/// <remarks>
/// <para>
/// These cases rasterise into a CPU <see cref="SKBitmap"/> and read pixels back, so they check what a
/// viewer would see rather than that a method was called. That is exactly why the renderer does not
/// reference Godot: the same assertions run headless, in CI, and on a machine with no rendering
/// device.
/// </para>
/// <para>
/// Sample points are always well inside a shape, never on an edge. Antialiasing blends the boundary,
/// so a case that samples a boundary pixel ends up testing Skia's coverage rounding instead of this
/// component's behaviour. Pixels are compared as packed integers because that keeps every assertion on
/// the integer comparer rather than depending on which comparison overloads exist for a colour struct.
/// </para>
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class CharacterRendererTest
{
    private const int SurfaceSize = 200;
    private const int OpaqueBlack = unchecked((int)0xFF000000);

    private const int SkinRgb = 0x204060;
    private const int ShirtRgb = 0xC03040;
    private const int CloakRgb = 0x3070C0;
    private const int GownRgb = 0x40A060;
    private const int BackgroundRgb = 0xEEEEEE;
    private const int FallbackRgb = 0x778899;
    private const int OutlineRgb = 0x101010;

    // ───────────────────────── fixtures ─────────────────────────

    /// <summary>A one-bone skeleton, so a mesh can be bound rigidly and therefore never moves.</summary>
    private static Skeleton BuildSkeleton()
    {
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = "root", ParentName = null, Head = new Vec2(0, 0), Tail = new Vec2(0, 100) });
        skeleton.Bind();
        return skeleton;
    }

    /// <summary>A tessellated axis-aligned rectangle bound rigidly to the single bone.</summary>
    /// <remarks>
    /// Real geometry rather than a bare triangle: these cases are about which pixels a layer covers,
    /// and a rectangle has an interior a sample point can sit in without touching an edge.
    /// </remarks>
    private static SkinnedMesh Rectangle(float x0, float y0, float x1, float y1)
    {
        var corners = new List<Vec2>
        {
            new(x0, y0),
            new(x1, y0),
            new(x1, y1),
            new(x0, y1),
        };

        var tessellated = Tessellator.Triangulate(corners, isClosed: true);
        var rest = corners.ToArray();
        var bindings = new SkinBinding[rest.Length];
        for (var i = 0; i < bindings.Length; i++)
        {
            bindings[i] = SkinBinding.Rigid(0);
        }

        return new SkinnedMesh
        {
            Rest = rest,
            Bindings = bindings,
            Triangles = tessellated.Triangles,
        };
    }

    private static Renderable Part(string id, string slotName, SkinnedMesh mesh, params string[] colorSlots) => new()
    {
        Id = id,
        SlotName = slotName,
        Mesh = mesh,
        ColorSlotNames = colorSlots,
    };

    /// <summary>
    /// A body whose torso fills the middle of the 200x200 design space, plus three garment slots in
    /// front of it: one that simply draws, one that covers the torso, and one that hides it.
    /// </summary>
    /// <remarks>
    /// All three rules live in one fixture so each case differs only in which item it equips. A case
    /// that has to build its own body to test a rule is a case whose rule is hard to distinguish from
    /// its fixture.
    /// </remarks>
    private static BaseBody BuildBody()
    {
        var body = new BaseBody
        {
            Name = "RendererTestBody",
            DesignWidth = SurfaceSize,
            DesignHeight = SurfaceSize,
            Skeleton = BuildSkeleton(),
            BodyParams = new BodyParamSet(),
        };

        body.AddSlot(BodySlot.Create("torso", 40));

        body.AddSlot(GarmentSlot.Create("top", LayerAnchor.InFrontOf("torso"), "upper"));
        body.AddSlot(new GarmentSlot
        {
            Name = "cloak",
            Kind = SlotKind.Garment,
            Anchor = LayerAnchor.InFrontOf("torso"),
            ExclusiveGroup = "outer",
            CoverSlots = ["torso"],
        });
        body.AddSlot(new GarmentSlot
        {
            Name = "gown",
            Kind = SlotKind.Garment,
            Anchor = LayerAnchor.InFrontOf("torso"),
            ExclusiveGroup = "gown",
            HideSlots = ["torso"],
        });

        body.AddRenderable(Part("torso.A", "torso", Rectangle(40, 40, 160, 160), "skin"));
        return body;
    }

    private static Wardrobe BuildWardrobe()
    {
        var wardrobe = new Wardrobe();
        wardrobe.Add(Part("top.small", "top", Rectangle(60, 60, 140, 140), "shirt"));
        wardrobe.Add(Part("cloak.full", "cloak", Rectangle(40, 40, 160, 160), "cloak"));
        wardrobe.Add(Part("gown.wrap", "gown", Rectangle(40, 40, 160, 160), "gown"));
        return wardrobe;
    }

    /// <summary>A palette holding every colour slot the fixture's parts reference.</summary>
    private static Dictionary<string, int> BuildPalette() => new(StringComparer.Ordinal)
    {
        ["skin"] = SkinRgb,
        ["shirt"] = ShirtRgb,
        ["cloak"] = CloakRgb,
        ["gown"] = GownRgb,
    };

    /// <summary>A style with a distinctive background, so "nothing was drawn here" is detectable.</summary>
    private static CharacterStyle BuildStyle(bool outline = false) => new()
    {
        Background = Rgb(BackgroundRgb),
        FallbackFill = Rgb(FallbackRgb),
        OutlineEnabled = outline,
        OutlineColor = Rgb(OutlineRgb),
        OutlineWidth = 4f,
    };

    /// <summary>An opaque Skia colour from a packed 0xRRGGBB value.</summary>
    private static SKColor Rgb(int packedRgb) => CharacterRenderer.FromPackedRgb(packedRgb);

    private static CharacterState NewState(BaseBody body) => new() { BodyParams = body.BodyParams };

    /// <summary>Resolves the body, solving every mesh first, the way the node does before drawing.</summary>
    private static OutfitResolution Resolve(BaseBody body, Wardrobe wardrobe, CharacterState state)
    {
        body.Skeleton.Solve();
        foreach (var renderable in body.Renderables)
        {
            renderable.Mesh.Solve(body.Skeleton);
        }

        foreach (var item in wardrobe.All)
        {
            item.Mesh.Solve(body.Skeleton);
        }

        return OutfitResolver.Resolve(body, wardrobe, state);
    }

    /// <summary>Rasterises a resolution at one design unit per pixel and hands back the pixels.</summary>
    private static SKBitmap Render(
        OutfitResolution resolution,
        CharacterStyle style,
        FitMode fit = FitMode.None,
        float designSize = SurfaceSize)
    {
        var bitmap = new SKBitmap(SurfaceSize, SurfaceSize);
        using var canvas = new SKCanvas(bitmap);
        var transform = CharacterRenderer.BuildFitTransform(fit, SurfaceSize, SurfaceSize, designSize, designSize);
        CharacterRenderer.Draw(canvas, resolution, BuildPalette(), transform, style);
        canvas.Flush();
        return bitmap;
    }

    /// <summary>One pixel as packed ARGB, which keeps every assertion on the integer comparer.</summary>
    private static int Pixel(SKBitmap bitmap, int x, int y)
    {
        var color = bitmap.GetPixel(x, y);
        return (color.Alpha << 24) | (color.Red << 16) | (color.Green << 8) | color.Blue;
    }

    /// <summary>An opaque packed ARGB value from a packed 0xRRGGBB one.</summary>
    private static int Opaque(int packedRgb) => OpaqueBlack | (packedRgb & 0xFFFFFF);

    /// <summary>Counts pixels of one colour, so "this layer never reached the bitmap" is assertable.</summary>
    private static int CountPixels(SKBitmap bitmap, SKColor color)
    {
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red == color.Red && pixel.Green == color.Green && pixel.Blue == color.Blue)
                {
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>Reports whether a name is in one of the resolution's slot-name collections.</summary>
    private static bool ContainsName(IReadOnlyCollection<string> names, string name)
    {
        foreach (var candidate in names)
        {
            if (string.Equals(candidate, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // ───────────────────────── fit transform ─────────────────────────

    [TestCase]
    public void FitModeNoneLeavesDesignUnitsAsPixels()
    {
        var transform = CharacterRenderer.BuildFitTransform(FitMode.None, 800, 600, 1000, 1400);

        AssertThat(transform.ScaleX).IsEqual(1f);
        AssertThat(transform.ScaleY).IsEqual(1f);
        AssertThat(transform.TransX).IsEqual(0f);
        AssertThat(transform.TransY).IsEqual(0f);
    }

    [TestCase]
    public void ShowAllScalesUniformlyToTheConstrainingAxisAndCentres()
    {
        // 1000x1400 design space into 800x600: height constrains, so the scale is 600/1400.
        var transform = CharacterRenderer.BuildFitTransform(FitMode.ShowAll, 800, 600, 1000, 1400);
        var expected = 600f / 1400f;

        AssertThat(MathF.Abs(transform.ScaleX - expected) < 1e-5f).IsTrue();
        AssertThat(MathF.Abs(transform.ScaleY - expected) < 1e-5f).IsTrue();

        // Centred on the free axis, flush on the constrained one.
        AssertThat(MathF.Abs(transform.TransX - ((800f - (1000f * expected)) * 0.5f)) < 1e-4f).IsTrue();
        AssertThat(MathF.Abs(transform.TransY) < 1e-4f).IsTrue();
    }

    [TestCase]
    public void CoverScalesToTheLargerAxisWithoutCentring()
    {
        var transform = CharacterRenderer.BuildFitTransform(FitMode.Cover, 800, 600, 1000, 1400);
        var expected = 800f / 1000f;

        AssertThat(MathF.Abs(transform.ScaleX - expected) < 1e-5f).IsTrue();
        AssertThat(MathF.Abs(transform.ScaleY - expected) < 1e-5f).IsTrue();
        AssertThat(transform.TransX).IsEqual(0f);
        AssertThat(transform.TransY).IsEqual(0f);
    }

    [TestCase]
    public void ADegenerateSurfaceYieldsTheIdentityRatherThanAnInfinity()
    {
        // A control that has not been laid out yet reports a zero size, and an asset being authored can
        // declare a zero design size. Both have to stay usable rather than poisoning every later
        // transform with infinities.
        AssertThat(CharacterRenderer.BuildFitTransform(FitMode.ShowAll, 0, 600, 1000, 1400).IsIdentity).IsTrue();
        AssertThat(CharacterRenderer.BuildFitTransform(FitMode.ShowAll, 800, 0, 1000, 1400).IsIdentity).IsTrue();
        AssertThat(CharacterRenderer.BuildFitTransform(FitMode.ShowAll, 800, 600, 0, 1400).IsIdentity).IsTrue();
        AssertThat(CharacterRenderer.BuildFitTransform(FitMode.ShowAll, 800, 600, 1000, 0).IsIdentity).IsTrue();
    }

    [TestCase]
    public void AShowAllFitIsInvertibleSoHitTestingCanMapBack()
    {
        var transform = CharacterRenderer.BuildFitTransform(FitMode.ShowAll, 800, 600, 1000, 1400);
        AssertThat(transform.TryInvert(out var inverse)).IsTrue();

        var roundTrip = inverse.MapPoint(transform.MapPoint(321f, 654f));
        AssertThat(MathF.Abs(roundTrip.X - 321f) < 1e-3f).IsTrue();
        AssertThat(MathF.Abs(roundTrip.Y - 654f) < 1e-3f).IsTrue();
    }

    // ───────────────────────── fill resolution ─────────────────────────

    [TestCase]
    public void TheFirstColourSlotDecidesTheFill()
    {
        var renderable = Part("x", "torso", Rectangle(0, 0, 10, 10), "shirt", "skin");
        var fill = CharacterRenderer.ResolveFill(renderable, BuildPalette(), BuildStyle());

        AssertThat(fill.Red).IsEqual((byte)0xC0);
        AssertThat(fill.Green).IsEqual((byte)0x30);
        AssertThat(fill.Blue).IsEqual((byte)0x40);
    }

    [TestCase]
    public void AMissingColourSlotFallsBackInsteadOfDrawingTransparent()
    {
        // Drawing nothing would be the silent failure: the part would vanish rather than merely look
        // wrong, which is far harder to notice while authoring an asset.
        var renderable = Part("x", "torso", Rectangle(0, 0, 10, 10), "not-in-the-palette");
        var style = BuildStyle();

        AssertThat(CharacterRenderer.ResolveFill(renderable, BuildPalette(), style).Blue)
            .IsEqual(style.FallbackFill.Blue);
    }

    [TestCase]
    public void APartWithNoColourSlotAtAllFallsBack()
    {
        var renderable = Part("x", "torso", Rectangle(0, 0, 10, 10));
        var style = BuildStyle();

        AssertThat(CharacterRenderer.ResolveFill(renderable, BuildPalette(), style).Blue)
            .IsEqual(style.FallbackFill.Blue);
    }

    [TestCase]
    public void PureBlackIsAUsableColourRatherThanTreatedAsUnset()
    {
        // Absence is decided by a palette lookup, not by comparing against a sentinel, so a doll can be
        // drawn in black without the renderer concluding the colour was never set.
        var palette = BuildPalette();
        palette["skin"] = 0x000000;
        var renderable = Part("x", "torso", Rectangle(0, 0, 10, 10), "skin");
        var fill = CharacterRenderer.ResolveFill(renderable, palette, BuildStyle());

        AssertThat(fill.Red).IsEqual((byte)0);
        AssertThat(fill.Green).IsEqual((byte)0);
        AssertThat(fill.Blue).IsEqual((byte)0);
    }

    [TestCase]
    public void PackedColorsConvertChannelForChannel()
    {
        var color = CharacterRenderer.FromPackedRgb(0x123456);

        AssertThat(color.Red).IsEqual((byte)0x12);
        AssertThat(color.Green).IsEqual((byte)0x34);
        AssertThat(color.Blue).IsEqual((byte)0x56);
        AssertThat(color.Alpha).IsEqual((byte)0xFF);
    }

    // ───────────────────────── rasterised output ─────────────────────────

    [TestCase]
    public void TheBackgroundIsPaintedOnlyWhenAsked()
    {
        var body = BuildBody();
        var resolution = Resolve(body, BuildWardrobe(), NewState(body));

        using var painted = Render(resolution, BuildStyle());

        // The corner lies outside every part, so it can only be the background.
        AssertThat(Pixel(painted, 2, 2)).IsEqual(Opaque(BackgroundRgb));

        using var unpainted = Render(resolution, new CharacterStyle { PaintBackground = false });
        AssertThat(Pixel(unpainted, 2, 2)).IsEqual(0);
    }

    [TestCase]
    public void ABodyPartIsFilledWithItsPaletteColour()
    {
        var body = BuildBody();
        var resolution = Resolve(body, BuildWardrobe(), NewState(body));

        using var bitmap = Render(resolution, BuildStyle());

        // (45,45) is inside the torso rectangle and outside the garment the fixture could equip.
        AssertThat(Pixel(bitmap, 45, 45)).IsEqual(Opaque(SkinRgb));
    }

    [TestCase]
    public void AnEquippedGarmentWinsThePixelsItCovers()
    {
        var body = BuildBody();
        var wardrobe = BuildWardrobe();
        var state = NewState(body);
        state.Equip("top", "top.small");

        var resolution = Resolve(body, wardrobe, state);
        using var bitmap = Render(resolution, BuildStyle());

        // The garment rectangle sits inside the torso rectangle, so the centre belongs to the garment
        // while the ring around it still belongs to the body.
        AssertThat(Pixel(bitmap, 100, 100)).IsEqual(Opaque(ShirtRgb));
        AssertThat(Pixel(bitmap, 45, 45)).IsEqual(Opaque(SkinRgb));
    }

    [TestCase]
    public void ACoveredEntryKeepsItsGeometryInTheListButIsNotDrawn()
    {
        var body = BuildBody();
        var wardrobe = BuildWardrobe();
        var state = NewState(body);
        state.Equip("cloak", "cloak.full");

        var resolution = Resolve(body, wardrobe, state);
        using var bitmap = Render(resolution, BuildStyle());

        // Covering is the reason a hidden shape still has to be laid out: seam solving needs to know
        // where the shape underneath ended even though nothing of it reaches the screen.
        var torso = resolution.Find("torso.A");
        AssertThat(torso is not null).IsTrue();
        AssertThat(torso!.Value.Covered).IsTrue();
        AssertThat(resolution.ContainsSlot("torso")).IsTrue();

        AssertThat(Pixel(bitmap, 100, 100)).IsEqual(Opaque(CloakRgb));
        AssertThat(CountPixels(bitmap, Rgb(SkinRgb))).IsEqual(0);
    }

    [TestCase]
    public void AHiddenSlotLeavesTheDrawListEntirely()
    {
        var body = BuildBody();
        var wardrobe = BuildWardrobe();
        var state = NewState(body);
        state.Equip("gown", "gown.wrap");

        var resolution = Resolve(body, wardrobe, state);
        using var bitmap = Render(resolution, BuildStyle());

        // Hiding removes the geometry: a floor-length gown replaces the legs rather than painting over
        // them, which is what keeps the vertex count down and the layering honest.
        AssertThat(resolution.Find("torso.A") is null).IsTrue();
        AssertThat(resolution.ContainsSlot("torso")).IsFalse();
        AssertThat(ContainsName(resolution.HiddenSlots, "torso")).IsTrue();

        AssertThat(Pixel(bitmap, 100, 100)).IsEqual(Opaque(GownRgb));
        AssertThat(CountPixels(bitmap, Rgb(SkinRgb))).IsEqual(0);
    }

    [TestCase]
    public void AnEmptyOutfitStillClearsTheSurface()
    {
        // A body with no slots cannot draw anything, which is the state a scene is in while an asset is
        // still being built. The surface has to come out cleared rather than holding the previous
        // frame's pixels.
        var body = new BaseBody
        {
            Name = "Empty",
            DesignWidth = SurfaceSize,
            DesignHeight = SurfaceSize,
            Skeleton = BuildSkeleton(),
            BodyParams = new BodyParamSet(),
        };

        var resolution = Resolve(body, new Wardrobe(), NewState(body));
        using var bitmap = Render(resolution, BuildStyle());

        AssertThat(resolution.Entries.Count).IsEqual(0);
        AssertThat(Pixel(bitmap, 100, 100)).IsEqual(Opaque(BackgroundRgb));
    }

    [TestCase]
    public void TheOutlineIsStrokedOnTheSilhouetteWhenEnabled()
    {
        var body = BuildBody();
        var resolution = Resolve(body, BuildWardrobe(), NewState(body));

        using var withOutline = Render(resolution, BuildStyle(outline: true));
        using var withoutOutline = Render(resolution, BuildStyle(outline: false));

        // Skia cannot stroke a vertex mesh, so the outline comes from walking the edges that belong to
        // exactly one triangle. It therefore paints pixels the fill never reaches, and leaves the
        // interior untouched.
        AssertThat(CountPixels(withOutline, Rgb(OutlineRgb)) > 0).IsTrue();
        AssertThat(CountPixels(withoutOutline, Rgb(OutlineRgb))).IsEqual(0);
        AssertThat(Pixel(withOutline, 100, 100)).IsEqual(Pixel(withoutOutline, 100, 100));
    }

    [TestCase]
    public void AZeroWidthOutlineDrawsNothingExtra()
    {
        // Documented as "off", so a scene can disable outlines with a width slider alone instead of
        // having to keep a checkbox in sync with it.
        var body = BuildBody();
        var resolution = Resolve(body, BuildWardrobe(), NewState(body));

        using var bitmap = Render(
            resolution,
            new CharacterStyle
            {
                Background = Rgb(BackgroundRgb),
                OutlineEnabled = true,
                OutlineColor = Rgb(OutlineRgb),
                OutlineWidth = 0f,
            });

        AssertThat(CountPixels(bitmap, Rgb(OutlineRgb))).IsEqual(0);
        AssertThat(Pixel(bitmap, 45, 45)).IsEqual(Opaque(SkinRgb));
    }

    [TestCase]
    public void TheFitShrinksTheDollWithTheSurface()
    {
        // The transform is applied to the geometry, not to the finished bitmap, so resizing changes how
        // large the doll is drawn and never which part of it is visible.
        var body = BuildBody();
        var resolution = Resolve(body, BuildWardrobe(), NewState(body));

        using var bitmap = Render(resolution, BuildStyle(), FitMode.ShowAll, designSize: SurfaceSize * 2f);

        // At half scale the torso spans 20..80 instead of 40..160, so (50,50) is inside it and
        // (150,150) is outside.
        AssertThat(Pixel(bitmap, 50, 50)).IsEqual(Opaque(SkinRgb));
        AssertThat(Pixel(bitmap, 150, 150)).IsEqual(Opaque(BackgroundRgb));
    }

    // ───────────────────────── hit testing against solved geometry ─────────────────────────

    [TestCase]
    public void APointIsTestedAgainstThePosedOutlineNotTheRestOutline()
    {
        var body = BuildBody();
        var resolution = Resolve(body, BuildWardrobe(), NewState(body));
        var mesh = resolution.Entries[0].Renderable.Mesh;

        // Hit testing reads the solved positions, so a click follows the doll as it is posed rather
        // than following the outline it was authored with.
        AssertThat(Geometry.ContainsPoint(mesh.Deformed, new Vec2(100, 100))).IsTrue();
        AssertThat(Geometry.ContainsPoint(mesh.Deformed, new Vec2(5, 5))).IsFalse();
    }

    [TestCase]
    public void AnEmptyOutlineCannotBeHit()
    {
        // A mesh with no vertices reports an empty span, which must read as "nothing there" rather
        // than as a hit at any point.
        AssertThat(Geometry.ContainsPoint(ReadOnlySpan<Vec2>.Empty, new Vec2(100, 100))).IsFalse();

        // Fewer than three points cannot enclose anything either.
        Vec2[] twoPoints = [new(0, 0), new(10, 10)];
        AssertThat(Geometry.ContainsPoint(twoPoints, new Vec2(5, 5))).IsFalse();
    }
}
