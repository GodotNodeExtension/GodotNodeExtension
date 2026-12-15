namespace GodotNodeExtension.Component.GodotChart.Marks;

using Geo;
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
    /// <para>
    /// The clip is a path clip and needs a backend that supports one
    /// (<see cref="CanvasCapabilities.SupportsPathClipping"/>). A backend without that cannot apply the geometry:
    /// the clip is ignored, the bands then cover the whole field domain, and the mark says so once with a warning.
    /// </para>
    /// </summary>
    public IReadOnlyList<GeoFeature> ClipFeatures { get; set; } = [];

    /// <summary>Colour of a band no scale can colour.</summary>
    public Color FallbackColor { get; set; } = new(0.35f, 0.55f, 0.85f);

    /// <summary>Opacity of the whole layer, on top of what the colours carry.</summary>
    public float Opacity { get; set; } = 1f;

    private bool _clipReported;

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
        bool hasRange = TryValueRange(field, Resolution, out double lowest, out double highest);
        double? low = hasRange ? lowest : null;
        double? top = hasRange ? highest : null;

        IDisposable? scope = null;
        if (ClipFeatures.Count > 0)
        {
            if (ctx.Canvas.Capabilities.SupportsPathClipping)
            {
                scope = ctx.Canvas.SaveScope();
                var outline = ShapePath(ctx);
                GeoPaths.Append(outline, ClipFeatures, viewport, ctx.Plot);
                ctx.Canvas.ClipPath(outline);
            }
            else
            {
                ReportClipUnsupported();
            }
        }

        try
        {
            var paint = ShapePaint(ctx);

            // Everything below the first break is the first class, so the domain is painted with it and the bands
            // above are painted over it in ascending order - each one smaller than the one before.
            paint.SetColor(BandColour(ctx, field, BandValue(breaks, 0, low, top), opacity)).SetAntiAlias(true);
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

                paint.SetColor(BandColour(ctx, field, BandValue(breaks, i + 1, low, top), opacity));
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
    /// The value a class stands for - the middle of its range - which is what a scale that reads numbers paints a
    /// class with. The lowest class runs down to the field's lowest value and the highest up to its highest, so
    /// the value read here lands <i>inside</i> the class. On a continuous ramp that is a nuance; on a classed scale
    /// it is the difference between a band painted with its own class and one painted with its neighbour's - the
    /// class scale names the boundaries, and a value sitting on a boundary belongs to the class above it.
    /// </summary>
    /// <param name="breaks">Class boundaries, low to high.</param>
    /// <param name="classIndex">Index of the class; 0 is everything below the first break.</param>
    /// <param name="lowest">Lowest value in the field, or null when it has no range to read one from.</param>
    /// <param name="highest">Highest value in the field, or null when it has no range to read one from.</param>
    /// <returns>Value to read the colour scale at.</returns>
    private static double BandValue(List<double> breaks, int classIndex, double? lowest, double? highest)
    {
        double low = classIndex == 0 ? lowest ?? breaks[0] : breaks[classIndex - 1];
        double high = classIndex == breaks.Count ? highest ?? breaks[^1] : breaks[classIndex];
        return (low + high) / 2.0;
    }

    /// <summary>A band's colour: the scale read at the middle of the band, so a class is one flat colour.</summary>
    private Color BandColour(MarkContext ctx, IScalarField field, double value, float opacity)
    {
        var colour = ColourOf(ctx, field, value, FallbackColor);
        return colour with { A = colour.A * opacity };
    }

    /// <summary>
    /// Say once that the canvas cannot apply <see cref="ClipFeatures"/>, instead of silently painting the bands
    /// over the whole field domain and leaving the page to wonder why the map has no sea.
    /// </summary>
    private void ReportClipUnsupported()
    {
        if (_clipReported) return;
        _clipReported = true;
        GD.PushWarning(
            $"[GodotChart] {nameof(GeoFieldBandMark)}: the canvas backend does not support path clipping, so " +
            "ClipFeatures is ignored and the bands cover the whole field domain.");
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
