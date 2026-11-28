#!/usr/bin/env python3
"""Build the new construction.levels for a constructible blocktype by combining
the original per-level metadata (actionLangCode / requireStacks / formMachine)
with the leaf-based diff addElements from generateConstructionStages.py.

Output: JSON array for `attributes.construction.levels`.
Usage: python build_levels.py <stages.json> <blocktype.json> <out.json>
"""
import json
import sys

stages_path, bt_path, out_path = sys.argv[1], sys.argv[2], sys.argv[3]

with open(stages_path, encoding="utf-8") as fh:
    stages = json.load(fh)
with open(bt_path, encoding="utf-8") as fh:
    bt = json.load(fh)

levels = bt["attributes"]["construction"]["levels"]
assert len(stages) == len(levels), (len(stages), len(levels))

new_levels = []
for st, orig in zip(stages, levels):
    lvl = {"addElements": st["addElements"]}
    if orig.get("actionLangCode"):
        lvl["actionLangCode"] = orig["actionLangCode"]
    if orig.get("requireStacks"):
        lvl["requireStacks"] = orig["requireStacks"]
    if orig.get("formMachine"):
        lvl["formMachine"] = True
    # removeElements kept empty (monotonic growth) — omit when empty
    new_levels.append(lvl)

with open(out_path, "w", encoding="utf-8") as fh:
    json.dump(new_levels, fh, ensure_ascii=False, indent=2)
    fh.write("\n")

counts = [len(l["addElements"]) for l in new_levels]
print(f"levels={len(new_levels)} addCounts={counts} -> {out_path}")
