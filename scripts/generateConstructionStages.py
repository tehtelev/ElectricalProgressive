#!/usr/bin/env python3
"""
Generate vanilla-style progressive-build stages for a constructible block.

Reads an ordered list of shape files (stage 1, stage 2, ..., full) and diffs
consecutive shapes to produce per-stage `addElements` / `removeElements` lists,
in the format the game's SelectiveElements matching expects: full element paths
from the shape root, e.g. "RecycBase/InvFrameCistBase".

Full path = walk each shape's `children` tree, joining element `name` fields with
"/". This matches how the VS shape parser exposes ShapeElement.Name (full path
from root) and thus how ShapeTesselator.SelectiveMatch matches.

WHY LEAF-LEVEL EXACT PATHS (not vanilla's frontier "name/*"):
  Vanilla reveals a stage's frontier element with "/*", which shows that element
  AND its whole subtree. That works for the boat because each stage adds a
  COMPLETE new subtree. The eacidaccum shapes are INCREMENTAL/TRUNCATED: an
  element like Cube248 exists in base.json but gains more children only in
  base2.json. Revealing "RecycBase/*" against the full shape would therefore
  over-show base2's content at stage 1. So we instead reveal, per stage, the NEW
  LEAF elements by EXACT path (no "/*"). Because tesselation recurses into
  children with the propagated child-select pattern (ShapeTesselator.cs L352-362),
  revealing a leaf also draws its ancestor path, and ancestors' OTHER children
  stay hidden. Every newly-added element is an ancestor of a newly-added leaf,
  so this reconstructs each stage's element set exactly, with no over-show.

Usage:
    python generateConstructionStages.py --json <shape1> <shape2> ... <shapeFull>
        -> per-stage JSON array for blocktype construction.levels.

    python generateConstructionStages.py <shape1> <shape2> ... <shapeFull>
        -> combined { "addElements": [...], "removeElements": [...] } (cumulative, exact leaf paths)
"""
import json
import sys


def load_elements(shape_path):
    with open(shape_path, encoding="utf-8") as fh:
        data = json.load(fh)
    return data.get("elements") or []


def collect(elements, prefix=""):
    """Return dict { fullpath: name } for every element in the tree."""
    out = {}
    for el in elements or []:
        name = el.get("name")
        if name is None:
            continue
        path = name if not prefix else f"{prefix}/{name}"
        out[path] = name
        child = el.get("children")
        if child:
            out.update(collect(child, path))
    return out


def leaves(elements, prefix=""):
    """Return set of full paths of leaf elements (no `children` in THIS shape)."""
    out = set()
    for el in elements or []:
        name = el.get("name")
        if name is None:
            continue
        path = name if not prefix else f"{prefix}/{name}"
        child = el.get("children")
        if not child:
            out.add(path)
        else:
            out.update(leaves(child, path))
    return out


def main():
    args = [a for a in sys.argv[1:]]
    as_json = "--json" in args
    args = [a for a in args if a != "--json"]
    if not args:
        print("usage: generateConstructionStages.py [--json] <shape1> <shape2> ...", file=sys.stderr)
        sys.exit(2)

    if not as_json:
        add_all, remove_all = [], []
        prev = {}
        for sp in args:
            paths = collect(load_elements(sp))
            remove_all.extend(sorted(set(prev) - set(paths)))
            prev = paths
        # cumulative add = all leaves ever added, by exact path
        leaves_all = set()
        prev = {}
        for sp in args:
            lf = leaves(load_elements(sp))
            leaves_all |= lf
            prev = lf
        print(json.dumps({"addElements": sorted(leaves_all),
                          "removeElements": remove_all}, ensure_ascii=False, indent=2))
        return

    stages = []
    prev_paths = {}
    prev_leaves = set()
    for sp in args:
        paths = collect(load_elements(sp))
        cur_leaves = leaves(load_elements(sp))
        new_leaves = sorted(cur_leaves - prev_leaves)
        remove = sorted(set(prev_paths) - set(paths))
        stages.append({
            "shape": None,  # set to the FULL shape path for every stage
            "addElements": new_leaves,
            "removeElements": remove,
        })
        prev_paths = paths
        prev_leaves = cur_leaves
    print(json.dumps(stages, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
