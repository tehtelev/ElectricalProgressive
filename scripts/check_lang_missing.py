# -*- coding: utf-8 -*-
"""For modules Core, Basics, Industry, QOL: compare every lang file against ru.json.
Report keys present in ru but missing/empty in each other language."""
import json, os, sys

try:
    sys.stdout.reconfigure(encoding="utf-8")
except Exception:
    pass

def load_jsonc(path):
    with open(path, encoding="utf-8-sig") as f:
        src = f.read()
    out = []
    i, n = 0, len(src)
    in_str = False
    while i < n:
        c = src[i]
        if in_str:
            out.append(c)
            if c == "\\":
                if i + 1 < n:
                    out.append(src[i+1])
                    i += 2
                    continue
            elif c == '"':
                in_str = False
            i += 1
            continue
        if c == '"':
            in_str = True
            out.append(c)
            i += 1
            continue
        if c == "/" and i + 1 < n and src[i+1] == "/":
            while i < n and src[i] != "\n":
                i += 1
            continue
        if c == "/" and i + 1 < n and src[i+1] == "*":
            i += 2
            while i + 1 < n and not (src[i] == "*" and src[i+1] == "/"):
                i += 1
            i += 2
            continue
        out.append(c)
        i += 1
    return json.loads("".join(out))

ROOT = r"C:\Users\Tehtelev\source\repos\ElectricalProgressive"
MODULES = [
    "ElectricalProgressive-Core",
    "ElectricalProgressive-Basics",
    "ElectricalProgressive-Industry",
    "ElectricalProgressive-QOL",
]

grand = 0
for mod in MODULES:
    assets = os.path.join(ROOT, mod, "assets")
    lang_dir = None
    for d in os.listdir(assets):
        p = os.path.join(assets, d, "lang")
        if os.path.isdir(p):
            lang_dir = p
            break
    ru_path = os.path.join(lang_dir, "ru.json")
    ru = load_jsonc(ru_path)
    print(f"== {mod}: ru keys={len(ru)}")
    for fn in sorted(os.listdir(lang_dir)):
        if not fn.endswith(".json") or fn in ("ru.json", "en.json"):
            continue
        lang = fn[:-5]
        data = load_jsonc(os.path.join(lang_dir, fn))
        missing = [k for k in ru if k not in data]
        empty = [k for k in ru if k in data and isinstance(data[k], str) and data[k].strip() == ""]
        # exact copy of the ru value (suspicious for latin-script langs; noted for uk/be too)
        copied = [k for k in ru if k in data and isinstance(data[k], str) and data[k] == ru[k]
                  and any('\u0400' <= ch <= '\u04ff' for ch in ru[k]) and lang not in ("uk", "be")]
        total = len(missing) + len(empty) + len(copied)
        grand += total
        if total == 0:
            print(f"   {lang}: OK ({len(data)} keys)")
            continue
        print(f"   {lang}: {len(data)} keys | missing={len(missing)} empty={len(empty)} ru-copy={len(copied)}")
        for k in missing:
            print(f"     MISSING {k!r} = {ru[k]!r}")
        for k in empty:
            print(f"     EMPTY   {k!r}")
        for k in copied:
            print(f"     COPIED  {k!r} = {ru[k]!r}")

print(f"\nGRAND TOTAL ISSUES: {grand}")
