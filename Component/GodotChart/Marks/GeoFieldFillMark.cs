namespace GodotNodeExtension.Component.GodotChart.Marks;

using Geo;
using System;
using System.Collections.Generic;
using Godot;
using Canvas;

/// <summary>
/// The base of the field marks: they draw a scalar field (a value for every point) rather than a shape per row,
/// so they share what a field needs and nothing else.
/// <para>
/// The field is either handed over (<see cref="Field"/>) or built from the rows: the position channels carry
/// the coordinates and <see cref="Channel.Size"/> the magnitude, and the rows become a
/// <see cref="ScatterField"/>. A mark that needs a continuous space says so with
/// <see cref="RequiresContinuousSpace"/>.
/// </para>
/// </summary>
public abstract class GeoFieldMark : GeoMark
{
    /// <summary>Whether this mark reads a field (true for every field mark).</summary>
    public sealed override bool RequiresContinuousSpace => true;

    /// <summary>
    /// The field to draw, or null (the default) to build one from the rows.
    /// </summary>
    public IScalarField? Field { get; set; }

    /// <summary>Reach of one row's contribution when the field is built from the rows, in frame units.</summary>
    public double FieldRadius { get; set; }

    /// <summary>
    /// Kernel bandwidth of the built field, in frame units; 0 (the default) uses half of
    /// <see cref="FieldRadius"/>, or a twentieth of the samples' spread when there is no radius either.
    /// </summary>
    public double Bandwidth { get; set; }

    /// <summary>
    /// Whether the built field sums its rows in reach (a density) instead of interpolating between them. False
    /// (the default) reads a table of stations the way a weather map does: the value is defined everywhere, and
    /// <see cref="Bandwidth"/> is meaningless to it. True is the density reading - a count-like quantity, summed
    /// through a kernel of <see cref="Bandwidth"/> - which is what a map of point density wants.
    /// </summary>
    public bool Accumulate { get; set; }

    /// <summary>
    /// Samples per axis used to read the field for contours, bands and the automatic value range; the cost is its
    /// square. This is not the fill bitmap's pixel grid: the fill sizes that from the plot with
    /// <c>SamplesPerPixel</c>, <c>ResolutionStep</c> and <c>MaxPixels</c>.
    /// </summary>
    public int Resolution { get; set; } = ContourExtractor.DefaultResolution;

    private IScalarField? _builtField;
    private object? _builtFieldOwner;
    private List<DataRow>? _builtFieldData;
    private int _builtFieldDataVersion = -1;
    private int _builtFieldConfig = -1;

    /// <summary>
    /// The field this mark draws: the one handed over, or one built from the rows.
    /// <para>
    /// The built field is cached against the <b>data</b> and the encodings it reads, not the layout: a field is
    /// what the rows mean, so it stays while the map is dragged, zoomed or resized, and is rebuilt only when the
    /// rows, the data version, the effective X/Y/Size encoding or the field's own knobs change. Caching it against
    /// the layout would re-walk the whole table on every frame of a pan.
    /// </para>
    /// </summary>
    protected IScalarField ResolveField(MarkContext ctx)
    {
        if (Field is { } given) return given;

        int config = HashCode.Combine(FieldRadius, Bandwidth, Accumulate, EffectiveEncodeSignature(ctx));
        if (_builtField is not null && ReferenceEquals(_builtFieldOwner, ctx.OwnerId)
            && ReferenceEquals(_builtFieldData, ctx.Data)
            && _builtFieldDataVersion == ctx.DataVersion
            && _builtFieldConfig == config)
        {
            return _builtField;
        }

        _builtField = BuildField(ctx);
        _builtFieldOwner = ctx.OwnerId;
        _builtFieldData = ctx.Data;
        _builtFieldDataVersion = ctx.DataVersion;
        _builtFieldConfig = config;
        return _builtField;
    }

    /// <summary>
    /// Identity of the encodings the built field reads. Unlike <see cref="MarkContext.LayoutVersion"/> this changes
    /// only when X, <see cref="Mark.YChannel"/> or Size resolves to a different field or constant, so a pan, a zoom
    /// or a resize can still reuse the built field.
    /// </summary>
    private int EffectiveEncodeSignature(MarkContext ctx)
        => HashCode.Combine(
            (int)YChannel,
            EncodeSignature(ctx, Channel.X),
            EncodeSignature(ctx, YChannel),
            EncodeSignature(ctx, Channel.Size));

    /// <summary>Identity of one channel's effective encoding: mark-local first, chart-level second.</summary>
    private int EncodeSignature(MarkContext ctx, Channel channel)
    {
        IEncodeValue? encode = GetLocalEncode(channel) ?? ctx.Encodes.TryGet(channel);
        return HashCode.Combine((int)channel, EncodeValueSignature(encode));
    }

    /// <summary>Value identity of one encoding, stable across the frame-to-frame instances of one binding.</summary>
    private static int EncodeValueSignature(IEncodeValue? encode) => encode switch
    {
        FieldEncode field => HashCode.Combine(1, field.FieldName is { } name
            ? StringComparer.Ordinal.GetHashCode(name)
            : 0),
        ConstantEncode constant => HashCode.Combine(2, constant.Value.GetHashCode()),
        null => 0,
        _ => HashCode.Combine(3, encode.GetType().GetHashCode()),
    };

    private ScatterField BuildField(MarkContext ctx)
    {
        var samples = new List<(double X, double Y, double Value)>(ctx.Data.Count);
        foreach (var row in ctx.Data)
        {
            object? rawX = ResolveEncode(ctx, Channel.X, row);
            object? rawY = ResolveEncode(ctx, YChannel, row);
            if (rawX is null || rawY is null) continue;
            double x = ToDouble(rawX, "longitude");
            double y = ToDouble(rawY, "latitude");
            if (!double.IsFinite(x) || !double.IsFinite(y)) continue;

            double value = 1.0;
            if (ResolveEncode(ctx, Channel.Size, row) is { } size)
            {
                double given = ToDouble(size, "value");
                if (double.IsFinite(given)) value = given;
            }
            samples.Add((x, y, value));
        }

        double bandwidth = Bandwidth > 0 ? Bandwidth : FieldRadius > 0 ? FieldRadius / 2.0 : 0.0;
        if (!(bandwidth > 0) && samples.Count > 0)
        {
            double minX = samples[0].X, maxX = minX, minY = samples[0].Y, maxY = minY;
            foreach (var (x, y, _) in samples)
            {
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
            bandwidth = DefaultBandwidth(Math.Max(maxX - minX, maxY - minY));
            if (!(bandwidth > 0)) bandwidth = 1.0;
        }

        // The interpolator follows the mode: a density is summed through the kernel (whose bandwidth is the
        // smoothing), while an interpolated field is read between the stations with inverse distance weighting -
        // a Gaussian there would answer "no value" wherever the samples are farther apart than its bandwidth.
        var interpolator = Accumulate
            ? ScalarInterpolators.GaussianKernel(bandwidth)
            : ScalarInterpolators.InverseDistance();
        return new ScatterField(samples,
                                interpolator: interpolator,
                                radius: FieldRadius,
                                accumulate: Accumulate);
    }

    /// <summary>
    /// The kernel bandwidth a field built from the rows gets when the page names neither a bandwidth nor a radius:
    /// a twentieth of the samples' spread, which reads the rows as stations - each one its own bump, and what lies
    /// between them interpolated. A mark that sums the rows into a surface (a heat map) wants the kernels to
    /// overlap instead, and overrides this (see <see cref="GeoHeatmapMark"/>).
    /// </summary>
    /// <param name="spread">Widest extent of the samples, in frame units.</param>
    /// <returns>Bandwidth to build the field with.</returns>
    protected virtual double DefaultBandwidth(double spread) => spread / 20.0;

    private SequentialColorScale? _ramp;
    private IScalarField? _rampField;
    private int _rampResolution = -1;

    /// <summary>
    /// The colour a value is painted with: the colour channel's scale when the chart has one that can read a
    /// continuous value, and otherwise a ramp over the field's own range - a field knows its values, so it can
    /// colour itself instead of painting everything in the fallback colour (a density map drawn in one flat
    /// colour says nothing about density). A categorical palette is not consulted: it has nothing to say about a
    /// continuous quantity.
    /// </summary>
    /// <param name="ctx">Frame context, for the colour scale.</param>
    /// <param name="field">Field the value was read from.</param>
    /// <param name="value">Value to colour.</param>
    /// <param name="fallback">Colour to use when the field has no range to build a ramp from.</param>
    protected Color ColourOf(MarkContext ctx, IScalarField field, double value, Color fallback)
    {
        if (ctx.Scales.TryGet(Channel.Color) is IColorScale scale and not ICategoricalColorScale
            && double.IsFinite(value))
        {
            return scale.MapColor(value);
        }

        if (!ReferenceEquals(_rampField, field) || _rampResolution != Resolution)
        {
            _rampField = field;
            _rampResolution = Resolution;
            _ramp = TryValueRange(field, Resolution, out double min, out double max) && max > min
                ? new SequentialColorScale(min, max)
                : null;
        }
        return _ramp is not null && double.IsFinite(value) ? _ramp.MapColor(value) : fallback;
    }

    /// <summary>
    /// The lowest and highest value the field holds, sampled on a regular grid: the scale a set of contour
    /// levels or a colour ramp is derived from.
    /// </summary>
    /// <param name="field">Field to measure.</param>
    /// <param name="resolution">Samples per axis.</param>
    /// <param name="min">Lowest value found.</param>
    /// <param name="max">Highest value found.</param>
    /// <returns>False when the field holds no finite value at all.</returns>
    protected static bool TryValueRange(IScalarField field, int resolution, out double min, out double max)
    {
        min = double.MaxValue;
        max = double.MinValue;
        int steps = Math.Max(2, resolution);
        double stepX = field.Domain.Size.X / (steps - 1);
        double stepY = field.Domain.Size.Y / (steps - 1);
        for (int row = 0; row < steps; row++)
        {
            for (int column = 0; column < steps; column++)
            {
                double x = field.Domain.Position.X + (column * stepX);
                double y = field.Domain.Position.Y + (row * stepY);
                if (!field.TrySample(x, y, out double value) || !double.IsFinite(value)) continue;
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }
        }
        return min <= max;
    }
}

/// <summary>
/// Fills a field with its colour ramp: the colour map of a heat map, a temperature or pressure chart, a density
/// map.
/// <para>
/// The field is drawn as an image built in the <b>field's own space</b> - one sample per image pixel - and placed
/// into the rectangle the field's domain occupies on screen. That is what makes the picture a field instead of a
/// mosaic (a fill of sampling cells shows the grid as hard edges, and a per-screen-pixel raster has to be rebuilt
/// whenever the map moves): the image depends on the field, not on the viewport, so dragging and zooming only
/// re-place it - and an image pixel never covers more than a screen pixel, because the resolution steps up with
/// the zoom.
/// </para>
/// </summary>
public class GeoFieldFillMark : GeoFieldMark
{
    /// <summary>The mark's hover look stays in the data layer, so a layer cache cannot take it.</summary>
    public override bool InteractionStateInOverlay => false;

    /// <inheritdoc />
    public override GeoGeometrySource Source => GeoGeometrySource.Points;

    /// <summary>Colour of a value the ramp cannot colour (a field whose values are all the same).</summary>
    public Color FillColor { get; set; } = new(0.35f, 0.55f, 0.85f, 0.7f);

    /// <summary>
    /// Opacity of the whole field, on top of what the colour ramp carries. A field is usually an overlay - the map
    /// under it (its borders, its other layers) has to stay readable - so a layer meant to be looked through sets
    /// this below 1.
    /// </summary>
    public float Opacity { get; set; } = 1f;

    /// <summary>
    /// Samples the image is built with per pixel of the plot: 0.5 means one sample per two pixels, which is
    /// enough for a field - its colours run smoothly from one corner of the map to the other, and the detail of a
    /// map lives in the layers above it - and is what keeps a page-sized plot at a few tens of milliseconds.
    /// Raise it for a field whose detail is worth the cost: the work of a rebuild is the square of the edge.
    /// </summary>
    public double SamplesPerPixel { get; set; } = 0.5;

    /// <summary>
    /// Step, in pixels, the image edge is rounded up to. The image is rebuilt when the plot crosses a step rather
    /// than on every pixel of a window drag, and the smallest image is one step.
    /// </summary>
    public int ResolutionStep { get; set; } = 128;

    /// <summary>
    /// Largest image edge, in pixels. This is the ceiling on one rebuild (the work is the square of the edge), so
    /// it is what a deeply zoomed map waits for; a field's own grid is usually far coarser than the screen, and a
    /// stretched bitmap is filtered rather than blocky, so the ceiling is deliberately modest. Raise it for a
    /// field whose detail really is finer than its samples.
    /// </summary>
    public int MaxPixels { get; set; } = 1024;

    /// <summary>
    /// Geometry to clip the field to, or empty (the default) to paint the whole rectangle its domain covers. A
    /// temperature or rainfall layer belongs on the land: with the map's own features handed over here, the field
    /// is painted only where they reach and the rest of the rectangle stays transparent.
    /// </summary>
    public IReadOnlyList<GeoFeature> ClipFeatures { get; set; } = [];

    /// <summary>
    /// A node that renders this field with a shader, or null to raster it here. With one the mark draws the
    /// texture the node publishes - the GPU does the ramp and the magnification - and without one it reads the
    /// field per pixel, which is what a run without a shader-capable device gets.
    /// </summary>
    public GodotFieldRasterizer? Rasterizer { get; set; }

    private IImageHandle? _image;
    private ICanvas2D? _imageCanvas;
    private IImageHandle? _rasterImage;
    private ICanvas2D? _rasterCanvas;
    private Texture2D? _rasterSurface;
    private IScalarField? _imageField;
    private IGeoFrame? _imageFrame;
    private int _imagePixels;
    private int _imageConfig;
    private int _imageColour;
    private bool _imageMasked;
    private short[]? _coverage;
    private IReadOnlyList<GeoFeature>? _coverageFeatures;
    private IGeoFrame? _coverageFrame;
    private int _coveragePixels;

    /// <summary>
    /// Whether a sampled value is painted at all. A field map paints every value it reads; a mark that reads the
    /// same field differently - a heat map, which leaves the density below its threshold out so the picture ends
    /// where the reading does - says no here. The pixel is then left transparent, exactly like a value the field
    /// has none of, so the map under the picture stays visible.
    /// <para>
    /// Readable in the assembly (not just by subclasses) so a test can state the rule a mark paints by without a
    /// rendering device: the picture itself is an image only a device can read.
    /// </para>
    /// </summary>
    /// <param name="field">Field the value was read from.</param>
    /// <param name="value">Value read at that pixel.</param>
    /// <returns>True to paint it.</returns>
    protected internal virtual bool PaintsValue(IScalarField field, double value) => true;

    /// <summary>
    /// Extra identity of the picture a subclass draws. The image is reused while the field, the frame, the size and
    /// the mask are the same, so a knob that changes the pixels themselves - a heat map's threshold - has to say so
    /// here as well, or the picture built for the old setting is drawn again.
    /// </summary>
    protected virtual int ImageConfig => 0;

    /// <summary>
    /// Identity of the colours the image is painted with: the continuous colour scale (its range and its own
    /// stops), the fallback <see cref="FillColor"/> and the resolution the automatic ramp is measured at.
    /// <para>
    /// The image is reused while these are unchanged, so a scale that is replaced or edited in place, a new
    /// fallback colour or a different sampling resolution has to change this signature - otherwise the pixels
    /// built for the previous colours are drawn again.
    /// </para>
    /// </summary>
    private int ColourSignature(MarkContext ctx)
    {
        IColorScale? scale = ctx.Scales.TryGet(Channel.Color) is IColorScale candidate
            && candidate is not ICategoricalColorScale ? candidate : null;
        return HashCode.Combine(ColourScaleSignature(scale), FillColor, Resolution);
    }

    /// <summary>Identity of a continuous colour scale's state, including the stops of the built-in ramps.</summary>
    private static int ColourScaleSignature(IColorScale? scale) => scale switch
    {
        null => 0,
        IClassedColorScale classed => HashCode.Combine(classed.Min, classed.Max,
            SequenceHash(classed.Breaks), SequenceHash(classed.Colours)),
        SequentialColorScale sequential => HashCode.Combine(sequential.Min, sequential.Max,
            SequenceHash(sequential.Gradient)),
        DivergingColorScale diverging => HashCode.Combine(diverging.Min, diverging.Max,
            diverging.MidPoint, diverging.Symmetric, diverging.NegativeColor, diverging.MidColor,
            diverging.PositiveColor),
        IContinuousColorScale continuous => HashCode.Combine(continuous.Min, continuous.Max,
            scale.GetType().GetHashCode()),
        _ => scale.GetHashCode(),
    };

    /// <summary>Order-sensitive hash of a colour, break or gradient list.</summary>
    private static int SequenceHash<T>(IReadOnlyList<T>? values)
    {
        if (values is null) return 0;

        var hash = new HashCode();
        foreach (T value in values) hash.Add(value);
        return hash.ToHashCode();
    }

    /// <inheritdoc />
    public override void Render(MarkContext ctx)
    {
        var field = ResolveField(ctx);
        if (!(field.Domain.Size.X > 0f) || !(field.Domain.Size.Y > 0f)) return;
        if (ctx.GeoViewport is not { } viewport) return;

        float animation = ComputeAnimProgress(ctx);
        float opacity = Mathf.Clamp(ctx.Animation.GlobalOpacity * animation, 0f, 1f);
        if (opacity <= 0f) return;

        if (!TryGetImage(ctx, field, viewport, out var image, out Rect2 screen)) return;
        float alpha = opacity * Mathf.Clamp(Opacity, 0f, 1f);

        // The geometry in ClipFeatures is handed to the backend as a clip when it can take one: the field then
        // ends on the vector outline - at the outline's own precision, at every zoom - instead of on the pixels
        // of a mask baked into the image. The mask inside TryGetImage is what a backend without path clipping
        // gets, so both give the same picture, one sharper than the other.
        if (ClipFeatures.Count > 0 && ctx.Canvas.Capabilities.SupportsPathClipping)
        {
            using (ctx.Canvas.SaveScope())
            {
                var path = ShapePath(ctx);
                GeoPaths.Append(path, ClipFeatures, viewport, ctx.Plot);
                ctx.Canvas.ClipPath(path);
                ctx.Canvas.DrawImage(image!, screen.Position.X, screen.Position.Y, screen.Size.X, screen.Size.Y,
                                     alpha);
            }
            return;
        }

        ctx.Canvas.DrawImage(image!, screen.Position.X, screen.Position.Y, screen.Size.X, screen.Size.Y, alpha);
    }

    /// <inheritdoc />
    public override HitResult? HitTest(MarkContext ctx, Vector2 screenPos)
    {
        if (ctx.GeoViewport is not { } viewport) return null;

        var field = ResolveField(ctx);
        var (x, y) = viewport.Unproject(screenPos, ctx.Plot);
        if (!field.TrySample(x, y, out double value)) return null;

        return new HitResult
        {
            Hit = true,
            RowIndex = -1,
            ScreenX = screenPos.X,
            ScreenY = screenPos.Y,
            Label = $"{value:G6}",
            ElementColor = ColourOf(ctx, field, value, FillColor),
            MarkType = nameof(GeoFieldFillMark),
        };
    }

    /// <summary>Whether the cached coverage mask matches the current clip geometry, frame and image size.</summary>
    private bool MaskMatches(IGeoFrame frame, int pixels)
        => ClipFeatures.Count == _coverageFeatures?.Count
           && ReferenceEquals(ClipFeatures, _coverageFeatures)
           && ReferenceEquals(_coverageFrame, frame)
           && _coveragePixels == pixels;

    /// <summary>
    /// The field's image, rebuilt only when the field or the resolution level changes, plus the rectangle its
    /// domain covers on screen (which is recomputed every frame, and costs nothing).
    /// </summary>
    private bool TryGetImage(MarkContext ctx, IScalarField field, GeoViewport viewport,
                             out IImageHandle? image, out Rect2 screen)
    {
        var corner = viewport.Project(field.Domain.Position.X, field.Domain.Position.Y, ctx.Plot);
        var opposite = viewport.Project(field.Domain.Position.X + field.Domain.Size.X,
                                        field.Domain.Position.Y + field.Domain.Size.Y, ctx.Plot);
        screen = new Rect2(MathF.Min(corner.X, opposite.X), MathF.Min(corner.Y, opposite.Y),
                           MathF.Abs(opposite.X - corner.X), MathF.Abs(opposite.Y - corner.Y));
        if (!(screen.Size.X >= 1f) || !(screen.Size.Y >= 1f))
        {
            image = null;
            return false;
        }

        // A rasteriser that already renders this field hands over its texture: the GPU has done the per-pixel
        // work, and the mark only draws the result where the field's domain lands on screen. The mask path below
        // is not available to it (the mask is baked into an image the mark builds itself), so a field that has to
        // be clipped by a backend without path clipping keeps to the CPU route.
        if (Rasterizer is { } raster && raster.IsAvailable
            && (ClipFeatures.Count == 0 || ctx.Canvas.Capabilities.SupportsPathClipping)
            && raster.Surface is { } surface)
        {
            if (_rasterImage is null || !ReferenceEquals(_rasterSurface, surface)
                || !ReferenceEquals(_rasterCanvas, ctx.Canvas))
            {
                _rasterImage?.Dispose();
                _rasterImage = ctx.Canvas.LoadImage(surface);
                _rasterSurface = surface;
                _rasterCanvas = ctx.Canvas;
            }
            image = _rasterImage;
            return true;
        }

        // The image follows the plot at SamplesPerPixel, rounded up to the resolution step: half a sample per
        // screen pixel is invisible on a field this smooth, and the step keeps a dragged window edge from
        // re-sampling the whole field on every frame of the drag.
        int step = Math.Max(1, ResolutionStep);
        float edge = MathF.Max(screen.Size.X, screen.Size.Y);
        int wanted = (int)MathF.Ceiling(edge * (float)Math.Clamp(SamplesPerPixel, 0.05, 4.0));
        int pixels = Math.Clamp(((wanted + step - 1) / step) * step, step, Math.Max(step, MaxPixels));

        // Both the raster and the mask are laid out in the frame's normalized space (a map is projected, so a
        // rectangle of degrees is not the rectangle it draws as), which makes the frame part of every cache key:
        // a chart that switches frame has to be rebuilt, not reused.
        IGeoFrame frame = viewport.Frame;

        // Clipping is the backend's job when it can take a path (see Render): the image is then the field alone
        // and its edge is a vector edge. A backend without that clips with the mask below, which bakes the same
        // edge into the image at the image's resolution - correct, but never sharper than the raster. Which of
        // the two an image was built for is part of its identity, or one would be served for the other.
        bool masked = ClipFeatures.Count > 0 && !ctx.Canvas.Capabilities.SupportsPathClipping;
        bool maskStale = masked && !MaskMatches(frame, pixels);
        int colourConfig = ColourSignature(ctx);
        if (_image is { } cached && ReferenceEquals(_imageCanvas, ctx.Canvas)
            && ReferenceEquals(_imageField, field) && ReferenceEquals(_imageFrame, frame)
            && _imageMasked == masked && !maskStale && _imagePixels == pixels
            && _imageConfig == ImageConfig && _imageColour == colourConfig)
        {
            image = cached;
            return true;
        }

        // The coverage mask is built from the geometry once per image size: it is viewport-independent (both the
        // raster and the mask live in the frame's own space), so a pan or a zoom never rebuilds it either.
        if (masked && maskStale)
        {
            var bounds = new GeoBounds(field.Domain.Position.X, field.Domain.Position.Y,
                                       field.Domain.Position.X + field.Domain.Size.X,
                                       field.Domain.Position.Y + field.Domain.Size.Y);
            _coverage = GeoFieldCoverage.Rasterize(ClipFeatures, frame, bounds, pixels);
            _coverageFeatures = ClipFeatures;
            _coverageFrame = frame;
            _coveragePixels = pixels;
        }
        else if (ClipFeatures.Count == 0)
        {
            _coverage = null;
            _coverageFeatures = null;
            _coverageFrame = null;
        }

        // Read through a local: a mask left over from an earlier build (a backend that changed its capabilities)
        // must not clip an image that was built without one.
        var coverage = masked ? _coverage : null;

        var (uLeft, vBottom) = frame.Normalize(field.Domain.Position.X, field.Domain.Position.Y);
        var (uRight, vTop) = frame.Normalize(field.Domain.Position.X + field.Domain.Size.X,
                                             field.Domain.Position.Y + field.Domain.Size.Y);

        var rgba = new byte[pixels * pixels * 4];
        for (int row = 0; row < pixels; row++)
        {
            // The image lives in the frame's normalized space, like the mask: sampling it linearly in degrees
            // would drift away from the map away from the middle of the domain.
            double v = vTop - ((row + 0.5) / pixels * (vTop - vBottom));
            for (int column = 0; column < pixels; column++)
            {
                double u = uLeft + ((column + 0.5) / pixels * (uRight - uLeft));
                var (x, y) = frame.Denormalize(u, v);
                int at = ((row * pixels) + column) * 4;
                if (coverage is { } mask && mask[(row * pixels) + column] <= 0)
                {
                    rgba[at + 3] = 0;   // outside the geometry: the map under the field stays visible
                    continue;
                }
                if (!field.TrySample(x, y, out double value) || !double.IsFinite(value))
                {
                    // A hole in the field stays transparent, so the map under it shows through: "no data" is not
                    // a colour.
                    rgba[at + 3] = 0;
                    continue;
                }

                // A value the mark itself does not paint (a heat map's density below its threshold) is left out
                // the same way: the picture then ends where the reading does.
                if (!PaintsValue(field, value))
                {
                    rgba[at + 3] = 0;
                    continue;
                }

                var colour = ColourOf(ctx, field, value, FillColor);
                // LoadImage takes RGBA8 with premultiplied alpha (see ICanvas2D); writing straight RGB
                // here made every translucent field pixel blend too bright.
                float alpha = Math.Clamp(colour.A, 0f, 1f);
                rgba[at] = (byte)Math.Clamp(colour.R * alpha * 255f, 0f, 255f);
                rgba[at + 1] = (byte)Math.Clamp(colour.G * alpha * 255f, 0f, 255f);
                rgba[at + 2] = (byte)Math.Clamp(colour.B * alpha * 255f, 0f, 255f);
                rgba[at + 3] = (byte)Math.Clamp(alpha * 255f, 0f, 255f);
            }
        }

        _image?.Dispose();
        _image = ctx.Canvas.LoadImage(pixels, pixels, rgba);
        _imageCanvas = ctx.Canvas;
        _imageField = field;
        _imageFrame = frame;
        _imageMasked = masked;
        _imagePixels = pixels;
        _imageConfig = ImageConfig;
        _imageColour = colourConfig;
        image = _image;
        return true;
    }
}
