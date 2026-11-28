#!/usr/bin/env python3
"""Replace attributes.construction.levels in a blocktype with a new levels array.
Preserves the rest of the file byte-for-byte by replacing only the levels block.
Usage: python replace_levels.py <blocktype.json> <new_levels.json>
"""
import json
import re
import sys

bt_path, levels_path, out_path = sys.argv[1], sys.argv[2], sys.argv[3]

with open(bt_path, encoding="utf-8") as fh:
    text = fh.read()
with open(levels_path, encoding="utf-8") as fh:
    new_levels = json.load(fh)

# Indent the new levels to match the blocktype (2-space indent). The array opening
# bracket sits right after "levels": (already in text[:i]); array elements at 8,
# closing ] at 6. So prefix every dumped line with 6 spaces, then un-indent "[".
indented = json.dumps(new_levels, ensure_ascii=False, indent=2)
lines = ["      " + line for line in indented.split("\n")]
lines[0] = "["
new_block = "\n".join(lines)

# Locate the construction.levels array key, then its '[' ... ']'.
m = re.search(r'"levels":\s*\[', text)
if not m:
    raise SystemExit("levels array not found")

i = text.index("[", m.end() - 1)
depth = 0
j = i
while j < len(text):
    c = text[j]
    if c == "[":
        depth += 1
    elif c == "]":
        depth -= 1
        if depth == 0:
            break
    j += 1
end = j + 1

new_text = text[:i] + new_block + text[end:]
with open(out_path, "w", encoding="utf-8") as fh:
    fh.write(new_text)
print(f"replaced levels block [{i}:{end}] -> {out_path}")
