# -*- coding: utf-8 -*-
"""Compare ru.json vs en.json in each module's source lang dir.
Report keys present in ru but missing or empty in en."""
import json, os, sys

try:
    sys.stdout.reconfigure(encoding="utf-8")
except Exception:
    pass

def load_jsonc(path):
    """Parse JSON with // and /* */ comments (string-aware)."""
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
    "ElectricalProgressive-Basics",
    "ElectricalProgressive-Core",
    "ElectricalProgressive-Equipment",
    "ElectricalProgressive-Industry",
    "ElectricalProgressive-QOL",
    "ElectricalProgressive-Storage",
    "ElectricalProgressive-Transport",
]

total_missing = 0
for mod in MODULES:
    lang_dir = None
    assets = os.path.join(ROOT, mod, "assets")
    if os.path.isdir(assets):
        for d in os.listdir(assets):
            p = os.path.join(assets, d, "lang")
            if os.path.isdir(p):
                lang_dir = p
                break
    if lang_dir is None:
        print(f"== {mod}: NO LANG DIR FOUND")
        continue
    ru_path = os.path.join(lang_dir, "ru.json")
    en_path = os.path.join(lang_dir, "en.json")
    if not os.path.isfile(ru_path):
        print(f"== {mod}: no ru.json at {lang_dir}")
        continue
    ru = load_jsonc(ru_path)
    en = {}
    if os.path.isfile(en_path):
        en = load_jsonc(en_path)
    missing = []
    empty = []
    for k, v in ru.items():
        if k not in en:
            missing.append(k)
        elif isinstance(en[k], str) and en[k].strip() == "":
            empty.append(k)
        elif en[k] == v and isinstance(v, str) and any('\u0400' <= ch <= '\u04ff' for ch in v):
            empty.append(f"{k} (en value == ru value, likely untranslated)")
    print(f"== {mod}: ru keys={len(ru)}, en keys={len(en)}, missing={len(missing)}, empty/untranslated={len(empty)}")
    for k in missing:
        total_missing += 1
        print(f"  MISSING  {k!r} = {ru[k]!r}")
    for k in empty:
        total_missing += 1
        base = k.split(" (")[0]
        print(f"  EMPTY    {base!r} ru={ru[base]!r} en={en.get(base)!r}")

print(f"\nTOTAL ISSUES: {total_missing}")
