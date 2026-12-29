#!/usr/bin/env python3
"""Build a PaperDoll asset from the extracted kisekae body parts.

Reads the per-part extractions, keeps only the base body's own sub-trees, applies the placements the
original app applies, translates the result into a positive design box, and writes the component's JSON
format.

The rig is not invented: the hip, knee and ankle come from where `ashi` places `thigh`, `leg` and
`foot`, the shoulder from where `hand0` places `shoulder_back`, and the head and chest pivots from the
`head` and `mune` placements. Everything else is interpolated between two of those real points and is
marked as such below, because a bone invented to look reasonable and a bone read out of the file are
not the same kind of fact.

Colours: the original recolours by XOR-ing a template colour, so the colours in the file are templates
rather than final ones. They are carried over as the asset's default palette, one slot per distinct
colour, so the figure looks like the original out of the box and every region stays recolourable.

Usage:
    python build.py --out <path to kisekae_body.json>
"""

from __future__ import annotations

import argparse
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import assemble as A  # noqa: E402

#: Design space. The body's own units are kept - rescaling would throw away the only measurements that
#: are known to be right - and the whole figure is translated into a positive box, which is what the
#: component's design space expects: origin at the top left, y down, feet at the bottom.
TRANSLATE = (100.0, 687.5)
DESIGN_WIDTH = 200.0
DESIGN_HEIGHT = 700.0

#: Source colour to the palette slot it becomes. The names say what the region is for, so a caller can
#: recolour "the skin" without knowing which template hex the original happened to use.
COLOR_SLOTS = {
    "#faddbc": "skin",
    "#f5bf8a": "skin.shadow",
    "#df7542": "blush",
    "#999999": "body.shadow",
    "#ffffff": "body.highlight",
}

#: Slots, and the draw order the original's display list implies. Legs and arms draw behind the torso,
#: the chest shading in front of it, the head last - which is the order the parts are added in.
SLOTS = [
    ("leg.L", 20),
    ("leg.R", 20),
    ("arm.L", 30),
    ("arm.R", 30),
    ("torso", 40),
    ("chest", 45),
    ("head", 60),
]

#: Which bones each slot's geometry may be driven by. The envelope binder then distributes the weight.
SLOT_BONES = {
    "head": ["head", "neck"],
    "chest": ["chest", "neck"],
    "torso": ["hips", "spine", "chest"],
    "arm.L": ["chest", "arm.L.up", "arm.L.fore"],
    "arm.R": ["chest", "arm.R.up", "arm.R.fore"],
    "leg.L": ["hips", "leg.L.thigh", "leg.L.shin"],
    "leg.R": ["hips", "leg.R.thigh", "leg.R.shin"],
}

#: Which extracted part goes into which slot. `dou` carries the torso, `mune` the chest, `hand0` the
#: arms (the app's default arm set) and `ashi` the legs.
PART_SLOT = {
    "head": "head",
    "mune": "chest",
    "dou": "torso",
    "arm.L": "arm.L",
    "arm.R": "arm.R",
    "leg.L": "leg.L",
    "leg.R": "leg.R",
}


#: Kept at zero, and the history is worth recording because it cost two rounds.
#:
#: The asset libraries' colours *are* the application's colours: `Color_data.MainColor`, the palette the app
#: assigns through `ColorTransform.color`, contains `FADDBC` verbatim - the skin template - so the art is
#: already painted in real palette values.
#:
#: An earlier version applied an additive offset here, derived by sampling a captured window: the skin
#: template read as `#eec295`. That reading was the capture path shifting colours (a window capture goes
#: through the desktop window manager), not the application. The offset was small for skin and large for the
#: other templates, which is why the shading template `#f5bf8a` was drawn as `#e9a463` - a saturated orange -
#: and put a band across the chest that the original does not have. A transform fitted to one measurement
#: moved every other colour by the same amount, and that is exactly what it looked like.
REPAINT_DELTA = (0, 0, 0)


def repaint(packed: int) -> int:
    """Applies the application's own colour offset to a template colour."""
    channels = [(packed >> 16) & 0xFF, (packed >> 8) & 0xFF, packed & 0xFF]
    for index, delta in enumerate(REPAINT_DELTA):
        channels[index] = min(255, max(0, channels[index] + delta))
    return (channels[0] << 16) | (channels[1] << 8) | channels[2]


def slot_for(path: str, colour: str) -> str | None:
    """The colour slot a shape belongs to, decided by what it is for.

    `kage` is the libraries' word for a shading shape, so it always takes the shading slot; a skin-toned
    fill takes the skin slot whatever template hex it happens to carry. Getting this wrong is visible
    rather than subtle: `mune`'s breasts share the shading template with the shading beside them, so
    mapping by template alone paints the whole chest in the shadow tone.
    """
    lowered = path.lower()
    if "kage" in lowered:
        return "skin.shadow"
    if colour in ("#faddbc", "#f5bf8a"):
        return "skin"
    return COLOR_SLOTS.get(colour)


def design_point(x: float, y: float) -> list[float]:
    return [round(x + TRANSLATE[0], 2), round(y + TRANSLATE[1], 2)]

def build_bones() -> tuple[list[dict], list[dict]]:
    """The skeleton, from the original's own pivots where it has them.

    Marked `deformer` are the bones a body-shape slider may drive; the rest are posture bones.
    """
    # Real pivots, read from the part libraries (see rig.py in the plan document). Each is already in
    # the assembled body's space: the ashi placement is (-34, -366) for the left leg, and the shoulder
    # comes from hand0 at (-25, 0) with the left instance mirrored about x = 0.
    def assembled(x: float, y: float) -> tuple[float, float]:
        return (x + TRANSLATE[0], y + TRANSLATE[1])

    hip_left = assembled(-36.65, -364.1)       # ashi: thigh placement + ashi's own offset
    knee_left = assembled(-14.0, -208.15)      # ashi: leg placement
    ankle_left = assembled(15.7, -71.95)       # ashi: foot placement
    shoulder_left = assembled(-59.05, -555.0)  # hand0: shoulder_back, mirrored and offset
    head_pivot = assembled(0.15, -606.5)       # head: chara/head placement
    chest_pivot = assembled(0.0, -582.05)      # mune: ue placement

    def mirror(point):
        return (200.0 - point[0], point[1])

    hip_right, knee_right, ankle_right = mirror(hip_left), mirror(knee_left), mirror(ankle_left)
    shoulder_right = mirror(shoulder_left)

    # The torso's own extent, from the extracted torso slot: it runs from just above the hip joints up
    # to the chest pivot. The two interior points are interpolations between those real landmarks.
    waist = (100.0, hip_left[1])
    mid_spine = (100.0, round((waist[1] + chest_pivot[1]) / 2, 2))
    neck_base = (100.0, round(chest_pivot[1] + 18, 2))

    # The arm's elbow is *not* in the file: the default arm set places only a shoulder, with the whole
    # arm as one shape. It is placed from the arm art's own vertical extent instead, which is a weaker
    # kind of fact and is recorded as such.
    elbow_left = (round((shoulder_left[0] + 58) / 2 + 2, 2), round(shoulder_left[1] + 68, 2))
    wrist_left = (58.0, round(shoulder_left[1] + 124, 2))
    elbow_right, wrist_right = mirror(elbow_left), mirror(wrist_left)

    bones = [
        ("root", None, (100.0, 694.0), (100.0, 660.0), False),
        ("hips", "root", (100.0, 430.0), waist, True),
        ("spine", "hips", waist, mid_spine, True),
        ("chest", "spine", mid_spine, chest_pivot, True),
        ("neck", "chest", chest_pivot, neck_base, False),
        ("head", "neck", neck_base, (100.0, 0.0), True),

        ("arm.L.up", "chest", shoulder_left, elbow_left, False),
        ("arm.L.fore", "arm.L.up", elbow_left, wrist_left, False),
        ("arm.R.up", "chest", shoulder_right, elbow_right, False),
        ("arm.R.fore", "arm.R.up", elbow_right, wrist_right, False),

        ("leg.L.thigh", "hips", hip_left, knee_left, True),
        ("leg.L.shin", "leg.L.thigh", knee_left, ankle_left, True),
        ("leg.R.thigh", "hips", hip_right, knee_right, True),
        ("leg.R.shin", "leg.R.thigh", knee_right, ankle_right, True),
    ]

    payload = [
        {
            "name": name,
            "parent": parent,
            "head": [round(head[0], 2), round(head[1], 2)],
            "tail": [round(tail[0], 2), round(tail[1], 2)],
            **({"deformer": True} if deformer else {}),
        }
        for name, parent, head, tail, deformer in bones
    ]

    # Only joints the original names can be posed, and only where it has a pivot for them. `knee` and
    # `elbow` are hinges; the rest swing freely. Limits are in degrees and mirrored between the sides,
    # because a mirrored pair whose limits are not each other's negation clamps one of them away.
    #
    # `at` takes the bone points as they already are. They are in design space by this point, and
    # running them through `design_point` again applies the translation twice - which puts the joint
    # hundreds of units from its own bone, so rotating it drags the limb across the figure instead of
    # bending it. The rest pose still looks perfect, which is what makes it a quiet mistake.
    def at(point) -> list[float]:
        return [round(point[0], 2), round(point[1], 2)]

    joints = [
        {"name": "waist", "bone": "hips", "at": at(waist), "dof": "all", "min": -30, "max": 30},
        {"name": "neck.base", "bone": "neck", "at": at(chest_pivot), "dof": "all",
         "min": -35, "max": 35},
        {"name": "knee.L", "bone": "leg.L.shin", "at": at(knee_left), "dof": "hinge",
         "min": -150, "max": 0},
        {"name": "knee.R", "bone": "leg.R.shin", "at": at(knee_right), "dof": "hinge",
         "min": 0, "max": 150},
        {"name": "hip.L", "bone": "leg.L.thigh", "at": at(hip_left), "dof": "all"},
        {"name": "hip.R", "bone": "leg.R.thigh", "at": at(hip_right), "dof": "all"},
        {"name": "shoulder.L", "bone": "arm.L.up", "at": at(shoulder_left), "dof": "all"},
        {"name": "shoulder.R", "bone": "arm.R.up", "at": at(shoulder_right), "dof": "all"},
        {"name": "elbow.L", "bone": "arm.L.fore", "at": at(elbow_left), "dof": "hinge",
         "min": 0, "max": 150},
        {"name": "elbow.R", "bone": "arm.R.fore", "at": at(elbow_right), "dof": "hinge",
         "min": -150, "max": 0},
    ]
    return payload, joints


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", required=True)
    parser.add_argument("--name", default="KisekaeBody")
    args = parser.parse_args()

    slots: dict[str, list[dict]] = {name: [] for name, _ in SLOTS}
    order: dict[str, int] = dict(SLOTS)
    counters: dict[str, int] = {name: 0 for name, _ in SLOTS}
    palette: dict[str, str] = {}

    for part_name, filename, offset_x, offset_y, mirror in A.PARTS:
        slot = PART_SLOT[part_name]
        report = json.load(open(os.path.join(A.HERE, filename), encoding="utf-8"))
        for part in report["parts"]:
            if not A.keep(part["path"], filename):
                continue
            for style in part["contours"]:
                colour = style["fill"]
                slot_name = slot_for(part["path"], colour)
                if slot_name is None:
                    # An unmapped colour is kept rather than dropped: a missing sliver is worse than a
                    # slot nobody recolours, and the review render shows what it is.
                    slot_name = "body." + colour.lstrip("#")
                palette.setdefault(slot_name, "#%06x" % repaint(int(colour[1:], 16)) if colour.startswith("#") else colour)

                for contour in style["points"]:
                    if len(contour) < 3:
                        continue
                    points = []
                    for x, y in contour:
                        moved_x = (-x if mirror else x) + offset_x
                        points.extend(design_point(moved_x, y + offset_y))
                    index = counters[slot]
                    counters[slot] += 1
                    slots[slot].append({
                        "id": f"{slot}.{index:03d}",
                        "outline": {"points": points, "closed": True},
                        "bones": SLOT_BONES[slot],
                        "colorSlots": [slot_name],
                    })

    bones, joints = build_bones()

    body_slots = []
    for name, draw_order in SLOTS:
        variants = slots[name]
        if not variants:
            print(f"warning: slot '{name}' ended up empty", file=sys.stderr)
            continue
        body_slots.append({
            "name": name,
            "drawOrder": draw_order,
            # Every contour of the region is drawn, in id order, which is the order the original's
            # display list put them in: a shadow fill sits on top of the skin it shades.
            "mode": "multi",
            "variants": variants,
        })

    asset = {
        "formatVersion": 1,
        "name": args.name,
        "palette": [{"name": slot, "color": colour} for slot, colour in sorted(palette.items())],
        "body": {
            "designWidth": DESIGN_WIDTH,
            "designHeight": DESIGN_HEIGHT,
            "bones": bones,
            "joints": joints,
            # Left for the next step: the original drives these from `Chara_SetSize`, and mapping that
            # table is a piece of work in its own right rather than something to guess at here.
            "bodyParams": [],
            "bodyParamRules": [],
            "bodySlots": body_slots,
            "garmentSlots": [],
        },
    }

    with open(args.out, "w", encoding="utf-8") as handle:
        json.dump(asset, handle, ensure_ascii=False, indent=1)
        handle.write("\n")

    total = sum(len(s["variants"]) for s in body_slots)
    print(f"wrote {args.out}")
    print(f"  bones {len(bones)}  joints {len(joints)}  slots {len(body_slots)}  variants {total}")
    print(f"  palette: {', '.join(f'{k}={v}' for k, v in sorted(palette.items()))}")
    for slot in body_slots:
        print(f"  {slot['name']:<8} order={slot['drawOrder']:<3} variants={len(slot['variants'])}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
