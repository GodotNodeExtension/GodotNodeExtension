namespace GodotNodeExtension.Component.GodotChart;

using System;
using System.Collections.Generic;
using Godot;
using Canvas;

/// <summary>
/// Fills a scalar field in classes: for every break, the region at or above it is filled with the colour of the
/// band it starts, from the lowest break upwards - the flat bands of a printed weather map, whose edges are the
/// isolines themselves.
/// <para>
/// The bands are <b>geometry</b>, not a raster of the field: each one is the region the level line encloses, so the
/// edge between two bands is a vector edge - as sharp as the lines drawn over it, at any zoom. A raster of the same
/// map has to round every edge to its own pixels, which is what a banded map must not do.
/// </para>
/// </summary>
public sealed class GeoFieldBandMark : GeoFieldMark
{
    /// <inheritdoc />
    public override GeoGeometrySource Source => GeoGeometrySource.Points;

    /// <summary>Band boundaries, low to high; empty (the default) derives five inside the field's own range.</summary>
    public IReadOnlyList<double> Breaks { get; set; } = [];

    /// <summary>
    /// Geometry to keep the bands inside - a coastline, a country - or empty (the default) for the field's whole
    /// rectangle. It is drawn as a clip, so the bands end on the outline and not on the pixels of a mask.
    /// </summary>
    public IReadOnlyList<GeoFeature> ClipFeatures { get; set; } = [];

    /// <summary>Colour of a band no scale can colour.</summary>
    public Color FallbackColor { get; set; } = new(0.35f, 0.55f, 0.85f);

    /// <summary>Opacity of the whole layer, on top of what the colours carry.</summary>
    public float Opacity { get; set; } = 1f;

    /// <inheritdoc />
    public override void Render(MarkContext ctx)
    {
        var field = ResolveField(ctx);
        if (!(field.Domain.Size.X > 0f) || !(field.Domain.Size.Y > 0f)) return;
        if (ctx.GeoViewport is not { } viewport) return;

        float animation = ComputeAnimProgress(ctx);
        float opacity = Mathf.Clamp(ctx.Animation.GlobalOpacity * animation * Mathf.Clamp(Opacity, 0f, 1f), 0f, 1f);
        if (opacity <= 0f) return;

        var breaks = ResolveBreaks(field);
        if (breaks.Count == 0) return;
        bool hasRange = TryValueRange(field, Resolution, out _, out double highest);

        IDisposable? scope = null;
        if (ClipFeatures.Count > 0 && ctx.Canvas.Capabilities.SupportsPathClipping)
        {
            scope = ctx.Canvas.SaveScope();
            var outline = ShapePath(ctx);
            GeoPaths.Append(outline, ClipFeatures, viewport, ctx.Plot);
            ctx.Canvas.ClipPath(outline);
        }

        try
        {
            var paint = ShapePaint(ctx);

            // Everything below the first break is the first class, so the domain is painted with it and the bands
            // above are painted over it in ascending order - each one smaller than the one before.
            paint.SetColor(BandColour(ctx, field, breaks[0], classIndex: 0, opacity)).SetAntiAlias(true);
            ctx.Canvas.Fill(DomainPath(ctx, field, viewport), paint);

            // Every break starts a class, the last one included: what lies above it is a class of its own, and
            // its colour is the ramp's at the top of the field's range.
            for (int i = 0; i < breaks.Count; i++)
            {
                var rings = ContourExtractor.Regions(field, breaks[i], Resolution);
                if (rings.Count == 0) continue;

                var band = ShapePath(ctx);
                foreach (var ring in rings)
                {
                    var first = viewport.Project(ring[0].X, ring[0].Y, ctx.Plot);
                    band.MoveTo(first.X, first.Y);
                    for (int point = 1; point < ring.Count; point++)
                    {
                        var projected = viewport.Project(ring[point].X, ring[point].Y, ctx.Plot);
                        band.LineTo(projected.X, projected.Y);
                    }
                    band.Close();
                }

                double top = i + 1 < breaks.Count ? breaks[i + 1] : (hasRange ? highest : breaks[i]);
                paint.SetColor(BandColour(ctx, field, (breaks[i] + top) / 2.0, classIndex: i + 1, opacity));
                ctx.Canvas.Fill(band, paint);
            }
        }
        finally
        {
            scope?.Dispose();
        }
    }

    /// <summary>The field's rectangle on screen, for the class that covers everything below the first break.</summary>
    private static IPath2D DomainPath(MarkContext ctx, IScalarField field, GeoViewport viewport)
    {
        var corner = viewport.Project(field.Domain.Position.X, field.Domain.Position.Y, ctx.Plot);
        var opposite = viewport.Project(field.Domain.Position.X + field.Domain.Size.X,
                                        field.Domain.Position.Y + field.Domain.Size.Y, ctx.Plot);
        var path = ctx.Canvas.CreatePath();
        path.Rect(MathF.Min(corner.X, opposite.X), MathF.Min(corner.Y, opposite.Y),
                  MathF.Abs(opposite.X - corner.X), MathF.Abs(opposite.Y - corner.Y));
        return path;
    }

    /// <summary>How many classes a field is divided into when a page gives no breaks.</summary>
    private const int DerivedClasses = 6;

    /// <summary>
    /// A band's colour. A <b>categorical</b> colour scale on the chart is what a banded map normally has - one key
    /// per class, which is also what its legend lists - and the band takes the colour of its own key, so the
    /// classes in the picture and the swatches in the legend are the same colours in the same order. Without one
    /// the band reads the continuous scale at the middle of its range, which is a ramp's colour for that band.
    /// </summary>
    private Color BandColour(MarkContext ctx, IScalarField field, double value, int classIndex, float opacity)
    {
        if (ctx.Scales.TryGet(Channel.Color) is ICategoricalColorScale classes
            && classIndex < classes.Domain.Count)
        {
            var painted = classes.MapColor(classes.Domain[classIndex]);
            painted.A *= opacity;
            return painted;
        }

        var colour = ColourOf(ctx, field, value, FallbackColor);
        return colour with { A = colour.A * opacity };
    }

    /// <summary>The breaks in use: the ones a page gave, or five inside the field's own range.</summary>
    private List<double> ResolveBreaks(IScalarField field)
    {
        if (Breaks.Count >= 1) return [.. Breaks];
        if (!TryValueRange(field, Resolution, out double min, out double max) || !(max > min)) return [];

        var derived = new List<double>(DerivedClasses - 1);
        for (int i = 1; i < DerivedClasses; i++) derived.Add(min + ((max - min) * i / DerivedClasses));
        return derived;
    }
}
