"""Edits a copy of the drop-in's source so that every map and every projection throws.

    python3 sabotage.py <folder of Mapsicle.Compat>

It stops when it cannot find what to break. A sabotage that breaks nothing would make every project look
as if its tests never map.
"""
import pathlib
import re
import sys

THROW = 'throw new System.InvalidOperationException("compat-lab sabotage: a map was called");'
MAP = r"(private TDestination MapCore<TSource, TDestination>\([^{;]*\)\s*\{)"
PROJECT = r"(static\s+IQueryable(?:<\w+>)?\s+ProjectTo(?:<\w+>)?\(this\s+IQueryable\s[^{;]*?\)\s*)=>\s*[^;]+;"


def sabotage(folder):
    maps = projections = 0
    for path in pathlib.Path(folder).rglob("*.cs"):
        text = original = path.read_text(encoding="utf-8-sig")
        text, count = re.subn(MAP, lambda m: m.group(1) + " " + THROW + "\n", text)
        maps += count
        text, count = re.subn(PROJECT, lambda m: m.group(1) + "=> " + THROW, text)
        projections += count
        if text != original:
            path.write_text(text, encoding="utf-8")
    if maps != 1 or not projections:
        raise SystemExit("found %d map entries (expected 1) and %d projections (expected some)" % (maps, projections))
    return maps, projections


if __name__ == "__main__":
    print("sabotaged %d map entry and %d projections" % sabotage(sys.argv[1]))
