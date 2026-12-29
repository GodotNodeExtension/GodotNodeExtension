# PaperDoll tools — the kisekae asset importer

The component's first real figure is the base body of the original *kisekae* (着せ替え) Flash application,
extracted from its part libraries and converted into this component's asset format. These scripts are
what does it.

They are **not** needed to use the component. They are needed to regenerate
`Test/PaperDoll/Fixtures/kisekae_body.json`, or to extend the import to another part or variant.

## What the original ships

The body is six part libraries, each a symbol library whose *frames* are variants:

| Part | Library | Master symbol | What it is |
| --- | --- | --- | --- |
| head | `head63.swf` | `head` | face, cheek, nose |
| chest | `mune31.swf` | `mune` | chest and neck |
| torso | `dou63.swf` | `dou` | torso |
| arm | `hand0_10.swf`, `hand1_45.swf` | `hand0`, `hand1` | two **alternative** arm sets, not left and right |
| legs | `ashi31.swf` | `ashi` | pelvis, thigh, shin, foot |

Two things about the original are worth knowing before reading the code:

- **The host places the limbs, not the libraries.** `head`, `mune` and `dou` are added at the origin,
  but `ashi0` is moved to `(-34, -366)` and `handm*_0` to `-25` — and the right-hand instance of each is
  the *same art* with `scaleX = -1`. `assemble.py` carries that table; without it the legs sit 251 units
  below the torso and the figure has a hole where its hips should be.
- **The rig is the nesting.** `ashi` places `thigh` at the hip, `leg` at the knee and `foot` at the
  ankle, because Flash rotates a limb sprite about its own origin. So the skeleton is *read* out of the
  file by `rig.py` rather than estimated from the artwork.

## Pipeline

```
k_kisekae2_swf/*.swf
   │  extract.py   replay the master symbol's display list, accumulate transforms, chain the SHAPE
   │               records' edges back into closed contours, drop the hit-test/mask machinery
   ▼
<part>.json        contours per leaf, in that part's own coordinate space
   │  rig.py       (inspection) print the placement tree: this is where the joints come from
   │  assemble.py  (preview) apply the host's placements and composite every part into one PNG
   ▼
   │  build.py     emit the component's asset format: slots, bones, joints, palette
   ▼
Test/PaperDoll/Fixtures/kisekae_body.json
   │  compare.py   (verification) compare extracted contours against FFDec's own SVG export
   ▼
```

Run them from this directory:

```bash
python extract.py "<swf dir>" ashi31.swf ashi 0 -o ashi.json --png ashi.png
python rig.py "<swf dir>" ashi31.swf ashi 0 --depth 2
python assemble.py body.png
python build.py --out ../../../Test/PaperDoll/Fixtures/kisekae_body.json
python compare.py "<ffdec svg dir>" ashi.json
```

`kisekae_paths.py` holds the two roots (`KISEKAE_WORKSPACE`, `KISEKAE_SWF`), both overridable by
environment variable.

## How the extraction is verified

Two independent oracles, because "it looks like a leg" is not evidence:

1. **Per shape, against FFDec.** `ffdec -export shape:svg` writes one SVG per shape *in that shape's own
   coordinate system*, so `compare.py` can invert the leaf transform and compare bounding boxes exactly.
   All ten of the leg's contours agree to within **0.02 units** (0.001%).
2. **Per sprite, against FFDec.** `ffdec -export sprite` renders an assembled part. The leg comes out as
   a leg plus two blue rectangles — and those rectangles are the library's hit-test and mask shapes, which
   is what confirms that dropping the blue leaves is right rather than merely convenient.

## Traps this code carries comments about

Each of these cost real time; they are in the source so they do not cost it twice.

| Trap | Symptom |
| --- | --- |
| `LINESTYLE2` is 16 bits, not 14 + a miter limit | A nonsense fill type reported in a *different* shape, hundreds of bits later |
| A straight edge has three forms (general, horizontal, vertical) | Axis-aligned art fails to parse at the first edge; 1009 of 1220 shapes |
| Accumulate the whole matrix down the tree, not just translations | Joints that look plausible and are wrong |
| A preview must paint in display-list order | A correct extraction that looks incorrect, because grouping by colour reorders the layers |
| The design translation must be applied to joints once | A perfect rest pose and a figure that explodes into a 900-unit mess when posed |
| Colours in the file are templates the app XORs | Carrying them over literally is correct here, but only because the app's own default is what we want |

## Format notes

- One extracted contour becomes one renderable, and a body slot is `multi` so that all of them draw. The
  draw order inside a slot comes from the renderable id, which is why the generator zero-pads it
  (`leg.L.007`) — the id is what the resolver sorts by.
- The component's renderer draws one colour per renderable, so a part that has a skin fill *and* a shadow
  fill *and* a highlight is several renderables in the same slot rather than one multi-coloured shape.
- Colours are carried over as the asset's `palette` section. They are template colours in the original
  (the app recolours by XOR), but the application's own default is what a figure should look like on
  import, so they are used as-is.

## Project-owned male reference

`design_male_reference.py` is independent of the kisekae importer. It defines the public male reference
used by `Example/PaperDoll/MaleReferenceDemo.tscn` and writes both the body and its wardrobe:

```bash
python Tools/PaperDoll/design_male_reference.py
```

Outputs:

- `Example/PaperDoll/Assets/Male/male_reference.json` - 19 bones, 10 joints, 15 body slots, one
  continuous 504-vertex silhouette, unoutlined shading layers and the `height`, `weight`,
  `faceRoundness` body parameters. No garments are shipped with this reference.

The generator contains the smooth outline data, manual per-vertex weights and parameter rules, so
the reference can be reviewed and regenerated instead of being edited by hand.
