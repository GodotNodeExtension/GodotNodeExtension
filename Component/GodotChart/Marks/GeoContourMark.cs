namespace GodotNodeExtension.Component.GodotChart.Marks;

using Geo;
using System;
using System.Collections.Generic;
using Godot;
using Canvas;

/// <summary>
/// Draws the isolines of a scalar field: contours of elevation, isobars, isotherms - the lines through a field
/// where the value is constant.
/// <para>
/// Every level in <see cref="Levels"/> is traced by <see cref="ContourExtractor"/> and stroked in one pass, so
/// the marks costs one stroke per level and the lines break at the edge of a hole in the field rather than
/// cutting across it. A level's colour comes from the colour channel's scale read at that level, so a contour
/// map can share the ramp of the fill under it.
/// </para>
/// <para>
/// Labelling a line along its length (and keeping the labels clear of each other) is a later step: this mark
/// draws the line, and a tooltip reports the level it belongs to.
/// </para>
/// </summary>
public sealed class GeoContourMark : GeoFieldMark
{
    /// <summary>The mark's hover look stays in the data layer, so a layer cache cannot take it.</summary>
    public override bool InteractionStateInOverlay => false;

    /// <inheritdoc />
    public override GeoGeometrySource Source => GeoGeometrySource.Points;

    /// <summary>
    /// Values whose isolines are drawn. Empty (the default) derives five of them from the field's own range.
    /// </summary>
    public IReadOnlyList<double> Levels { get; set; } = [];

    /// <summary>Width of a contour line, in pixels.</summary>
    public float LineWidth { get; set; } = 1.5f;

    /// <summary>Colour of a level the colour scale cannot map.</summary>
    public Color LineColor { get; set; } = new(0.92f, 0.94f, 0.98f, 0.9f);

    /// <summary>Extra room around a line, in pixels, within which a pointer counts as on it.</summary>
    public float HitTolerance { get; set; } = 4f;

    /// <inheritdoc />
    public override void Render(MarkContext ctx)
    {
        var field = ResolveField(ctx);
        if (!(field.Domain.Size.X > 0f) || !(field.Domain.Size.Y > 0f)) return;

        var levels = ResolveLevels(field);
        if (levels.Count == 0) return;

        float animation = ComputeAnimProgress(ctx);
        var paint = ShapePaint(ctx);

        foreach (double level in levels)
        {
            var segments = SegmentsFor(field, level);
            if (segments.Count == 0) continue;
            float opacity = Mathf.Clamp(ctx.Animation.GlobalOpacity * animation, 0f, 1f);
            if (opacity <= 0f) continue;

            var shape = ShapePath(ctx);
            foreach (var (a, b) in segments)
            {
                var from = ctx.GeoViewport?.Project(a.X, a.Y, ctx.Plot) ?? default;
                var to = ctx.GeoViewport?.Project(b.X, b.Y, ctx.Plot) ?? default;
                shape.MoveTo(from.X, from.Y).LineTo(to.X, to.Y);
            }

            var colour = ColourOf(ctx, field, level, LineColor);
            paint.SetColor(colour with { A = colour.A * opacity })
                 .SetStrokeWidth(LineWidth)
                 .SetAntiAlias(true)
                 .SetLineCap(LineCap.Round);
            ctx.Canvas.Stroke(shape, paint);
        }
    }

    /// <inheritdoc />
    public override HitResult? HitTest(MarkContext ctx, Vector2 screenPos)
    {
        if (ctx.GeoViewport is not { } viewport) return null;

        var field = ResolveField(ctx);
        var levels = ResolveLevels(field);
        var probe = new GeoPoint(screenPos.X, screenPos.Y);
        double reach = (LineWidth / 2.0) + HitTolerance;

        foreach (double level in levels)
        {
            foreach (var (a, b) in SegmentsFor(field, level))
            {
                var from = viewport.Project(a.X, a.Y, ctx.Plot);
                var to = viewport.Project(b.X, b.Y, ctx.Plot);
                if (GeoMath.DistanceToSegment(probe, new GeoPoint(from.X, from.Y), new GeoPoint(to.X, to.Y)) > reach)
                    continue;

                return new HitResult
                {
                    Hit = true,
                    RowIndex = -1,
                    ScreenX = (from.X + to.X) / 2f,
                    ScreenY = (from.Y + to.Y) / 2f,
                    Label = $"{level:G6}",
                    ElementColor = ColourOf(ctx, field, level, LineColor),
                    MarkType = nameof(GeoContourMark),
                };
            }
        }
        return null;
    }

    /// <summary>
    /// Geometry to clip the lines to, or empty (the default) to draw them wherever the field reaches. With the
    /// map's own features handed over, an isoline stops at the coastline instead of running out over the sea.
    /// </summary>
    public IReadOnlyList<GeoFeature> ClipFeatures { get; set; } = [];

    private readonly Dictionary<double, IReadOnlyList<(Vector2 A, Vector2 B)>> _segments = [];
    private IScalarField? _segmentsField;
    private int _segmentsConfig = -1;
    private IReadOnlyList<GeoFeature>? _segmentsClip;
    private int _segmentsClipCount = -1;

    /// <summary>
    /// The segments of one level, extracted once and kept: a line of constant value is a property of the field,
    /// so dragging or zooming the map only re-projects the segments it already has (the extraction is the
    /// expensive half by far). The clip geometry is part of the cache's identity: the extracted segments are
    /// filtered by it as they are stored, so replacing or emptying <see cref="ClipFeatures"/> has to drop them.
    /// </summary>
    private IReadOnlyList<(Vector2 A, Vector2 B)> SegmentsFor(IScalarField field, double level)
    {
        int config = HashCode.Combine(Resolution, Levels.Count);
        if (!ReferenceEquals(_segmentsField, field) || _segmentsConfig != config
            || !ReferenceEquals(_segmentsClip, ClipFeatures) || _segmentsClipCount != ClipFeatures.Count)
        {
            _segments.Clear();
            _segmentsField = field;
            _segmentsConfig = config;
            _segmentsClip = ClipFeatures;
            _segmentsClipCount = ClipFeatures.Count;
        }

        if (_segments.TryGetValue(level, out var cached)) return cached;

        var lines = ContourExtractor.Lines(field, level, Resolution);
        if (ClipFeatures.Count > 0)
        {
            // A segment is kept when its middle is inside the geometry: half a segment may reach past a coastline,
            // which is a pixel at the scale a contour map is read at.
            var kept = new List<(Vector2 A, Vector2 B)>(lines.Count);
            foreach (var (a, b) in lines)
            {
                if (InsideClip((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0)) kept.Add((a, b));
            }
            lines = kept;
        }
        _segments[level] = lines;
        return lines;
    }

    /// <summary>Whether a field-space point is inside the clip geometry (holes are holes).</summary>
    private bool InsideClip(double x, double y)
    {
        foreach (var feature in ClipFeatures)
        {
            bool inOuter = false;
            bool inHole = false;
            foreach (var ring in feature.Geometry.Parts)
            {
                if (ring.Points.Count < 3) continue;
                if (!GeoMath.PointInPolygon(new GeoPoint(x, y), ring.Points)) continue;
                if (ring.IsHole) inHole = true;
                else inOuter = true;
            }
            if (inOuter && !inHole) return true;
        }
        return false;
    }

    /// <summary>The levels to draw: the ones given, or five steps over the field's own values.</summary>
    private List<double> ResolveLevels(IScalarField field)
    {
        if (Levels.Count > 0) return [.. Levels];

        if (!TryValueRange(field, Resolution, out double min, out double max) || !(max > min)) return [];
        var levels = new List<double>(5);
        for (int i = 1; i <= 5; i++) levels.Add(min + ((max - min) * i / 6.0));
        return levels;
    }
}
