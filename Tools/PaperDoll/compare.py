#!/usr/bin/env python3
"""Compare extracted contours against FFDec's own SVG export of the same shapes.

FFDec's `-export shape:svg` writes one SVG per shape in the shape's LOCAL coordinate space, so it is a
per-shape oracle for the part of the pipeline that is hardest to eyeball: whether the SHAPE record was
walked correctly and the edges were chained back into the right closed outline.

A rasterised comparison is not used on purpose. The sprite PNG export renders at its own scale with its
own margins, so matching it means calibrating a scale and an offset first - and eyeballing two renders
at different scales already produced one wrong conclusion during this work.

Usage:
    python compare.py <svgdir> <extraction.json> [--tolerance 2.0]
"""

from __future__ import annotations

import argparse
import json
import math
import os
import re
import xml.etree.ElementTree as ElementTree

NUMBER = re.compile(r"-?\d+(?:\.\d+)?")
COMMAND = re.compile(r"([MLQCZmlqcz])")
TRANSFORM = re.compile(r"matrix\(([-\d.,\s]+)\)")
#: One path token: a command letter or a number. Tokenising first is what keeps the walk finite and
#: correct; a character-by-character reader has to handle separators, implicit repetitions and the
#: arity of each command all at once, and the first two attempts at that either spun forever or
#: swallowed the next command's numbers.
TOKEN = re.compile(r"([MLQCZmlqcz])|(-?\d+(?:\.\d+)?)")
ARITY = {"M": 2, "L": 2, "Q": 4, "C": 6, "Z": 0}


def svg_points(path: str) -> list[tuple[float, float]]:
    """Every on-path point of an FFDec shape SVG, flattening quadratic segments."""
    root = ElementTree.parse(path).getroot()
    points: list[tuple[float, float]] = []

    for element in root.iter():
        if element.tag.split("}")[-1] != "path":
            continue

        data = element.get("d") or ""
        command = ""
        numbers: list[float] = []

        def flush(name: str, values: list[float]) -> None:
            nonlocal current, start
            arity = ARITY.get(name.upper(), 0)
            if arity == 0:
                if name.upper() == "Z":
                    current = start
                return
            for index in range(0, len(values) - arity + 1, arity):
                group = values[index:index + arity]
                if name.upper() == "M":
                    current = (group[0], group[1])
                    start = current
                    points.append(current)
                elif name.upper() == "L":
                    current = (group[0], group[1])
                    points.append(current)
                elif name.upper() == "Q":
                    control = (group[0], group[1])
                    end = (group[2], group[3])
                    for step in range(1, 9):
                        t = step / 8
                        rest = 1 - t
                        points.append((
                            rest * rest * current[0] + 2 * rest * t * control[0] + t * t * end[0],
                            rest * rest * current[1] + 2 * rest * t * control[1] + t * t * end[1],
                        ))
                    current = end

        current = (0.0, 0.0)
        start = (0.0, 0.0)
        for letter, number in TOKEN.findall(data):
            if letter:
                if command:
                    flush(command, numbers)
                command = letter
                numbers = []
            else:
                numbers.append(float(number))
        if command:
            flush(command, numbers)

    return points


def bounds(points) -> tuple[float, float, float, float]:
    xs = [p[0] for p in points]
    ys = [p[1] for p in points]
    return (min(xs), min(ys), max(xs), max(ys))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("svgdir")
    parser.add_argument("extraction")
    parser.add_argument("--tolerance", type=float, default=2.0)
    args = parser.parse_args()

    report = json.load(open(args.extraction, encoding="utf-8"))

    # My contour points are in part space; the leaf transform takes shape space to part space, so it is
    # inverted to get back to the space FFDec's SVG is written in.
    mine: dict[int, list[list[tuple[float, float]]]] = {}
    for part in report["parts"]:
        shape_id = part["shapeId"]
        if shape_id in mine:
            continue
        a, b, c, d, e, f = part["transform"]
        determinant = a * d - b * c
        if abs(determinant) < 1e-9:
            continue
        bucket = []
        for style in part["contours"]:
            for contour in style["points"]:
                local = []
                for x, y in contour:
                    dx, dy = x - e, y - f
                    local.append(((d * dx - c * dy) / determinant, (a * dy - b * dx) / determinant))
                bucket.append(local)
        mine[shape_id] = bucket

    checked = 0
    problems = []
    for shape_id, contours in sorted(mine.items()):
        path = os.path.join(args.svgdir, f"{shape_id}.svg")
        if not os.path.exists(path):
            continue

        reference = svg_points(path)
        if len(reference) < 3:
            continue

        reference_bounds = bounds(reference)
        my_points = [p for contour in contours for p in contour]
        if not my_points:
            continue
        my_bounds = bounds(my_points)

        reference_size = (reference_bounds[2] - reference_bounds[0], reference_bounds[3] - reference_bounds[1])
        my_size = (my_bounds[2] - my_bounds[0], my_bounds[3] - my_bounds[1])
        delta = (abs(reference_size[0] - my_size[0]), abs(reference_size[1] - my_size[1]))

        checked += 1
        status = "ok  " if max(delta) <= args.tolerance else "DIFF"
        if status == "DIFF":
            problems.append(shape_id)
        print(f"{status} shape {shape_id:5d} ref {reference_size[0]:7.2f}x{reference_size[1]:7.2f} "
              f"mine {my_size[0]:7.2f}x{my_size[1]:7.2f} delta ({delta[0]:5.2f},{delta[1]:5.2f}) "
              f"pts ref={len(reference)} mine={len(my_points)}")

    print(f"checked {checked} shape(s), {len(problems)} differ by more than {args.tolerance}")
    if problems:
        print("differing ids:", problems)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
