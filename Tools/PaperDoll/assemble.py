#!/usr/bin/env python3
"""Composite the extracted body parts into one image, applying the app's own placements.

Two facts had to be read out of the original before this could assemble anything:

  1. `head`, `mune` and `dou` are added with no transform, so those three libraries really are authored
     in one shared coordinate space.
  2. `ashi0`/`ashi1` and `handm*_0`/`handm*_1` are **not**: the app moves them itself. From
     `Chara_Class_Load.as`:

         ashi0.x = -34;  ashi0.y = -366;            // left leg
         ashi1.scaleX *= -1; ashi1.x = 34; ashi1.y = -366;   // right leg = the same art mirrored
         handm*_0.scaleX *= -1; handm*_0.x = -25;
         handm*_1.x = 25;

Without those placements the legs sit 251 units below the torso, which is exactly what the first
assembly looked like - a figure with a hole where its hips should be.

Usage:
    python assemble.py <out.png> --scale 1.0
"""

from __future__ import annotations

import argparse
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import extract as E  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))

#: Each part, the file it was extracted from, and the placement the original applies to it.
#: `mirror` reflects the extracted geometry about x = 0 before translating, which is how the app builds
#: the right-hand half of the body: it reuses the left-hand art with `scaleX = -1`.
#:
#: `hand0` and `hand1` are two **alternative** arm sets, not a left and a right one: the app instantiates
#: both and shows one, which is why `head` carries `hand0_swap0` and `hand1_swap0` guides. Only the
#: default set is assembled here; the other belongs to the arm-style choice, which is not the base body.
PARTS = [
    ("head", "head.json", 0.0, 0.0, False),
    ("mune", "mune.json", 0.0, 0.0, False),
    ("dou", "dou.json", 0.0, 0.0, False),
    ("arm.L", "hand0.json", -25.0, 0.0, True),
    ("arm.R", "hand0.json", 25.0, 0.0, False),
    ("leg.L", "ashi.json", -34.0, -366.0, False),
    ("leg.R", "ashi.json", 34.0, -366.0, True),
]

#: Sub-trees that are not the base body. `dou_shitaHuku` is the genital/underwear group (on by default),
#: `faceSen` is the hair base the app recolours, and the arm files carry clothing masks and bracelets.
BODY_PREFIXES = {
    # Whole subtrees, not leaf names. A leaf's path ends in the *placement's* name, and the libraries
    # place plenty of useful art under an unnamed depth - oot/foot/d13 is 66 points of skin that joins
    # the ankle to the foot, and a prefix of oot/foot/color silently dropped it, leaving the foot
    # detached. Anything unwanted inside a subtree is named in BODY_EXCLUDES instead.
    "ashi.json": ("shiri/shiri/", "leg/leg/", "thigh/thigh/", "foot/foot/"),
    "head.json": ("chara/head/face/", "chara/head/hoho/", "chara/head/nose/"),
    # shape FFDec renders as the torso arch. It was missing from this list, which is why the torso came
    "dou.json": ("dou_shita/", "harabote/", "MuneKage0"),
    "mune.json": ("ue/",),
    # The arm and its **back** shoulder cap only. shoulder and shoulder_back are placed at the same
    # spot - alternatives the app picks between, as it does for the neck - and measured in assembled space
    # shoulder/color0 reaches x -76.5, which is the widest point of the whole 153 unit wide body: it is
    # what draws the two horns the review render showed. shoulder_back/color0 spans 43 x 26 units and is
    # the cap that joins the arm to the torso; without any cap the arm hangs in space.
    "hand0.json": ("hand/", "shoulder_back/"),
    "hand1.json": ("hand/",),
}

#: Sub-trees that are **alternatives** rather than parts, and so must not be drawn together.
#:
#: The libraries place several shapes at the same spot and let the app show one of them. Drawing all of
#: them is what produced the ring stack at the neck: `kubi0` and `kubi1` are both placed at
#: `(29.45, -546.2)` and only one of them is the neck.
#:
#: Identified by comparing FFDec's `-export sprite` render of a part with what the importer produced
#: (its `mune` shows one neck), because the names alone do not say which shape is the alternative.
#:
#: `harabote` is deliberately **not** excluded. It reads like the belly-out variant (腹ボテ), and it was
#: tried both ways: dropping it leaves a hole where the torso should be, and FFDec renders `dou` as a
#: torso arch matching its shape and size. It is the torso's front panel.
#:
#: `color0` (cid 44) is deliberately **not** included in the prefixes either, although it looks like the
#: torso and cid 44 is also what the display list uses as `bodyMask`. It is a sprite holding only
#: `ueMask` and `nakaMask`, so it contributes no fill at all.
BODY_EXCLUDES = {
    "mune.json": ("ue/kubi1",),
    # The hip cap. Its own outline spans 107 units across a 186 unit wide body, and in the original it is
    # **clipped** by the body mask (it carries a clip depth in the display list, unlike the thigh proper),
    # so only the part inside the silhouette is ever seen. Without clipping it draws as the wide angular
    # slab the review render showed at the hips.
    #
    # Excluded rather than clipped because masking cannot simply be dropped: the arm
    # (hand/arm2/arm2/color0) carries a clip depth too and has to stay. Import-time polygon clipping is
    # the real fix; this is the evidence-based stopgap, and the two shapes are named rather than matched
    # by a rule precisely so the stopgap cannot quietly widen.
    "ashi.json": ("thigh/thigh/color0", "thigh/thigh/kage0", "thigh/thigh/eki"),
}


def keep(path: str, filename: str) -> bool:
    """Whether a leaf's path is part of the base body."""
    prefixes = BODY_PREFIXES[filename]
    if not path.startswith(prefixes):
        return False
    excluded = BODY_EXCLUDES.get(filename, ())
    return not path.startswith(excluded) if excluded else True


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out")
    parser.add_argument("--scale", type=float, default=1.0)
    parser.add_argument("--body-only", action="store_true", default=True)
    parser.add_argument("--everything", dest="body_only", action="store_false")
    args = parser.parse_args()

    parts: list[dict] = []
    for name, filename, offset_x, offset_y, mirror in PARTS:
        path = os.path.join(HERE, filename)
        report = json.load(open(path, encoding="utf-8"))
        prefixes = BODY_PREFIXES[filename]
        kept = 0
        for part in report["parts"]:
            if args.body_only and not keep(part["path"], filename):
                continue
            contours = []
            for style in part["contours"]:
                moved = []
                for contour in style["points"]:
                    points = [
                        ((-x if mirror else x) + offset_x, y + offset_y)
                        for x, y in contour
                    ]
                    moved.append([[round(px, 2), round(py, 2)] for px, py in points])
                contours.append(dict(style, points=moved))
            parts.append({"path": f"{name}/{part['path']}", "shapeId": part["shapeId"],
                          "transform": part["transform"], "contours": contours})
            kept += 1
        print(f"{name:<8} {filename:<14} kept {kept:2d}/{len(report['parts']):2d} part(s) "
              f"offset=({offset_x:+.0f},{offset_y:+.0f}) mirror={mirror}")

    points = [q for p in parts for c in p["contours"] for r in c["points"] for q in r]
    xs = [q[0] for q in points]
    ys = [q[1] for q in points]
    print(f"assembled bbox x {min(xs):.1f}..{max(xs):.1f}  y {min(ys):.1f}..{max(ys):.1f} "
          f"({max(xs)-min(xs):.0f} x {max(ys)-min(ys):.0f})")

    width, height = E.write_png(args.out, parts, scale=args.scale)
    print(f"wrote {args.out} ({width}x{height})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
