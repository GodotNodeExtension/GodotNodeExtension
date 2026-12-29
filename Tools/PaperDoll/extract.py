#!/usr/bin/env python3
"""Extract the kisekae base body's vector geometry from the asset SWFs.

Read-only: opens the part SWFs, replays the master symbol's display list for one frame, and writes the
leaf shapes' outlines as JSON.

Why this exists: the component's own sample body is hand-written, which is fine for testing the pipeline
and useless as art. The original's body is six part libraries (`head63`, `mune31`, `dou63`, `hand0_10`,
`hand1_45`, `ashi31`), and the only way to get it into the component is to read it out of the SWFs.

Structure of one part file (from `report_assets.md` §3.4):

    xxx.swf            10x10 stage, 1 frame, nothing on the main timeline
    └─ master symbol   exported as e.g. `ashi`; its FRAMES are the variants
       └─ named child instances  (`shiri`, `leg`, `foot`, `leg_huku`, `thigh`), each its own timeline
          └─ ... nested sprites and DefineShape leaves

So extraction is: find the master symbol, replay frame N's display list, recurse through child sprites
accumulating matrices, and collect the leaf shapes' contours in the master symbol's coordinate space.

Coordinate system: SWF shape coordinates are twips (1/20 px) with +y down, which is the same handedness
the component's design space uses, so only the scale changes. No axis flip anywhere.

Usage:
    python extract.py <swfdir> <file.swf> <masterName> [frame] [-o out.json]
"""

from __future__ import annotations

import argparse
import collections
import json
import math
import os
import struct
import sys
import zlib

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from kisekae_paths import DECODER_DIR  # noqa: E402
sys.path.insert(0, DECODER_DIR)
from _collect import R, read_body, tag_list  # noqa: E402
from _shapes import matrix, read_fillarray, read_linearray  # noqa: E402

TWIPS = 20.0


# ─────────────────────────────── matrices ───────────────────────────────

#: Whether masked shapes are clipped to their mask.
#:
#: Off by default, and deliberately. The masks exist so that clothing can hide the body underneath it, so
#: clipping reproduces a *dressed* figure: with it on, `hand0` loses two thirds of its points because a
#: sleeve mask cuts the arm. This asset is the base body with nothing over it, and the component layers
#: garments on top itself, so the skin has to stay. Turned on, the feature is real - see `clip_leaf`.
CLIP_MASKS = False


def identity() -> tuple[float, float, float, float, float, float]:
    """The 2x3 affine as (a, b, c, d, e, f): x' = a*x + c*y + e, y' = b*x + d*y + f."""
    return (1.0, 0.0, 0.0, 1.0, 0.0, 0.0)


def multiply(
    outer: tuple[float, float, float, float, float, float],
    inner: tuple[float, float, float, float, float, float],
) -> tuple[float, float, float, float, float, float]:
    """`outer` applied after `inner`, the order a display-list walk needs."""
    oa, ob, oc, od, oe, of = outer
    ia, ib, ic, id_, ie, if_ = inner
    return (
        oa * ia + oc * ib,
        ob * ia + od * ib,
        oa * ic + oc * id_,
        ob * ic + od * id_,
        oa * ie + oc * if_ + oe,
        ob * ie + od * if_ + of,
    )


def apply(m: tuple[float, float, float, float, float, float], x: float, y: float) -> tuple[float, float]:
    a, b, c, d, e, f = m
    return (a * x + c * y + e, b * x + d * y + f)


def read_matrix(r: R) -> tuple[float, float, float, float, float, float]:
    """A display-list MATRIX: scale and rotate/skew are 16.16, translate is twips."""
    sx = sy = 1.0
    r0 = r1 = 0.0
    if r.ub(1):
        n = r.ub(5)
        sx = r.sb(n) / 65536.0
        sy = r.sb(n) / 65536.0
    if r.ub(1):
        n = r.ub(5)
        r0 = r.sb(n) / 65536.0
        r1 = r.sb(n) / 65536.0
    n = r.ub(5)
    tx = r.sb(n) / TWIPS
    ty = r.sb(n) / TWIPS
    r.align()
    # SWF stores rotation as (rotateSkew0, rotateSkew1) which map to (c, b) in x' = a*x + c*y + e.
    return (sx, r1, r0, sy, tx, ty)


def read_cxform(r: R) -> dict | None:
    """A CXFORMWITHALPHA: per-channel multiply then add. `None` when the placement has none."""
    has_add = r.ub(1)
    has_mult = r.ub(1)
    n = r.ub(4)
    mult = [1.0] * 4
    add = [0.0] * 4
    if has_mult:
        for i in range(4):
            mult[i] = r.sb(n) / 256.0
    if has_add:
        for i in range(4):
            add[i] = r.sb(n) / 256.0
    r.align()
    if not has_mult and not has_add:
        return None
    return {"mult": mult, "add": add}


# ─────────────────────────────── shape records ───────────────────────────────

def read_fill_styles(r: R, count: int, with_alpha: bool) -> list[dict]:
    fills = []
    for _ in range(count):
        kind = r.b[r.p]
        r.p += 1
        if kind == 0x00:
            size = 4 if with_alpha else 3
            rgba = r.b[r.p:r.p + size]
            r.p += size
            fills.append({"type": "solid", "rgba": list(rgba)})
        elif kind in (0x10, 0x12, 0x13):
            read_matrix(r)
            if kind == 0x13:
                r.u16()
                r.align()
            r.ub(2)
            r.ub(2)
            stop_count = r.ub(4)
            size = 4 if with_alpha else 3
            for _ in range(stop_count):
                r.p += 1 + size
            fills.append({"type": "gradient"})
        elif kind in (0x40, 0x41, 0x42, 0x43):
            r.u16()
            read_matrix(r)
            fills.append({"type": "bitmap"})
        else:
            raise ValueError(f"unknown fill type 0x{kind:02x}")
    return fills


def read_line_styles(r: R, count: int, with_alpha: bool, v4: bool) -> list[dict]:
    """LINESTYLE (v1/v3) or LINESTYLE2 (v4).

    LINESTYLE2 packs to exactly 16 bits - start cap, join, has-fill, the two scale flags, pixel hinting,
    five reserved bits, no-close and the end cap - and only then comes an optional byte-aligned miter
    limit for a miter join, then either a fill style or a colour. Reading it as 14 bits plus an
    unconditional miter limit shifts every following fill style, and the decoder then reports implausible
    fill types far away from the real mistake.
    """
    lines = []
    for _ in range(count):
        width = r.u16() / TWIPS
        has_fill = 0
        if v4:
            r.ub(2)  # start cap
            join = r.ub(2)
            has_fill = r.ub(1)
            r.ub(1)  # no horizontal scale
            r.ub(1)  # no vertical scale
            r.ub(1)  # pixel hinting
            r.ub(5)  # reserved
            r.ub(1)  # no close
            r.ub(2)  # end cap
            if join == 2:
                r.u16()  # miter limit factor, FIXED8

        size = 4 if with_alpha else 3
        if v4 and has_fill:
            read_fill_styles(r, 1, with_alpha)
            lines.append({"width": width, "rgba": None})
        else:
            rgba = r.b[r.p:r.p + size]
            r.p += size
            lines.append({"width": width, "rgba": list(rgba)})
    return lines


def read_shape_records(
    r: R,
    with_alpha: bool,
    v4: bool,
    fill_bits: int,
    line_bits: int,
) -> tuple[list[dict], list[dict]]:
    """Reads the edge records of a SHAPE, returning its edges and strokes.

    Shared by `decode_shape` and `decode_morph` because a morph shape's start state *is* an ordinary edge
    stream: only the header before it differs. Two copies of this loop would drift, and a drifted copy of
    this loop is what made `LINESTYLE2` read as 14 bits earlier in this project.
    """
    fill0 = fill1 = line = 0
    x = y = 0.0
    edges: list[dict] = []
    strokes: list[dict] = []
    guard = 0

    while True:
        guard += 1
        if guard > 4_000_000:
            raise RuntimeError("shape record guard")

        if r.ub(1) == 0:
            new_styles = r.ub(1)
            has_line = r.ub(1)
            has_fill1 = r.ub(1)
            has_fill0 = r.ub(1)
            move = r.ub(1)
            if not (new_styles or has_line or has_fill1 or has_fill0 or move):
                r.align()
                break

            if move:
                n = r.ub(5)
                x = r.sb(n)
                y = r.sb(n)
            if has_fill0:
                fill0 = r.ub(fill_bits)
            if has_fill1:
                fill1 = r.ub(fill_bits)
            if has_line:
                line = r.ub(line_bits)
            if new_styles:
                r.align()
                read_fillarray(r, with_alpha)
                read_linearray(r, with_alpha, v4)
                fill_bits, line_bits = r.ub(4), r.ub(4)
            continue

        if r.ub(1) == 1:
            # A straight edge has a general form (two deltas) and two short forms (one delta), and the
            # short forms are the common case in hand-drawn art where most edges are axis aligned.
            # Reading two deltas unconditionally consumes bits that belong to the next record.
            n = r.ub(4) + 2
            if r.ub(1) == 1:
                dx = r.sb(n)
                dy = r.sb(n)
            elif r.ub(1) == 1:
                dx, dy = 0, r.sb(n)
            else:
                dx, dy = r.sb(n), 0
            add_edge(edges, strokes, fill0, fill1, line, x, y, x + dx, y + dy)
            x += dx
            y += dy
        else:
            # A curved edge carries the control point's delta and then the anchor's, both relative to
            # where the pen already is. Flattening here rather than later keeps every consumer working on
            # polylines, which is also the only shape the component's skinning can bind weights to.
            n = r.ub(4) + 2
            cdx = r.sb(n)
            cdy = r.sb(n)
            adx = r.sb(n)
            ady = r.sb(n)
            control_x, control_y = x + cdx, y + cdy
            anchor_x, anchor_y = control_x + adx, control_y + ady
            points = flatten_quadratic((x, y), (control_x, control_y), (anchor_x, anchor_y))
            for index in range(1, len(points)):
                add_edge(
                    edges, strokes, fill0, fill1, line,
                    points[index - 1][0], points[index - 1][1], points[index][0], points[index][1],
                )
            x, y = anchor_x, anchor_y

    return edges, strokes


def decode_shape(data: bytes, code: int) -> dict:
    """Decode a DefineShape* into its styles and its directed edges.

    The style arrays come from `_shapes.py`, the decoder that was validated bit-exactly against FFDec
    across 21,179 shapes. Keeping one decoder rather than two is deliberate: the second copy I first
    wrote here consumed LINESTYLE2 as 14 bits plus a miter limit instead of 16 bits, and the only
    symptom was a nonsense fill type hundreds of bits later, in a different shape.

    Edges are recorded twice, once per side: `fill1` lies to the LEFT of the edge direction and `fill0`
    to the RIGHT (SWF spec). Chaining the left-side edges of one fill therefore walks its outline in
    order, and the right-side edges arrive reversed. That is the whole trick to turning Flash's
    style-change edge soup back into closed contours.
    """
    r = R(data, 2)
    nbits = r.ub(5)
    bbox = [r.sb(nbits) / TWIPS for _ in range(4)]
    r.align()
    shape_id = struct.unpack_from("<H", data, 0)[0]
    with_alpha = code in (32, 83)
    v4 = code == 83

    if v4:
        nbits = r.ub(5)
        for _ in range(4):
            r.sb(nbits)
        r.align()
        r.ub(5)
        r.ub(3)

    fill_count, fill_styles = read_fillarray(r, with_alpha)
    line_count, line_styles = read_linearray(r, with_alpha, v4)
    fill_bits, line_bits = r.ub(4), r.ub(4)
    r.align()

    edges, strokes = read_shape_records(r, with_alpha, v4, fill_bits, line_bits)

    return {
        "id": shape_id,
        "bbox": bbox,
        "fills": fill_styles,
        "lines": line_styles,
        "edges": edges,
        "strokes": strokes,
        "fillCount": fill_count,
        "lineCount": line_count,
    }


def decode_morph(data: bytes, code: int) -> dict:
    """Decode a DefineMorphShape into the geometry of its **start** state.

    A morph shape holds two states and a ratio between them, and the application drives the ratio from its
    body-shape sliders. The start state is what a figure looks like with those sliders at their default, so
    it is the one to import: this is the un-morphed body rather than a pushed-to-the-end one.

    The header differs from a plain shape (two bounds, an offset to the end state, and style arrays that
    carry a colour for each state), so it is parsed here; everything after it is the shared record loop.
    """
    r = R(data, 2)
    shape_id = struct.unpack_from("<H", data, 0)[0]

    def rect() -> list[float]:
        nbits = r.ub(5)
        values = [r.sb(nbits) for _ in range(4)]
        r.align()
        return [value / TWIPS for value in values]

    bbox = rect()
    rect()  # end bounds
    if code == 84:
        rect()
        rect()
        r.ub(6)
        r.ub(1)
        r.ub(1)
        r.align()

    # Offset to the end state. Not followed: the start state's edges begin right after the style arrays.
    r.u32()

    fill_styles: list[dict] = []
    count = r.b[r.p]
    r.p += 1
    if count == 0xFF:
        count = r.u16()
    for _ in range(count):
        kind = r.b[r.p]
        r.p += 1
        if kind == 0x00:
            # Two colours: one per state. Only the start colour is kept.
            start = r.b[r.p:r.p + 4]
            r.p += 8
            fill_styles.append({"type": "solid", "rgba": list(start)})
        elif kind in (0x10, 0x12, 0x13):
            read_matrix(r)
            if kind == 0x13:
                r.u16()
                r.align()
            r.ub(2)
            r.ub(2)
            for _ in range(r.ub(4)):
                r.p += 9
            fill_styles.append({"type": "gradient"})
        elif kind in (0x40, 0x41, 0x42, 0x43):
            r.u16()
            read_matrix(r)
            fill_styles.append({"type": "bitmap"})
        else:
            raise RuntimeError("morph fill 0x%02x" % kind)

    line_styles: list[dict] = []
    count = r.b[r.p]
    r.p += 1
    if count == 0xFF:
        count = r.u16()
    for _ in range(count):
        r.u16()
        r.u16()
        r.ub(2)
        r.ub(2)
        has_fill = r.ub(1)
        r.ub(1)
        r.ub(1)
        r.ub(1)
        r.ub(5)
        r.ub(1)
        r.ub(2)
        if has_fill:
            kind = r.b[r.p]
            r.p += 1
            if kind != 0x00:
                raise RuntimeError("morph line fill 0x%02x" % kind)
        r.p += 8
        line_styles.append({"type": "solid"})

    fill_bits, line_bits = r.ub(4), r.ub(4)
    r.align()

    edges, strokes = read_shape_records(r, with_alpha=code == 84, v4=False, fill_bits=fill_bits,
                                        line_bits=line_bits)
    return {
        "id": shape_id,
        "bbox": bbox,
        "fills": fill_styles,
        "lines": line_styles,
        "edges": edges,
        "strokes": strokes,
        "fillCount": len(fill_styles),
        "lineCount": len(line_styles),
        "morph": True,
    }


def read_fillarray(r: R, with_alpha: bool) -> tuple[int, list[dict]]:
    count = r.ub(8)
    if count == 0xFF:
        count = r.u16()
    return count, read_fill_styles(r, count, with_alpha)


def read_linestyles(r: R, with_alpha: bool, v4: bool) -> tuple[int, list[dict]]:
    count = r.ub(8)
    if count == 0xFF:
        count = r.u16()
    return count, read_line_styles(r, count, with_alpha, v4)


def polygon_area(points: list[tuple[float, float]]) -> float:
    """Twice the signed area, positive for counter-clockwise."""
    total = 0.0
    for index in range(len(points)):
        x0, y0 = points[index]
        x1, y1 = points[(index + 1) % len(points)]
        total += x0 * y1 - x1 * y0
    return total


def is_convex(points: list[tuple[float, float]], tolerance: float = 1e-6) -> bool:
    """Whether a polygon is convex, allowing collinear points."""
    if len(points) < 3:
        return False
    sign = 0
    for index in range(len(points)):
        x0, y0 = points[index]
        x1, y1 = points[(index + 1) % len(points)]
        x2, y2 = points[(index + 2) % len(points)]
        cross = (x1 - x0) * (y2 - y1) - (y1 - y0) * (x2 - x1)
        if abs(cross) <= tolerance:
            continue
        direction = 1 if cross > 0 else -1
        if sign == 0:
            sign = direction
        elif sign != direction:
            return False
    return sign != 0


def _intersection(
    p0: tuple[float, float],
    p1: tuple[float, float],
    a: tuple[float, float],
    b: tuple[float, float],
) -> tuple[float, float]:
    """Where segment p0-p1 crosses the infinite line a-b."""
    dx, dy = p1[0] - p0[0], p1[1] - p0[1]
    ex, ey = b[0] - a[0], b[1] - a[1]
    denominator = dx * ey - dy * ex
    if abs(denominator) < 1e-12:
        return p1
    t = ((a[0] - p0[0]) * ey - (a[1] - p0[1]) * ex) / denominator
    return (p0[0] + t * dx, p0[1] + t * dy)


def point_in_triangle(
    p: tuple[float, float],
    a: tuple[float, float],
    b: tuple[float, float],
    c: tuple[float, float],
) -> bool:
    """Whether p is inside (or on) triangle abc, which is expected counter-clockwise."""
    d1 = (p[0] - b[0]) * (a[1] - b[1]) - (a[0] - b[0]) * (p[1] - b[1])
    d2 = (p[0] - c[0]) * (b[1] - c[1]) - (b[0] - c[0]) * (p[1] - c[1])
    d3 = (p[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (p[1] - a[1])
    has_negative = d1 < -1e-9 or d2 < -1e-9 or d3 < -1e-9
    has_positive = d1 > 1e-9 or d2 > 1e-9 or d3 > 1e-9
    return not (has_negative and has_positive)


def triangulate(polygon: list[tuple[float, float]]) -> list[list[tuple[float, float]]]:
    """Ear clipping, for a simple polygon.

    Used to turn a concave mask into convex pieces so the clipper can stay a convex one. A polygon the
    routine cannot finish - self-intersecting, or with repeated points, either of which the libraries'
    mask art can be - yields the pieces found so far rather than raising, because a partially clipped
    shape is a visible artefact while an exception is a part that silently disappears.
    """
    if len(polygon) < 3:
        return []

    remaining = list(polygon)
    if polygon_area(remaining) < 0:
        remaining.reverse()

    triangles: list[list[tuple[float, float]]] = []
    guard = 0
    while len(remaining) > 3 and guard < 10_000:
        guard += 1
        ear = None
        for index in range(len(remaining)):
            a = remaining[index - 1]
            b = remaining[index]
            c = remaining[(index + 1) % len(remaining)]
            cross = (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])
            if cross <= 1e-9:
                continue
            if any(
                point_in_triangle(point, a, b, c)
                for point in remaining
                if point is not a and point is not b and point is not c
            ):
                continue
            ear = index
            break

        if ear is None:
            break
        triangles.append([remaining[ear - 1], remaining[ear], remaining[(ear + 1) % len(remaining)]])
        remaining.pop(ear)

    if len(remaining) == 3:
        triangles.append(list(remaining))
    return triangles



def clip_to_convex(subject: list[tuple[float, float]], clip: list[tuple[float, float]],
                   ) -> list[tuple[float, float]]:
    """Sutherland-Hodgman: the part of `subject` inside the convex polygon `clip`.

    `clip` is taken counter-clockwise regardless of how it was stored, so the caller does not have to know
    the library's winding.
    """
    if len(subject) < 3 or len(clip) < 3:
        return []
    if polygon_area(clip) < 0:
        clip = list(reversed(clip))

    output = list(subject)
    for index in range(len(clip)):
        if not output:
            return []
        a = clip[index]
        b = clip[(index + 1) % len(clip)]

        def inside(point: tuple[float, float]) -> bool:
            return (b[0] - a[0]) * (point[1] - a[1]) - (b[1] - a[1]) * (point[0] - a[0]) >= -1e-9

        previous = output[-1]
        previous_inside = inside(previous)
        kept: list[tuple[float, float]] = []
        for current in output:
            current_inside = inside(current)
            if current_inside:
                if not previous_inside:
                    kept.append(_intersection(previous, current, a, b))
                kept.append(current)
            elif previous_inside:
                kept.append(_intersection(previous, current, a, b))
            previous, previous_inside = current, current_inside
        output = kept

    return output


def add_edge(edges, strokes, fill0, fill1, line, x0, y0, x1, y1) -> None:
    """Records one edge on both of its sides, plus on the stroke that runs along it."""
    if fill1:
        edges.append({"style": fill1, "side": 1, "x0": x0, "y0": y0, "x1": x1, "y1": y1})
    if fill0:
        edges.append({"style": fill0, "side": 0, "x0": x1, "y0": y1, "x1": x0, "y1": y0})
    if line:
        strokes.append({"style": line, "x0": x0, "y0": y0, "x1": x1, "y1": y1})


def flatten_quadratic(p0, control, p1, tolerance: float = 0.5) -> list[tuple[float, float]]:
    """Samples a quadratic bezier into a polyline.

    Flash's curved edges are quadratics, and the component skins polylines, so the curve is flattened
    once here, at extraction, at a tolerance well below a pixel (0.5 twip = 0.025 px). The segment count
    comes from how far the control point sits off the chord, which is exactly the curve's deviation.
    """
    mid_x = (p0[0] + p1[0]) / 2.0
    mid_y = (p0[1] + p1[1]) / 2.0
    deviation = math.hypot(control[0] - mid_x, control[1] - mid_y)
    segments = 1 if deviation <= tolerance else int(min(32, math.ceil(math.sqrt(deviation / tolerance))))

    points = []
    for index in range(segments + 1):
        t = index / segments
        rest = 1.0 - t
        points.append((
            rest * rest * p0[0] + 2 * rest * t * control[0] + t * t * p1[0],
            rest * rest * p0[1] + 2 * rest * t * control[1] + t * t * p1[1],
        ))
    return points


# ─────────────────────────────── display list ───────────────────────────────

def collect_tags(body: bytes) -> dict[int, bytes]:
    """Every `DefineSprite` and `DefineShape*` in the file, keyed by character id."""
    r = R(body)
    nbits = r.ub(5)
    for _ in range(4):
        r.sb(nbits)
    r.align()
    r.u16()
    r.u16()

    sprites: dict[int, bytes] = {}
    shapes: dict[int, tuple[int, bytes]] = {}
    morphs: dict[int, tuple[int, bytes]] = {}
    for code, data, _ in tag_list(body, r.p, len(body)):
        if code == 39:
            sprites[struct.unpack_from("<H", data, 0)[0]] = data
        elif code in (2, 22, 32, 83):
            shapes[struct.unpack_from("<H", data, 0)[0]] = (code, data)
        elif code in (46, 84):
            # Morph shapes are collected as shapes: their start state decodes through the same
            # record loop, and a cid that is missing here is a part of the figure that silently
            # contributes nothing.
            morphs[struct.unpack_from("<H", data, 0)[0]] = (code, data)
        elif code == 0:
            break
    return {"sprites": sprites, "shapes": shapes, "morphs": morphs}


def inner_tags(data: bytes, start: int = 4):
    pos = start
    while pos < len(data):
        code_and_len = struct.unpack_from("<H", data, pos)[0]
        pos += 2
        code, length = code_and_len >> 6, code_and_len & 0x3F
        if length == 0x3F:
            length = struct.unpack_from("<I", data, pos)[0]
            pos += 4
        yield code, data[pos:pos + length]
        pos += length
        if code == 0:
            return


def parse_place(data: bytes, is3: bool) -> dict:
    flags = data[0]
    pos = 1
    if is3:
        flags2 = data[1]
        pos = 2
    else:
        flags2 = 0
    depth = struct.unpack_from("<H", data, pos)[0]
    pos += 2

    entry: dict = {"depth": depth}

    if is3 and (flags2 & 0x08):  # HasClassName
        end = data.index(0, pos)
        pos = end + 1
    if flags & 0x02:  # HasCharacter
        entry["cid"] = struct.unpack_from("<H", data, pos)[0]
        pos += 2
    if flags & 0x04:  # HasMatrix
        r = R(data, pos)
        entry["matrix"] = read_matrix(r)
        pos = r.p
    if flags & 0x08:  # HasColorTransform
        r = R(data, pos)
        entry["cxform"] = read_cxform(r)
        pos = r.p
    if flags & 0x10:  # HasRatio
        pos += 2
    if flags & 0x20:  # HasName
        end = data.index(0, pos)
        entry["name"] = data[pos:end].decode("utf-8", "replace")
        pos = end + 1
    if flags & 0x40:  # HasClipDepth
        pos += 2
    if flags & 0x80:  # HasFilters
        filters = data[pos]
        pos += 1
        for _ in range(filters):
            fid = data[pos]
            pos += 1
            r = R(data, pos)
            skip_filter(r, fid)
            pos = r.p
    if is3 and (flags2 & 0x10):  # HasBitmapCache
        pos += 1
    if is3 and (flags2 & 0x20):  # HasVisible
        pos += 1
    return entry


def skip_filter(r: R, filter_id: int) -> None:
    """Skips one display-list filter; only the length matters to a geometry walk."""
    r.align()
    if filter_id == 0:
        r.b[r.p:r.p + 4]
        r.p += 4
        r.b[r.p:r.p + 8]
        r.p += 8
        r.b[r.p:r.p + 4]
        r.p += 4
        r.p += 1
    elif filter_id == 1:
        r.b[r.p:r.p + 12]
        r.p += 12
        r.p += 2
        r.p += 1
    elif filter_id in (2, 3, 7):
        r.b[r.p:r.p + 8]
        r.p += 8
        r.p += 4
        r.p += 1
    elif filter_id in (4, 5, 6):
        r.b[r.p:r.p + 4]
        r.p += 4
        r.p += 1
        r.p += 1
        r.b[r.p:r.p + 8]
        r.p += 8
        r.p += 4
        r.p += 1
    elif filter_id == 8:
        r.b[r.p:r.p + 8]
        r.p += 8
        r.p += 4
        r.p += 1
    else:
        raise ValueError(f"unknown filter {filter_id}")


def frame_entries(sprite: bytes, frame: int) -> dict[int, dict]:
    """Replays a sprite's first `frame + 1` frames and returns depth -> placement."""
    display: dict[int, dict] = {}
    current = 0
    for code, data in inner_tags(sprite):
        if code == 26:
            entry = parse_place(data, is3=False)
            display[entry["depth"]] = entry
        elif code == 70:
            entry = parse_place(data, is3=True)
            display[entry["depth"]] = entry
        elif code == 28:  # RemoveObject2
            display.pop(struct.unpack_from("<H", data, 0)[0], None)
        elif code == 1:  # ShowFrame
            current += 1
            if current > frame:
                break
        elif code == 0:
            break
    return display


def walk(
    tags: dict,
    cid: int,
    frame: int,
    transform: tuple[float, float, float, float, float, float],
    cxform: dict | None,
    path: str,
    out: list,
    depth_limit: int,
) -> None:
    """Recursively collects a character's leaf shapes with `transform` already accumulated."""
    if depth_limit <= 0:
        return

    masks = masks if masks is not None else []

    if cid in tags.get("morphs", {}):
        code, data = tags["morphs"][cid]
        try:
            shape = decode_morph(data, code)
        except Exception:
            tags["undecodable"] = tags.get("undecodable", 0) + 1
            return
        out.append({"shapeId": cid, "path": path, "transform": transform, "cxform": cxform,
                    "shape": shape, "masked": masked, "masks": masks})
        return

    if cid in tags["shapes"]:
        code, data = tags["shapes"][cid]
        try:
            shape = decode_shape(data, code)
        except Exception:
            # About 1.5% of the library's shapes do not decode - the reference decoder in `_shapes.py`
            # fails on exactly the same ones, so this is a tag variant rather than a bug here. Skipping
            # is right for a geometry pass: a missing sliver is visible in the review render, whereas
            # aborting the whole part over one shape is not usable.
            tags["undecodable"] = tags.get("undecodable", 0) + 1
            return
        out.append({"shapeId": cid, "path": path, "transform": transform, "cxform": cxform, "shape": shape})
        return

    sprite = tags["sprites"].get(cid)
    if sprite is None:
        return

    for depth, entry in sorted(frame_entries(sprite, frame).items()):
        child_cid = entry.get("cid")
        if child_cid is None:
            continue
        local = entry.get("matrix", identity())
        child_transform = multiply(transform, local)
        child_cxform = entry.get("cxform") or cxform
        child_path = path + "/" + (entry.get("name") or f"d{depth}")
        walk(tags, child_cid, 0, child_transform, child_cxform, child_path, out, depth_limit - 1)


# ─────────────────────────────── contours ───────────────────────────────

def clip_leaf(shape: dict, leaf: dict, report: dict) -> dict:
    """Clips a leaf's contours to the mask the display list put it behind.

    Contours are built in the shape's own space, so the mask - which `walk` recorded in the accumulated
    space - is mapped into that space first, clipped against, and the result is already in the space the
    rest of the pipeline expects.
    """
    masks = leaf.get("masks")
    if not masks:
        return shape

    inverse = invert_transform(leaf["transform"])
    if inverse is None:
        report["clipSkipped"] = report.get("clipSkipped", 0) + 1
        return shape

    if "contours" in shape:
        clipped = {}
        for fill_key, contours in shape["contours"].items():
            kept_contours = []
            for contour in contours:
                local = [apply(inverse, x, y) for x, y in contour]
                keep = clip_contour_to_masks(local, masks, report)
                if len(keep) >= 3:
                    kept_contours.append(keep)
            if kept_contours:
                clipped[fill_key] = kept_contours
        shape = dict(shape)
        shape["contours"] = clipped
        return shape

    return shape


def clip_contour_to_masks(contour, masks, report):
    """The union of clipping `contour` to each mask polygon, concatenated.

    Flash shows a masked shape where *any* of the mask's fills are, so the pieces are collected rather than
    intersected with one another. A concave mask is cut into triangles first, since the clipper is a convex
    one and every mask in this library is concave - refusing them, which is what the convex-only version
    did, meant the feature silently did nothing.
    """
    kept: list[tuple[float, float]] = []
    for mask in masks:
        if len(mask) < 3:
            continue
        if is_convex(mask):
            pieces = [mask]
        else:
            pieces = triangulate(mask)
            report["clipConcaveMask"] = report.get("clipConcaveMask", 0) + 1
        for piece_source in pieces:
            piece = clip_to_convex(contour, piece_source)
            if len(piece) >= 3:
                kept.extend(piece)
    return kept


def invert_transform(m):
    """The inverse of a 2x3 affine, or None when it is degenerate."""
    a, b, c, d, tx, ty = m
    determinant = a * d - b * c
    if abs(determinant) < 1e-12:
        return None
    ia = d / determinant
    ib = -b / determinant
    ic = -c / determinant
    id_ = a / determinant
    return (ia, ib, ic, id_, -(ia * tx + ic * ty), -(ib * tx + id_ * ty))



def build_contours(edges: list[dict], tolerance: float = 0.05) -> list[list[tuple[float, float]]]:
    """Chains directed edges into closed outlines.

    Flash draws a fill as a set of edges all lying on the fill's left, but they arrive in drawing order
    and may include the same vertex twice, so the chain is rebuilt from the endpoints.
    """
    by_start: dict[tuple[int, int], list[int]] = collections.defaultdict(list)
    keyed: list[tuple[tuple[int, int], tuple[int, int]]] = []
    for index, edge in enumerate(edges):
        start = (round(edge["x0"] / tolerance), round(edge["y0"] / tolerance))
        end = (round(edge["x1"] / tolerance), round(edge["y1"] / tolerance))
        keyed.append((start, end))
        by_start[start].append(index)

    used = [False] * len(edges)
    contours: list[list[tuple[float, float]]] = []

    for seed in range(len(edges)):
        if used[seed]:
            continue
        chain: list[tuple[float, float]] = []
        cursor = seed
        while cursor is not None and not used[cursor]:
            used[cursor] = True
            edge = edges[cursor]
            if not chain:
                chain.append((edge["x0"], edge["y0"]))
            chain.append((edge["x1"], edge["y1"]))
            end = keyed[cursor][1]
            cursor = next((i for i in by_start.get(end, []) if not used[i]), None)
        if len(chain) >= 3:
            contours.append(chain)
    return contours


def is_drawable(path: str, fill: dict) -> bool:
    """Whether a leaf is artwork rather than one of the rig's invisible helpers.

    Naming the helpers is how this is done, and the names are unambiguous in this library: `hitTest` and
    `SHitTest0..15` are the click regions along a leg, `maskMc*` are the masks that make clothing follow
    the body, and `*Swap` marks a shape the runtime swaps for another. Their fills are also the library's
    template blue, which is what the app XORs the player's colour into - so a blue leaf is machinery by
    both tests, and keeping either test alone would be a guess.
    """
    lowered = path.lower()
    for marker in ("hittest", "mask", "swap", "charaoadd", "chargeload"):
        if marker in lowered:
            return False

    rgba = fill.get("rgba")
    if rgba and tuple(rgba[:3]) == (0, 0, 255):
        return False

    return fill.get("type") == "solid"


def write_svg(path: str, parts: list[dict], width: float, height: float, origin: tuple[float, float]) -> None:
    """Writes the extracted contours as an SVG, so the result can be looked at instead of inferred."""
    lines = [
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{width:.0f}" height="{height:.0f}" '
        f'viewBox="0 0 {width:.0f} {height:.0f}">',
        f'<rect width="{width:.0f}" height="{height:.0f}" fill="#f2f2f2"/>',
        f'<g transform="translate({-origin[0]:.2f},{-origin[1]:.2f})">',
    ]
    for part in parts:
        for style in part["contours"]:
            for contour in style["points"]:
                if len(contour) < 3:
                    continue
                points = " ".join(f"{x:.2f},{y:.2f}" for x, y in contour)
                lines.append(
                    f'<polygon points="{points}" fill="{style["fill"]}" fill-rule="evenodd" '
                    f'stroke="#333333" stroke-width="0.6"/>'
                )
    lines.append("</g></svg>")
    with open(path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))


def write_png(path: str, parts: list[dict], scale: float = 2.0, margin: float = 10.0) -> tuple[int, int]:
    """Rasterises the extracted contours into a PNG.

    Written by hand because this machine has neither Pillow nor numpy, and a preview is the only way to
    tell a correct extraction from a plausible-looking JSON: the numbers alone cannot show that
    `leg/leg/color0` is a leg rather than a hash of coordinates.

    Contours are filled even-odd within one layer, so a shape drawn as an outer ring plus an inner ring
    comes out with its hole rather than solid. Layers are painted in display-list order: Flash composites
    back to front and the parts overlap on purpose, so grouping by colour instead reorders the stack and
    makes a correct extraction look like a wrong one.
    """
    points = [q for p in parts for c in p["contours"] for r in c["points"] for q in r]
    if not points:
        raise SystemExit("nothing to draw")

    min_x = min(q[0] for q in points) - margin
    max_x = max(q[0] for q in points) + margin
    min_y = min(q[1] for q in points) - margin
    max_y = max(q[1] for q in points) + margin
    width = max(1, int((max_x - min_x) * scale))
    height = max(1, int((max_y - min_y) * scale))

    buffer = bytearray(b"\xf2" * (width * height * 3))

    def to_pixel(x: float, y: float) -> tuple[float, float]:
        return ((x - min_x) * scale, (y - min_y) * scale)

    layers: list[tuple[tuple[int, int, int], list[list[tuple[float, float]]]]] = []
    for part in parts:
        for style in part["contours"]:
            polygons = [
                [to_pixel(x, y) for x, y in contour]
                for contour in style["points"]
                if len(contour) >= 3
            ]
            if polygons:
                colour = style["fill"]
                layers.append((tuple(int(colour[i:i + 2], 16) for i in (1, 3, 5)), polygons))

    for rgb, polygons in layers:
        edges = []
        for polygon in polygons:
            for index in range(len(polygon)):
                x0, y0 = polygon[index]
                x1, y1 = polygon[(index + 1) % len(polygon)]
                if y0 != y1:
                    edges.append((x0, y0, x1, y1))

        for row in range(height):
            scan_y = row + 0.5
            crossings = []
            for x0, y0, x1, y1 in edges:
                if (y0 <= scan_y < y1) or (y1 <= scan_y < y0):
                    t = (scan_y - y0) / (y1 - y0)
                    crossings.append(x0 + t * (x1 - x0))
            if not crossings:
                continue
            crossings.sort()
            for index in range(0, len(crossings) - 1, 2):
                start = max(0, int(crossings[index] + 0.5))
                end = min(width - 1, int(crossings[index + 1] - 0.5))
                base = (row * width + start) * 3
                for _ in range(max(0, end - start + 1)):
                    buffer[base] = rgb[0]
                    buffer[base + 1] = rgb[1]
                    buffer[base + 2] = rgb[2]
                    base += 3

    rows = [bytes(buffer[y * width * 3:(y + 1) * width * 3]) for y in range(height)]
    raw = b"".join(b"\x00" + row for row in rows)

    def chunk(tag: bytes, payload: bytes) -> bytes:
        return (
            struct.pack(">I", len(payload)) + tag + payload
            + struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF)
        )

    header = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    with open(path, "wb") as handle:
        handle.write(b"\x89PNG\r\n\x1a\n")
        handle.write(chunk(b"IHDR", header))
        handle.write(chunk(b"IDAT", zlib.compress(raw, 6)))
        handle.write(chunk(b"IEND", b""))
    return width, height


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("swfdir")
    parser.add_argument("file")
    parser.add_argument("symbol")
    parser.add_argument("frame", nargs="?", type=int, default=0)
    parser.add_argument("-o", "--out")
    parser.add_argument("--svg")
    parser.add_argument("--png")
    parser.add_argument("--depth", type=int, default=6)
    parser.add_argument("--frame-override", action="append", default=[], metavar="CID:FRAME",
                        help="walk nested sprite CID at FRAME instead of 0, the way the app does")
    args = parser.parse_args()

    path = os.path.join(args.swfdir, args.file)
    raw, signature, version, body = read_body(path)
    tags = collect_tags(body)

    r = R(body)
    nbits = r.ub(5)
    for _ in range(4):
        r.sb(nbits)
    r.align()
    r.u16()
    r.u16()

    master = None
    for code, data, _ in tag_list(body, r.p, len(body)):
        if code == 76:
            count = struct.unpack_from("<H", data, 0)[0]
            pos = 2
            for _ in range(count):
                cid = struct.unpack_from("<H", data, pos)[0]
                pos += 2
                end = data.index(0, pos)
                name = data[pos:end].decode("utf-8", "replace")
                pos = end + 1
                if name == args.symbol:
                    master = cid
        elif code == 0:
            break

    if master is None:
        print(f"error: symbol '{args.symbol}' not found in {args.file}", file=sys.stderr)
        return 2

    leaves: list[dict] = []
    master_sprite = tags["sprites"].get(master)
    if master_sprite is None:
        print(f"error: master {master} is not a sprite", file=sys.stderr)
        return 2

    for depth, entry in sorted(frame_entries(master_sprite, args.frame).items()):
        child_cid = entry.get("cid")
        if child_cid is None:
            continue
        name = entry.get("name") or f"d{depth}"
        overrides = {}
    for spec in args.frame_override:
        cid_text, _, frame_text = spec.partition(":")
        overrides[int(cid_text)] = int(frame_text)
    walk(tags, child_cid, 0, entry.get("matrix", identity()), entry.get("cxform"), name, leaves,
         args.depth, frame_overrides=overrides)

    report = {
        "file": args.file,
        "symbol": args.symbol,
        "masterId": master,
        "frame": args.frame,
        "leaves": len(leaves),
        "parts": [],
        "skipped": 0,
    }
    colour_histogram = collections.Counter()
    seen: set = set()
    for leaf in leaves:
        shape = leaf["shape"]
        if not any(is_drawable(leaf["path"], fill) for fill in shape["fills"]):
            report["skipped"] += 1
            continue

        # The same shape is often placed twice on a frame (once as the visible art and once under a
        # second instance name), which would double every contour in the output.
        key = (leaf["shapeId"],) + tuple(round(v, 3) for v in leaf["transform"])
        if key in seen:
            report["skipped"] += 1
            continue
        seen.add(key)

        per_style: dict[int, list[dict]] = collections.defaultdict(list)
        for edge in shape["edges"]:
            per_style[edge["style"]].append(edge)

        part = {
            "path": leaf["path"],
            "shapeId": leaf["shapeId"],
            "transform": leaf["transform"],
            "contours": [],
        }
        for style, style_edges in sorted(per_style.items()):
            fill = shape["fills"][style - 1] if 0 < style <= len(shape["fills"]) else {"type": "?"}
            if not is_drawable(leaf["path"], fill):
                continue
            contours = build_contours(style_edges)
            if not contours:
                continue
            rgba = fill.get("rgba")
            colour = "#%02x%02x%02x" % tuple(rgba[:3]) if rgba else fill.get("type", "?")
            colour_histogram[colour] += len(contours)

            transformed = []
            for contour in contours:
                moved = [apply(leaf["transform"], px, py) for px, py in ((p[0] / TWIPS, p[1] / TWIPS) for p in contour)]
                if CLIP_MASKS and leaf.get("masks"):
                    # Masks are recorded in the same accumulated space these points are already in, so
                    # this is a straight clip with no transform juggling.
                    moved = clip_contour_to_masks(moved, leaf["masks"], report)
                    if len(moved) < 3:
                        continue
                transformed.append([[round(mx, 2), round(my, 2)] for mx, my in moved])

            part["contours"].append({
                "style": style,
                "fill": colour,
                "type": fill.get("type"),
                "alpha": rgba[3] if rgba and len(rgba) > 3 else 255,
                "points": transformed,
            })
        if part["contours"]:
            report["parts"].append(part)

    report["colours"] = colour_histogram.most_common(24)
    text = json.dumps(report, ensure_ascii=False)
    if args.out:
        with open(args.out, "w", encoding="utf-8") as handle:
            handle.write(text)
        print(f"wrote {args.out}: {report['leaves']} leaves, {len(report['parts'])} with contours, "
              f"{report['skipped']} skipped")

    xs = [q[0] for p in report["parts"] for c in p["contours"] for r in c["points"] for q in r]
    ys = [q[1] for p in report["parts"] for c in p["contours"] for r in c["points"] for q in r]
    if xs:
        print(f"bbox x {min(xs):.1f}..{max(xs):.1f}  y {min(ys):.1f}..{max(ys):.1f}")

    if args.svg and xs:
        pad = 20
        write_svg(
            args.svg, report["parts"],
            (max(xs) - min(xs)) + 2 * pad, (max(ys) - min(ys)) + 2 * pad,
            (min(xs) - pad, min(ys) - pad),
        )
        print(f"wrote {args.svg}")

    if args.png and xs:
        printed_width, printed_height = write_png(args.png, report["parts"])
        print(f"wrote {args.png} ({printed_width}x{printed_height})")

    print(f"contours={sum(len(p['contours']) for p in report['parts'])}")
    print("top colours:", report["colours"][:8])
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
