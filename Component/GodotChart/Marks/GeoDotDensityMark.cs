namespace GodotNodeExtension.Component.GodotChart.Marks;

using Geo;
using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Reads a value per region as a <b>dot-density</b> map: every region gets one dot per <see cref="Unit"/> of its
/// value, placed inside it, so the picture shows both how much a region holds and where that amount sits within it.
/// <para>
/// It is the third reading of the same table the area mark shades: a filled region says what one number is, a dot
/// map says how many there are - ten times the value is ten times the dots, and the eye reads the density rather
/// than a colour key. The geometry is the same <see cref="GeoFeature"/> list, joined to the rows exactly the same
/// way (<see cref="RowField"/> against <see cref="FeatureKey"/>), and the dots are placed in the <b>frame</b> - the
/// map's own coordinates - so a pan or a zoom moves them with the map instead of rolling them again, and the same
/// table with the same <see cref="Seed"/> always draws the same dots.
/// </para>
/// <para>
/// A dot-density map is read by density, so the dots are one colour (<see cref="DotColor"/>); a region's own look
/// comes from a <see cref="GeoAreaMark"/> drawn under it with <c>Shade = false</c>, which is the base map every
/// other section of a map page uses.
/// </para>
/// </summary>
public sealed class GeoDotDensityMark : GeoMark
{
    private ProjectionCache<DotLayer> _projection;
    private int _configHash;
    private bool _joinReported;
    private bool _unitReported;
    private bool _capReported;

    /// <summary>Attempts one dot gets to land inside its part before the fallback takes over.</summary>
    private const int Attempts = 96;

    /// <summary>
    /// The regions to draw, in paint order. Empty until the caller hands some over - nothing is read from the
    /// scene, because a map is data.
    /// </summary>
    public IReadOnlyList<GeoFeature> Features { get; set; } = [];

    /// <summary>
    /// Field of the data row that holds the join key, matched against <see cref="FeatureKey"/> of each feature.
    /// The default pairs a table's <c>name</c> column with the feature's name (which falls back to its identifier).
    /// </summary>
    public string RowField { get; set; } = "name";

    /// <summary>
    /// Key read from each feature: <c>name</c> (its fallback is the identifier), <c>id</c>, or the name of any
    /// property the source carries.
    /// </summary>
    public string FeatureKey { get; set; } = "name";

    /// <summary>
    /// How two keys are compared, or null for an exact comparison. <see cref="GeoDataJoiner.LooseKeys"/> ignores
    /// case and surrounding whitespace, which is what a table out of a spreadsheet needs.
    /// </summary>
    public IEqualityComparer<string>? KeyComparer { get; set; }

    /// <summary>What a region whose row is missing is reported as; it gets no dots either way.</summary>
    public GeoJoinMissing Missing { get; set; } = GeoJoinMissing.Report;

    /// <summary>
    /// Value one dot stands for: a region's dots are <c>round(value / Unit)</c>. The default of 1 makes a dot one
    /// row's worth, which is right for small counts and far too many dots for a population map - a page says what
    /// its dots mean. Zero or a negative number draws nothing and says so once.
    /// </summary>
    public double Unit { get; set; } = 1.0;

    /// <summary>
    /// Radius of a dot in <b>pixels</b>: a dot is a symbol, so it stays the same size while the map zooms - which
    /// is what keeps the density the thing a reader reads.
    /// </summary>
    public float DotRadius { get; set; } = 2.5f;

    /// <summary>
    /// Colour of every dot. A dot-density map is read by the density of the dots, not by their colour; a shaded
    /// region under it is where per-region colour belongs.
    /// </summary>
    public Color DotColor { get; set; } = new(0.30f, 0.52f, 0.90f, 0.85f);

    /// <summary>
    /// Seeds the placement: the same table with the same seed draws the same dots, and another seed draws another
    /// (but equally valid) arrangement. It is what makes a dot map reproducible - in a screenshot, in a test.
    /// </summary>
    public int Seed { get; set; }

    /// <summary>
    /// Ceiling on the dots drawn across the whole map; the default is 20,000. A page whose <see cref="Unit"/> is
    /// too small for its numbers is stopped here - with one warning, not a frozen chart - instead of asking the
    /// canvas for a million circles.
    /// </summary>
    public int MaxDots { get; set; } = 20_000;

    /// <inheritdoc />
    public override GeoGeometrySource Source => GeoGeometrySource.Feature;

    /// <inheritdoc />
    public override void Render(MarkContext ctx)
    {
        var layer = Projected(ctx);
        if (layer.Regions.Count == 0) return;
        if (ctx.GeoViewport is not { } viewport) return;

        float animation = ComputeAnimProgress(ctx);
        var paint = ShapePaint(ctx);

        foreach (var region in layer.Regions)
        {
            if (region.Dots.Count == 0) continue;
            float opacity = region.Row is { } row
                ? ComputeElementOpacity(ctx, row, region.RowIndex)
                : ctx.Animation.GlobalOpacity;
            opacity = Mathf.Clamp(opacity * animation, 0f, 1f);
            if (opacity <= 0f) continue;

            // One path per region and one fill for all of its dots: a region holds hundreds of them, and every
            // circle would otherwise be its own draw call.
            var path = ShapePath(ctx);
            foreach (var dot in region.Dots)
            {
                var centre = viewport.Project(dot.X, dot.Y, ctx.Plot);
                path.Circle(centre.X, centre.Y, DotRadius);
            }
            paint.SetColor(DotColor with { A = DotColor.A * opacity }).SetAntiAlias(true);
            ctx.Canvas.Fill(path, paint);
        }
    }

    /// <inheritdoc />
    public override HitResult? HitTest(MarkContext ctx, Vector2 screenPos)
    {
        var layer = Projected(ctx);
        var probe = new GeoPoint(screenPos.X, screenPos.Y);

        // Back to front: the region painted last is the one the pointer is over.
        for (int i = layer.Regions.Count - 1; i >= 0; i--)
        {
            var region = layer.Regions[i];
            if (!Contains(region, probe)) continue;

            return new HitResult
            {
                Hit = true,
                Row = region.Row,
                RowIndex = region.RowIndex,
                ScreenX = (float)region.Anchor.X,
                ScreenY = (float)region.Anchor.Y,
                Label = region.Label,
                MarkType = nameof(GeoDotDensityMark),
            };
        }
        return null;
    }

    /// <summary>
    /// The dots and hit-test rings of every region, built once per layout - and once more when a property that
    /// changes the dots changes, which the layout key alone cannot see.
    /// </summary>
    private DotLayer Projected(MarkContext ctx)
    {
        int config = HashCode.Combine(
            HashCode.Combine(Features, RowField, FeatureKey, KeyComparer),
            HashCode.Combine(Missing, Unit, Seed, MaxDots));
        if (config != _configHash)
        {
            _projection = default;
            _configHash = config;
            _joinReported = false;
            _unitReported = false;
            _capReported = false;
        }
        return GetProjection(ctx, ref _projection, Build);
    }

    private DotLayer Build(MarkContext ctx)
    {
        if (ctx.GeoViewport is not { } viewport || Features.Count == 0) return new DotLayer([]);
        if (!(Unit > 0) || !double.IsFinite(Unit))
        {
            ReportUnit();
            return new DotLayer([]);
        }

        var join = new GeoDataJoiner(RowField, FeatureKey, GeoJoinMissing.Silent, KeyComparer)
            .Join(ctx.Data, Features);
        ReportJoin(join);

        // Where each joined row sits in the table: what a hit result reports as RowIndex, and what the
        // interaction state is read from.
        var positions = new Dictionary<DataRow, int>(ctx.Data.Count);
        for (int i = 0; i < ctx.Data.Count; i++) positions.TryAdd(ctx.Data[i], i);

        var regions = new List<Region>(Features.Count);
        int drawn = 0;
        bool capped = false;
        for (int index = 0; index < Features.Count; index++)
        {
            var geometry = Features[index].Geometry;
            if (geometry.IsEmpty) continue;

            var parts = PartsOf(geometry);
            if (parts.Count == 0) continue;

            var row = index < join.RowOfElement.Count ? join.RowOfElement[index] : null;
            int rowIndex = row is not null && positions.TryGetValue(row, out int at) ? at : -1;
            double value = row is null ? 0.0 : ValueOf(ctx, row);
            int wanted = DotsFor(value);
            int take = Math.Clamp(wanted, 0, Math.Max(0, MaxDots - drawn));
            if (take < wanted) capped = true;

            // HashCode.Combine is process-randomised in .NET, which made the same seed draw different dots
            // in different runs. Use a fixed integer mix so a saved Seed is reproducible across processes.
            var random = new Random(unchecked((Seed * 397) ^ index));
            var dots = new List<GeoPoint>(take);
            for (int dot = 0; dot < take; dot++) dots.Add(Place(parts, random));
            drawn += take;

            var hits = new List<HitPart>(parts.Count);
            foreach (var part in parts)
            {
                var outer = GeoPaths.ProjectRing(part.Outer, viewport, ctx.Plot);
                var holes = new List<GeoRing>(part.Holes.Count);
                foreach (var hole in part.Holes)
                    holes.Add(GeoPaths.ProjectRing(hole, viewport, ctx.Plot));
                hits.Add(new HitPart(outer, holes));
            }
            regions.Add(new Region(row, rowIndex, dots, hits, CentreOf(hits[0].Outer),
                                   LabelOf(Features[index], value, take)));
        }

        if (capped) ReportCap();
        return new DotLayer(regions);
    }

    /// <summary>The dots a value stands for: one per <see cref="Unit"/>, rounded to the nearest whole dot.</summary>
    private int DotsFor(double value)
    {
        if (!double.IsFinite(value) || !(value > 0)) return 0;
        double dots = value / Unit;
        return dots >= MaxDots ? MaxDots : (int)Math.Round(dots, MidpointRounding.AwayFromZero);
    }

    /// <summary>The value a region holds, read from the size channel like every other magnitude in the library.</summary>
    private double ValueOf(MarkContext ctx, DataRow row)
        => ResolveEncode(ctx, Channel.Size, row) is { } raw ? ToDouble(raw, "value") : 0.0;

    /// <summary>
    /// A feature's areas, one per outer ring with its holes: what a dot has to fall inside. A ring list that starts
    /// with a hole (which a malformed source can produce) is skipped rather than guessed at.
    /// </summary>
    private static List<Part> PartsOf(GeoGeometry geometry)
    {
        var parts = new List<Part>(geometry.Parts.Count);
        foreach (var ring in geometry.Parts)
        {
            if (ring.Points.Count < 3) continue;
            if (ring.IsHole)
            {
                if (parts.Count > 0) parts[^1].Holes.Add(ring);
                continue;
            }
            double area = Math.Abs(SignedArea(ring.Points));
            if (area > 0) parts.Add(new Part(ring, area, BoundsOf(ring.Points)));
        }
        return parts;
    }

    /// <summary>One dot, placed inside the feature: a part chosen by its area, then a point inside that part.</summary>
    private static GeoPoint Place(List<Part> parts, Random random)
    {
        double total = 0;
        foreach (var part in parts) total += part.Area;

        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            var part = Pick(parts, total, random);
            var bounds = part.Bounds;
            var point = new GeoPoint(bounds.MinX + (random.NextDouble() * bounds.Width),
                                     bounds.MinY + (random.NextDouble() * bounds.Height));
            if (Inside(part, point)) return point;
        }

        // Random sampling cannot reach into a sliver (a long river boundary, a fjord): take the largest part's box
        // centre when that is inside, and its first vertex otherwise - a dot on the polygon is better than none.
        foreach (var part in parts)
        {
            var bounds = part.Bounds;
            var centre = new GeoPoint((bounds.MinX + bounds.MaxX) / 2.0, (bounds.MinY + bounds.MaxY) / 2.0);
            if (Inside(part, centre)) return centre;
        }
        return parts[0].Outer.Points[0];
    }

    /// <summary>Pick a part with probability proportional to its area: islands get their share of the dots.</summary>
    private static Part Pick(List<Part> parts, double total, Random random)
    {
        if (parts.Count == 1 || !(total > 0)) return parts[0];
        double roll = random.NextDouble() * total;
        foreach (var part in parts)
        {
            roll -= part.Area;
            if (roll <= 0) return part;
        }
        return parts[^1];
    }

    /// <summary>Whether a point is inside a part: inside its outer ring and outside every hole.</summary>
    private static bool Inside(Part part, GeoPoint point)
    {
        if (!GeoMath.PointInPolygon(point, part.Outer.Points)) return false;
        foreach (var hole in part.Holes)
        {
            if (GeoMath.PointInPolygon(point, hole.Points)) return false;
        }
        return true;
    }

    /// <summary>Signed shoelace area: its magnitude is what the dots are weighted and bounded by.</summary>
    private static double SignedArea(IReadOnlyList<GeoPoint> ring)
    {
        double sum = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            sum += (a.X * b.Y) - (b.X * a.Y);
        }
        return sum / 2.0;
    }

    /// <summary>The box a ring covers, for the rectangle a dot is sampled from.</summary>
    private static GeoBounds BoundsOf(IReadOnlyList<GeoPoint> ring)
    {
        double minX = ring[0].X, maxX = minX, minY = ring[0].Y, maxY = minY;
        foreach (var point in ring)
        {
            minX = Math.Min(minX, point.X);
            maxX = Math.Max(maxX, point.X);
            minY = Math.Min(minY, point.Y);
            maxY = Math.Max(maxY, point.Y);
        }
        return GeoBounds.FromCorners(minX, minY, maxX, maxY);
    }

    /// <summary>Whether a screen point is inside one of a region's parts: in its outer ring and outside its holes.</summary>
    private static bool Contains(Region region, GeoPoint point)
    {
        foreach (var part in region.Parts)
        {
            if (!GeoMath.PointInPolygon(point, part.Outer.Points)) continue;

            bool inHole = false;
            foreach (var hole in part.Holes)
            {
                if (!GeoMath.PointInPolygon(point, hole.Points)) continue;
                inHole = true;
                break;
            }
            if (!inHole) return true;
        }
        return false;
    }

    /// <summary>Midpoint of the outer ring's box: the element centre a tooltip and a label anchor to.</summary>
    private static GeoPoint CentreOf(GeoRing ring)
    {
        var bounds = BoundsOf(ring.Points);
        return new GeoPoint(bounds.CenterX, bounds.CenterY);
    }

    /// <summary>The label of a region: its name, its value, and how many dots stand for that value.</summary>
    private static string LabelOf(GeoFeature feature, double value, int dots)
    {
        string? name = feature.Name ?? feature.Id;
        return name is null ? $"{value:G6} ({dots} dot(s))" : $"{name}: {value:G6} ({dots} dot(s))";
    }

    /// <summary>Report a join that left rows or regions behind, once per mark: a pan rebuilds this every frame.</summary>
    private void ReportJoin(GeoJoinResult join)
    {
        if (_joinReported || Missing != GeoJoinMissing.Report) return;
        if (join.MissingElementCount == 0 && join.UnmatchedRows.Count == 0) return;

        _joinReported = true;
        GD.PushWarning(
            $"[GodotChart] {nameof(GeoDotDensityMark)}: {join.UnmatchedRows.Count} row(s) matched no feature and " +
            $"{join.MissingElementCount} of {join.ElementCount} region(s) got no row; those get no dots.");
    }

    /// <summary>Say once that a unit of zero cannot make dots - instead of failing per frame, or dividing by zero.</summary>
    private void ReportUnit()
    {
        if (_unitReported) return;
        _unitReported = true;
        GD.PushWarning(
            $"[GodotChart] {nameof(GeoDotDensityMark)}: Unit is {Unit}, so no dot stands for anything; " +
            "set it to the value one dot should represent (a count map is Unit = 1).");
    }

    /// <summary>Say once that the dot budget ran out: the picture shows fewer dots than the numbers ask for.</summary>
    private void ReportCap()
    {
        if (_capReported) return;
        _capReported = true;
        GD.PushWarning(
            $"[GodotChart] {nameof(GeoDotDensityMark)}: the map asks for more than {MaxDots} dots, so the rest is " +
            "left out; raise MaxDots or Unit to draw the whole picture.");
    }

    /// <summary>One area a dot can fall in: its outer ring, its holes, its weight and its box.</summary>
    private sealed class Part(GeoRing outer, double area, GeoBounds bounds)
    {
        /// <summary>Outer ring of the area, in frame coordinates.</summary>
        public GeoRing Outer { get; } = outer;

        /// <summary>Holes carved out of it.</summary>
        public List<GeoRing> Holes { get; } = [];

        /// <summary>Magnitude of the ring's shoelace area: its share of the dots.</summary>
        public double Area { get; } = area;

        /// <summary>Box a dot is sampled from before the containment test.</summary>
        public GeoBounds Bounds { get; } = bounds;
    }

    /// <summary>One area of a region for hit testing: its projected outer ring and its projected holes.</summary>
    private sealed record HitPart(GeoRing Outer, IReadOnlyList<GeoRing> Holes);

    /// <summary>One region's dots and hit-test areas.</summary>
    private sealed record Region(DataRow? Row, int RowIndex, IReadOnlyList<GeoPoint> Dots,
                                 IReadOnlyList<HitPart> Parts, GeoPoint Anchor, string Label);

    /// <summary>Every region of one layout.</summary>
    private sealed record DotLayer(IReadOnlyList<Region> Regions);
}
