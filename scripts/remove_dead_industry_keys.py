# -*- coding: utf-8 -*-
"""Remove dead ecentrifuge/edrawing lang keys from all Industry lang files.
Line-based removal to preserve comments, blank lines and formatting."""
import json, os, re, sys

try:
    sys.stdout.reconfigure(encoding="utf-8")
except Exception:
    pass

LANG_DIR = r"ElectricalProgressive-Industry\assets\electricalprogressiveindustry\lang"

KEYS = [
    "block-ecentrifuge-*",
    "block-handbooktitle-ecentrifuge",
    "block-handbooktext-ecentrifuge",
    "game:ecentrifuge-title-gui",
    "block-edrawing-*",
    "block-handbooktitle-edrawing",
    "block-handbooktext-edrawing",
    "game:edrawing-title-gui",
]
PAT = re.compile(r'^\s*"(?:' + "|".join(re.escape(k) for k in KEYS) + r')"\s*:')


def strip_comments(src):
    out, i, n, in_str = [], 0, len(src), False
    while i < n:
        c = src[i]
        if in_str:
            out.append(c)
            if c == "\\":
                if i + 1 < n:
                    out.append(src[i + 1]); i += 2; continue
            elif c == '"':
                in_str = False
            i += 1; continue
        if c == '"':
            in_str = True; out.append(c); i += 1; continue
        if c == "/" and i + 1 < n and src[i + 1] == "/":
            while i < n and src[i] != "\n":
                i += 1
            continue
        if c == "/" and i + 1 < n and src[i + 1] == "*":
            i += 2
            while i + 1 < n and not (src[i] == "*" and src[i + 1] == "/"):
                i += 1
            i += 2; continue
        out.append(c); i += 1
    return "".join(out)


total = 0
for name in sorted(os.listdir(LANG_DIR)):
    if not name.endswith(".json"):
        continue
    path = os.path.join(LANG_DIR, name)
    with open(path, encoding="utf-8", newline="") as f:
        text = f.read()
    lines = text.splitlines(keepends=True)
    kept = [l for l in lines if not PAT.match(l)]
    removed = len(lines) - len(kept)
    if removed:
        new_text = "".join(kept)
        json.loads(strip_comments(new_text))  # validity guard; raises on broken JSON
        with open(path, "w", encoding="utf-8", newline="") as f:
            f.write(new_text)
    total += removed
    print(f"{name}: removed {removed} line(s), JSON valid after edit")

print(f"TOTAL REMOVED: {total}")
