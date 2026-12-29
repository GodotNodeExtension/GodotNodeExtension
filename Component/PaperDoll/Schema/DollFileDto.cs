using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace GodotNodeExtension.Component.PaperDoll.Schema;

/// <summary>
/// The on-disk representation of a doll asset: a base body and/or a batch of wearable items.
/// </summary>
/// <remarks>
/// <para>
/// One file may carry a body, items, or both. Small projects keep everything in a single file; a
/// larger wardrobe splits into one file per collection and the loader merges them. Nothing in the
/// format depends on which choice was made, so a project can start unified and split later without
/// touching a single identifier.
/// </para>
/// <para>
/// Every cross-reference in the format is a <b>name</b>, never an index or a frame number. Frames are
/// how the source assets happened to be laid out; a saved character that recorded "hair frame 37"
/// would silently become a different hairstyle the moment an artist inserted a variant.
/// </para>
/// </remarks>
public sealed class DollFileDto
{
    /// <summary>The format version. A file declaring a newer version is refused rather than misread.</summary>
    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; set; } = 1;

    /// <summary>A human-readable asset name, used in validation messages.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "Doll";

    /// <summary>The base body, or null for a file that only adds garments.</summary>
    [JsonPropertyName("body")]
    public BodyDto? Body { get; set; }

    /// <summary>Wearable items contributed by this file.</summary>
    [JsonPropertyName("items")]
    public List<GarmentDto> Items { get; set; } = [];

    /// <summary>
    /// Default colours for the colour slots this file's art references, as <c>"#rrggbb"</c>.
    /// </summary>
    /// <remarks>
    /// An asset that names a colour slot without saying what colour it is has to be drawn in whatever
    /// the caller's palette happens to hold, which for an imported figure means a body drawn in the
    /// fallback grey until somebody sets every slot by hand. Declaring the colours here is what makes an
    /// asset look like its source out of the box while staying fully recolourable.
    /// </remarks>
    [JsonPropertyName("palette")]
    public List<ColorSlotDto> Palette { get; set; } = [];
}

/// <summary>One colour slot's default colour.</summary>
public sealed class ColorSlotDto
{
    /// <summary>The colour slot name, matching the names used by the art's <c>colorSlots</c>.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The colour as <c>"#rrggbb"</c>. An unparsable value is reported and skipped.</summary>
    [JsonPropertyName("color")]
    public string Color { get; set; } = "#ffffff";
}

/// <summary>A bone in the rest pose.</summary>
public sealed class BoneDto
{
    /// <summary>The bone name, unique within the file. Every other reference uses this string.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The parent bone name, or null for the single root bone.</summary>
    [JsonPropertyName("parent")]
    public string? Parent { get; set; }

    /// <summary>The head position in design space, as <c>[x, y]</c>.</summary>
    [JsonPropertyName("head")]
    public List<float> Head { get; set; } = [0f, 0f];

    /// <summary>The tail position in design space, as <c>[x, y]</c>.</summary>
    [JsonPropertyName("tail")]
    public List<float> Tail { get; set; } = [0f, 1f];

    /// <summary>Whether body-shape sliders may drive this bone. See <c>bodyParams</c>.</summary>
    [JsonPropertyName("deformer")]
    public bool Deformer { get; set; }
}

/// <summary>A named anchor on the skeleton that garments attach to and seams align to.</summary>
public sealed class JointDto
{
    /// <summary>The joint name, unique within the file.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The bone the joint rotates.</summary>
    [JsonPropertyName("bone")]
    public string Bone { get; set; } = string.Empty;

    /// <summary>The joint position in the rest pose, as <c>[x, y]</c>.</summary>
    [JsonPropertyName("at")]
    public List<float> At { get; set; } = [0f, 0f];

    /// <summary>One of <c>fixed</c>, <c>hinge</c> or <c>all</c>.</summary>
    [JsonPropertyName("dof")]
    public string Dof { get; set; } = "all";

    /// <summary>Lower rotation limit in degrees.</summary>
    [JsonPropertyName("min")]
    public float Min { get; set; } = -180f;

    /// <summary>Upper rotation limit in degrees.</summary>
    [JsonPropertyName("max")]
    public float Max { get; set; } = 180f;
}

/// <summary>One body-shape slider.</summary>
public sealed class BodyParamDto
{
    /// <summary>The parameter name, referenced by <see cref="BodyParamRuleDto.Param"/>.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The smallest slider value.</summary>
    [JsonPropertyName("min")]
    public float Min { get; set; }

    /// <summary>The largest slider value.</summary>
    [JsonPropertyName("max")]
    public float Max { get; set; } = 1f;

    /// <summary>The value used when the parameter is unset.</summary>
    [JsonPropertyName("default")]
    public float Default { get; set; }
}

/// <summary>How a body parameter changes a bone.</summary>
public sealed class BodyParamRuleDto
{
    /// <summary>The parameter that drives the rule.</summary>
    [JsonPropertyName("param")]
    public string Param { get; set; } = string.Empty;

    /// <summary>The bone the rule changes.</summary>
    [JsonPropertyName("bone")]
    public string Bone { get; set; } = string.Empty;

    /// <summary>One of <c>scaleX</c>, <c>scaleY</c>, <c>scale</c>, <c>translateX</c>, <c>translateY</c>.</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "scaleX";

    /// <summary>The transform value at the parameter's minimum.</summary>
    [JsonPropertyName("atMin")]
    public float AtMin { get; set; } = 1f;

    /// <summary>The transform value at the parameter's maximum.</summary>
    [JsonPropertyName("atMax")]
    public float AtMax { get; set; } = 1f;
}

/// <summary>A flat polygon outline in the rest pose.</summary>
/// <remarks>
/// Outlines are stored as polylines, not as Bézier curves, because skinning needs vertices: a curve
/// segment cannot carry a weight. Flattening happens at import time so the runtime never has to
/// resolve curves on the hot path, and the file stays a plain list of points.
/// </remarks>
public sealed class OutlineDto
{
    /// <summary>
    /// Flat coordinate pairs: <c>[x0, y0, x1, y1, …]</c>. A flat array rather than a list of pairs
    /// because these arrays dominate file size and this form is roughly half the text.
    /// </summary>
    [JsonPropertyName("points")]
    public List<float> Points { get; set; } = [];

    /// <summary>True for a closed polygon, false for an open strip.</summary>
    [JsonPropertyName("closed")]
    public bool Closed { get; set; } = true;
}

/// <summary>Per-vertex skin weights supplied by the author instead of derived automatically.</summary>
/// <remarks>
/// Only needed where the automatic binder is wrong: a seam that must stay locked to one bone, or a
/// hard accessory. Leaving it out is the normal case, and the automatic path is what makes a
/// hand-written asset possible at all.
/// </remarks>
public sealed class WeightsDto
{
    /// <summary>
    /// One entry per vertex, listing the bones that influence it. Entries are parallel to
    /// <see cref="Weights"/>: <c>[["foreArm", "hand"], ["hand"], ...]</c>.
    /// </summary>
    [JsonPropertyName("bones")]
    public List<List<string>> Bones { get; set; } = [];

    /// <summary>One entry per vertex, parallel to <see cref="Bones"/>, holding that vertex's weights.</summary>
    [JsonPropertyName("weights")]
    public List<List<float>> Weights { get; set; } = [];
}

/// <summary>A drawable variant: the geometry for one body region or one garment style.</summary>
public sealed class VariantDto
{
    /// <summary>The variant identifier, unique across the whole asset and stored in save data.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The polygon outline.</summary>
    [JsonPropertyName("outline")]
    public OutlineDto Outline { get; set; } = new();

    /// <summary>
    /// The bones allowed to influence this variant. Restricting the set is what stops a hand vertex
    /// from being dragged by the opposite leg: a flat doll has no volume to separate the two, so
    /// proximity alone cannot decide influence.
    /// </summary>
    [JsonPropertyName("bones")]
    public List<string> Bones { get; set; } = [];

    /// <summary>Colour slot name per subpath; the outline is treated as one subpath in v1.</summary>
    [JsonPropertyName("colorSlots")]
    public List<string> ColorSlots { get; set; } = [];

    /// <summary>Optional authored weights. When null the automatic binder derives them.</summary>
    [JsonPropertyName("weights")]
    public WeightsDto? Weights { get; set; }

    /// <summary>Free-form tags for data-driven rules.</summary>
    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];

    /// <summary>
    /// When true, generate the mirrored twin of this variant and register it as
    /// <c>&lt;id with .L. replaced by .R.&gt;</c>. See the mirror expander in the assets layer.
    /// </summary>
    [JsonPropertyName("mirror")]
    public bool Mirror { get; set; }

    /// <summary>
    /// Whether the renderer strokes this variant's silhouette when outlines are enabled globally.
    /// Set to false for colour-only shading patches that should not gain a dark contour of their own.
    /// </summary>
    [JsonPropertyName("stroke")]
    public bool Stroke { get; set; } = true;

    /// <summary>
    /// Fill and stroke opacity for this variant, from zero to one. Values outside the range are
    /// clamped by the renderer. The default is fully opaque.
    /// </summary>
    [JsonPropertyName("opacity")]
    public double Opacity { get; set; } = 1.0;
}

/// <summary>A region of the body that can be replaced, and the variants that can fill it.</summary>
public sealed class BodySlotDto
{
    /// <summary>The slot name; garments reference this to hide or cover the region.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Draw order when no anchor is given.</summary>
    [JsonPropertyName("drawOrder")]
    public int DrawOrder { get; set; }

    /// <summary>
    /// <c>exclusive</c> (the default) or <c>multi</c>. Automatic when a variant sets
    /// <see cref="VariantDto.Mirror"/>, because a mirrored region has to keep both halves on screen.
    /// </summary>
    [JsonPropertyName("mode")]
    public string? Mode { get; set; }

    /// <summary>Optional anchor-relative draw order; see <see cref="LayerDto"/>.</summary>
    [JsonPropertyName("layer")]
    public LayerDto? Layer { get; set; }

    /// <summary>Tags for rule matching.</summary>
    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];

    /// <summary>Variants. The first declared variant is the default, so declaration order matters.</summary>
    [JsonPropertyName("variants")]
    public List<VariantDto> Variants { get; set; } = [];
}

/// <summary>Anchor-relative layer ordering.</summary>
public sealed class LayerDto
{
    /// <summary>The slot this one is ordered against.</summary>
    [JsonPropertyName("anchor")]
    public string Anchor { get; set; } = string.Empty;

    /// <summary><c>before</c> to draw behind the anchor, <c>after</c> to draw in front of it.</summary>
    [JsonPropertyName("side")]
    public string Side { get; set; } = "after";

    /// <summary>Tie-break among slots sharing this anchor and side; lower draws first.</summary>
    [JsonPropertyName("tiebreak")]
    public int Tiebreak { get; set; }
}

/// <summary>A wearable slot: where an item sits and what wearing one does to the rest of the doll.</summary>
public sealed class GarmentSlotDto
{
    /// <summary>The slot name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Anchor-relative draw order.</summary>
    [JsonPropertyName("layer")]
    public LayerDto Layer { get; set; } = new();

    /// <summary>
    /// <c>exclusive</c> (the default) or <c>multi</c>. An exclusive slot holds one item; a multi slot
    /// draws every equipped item, for regions that occur more than once.
    /// </summary>
    [JsonPropertyName("mode")]
    public string? Mode { get; set; }

    /// <summary>Group limiting the slot to one item at a time.</summary>
    [JsonPropertyName("exclusiveGroup")]
    public string? ExclusiveGroup { get; set; }

    /// <summary>Slots removed entirely while an item is worn here.</summary>
    [JsonPropertyName("hide")]
    public List<string> Hide { get; set; } = [];

    /// <summary>Slots kept for layout but not drawn while an item is worn here.</summary>
    [JsonPropertyName("cover")]
    public List<string> Cover { get; set; } = [];
}

/// <summary>A wearable item.</summary>
public sealed class GarmentDto
{
    /// <summary>The item identifier, unique across the asset.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The garment slot the item fills.</summary>
    [JsonPropertyName("slot")]
    public string Slot { get; set; } = string.Empty;

    /// <summary>The item's variants. The first is the default.</summary>
    [JsonPropertyName("variants")]
    public List<VariantDto> Variants { get; set; } = [];

    /// <summary>Tags for rule matching.</summary>
    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];
}

/// <summary>The base body section of a file.</summary>
public sealed class BodyDto
{
    /// <summary>Design-space width in units.</summary>
    [JsonPropertyName("designWidth")]
    public float DesignWidth { get; set; } = 1000f;

    /// <summary>Design-space height in units.</summary>
    [JsonPropertyName("designHeight")]
    public float DesignHeight { get; set; } = 1400f;

    /// <summary>The bones, in any order; the loader sorts them so parents precede children.</summary>
    [JsonPropertyName("bones")]
    public List<BoneDto> Bones { get; set; } = [];

    /// <summary>The joints.</summary>
    [JsonPropertyName("joints")]
    public List<JointDto> Joints { get; set; } = [];

    /// <summary>Body-shape sliders.</summary>
    [JsonPropertyName("bodyParams")]
    public List<BodyParamDto> BodyParams { get; set; } = [];

    /// <summary>The rules that drive bones from those sliders.</summary>
    [JsonPropertyName("bodyParamRules")]
    public List<BodyParamRuleDto> BodyParamRules { get; set; } = [];

    /// <summary>The replaceable body regions.</summary>
    [JsonPropertyName("bodySlots")]
    public List<BodySlotDto> BodySlots { get; set; } = [];

    /// <summary>The wearable slots.</summary>
    [JsonPropertyName("garmentSlots")]
    public List<GarmentSlotDto> GarmentSlots { get; set; } = [];
}
