**English** | [中文](README.cn.md)

# PaperDoll

A data-driven 2D character system: a vector doll is authored as a skeleton plus flat-coloured outlines, deformed with linear blend skinning, dressed by swapping garments into named slots, and drawn into a Skia surface by a Godot `Control`.

The component answers one question that a sprite-based doll cannot: how do a body shape slider, a pose and a change of clothes affect the *same* geometry, without an artist redrawing anything per combination. The answer here is a small skeleton, per-vertex weights, and named slots - the same three things a 3D character has, minus the third dimension.

## Features

- **Vector geometry with real deformation**: every outline is bound to bones with up to four weighted influences per vertex, so a leg bends at the knee instead of being scaled as a whole
- **Body shape as parameters**: `height`, `weight`, `faceRoundness` and friends drive bone transforms, so shape and pose compose for free and a child bone inherits its parent's shape change
- **Layered flat colour**: the artwork convention is stacked flat shapes, which is what the renderer draws and what makes a doll readable at a glance
- **Named slots, never indices**: every cross-reference in the asset and in save data is a name, so re-exporting art with one extra variant cannot silently shift what a saved character is wearing
- **Garments that replace or cover**: a dress hides the legs, a shirt covers the torso but keeps its geometry for seam solving
- **Anchor-relative layering**: a garment says "in front of the torso", not "z-index 41", so it still layers correctly against a different body
- **Anchored mirroring**: a left arm is authored once, and the right arm is generated from it with bones, identifiers and winding order all flipped
- **Base bodies are swappable data**: the shipped project-owned male reference declares its bones, slots and parameters as data, and its wardrobe names those slots and bones rather than one body's artwork
- **Headless-testable rendering**: the renderer depends on SkiaSharp only. The whole draw pipeline is exercised against a CPU bitmap, with no scene and no rendering device

## Concepts

### The base body is a complete doll

A base body is not a scaffold that garments decorate: it declares every region of the character and fills each one with geometry, so the very first frame draws a complete figure with nothing equipped. A garment only ever *replaces* or *covers* something that already exists.

That single rule is what makes bodies swappable as data. A second base can be another asset file, and every garment written against the slot contract keeps working as long as the slot names match.

The public example ships a project-owned adult male reference body and its paired wardrobe. Both files are regenerated deterministically by the design script in the repository:

### Naming, never indexing

Every reference is a name: a bone, a joint, a slot, a variant, a colour slot. No frame numbers, no array positions.

This is not stylistic. The source this component was modelled on selects a hairstyle with `gotoAndStop(variantIndex + 1)`, which means inserting one new hairstyle in the middle of a library silently changes what every saved character is wearing. A named format refuses to have that failure mode.

### Layer anchors instead of z-indices

A garment declares where it sits relative to another slot - `"anchor": "torso", "side": "after"` - and a tiebreak for the case where several slots share one anchor and side. The resolver walks the anchor chain into concrete draw orders.

Absolute z-indices look simpler and break the moment a garment is worn over a different body: an index baked next to one torso means nothing beside another.

### Hiding and covering are different

- **Hide** removes geometry from the draw list. A floor-length skirt hides the legs; they are not drawn, not hit-tested, and cost nothing.
- **Cover** keeps the geometry in the list but marks it as not drawn. This exists because seam solving still needs the shape underneath: a waistband has to know where the untucked shirt ended even though no pixel of the shirt is visible.

The resolved outfit reports both, so a caller can explain a missing limb rather than guess.

### One item, one shape

An item draws exactly one shape. Its remaining variants are alternative styles, and this build has no style picker, so they are dropped - with an `item-extra-variants` warning that names the one that was kept. A pair of socks is therefore two items, one per leg.

The alternative - silently registering the extras under generated identifiers - would put names in save data that the author never wrote.

### Mirrored regions are `Multi` slots

A slot draws either one renderable (`Exclusive`) or all of them (`Multi`). A slot containing a mirrored variant is forced to `Multi`, because the expander generates the twin as a *second* variant of the same region: an exclusive slot would draw only one arm.

The failure this prevents is a missing arm, not an exception, which is exactly the kind of bug that survives review. The loader therefore upgrades the mode and reports a `mirror-forces-multi` warning instead of rendering a one-armed doll.

## The CharacterCanvas node

`CharacterCanvas` is the Godot-facing surface: it owns a Skia image, loads the asset files, resolves the outfit on every edit, and turns a click into a slot name. Pose solving, outfit assembly and drawing all live in classes that never reference Godot, which is why the interesting behaviour is testable without a scene.

It is deliberately **not** marked `[Tool]`. A tool script would preview the doll inside the editor, but the engine pins the assembly while a scene containing such a node is open, which breaks C# hot reload for the rest of that editor session. The preview path is the example scene instead.

### Exported properties

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| BodyAssetPaths | Array<string> | — | Files to load, in order. The first that declares a `body` section provides the skeleton and slots; the rest contribute items. Empty means the bundled sample. |
| WardrobeAssetPaths | Array<string> | — | Wardrobe files to load after the body. Each may carry several items. |
| Fit | FitMode | ShowAll | How the design space maps onto the control. `ShowAll` fits and centres, `Cover` fills and crops, `None` uses one design unit per pixel. |
| BackgroundColor | Color | Color(1, 1, 1, 1) | Painted under the doll when `PaintBackground` is on. |
| PaintBackground | bool | true | When false, whatever is behind the control shows through. |
| OutlineEnabled | bool | true | Strokes each layer's silhouette after filling it. |
| OutlineWidth | float | 2.5 | Outline width in design units. Zero disables the stroke even when outlines are enabled. |
| Supersample | int | 1 | Rasterises at this multiple of the control size and scales down. Above one, a vector doll stays crisp at small sizes. |
| ViewOffset | Vector2 | Vector2(0, 0) | Pan offset in control pixels, applied after the fit. Set by dragging, and editable in a scene. |
| ViewScale | float | 1.0 | Zoom, where 1 is the fit the Fit mode produces. Set by the wheel. |
| ZoomStep | float | 1.2 | How much one wheel notch zooms. |

A fresh node with no paths configured loads `res://Example/PaperDoll/Assets/Male/male_reference.json`, so dropping the node into a scene shows the male reference immediately.

### Methods

```csharp
// Assets. Returns false and reports issues rather than throwing.
bool LoadAssets();
string DescribeIssues();

// Dress-up. Equip rejects an item that belongs to another slot.
bool Equip(string slotName, string itemId);
bool Unequip(string slotName);
IReadOnlyList<string> ItemsFor(string slotName);

// Body parts: a body slot's variants are alternatives.
bool SelectBodyVariant(string slotName, string renderableId);

// Shape and pose.
bool SetBodyParam(string paramName, float value);
bool SetJointRotation(string jointName, float degrees);
void ResetPose();

// Colour, shared by every part that names the slot.
void SetColor(string colorSlot, int packedRgb);

// Hit testing, in control-local pixels. Returns "" for a miss.
string PickSlot(Vector2 position);
Vec2 ToDesignSpace(Vector2 position);

// The view. Zoom is anchored where the cursor is, so the thing being examined stays put.
void PanBy(Vector2 delta);
void ZoomAt(Vector2 anchor, float factor);
void ResetView();
Vector2 ToControlSpace(Vec2 design);
```

The last one is the exact inverse of `ToDesignSpace`, and public for the same reason it is: a caller that wants to point at a part has to be able to compute where that part is on screen without rebuilding the fit itself, because rebuilding it is how the two spaces drift apart.

`SetJointRotation` **accumulates**. Rotations are added to the joint's current rotation, and the caller pays for one solve per edit. A slider must therefore send the change and not the absolute value - sending the value makes every drag step compound.

### Signals

- `AssetsLoaded(int errorCount, int warningCount)`: emitted after every load or reload, valid or not
- `OutfitChanged(string reason)`: emitted after the draw list is rebuilt, with one of `load`, `resize`, `equip`, `param`, `pose`, `palette`
- `SlotPicked(string slotName)`: emitted on a left click, carrying the slot under the cursor or an empty string

### Usage example

```csharp compile-class
public partial class DollPanel : Control
{
    private CharacterCanvas _doll = null!;

    public override void _Ready()
    {
        _doll = new CharacterCanvas
        {
            BodyAssetPaths = ["res://Example/PaperDoll/Assets/Male/male_reference.json"],
            Fit = FitMode.ShowAll,
            Supersample = 2,
        };

        _doll.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_doll);

        // The asset was loaded by the canvas's own _Ready, which runs when it enters the tree.
        if (_doll.Body is null)
        {
            GD.PushError(_doll.DescribeIssues());
            return;
        }

        // Every declared slot, parameter and joint is discoverable, so a UI can be built from data.
        foreach (var slot in _doll.Body.Slots)
        {
            GD.Print($"{slot.Kind} slot: {slot.Name}");
        }

        _doll.SetBodyParam("height", 1.04f);
        _doll.SetBodyParam("weight", 1.08f);
        _doll.SetBodyParam("faceRoundness", 1.1f);
        _doll.SetJointRotation("shoulder.L", 25f);
        _doll.SetColor("main", 0x3C6076);

        _doll.SlotPicked += slot => GD.Print($"clicked {slot}");
    }

    public override void _ExitTree() => _doll?.QueueFree();
}
```

## The asset format

A doll asset is one UTF-8 JSON file. `formatVersion` is checked, and a file from a newer format is refused rather than read with older rules that would drop fields silently.

### Files and merging

`PaperDollAssets.LoadMany` merges several files: the first file with a `body` section provides the skeleton, the slots and the parameters, and every file's `items` are appended to the wardrobe.

That ordering is what lets a large wardrobe be split by theme. It also means a wardrobe-only file is legal on its own - useful for inspecting clothing - and that its items are validated against the body loaded from another file, which is why the loader builds in two passes instead of one.

The examples are laid out that way, and it is the arrangement a real project ends up with:

| File | Carries | Why it is its own file |
| --- | --- | --- |
| `Assets/Male/male_reference.json` | The self-designed male reference: 19 bones, 10 joints, 3 shape parameters, 15 body slots, 0 garment slots; one continuous silhouette plus unoutlined shading layers | Height, weight and face roundness are all rules in this one file |

A new base body is therefore a new file, not a code change: keep the bone, joint, slot and parameter **names** and everything already written keeps working. Rename a bone and every garment that named it reports `unknown-bone` rather than binding to the wrong place.

### Skeleton, joints and body parameters

A bone is `head` and `tail` in design space plus an optional parent name. Bones are ordered so parents precede children, which lets `Skeleton.Solve` resolve the whole chain in one forward pass.

A joint is a named anchor with a position and a degree of freedom (`fixed`, `hinge`, `all`) plus optional limits. Joints are what a caller poses; the pose is stored as a rotation on the bone that owns the joint.

A mirrored pair of joints is named with a `.L` / `.R` marker - `knee.L` pairs with `knee.R` - and their limits must be each other's **negation**: reflection reverses the direction of a rotation, so a knee that spans `-150..0` on the left spans `0..150` on the right. The loader warns with `joint-limits-not-mirrored` when a pair shares one range, because the symptom is nasty: one control that drives both sends each side the same magnitude with opposite signs, one of them lands outside its own limits, clamps, and that limb simply never bends while its twin moves normally. `Skeleton.MirrorJointName` applies the convention.

A body parameter is a slider with `min`, `max` and `default`, plus any number of rules that map the parameter onto a bone transform (`scaleX`, `scaleY`, `scale`, `translateX`, `translateY`). Shape runs through the same skeleton as the pose, which is why the two compose for free and why a child bone inherits its parent's shape change.

A rule is expressed in the **bone's own frame**: the origin is the bone head and `+y` runs along the bone, from head to tail. So for a vertical bone `scaleY` changes its length and `scaleX` its thickness, and `translateY` slides along it. A scale pivots at the head with no pivot term to get wrong.

Because a shape change is inherited, one rule per chain is enough: scaling `hips` lengthens the whole torso chain, and scaling `leg.L.thigh` lengthens that leg including its shin. Authoring a rule on every bone in a chain multiplies the factors, so a `height` slider at 0.85 on three stacked bones gives 0.61 of the original length rather than 0.85.

A rule must also **reproduce the rest pose at the parameter's default**: a scale rule must evaluate to 1 there and a translation rule to 0. A rule that fails this leaves the doll already deformed the moment the asset loads, so the loader refuses it with `param-default-not-identity` rather than shipping a character that is subtly the wrong shape and cannot be reset.

The bind pose must be **rigid** - translation and rotation only. A bind pose containing a scale couples the rotation into the non-uniform scale and makes coordinates explode; the validator reports it rather than producing a subtly wrong doll.

A variant can also supply explicit skin weights through `weights`: each `bones` entry lists the bones for one vertex and the parallel `weights` entry holds that vertex's weights. Explicit weights replace the automatic envelope and are not renormalised. A wrong vertex or row count, an unknown bone, or a bone outside the variant's whitelist is reported and falls back to automatic binding; the mesh validator checks the weight sum, at most four influences, and finite non-negative values. Omitting `weights` keeps automatic binding.

Setting `stroke: false` on a variant lets it fill colour without gaining its own dark contour while outlines are enabled globally. This is intended for interior shading such as muscle shadows; the default is `true`.

The optional `opacity` field on a variant is a zero-to-one fill and stroke opacity; it defaults to `1.0` and out-of-range values are clamped when drawn. It lets soft shading layers remain translucent instead of being pre-blended into one opaque colour, and it is preserved when a variant is mirrored.

The shipped male reference exposes three high-level controls:

- `height` (0.88–1.06): scales `hips` on Y and adds a translation rule that cancels the foot motion, so the feet stay grounded while the crown moves;
- `weight` (0.86–1.14): scales `hips` on X to widen or narrow the body, then counter-scales `neck` on X so the head stays readable;
- `faceRoundness` (0.82–1.18): scales the lower face through `face.jaw` on X/Y to change jaw width and chin length while eyes, brows, nose and hair stay fixed to `head`.

### Draw order, cover and hide

A body slot carries an absolute `drawOrder`. A garment slot carries a `layer` anchor instead:

```json
{ "name": "skirt", "layer": { "anchor": "leg.L", "side": "before", "tiebreak": 0 }, "hide": ["leg.L", "leg.R"] }
```

`before` draws behind the anchor, `after` in front of it, and `tiebreak` separates several slots sharing one anchor and side. Ties that survive that fall back to ordinal slot name, so the result never depends on dictionary iteration order.

### Colour slots

A renderable lists colour slot names, and the palette maps a slot name to a packed `0xRRGGBB`. A garment and a body part that name the same slot are guaranteed the same colour, which is what makes "the shirt matches the hair" a one-entry change instead of a copy.

A file may also declare the colours its own art expects, so an asset looks like its source before anybody opens a colour picker:

```json
"palette": [
  { "name": "skin",        "color": "#faddbc" },
  { "name": "skin.shadow", "color": "#f5bf8a" }
]
```

Those entries are laid **over** the caller's palette rather than replacing it: the standard slots stay available for garments that reference them, and a file with no `palette` section behaves exactly as before. A colour may be written as `#rrggbb`, `#aarrggbb` or a packed integer; anything else is reported as `bad-palette-color` instead of leaving those regions in the fallback grey.

Absence is decided by a palette lookup, never by comparing against a sentinel, so a doll can be drawn in pure black without the renderer concluding that the colour was never set.

## Rendering model

### Flat colour per layer

The fill is uniform across a renderable at this tier. Skia's `DrawVertices` carries per-vertex colours but no texture coordinates, so a gradient cannot ride on the fill itself; a doll whose art needs them has to use the layered-flat-colour convention, which is also how the artwork this component targets is built. A textured tier would extend `CharacterStyle` rather than replace it.

A renderable that names a colour slot the palette lacks falls back to `CharacterStyle.FallbackFill` instead of drawing nothing. A vanished part is far harder to notice while authoring an asset than a wrongly coloured one.

### How the deformation works

The rest outline is densified and then triangulated once, keeping every vertex, and the triangle indices are frozen at import. Per frame, only the positions change:

1. `BodyParamSet.Apply` writes shape transforms into `Bone.LocalDeform`
2. `Skeleton.Solve` composes each bone's local transform through its parent into `PoseWorld`, then computes `SkinMatrix = RestWorldInv * PoseWorld`
3. `SkinnedMesh.Solve` blends up to four skin matrices per vertex by weight

Two properties are worth naming, because they are what made skinning worth choosing over fitting one affine transform per triangle:

- **Neighbouring triangles share vertices**, so a deformed mesh cannot open a seam between them. Fitting a transform per triangle produces exactly that artifact at a bend.
- **Every rest vertex survives triangulation**, so the mesh keeps enough freedom to bend. Dropping collinear points would shrink the vertex count and take the deformation freedom with it.

The composition order matters and is not obvious. `PoseWorld = ParentPose * ParentRestInv * RestWorld * Local` is the only one of the plausible arrangements that is exact at rest *and* keeps joints pinned to their own world positions when they rotate. The near miss - swapping the two middle factors - is exact at rest and only slides joints, which reads as "the arm looks slightly off" rather than as a bug.

### Outlines

Skia cannot stroke a triangle mesh, and drawing every interior edge would show a wireframe. The outline is therefore the set of edges belonging to exactly one triangle: the silhouette, built from the same deformed vertices, so it keeps following the deformation.

## Editor and hot reload

The canvas owns a `SkiaCanvasTexture2D`, which holds GPU resources and a shared `GRContext` reference. `_ExitTree` releases them, so closing a scene that contains a doll is enough - no call of your own is needed.

Because the node is not a tool script, the doll does not preview inside the editor. That is a deliberate trade: a tool script makes the engine pin the assembly while the scene is open, after which every C# rebuild reports that it could not unload the assemblies and gives up on reloading. A preview is not worth breaking the rest of the session.

## Limitations and roadmap

- **An item draws one shape.** Alternative styles need a style picker, and a mirrored item produces a twin that is currently reported as unused rather than drawn. Fixing it properly needs an instance concept - `sleeve.L#2` - which touches the save format.
- **`Multi` cannot express "mirrored exclusive variants"** such as five left sleeves paired with five right ones, for the same reason.
- **No usable artwork importer yet.** The format is authored by hand or generated. A raw base body extracted from the original Flash part libraries is kept in tests for continuing that work; it does not yet reconstruct the original's masks, conditional parts and layered composition, so it is neither a complete figure to display nor a public example asset.
- **No animation yet.** The pose is a static set of joint rotations. Keyframes, a procedural layer, inverse kinematics and export are a separate design.
- **`InheritFromBody` binding is an envelope approximation.** It handles a garment that follows the body it sits on; hanging geometry - a loose sleeve, a swinging skirt - would want a geodesic fallback so the hem does not stretch to follow a distant bone.

## Requirements

- Godot 4.x with .NET support
- The `GodotSkia` component and its `SkiaSharp` dependency
- No third-party packages beyond that

## License

This component is part of the GodotNodeExtension project.
