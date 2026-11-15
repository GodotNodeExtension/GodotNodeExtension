namespace GodotNodeExtension.Component.GodotChart.Marks;

using Geo;
using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Aggregates points into a hexagonal grid and shades each cell by what fell into it - the answer to "too many
/// overlapping dots": the map shows density instead of a cloud.
/// <para>
/// The grid is built in the normalized world the frame projects into, so the hexagons are regular on screen
/// whatever the frame does with latitude - the cells are a binning of the <i>picture</i>, not of the earth, and
/// each cell's value is aggregated from the rows inside it (<see cref="Aggregate"/>). The position comes from
/// the position channels (<see cref="Channel.X"/> longitude, <see cref="Channel.Y"/> latitude), the magnitude
/// from <see cref="Channel.Size"/>, and the colour from <see cref="Channel.Color"/> read with the cell's
/// aggregated value.
/// </para>
/// </summary>
public sealed class GeoHexbinMark : GeoMark
{
    private ProjectionCache<HexLayer> _projection;
    private int _configHash;

    /// <summary>Sqrt(3), the spacing a pointy-top hexagon grid needs: both the binning and the cell centre use it.</summary>
    private const double Sqrt3 = 1.7320508075688772;

    /// <summary>The mark's hover look stays in the data layer, so a layer cache cannot take it.</summary>
    public override bool InteractionStateInOverlay => false;

    /// <inheritdoc />
    public override GeoGeometrySource Source => GeoGeometrySource.Points;

    /// <summary>
    /// Cell radius, as a fraction of the world's width (0.02 bins a grid about 29 hexagons wide and 33 deep over
    /// the whole world), or 0 (the default) to size the cells from what is on screen. A world map and a map of one
    /// country want very different cells, and the same fraction means one thing at world scale and another zoomed
    /// in: at 0 the grid is a twenty-fourth of the width the plot shows, so the cells are cells of whatever is
    /// being looked at.
    /// </summary>
    public float Radius { get; set; }

    /// <summary>How the rows inside a cell are turned into one value.</summary>
    public GeoHexbinAggregate Aggregate { get; set; } = GeoHexbinAggregate.Count;

    /// <summary>Ring drawn around each cell; 0 draws none.</summary>
    public float StrokeWidth { get; set; } = 1f;

    /// <summary>Colour of a cell the colour scale cannot map or the mark has no scale for.</summary>
    public Color FallbackColor { get; set; } = new(0.35f, 0.55f, 0.85f, 0.75f);

    /// <inheritdoc />
    public override void Render(MarkContext ctx)
    {
        var layer = Projected(ctx);
        if (layer.Cells.Count == 0) return;

        float animation = ComputeAnimProgress(ctx);
        var paint = ShapePaint(ctx);

        foreach (var cell in layer.Cells)
        {
            float opacity = Mathf.Clamp(cell.Opacity * animation, 0f, 1f);
            if (opacity <= 0f) continue;

            var shape = ShapePath(ctx);
            var points = Hexagon(cell.Centre, cell.Radius);
            shape.MoveTo(points[0].X, points[0].Y);
            for (int i = 1; i < points.Length; i++) shape.LineTo(points[i].X, points[i].Y);
            shape.Close();

            paint.SetColor(cell.Fill).SetAntiAlias(true).SetOpacity(opacity);
            ctx.Canvas.Fill(shape, paint);

            if (StrokeWidth <= 0f) continue;
            var ring = BrightenColor(cell.Fill, -0.25f);
            paint.SetColor(ring with { A = ring.A * opacity })
                 .SetStrokeWidth(StrokeWidth)
                 .SetAntiAlias(true);
            ctx.Canvas.Stroke(shape, paint);
        }
    }

    /// <inheritdoc />
    public override HitResult? HitTest(MarkContext ctx, Vector2 screenPos)
    {
        var layer = Projected(ctx);

        for (int i = layer.Cells.Count - 1; i >= 0; i--)
        {
            var cell = layer.Cells[i];
            float dx = screenPos.X - cell.Centre.X;
            float dy = screenPos.Y - cell.Centre.Y;
            // A hexagon is not a circle, but the difference is a sliver at the corners; a hit test may be kind.
            if ((dx * dx) + (dy * dy) > cell.Radius * cell.Radius) continue;

            return new HitResult
            {
                Hit = true,
                RowIndex = -1,
                ScreenX = cell.Centre.X,
                ScreenY = cell.Centre.Y,
                Label = $"{cell.Value:G6} ({cell.Count} row(s))",
                ElementColor = cell.Fill,
                MarkType = nameof(GeoHexbinMark),
            };
        }
        return null;
    }

    /// <summary>The projected cells, built once per layout and once per change of the mark's own knobs.</summary>
    private HexLayer Projected(MarkContext ctx)
    {
        int config = HashCode.Combine(
            HashCode.Combine(Radius, Aggregate, StrokeWidth, FallbackColor),
            HashCode.Combine(ctx.Scales.TryGet(Channel.Color)?.GetHashCode() ?? 0, ctx.Data.Count));
        if (config != _configHash)
        {
            _projection = default;
            _configHash = config;
        }
        return GetProjection(ctx, ref _projection, Build);
    }

    private HexLayer Build(MarkContext ctx)
    {
        if (ctx.GeoViewport is not { } viewport || ctx.Data.Count == 0) return new HexLayer([]);

        double radius = Radius > 0f ? Radius : AutoRadius(viewport, ctx.Plot);
        if (!(radius > 0)) return new HexLayer([]);

        // The frame's aspect goes into the lattice with it: the two axes have to be on one scale, or rows spaced
        // for a world as tall as it is wide pile up on each other (see HexOf).
        double aspect = viewport.Frame.Aspect;

        // Bin in the normalized world: the hexagons come out regular on screen, which is what makes a hexbin
        // readable (binning in degrees would stretch them with latitude).
        var bins = new Dictionary<(int Q, int R), Bin>();
        var scale = ctx.Scales.TryGet(Channel.Size);

        foreach (var row in ctx.Data)
        {
            object? rawX = ResolveEncode(ctx, Channel.X, row);
            object? rawY = ResolveEncode(ctx, YChannel, row);
            if (rawX is null || rawY is null) continue;
            double x = ToDouble(rawX, "longitude");
            double y = ToDouble(rawY, "latitude");
            if (!double.IsFinite(x) || !double.IsFinite(y)) continue;

            var (u, v) = viewport.Frame.Normalize(x, y);
            var (q, r) = HexOf(u, v, radius, aspect);

            if (!bins.TryGetValue((q, r), out var bin)) bin = new Bin(0.0, 0);
            double value = 1.0;
            if (Aggregate != GeoHexbinAggregate.Count && scale is not null
                && ResolveEncode(ctx, Channel.Size, row) is { } size)
            {
                double scaled = scale.Map(size);
                value = double.IsFinite(scaled) ? scaled : 0.0;
            }
            bins[(q, r)] = new Bin(bin.Sum + value, bin.Count + 1);
        }

        // The colour: a sequential scale the chart was given is used as it is. A categorical palette (or no
        // scale at all) cannot say anything about a count - the values a bin holds are not the rows' categories -
        // so the cells are coloured by the ramp their own aggregated values make, and the fallback colour is
        // what a mark with a single value shows.
        var colourScale = ctx.Scales.TryGet(Channel.Color) as IColorScale;
        bool mapped = colourScale is not null && colourScale is not ICategoricalColorScale;

        var cells = new List<Cell>(bins.Count);
        foreach (var ((q, r), bin) in bins)
        {
            var (u, v) = CentreOf(q, r, radius, aspect);
            var (x, y) = viewport.Frame.Denormalize(u, v);
            var centre = viewport.Project(x, y, ctx.Plot);
            double value = Aggregate switch
            {
                GeoHexbinAggregate.Sum => bin.Sum,
                GeoHexbinAggregate.Mean => bin.Count > 0 ? bin.Sum / bin.Count : 0.0,
                _ => bin.Count,
            };
            cells.Add(new Cell(centre, (float)(radius * viewport.WorldWidthPixels), value, bin.Count, FallbackColor));
        }

        var ramp = mapped ? null : RampOver(cells);
        if (ramp is not null || mapped)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                double value = cells[i].Value;
                if (!double.IsFinite(value)) continue;
                Color fill = mapped ? colourScale!.MapColor(value) : ramp!.MapColor(value);
                cells[i] = cells[i] with { Fill = fill };
            }
        }
        return new HexLayer(cells);
    }

    /// <summary>
    /// The radius a mark that does not name one gets: a twenty-fourth of the width the plot shows, so the grid is
    /// always a readable number of cells across whatever the map is zoomed to.
    /// </summary>
    private static double AutoRadius(GeoViewport viewport, in PlotArea plot)
    {
        var visible = viewport.VisibleBounds(plot);
        var (left, _) = viewport.Frame.Normalize(visible.MinX, visible.MinY);
        var (right, _) = viewport.Frame.Normalize(visible.MaxX, visible.MaxY);
        double span = Math.Abs(right - left);
        return span > 0 ? span / 24.0 : 0.0;
    }

    /// <summary>The ramp the aggregated values make, or null when they are all the same (one colour, one cell).</summary>
    private static SequentialColorScale? RampOver(IReadOnlyList<Cell> cells)
    {
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        foreach (var cell in cells)
        {
            if (!double.IsFinite(cell.Value)) continue;
            min = Math.Min(min, cell.Value);
            max = Math.Max(max, cell.Value);
        }
        return max > min ? new SequentialColorScale(min, max) : null;
    }

    /// <summary>
    /// The hexagon a normalized point falls in, as axial coordinates. The grid is <b>pointy-topped</b> - cells
    /// with a corner up and flat sides facing their neighbours - and its two axes are on one scale: a normalized
    /// vertical position is divided by <paramref name="aspect"/> first, because the world is that much wider than
    /// it is tall, so a step in v covers fewer pixels than the same step in u. Without that the rows are spaced
    /// for a square world and the cells overlap their neighbours. The point is then turned into cube coordinates,
    /// rounded to the nearest hexagon and turned back.
    /// </summary>
    /// <param name="u">Normalized horizontal position in the frame.</param>
    /// <param name="v">Normalized vertical position in the frame.</param>
    /// <param name="radius">Cell radius, in units of the frame's width.</param>
    /// <param name="aspect">Width of the frame against its height (see <see cref="IGeoFrame.Aspect"/>).</param>
    /// <returns>Axial coordinates of the cell the point is in.</returns>
    internal static (int Q, int R) HexOf(double u, double v, double radius, double aspect)
    {
        double height = aspect > 0 && double.IsFinite(aspect) ? aspect : 1.0;
        double t = v / height;
        double q = (((Sqrt3 / 3.0) * u) - (t / 3.0)) / radius;
        double r = ((2.0 / 3.0) * t) / radius;
        return Round(q, r);
    }

    /// <summary>
    /// The centre of a hexagon, in the normalized world - the inverse of <see cref="HexOf"/>, with the vertical
    /// position put back on the frame's own scale.
    /// </summary>
    /// <param name="q">Axial horizontal coordinate.</param>
    /// <param name="r">Axial vertical coordinate.</param>
    /// <param name="radius">Cell radius, in units of the frame's width.</param>
    /// <param name="aspect">Width of the frame against its height (see <see cref="IGeoFrame.Aspect"/>).</param>
    /// <returns>Normalized position of the cell's centre.</returns>
    internal static (double U, double V) CentreOf(int q, int r, double radius, double aspect)
    {
        double height = aspect > 0 && double.IsFinite(aspect) ? aspect : 1.0;
        double t = (1.5 * r) * radius;
        return ((Sqrt3 * (q + (r / 2.0))) * radius, t * height);
    }

    /// <summary>Round a cube coordinate to the nearest hexagon (the classic hex rounding).</summary>
    private static (int Q, int R) Round(double q, double r)
    {
        double s = -q - r;
        int rq = (int)Math.Round(q);
        int rr = (int)Math.Round(r);
        int rs = (int)Math.Round(s);

        double dq = Math.Abs(rq - q);
        double dr = Math.Abs(rr - r);
        double ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds) rq = -rr - rs;
        else if (dr > ds) rr = -rq - rs;
        return (rq, rr);
    }

    /// <summary>
    /// The six corners of a <b>pointy-topped</b> hexagon around a screen centre: a corner up, flat sides facing
    /// the six neighbours the lattice puts around it. A flat-topped polygon on a pointy-topped lattice overlaps
    /// its neighbours at the corners (the cells are wider than the spacing and shorter than the row pitch), which
    /// is why the orientation and the lattice have to agree.
    /// </summary>
    /// <param name="centre">Screen position of the cell's centre.</param>
    /// <param name="radius">Screen radius of the cell.</param>
    /// <returns>The six corners, in path order.</returns>
    internal static Vector2[] Hexagon(Vector2 centre, float radius)
    {
        var points = new Vector2[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = (Mathf.Pi / 3f * i) - (Mathf.Pi / 6f);
            points[i] = new Vector2(centre.X + (radius * Mathf.Cos(angle)),
                                    centre.Y + (radius * Mathf.Sin(angle)));
        }
        return points;
    }

    /// <summary>What fell into one cell.</summary>
    private readonly record struct Bin(double Sum, int Count);

    /// <summary>One drawn cell: where it is, how big, and what it shows.</summary>
    private sealed record Cell(Vector2 Centre, float Radius, double Value, int Count, Color Fill)
    {
        /// <summary>Opacity the cell is painted with; kept on the cell so the frame can fade it in.</summary>
        public float Opacity { get; init; } = 1f;
    }

    /// <summary>Every projected cell of one layout.</summary>
    private sealed record HexLayer(IReadOnlyList<Cell> Cells);
}

/// <summary>How a <see cref="GeoHexbinMark"/> turns the rows inside a cell into one value.</summary>
public enum GeoHexbinAggregate
{
    /// <summary>How many rows fell in: the plain density map (the default).</summary>
    Count,

    /// <summary>The sum of the size channel of those rows.</summary>
    Sum,

    /// <summary>The mean of the size channel of those rows.</summary>
    Mean,
}
