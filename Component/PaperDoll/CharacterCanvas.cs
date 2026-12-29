using System;
using System.Collections.Generic;
using Godot;
using GodotNodeExtension.Component.GodotSkia;
using GodotNodeExtension.Component.PaperDoll.Assets;
using GodotNodeExtension.Component.PaperDoll.Model;
using GodotNodeExtension.Component.PaperDoll.Render;
using SkiaSharp;

namespace GodotNodeExtension.Component.PaperDoll;

/// <summary>
/// The doll surface: a <see cref="Control"/> that owns a Skia image, draws a base body wearing its
/// garments, and turns a click into a slot name.
/// </summary>
/// <remarks>
/// <para>
/// The node is thin on purpose. Pose solving, outfit assembly and drawing all live in classes that do
/// not reference Godot, so the interesting behaviour is testable without a scene or a rendering
/// device. What is left here is only what genuinely needs the engine: owning the surface, reacting to
/// resize, reading asset files, and translating a click position into a slot.
/// </para>
/// <para>
/// <b>Not marked <c>[Tool]</c>.</b> A tool script would preview the doll inside the editor, but the
/// engine pins the assembly while a scene containing such a node is open, which breaks C# hot reload
/// for the rest of that editor session. A preview is not worth breaking every later build, so the
/// preview path is an example scene instead.
/// </para>
/// </remarks>
[GlobalClass]
public partial class CharacterCanvas : Control
{
    /// <summary>The asset drawn when no path is configured, so a fresh node shows something.</summary>
    public const string DefaultBodyAssetPath = "res://Example/PaperDoll/Assets/Male/male_reference.json";

    /// <summary>Everything that can be worn, merged from the configured files.</summary>
    private readonly Wardrobe _wardrobe = new();

    private readonly List<AssetIssue> _issues = [];

    private BaseBody? _body;
    private CharacterState? _state;
    private CharacterPalette _palette = CharacterPalette.CreateDefault();
    private OutfitResolution? _resolution;
    private SkiaCanvasTexture2D? _skiaTexture;
    private Vector2I _surfaceSize;
    private FitMode _fit = FitMode.ShowAll;
    private Color _backgroundColor = Colors.White;
    private bool _paintBackground = true;
    private bool _outlineEnabled = true;
    private float _outlineWidth = 2.5f;
    private int _supersample = 1;
    private Vector2 _viewOffset;
    private float _viewScale = 1f;
    private bool _panning;

    /// <summary>Emitted after assets are loaded or reloaded, whether or not they were valid.</summary>
    /// <param name="errorCount">Number of errors reported.</param>
    /// <param name="warningCount">Number of warnings reported.</param>
    [Signal]
    public delegate void AssetsLoadedEventHandler(int errorCount, int warningCount);

    /// <summary>Emitted after the draw list is rebuilt.</summary>
    /// <param name="reason">
    /// Why it changed: <c>load</c>, <c>resize</c>, <c>equip</c>, <c>param</c>, <c>pose</c> or
    /// <c>palette</c>.
    /// </param>
    [Signal]
    public delegate void OutfitChangedEventHandler(string reason);

    /// <summary>Emitted when a click or a hit test selects a slot.</summary>
    /// <param name="slotName">The slot under the point, or an empty string when nothing was hit.</param>
    [Signal]
    public delegate void SlotPickedEventHandler(string slotName);

    /// <summary>
    /// Body asset files to load, in order. The first file declaring a <c>body</c> section provides the
    /// skeleton and slots; later files contribute only items. Empty means
    /// <see cref="DefaultBodyAssetPath"/>.
    /// </summary>
    [Export]
    public Godot.Collections.Array<string> BodyAssetPaths { get; set; } = [];

    /// <summary>Wardrobe files to load after the body. Each may carry one or more items.</summary>
    [Export]
    public Godot.Collections.Array<string> WardrobeAssetPaths { get; set; } = [];

    /// <summary>
    /// How the design space is mapped onto the control's rectangle.
    /// </summary>
    /// <remarks>
    /// Backed by a settable property rather than an auto-property because a change made from the
    /// inspector at runtime has to rebuild: nothing else would tell the node that the transform under
    /// its hit testing just changed.
    /// </remarks>
    [Export]
    public FitMode Fit
    {
        get => _fit;
        set
        {
            if (value == _fit)
            {
                return;
            }

            _fit = value;
            Resolve("resize");
        }
    }

    /// <summary>Background colour. Ignored when <see cref="PaintBackground"/> is false.</summary>
    [Export]
    public Color BackgroundColor
    {
        get => _backgroundColor;
        set
        {
            _backgroundColor = value;
            QueueRedraw();
        }
    }

    /// <summary>When false, whatever is behind the control shows through.</summary>
    [Export]
    public bool PaintBackground
    {
        get => _paintBackground;
        set
        {
            _paintBackground = value;
            QueueRedraw();
        }
    }

    /// <summary>When true, each layer's silhouette is stroked after it is filled.</summary>
    [Export]
    public bool OutlineEnabled
    {
        get => _outlineEnabled;
        set
        {
            _outlineEnabled = value;
            QueueRedraw();
        }
    }

    /// <summary>Outline width in design units. Zero disables the stroke.</summary>
    [Export(PropertyHint.Range, "0,20,0.5")]
    public float OutlineWidth
    {
        get => _outlineWidth;
        set
        {
            _outlineWidth = value;
            QueueRedraw();
        }
    }

    /// <summary>
    /// Supersampling factor. Above one the doll is rasterised at a multiple of the control size and
    /// scaled down, which is what keeps a vector doll crisp when the control is small.
    /// </summary>
    [Export(PropertyHint.Range, "1,4,1")]
    public int Supersample
    {
        get => _supersample;
        set
        {
            var clamped = Math.Clamp(value, 1, 4);
            if (clamped == _supersample)
            {
                return;
            }

            _supersample = clamped;
            Resolve("resize");
        }
    }

    /// <summary>
    /// Pan offset in control pixels, applied after the fit. Driven by dragging, and settable in a scene.
    /// </summary>
    [Export]
    public Vector2 ViewOffset
    {
        get => _viewOffset;
        set
        {
            _viewOffset = value;
            QueueRedraw();
        }
    }

    /// <summary>
    /// Zoom, where 1 is the fit the <see cref="Fit"/> mode produces. Driven by the wheel.
    /// </summary>
    [Export(PropertyHint.Range, "0.1,8,0.05")]
    public float ViewScale
    {
        get => _viewScale;
        set
        {
            var clamped = Math.Clamp(value, MinViewScale, MaxViewScale);
            if (MathF.Abs(clamped - _viewScale) < 1e-4f)
            {
                return;
            }

            _viewScale = clamped;
            QueueRedraw();
        }
    }

    /// <summary>How much one wheel notch zooms. A little under 1.2 feels like one step per notch.</summary>
    [Export(PropertyHint.Range, "1.01,2,0.01")]
    public float ZoomStep { get; set; } = 1.2f;

    /// <summary>The smallest zoom the view will go to.</summary>
    public const float MinViewScale = 0.1f;

    /// <summary>The largest zoom the view will go to. Beyond this the vector art shows its vertices.</summary>
    public const float MaxViewScale = 16f;

    /// <summary>The loaded base body, or null when nothing valid was loaded.</summary>
    public BaseBody? Body => _body;

    /// <summary>The loaded wardrobe.</summary>
    public Wardrobe Wardrobe => _wardrobe;

    /// <summary>The current editable state, or null when nothing valid was loaded.</summary>
    public CharacterState? State => _state;

    /// <summary>
    /// The shared colour palette.
    /// </summary>
    /// <remarks>
    /// Replaced wholesale by <see cref="LoadAssets"/> and edited in place afterwards. It is not copied
    /// into <see cref="State"/>: one canvas owns one palette, and a palette stored per save state would
    /// make "the shirt should match the hair" a per-save edit.
    /// </remarks>
    public CharacterPalette Palette => _palette;

    /// <summary>
    /// The draw list from the last resolve, or null before the first one. Callers that want to know
    /// what a garment actually hid or covered read it here rather than re-deriving it.
    /// </summary>
    public OutfitResolution? Resolution => _resolution;

    /// <summary>Every issue reported by the most recent load. Empty when the assets are clean.</summary>
    public IReadOnlyList<AssetIssue> Issues => _issues;

    /// <summary>The pixel size of the drawing surface, including supersampling.</summary>
    public Vector2I SurfaceSize => _surfaceSize;

    /// <inheritdoc/>
    public override void _Ready()
    {
        LoadAssets();
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        ReleaseSurface();
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == NotificationResized)
        {
            RefreshSurfaceSize();
            Resolve("resize");
        }
    }

    // ───────────────────────── assets ─────────────────────────

    /// <summary>Loads the configured assets, replacing anything already loaded.</summary>
    /// <remarks>
    /// A missing file is reported as an issue rather than thrown, matching the asset layer's rule that
    /// bad content never aborts a load. The node stays alive with whatever did load, so a scene keeps
    /// running while the author fixes the path.
    /// </remarks>
    /// <returns>True when a body was built and no error was reported.</returns>
    public bool LoadAssets()
    {
        var paths = new List<string>();
        foreach (var path in BodyAssetPaths)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                paths.Add(path);
            }
        }

        if (paths.Count == 0)
        {
            paths.Add(DefaultBodyAssetPath);
        }

        foreach (var path in WardrobeAssetPaths)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                paths.Add(path);
            }
        }

        var jsons = new List<string>(paths.Count);
        _issues.Clear();
        foreach (var path in paths)
        {
            if (TryReadText(path, out var json))
            {
                jsons.Add(json);
            }
            else
            {
                _issues.Add(new AssetIssue(AssetIssueSeverity.Error, "asset-file-missing",
                    $"Asset file '{path}' could not be read."));
            }
        }

        ResetModel();

        if (jsons.Count == 0)
        {
            ReportLoaded();
            return false;
        }

        var result = PaperDollAssets.LoadMany(jsons);
        _issues.AddRange(result.Issues);
        _body = result.Body;

        if (_body is not null)
        {
            _state = new CharacterState { BodyParams = _body.BodyParams };

            // The asset's own colours are laid over the defaults rather than replacing them: a body that
            // declares its skin and shading keeps the standard slots a garment may still reference, and
            // an asset with no palette section behaves exactly as before.
            _palette = CharacterPalette.CreateDefault();
            if (result.Palette is not null)
            {
                foreach (var (colorSlot, packedRgb) in result.Palette)
                {
                    _palette.Set(colorSlot, packedRgb);
                }
            }

            // The result's wardrobe is adopted rather than rebuilt: building it is what validated every
            // item against this body, and re-deriving it would discard exactly the work that detects a
            // garment naming a slot the body does not declare.
            if (result.Wardrobe is not null)
            {
                foreach (var item in result.Wardrobe.All)
                {
                    _wardrobe.Add(item);
                }
            }

            Resolve("load");
        }
        else
        {
            _resolution = null;
            QueueRedraw();
        }

        var succeeded = result.Succeeded && _body is not null;
        ReportLoaded();
        return succeeded;
    }

    /// <summary>Describes the issues from the most recent load, one per line.</summary>
    /// <returns>A report suitable for a log or an inspection panel, or an empty string when clean.</returns>
    public string DescribeIssues()
    {
        if (_issues.Count == 0)
        {
            return string.Empty;
        }

        var lines = new List<string>(_issues.Count);
        foreach (var issue in _issues)
        {
            lines.Add(issue.ToString());
        }

        // Spelled out because Godot also declares an Environment type, and the unqualified name is
        // ambiguous in every file that imports the engine namespace.
        return string.Join(System.Environment.NewLine, lines);
    }

    // ───────────────────────── editing ─────────────────────────

    /// <summary>Equips an item in a garment slot, replacing whatever was there.</summary>
    /// <param name="slotName">The garment slot name.</param>
    /// <param name="itemId">The item identifier.</param>
    /// <returns>True when the item exists and was equipped.</returns>
    public bool Equip(string slotName, string itemId)
    {
        if (_state is null || _wardrobe.Find(itemId) is not Renderable item
            || !string.Equals(item.SlotName, slotName, StringComparison.Ordinal))
        {
            return false;
        }

        _state.Equip(slotName, itemId);
        Resolve("equip");
        return true;
    }

    /// <summary>Removes whatever is equipped in a garment slot.</summary>
    /// <param name="slotName">The garment slot name.</param>
    /// <returns>True when something was equipped and has now been removed.</returns>
    public bool Unequip(string slotName)
    {
        if (_state is null || !_state.Unequip(slotName))
        {
            return false;
        }

        Resolve("equip");
        return true;
    }

    /// <summary>Chooses a body-part variant for a body slot.</summary>
    /// <param name="slotName">The body slot name.</param>
    /// <param name="renderableId">The variant identifier.</param>
    /// <returns>True when the variant exists and belongs to that slot.</returns>
    public bool SelectBodyVariant(string slotName, string renderableId)
    {
        if (_state is null || _body is null)
        {
            return false;
        }

        var variant = _body.FindRenderable(renderableId);
        if (variant is null || !string.Equals(variant.SlotName, slotName, StringComparison.Ordinal))
        {
            return false;
        }

        _state.SelectBodyVariant(slotName, renderableId);
        Resolve("load");
        return true;
    }

    /// <summary>Sets a body-shape slider, clamped to its declared range.</summary>
    /// <param name="paramName">The parameter name.</param>
    /// <param name="value">The requested value.</param>
    /// <returns>True when the parameter is declared and the value was stored.</returns>
    public bool SetBodyParam(string paramName, float value)
    {
        if (_state is null || !_state.BodyParams.Set(paramName, value))
        {
            return false;
        }

        Resolve("param");
        return true;
    }

    /// <summary>Sets a colour slot.</summary>
    /// <param name="colorSlot">The colour slot name.</param>
    /// <param name="packedRgb">The packed 0xRRGGBB colour.</param>
    public void SetColor(string colorSlot, int packedRgb)
    {
        _palette.Set(colorSlot, packedRgb);
        Resolve("palette");
    }

    /// <summary>
    /// Rotates the bone owning a joint, clamped to the joint's limits.
    /// </summary>
    /// <remarks>
    /// Rotations accumulate on the joint rather than replacing each other, which is what lets a caller
    /// drive several joints and pay for one solve per change.
    /// </remarks>
    /// <param name="jointName">The joint to rotate.</param>
    /// <param name="degrees">The rotation in degrees.</param>
    /// <returns>True when the joint exists and was rotated.</returns>
    public bool SetJointRotation(string jointName, float degrees)
    {
        if (_body is null || !_body.Skeleton.SetJointRotation(jointName, degrees))
        {
            return false;
        }

        Resolve("pose");
        return true;
    }

    /// <summary>Clears every pose, returning the doll to its bind pose.</summary>
    public void ResetPose()
    {
        _body?.Skeleton.ResetPose();
        Resolve("pose");
    }

    /// <summary>Lists the items that can be worn in a garment slot.</summary>
    /// <param name="slotName">The garment slot name.</param>
    /// <returns>The item identifiers, in load order.</returns>
    public IReadOnlyList<string> ItemsFor(string slotName)
    {
        var ids = new List<string>();
        foreach (var item in _wardrobe.ItemsFor(slotName))
        {
            ids.Add(item.Id);
        }

        return ids;
    }

    // ───────────────────────── picking ─────────────────────────

    /// <summary>
    /// Finds the topmost slot whose geometry contains a point given in control-local pixels.
    /// </summary>
    /// <remarks>
    /// The walk runs front to back, so a click on a sleeve selects the sleeve and not the torso
    /// underneath it, which is what the player sees. Covered entries are skipped because they are not
    /// drawn; a covered sleeve is still geometry, but it is not clickable.
    /// </remarks>
    /// <param name="position">A point in control-local pixel coordinates.</param>
    /// <returns>The slot name, or an empty string when the point hits nothing.</returns>
    public string PickSlot(Vector2 position)
    {
        var resolution = _resolution;
        if (resolution is null || _body is null)
        {
            return string.Empty;
        }

        var design = ToDesignSpace(position);
        for (var i = resolution.Entries.Count - 1; i >= 0; i--)
        {
            var entry = resolution.Entries[i];
            if (entry.Covered)
            {
                continue;
            }

            if (Geometry.ContainsPoint(entry.Renderable.Mesh.Deformed, design))
            {
                return entry.Renderable.SlotName;
            }
        }

        return string.Empty;
    }

    /// <summary>Maps a control-local pixel point into doll design space.</summary>
    /// <param name="position">A point in control-local pixel coordinates.</param>
    /// <returns>The corresponding design-space point.</returns>
    public Vec2 ToDesignSpace(Vector2 position)
    {
        if (_body is null)
        {
            return new Vec2(position.X, position.Y);
        }

        var fit = BuildViewFit();

        // An uninvertible fit means a degenerate surface; returning the raw point keeps picking total
        // rather than throwing inside an input handler.
        if (!fit.TryInvert(out var inverse))
        {
            return new Vec2(position.X, position.Y);
        }

        var mapped = inverse.MapPoint(position.X, position.Y);
        return new Vec2(mapped.X, mapped.Y);
    }

    /// <summary>Converts a packed 0xRRGGBB integer to a Godot colour.</summary>
    /// <param name="packedRgb">The packed colour.</param>
    /// <returns>The Godot colour.</returns>
    public static Color ToGodotColor(int packedRgb)
        => new(((packedRgb >> 16) & 0xFF) / 255f, ((packedRgb >> 8) & 0xFF) / 255f, (packedRgb & 0xFF) / 255f);

    // ───────────────────────── internals ─────────────────────────

    /// <summary>Discards the current model.</summary>
    /// <remarks>
    /// The wardrobe is cleared rather than replaced so that a reference handed out by
    /// <see cref="Wardrobe"/> stays valid across a reload; a caller that cached it would otherwise keep
    /// reading the previous asset's items.
    /// </remarks>
    private void ResetModel()
    {
        _wardrobe.Clear();
        _body = null;
        _state = null;
        _resolution = null;
        _palette = CharacterPalette.CreateDefault();
    }

    private void ReportLoaded()
    {
        EmitSignal(SignalName.AssetsLoaded, CountOf(AssetIssueSeverity.Error), CountOf(AssetIssueSeverity.Warning));
    }

    /// <summary>
    /// Solves the pose and rebuilds the draw list.
    /// </summary>
    /// <remarks>
    /// Solving every mesh here, before the outfit is assembled, keeps the renderer free of pose
    /// knowledge: a renderable is always drawn from already-solved geometry, so the same renderer
    /// works for a still doll and for an animated one that re-solves each frame.
    /// </remarks>
    /// <param name="reason">The change that triggered the resolve, forwarded to the signal.</param>
    private void Resolve(string reason)
    {
        RefreshSurfaceSize();

        if (_body is null || _state is null)
        {
            _resolution = null;
            QueueRedraw();
            return;
        }

        // Order matters: parameters drive bone locals, solving composes them into world transforms, and
        // only then can a vertex be skinned.
        _state.BodyParams.Apply(_body.Skeleton);
        _body.Skeleton.Solve();

        foreach (var renderable in _body.Renderables)
        {
            renderable.Mesh.Solve(_body.Skeleton);
        }

        foreach (var item in _wardrobe.All)
        {
            item.Mesh.Solve(_body.Skeleton);
        }

        _resolution = OutfitResolver.Resolve(_body, _wardrobe, _state);
        EmitSignal(SignalName.OutfitChanged, reason);
        QueueRedraw();
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        var resolution = _resolution;
        if (_body is null || resolution is null || _surfaceSize.X <= 0 || _surfaceSize.Y <= 0)
        {
            return;
        }

        var surface = EnsureSurface();
        var canvas = surface?.Canvas;
        if (canvas is null)
        {
            return;
        }

        var style = new CharacterStyle
        {
            Background = BackgroundColor.ToSkColor(),
            PaintBackground = PaintBackground,
            OutlineEnabled = OutlineEnabled,
            OutlineWidth = OutlineWidth,
        };

        var fit = BuildDrawFit();

        CharacterRenderer.Draw(canvas, resolution, _palette.AsReadOnly(), fit, style);
        surface!.UpdateTexture();

        // Presented into exactly the control's own rectangle, which is what makes supersampling a pure
        // quality knob: the surface is a multiple of the control's size, so blitting it at its natural
        // size would draw the doll that many times too large and shifted out of its own rectangle -
        // and because a Control does not clip by default, the overflow would simply spill over the rest
        // of the page instead of looking like a bug.
        DrawTextureRect(surface, new Rect2(Vector2.Zero, Size), tile: false);
    }

    /// <inheritdoc/>
    public override void _GuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp } up:
                ZoomAt(up.Position, ZoomStep);
                AcceptEvent();
                return;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown } down:
                ZoomAt(down.Position, 1f / ZoomStep);
                AcceptEvent();
                return;

            case InputEventMouseButton { ButtonIndex: MouseButton.Middle } middle:
                // Held to pan, released to stop; the motion events arrive in between.
                _panning = middle.Pressed;
                AcceptEvent();
                return;

            case InputEventMouseMotion motion when _panning:
                PanBy(motion.Relative);
                AcceptEvent();
                return;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click:
                EmitSignal(SignalName.SlotPicked, PickSlot(click.Position));
                AcceptEvent();
                return;
        }
    }

    // ───────────────────────── the view ─────────────────────────

    /// <summary>
    /// Moves the view by a delta in control pixels, the way a drag does.
    /// </summary>
    /// <param name="delta">The drag delta.</param>
    public void PanBy(Vector2 delta) => ViewOffset += delta;

    /// <summary>
    /// Zooms about a point in control pixels, so whatever is under the cursor stays under it.
    /// </summary>
    /// <remarks>
    /// Anchored at the cursor rather than at the centre of the control: zooming about the centre makes
    /// the thing being examined slide away at exactly the moment it is being examined.
    /// </remarks>
    /// <param name="anchor">The point to keep still, in control pixels.</param>
    /// <param name="factor">The scale multiplier.</param>
    public void ZoomAt(Vector2 anchor, float factor)
    {
        var previous = ViewScale;
        var target = Math.Clamp(previous * factor, MinViewScale, MaxViewScale);
        if (MathF.Abs(target - previous) < 1e-4f)
        {
            return;
        }

        // Keeping the anchor still means moving the offset in the same proportion the scale grew:
        // (anchor - offset) / scale has to be unchanged.
        ViewOffset = anchor - ((anchor - ViewOffset) * (target / previous));
        ViewScale = target;
    }

    /// <summary>Returns the view to its configured fit.</summary>
    public void ResetView()
    {
        ViewOffset = Vector2.Zero;
        ViewScale = 1f;
    }

    /// <summary>
    /// Maps a design-space point into control-local pixels, through the current view.
    /// </summary>
    /// <remarks>
    /// The exact inverse of <see cref="ToDesignSpace"/>, and public for the same reason it is: a caller
    /// that wants to point at a part has to be able to compute where that part is on screen without
    /// rebuilding the fit, because rebuilding it is how the two spaces drift apart.
    /// </remarks>
    /// <param name="design">The design-space point.</param>
    /// <returns>The control-local pixel, or the point unchanged when nothing is loaded.</returns>
    public Vector2 ToControlSpace(Vec2 design)
    {
        if (_body is null)
        {
            return new Vector2(design.X, design.Y);
        }

        var mapped = BuildViewFit().MapPoint(design.X, design.Y);
        return new Vector2(mapped.X, mapped.Y);
    }

    /// <summary>
    /// The design-space to control-pixel transform: the fit, then the view's zoom and pan.
    /// </summary>
    /// <remarks>
    /// Expressed in <b>control</b> pixels rather than surface pixels, because that is the space input
    /// arrives in. The drawing path multiplies it by the supersample factor, so hit testing and drawing
    /// agree at any supersample setting; the earlier version built the fit from the surface size and
    /// then inverted a control-space point, which is out by exactly that factor.
    /// </remarks>
    private SKMatrix BuildViewFit()
    {
        if (_body is null)
        {
            return SKMatrix.CreateIdentity();
        }

        var width = Math.Max(1, (int)MathF.Round(Size.X));
        var height = Math.Max(1, (int)MathF.Round(Size.Y));
        var fit = CharacterRenderer.BuildFitTransform(
            Fit, width, height, _body.DesignWidth, _body.DesignHeight);
        var view = SKMatrix.CreateScaleTranslation(ViewScale, ViewScale, ViewOffset.X, ViewOffset.Y);
        return view.PreConcat(fit);
    }

    /// <summary>The transform the drawing path needs: the view fit, scaled up to the surface.</summary>
    private SKMatrix BuildDrawFit()
    {
        var supersample = Math.Clamp(Supersample, 1, 4);
        return SKMatrix.CreateScale(supersample, supersample).PreConcat(BuildViewFit());
    }

    /// <summary>Recomputes the pixel size the doll is rasterised at.</summary>
    private void RefreshSurfaceSize()
    {
        var factor = Math.Clamp(Supersample, 1, 4);
        _surfaceSize = new Vector2I(
            Math.Max(1, (int)MathF.Round(Size.X) * factor),
            Math.Max(1, (int)MathF.Round(Size.Y) * factor));
    }

    /// <summary>Returns the Skia surface, creating or resizing it to match the control.</summary>
    /// <returns>The surface, or null when it could not be created.</returns>
    private SkiaCanvasTexture2D? EnsureSurface()
    {
        if (_skiaTexture is null)
        {
            _skiaTexture = new SkiaCanvasTexture2D(_surfaceSize.X, _surfaceSize.Y);
            return _skiaTexture;
        }

        if (_skiaTexture.Width != _surfaceSize.X || _skiaTexture.Height != _surfaceSize.Y)
        {
            // Resized in place rather than recreated: recreating would drop the GPU resources and force
            // a full re-upload on every frame of a window drag.
            _skiaTexture.Resize(_surfaceSize.X, _surfaceSize.Y);
        }

        return _skiaTexture;
    }

    private void ReleaseSurface()
    {
        if (_skiaTexture is null)
        {
            return;
        }

        _skiaTexture.ReleaseResources();
        if (GodotObject.IsInstanceValid(_skiaTexture))
        {
            _skiaTexture.Dispose();
        }

        _skiaTexture = null;
    }

    private int CountOf(AssetIssueSeverity severity)
    {
        var count = 0;
        foreach (var issue in _issues)
        {
            if (issue.Severity == severity)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Reads a text file through Godot, accepting both <c>res://</c> and absolute paths.</summary>
    /// <param name="path">The path to read.</param>
    /// <param name="text">Receives the file contents.</param>
    /// <returns>True when the file exists and was read.</returns>
    private static bool TryReadText(string path, out string text)
    {
        text = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !FileAccess.FileExists(path))
        {
            return false;
        }

        using var handle = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (handle is null)
        {
            return false;
        }

        text = handle.GetAsText();
        return true;
    }
}
