namespace GodotNodeExtension.Component.GodotChart.Marks;

using Geo;
using System;
using System.Collections.Generic;
using Godot;
using Canvas;

/// <summary>
/// Draws the lines of geographic geometry: roads, rivers, borders, routes - every
/// <see cref="GeoShapeKind.LineString"/> part of the features handed to the mark.
/// <para>
/// It is the line counterpart of <see cref="GeoAreaMark"/>: with a colour channel bound it is a data layer
/// (each line coloured, and widened by <see cref="Channel.Size"/>, by the row that joins to it); with none it
/// is the geometry layer - outlines only, no legend entry - the road network a bubble or flow layer sits on.
/// The join, the per-row skip and the projection cache are the ones the other geographic marks use.
/// </para>
/// </summary>
public sealed class GeoPathMark : GeoMark
{
    private ProjectionCache<PathLayer> _projection;
    private int _configHash;

    /// <summary>
    /// A geographic mark paints its hover look in the data layer, so a layer cache cannot take it.
    /// </summary>
    public override bool InteractionStateInOverlay => false;

    /// <inheritdoc />
    public override GeoGeometrySource Source => GeoGeometrySource.Feature;

    /// <summary>The lines to draw, in paint order (the last one is on top and is hit-tested first).</summary>
    public IReadOnlyList<GeoFeature> Features { get; set; } = [];

    /// <summary>Field of the data row matched against <see cref="FeatureKey"/>, for the colour and the width.</summary>
    public string RowField { get; set; } = "name";

    /// <summary>Key read from each feature: <c>name</c>, <c>id</c>, or any property its source carries.</summary>
    public string FeatureKey { get; set; } = "name";

    /// <summary>How two keys are compared, or null for an exact comparison.</summary>
    public IEqualityComparer<string>? KeyComparer { get; set; }

    /// <summary>What to do about a row or a feature that finds no partner; a line is drawn either way.</summary>
    public GeoJoinMissing Missing { get; set; } = GeoJoinMissing.Report;

    /// <summary>Width of the thinnest line, in pixels.</summary>
    public float MinWidth { get; set; } = 1.5f;

    /// <summary>Width of the widest line, in pixels (a line whose row carries no size keeps <see cref="MinWidth"/>).</summary>
    public float MaxWidth { get; set; } = 6f;

    /// <summary>Colour of a line whose row carries no colour of its own.</summary>
    public Color LineColor { get; set; } = new(0.55f, 0.62f, 0.72f);

    /// <summary>Extra room around a line, in pixels, within which a pointer counts as on it.</summary>
    public float HitTolerance { get; set; } = 4f;

    /// <inheritdoc />
    public override void Render(MarkContext ctx)
    {
        var layer = Projected(ctx);
        if (layer.Paths.Count == 0) return;

        float animation = ComputeAnimProgress(ctx);
        var paint = ShapePaint(ctx);

        foreach (var path in layer.Paths)
        {
            float opacity = path.Row is { } row
                ? ComputeElementOpacity(ctx, row, path.RowIndex)
                : ctx.Animation.GlobalOpacity;
            opacity = Mathf.Clamp(opacity * animation, 0f, 1f);
            if (opacity <= 0f) continue;

            // Each line starts from a reset path: a stroke does not consume the path, and the next line would
            // be drawn again at this width otherwise.
            var shape = ShapePath(ctx);
            MoveTo(shape, path.Points[0]);
            for (int i = 1; i < path.Points.Count; i++) LineTo(shape, path.Points[i]);

            var colour = path.Colour;
            paint.SetColor(colour with { A = colour.A * opacity })
                 .SetStrokeWidth(path.Width)
                 .SetAntiAlias(true)
                 .SetLineCap(LineCap.Round)
                 .SetLineJoin(LineJoin.Round);
            ctx.Canvas.Stroke(shape, paint);
        }
    }

    /// <inheritdoc />
    public override HitResult? HitTest(MarkContext ctx, Vector2 screenPos)
    {
        var layer = Projected(ctx);
        var probe = new GeoPoint(screenPos.X, screenPos.Y);

        for (int i = layer.Paths.Count - 1; i >= 0; i--)
        {
            var path = layer.Paths[i];
            double reach = (path.Width / 2.0) + HitTolerance;
            for (int s = 1; s < path.Points.Count; s++)
            {
                if (GeoMath.DistanceToSegment(probe, path.Points[s - 1], path.Points[s]) > reach) continue;

                var mid = path.Points[path.Points.Count / 2];
                return new HitResult
                {
                    Hit = true,
                    Row = path.Row,
                    RowIndex = path.RowIndex,
                    ScreenX = (float)mid.X,
                    ScreenY = (float)mid.Y,
                    MarkType = nameof(GeoPathMark),
                };
            }
        }
        return null;
    }

    /// <summary>The projected lines, built once per layout and once per change of the mark's own knobs.</summary>
    private PathLayer Projected(MarkContext ctx)
    {
        int config = HashCode.Combine(
            HashCode.Combine(Features, RowField, FeatureKey, KeyComparer, Missing),
            HashCode.Combine(MinWidth, MaxWidth, LineColor),
            GeoColorSignature.Of(ctx));
        if (config != _configHash)
        {
            _projection = default;
            _configHash = config;
        }
        return GetProjection(ctx, ref _projection, Build);
    }

    private PathLayer Build(MarkContext ctx)
    {
        if (ctx.GeoViewport is not { } viewport || Features.Count == 0)
            return new PathLayer([]);

        var join = new GeoDataJoiner(RowField, FeatureKey, GeoJoinMissing.Silent, KeyComparer)
            .Join(ctx.Data, Features);
        ReportJoin(join);

        var sizeScale = ctx.Scales.TryGet(Channel.Size);
        var paths = new List<Path>(Features.Count);

        for (int index = 0; index < Features.Count; index++)
        {
            var feature = Features[index];
            double projected = 0;
            foreach (var part in feature.Geometry.Parts)
            {
                if (part.Points.Count < 2) continue;   // a point says nothing about a line
                projected++;
            }
            if (projected <= 0) continue;

            var row = index < join.RowOfElement.Count ? join.RowOfElement[index] : null;
            int rowIndex = row is null ? -1 : ctx.Data.IndexOf(row);
            float width = MinWidth;
            if (sizeScale is not null && row is not null && ResolveEncode(ctx, Channel.Size, row) is { } size)
            {
                double t = sizeScale.Map(size);
                if (double.IsFinite(t)) width = MinWidth + ((float)t * (MaxWidth - MinWidth));
            }

            var colour = row is not null ? ResolveFill(ctx, row, rowIndex, LineColor) : LineColor;
            foreach (var part in feature.Geometry.Parts)
            {
                if (part.Points.Count < 2) continue;

                var points = new List<GeoPoint>(part.Points.Count);
                foreach (var point in part.Points)
                {
                    var screen = viewport.Project(point.X, point.Y, ctx.Plot);
                    points.Add(new GeoPoint(screen.X, screen.Y));
                }
                paths.Add(new Path(row, rowIndex, points, Mathf.Max(0.5f, width), colour));
            }
        }

        return new PathLayer(paths);
    }

    /// <summary>
    /// Report a join that left rows or lines behind, once per mark: the geometry is rebuilt on every layout
    /// change (a pan changes it every frame), and a warning repeated per frame is console noise.
    /// </summary>
    private void ReportJoin(GeoJoinResult join)
    {
        if (_joinReported || Missing != GeoJoinMissing.Report) return;
        if (join.MissingElementCount == 0 && join.UnmatchedRows.Count == 0) return;

        _joinReported = true;
        GD.PushWarning(
            $"[GodotChart] {nameof(GeoPathMark)}: {join.UnmatchedRows.Count} row(s) matched no feature and " +
            $"{join.MissingElementCount} of {join.ElementCount} line feature(s) got no row.");
    }

    private bool _joinReported;

    private static void MoveTo(IPath2D path, GeoPoint point) => path.MoveTo((float)point.X, (float)point.Y);

    private static void LineTo(IPath2D path, GeoPoint point) => path.LineTo((float)point.X, (float)point.Y);

    /// <summary>One projected line: its points, its width, its colour and the row behind it.</summary>
    private sealed record Path(DataRow? Row, int RowIndex, IReadOnlyList<GeoPoint> Points, float Width, Color Colour);

    /// <summary>Every projected line of one layout.</summary>
    private sealed record PathLayer(IReadOnlyList<Path> Paths);
}
