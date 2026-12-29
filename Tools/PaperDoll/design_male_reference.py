#!/usr/bin/env python3
"""Generate the project-owned, unclothed male reference body.

The design is independent of kisekae and is deliberately one continuous silhouette: head,
neck, shoulders, arms, hands, torso, legs and feet share a single closed outline instead of
being overlapping per-limb cutouts. Manual per-vertex weights live on that mesh, so pose and
body-shape changes never expose seams between separate pieces.

Three controls drive real geometry:

    height         scales hips on Y while a translation rule keeps the feet on the ground
    weight         widens hips on X and counter-scales neck so the head stays readable
    faceRoundness  reshapes the lower face and chin through a child jaw bone

Run from the repository root:

    python Tools/PaperDoll/design_male_reference.py
"""

from __future__ import annotations

import json
import math
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
OUT_DIR = ROOT / "Example" / "PaperDoll" / "Assets" / "Male"
DESIGN_WIDTH = 1000.0
DESIGN_HEIGHT = 1500.0
CENTER_X = 500.0
GROUND_Y = 1450.0


def r2(value: float) -> float:
    return round(float(value), 2)


def r4(value: float) -> float:
    return round(float(value), 4)


def cubic_point(
    p0: tuple[float, float],
    c1: tuple[float, float],
    c2: tuple[float, float],
    p3: tuple[float, float],
    t: float,
) -> tuple[float, float]:
    u = 1.0 - t
    return (
        (u**3 * p0[0]) + (3 * u * u * t * c1[0]) + (3 * u * t * t * c2[0]) + (t**3 * p3[0]),
        (u**3 * p0[1]) + (3 * u * u * t * c1[1]) + (3 * u * t * t * c2[1]) + (t**3 * p3[1]),
    )


def chain(
    start: tuple[float, float],
    segments: list[tuple[tuple[float, float], tuple[float, float], tuple[float, float]]],
    steps: int = 4,
) -> list[tuple[float, float]]:
    """Append cubic segments (control1, control2, end) to a polyline."""
    points = [start]
    current = start
    for c1, c2, end in segments:
        for index in range(1, steps + 1):
            points.append(cubic_point(current, c1, c2, end, index / steps))
        current = end
    return [(r2(x), r2(y)) for x, y in points]


def mirror(points: list[tuple[float, float]]) -> list[tuple[float, float]]:
    return [(r2(DESIGN_WIDTH - x), y) for x, y in reversed(points)]


def circle(cx: float, cy: float, rx: float, ry: float, count: int = 14) -> list[tuple[float, float]]:
    return [
        (r2(cx + rx * math.cos(2.0 * math.pi * i / count)),
         r2(cy + ry * math.sin(2.0 * math.pi * i / count)))
        for i in range(count)
    ]


def smoothstep(t: float) -> float:
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def mix(a: str, b: str, amount: float) -> dict[str, float]:
    weight = r4(max(0.0, min(1.0, amount)))
    if weight <= 0.0:
        return {a: 1.0}
    if weight >= 1.0:
        return {b: 1.0}
    return {a: r4(1.0 - weight), b: weight}


def manual_weights(entries: list[dict[str, float]]) -> dict[str, list]:
    bone_rows: list[list[str]] = []
    value_rows: list[list[float]] = []
    for entry in entries:
        names = [name for name, value in entry.items() if value > 0.0]
        bone_rows.append(names)
        value_rows.append([r4(entry[name]) for name in names])
    return {"bones": bone_rows, "weights": value_rows}


def flatten(points: list[tuple[float, float]]) -> list[float]:
    result: list[float] = []
    for x, y in points:
        result.extend([r2(x), r2(y)])
    return result


def variant(
    variant_id: str,
    points: list[tuple[float, float]],
    color_slot: str,
    weights: list[dict[str, float]],
    stroke: bool = True,
) -> dict:
    used = sorted({name for row in weights for name, value in row.items() if value > 0.0})
    result = {
        "id": variant_id,
        "outline": {"points": flatten(points), "closed": True},
        "bones": used,
        "colorSlots": [color_slot],
        "weights": manual_weights(weights),
    }
    if not stroke:
        result["stroke"] = False
    return result


def body_slot(name: str, draw_order: int, item: dict) -> dict:
    return {"name": name, "drawOrder": draw_order, "variants": [item]}


def multi_body_slot(name: str, draw_order: int, variants: list[dict]) -> dict:
    return {"name": name, "drawOrder": draw_order, "mode": "multi", "variants": variants}


# ────────────────────────────── skeleton ──────────────────────────────


BONES = [
    {"name": "root", "parent": None, "head": [500, 1450], "tail": [500, 1400]},
    {"name": "hips", "parent": "root", "head": [500, 830], "tail": [500, 710], "deformer": True},
    {"name": "spine", "parent": "hips", "head": [500, 710], "tail": [500, 580], "deformer": True},
    {"name": "chest", "parent": "spine", "head": [500, 580], "tail": [500, 440], "deformer": True},
    {"name": "neck", "parent": "chest", "head": [500, 440], "tail": [500, 380], "deformer": True},
    {"name": "head", "parent": "neck", "head": [500, 380], "tail": [500, 180], "deformer": True},
    {"name": "face.jaw", "parent": "head", "head": [500, 296], "tail": [500, 390], "deformer": True},
    {"name": "arm.L.up", "parent": "chest", "head": [670, 490], "tail": [722, 685]},
    {"name": "arm.L.fore", "parent": "arm.L.up", "head": [722, 685], "tail": [774, 895]},
    {"name": "arm.L.hand", "parent": "arm.L.fore", "head": [774, 895], "tail": [800, 965]},
    {"name": "arm.R.up", "parent": "chest", "head": [330, 490], "tail": [278, 685]},
    {"name": "arm.R.fore", "parent": "arm.R.up", "head": [278, 685], "tail": [226, 895]},
    {"name": "arm.R.hand", "parent": "arm.R.fore", "head": [226, 895], "tail": [200, 965]},
    {"name": "leg.L.thigh", "parent": "hips", "head": [566, 840], "tail": [558, 1090]},
    {"name": "leg.L.shin", "parent": "leg.L.thigh", "head": [558, 1090], "tail": [557, 1330]},
    {"name": "leg.L.foot", "parent": "leg.L.shin", "head": [557, 1330], "tail": [596, 1415]},
    {"name": "leg.R.thigh", "parent": "hips", "head": [434, 840], "tail": [442, 1090]},
    {"name": "leg.R.shin", "parent": "leg.R.thigh", "head": [442, 1090], "tail": [443, 1330]},
    {"name": "leg.R.foot", "parent": "leg.R.shin", "head": [443, 1330], "tail": [404, 1415]},
]

JOINTS = [
    {"name": "waist", "bone": "spine", "at": [500, 710], "dof": "all", "min": -18, "max": 18},
    {"name": "neck.base", "bone": "neck", "at": [500, 440], "dof": "all", "min": -28, "max": 28},
    {"name": "shoulder.L", "bone": "arm.L.up", "at": [670, 490], "dof": "all"},
    {"name": "shoulder.R", "bone": "arm.R.up", "at": [330, 490], "dof": "all"},
    {"name": "elbow.L", "bone": "arm.L.fore", "at": [722, 685], "dof": "hinge", "min": 0, "max": 145},
    {"name": "elbow.R", "bone": "arm.R.fore", "at": [278, 685], "dof": "hinge", "min": -145, "max": 0},
    {"name": "hip.L", "bone": "leg.L.thigh", "at": [566, 840], "dof": "all"},
    {"name": "hip.R", "bone": "leg.R.thigh", "at": [434, 840], "dof": "all"},
    {"name": "knee.L", "bone": "leg.L.shin", "at": [558, 1090], "dof": "hinge", "min": -140, "max": 0},
    {"name": "knee.R", "bone": "leg.R.shin", "at": [442, 1090], "dof": "hinge", "min": 0, "max": 140},
]


# ────────────────────────────── weights ──────────────────────────────


def head_weight(x: float, y: float) -> dict[str, float]:
    return mix("head", "face.jaw", smoothstep((y - 274.0) / (392.0 - 274.0)))


def neck_weight(x: float, y: float) -> dict[str, float]:
    return mix("neck", "chest", smoothstep((y - 438.0) / 38.0))


def torso_weight(x: float, y: float) -> dict[str, float]:
    if y < 552.0:
        return {"chest": 1.0}
    if y < 670.0:
        return mix("chest", "spine", smoothstep((y - 552.0) / 118.0))
    if y < 735.0:
        return {"spine": 1.0}
    if y < 815.0:
        return mix("spine", "hips", smoothstep((y - 735.0) / 80.0))
    return {"hips": 1.0}


def arm_weight(x: float, y: float, side: str) -> dict[str, float]:
    upper = f"arm.{side}.up"
    fore = f"arm.{side}.fore"
    hand = f"arm.{side}.hand"
    if y < 505.0:
        return mix("chest", upper, smoothstep((y - 476.0) / 29.0))
    if y < 646.0:
        return {upper: 1.0}
    if y < 722.0:
        return mix(upper, fore, smoothstep((y - 646.0) / 76.0))
    if y < 845.0:
        return {fore: 1.0}
    if y < 920.0:
        return mix(fore, hand, smoothstep((y - 845.0) / 75.0))
    return {hand: 1.0}


def leg_weight(x: float, y: float, side: str) -> dict[str, float]:
    if abs(x - CENTER_X) < 6.0 and y < 870.0:
        return {"hips": 1.0}
    thigh = f"leg.{side}.thigh"
    shin = f"leg.{side}.shin"
    foot = f"leg.{side}.foot"
    if y < 865.0:
        return mix("hips", thigh, smoothstep((y - 810.0) / 55.0))
    if y < 1035.0:
        return {thigh: 1.0}
    if y < 1130.0:
        return mix(thigh, shin, smoothstep((y - 1035.0) / 95.0))
    if y < 1290.0:
        return {shin: 1.0}
    if y < 1360.0:
        return mix(shin, foot, smoothstep((y - 1290.0) / 70.0))
    return {foot: 1.0}


def mirror_weights(entries: list[dict[str, float]]) -> list[dict[str, float]]:
    result: list[dict[str, float]] = []
    for entry in reversed(entries):
        result.append({name.replace(".L", ".R"): value for name, value in entry.items()})
    return result


# ────────────────────────────── silhouette ──────────────────────────────


def build_body() -> tuple[list[tuple[float, float]], list[dict[str, float]]]:
    """Trace the image-right half from crown to crotch, then mirror it."""
    sections: list[tuple[list[tuple[float, float]], object]] = []

    head = chain(
        (500, 92),
        [
            ((520, 92), (532, 96), (542, 100)),
            ((560, 112), (570, 124), (578, 139)),
            ((586, 158), (590, 178), (590, 200)),
            ((591, 220), (591, 236), (590, 252)),
            ((599, 258), (607, 265), (610, 274)),
            ((614, 286), (613, 298), (610, 306)),
            ((604, 315), (598, 321), (592, 322)),
            ((589, 332), (587, 343), (584, 355)),
            ((578, 374), (570, 385), (563, 392)),
            ((553, 394), (546, 393), (540, 392)),
        ],
    )
    sections.append((head, lambda x, y: head_weight(x, y)))

    neck = chain(
        head[-1],
        [
            ((540, 407), (540, 424), (540, 438)),
            ((541, 447), (546, 451), (555, 455)),
            ((590, 462), (620, 471), (650, 480)),
        ],
    )
    sections.append((neck, lambda x, y: neck_weight(x, y)))

    arm = chain(
        neck[-1],
        [
            ((670, 486), (690, 491), (706, 498)),
            ((724, 512), (736, 529), (742, 548)),
            ((746, 568), (750, 589), (750, 610)),
            ((752, 632), (752, 651), (752, 672)),
            ((752, 688), (748, 699), (738, 708)),
            ((744, 724), (758, 737), (766, 748)),
            ((775, 780), (782, 812), (784, 840)),
            ((785, 860), (789, 878), (790, 895)),
            ((803, 910), (813, 922), (818, 936)),
            ((824, 952), (830, 965), (832, 978)),
            ((833, 992), (829, 1001), (822, 1007)),
            ((814, 1010), (806, 1006), (800, 1004)),
            ((795, 996), (790, 988), (786, 978)),
            ((786, 968), (783, 958), (780, 950)),
            ((767, 951), (756, 957), (745, 955)),
            ((737, 948), (735, 940), (742, 931)),
            ((751, 920), (760, 910), (766, 900)),
            ((768, 892), (769, 888), (768, 884)),
            ((758, 866), (751, 849), (744, 832)),
            ((732, 802), (724, 771), (716, 739)),
            ((709, 723), (702, 708), (698, 700)),
            ((690, 682), (682, 670), (678, 660)),
            ((664, 628), (654, 601), (646, 571)),
            ((638, 548), (628, 541), (620, 535)),
        ],
    )
    sections.append((arm, lambda x, y: arm_weight(x, y, "L")))

    torso = chain(
        arm[-1],
        [
            ((619, 555), (615, 574), (614, 596)),
            ((603, 624), (589, 648), (578, 672)),
            ((579, 695), (581, 714), (588, 734)),
            ((597, 758), (607, 780), (614, 808)),
            ((618, 819), (622, 829), (624, 842)),
        ],
    )
    sections.append((torso, lambda x, y: torso_weight(x, y)))

    leg = chain(
        torso[-1],
        [
            ((628, 860), (632, 880), (632, 900)),
            ((632, 940), (628, 975), (624, 1010)),
            ((619, 1037), (617, 1060), (614, 1080)),
            ((616, 1100), (620, 1118), (622, 1135)),
            ((629, 1155), (636, 1172), (636, 1190)),
            ((632, 1235), (624, 1270), (620, 1300)),
            ((620, 1316), (620, 1332), (614, 1348)),
            ((619, 1370), (627, 1384), (632, 1396)),
            ((635, 1408), (638, 1417), (636, 1426)),
            ((634, 1438), (627, 1446), (616, 1448)),
            ((602, 1452), (580, 1452), (566, 1450)),
            ((554, 1445), (546, 1440), (544, 1434)),
            ((541, 1420), (542, 1408), (546, 1398)),
            ((548, 1380), (550, 1365), (553, 1350)),
            ((552, 1334), (552, 1320), (554, 1310)),
            ((556, 1290), (560, 1270), (562, 1245)),
            ((564, 1210), (554, 1170), (546, 1130)),
            ((544, 1105), (539, 1087), (536, 1065)),
            ((531, 1020), (521, 982), (516, 940)),
            ((512, 910), (514, 886), (514, 865)),
            ((510, 852), (504, 844), (500, 842)),
        ],
    )
    sections.append((leg, lambda x, y: leg_weight(x, y, "L")))

    points: list[tuple[float, float]] = []
    weights: list[dict[str, float]] = []
    for index, (section, weight_fn) in enumerate(sections):
        start = 0 if index == 0 else 1
        for x, y in section[start:]:
            points.append((x, y))
            weights.append(weight_fn(x, y))

    full_points = list(points) + [(r2(DESIGN_WIDTH - x), y) for x, y in reversed(points[1:-1])]
    full_weights = list(weights) + mirror_weights(weights[1:-1])
    return full_points, full_weights


# ────────────────────────────── face and hair ──────────────────────────────


def build_hair() -> list[tuple[float, float]]:
    # A side-parted crop gives the head a readable hairstyle instead of a symmetric helmet.
    points = chain(
        (428, 238),
        [
            ((420, 228), (414, 216), (410, 198)),
            ((406, 170), (418, 142), (438, 124)),
            ((460, 104), (480, 94), (502, 92)),
            ((536, 88), (562, 100), (582, 120)),
            ((600, 140), (608, 170), (608, 198)),
            ((608, 218), (604, 232), (596, 244)),
            ((590, 258), (584, 266), (578, 266)),
            ((576, 254), (575, 244), (574, 232)),
            ((567, 214), (557, 199), (546, 188)),
            ((552, 176), (558, 168), (560, 162)),
            ((542, 158), (520, 162), (502, 170)),
            ((478, 178), (458, 190), (448, 210)),
            ((442, 222), (434, 232), (428, 238)),
        ],
        steps=4,
    )
    return points[:-1]


def build_brow() -> list[tuple[float, float]]:
    return [
        (523, 222), (533, 215), (546, 211), (559, 211), (569, 216), (574, 224),
        (570, 229), (558, 223), (544, 220), (531, 222), (523, 227),
    ]


def build_eye_white() -> list[tuple[float, float]]:
    return chain(
        (522, 257),
        [
            ((531, 248), (539, 246), (546, 246)),
            ((553, 247), (559, 251), (562, 256)),
            ((559, 262), (552, 265), (546, 266)),
            ((536, 266), (528, 262), (522, 257)),
        ],
        steps=4,
    )


def build_nose() -> list[tuple[float, float]]:
    return [
        (504, 272), (508, 280), (509, 300), (514, 316), (514, 324),
        (508, 329), (497, 328), (491, 321), (497, 318), (502, 317),
        (502, 301), (501, 282),
    ]


def build_mouth() -> list[tuple[float, float]]:
    return [
        (477, 345), (487, 340), (500, 342), (513, 340), (523, 345),
        (514, 350), (500, 353), (486, 350),
    ]


def build_shading() -> list[dict]:
    """Soft-fill anatomy cues that follow the same weights without getting dark outlines."""
    variants: list[dict] = []

    def add(variant_id: str, points: list[tuple[float, float]], color: str, weight_fn) -> None:
        variants.append(variant(
            variant_id, points, color, [weight_fn(x, y) for x, y in points], stroke=False))

    under_chin = [
        (471, 388), (500, 394), (529, 388), (528, 411), (515, 427),
        (500, 433), (485, 427), (472, 411),
    ]
    add("shade.00-chin", under_chin, "skin.shade", lambda x, y: neck_weight(x, y))

    clavicle = [
        (517, 476), (544, 470), (584, 468), (624, 474), (644, 486),
        (641, 492), (618, 482), (584, 477), (548, 478), (521, 484),
    ]
    add("shade.01-clavicle.L", clavicle, "skin.shade", torso_weight)
    add("shade.02-clavicle.R", mirror(clavicle), "skin.shade", torso_weight)

    pectoral = [
        (514, 519), (544, 528), (583, 531), (612, 524), (628, 513),
        (626, 528), (602, 543), (560, 548), (519, 539),
    ]
    add("shade.03-pectoral.L", pectoral, "skin.shade", torso_weight)
    add("shade.04-pectoral.R", mirror(pectoral), "skin.shade", torso_weight)

    sternum = [(498, 536), (502, 536), (501, 567), (499, 567)]
    add("shade.05-sternum", sternum, "skin.shade", torso_weight)

    for index, y in enumerate((617, 663), start=6):
        ab = [
            (506, y - 3), (523, y + 1), (537, y - 3), (538, y + 3),
            (523, y + 6), (507, y + 3),
        ]
        add(f"shade.{index:02d}-ab.L", ab, "skin.shade", torso_weight)
        add(f"shade.{index + 1:02d}-ab.R", mirror(ab), "skin.shade", torso_weight)

    add("shade.10-navel", circle(500, 787, 4.2, 5.8, 10), "skin.detail", torso_weight)

    thigh = [
        (524, 872), (520, 912), (526, 965), (538, 1030), (548, 1070),
        (555, 1040), (545, 985), (534, 930), (532, 884),
    ]
    add("shade.11-thigh.L", thigh, "skin.shade", lambda x, y: leg_weight(x, y, "L"))
    add("shade.12-thigh.R", mirror(thigh), "skin.shade", lambda x, y: leg_weight(x, y, "R"))

    knee = [
        (542, 1095), (572, 1104), (598, 1098), (612, 1085),
        (604, 1105), (574, 1113), (542, 1107),
    ]
    add("shade.13-knee.L", knee, "skin.shade", lambda x, y: leg_weight(x, y, "L"))
    add("shade.14-knee.R", mirror(knee), "skin.shade", lambda x, y: leg_weight(x, y, "R"))

    biceps = [
        (648, 552), (665, 580), (679, 615), (669, 631),
        (650, 607), (637, 574),
    ]
    add("shade.15-biceps.L", biceps, "skin.shade", lambda x, y: arm_weight(x, y, "L"))
    add("shade.16-biceps.R", mirror(biceps), "skin.shade", lambda x, y: arm_weight(x, y, "R"))

    forearm = [
        (724, 742), (742, 785), (760, 842), (751, 854),
        (733, 806), (716, 762),
    ]
    add("shade.17-forearm.L", forearm, "skin.shade", lambda x, y: arm_weight(x, y, "L"))
    add("shade.18-forearm.R", mirror(forearm), "skin.shade", lambda x, y: arm_weight(x, y, "R"))
    return variants


# ────────────────────────────── assembly ──────────────────────────────


def build_asset() -> dict:
    slots: list[dict] = []
    body_points, body_weights = build_body()
    slots.append(body_slot("body", 10, variant("body.A", body_points, "skin", body_weights)))
    slots.append(multi_body_slot("anatomy.shade", 20, build_shading()))

    hair = build_hair()
    slots.append(body_slot("hair", 50, variant("hair.A", hair, "hair", [{"head": 1.0}] * len(hair))))

    head_only = [{"head": 1.0}]

    def mirrored_feature(base: str, order: int, points: list[tuple[float, float]], color: str) -> None:
        for side, shape in (("L", points), ("R", mirror(points))):
            slots.append(body_slot(f"{base}.{side}", order, variant(
                f"{base}.{side}.A", shape, color, head_only * len(shape))))

    mirrored_feature("brow", 52, build_brow(), "hair")

    eye = build_eye_white()
    mirrored_feature("eye.white", 53, eye, "eye.white")
    mirrored_feature("eye.iris", 54, circle(544.5, 256.0, 8.5, 8.5), "iris")
    mirrored_feature("eye.pupil", 55, circle(545.0, 256.0, 4.0, 4.0, 12), "pupil")
    mirrored_feature("eye.light", 56, circle(542.5, 253.0, 2.0, 2.0, 10), "eye.white")

    nose = build_nose()
    slots.append(body_slot("nose", 57, variant("nose.A", nose, "skin.shade", head_only * len(nose))))

    mouth = build_mouth()
    mouth_weight = {"head": 0.3, "face.jaw": 0.7}
    slots.append(body_slot("mouth", 58, variant("mouth.A", mouth, "mouth", [mouth_weight] * len(mouth))))

    return {
        "formatVersion": 1,
        "name": "StudioMaleReference",
        "palette": [
            {"name": "skin", "color": "#d9a37d"},
            {"name": "skin.shade", "color": "#b97f61"},
            {"name": "skin.detail", "color": "#996750"},
            {"name": "hair", "color": "#30241f"},
            {"name": "eye.white", "color": "#f4ece1"},
            {"name": "iris", "color": "#725036"},
            {"name": "pupil", "color": "#1d1715"},
            {"name": "mouth", "color": "#a65e57"},
        ],
        "body": {
            "designWidth": DESIGN_WIDTH,
            "designHeight": DESIGN_HEIGHT,
            "bones": BONES,
            "joints": JOINTS,
            "bodyParams": [
                {"name": "height", "min": 0.88, "max": 1.06, "default": 1.0},
                {"name": "weight", "min": 0.86, "max": 1.14, "default": 1.0},
                {"name": "faceRoundness", "min": 0.82, "max": 1.18, "default": 1.0},
            ],
            "bodyParamRules": [
                {"param": "height", "bone": "hips", "kind": "translateY", "atMin": -74.4, "atMax": 37.2},
                {"param": "height", "bone": "hips", "kind": "scaleY", "atMin": 0.88, "atMax": 1.06},
                {"param": "weight", "bone": "hips", "kind": "scaleX", "atMin": 0.86, "atMax": 1.14},
                {"param": "weight", "bone": "neck", "kind": "scaleX", "atMin": 1.14, "atMax": 0.86},
                {"param": "faceRoundness", "bone": "face.jaw", "kind": "scaleX", "atMin": 0.82, "atMax": 1.18},
                {"param": "faceRoundness", "bone": "face.jaw", "kind": "scaleY", "atMin": 1.04, "atMax": 0.96},
            ],
            "bodySlots": slots,
            "garmentSlots": [],
        },
    }


def main() -> int:
    output = OUT_DIR / "male_reference.json"
    output.parent.mkdir(parents=True, exist_ok=True)
    asset = build_asset()
    output.write_text(json.dumps(asset, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    slot_count = len(asset["body"]["bodySlots"])
    body = next(slot for slot in asset["body"]["bodySlots"] if slot["name"] == "body")
    point_count = len(body["variants"][0]["outline"]["points"]) // 2
    print(
        f"wrote {output}: {len(BONES)} bones, {len(JOINTS)} joints, {slot_count} body slots, "
        f"{point_count} silhouette vertices, {len(asset['body']['bodyParams'])} parameters"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
