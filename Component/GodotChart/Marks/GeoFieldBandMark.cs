namespace GodotNodeExtension.Component.GodotChart;

using System;
using System.Collections.Generic;
using Godot;
using Canvas;

/// <summary>
/// Fills a scalar field in classes: every point takes the colour of the class its value falls in, so the map shows
/// flat classes instead of a continuous ramp - the way a gridded map (rainfall, temperature, pressure) is drawn.
/// <para>
/// The classes are <b>geometry</b>, not a picture of them: each is filled as a path, so it needs no image and no
/// resampling of the field, and the outline the classes are clipped to is a path too. How a class is cut is
/// <see cref="Style"/>: by the field's own grid, one square per reading (the default, which is what a gridded map
/// is), or as the smooth region the class's level line encloses. A cell the field has no value for is left
/// unpainted: "no data" is not a colour.
/// </para>
/// </summary>
public sealed class GeoFieldBandMark : GeoFieldMark
{
    /// <inheritdoc />
    public override GeoGeometrySource Source => GeoGeometrySource.Points;

    /// <summary>Band boundaries, low to high; empty (the default) derives five inside the field's own range.</summary>
    public IReadOnlyList<double> Breaks { get; set; } = [];

    /// <summary>
    /// How the classes are cut. <see cref="GeoBandStyle.Cells"/> (the default) paints the field's own grid, one
    /// square per reading, which is how a gridded map is drawn; <see cref="GeoBandStyle.Regions"/> fills the
    /// smooth region each class's level line encloses.
    /// </summary>
    public GeoBandStyle Style { get; set; } = GeoBandStyle.Cells;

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
        double? top = hasRange ? highest : null;

        // Both ways of cutting the classes are geometry that ends on the same outline, so the clip is taken once,
        // before either of them draws.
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
            if (Style == GeoBandStyle.Cells)
            {
                RenderCells(ctx, field, viewport, breaks, top, opacity);
                return;
            }

            var paint = ShapePaint(ctx);

            // Everything below the first break is the first class, so the domain is painted with it and the bands
            // above are painted over it in ascending order - each one smaller than the one before.
            paint.SetColor(BandColour(ctx, field, BandValue(breaks, 0, top), classIndex: 0, opacity))
                 .SetAntiAlias(true);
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

                paint.SetColor(BandColour(ctx, field, BandValue(breaks, i + 1, top), classIndex: i + 1, opacity));
                ctx.Canvas.Fill(band, paint);
            }
        }
        finally
        {
            scope?.Dispose();
        }
    }

    /// <summary>
    /// The classes as the field's own grid: one square per reading, filled with the colour of the class its value
    /// falls in. It is how a gridded map is drawn - the cells <i>are</i> the samples, so nothing is invented
    /// between them - and it needs no tracing: a class is one path of its own cells, filled once.
    /// </summary>
    /// <param name="ctx">Frame context.</param>
    /// <param name="field">Field to read.</param>
    /// <param name="viewport">Viewport the cells are projected through.</param>
    /// <param name="breaks">Class boundaries, low to high.</param>
    /// <param name="top">Highest value of the field, when it has a range to read one from.</param>
    /// <param name="opacity">Opacity of the layer.</param>
    private void RenderCells(MarkContext ctx, IScalarField field, GeoViewport viewport, List<double> breaks,
                             double? top, float opacity)
    {
        // The cells are the field's own, so the grid is read at the resolution the field itself has: a raster of
        // a model's output is its own columns and rows (one square per spacing, the data's own), and a field of
        // stations - which has no cells - falls back to the mark's sampling grid, the one its contours are read on.
        var grid = field as IGridScalarField;
        int columns = Math.Max(2, grid?.Columns ?? Resolution);
        int rows = Math.Max(2, grid?.Rows ?? Resolution);
        double stepX = field.Domain.Size.X / (columns - 1);
        double stepY = field.Domain.Size.Y / (rows - 1);
        double left = field.Domain.Position.X;
        double bottom = field.Domain.Position.Y;

        // One path per class, so a class is a single fill however many cells it covers. A cell the field has no
        // value for stays out of all of them: "no data" is not a colour.
        var paths = new IPath2D[breaks.Count + 1];
        for (int i = 0; i < paths.Length; i++) paths[i] = ctx.Canvas.CreatePath();

        try
        {
            // Row by row, the cells of one class in that row merged into a run: a class is then one rectangle per
            // run rather than one per cell - a few hundred of them a frame for a raster of a model's output,
            // instead of one per reading - and a merged run has no internal edge left to seam.
            for (int row = 0; row < rows - 1; row++)
            {
                double y0 = bottom + (row * stepY);
                double y1 = y0 + stepY;
                int runClass = -1;
                int runStart = 0;
                for (int column = 0; column < columns - 1; column++)
                {
                    double x = left + ((column + 0.5) * stepX);
                    double y = bottom + ((row + 0.5) * stepY);
                    int cellClass = field.TrySample(x, y, out double value) && double.IsFinite(value)
                        ? ClassOf(breaks, value)
                        : -1;

                    if (cellClass == runClass) continue;
                    if (runClass >= 0)
                        AddRun(ctx, viewport, paths[runClass], left + (runStart * stepX), y0,
                               left + (column * stepX), y1);
                    runClass = cellClass;
                    runStart = column;
                }

                if (runClass >= 0)
                    AddRun(ctx, viewport, paths[runClass], left + (runStart * stepX), y0,
                           left + ((columns - 1) * stepX), y1);
            }

            var paint = ShapePaint(ctx);
            for (int classIndex = 0; classIndex < paths.Length; classIndex++)
            {
                // The cells of a class are flat, and two cells meet on a grid line: anti-aliasing a fill against
                // the one beside it is what would put a blend on a boundary the data says is a step.
                paint.SetColor(BandColour(ctx, field, BandValue(breaks, classIndex, top), classIndex, opacity))
                     .SetAntiAlias(false);
                ctx.Canvas.Fill(paths[classIndex], paint);
            }
        }
        finally
        {
            foreach (var path in paths) path.Dispose();
        }
    }

    /// <summary>Add one run of cells - a rectangle in the field's own space - to the class's path.</summary>
    /// <param name="ctx">Frame context, for the plot the run is projected onto.</param>
    /// <param name="viewport">Viewport the run is projected through.</param>
    /// <param name="path">Path of the run's class.</param>
    /// <param name="x0">Left edge in frame coordinates.</param>
    /// <param name="y0">Bottom edge in frame coordinates.</param>
    /// <param name="x1">Right edge in frame coordinates.</param>
    /// <param name="y1">Top edge in frame coordinates.</param>
    private static void AddRun(MarkContext ctx, GeoViewport viewport, IPath2D path,
                               double x0, double y0, double x1, double y1)
    {
        var min = viewport.Project(x0, y0, ctx.Plot);
        var max = viewport.Project(x1, y1, ctx.Plot);
        path.Rect(MathF.Min(min.X, max.X), MathF.Min(min.Y, max.Y),
                  MathF.Abs(max.X - min.X), MathF.Abs(max.Y - min.Y));
    }

    /// <summary>
    /// The class a value falls in: 0 for everything below the first break, and the index of the break above it
    /// otherwise. There is one class more than there are breaks, which is one class per band plus the one below
    /// the lowest break.
    /// </summary>
    /// <param name="breaks">Class boundaries, low to high.</param>
    /// <param name="value">Value to place.</param>
    /// <returns>Index of the class, from 0 to <c>breaks.Count</c>.</returns>
    private static int ClassOf(List<double> breaks, double value)
    {
        if (value < breaks[0]) return 0;
        for (int i = 1; i < breaks.Count; i++)
            if (value < breaks[i]) return i;
        return breaks.Count;
    }

    /// <summary>
    /// The value a class stands for - the middle of its range - which is what a scale that only reads numbers
    /// paints a class with. The top class has no break above it, so its range ends at the field's own highest
    /// value (<paramref name="top"/>); without one it is the last break itself.
    /// </summary>
    /// <param name="breaks">Class boundaries, low to high.</param>
    /// <param name="classIndex">Index of the class, from 0 to <c>breaks.Count</c>.</param>
    /// <param name="top">Highest value in the field, or null when it has none.</param>
    /// <returns>Value to read a colour scale at.</returns>
    private static double BandValue(List<double> breaks, int classIndex, double? top)
    {
        double low = classIndex == 0 ? breaks[0] : breaks[classIndex - 1];
        double high = classIndex == breaks.Count ? top ?? breaks[^1] : breaks[classIndex];
        return (low + high) / 2.0;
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

/// <summary>
/// How a banded field's classes are cut.
/// </summary>
public enum GeoBandStyle
{
    /// <summary>
    /// The field's own grid, one square per reading - the cells <i>are</i> the samples - or, for a field that is
    /// not itself a grid, the mark's sampling grid. How a gridded map is drawn.
    /// </summary>
    Cells,

    /// <summary>
    /// The smooth region each class's level line encloses: the traced isoband, whose edge is the level line
    /// itself rather than the grid it was read on.
    /// </summary>
    Regions,
}
