# Draws the Ignis icon: the swirl from the first glowing artwork, redrawn flat on a transparent background.
# Two ribbons (the thick loop and the thin swoosh over it), each a list of (x, y, width) points from 0 to 1.
# Writes Assets/ignis.ico (the exe and installer icon) and Assets/icon.png (the window icon and welcome screens).
# Run from the repository root: python3 tools/Icon/draw.py   (needs Pillow and numpy)
import sys, numpy as np
from PIL import Image, ImageDraw, ImageChops
S = 4096
def spline(pts, n=60):
    # Catmull-Rom through (x, y, w) points.
    P = np.array(pts, float); P = np.vstack([P[0], P, P[-1]]); out = []
    for i in range(1, len(P) - 2):
        p0, p1, p2, p3 = P[i-1], P[i], P[i+1], P[i+2]
        for t in np.linspace(0, 1, n, endpoint=False):
            t2, t3 = t*t, t*t*t
            out.append(0.5*((2*p1) + (-p0+p2)*t + (2*p0-5*p1+4*p2-p3)*t2 + (-p0+3*p1-3*p2+p3)*t3))
    out.append(P[-2]); return np.array(out)
def ribbon(pts, grow=0.0):
    c = spline(pts); xy, w = c[:, :2], np.maximum(c[:, 2] + grow, 0)
    d = np.gradient(xy, axis=0); d /= np.linalg.norm(d, axis=1, keepdims=True) + 1e-9
    nrm = np.stack([-d[:, 1], d[:, 0]], 1)
    left, right = xy + nrm * w[:, None] / 2, xy - nrm * w[:, None] / 2
    poly = np.vstack([left, right[::-1]]) * S
    return [tuple(p) for p in poly]
def mask(poly):
    m = Image.new('L', (S, S), 0); ImageDraw.Draw(m).polygon(poly, fill=255); return m
def fill(m, top, bottom):
    yy, xx = np.mgrid[0:S, 0:S] / S; g = np.clip((xx + yy) / 2, 0, 1)[..., None]
    rgb = np.array(top, float) * (1 - g) + np.array(bottom, float) * g
    return Image.fromarray(np.dstack([rgb, np.asarray(m)]).astype(np.uint8), 'RGBA')
# The loop: thin where it starts at the upper left, thick round the bottom, through the crossing, over the hump, thin tail.
loop = [(0.25,0.43,0.000),(0.14,0.51,0.055),(0.15,0.63,0.095),(0.27,0.72,0.120),(0.43,0.69,0.120),
        (0.52,0.60,0.110),(0.57,0.48,0.100),(0.63,0.37,0.100),(0.71,0.31,0.095),(0.79,0.32,0.080),(0.84,0.40,0.050),(0.83,0.50,0.000)]
# The swoosh: a fine tip at the top left, down, across through the crossing, out to a tip at the lower right.
swoosh = [(0.30,0.16,0.000),(0.21,0.25,0.026),(0.25,0.34,0.042),(0.40,0.41,0.048),(0.56,0.47,0.048),
          (0.69,0.56,0.040),(0.78,0.67,0.028),(0.80,0.80,0.000)]
def icon():
    a = mask(ribbon(loop)); b = mask(ribbon(swoosh)); gap = mask(ribbon(swoosh, grow=0.035))
    a = ImageChops.subtract(a, gap)                     # the swoosh passes over the loop with a small gap
    img = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    img.alpha_composite(fill(a, (238, 52, 48), (150, 12, 34)))
    img.alpha_composite(fill(b, (255, 122, 72), (214, 30, 44)))
    return img


def square(im):  # trim to the drawing, centre it in a square with a little room round it
    c = im.crop(im.getchannel('A').getbbox()); w, h = c.size; side = int(max(w, h) * 1.06)
    sq = Image.new('RGBA', (side, side), (0, 0, 0, 0)); sq.alpha_composite(c, ((side - w) // 2, (side - h) // 2))
    return sq.resize((1024, 1024), Image.LANCZOS)


big = square(icon().resize((1024, 1024), Image.LANCZOS))
assets = 'src/Webignite.Desktop/Assets/'
big.save(assets + 'ignis.ico', sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
big.resize((128, 128), Image.LANCZOS).save(assets + 'icon.png')
