"""
Turns Iconoir SVGs (https://iconoir.com, MIT licence) into the path strings Styles/Icons.axaml holds.

Each SVG's shapes (path, circle, ellipse, rect, line, polyline, polygon) become one path on the same
24px grid, with every command written out in full so Avalonia's path parser reads it the same way a
browser would. Not part of the build; it needs only Python 3.

  npm pack iconoir && tar xzf iconoir-*.tgz        (in a scratch folder, never in the repo)
  python3 -I iconoir.py <folder>/package/icons/regular mail folder nav-arrow-left
  python3 -I iconoir.py <folder>/package/icons/regular --map map.txt --update ../../src/Webignite.Desktop/Styles/Icons.axaml

map.txt says which Iconoir icon each key in Icons.axaml shows; a key mapped to "-" is drawn by hand and left
alone. --update rewrites those keys' paths in place; without it the lines are printed, ready to paste.
Add --sheet out.png to draw them for a look first (needs Pillow).
"""
import math
import re
import sys
import xml.etree.ElementTree as ET

NUM = r"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?"
ARGS = {"M": 2, "L": 2, "H": 1, "V": 1, "C": 6, "S": 4, "Q": 4, "T": 2, "A": 7, "Z": 0}


def fmt(v):
    s = f"{round(v, 3):.3f}".rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


def tokens(d):
    i = 0
    while i < len(d):
        c = d[i]
        if c.isalpha():
            yield c
            i += 1
        elif c in " ,\t\r\n":
            i += 1
        else:
            m = re.match(NUM, d[i:])
            if not m:
                raise ValueError(f"can't read path at {d[i:i + 20]!r}")
            yield float(m.group(0))
            i += m.end()


def commands(d):
    """Yields (letter, [numbers]) with every repeat written out; arc flags read one digit at a time."""
    toks = list(_arc_aware(d))
    i, cmd = 0, None
    while i < len(toks):
        if isinstance(toks[i], str):
            cmd = toks[i]
            i += 1
            if cmd in "Zz":
                yield cmd, []
                continue
        n = ARGS[cmd.upper()]
        yield cmd, toks[i:i + n]
        i += n
        if cmd == "M":
            cmd = "L"
        elif cmd == "m":
            cmd = "l"


def _arc_aware(d):
    # Arc flags can be squashed together ("a1 1 0 011 1"), so read them digit by digit.
    out, cmd, count = [], None, 0
    i = 0
    while i < len(d):
        c = d[i]
        if c.isalpha():
            out.append(c)
            cmd, count = c, 0
            i += 1
            continue
        if c in " ,\t\r\n":
            i += 1
            continue
        if cmd and cmd in "Aa" and count % 7 in (3, 4):
            out.append(float(c))
            count += 1
            i += 1
            continue
        m = re.match(NUM, d[i:])
        if not m:
            raise ValueError(f"can't read path at {d[i:i + 20]!r}")
        out.append(float(m.group(0)))
        count += 1
        i += m.end()
    return out


def path_from_d(d):
    parts = []
    for cmd, nums in commands(d):
        parts.append(cmd + (" " + " ".join(fmt(n) for n in nums) if nums else ""))
    return " ".join(parts)


def f(el, name, default=0.0):
    v = el.get(name)
    return float(v) if v is not None else default


def shape(el):
    tag = el.tag.split("}")[-1]
    if tag == "path":
        return path_from_d(el.get("d"))
    if tag in ("circle", "ellipse"):
        cx, cy = f(el, "cx"), f(el, "cy")
        rx = f(el, "r") if tag == "circle" else f(el, "rx")
        ry = f(el, "r") if tag == "circle" else f(el, "ry")
        return (f"M {fmt(cx - rx)} {fmt(cy)} A {fmt(rx)} {fmt(ry)} 0 1 0 {fmt(cx + rx)} {fmt(cy)} "
                f"A {fmt(rx)} {fmt(ry)} 0 1 0 {fmt(cx - rx)} {fmt(cy)} Z")
    if tag == "rect":
        x, y, w, h = f(el, "x"), f(el, "y"), f(el, "width"), f(el, "height")
        rx = el.get("rx") or el.get("ry")
        ry = el.get("ry") or el.get("rx")
        rx = min(float(rx), w / 2) if rx else 0.0
        ry = min(float(ry), h / 2) if ry else 0.0
        if not rx:
            return f"M {fmt(x)} {fmt(y)} H {fmt(x + w)} V {fmt(y + h)} H {fmt(x)} Z"
        a = f"A {fmt(rx)} {fmt(ry)} 0 0 1"
        return (f"M {fmt(x + rx)} {fmt(y)} H {fmt(x + w - rx)} {a} {fmt(x + w)} {fmt(y + ry)} "
                f"V {fmt(y + h - ry)} {a} {fmt(x + w - rx)} {fmt(y + h)} H {fmt(x + rx)} "
                f"{a} {fmt(x)} {fmt(y + h - ry)} V {fmt(y + ry)} {a} {fmt(x + rx)} {fmt(y)} Z")
    if tag == "line":
        return f"M {fmt(f(el, 'x1'))} {fmt(f(el, 'y1'))} L {fmt(f(el, 'x2'))} {fmt(f(el, 'y2'))}"
    if tag in ("polyline", "polygon"):
        pts = [float(v) for v in re.findall(NUM, el.get("points"))]
        s = "M " + " L ".join(f"{fmt(pts[i])} {fmt(pts[i + 1])}" for i in range(0, len(pts), 2))
        return s + (" Z" if tag == "polygon" else "")
    return None


def convert(file):
    root = ET.parse(file).getroot()
    out = []

    def walk(el, inherited_stroke):
        tag = el.tag.split("}")[-1]
        if tag in ("defs", "clipPath", "mask"):
            return
        if el.get("transform"):
            raise ValueError(f"{file}: transforms aren't handled")
        stroke = el.get("stroke", inherited_stroke)
        drawn = shape(el)
        if drawn and (stroke not in (None, "none") or el.get("fill") == "currentColor"):
            out.append(drawn)
        for child in el:
            walk(child, stroke)

    walk(root, root.get("stroke"))
    return " ".join(out)


# --- A rough drawing of the result, to look at before pasting. ---

def flatten(d):
    """Polylines for each subpath, in 24px grid units."""
    lines, cur, start, pos = [], [], (0, 0), (0, 0)
    last_ctrl = None
    for cmd, n in commands(d):
        rel = cmd.islower()
        C = cmd.upper()
        ox, oy = pos if rel else (0, 0)
        if C == "M":
            if len(cur) > 1:
                lines.append(cur)
            pos = (ox + n[0], oy + n[1]); start = pos; cur = [pos]; last_ctrl = None
        elif C == "L":
            pos = (ox + n[0], oy + n[1]); cur.append(pos); last_ctrl = None
        elif C == "H":
            pos = ((pos[0] if rel else 0) + n[0], pos[1]); cur.append(pos); last_ctrl = None
        elif C == "V":
            pos = (pos[0], (pos[1] if rel else 0) + n[0]); cur.append(pos); last_ctrl = None
        elif C in "CS":
            if C == "C":
                c1 = (ox + n[0], oy + n[1]); c2 = (ox + n[2], oy + n[3]); end = (ox + n[4], oy + n[5])
            else:
                c1 = (2 * pos[0] - last_ctrl[0], 2 * pos[1] - last_ctrl[1]) if last_ctrl else pos
                c2 = (ox + n[0], oy + n[1]); end = (ox + n[2], oy + n[3])
            p0 = pos
            for k in range(1, 17):
                t = k / 16
                x = (1 - t) ** 3 * p0[0] + 3 * (1 - t) ** 2 * t * c1[0] + 3 * (1 - t) * t * t * c2[0] + t ** 3 * end[0]
                y = (1 - t) ** 3 * p0[1] + 3 * (1 - t) ** 2 * t * c1[1] + 3 * (1 - t) * t * t * c2[1] + t ** 3 * end[1]
                cur.append((x, y))
            pos = end; last_ctrl = c2
        elif C in "QT":
            if C == "Q":
                c = (ox + n[0], oy + n[1]); end = (ox + n[2], oy + n[3])
            else:
                c = (2 * pos[0] - last_ctrl[0], 2 * pos[1] - last_ctrl[1]) if last_ctrl else pos
                end = (ox + n[0], oy + n[1])
            p0 = pos
            for k in range(1, 13):
                t = k / 12
                cur.append(((1 - t) ** 2 * p0[0] + 2 * (1 - t) * t * c[0] + t * t * end[0],
                            (1 - t) ** 2 * p0[1] + 2 * (1 - t) * t * c[1] + t * t * end[1]))
            pos = end; last_ctrl = c
        elif C == "A":
            end = (ox + n[5], oy + n[6])
            cur.extend(arc(pos, n[0], n[1], n[2], int(n[3]), int(n[4]), end))
            pos = end; last_ctrl = None
        elif C == "Z":
            cur.append(start); pos = start
            lines.append(cur); cur = [start]; last_ctrl = None
    if len(cur) > 1:
        lines.append(cur)
    return lines


def arc(p0, rx, ry, phi, large, sweep, p1):
    if rx == 0 or ry == 0:
        return [p1]
    phi = math.radians(phi)
    cp, sp = math.cos(phi), math.sin(phi)
    dx, dy = (p0[0] - p1[0]) / 2, (p0[1] - p1[1]) / 2
    x1, y1 = cp * dx + sp * dy, -sp * dx + cp * dy
    lam = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry)
    if lam > 1:
        rx *= math.sqrt(lam); ry *= math.sqrt(lam)
    num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1
    den = rx * rx * y1 * y1 + ry * ry * x1 * x1
    co = math.sqrt(max(0, num / den)) if den else 0
    if large == sweep:
        co = -co
    cxp, cyp = co * rx * y1 / ry, -co * ry * x1 / rx
    cx = cp * cxp - sp * cyp + (p0[0] + p1[0]) / 2
    cy = sp * cxp + cp * cyp + (p0[1] + p1[1]) / 2

    def ang(u, v):
        a = math.atan2(u[0] * v[1] - u[1] * v[0], u[0] * v[0] + u[1] * v[1])
        return a

    t1 = ang((1, 0), ((x1 - cxp) / rx, (y1 - cyp) / ry))
    dt = ang(((x1 - cxp) / rx, (y1 - cyp) / ry), ((-x1 - cxp) / rx, (-y1 - cyp) / ry))
    if not sweep and dt > 0:
        dt -= 2 * math.pi
    elif sweep and dt < 0:
        dt += 2 * math.pi
    pts = []
    for k in range(1, 25):
        t = t1 + dt * k / 24
        x, y = rx * math.cos(t), ry * math.sin(t)
        pts.append((cp * x - sp * y + cx, sp * x + cp * y + cy))
    return pts


def sheet(items, out, cell=96, scale=3, stroke=1.5):
    from PIL import Image, ImageDraw
    cols = 10
    rows = (len(items) + cols - 1) // cols
    img = Image.new("RGB", (cols * cell, rows * (cell + 14)), "white")
    dr = ImageDraw.Draw(img)
    for i, (label, d) in enumerate(items):
        x0, y0 = (i % cols) * cell + (cell - 24 * scale) // 2, (i // cols) * (cell + 14) + 6
        w = max(1, round(stroke * scale))
        for line in flatten(d):
            pts = [(x0 + x * scale, y0 + y * scale) for x, y in line]
            dr.line(pts, fill="black", width=w, joint="curve")
            for p in (pts[0], pts[-1]):
                dr.ellipse([p[0] - w / 2, p[1] - w / 2, p[0] + w / 2, p[1] + w / 2], fill="black")
        dr.text(((i % cols) * cell + 3, (i // cols) * (cell + 14) + cell - 4), label[:18], fill="black")
    img.save(out)


def main(argv):
    folder, rest = argv[0], argv[1:]
    out_sheet = update = None
    if "--sheet" in rest:
        k = rest.index("--sheet"); out_sheet = rest[k + 1]; del rest[k:k + 2]
    if "--update" in rest:
        k = rest.index("--update"); update = rest[k + 1]; del rest[k:k + 2]
    pairs = []
    if rest and rest[0] == "--map":
        for line in open(rest[1], encoding="utf-8"):
            line = line.split("#")[0].strip()
            if line:
                key, name = line.split()
                if name != "-":
                    pairs.append((key, name))
    else:
        pairs = [(name, name) for name in rest]
    items = []
    for key, name in pairs:
        d = convert(f"{folder}/{name}.svg")
        items.append((key if key == name else f"{key[key.find('.') + 1:]}:{name}", d))
        if not update:
            print(f'  <StreamGeometry x:Key="{key}">{d}</StreamGeometry>' if key != name else f"{name}: {d}")
    if update:
        text = open(update, encoding="utf-8").read()
        for (key, _), (_, d) in zip(pairs, items):
            text, n = re.subn(rf'(<StreamGeometry x:Key="{re.escape(key)}">)[^<]*(</StreamGeometry>)',
                              lambda m: m.group(1) + d + m.group(2), text)
            if n != 1:
                raise SystemExit(f"{key} is in the map but not in {update}")
        with open(update, "w", encoding="utf-8", newline="") as fh:
            fh.write(text)
    if out_sheet:
        sheet(items, out_sheet)


if __name__ == "__main__":
    main(sys.argv[1:])
