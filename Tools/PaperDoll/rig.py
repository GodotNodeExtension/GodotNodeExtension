#!/usr/bin/env python3
"""Dump a body part's master symbol as a placement tree.

The original's rig is not a separate data structure: it is the nesting of the part libraries. `ashi`
frame 1 places `thigh` at one point, `leg` at another and `foot` at a third, and those three positions
are the hip, knee and ankle - the app poses a leg by rotating the sprite placed at the joint. So the
skeleton can be read straight out of the file instead of being estimated from the artwork.

Usage:
    python rig.py <swfdir> <file.swf> <masterName> [frame] [--depth 4]
"""

from __future__ import annotations

import argparse
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from kisekae_paths import DECODER_DIR  # noqa: E402
sys.path.insert(0, DECODER_DIR)

import extract as E  # noqa: E402
from _collect import read_body, tag_list  # noqa: E402
import struct  # noqa: E402


def master_id(body: bytes, symbol: str) -> int | None:
    r = E.R(body)
    nbits = r.ub(5)
    for _ in range(4):
        r.sb(nbits)
    r.align()
    r.u16()
    r.u16()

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
                if name == symbol:
                    return cid
        elif code == 0:
            break
    return None


def walk(
    tags: dict,
    cid: int,
    frame: int,
    depth: int,
    indent: str,
    parent: tuple[float, float, float, float, float, float],
) -> None:
    sprite = tags["sprites"].get(cid)
    if sprite is None or depth < 0:
        return

    for place_depth, entry in sorted(E.frame_entries(sprite, frame).items()):
        child = entry.get("cid")
        local = entry.get("matrix", E.identity())
        # The whole chain is accumulated, not just the translations: a limb sprite is placed at its
        # joint inside a parent that is itself rotated and scaled, and adding the offsets up by hand
        # reads plausible while putting the joint somewhere the original never put it.
        world = E.multiply(parent, local)
        name = entry.get("name") or f"#{place_depth}"
        origin_x, origin_y = world[4], world[5]
        import math
        angle = math.degrees(math.atan2(world[1], world[0]))
        kind = "shape" if child in tags["shapes"] else ("sprite" if child in tags["sprites"] else "?")
        print(f"{indent}{name:<20} cid={child:<6} {kind:<7} at=({origin_x:8.2f},{origin_y:8.2f}) "
              f"rot={angle:7.2f} scale=({world[0]:.4f},{world[3]:.4f})")
        if kind == "sprite":
            walk(tags, child, 0, depth - 1, indent + "  ", world)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("swfdir")
    parser.add_argument("file")
    parser.add_argument("symbol")
    parser.add_argument("frame", nargs="?", type=int, default=0)
    parser.add_argument("--depth", type=int, default=3)
    args = parser.parse_args()

    raw, signature, version, body = read_body(os.path.join(args.swfdir, args.file))
    tags = E.collect_tags(body)
    cid = master_id(body, args.symbol)
    if cid is None:
        print(f"{args.symbol}: not found", file=sys.stderr)
        return 2

    print(f"{args.file} :: {args.symbol} (cid {cid}) frame {args.frame}")
    walk(tags, cid, args.frame, args.depth, "  ", E.identity())
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
