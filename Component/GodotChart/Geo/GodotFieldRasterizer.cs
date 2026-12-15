namespace GodotNodeExtension.Component.GodotChart.Geo;

using Marks;
using System;
using Godot;

/// <summary>
/// Renders a scalar field into a texture with a shader: the value grid and the colour ramp arrive as textures and
/// the GPU does the two lookups a CPU raster would do per pixel. Hand it to
/// <see cref="GeoFieldFillMark.Rasterizer"/> and the mark draws what this publishes instead of rastering the field
/// itself.
/// <para>
/// The point is not only speed. The ramp is a <see cref="Gradient"/>, so the page chooses the look with the
/// gradient's own interpolation mode: <c>Linear</c> paints a continuous field, <c>Constant</c> paints the flat
/// bands a printed weather map is made of - a change of appearance that costs one property, where a CPU raster
/// would need the bands traced as polygons.
/// </para>
/// <para>
/// This is a <see cref="Node"/> and not a control: it draws nothing itself, it renders into its own
/// <see cref="SubViewport"/> off screen, and it takes no room in a container. A run without a shader-capable
/// device leaves <see cref="IsAvailable"/> false - the mark then rasters the field itself, which is what every
/// platform gets today.
/// </para>
/// </summary>
[GlobalClass]
public partial class GodotFieldRasterizer : Node
{
    /// <summary>The shader a page does not have to supply.</summary>
    public const string DefaultShaderPath = "res://Component/GodotChart/Shaders/field.gdshader";

    /// <summary>Shader that turns the value texture into the field; null uses the one that ships with the library.</summary>
    [Export]
    public Shader? Shader
    {
        get => _shader;
        set
        {
            if (ReferenceEquals(_shader, value)) return;
            _shader = value;
            if (_material is not null)
            {
                if (ShaderOrDefault() is { } activeShader) _material.Shader = activeShader;
                MarkForPublish();
            }
            else if (IsInsideTree())
            {
                EnsureSurface();
            }
        }
    }

    private Shader? _shader;

    /// <summary>
    /// Colour ramp of the field: its stops say which colour a value gets, and its interpolation mode says how -
    /// <c>Linear</c> for a continuous field, <c>Constant</c> for flat bands between the stops. Editing the
    /// stops of the assigned gradient in place is followed as well (see <see cref="_Process"/>).
    /// </summary>
    [Export]
    public Gradient? Ramp
    {
        get => _ramp;
        set
        {
            if (ReferenceEquals(_ramp, value)) return;
            _ramp = value;
            SyncRamp();
        }
    }

    private Gradient? _ramp;

    /// <summary>
    /// Samples per axis the field is read at. The texture is magnified by the GPU, so this is the field's own
    /// detail and not the size it is shown at: a page that knows its data is a coarse grid (a weather model's
    /// raster) can keep it small, and the cost of a rebuild follows this squared.
    /// </summary>
    [Export]
    public int Resolution
    {
        get => _resolution;
        set
        {
            int size = Math.Max(1, value);
            if (_resolution == size) return;
            _resolution = size;
            if (_viewport is not null) _viewport.Size = new Vector2I(size, size);
            if (_field is { } scalar && _fieldTexture is not null && _uploadedResolution != size
                && scalar.Domain.Size.X > 0f && scalar.Domain.Size.Y > 0f)
                Upload(scalar);
        }
    }

    private int _resolution = 256;

    /// <summary>Opacity of the published field; the mark's own opacity multiplies on top of it.</summary>
    [Export]
    public float Opacity
    {
        get => _opacity;
        set
        {
            if (Mathf.IsEqualApprox(_opacity, value)) return;
            _opacity = value;
            MarkForPublish();
        }
    }

    private float _opacity = 1f;

    private SubViewport? _viewport;
    private ImageTexture? _published;
    private Gradient? _rampInUse;
    private int _rampSignature;
    private bool _needsPublish;
    private int _publishDelay;
    private ColorRect? _quad;
    private ShaderMaterial? _material;
    private GradientTexture1D? _rampTexture;
    private ImageTexture? _fieldTexture;
    private IScalarField? _field;
    private int _uploadedResolution;

    /// <summary>
    /// The rendered field, for a canvas to draw, or null while there is nothing to draw yet. It is a texture this
    /// node owns and re-creates whenever the field or the ramp changes - not the viewport's live one: a viewport
    /// is blank until the engine has drawn a frame, and a caller that read it once would keep that blank frame (a
    /// flat colour) for the rest of its life, however the field really looks.
    /// </summary>
    public Texture2D? Surface => _published;

    /// <summary>
    /// Whether this rasteriser can render: a device with shader support, a loaded shader and a field that has
    /// been set. A page checks it (or simply hands the node over: <see cref="GeoFieldFillMark"/> does) before
    /// relying on the GPU path.
    /// </summary>
    public bool IsAvailable => IsInsideTree() && HasField && _published is not null
                               && ShaderOrDefault() is not null;

    /// <summary>Whether every rebuild is drawn with this rasteriser (false: the field was not set or has no extent).</summary>
    public bool HasField => _field is { } scalar && scalar.Domain.Size.X > 0f && scalar.Domain.Size.Y > 0f;

    /// <summary>The picture's identity, for a caller that caches what it read: it changes with every publish.</summary>
    public object PublishedId => _published ?? (object)this;

    /// <summary>
    /// Give the field to render. The values are read once, here, on the CPU - at <see cref="Resolution"/>
    /// squared samples, which is the rebuild cost of the GPU path - and everything after that (the ramp, the
    /// magnification, the holes) is the shader's work.
    /// </summary>
    /// <param name="field">Field to render, or null to clear it.</param>
    public void SetField(IScalarField? field)
    {
        _field = field;
        ClearPublished();
        _fieldTexture?.Dispose();
        _fieldTexture = null;
        _needsPublish = false;
        _publishDelay = 0;
        _uploadedResolution = 0;

        if (field is null) return;
        if (!(field.Domain.Size.X > 0f) || !(field.Domain.Size.Y > 0f)) return;

        EnsureSurface();
    }

    /// <inheritdoc />
    public override void _Ready() => EnsureSurface();

    /// <inheritdoc />
    public override void _Process(double delta)
    {
        // Without a rendering device the SubViewport's dummy texture has no storage: GetImage() raises
        // "Parameter \"t\" is null." There is nothing to publish in that run, and GeoFieldFillMark keeps
        // its CPU path because IsAvailable stays false.
        if (RenderingServer.GetRenderingDevice() is null) return;

        // A gradient whose stops were edited in place changes no reference: look at its content every tick so
        // the picture follows an edited ramp the same way it follows a replaced one.
        SyncRamp();

        // A change is applied during this frame and drawn at the end of it, so the picture is read a tick later:
        // reading now would publish the frame from *before* the change, and a caller would keep a flat field.
        if (!_needsPublish) return;
        if (_publishDelay > 0) { _publishDelay--; return; }
        if (_viewport?.GetTexture() is not { } surface) return;

        var image = surface.GetImage();
        if (image is null) return;   // not drawn yet: the next tick tries again

        ApplyOpacity(image);

        _published?.Dispose();
        _published = ImageTexture.CreateFromImage(image);
        _needsPublish = false;
    }

    /// <inheritdoc />
    public override void _ExitTree()
    {
        _fieldTexture?.Dispose();
        _fieldTexture = null;
        ClearPublished();
    }

    /// <summary>The shader in use: the one a page assigned, or the shipped default.</summary>
    private Shader? ShaderOrDefault() => _shader ?? ResourceLoader.Load<Shader>(DefaultShaderPath);

    /// <summary>Drop the published picture; the next publish creates it again.</summary>
    private void ClearPublished()
    {
        _published?.Dispose();
        _published = null;
    }

    /// <summary>
    /// Apply the configured opacity to the captured image. The quad is rendered into a transparent SubViewport
    /// whose texture the shader's own colour alpha is not reliably preserved through in every renderer, so the
    /// published picture carries the opacity in its alpha channel instead; holes stay fully transparent.
    /// </summary>
    private void ApplyOpacity(Image image)
    {
        float alpha = Mathf.Clamp(Opacity, 0f, 1f);
        if (alpha >= 0.999f) return;

        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        byte[] pixels = image.GetData();
        for (int i = 3; i < pixels.Length; i += 4)
            pixels[i] = (byte)Mathf.RoundToInt(pixels[i] * alpha);
        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, pixels);
    }

    /// <summary>Build the off-screen surface and its quad, once (and bring the material and texture up to date).</summary>
    private void EnsureSurface()
    {
        if (ShaderOrDefault() is not { } shader) return;

        if (_material is null)
        {
            _material = new ShaderMaterial { Shader = shader };
            _rampTexture = new GradientTexture1D { Width = 256 };
            _material.SetShaderParameter("ramp_texture", _rampTexture);
        }
        else
        {
            _material.Shader = shader;
        }

        // The material outlives a stop/ramp edit; the shader resource always wins over a stale one.

        if (_quad is null)
        {
            _quad = new ColorRect { Name = "FieldQuad", MouseFilter = Control.MouseFilterEnum.Ignore, Material = _material };
            _quad.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        }
        else
        {
            _quad.Material = _material;
        }

        if (_viewport is null)
        {
            _viewport = new SubViewport
            {
                Name = "FieldSurface",
                TransparentBg = true,
                Disable3D = true,
                // Always, not Once: the surface is off screen and one quad is nothing, while a page can change
                // the gradient (a banded ramp, an edited stop) without telling the rasteriser about it.
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
                Size = new Vector2I(Math.Max(1, Resolution), Math.Max(1, Resolution)),
            };
            _viewport.AddChild(_quad, false, InternalMode.Back);
            AddChild(_viewport, false, InternalMode.Back);
        }
        else
        {
            _viewport.Size = new Vector2I(Math.Max(1, Resolution), Math.Max(1, Resolution));
        }

        SyncRamp();
        if (_field is { } field && field.Domain.Size.X > 0f && field.Domain.Size.Y > 0f
            && _material is not null
            && (_fieldTexture is null || _uploadedResolution != Resolution))
        {
            Upload(field);
        }
    }

    /// <summary>Read the field onto the value texture and point the shader at it.</summary>
    private void Upload(IScalarField field)
    {
        // A field that already is a grid is published as what it is: its own samples, one texel each, and the
        // GPU's linear filter reads between them exactly where the field's own bilinear reading would. Sampling a
        // 237 by 105 raster into 256 squared texels instead would invent detail the data does not have.
        if (field is IGridScalarField { Columns: >= 2, Rows: >= 2 } grid)
        {
            Publish(field, grid.Columns, grid.Rows);
            return;
        }

        Publish(field, Math.Max(2, Resolution), Math.Max(2, Resolution));
    }

    /// <summary>Read the field at the given resolution onto the value texture and point the shader at it.</summary>
    private void Publish(IScalarField field, int columns, int rows)
    {
        var values = new float[columns * rows];
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;

        for (int row = 0; row < rows; row++)
        {
            // Row 0 of the texture is the top one, while a field's Y grows upwards: the row is read from the top
            // of the domain, exactly like the canvas draws the image.
            double y = field.Domain.Position.Y
                       + ((1.0 - Fraction(row, rows)) * field.Domain.Size.Y);
            for (int column = 0; column < columns; column++)
            {
                double x = field.Domain.Position.X + (Fraction(column, columns) * field.Domain.Size.X);
                int at = (row * columns) + column;
                if (!field.TrySample(x, y, out double value) || !double.IsFinite(value))
                {
                    values[at] = float.NaN;   // a hole; written below the range below
                    continue;
                }

                values[at] = (float)value;
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }
        }

        if (min > max)
        {
            // Nothing to show: an empty texture and a range the shader reads as "everything is a hole".
            min = 0.0;
            max = 1.0;
        }

        float hole = (float)(min - Math.Max(1.0, Math.Abs(max - min)));
        var bytes = new byte[columns * rows * sizeof(float)];
        for (int i = 0; i < values.Length; i++)
        {
            float value = float.IsNaN(values[i]) ? hole : values[i];
            BitConverter.TryWriteBytes(bytes.AsSpan(i * sizeof(float), sizeof(float)), value);
        }

        var image = Image.CreateFromData(columns, rows, false, Image.Format.Rf, bytes);
        _fieldTexture?.Dispose();
        _fieldTexture = ImageTexture.CreateFromImage(image);
        // The field's texture is up: from here on a picture can be published (see MarkForPublish).
        MarkForPublish();
        _material?.SetShaderParameter("field_texture", _fieldTexture);
        _material?.SetShaderParameter("value_min", (float)min);
        _material?.SetShaderParameter("value_max", (float)max);
        _uploadedResolution = Resolution;

        SyncRamp();
    }

    /// <summary>
    /// Where the i-th sample of an axis sits in its domain: the samples of a grid <i>are</i> its ends, so they
    /// spread over the whole extent instead of sitting half a texel inside it.
    /// </summary>
    private static double Fraction(int index, int count) => count <= 1 ? 0.5 : index / (double)(count - 1);

    /// <summary>
    /// Point the shader at the ramp in use. A changed ramp means the picture has to be drawn again - and the
    /// default is created once, because creating it per call would look like a change on every frame. The
    /// content is compared as well as the reference, so stops edited in place are noticed.
    /// </summary>
    private void SyncRamp()
    {
        if (_rampTexture is null) return;
        var ramp = Ramp ?? DefaultRamp();
        int signature = RampSignature(ramp);
        if (ReferenceEquals(_rampInUse, ramp) && _rampSignature == signature) return;

        _rampInUse = ramp;
        _rampSignature = signature;
        _rampTexture.Gradient = ramp;
        MarkForPublish();
    }

    /// <summary>A content hash of a gradient: its interpolation mode and every stop.</summary>
    private static int RampSignature(Gradient? ramp)
    {
        if (ramp is null) return 0;
        var hash = new HashCode();
        hash.Add(ramp.InterpolationMode);
        int count = ramp.GetPointCount();
        hash.Add(count);
        for (int i = 0; i < count; i++)
        {
            hash.Add(ramp.GetOffset(i));
            hash.Add(ramp.GetColor(i));
        }
        return hash.ToHashCode();
    }

    /// <summary>
    /// Ask for the picture to be drawn again, one tick from now (see <see cref="_Process"/>). Nothing is asked
    /// for while no field has been given: the picture of an empty rasteriser is a flat colour, and a mark that
    /// read that one would draw a flat field until something else made it look again.
    /// </summary>
    private void MarkForPublish()
    {
        _needsPublish = _fieldTexture is not null;
        _publishDelay = 1;
    }

    private static Gradient? _defaultRamp;

    /// <summary>The ramp used when a page assigns none: a cold-to-warm field, the usual reading of a temperature.</summary>
    private static Gradient DefaultRamp() => _defaultRamp ??= CreateDefaultRamp();

    private static Gradient CreateDefaultRamp()
    {
        var gradient = new Gradient();
        gradient.SetOffset(0, 0f);
        gradient.SetColor(0, new Color(0.13f, 0.20f, 0.55f));
        gradient.SetOffset(1, 1f);
        gradient.SetColor(1, new Color(0.85f, 0.35f, 0.20f));
        return gradient;
    }
}
