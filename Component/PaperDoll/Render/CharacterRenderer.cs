using System;
using System.Collections.Generic;
using GodotNodeExtension.Component.PaperDoll.Model;
using SkiaSharp;

namespace GodotNodeExtension.Component.PaperDoll.Render;

/// <summary>How the renderer maps design-space units onto the target surface.</summary>
public enum FitMode
{
    /// <summary>Use one design unit per pixel, anchored at the design-space origin.</summary>
    None,

    /// <summary>Scale uniformly so the whole doll fits, centred, without cropping.</summary>
    ShowAll,

    /// <summary>Scale uniformly to fill the surface, cropping whatever overflows.</summary>
    Cover,
}

/// <summary>Colours and stroke settings used to draw a doll.</summary>
/// <remarks>
/// Kept deliberately small for the first rendering tier: fills are flat per colour slot and outlines
/// are a single stroked path. Skia's triangle mesh API carries per-vertex colours but no texture
/// coordinates, so gradients cannot ride on the fill itself; a doll whose art needs them has to use
/// the layered-flat-colour convention instead, which is also how the source artwork this component
/// targets is built. Adding a textured tier later extends this type rather than replacing it.
/// </remarks>
public sealed class CharacterStyle
{
    /// <summary>The colour painted first, covering the whole surface.</summary>
    public SKColor Background { get; init; } = SKColors.White;

    /// <summary>Colour used for a subpath that names no colour slot, or names one the palette lacks.</summary>
    public SKColor FallbackFill { get; init; } = new(0xC8, 0xC8, 0xC8);

    /// <summary>When false, the background is left untouched instead of being cleared.</summary>
    public bool PaintBackground { get; init; } = true;

    /// <summary>When true, each layer's silhouette is stroked after it is filled.</summary>
    public bool OutlineEnabled { get; init; } = true;

    /// <summary>Outline colour.</summary>
    public SKColor OutlineColor { get; init; } = new(0x3A, 0x2E, 0x28);

    /// <summary>Outline width in design units.</summary>
    public float OutlineWidth { get; init; } = 2.5f;

    /// <summary>When true, draw edges are antialiased.</summary>
    public bool Antialias { get; init; } = true;

    /// <summary>The default style.</summary>
    public static CharacterStyle Default { get; } = new();
}

/// <summary>
/// Turns a resolved outfit into Skia draw calls.
/// </summary>
/// <remarks>
/// <para>
/// Deliberately split from the Godot node: this class depends on SkiaSharp only, so the whole
/// drawing pipeline can be exercised against a CPU bitmap in tests, with no scene, no rendering
/// device and no engine runtime. The node's job is to own a surface, forward input and nothing else.
/// </para>
/// <para>
/// <b>One vertex array per layer, built fresh each frame.</b> Triangle indices are frozen at import
/// and never change, but the positions they point at do, so the indexed mesh is expanded into a flat
/// vertex list here. Keeping the expansion in one place means the degenerate triangles the
/// tessellator emits for collinear outlines simply contribute zero-area geometry and need no special
/// case.
/// </para>
/// </remarks>
public static class CharacterRenderer
{
    /// <summary>Draws one frame of a resolved outfit.</summary>
    /// <param name="canvas">The target canvas.</param>
    /// <param name="resolution">The resolved outfit to draw.</param>
    /// <param name="palette">Colour slot name to packed 0xRRGGBB, used to resolve fills.</param>
    /// <param name="fit">
    /// Maps design space to pixels. The caller composes this from the surface size and
    /// <see cref="FitMode"/>; see <see cref="BuildFitTransform"/>.
    /// </param>
    /// <param name="style">Colours and stroke settings.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static void Draw(
        SKCanvas canvas,
        OutfitResolution resolution,
        IReadOnlyDictionary<string, int> palette,
        SKMatrix fit,
        CharacterStyle style)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(resolution);
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(style);

        canvas.Save();

        if (style.PaintBackground)
        {
            canvas.Clear(style.Background);
        }

        canvas.Concat(in fit);

        using var fillPaint = new SKPaint
        {
            IsAntialias = style.Antialias,
            Style = SKPaintStyle.Fill,
        };

        using var outlinePaint = new SKPaint
        {
            IsAntialias = style.Antialias,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = style.OutlineWidth,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round,
            Color = style.OutlineColor,
        };

        foreach (var entry in resolution.Entries)
        {
            // A covered entry is kept in the list so seam solving can see the shape underneath; it is
            // simply not drawn.
            if (entry.Covered)
            {
                continue;
            }

            var vertices = BuildVertices(entry.Renderable, out var triangles);
            if (triangles == 0)
            {
                continue;
            }

            // The fill rides on the paint rather than on a per-vertex colour array: the colour is
            // uniform across a renderable at this tier, so repeating it three times per triangle would
            // be an allocation per layer per frame for no visible difference.
            var opacity = (float)Math.Clamp(entry.Renderable.Opacity, 0.0, 1.0);
            if (!float.IsFinite(opacity))
            {
                opacity = 1f;
            }

            fillPaint.Color = ApplyAlpha(ResolveFill(entry.Renderable, palette, style), entry.Alpha * opacity);
            canvas.DrawVertices(SKVertexMode.Triangles, vertices, null!, fillPaint);

            if (!style.OutlineEnabled || !entry.Renderable.StrokeEnabled || style.OutlineWidth <= 0f)
            {
                continue;
            }

            using var outline = BuildOutlinePath(entry.Renderable);
            if (outline is not null)
            {
                outlinePaint.Color = ApplyAlpha(style.OutlineColor, opacity);
                canvas.DrawPath(outline, outlinePaint);
            }
        }

        canvas.Restore();
    }

    /// <summary>
    /// Expands a renderable's deformed mesh into a flat triangle-vertex array.
    /// </summary>
    /// <remarks>
    /// Positions only. The colour is uniform across a renderable at this tier, so it rides on the paint
    /// instead of being repeated three times per triangle; see <see cref="Draw"/>.
    /// </remarks>
    /// <param name="renderable">The renderable to expand.</param>
    /// <param name="triangleCount">Receives the number of triangles retained.</param>
    /// <returns>The flat vertex list, three entries per triangle.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="renderable"/> is null.</exception>
    public static SKPoint[] BuildVertices(Renderable renderable, out int triangleCount)
    {
        ArgumentNullException.ThrowIfNull(renderable);

        var mesh = renderable.Mesh;
        var deformed = mesh.Deformed;
        var triangles = mesh.Triangles;

        var points = new List<SKPoint>(triangles.Length);
        var used = 0;
        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = triangles[t];
            var b = triangles[t + 1];
            var c = triangles[t + 2];
            if ((uint)a >= (uint)deformed.Length || (uint)b >= (uint)deformed.Length || (uint)c >= (uint)deformed.Length)
            {
                continue;
            }

            points.Add(ToPoint(deformed[a]));
            points.Add(ToPoint(deformed[b]));
            points.Add(ToPoint(deformed[c]));
            used++;
        }

        triangleCount = used;
        return [.. points];
    }

    /// <summary>
    /// Builds the silhouette path of a renderable: the boundary edges of its triangulated mesh.
    /// </summary>
    /// <remarks>
    /// Skia cannot stroke a triangle mesh, and drawing every interior edge would show a wireframe, so
    /// the outline is limited to edges that belong to exactly one triangle. That is the silhouette,
    /// and it keeps following the deformation because it is built from the same deformed vertices.
    /// </remarks>
    /// <param name="renderable">The renderable whose outline to build.</param>
    /// <returns>The outline path, or null when the mesh has no boundary.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="renderable"/> is null.</exception>
    public static SKPath? BuildOutlinePath(Renderable renderable)
    {
        ArgumentNullException.ThrowIfNull(renderable);
        var edges = Tessellator.ExtractOutlineEdges(renderable.Mesh.Triangles);
        if (edges.Length == 0)
        {
            return null;
        }

        var deformed = renderable.Mesh.Deformed;
        var path = new SKPath();
        for (var e = 0; e + 1 < edges.Length; e += 2)
        {
            var from = edges[e];
            var to = edges[e + 1];
            if ((uint)from >= (uint)deformed.Length || (uint)to >= (uint)deformed.Length)
            {
                continue;
            }

            var a = ToPoint(deformed[from]);
            var b = ToPoint(deformed[to]);
            path.MoveTo(a.X, a.Y);
            path.LineTo(b.X, b.Y);
        }

        return path;
    }

    /// <summary>
    /// Composes the design-space to pixel transform for a surface.
    /// </summary>
    /// <param name="fit">How to fit the design space into the surface.</param>
    /// <param name="surfaceWidth">Surface width in pixels.</param>
    /// <param name="surfaceHeight">Surface height in pixels.</param>
    /// <param name="designWidth">Doll design width in units.</param>
    /// <param name="designHeight">Doll design height in units.</param>
    /// <returns>The transform to pass to <see cref="Draw"/>.</returns>
    public static SKMatrix BuildFitTransform(
        FitMode fit,
        int surfaceWidth,
        int surfaceHeight,
        float designWidth,
        float designHeight)
    {
        if (fit == FitMode.None || designWidth <= 0f || designHeight <= 0f
            || surfaceWidth <= 0 || surfaceHeight <= 0)
        {
            return SKMatrix.CreateIdentity();
        }

        var scaleX = surfaceWidth / designWidth;
        var scaleY = surfaceHeight / designHeight;
        var scale = fit == FitMode.ShowAll ? MathF.Min(scaleX, scaleY) : MathF.Max(scaleX, scaleY);

        // ShowAll centres the doll; Cover aligns the top-left so the crop is symmetric about the body
        // axis rather than about the bounding box.
        var offsetX = fit == FitMode.ShowAll ? ((surfaceWidth - (designWidth * scale)) * 0.5f) : 0f;
        var offsetY = fit == FitMode.ShowAll ? ((surfaceHeight - (designHeight * scale)) * 0.5f) : 0f;

        return SKMatrix.CreateScaleTranslation(scale, scale, offsetX, offsetY);
    }

    /// <summary>
    /// Resolves the fill colour of a renderable from its first colour slot, falling back when the slot
    /// is missing.
    /// </summary>
    /// <param name="renderable">The renderable to resolve.</param>
    /// <param name="palette">Colour slot name to packed 0xRRGGBB.</param>
    /// <param name="style">Supplies the fallback fill.</param>
    /// <returns>The fill colour.</returns>
    public static SKColor ResolveFill(
        Renderable renderable,
        IReadOnlyDictionary<string, int> palette,
        CharacterStyle style)
    {
        ArgumentNullException.ThrowIfNull(renderable);
        ArgumentNullException.ThrowIfNull(palette);
        ArgumentNullException.ThrowIfNull(style);

        if (renderable.ColorSlotNames.Count == 0)
        {
            return style.FallbackFill;
        }

        // The first rendering tier treats a renderable as one subpath, so the first slot is the fill.
        // A palette entry of pure black is a legitimate colour, so absence is detected by lookup, not
        // by comparing against a sentinel.
        return palette.TryGetValue(renderable.ColorSlotNames[0], out var packed)
            ? FromPackedRgb(packed)
            : style.FallbackFill;
    }

    /// <summary>Converts a packed 0xRRGGBB integer to an opaque Skia colour.</summary>
    /// <param name="packedRgb">The packed colour.</param>
    /// <returns>The Skia colour.</returns>
    public static SKColor FromPackedRgb(int packedRgb)
        => new((byte)((packedRgb >> 16) & 0xFF), (byte)((packedRgb >> 8) & 0xFF), (byte)(packedRgb & 0xFF));

    /// <summary>
    /// Scales a colour's alpha by an entry's alpha multiplier.
    /// </summary>
    /// <remarks>
    /// The multiplier comes from the resolved outfit rather than from the art, so a caller can fade a
    /// whole layer - an equipped ghost costume, a fade-in - without touching the asset.
    /// </remarks>
    /// <param name="color">The base colour.</param>
    /// <param name="alpha">The multiplier; 1 leaves the colour untouched.</param>
    /// <returns>The colour with scaled alpha.</returns>
    public static SKColor ApplyAlpha(SKColor color, float alpha)
    {
        if (alpha >= 1f)
        {
            return color;
        }

        var scaled = (byte)Math.Clamp(color.Alpha * Math.Clamp(alpha, 0f, 1f), 0f, 255f);
        return color.WithAlpha(scaled);
    }

    private static SKPoint ToPoint(Vec2 value) => new(value.X, value.Y);
}
