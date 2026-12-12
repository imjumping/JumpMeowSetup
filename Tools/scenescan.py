"""Dump the GameObject hierarchy of a Unity scene YAML file, with component types.

Usage: python Tools/scenescan.py <scene.unity> [--scripts]
"""
import re
import sys
import os

SCRIPT_TYPE_NAMES = {}


def load_script_map(project_root):
    """map script guid -> class name, from all .cs.meta files in the project."""
    mapping = {}
    for dirpath, dirnames, filenames in os.walk(project_root):
        if any(p in dirpath for p in (os.sep + "Library", os.sep + "Temp",
                                      os.sep + "obj", os.sep + "Packages")):
            continue
        for fn in filenames:
            if not fn.endswith(".cs.meta"):
                continue
            meta = os.path.join(dirpath, fn)
            try:
                with open(meta, encoding="utf-8", errors="replace") as fh:
                    body = fh.read()
            except OSError:
                continue
            guid = re.search(r"guid: ([0-9a-f]+)", body)
            if not guid:
                continue
            mapping[guid.group(1)] = fn[:-5]
    return mapping


def load(path):
    with open(path, encoding="utf-8", errors="replace") as fh:
        txt = fh.read()
    docs = re.split(r"^--- ", txt, flags=re.M)
    gos, trans, comps = {}, {}, {}
    for d in docs:
        m = re.match(r"!u!1 &(\d+)", d)
        if m:
            fid = m.group(1)
            name = re.search(r"^  m_Name: (.*)$", d, re.M)
            comp = re.findall(r"- component: \{fileID: (\d+)\}", d)
            gos[fid] = (name.group(1) if name else "?", comp)
            continue
        m = re.match(r"!u!(4|224) &(\d+)", d)
        if m:
            fid = m.group(2)
            ch = re.search(r"m_Children:\n((?:  - \{fileID: \d+\}\n)*)", d)
            fa = re.search(r"m_Father: \{fileID: (\d+)\}", d)
            go = re.search(r"m_GameObject: \{fileID: (\d+)\}", d)
            kids = re.findall(r"- \{fileID: (\d+)\}", ch.group(1)) if ch else []
            trans[fid] = (kids, fa.group(1) if fa else "0",
                          go.group(1) if go else None)
            continue
        m = re.match(r"!u!(\d+) &(\d+)", d)
        if m:
            comps[m.group(2)] = m.group(1)
    return gos, trans, comps


def main():
    path = sys.argv[1]
    project_root = os.path.abspath(os.path.join(os.path.dirname(path), "..", ".."))
    script_map = load_script_map(project_root)
    gos, trans, comps = load(path)

    # component fileID -> label
    label = {}
    for fid, cls in comps.items():
        if cls == "114":
            guid = re.search(r"m_Script: \{fileID: \d+, guid: ([0-9a-f]+)", comps.get(fid, ""))
        label[fid] = cls

    # second pass to get MonoBehaviour guids
    with open(path, encoding="utf-8", errors="replace") as fh:
        txt = fh.read()
    for d in re.split(r"^--- ", txt, flags=re.M):
        m = re.match(r"!u!(\d+) &(\d+)", d)
        if not m:
            continue
        cls, fid = m.group(1), m.group(2)
        if cls == "114":
            g = re.search(r"m_Script: \{fileID: \d+, guid: ([0-9a-f]+)", d)
            label[fid] = "MB:" + script_map.get(g.group(1), g.group(1)[:8]) if g else "MB:?"
        elif cls == "224":
            label[fid] = "RectTransform"
        elif cls == "4":
            label[fid] = "Transform"
        else:
            label[fid] = {"1": "GameObject", "20": "Camera", "81": "AudioListener",
                          "222": "CanvasRenderer", "223": "Canvas",
                          "225": "CanvasGroup", "95": "Animator"}.get(cls, cls)

    out = []

    def walk(tfid, depth=0):
        entry = trans.get(tfid)
        if not entry:
            return
        kids, _, goid = entry
        if goid not in gos:
            return
        name, clist = gos[goid]
        tags = []
        for c in clist:
            tags.append(label.get(c, c))
        out.append("  " * depth + "- " + name + "   [" + ", ".join(tags) + "]")
        for k in kids:
            walk(k, depth + 1)

    roots = sorted(f for f, t in trans.items() if t[1] == "0" and t[2] in gos)
    for r in roots:
        walk(r)
    sys.stdout.write("\n".join(out) + "\n")


if __name__ == "__main__":
    main()
