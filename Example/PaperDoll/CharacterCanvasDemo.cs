using System;
using System.Collections.Generic;
using Godot;
using GodotNodeExtension.Component.PaperDoll;
using GodotNodeExtension.Component.PaperDoll.Assets;
using GodotNodeExtension.Component.PaperDoll.Model;
using GodotNodeExtension.Component.PaperDoll.Render;

namespace GodotNodeExtension.Examples.PaperDoll;

/// <summary>
/// Drives the PaperDoll example page: everything the asset can wear or shape becomes a control, and
/// every edit is forwarded to the canvas.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing here is hard-coded to the sample asset.</b> The garment slots, the variant picker, the
/// slider ranges and the joints all come from <see cref="CharacterCanvas.Body"/> and
/// <see cref="CharacterCanvas.Wardrobe"/>, so pointing the scene at a different doll asset
/// re-populates the whole page. A page that named its own slots would keep looking correct after the
/// asset changed underneath it, and would stop demonstrating the format.
/// </para>
/// <para>
/// <b>Why some controls are built in code.</b> The scene owns the structure - the canvas, the panel,
/// the reset button, the colour pickers, the containers - and that is all wired through
/// <c>[Export]</c> in <c>MaleReferenceDemo.tscn</c>. How many garment pickers and shape sliders exist
/// is not a layout decision: it is however many slots and parameters the loaded asset declares. Those
/// rows are content generated from data, which is the case where building nodes in code is the correct
/// answer rather than a shortcut.
/// </para>
/// </remarks>
public partial class CharacterCanvasDemo : MarginContainer
{
    private const string NoItemLabel = "(none)";

    /// <summary>The doll surface this page drives.</summary>
    [Export]
    public CharacterCanvas Canvas { get; set; } = null!;

    /// <summary>
    /// Chooses which base body is worn.
    /// </summary>
    /// <remarks>
    /// Switching this is the page's demonstration of the component's central claim: the clothes stay
    /// on. The wardrobe is a separate file, so a new body is loaded from the same asset directory and
    /// every garment that names a slot the new body also declares is put straight back on.
    /// </remarks>
    [Export]
    public OptionButton BodyOption { get; set; } = null!;

    /// <summary>Receives one labelled dress-up picker per garment slot the asset declares.</summary>
    [Export]
    public VBoxContainer GarmentList { get; set; } = null!;

    /// <summary>Receives one picker per body slot that declares more than one variant.</summary>
    [Export]
    public VBoxContainer VariantList { get; set; } = null!;

    /// <summary>Receives one slider per body-shape parameter the asset declares.</summary>
    [Export]
    public VBoxContainer ShapeList { get; set; } = null!;

    /// <summary>Receives one slider per movable joint the asset declares.</summary>
    [Export]
    public VBoxContainer PoseList { get; set; } = null!;

    /// <summary>Sets the shared garment colour.</summary>
    [Export]
    public ColorPickerButton GarmentColor { get; set; } = null!;

    /// <summary>Sets the skin colour.</summary>
    [Export]
    public ColorPickerButton SkinColor { get; set; } = null!;

    /// <summary>Returns every slider and joint to the asset's defaults.</summary>
    [Export]
    public Button ResetButton { get; set; } = null!;

    /// <summary>Reports what loaded, what is under the cursor, and every asset problem found.</summary>
    [Export]
    public RichTextLabel StatusLabel { get; set; } = null!;

    /// <summary>Shows why the draw list was last rebuilt, straight from the canvas signal.</summary>
    [Export]
    public Label OutfitLabel { get; set; } = null!;

    /// <summary>Chooses how the design space is fitted to the surface.</summary>
    [Export]
    public OptionButton FitOption { get; set; } = null!;

    /// <summary>Body parameters that got a slider, with the slider, so a reset can put both back.</summary>
    private readonly List<(HSlider Slider, BodyParamDef Definition)> _shapeRows = [];

    /// <summary>
    /// The rotation already pushed for each pose slider, keyed by the joint it drives.
    /// </summary>
    /// <remarks>
    /// <see cref="CharacterCanvas.SetJointRotation"/> accumulates, which is what lets one call pose a
    /// whole chain and pay for a single solve. A slider therefore has to send the <i>change</i>, not the
    /// absolute value: sending the value would make every drag step compound and fling the limb away.
    /// </remarks>
    private readonly Dictionary<string, float> _appliedRotation = new(StringComparer.Ordinal);

    /// <summary>
    /// Every asset file in the example directory that loads as a base body, in ordinal file order.
    /// </summary>
    /// <remarks>
    /// Discovered by loading each file and keeping the ones that produce a body, rather than by a list
    /// written here. A hard-coded list would keep offering a body that had been renamed or broken, which
    /// is exactly the kind of staleness the rest of this page avoids.
    /// </remarks>
    private readonly List<(string Path, string Name)> _bodies = [];

    /// <summary>Set while the body picker is being repopulated, so its own signal does not re-enter.</summary>
    private bool _syncingBodyOption;

    /// <inheritdoc/>
    public override void _Ready()
    {
        // The required references are checked together: a missing container would otherwise fail with a
        // null dereference somewhere inside the construction below, which says nothing about the scene
        // being wired incorrectly.
        if (Canvas is null || GarmentList is null || VariantList is null || ShapeList is null
            || PoseList is null || StatusLabel is null)
        {
            GD.PushError(
                "CharacterCanvasDemo: the scene is missing one of its exported node references. " +
                "CharacterCanvas, GarmentList, VariantList, ShapeList, PoseList and StatusLabel are required.");
            return;
        }

        // The canvas is a child node, so its own _Ready has already loaded the assets by the time this
        // one runs: Godot readies children before their parent.
        if (Canvas.Body is null)
        {
            StatusLabel.Text = "[color=#c04040]No doll asset loaded.[/color]\n" + Canvas.DescribeIssues();
            return;
        }

        BuildFitOption();
        BuildBodyOption();
        BuildPanel();
        WireColors();

        if (ResetButton is not null)
        {
            ResetButton.Pressed += OnResetPressed;
        }

        Canvas.SlotPicked += OnSlotPicked;
        Canvas.OutfitChanged += OnOutfitChanged;

        ReportAssets();
    }

    /// <summary>Rebuilds every control whose existence depends on the loaded asset.</summary>
    /// <remarks>
    /// Called on first load and again after a body swap, because a different body can declare a
    /// different number of garment slots, parameters and joints. Building these once in <c>_Ready</c>
    /// would leave the panel describing the body it used to have.
    /// </remarks>
    private void BuildPanel()
    {
        // The rows are destroyed before the new ones are built: the panel must never briefly hold both
        // sets, which would double every control and leave two pickers wired to the same slot.
        ClearChildren(GarmentList);
        ClearChildren(VariantList);
        ClearChildren(ShapeList);
        ClearChildren(PoseList);

        _shapeRows.Clear();
        _appliedRotation.Clear();

        BuildGarmentPickers();
        BuildVariantPickers();
        BuildShapeSliders();
        BuildPoseSliders();
    }

    /// <summary>Removes and destroys a container's rows.</summary>
    /// <remarks>
    /// <para>
    /// Freed synchronously rather than through <c>QueueFree()</c>. Deferred deletion happens at the end
    /// of a frame, so a caller that rebuilds and immediately inspects the panel - the test harness, or a
    /// script that swaps bodies headlessly - still sees the old rows as live nodes.
    /// </para>
    /// <para>
    /// This is safe because a rebuild is only ever triggered from controls that live <i>outside</i> these
    /// containers (the body picker and the reset button, both wired in the scene). Freeing a node from
    /// inside its own signal handler would be the case that needs the deferred form, and nothing here
    /// does that.
    /// </para>
    /// </remarks>
    private static void ClearChildren(Node container)
    {
        foreach (var child in container.GetChildren())
        {
            container.RemoveChild(child);
            child.Free();
        }
    }

    // ───────────────────────── construction ─────────────────────────

    private void BuildFitOption()
    {
        if (FitOption is null)
        {
            return;
        }

        foreach (var mode in new[] { FitMode.ShowAll, FitMode.Cover, FitMode.None })
        {
            FitOption.AddItem(mode.ToString());
        }

        FitOption.Selected = 0;
        FitOption.ItemSelected += index => Canvas.Fit = (FitMode)index;
    }

    /// <summary>Lists the asset files that load as a base body, and lets one be chosen.</summary>
    private void BuildBodyOption()
    {
        if (BodyOption is null)
        {
            return;
        }

        foreach (var file in FilesInAssetDirectory())
        {
            using var handle = FileAccess.Open(file, FileAccess.ModeFlags.Read);
            if (handle is null)
            {
                continue;
            }

            var result = PaperDollAssets.Load(handle.GetAsText());
            if (result.Body is null)
            {
                // A wardrobe file has no body, which is how it is told apart from a body file here.
                continue;
            }

            _bodies.Add((file, result.Body.Name));
        }

        BodyOption.Clear();
        foreach (var (_, name) in _bodies)
        {
            BodyOption.AddItem(name);
        }

        // The body the canvas was configured with may not be the first file on disk, so the selection
        // has to be restored by path rather than assumed.
        SelectCurrentBody();
        BodyOption.ItemSelected += index => SwapBody((int)index);
    }

    /// <summary>Every <c>.json</c> file next to the configured body asset, in ordinal order.</summary>
    private List<string> FilesInAssetDirectory()
    {
        var files = new List<string>();
        var configured = Canvas.BodyAssetPaths.Count > 0 ? Canvas.BodyAssetPaths[0] : string.Empty;
        var directory = configured.GetBaseDir();
        if (string.IsNullOrEmpty(directory))
        {
            return files;
        }

        using var dir = DirAccess.Open(directory);
        if (dir is null)
        {
            return files;
        }

        foreach (var file in dir.GetFiles())
        {
            if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                files.Add($"{directory}/{file}");
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    /// <summary>Selects the entry matching the body the canvas currently has loaded.</summary>
    private void SelectCurrentBody()
    {
        if (BodyOption is null)
        {
            return;
        }

        var current = Canvas.Body?.Name;
        var selected = 0;
        for (var i = 0; i < _bodies.Count; i++)
        {
            if (string.Equals(_bodies[i].Name, current, StringComparison.Ordinal))
            {
                selected = i;
                break;
            }
        }

        _syncingBodyOption = true;
        BodyOption.Selected = selected;
        _syncingBodyOption = false;
    }

    /// <summary>
    /// Loads another base body while keeping the outfit, the palette and the body shape.
    /// </summary>
    /// <remarks>
    /// Keeping the outfit is the point: it is what shows the wardrobe is bound to a slot contract
    /// rather than to one body's art. A garment whose slot the new body does not declare is dropped by
    /// <c>Equip</c> rather than left dangling, so the result is always consistent with what is drawn.
    /// </remarks>
    private void SwapBody(int index)
    {
        if (_syncingBodyOption || index < 0 || index >= _bodies.Count || Canvas.State is null)
        {
            return;
        }

        var outfit = new List<(string Slot, string Item)>();
        foreach (var slotName in Canvas.State.OccupiedGarmentSlots())
        {
            var itemId = Canvas.State.GetEquipped(slotName);
            if (itemId is not null)
            {
                outfit.Add((slotName, itemId));
            }
        }

        var shape = new List<(string Name, float Value)>();
        foreach (var definition in Canvas.Body!.BodyParams.Definitions)
        {
            shape.Add((definition.Name, Canvas.Body.BodyParams.Get(definition.Name)));
        }

        // The palette goes with the outfit: loading another body replaces the palette with the
        // defaults, and leaving the colour pickers showing the old values would make the page lie about
        // what it is drawing.
        var palette = new List<(string Slot, int Color)>();
        foreach (var colorSlot in Canvas.Palette.Slots())
        {
            palette.Add((colorSlot, Canvas.Palette.Get(colorSlot)));
        }

        var path = _bodies[index].Path;
        Canvas.BodyAssetPaths = [path];
        if (!Canvas.LoadAssets())
        {
            StatusLabel.Text = $"[color=#c04040]{path} did not load.[/color]\n" + Canvas.DescribeIssues();
            return;
        }

        foreach (var (slotName, itemId) in outfit)
        {
            Canvas.Equip(slotName, itemId);
        }

        foreach (var (name, value) in shape)
        {
            Canvas.SetBodyParam(name, value);
        }

        foreach (var (colorSlot, color) in palette)
        {
            Canvas.SetColor(colorSlot, color);
        }

        BuildPanel();
        SelectCurrentBody();
        ReportAssets();
    }

    /// <summary>Builds one dress-up picker per garment slot the asset declares.</summary>
    private void BuildGarmentPickers()
    {
        var slots = new List<string>();
        foreach (var slot in Canvas.Body!.Slots)
        {
            if (slot.Kind == SlotKind.Garment)
            {
                slots.Add(slot.Name);
            }
        }

        slots.Sort(StringComparer.Ordinal);

        foreach (var slotName in slots)
        {
            var picker = new OptionButton
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };

            picker.AddItem(NoItemLabel);
            foreach (var itemId in Canvas.ItemsFor(slotName))
            {
                picker.AddItem(itemId);
            }

            // The picker is set from the state rather than to "(none)", because a rebuild happens after
            // a body swap with the outfit already put back on: showing an empty slot next to a doll
            // wearing the garment is the page contradicting itself.
            picker.Selected = IndexOfItem(picker, Canvas.State?.GetEquipped(slotName));
            picker.ItemSelected += index => OnGarmentSelected(slotName, picker, (int)index);

            AddLabelledRow(GarmentList, slotName, picker);
        }
    }

    /// <summary>The picker index of an item identifier, or 0 for "(none)" when it is not listed.</summary>
    private static int IndexOfItem(OptionButton picker, string? itemId)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            return 0;
        }

        for (var i = 1; i < picker.ItemCount; i++)
        {
            if (string.Equals(picker.GetItemText(i), itemId, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>
    /// Builds a variant picker for every body slot that offers alternatives.
    /// </summary>
    /// <remarks>
    /// Only slots with more than one variant are listed. A body slot with a single variant is not a
    /// choice, and showing a picker with one entry would suggest the page could do something it cannot.
    /// </remarks>
    private void BuildVariantPickers()
    {
        var body = Canvas.Body!;
        var slots = new List<string>();
        foreach (var slot in body.Slots)
        {
            if (slot.Kind == SlotKind.Body && slot.Mode == SlotMode.Exclusive
                && body.VariantsOf(slot.Name).Count > 1)
            {
                slots.Add(slot.Name);
            }
        }

        slots.Sort(StringComparer.Ordinal);

        foreach (var slotName in slots)
        {
            var variants = body.VariantsOf(slotName);
            var picker = new OptionButton
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };

            foreach (var variant in variants)
            {
                picker.AddItem(variant.Id);
            }

            var selected = Canvas.State?.GetBodyVariant(slotName) ?? body.DefaultVariantOf(slotName)?.Id;
            picker.Selected = selected is null ? 0 : Math.Max(0, IndexOf(variants, selected));
            picker.ItemSelected += index =>
            {
                if (index >= 0 && index < variants.Count)
                {
                    Canvas.SelectBodyVariant(slotName, variants[(int)index].Id);
                }
            };

            AddLabelledRow(VariantList, slotName, picker);
        }

        if (slots.Count == 0)
        {
            AddHint(VariantList, "This asset declares no alternative body parts.");
        }
    }

    /// <summary>Builds one slider per declared body-shape parameter, in name order.</summary>
    private void BuildShapeSliders()
    {
        var definitions = new List<BodyParamDef>(Canvas.Body!.BodyParams.Definitions);
        definitions.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));

        foreach (var definition in definitions)
        {
            // The slider starts at the value the model actually holds, not at the declared default:
            // a rebuild after a body swap happens with the shape already restored, and a slider parked
            // at the default would show a shape the doll is not wearing.
            var slider = new HSlider
            {
                MinValue = definition.Min,
                MaxValue = definition.Max,
                Step = (definition.Max - definition.Min) / 100.0,
                Value = Canvas.Body!.BodyParams.Get(definition.Name),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };

            var name = definition.Name;
            slider.ValueChanged += value => Canvas.SetBodyParam(name, (float)value);

            AddLabelledRow(ShapeList, definition.Name, slider);
            _shapeRows.Add((slider, definition));
        }

        if (definitions.Count == 0)
        {
            AddHint(ShapeList, "This asset declares no body-shape parameters.");
        }
    }

    /// <summary>
    /// Builds one slider per movable joint, and drives the mirrored joint on the opposite side with
    /// it when the asset declares one.
    /// </summary>
    /// <remarks>
    /// Mirroring by name is what makes a single "arms" slider move both arms. The rule is the asset
    /// format's own side-token convention, reused here through <see cref="MirrorExpander.FlipName"/>,
    /// so a joint named <c>shoulder.L</c> finds <c>shoulder.R</c> and a centre-line joint such as
    /// <c>neck.base</c> simply has no twin to move.
    /// </remarks>
    private void BuildPoseSliders()
    {
        var skeleton = Canvas.Body!.Skeleton;
        var joints = new List<string>();
        foreach (var joint in skeleton.Joints)
        {
            if (joint.Dof != JointDof.Fixed)
            {
                joints.Add(joint.Name);
            }
        }

        joints.Sort(StringComparer.Ordinal);

        foreach (var jointName in joints)
        {
            var joint = skeleton.FindJoint(jointName)!;
            var twin = Skeleton.MirrorJointName(jointName);
            var hasTwin = !string.Equals(twin, jointName, StringComparison.Ordinal)
                && skeleton.FindJoint(twin) is not null;

            // One slider per mirrored pair. The left joint drives both, so building a slider for the
            // right one as well would put two controls on the same pair: they would hold different
            // numbers for the same limbs and fight over them as soon as either was touched.
            if (hasTwin && string.CompareOrdinal(twin, jointName) < 0)
            {
                continue;
            }

            var slider = new HSlider
            {
                MinValue = joint.MinDegrees,
                MaxValue = joint.MaxDegrees,
                Step = 1.0,
                Value = 0.0,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };

            slider.ValueChanged += value => OnPoseSliderChanged(jointName, (float)value);

            AddLabelledRow(PoseList, hasTwin ? $"{jointName} + {twin}" : jointName, slider);
            _appliedRotation[jointName] = 0f;
            if (hasTwin)
            {
                // Registered as well, because the slider drives the twin too and the delta it sends has
                // to be measured against what that joint already received.
                _appliedRotation[twin] = 0f;
            }
        }

        if (joints.Count == 0)
        {
            AddHint(PoseList, "This asset declares no movable joints.");
        }
    }

    private void WireColors()
    {
        if (GarmentColor is not null)
        {
            GarmentColor.Color = CharacterCanvas.ToGodotColor(Canvas.Palette.Get("main"));
            GarmentColor.ColorChanged += color => Canvas.SetColor("main", ToPacked(color));
        }

        if (SkinColor is not null)
        {
            SkinColor.Color = CharacterCanvas.ToGodotColor(Canvas.Palette.Get("skin"));
            SkinColor.ColorChanged += color => Canvas.SetColor("skin", ToPacked(color));
        }
    }

    // ───────────────────────── handlers ─────────────────────────

    private void OnGarmentSelected(string slotName, OptionButton picker, int index)
    {
        if (index <= 0)
        {
            Canvas.Unequip(slotName);
            return;
        }

        var itemId = picker.GetItemText(index);
        if (!Canvas.Equip(slotName, itemId))
        {
            GD.PushWarning($"CharacterCanvasDemo: could not equip '{itemId}' in '{slotName}'.");
        }
    }

    private void OnPoseSliderChanged(string jointName, float degrees)
    {
        if (!_appliedRotation.TryGetValue(jointName, out var applied))
        {
            return;
        }

        var delta = degrees - applied;
        _appliedRotation[jointName] = degrees;
        Canvas.SetJointRotation(jointName, delta);

        // The mirror takes the opposite sign: the two sides' limits are mirrored too, so the same sign
        // would be rejected by one of them and leave that limb straight.
        var twin = Skeleton.MirrorJointName(jointName);
        if (_appliedRotation.ContainsKey(twin))
        {
            _appliedRotation[twin] = -degrees;
            Canvas.SetJointRotation(twin, -delta);
        }
    }

    private void OnResetPressed()
    {
        Canvas.ResetPose();

        foreach (var jointName in new List<string>(_appliedRotation.Keys))
        {
            _appliedRotation[jointName] = 0f;
        }

        foreach (var (slider, definition) in _shapeRows)
        {
            // The slider is moved without a signal and the value is pushed once: going through the
            // signal would ask the canvas to rebuild twice for one reset, and the point of moving the
            // slider at all is that the page cannot end up showing a value the model does not hold.
            slider.SetValueNoSignal(definition.Default);
            Canvas.SetBodyParam(definition.Name, definition.Default);
        }
    }

    private void OnSlotPicked(string slotName)
    {
        StatusLabel.Text = string.IsNullOrEmpty(slotName)
            ? "Picked: (nothing) - click the doll"
            : $"Picked: [b]{slotName}[/b]";
    }

    private void OnOutfitChanged(string reason)
    {
        if (OutfitLabel is not null)
        {
            OutfitLabel.Text = $"last rebuild: {reason}";
        }
    }

    /// <summary>Reports what loaded and everything wrong with it.</summary>
    private void ReportAssets()
    {
        var body = Canvas.Body!;
        var text = $"Body: [b]{body.Name}[/b]  ({body.Skeleton.Bones.Count} bones, " +
            $"{body.Skeleton.Joints.Count} joints)\n" +
            $"Slots: {body.Slots.Count}   Items: {Canvas.Wardrobe.All.Count}";

        var issues = Canvas.DescribeIssues();
        if (!string.IsNullOrEmpty(issues))
        {
            text += $"\n\n[color=#c04040]{issues}[/color]";
        }

        StatusLabel.Text = text;
    }

    // ───────────────────────── row helpers ─────────────────────────

    /// <summary>Adds a caption above a control, so a data-driven row says what it drives.</summary>
    /// <param name="parent">The container to fill.</param>
    /// <param name="caption">The name of the slot, parameter or joint.</param>
    /// <param name="control">The control to place under the caption.</param>
    private static void AddLabelledRow(Container parent, string caption, Control control)
    {
        var row = new VBoxContainer();
        row.AddChild(new Label { Text = caption, TooltipText = caption });
        row.AddChild(control);
        parent.AddChild(row);
    }

    private static void AddHint(Container parent, string text)
        => parent.AddChild(new Label { Text = text, Modulate = new Color(1f, 1f, 1f, 0.6f) });

    private static int IndexOf(IReadOnlyList<Renderable> renderables, string id)
    {
        for (var i = 0; i < renderables.Count; i++)
        {
            if (string.Equals(renderables[i].Id, id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>Packs a Godot colour into the 0xRRGGBB integer the palette stores.</summary>
    /// <param name="color">The colour to pack.</param>
    /// <returns>The packed colour.</returns>
    private static int ToPacked(Color color)
        => ((int)MathF.Round(color.R * 255f) << 16)
        | ((int)MathF.Round(color.G * 255f) << 8)
        | (int)MathF.Round(color.B * 255f);
}
