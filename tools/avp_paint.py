"""Render the avp characters as smoothly-shaded RGBA PNGs.

Instead of pixel maps, each body part is a capsule chain (polyline + radius
profile). A signed-distance field per part gives anti-aliased coverage and a
pseudo-3D surface normal (SDF inflation), which is lit with key + rim lights
and per-material specular - so the figures read as glossy 3D renders rather
than pixel art.

Coordinates are in the same "map units" as the old pixel maps (alien 104x60,
predator 84x68, facing RIGHT); output PNGs are OUT=6 pixels per map unit,
rendered at 2x supersampling. The C# loads the PNGs and scales them.

Run: python3 avp_paint.py  ->  ../assets/*.png + /tmp/sprites_real.png
"""
import math
import os
import numpy as np
from PIL import Image

OUT = 6          # output pixels per map unit
SS = 2           # supersample factor
S = OUT * SS     # internal pixels per map unit
ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets')

# light setup: key from upper-left-front, rim from upper-right
KEY = np.array([-0.45, -0.55, 0.70]); KEY /= np.linalg.norm(KEY)
RIM = np.array([0.6, -0.5, 0.25]); RIM /= np.linalg.norm(RIM)

# materials: base RGB, diffuse, specular, shininess, rim strength, rim RGB
MAT = {
    'chitin':   ((30, 36, 48), 0.9, 1.00, 26, 0.9, (110, 135, 160)),
    'chitin2':  ((20, 24, 33), 0.8, 0.70, 20, 0.6, (80, 100, 120)),   # far limbs
    'dome':     ((44, 54, 68), 1.0, 1.60, 60, 1.1, (150, 175, 200)),
    'gullet':   ((70, 14, 18), 0.8, 0.50, 10, 0.3, (120, 60, 60)),
    'teeth':    ((228, 226, 214), 0.9, 0.80, 30, 0.2, (255, 255, 255)),
    'skin':     ((186, 144, 96), 0.95, 0.22, 7, 0.45, (255, 220, 170)),
    'skin2':    ((140, 104, 66), 0.85, 0.18, 6, 0.30, (200, 170, 130)),
    'dread':    ((58, 44, 30), 0.85, 0.30, 9, 0.35, (140, 110, 80)),
    'metal':    ((172, 180, 192), 1.0, 1.80, 70, 0.8, (230, 240, 255)),
    'metal2':   ((96, 104, 116), 0.9, 1.10, 40, 0.5, (180, 195, 215)),
    'armor':    ((78, 84, 96), 0.9, 0.70, 22, 0.5, (150, 165, 185)),
    'armor2':   ((44, 48, 56), 0.85, 0.45, 16, 0.4, (110, 120, 135)),
    'gold':     ((205, 165, 60), 1.0, 1.30, 36, 0.6, (255, 235, 170)),
    'blade':    ((215, 222, 232), 1.0, 2.20, 90, 0.9, (255, 255, 255)),
    'bone':     ((220, 214, 196), 0.9, 0.50, 18, 0.3, (255, 250, 235)),
    'cloth':    ((48, 42, 36), 0.85, 0.10, 4, 0.2, (90, 80, 70)),
    'red':      ((255, 52, 36), 1.0, 1.20, 30, 0.8, (255, 150, 130)),
}


def smooth(pts, n=2):
    for _ in range(n):
        out = [pts[0]]
        for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
            out.append((x0 * .75 + x1 * .25, y0 * .75 + y1 * .25))
            out.append((x0 * .25 + x1 * .75, y0 * .25 + y1 * .75))
        out.append(pts[-1])
        pts = out
    return pts


def interp(ctrl, t):
    for (t0, v0), (t1, v1) in zip(ctrl, ctrl[1:]):
        if t0 <= t <= t1:
            f = (t - t0) / (t1 - t0) if t1 > t0 else 0
            return v0 + (v1 - v0) * f
    return ctrl[-1][1]


class Frame:
    """Accumulates shaded parts (painter's order) into an RGBA canvas."""

    def __init__(self, w_units, h_units):
        self.W, self.H = w_units * S, h_units * S
        ys, xs = np.mgrid[0:self.H, 0:self.W]
        self.px = xs / S        # map-unit coordinates per pixel
        self.py = ys / S
        self.rgb = np.zeros((self.H, self.W, 3))
        self.alpha = np.zeros((self.H, self.W))
        self.matid = np.full((self.H, self.W), '', dtype=object)

    def _sdf(self, pts, radii):
        """Distance to capsule chain minus local radius; also depth ratio."""
        pts = smooth(pts)
        rc = radii if isinstance(radii, list) else [(0, radii), (1, radii)]
        lens = [math.dist(a, b) for a, b in zip(pts, pts[1:])]
        total = sum(lens) or 1.0
        best = np.full((self.H, self.W), 1e9)
        bestr = np.full((self.H, self.W), 1e-6)
        acc = 0.0
        for (x0, y0), (x1, y1), L in zip(pts, pts[1:], lens):
            if L < 1e-9:
                continue
            dx, dy = x1 - x0, y1 - y0
            t = ((self.px - x0) * dx + (self.py - y0) * dy) / (L * L)
            t = np.clip(t, 0, 1)
            d = np.hypot(self.px - (x0 + t * dx), self.py - (y0 + t * dy))
            u0, u1 = acc / total, (acc + L) / total
            r = interp(rc, u0) + (interp(rc, u1) - interp(rc, u0)) * t
            closer = d - r < best - bestr
            best = np.where(closer, d, best)
            bestr = np.where(closer, r, bestr)
            acc += L
        return best, bestr

    def cap(self, pts, radii, mat, tex=None):
        """Render one capsule-chain part with SDF lighting and composite."""
        d, r = self._sdf(pts, radii)
        sd = d - r
        a = np.clip(-sd * S / 1.6 + 0.5, 0, 1)          # AA coverage
        if a.max() <= 0:
            return
        # inflated normal: radial in-plane component + bulge z
        q = np.clip(d / np.maximum(r, 1e-6), 0, 1)      # 0 center -> 1 edge
        gy, gx = np.gradient(d)
        gn = np.hypot(gx, gy) + 1e-9
        nx, ny = gx / gn * q, gy / gn * q
        nz = np.sqrt(np.clip(1 - nx * nx - ny * ny, 0, 1))

        base, diff_k, spec_k, shin, rim_k, rim_c = MAT[mat]
        base = np.array(base, float) / 255
        rim_c = np.array(rim_c, float) / 255

        ndl = np.clip(nx * KEY[0] + ny * KEY[1] + nz * KEY[2], 0, 1)
        # Blinn half-vector with view (0,0,1)
        hv = KEY + np.array([0, 0, 1.0]); hv /= np.linalg.norm(hv)
        spec = np.clip(nx * hv[0] + ny * hv[1] + nz * hv[2], 0, 1) ** shin
        rim = np.clip(nx * RIM[0] + ny * RIM[1] + nz * RIM[2], 0, 1) ** 3

        col = base * (0.30 + 0.85 * diff_k * ndl)[..., None]
        col += spec_k * spec[..., None] * np.array([1.0, 1.0, 1.0])
        col += rim_k * rim[..., None] * rim_c
        if tex is not None:
            col *= tex[..., None]
        col = np.clip(col, 0, 1)

        m = a > 0.003
        aa = a[m][..., None]
        self.rgb[m] = self.rgb[m] * (1 - aa) + col[m] * aa
        self.alpha[m] = self.alpha[m] * (1 - a[m]) + a[m]
        self.matid[m] = np.where(a[m] > 0.5, mat, self.matid[m])

    def dot(self, x, y, r, mat):
        self.cap([(x, y), (x + 0.01, y)], r, mat)

    def darken_pattern(self, mask_fn, mats, k=0.45):
        """Multiply matching-material pixels by k where mask_fn(px,py)."""
        sel = mask_fn(self.px, self.py) & np.isin(self.matid, mats) & (self.alpha > 0.3)
        self.rgb[sel] *= k

    def mottle(self, seed, mats, density=0.5, k=0.55, cell=2.0):
        """Clustered dark spots over the given materials (predator hide)."""
        rng = np.random.default_rng(seed)
        gw, gh = int(self.W / S / cell) + 2, int(self.H / S / cell) + 2
        grid = rng.random((gh, gw)) < density
        gx = np.clip((self.px / cell).astype(int), 0, gw - 1)
        gy = np.clip((self.py / cell).astype(int), 0, gh - 1)
        inside_cell = ((self.px / cell) % 1 - 0.5) ** 2 + ((self.py / cell) % 1 - 0.5) ** 2 < 0.09
        sel = grid[gy, gx] & inside_cell & np.isin(self.matid, mats) & (self.alpha > 0.3)
        self.rgb[sel] *= k

    def save(self, path):
        img = np.concatenate([self.rgb, self.alpha[..., None]], axis=2)
        img = (np.clip(img, 0, 1) * 255).astype(np.uint8)
        im = Image.fromarray(img, 'RGBA')
        im = im.resize((self.W // SS, self.H // SS), Image.LANCZOS)
        im.save(path)
        return im


# ======================================================================
# ALIEN — 104x60 map units, floor y=58, facing right.
# ======================================================================

def alien_head_axis(rear):
    """Returns (axis points front->back, radius profile) for the cranium."""
    CYF, CYB = 15 - rear * 4, 8 - rear * 6
    axis = []
    for i in range(9):
        u = i / 8                       # 0 = face, 1 = tip
        x = 101 - u * 61
        cy = CYF + (CYB - CYF) * u + max(0.0, 0.14 - u) * 20
        axis.append((x, cy))
    Rr = [(0.0, 6.4), (0.18, 8.0), (0.45, 7.7), (0.7, 5.9), (0.9, 3.1), (1.0, 1.1)]
    return axis, Rr


def alien_mouth(f, axis, Rr, open_mouth):
    """Teeth row + gullet pinned to the cranium underside."""
    def under(u):
        x = 101 - u * 61
        cy = axis_y(axis, u)
        return x, cy + interp(Rr, u)
    def axis_y(axis, u):
        i = u * 8
        lo = int(min(7, i)); f2 = i - lo
        return axis[lo][1] * (1 - f2) + axis[min(8, lo + 1)][1] * f2

    if open_mouth:
        # dark gaping gullet wedge + two teeth rows
        gx, gy = under(0.04)
        f.cap([(gx - 14, gy - 2), (gx + 1, gy - 1)], [(0, 0.6), (1, 2.6)], 'gullet')
        f.cap([(gx - 12, gy + 3.5), (gx + 1, gy + 1.5)], [(0, 0.8), (1, 1.4)], 'chitin')
        for i in range(8):
            u = 0.015 + i * 0.022
            tx, ty = under(u)
            f.cap([(tx, ty - 2.4 - i * 0.16), (tx, ty - 1.6 - i * 0.16)], 0.42, 'teeth')
        for i in range(7):
            tx = gx - 10.5 + i * 1.65
            f.cap([(tx, gy + 2.6 - i * 0.12), (tx, gy + 1.8 - i * 0.12)], 0.4, 'teeth')
    else:
        # closed skeletal grin along the jawline
        for i in range(10):
            u = 0.01 + i * 0.018
            tx, ty = under(u)
            f.cap([(tx, ty - 1.05), (tx, ty - 0.35)], 0.40, 'teeth')


def alien(pose):
    f = Frame(104, 60)
    rear = 1.0 if pose == 'attack' else 0.0
    sw = 4 if pose == 'walkA' else (-4 if pose == 'walkB' else 0)

    # --- far limbs (darker material) ---
    if pose == 'attack':
        f.cap([(40, 30), (32, 38), (38, 46)], [(0, 3), (1, 2)], 'chitin2')
        f.cap([(32, 44), (20, 50), (24, 56), (34, 58)], [(0, 4), (.5, 2.5), (1, 1.5)], 'chitin2')
    else:
        f.cap([(40, 30), (34 - sw, 40), (40 - sw, 48)], [(0, 3), (1, 2)], 'chitin2')
        f.cap([(32, 44), (22 - sw, 52), (26 - sw, 56), (36 - sw, 58)],
              [(0, 4.5), (.5, 2.5), (1, 1.5)], 'chitin2')

    # --- tail with blade ---
    if pose == 'walkA':
        tail = [(34, 46), (18, 53), (6, 50), (0, 41)]
    elif pose == 'walkB':
        tail = [(34, 46), (16, 50), (4, 54), (0, 50)]
    else:
        tail = [(34, 46), (16, 40), (8, 22), (16, 8), (28, 4)]
    f.cap(tail, [(0, 3.4), (0.7, 1.9), (1, 0.9)], 'chitin')
    sm = smooth(tail)
    (ex, ey), (px2, py2) = sm[-1], sm[-4]
    n = math.hypot(ex - px2, ey - py2) or 1
    dxn, dyn = (ex - px2) / n, (ey - py2) / n
    f.cap([(ex, ey), (ex + dxn * 6, ey + dyn * 6)], [(0, 2.2), (1, 0.2)], 'chitin')

    # --- dorsal tubes ---
    cr = 2 if pose == 'attack' else 0
    f.cap([(46, 24 + cr), (38, 8 + cr)], [(0, 2.6), (1, 1.0)], 'chitin2')
    f.cap([(42, 27 + cr), (30, 13 + cr)], [(0, 2.2), (1, 0.9)], 'chitin2')
    f.cap([(48, 23 + cr), (43, 7 + cr)], [(0, 2.1), (1, 0.9)], 'chitin')
    f.cap([(44, 26 + cr), (34, 11 + cr)], [(0, 1.9), (1, 0.8)], 'chitin')

    # --- torso, pelvis, neck ---
    f.cap([(52, 24 + cr), (44, 30 + cr), (40, 40), (36, 46)],
          [(0, 6.2), (0.4, 6.8), (1, 4.8)], 'chitin')
    f.cap([(34, 45), (38, 45)], 4.8, 'chitin')
    # rib ridges: thin brighter cords over the flank
    for i in range(4):
        f.cap([(44 - i * 2, 28 + i * 5 + cr), (52 - i, 31 + i * 5 + cr),
               (55 - i, 35 + i * 5)], 0.45, 'chitin')
    f.cap([(56, 20 - rear * 4), (47, 28)], [(0, 4.8), (1, 5.8)], 'chitin')

    # --- near limbs ---
    if pose == 'attack':
        f.cap([(50, 28), (62, 20), (74, 12)], [(0, 3.2), (1, 1.9)], 'chitin')
        for fx, fy in [(80, 8), (82, 12), (78, 16)]:
            f.cap([(74, 12), (fx, fy)], [(0, 1.1), (1, 0.3)], 'chitin')
        f.cap([(38, 46), (52, 50), (48, 56)], [(0, 4.8), (1, 2.9)], 'chitin')
        f.cap([(48, 56), (60, 58)], [(0, 2.0), (1, 1.0)], 'chitin')
    else:
        f.cap([(50, 28), (60 + sw // 2, 36), (68 + sw, 46)], [(0, 3.2), (1, 1.9)], 'chitin')
        for fx, fy in [(74 + sw, 50), (76 + sw, 47), (72 + sw, 52)]:
            f.cap([(68 + sw, 46), (fx, fy)], [(0, 1.0), (1, 0.3)], 'chitin')
        f.cap([(60 + sw // 2, 36), (64 + sw // 2, 31)], [(0, 1.3), (1, 0.3)], 'chitin')
        f.cap([(38, 44), (52 + sw, 51)], [(0, 5.2), (1, 3.8)], 'chitin')
        f.cap([(52 + sw, 51), (46 + sw, 56)], 2.9, 'chitin')
        f.cap([(46 + sw, 56), (56 + sw, 58)], [(0, 2.1), (1, 1.3)], 'chitin')
        f.cap([(56 + sw, 58), (62 + sw, 57)], [(0, 1.1), (1, 0.3)], 'chitin')

    # --- the cranium (glossy dome material) ---
    axis, Rr = alien_head_axis(rear)
    f.cap(axis, [(0, 6.4), (0.18, 8.0), (0.45, 7.7), (0.7, 5.9), (0.9, 3.1), (1.0, 1.1)], 'dome')
    alien_mouth(f, axis, Rr, pose == 'attack')

    return f


def alien_dead():
    f = Frame(104, 26)
    fl = 24
    f.cap([(34, fl - 6), (16, fl - 3), (2, fl - 4)], [(0, 2.9), (1, 1.0)], 'chitin')
    f.cap([(28, fl - 7), (50, fl - 7)], [(0, 5.2), (0.5, 6.0), (1, 5.0)], 'chitin')
    f.cap([(30, fl - 10), (24, fl - 18), (32, fl - 22)], [(0, 3.8), (1, 1.8)], 'chitin')
    f.cap([(44, fl - 10), (42, fl - 18), (50, fl - 20)], [(0, 3.3), (1, 1.8)], 'chitin')
    f.cap([(52, fl - 8), (60, fl - 4)], [(0, 2.0), (1, 1.2)], 'chitin')
    # head on the ground
    axis = [(100 - u / 8 * 50, fl - 7 - (u / 8) * 2) for u in range(9)]
    f.cap(axis, [(0, 6.2), (0.2, 7.7), (0.5, 7.3), (0.75, 5.4), (0.92, 2.9), (1, 1.1)], 'dome')
    for i in range(8):
        x = 98 - i * 1.6
        f.cap([(x, fl - 1.6), (x, fl - 0.9)], 0.4, 'teeth')
    return f


# ======================================================================
# PREDATOR — 84x68 map units, floor y=66, facing right.
# ======================================================================

def pred_legs(f, pose):
    if pose == 'walkA':
        near, far = [(48, 46), (56, 55), (53, 64)], [(38, 46), (30, 55), (33, 64)]
        nf, ff = (50, 60), (28, 38)
    elif pose == 'walkB':
        near, far = [(48, 46), (50, 55), (48, 64)], [(38, 46), (36, 55), (38, 64)]
        nf, ff = (45, 55), (33, 43)
    elif pose == 'attack':
        near, far = [(50, 46), (62, 54), (60, 64)], [(38, 46), (24, 54), (20, 64)]
        nf, ff = (57, 68), (16, 26)
    else:
        near, far = [(48, 46), (58, 54), (56, 64)], [(38, 46), (28, 54), (29, 64)]
        nf, ff = (53, 64), (26, 36)
    f.cap(far, [(0, 4.8), (0.5, 3.5), (1, 2.7)], 'skin2')
    f.cap([( ff[0] - 1, 64.5), (ff[1] - 1, 64.5)], 1.9, 'armor2')
    f.cap(near, [(0, 5.3), (0.5, 3.9), (1, 2.9)], 'skin')
    f.cap([(nf[0] - 2, 64.5), (nf[1], 64.5)], 2.0, 'armor2')


def pred_caster(f, raised):
    if raised:
        f.cap([(24, 9), (30, 20)], 1.9, 'armor2')
        f.cap([(21, 7), (32, 3)], 2.8, 'armor')
        f.cap([(32, 2.5), (46, 0.5)], 1.5, 'armor')
        f.cap([(45, 0.5), (47, 0.2)], 1.8, 'armor2')
        f.cap([(22, 5.2), (30, 4.4)], 0.5, 'gold')
    else:
        f.cap([(24, 8), (30, 20)], 1.9, 'armor2')
        f.cap([(21, 5), (32, 5)], 2.8, 'armor')
        f.cap([(32, 4.4), (46, 3.6)], 1.5, 'armor')
        f.cap([(45, 3.5), (47, 3.4)], 1.8, 'armor2')
        f.cap([(22, 3.2), (30, 3.2)], 0.5, 'gold')


def pred_dreads(f):
    strands = [
        ((41, 8), (30, 16), (26, 30)), ((43, 7), (33, 18), (29, 33)),
        ((45, 6), (36, 16), (32, 33)), ((47, 6), (40, 18), (36, 31)),
        ((49, 7), (44, 18), (41, 27)), ((51, 9), (49, 16), (47, 23)),
        ((52, 10), (55, 16), (55, 22)), ((53, 12), (57, 17), (58, 21)),
    ]
    for i, pts in enumerate(strands):
        f.cap(list(pts), [(0, 1.4), (1, 0.9)], 'dread')
        sm = smooth(list(pts))
        for j, (x, y) in enumerate(sm):
            if j % 7 == 4:
                f.dot(x, y, 0.9, 'gold' if (i + j) % 3 == 0 else 'skin2')


def pred_head(f):
    f.cap([(45, 20), (45, 23)], 2.1, 'skin2')                   # neck
    f.cap([(44, 12), (48, 12)], 6.0, 'metal')                   # skull
    f.cap([(49, 13.5), (53.5, 13.5)], 3.6, 'metal')             # snout
    f.cap([(44, 17.5), (49, 18)], 2.6, 'metal2')                # jaw shade
    f.cap([(45, 10.2), (53, 10.4)], 0.75, 'armor2')             # eye slit
    f.cap([(39.5, 9), (41, 9)], 1.6, 'armor2')                  # laser unit
    f.dot(41.6, 8.6, 0.55, 'red')
    f.dot(50, 16, 0.45, 'armor2'); f.dot(52, 16, 0.45, 'armor2')  # vents


def pred(pose):
    f = Frame(84, 68)
    pred_caster(f, pose == 'fire')
    f.cap([(34, 26), (28, 36), (30, 44)], [(0, 3.8), (1, 2.4)], 'skin2')   # far arm
    f.dot(30, 45, 2.0, 'skin2')
    pred_legs(f, pose)
    f.cap([(43, 23), (44, 34), (44, 45)], [(0, 11.5), (0.35, 9.8), (1, 6.8)], 'skin')  # torso
    f.cap([(34, 22), (52, 22)], 4.6, 'skin')                    # traps/shoulders
    f.dot(32.5, 24, 4.2, 'skin'); f.dot(53.5, 24, 4.2, 'skin')  # deltoids
    # pec/ab definition: shallow dark creases
    f.cap([(38, 28), (50, 28)], 0.45, 'skin2')
    for yy in (33, 37, 41):
        f.cap([(40, yy), (49, yy)], 0.4, 'skin2')
    f.cap([(44.5, 30), (44.5, 44)], 0.4, 'skin2')
    pred_dreads(f)
    pred_head(f)

    # near arm + gauntlet + blades
    if pose == 'attack':
        f.cap([(52, 26), (62, 27)], [(0, 4.2), (1, 3.2)], 'skin')
        f.cap([(61, 27), (70, 27)], 3.4, 'armor')
        f.cap([(62, 24.4), (69, 24.4)], 0.5, 'gold')
        f.dot(72, 27, 2.4, 'skin')
        f.cap([(70, 24.5), (83, 20.5)], [(0, 0.9), (1, 0.15)], 'blade')
        f.cap([(70, 29), (83, 26)], [(0, 0.9), (1, 0.15)], 'blade')
    elif pose == 'fire':
        f.cap([(52, 26), (56, 36), (52, 42)], [(0, 4.2), (1, 2.7)], 'skin')
        f.cap([(49, 43), (57, 43)], 3.2, 'armor')
    else:
        f.cap([(52, 26), (58, 36), (56, 44)], [(0, 4.2), (1, 2.7)], 'skin')
        f.cap([(53, 45.5), (61, 45.5)], 3.4, 'armor')
        f.cap([(54, 43), (60, 43)], 0.5, 'gold')
        f.dot(63, 47, 2.4, 'skin')
        f.cap([(62, 44), (74, 40)], [(0, 0.9), (1, 0.15)], 'blade')
        f.cap([(62, 47), (74, 44)], [(0, 0.9), (1, 0.15)], 'blade')

    f.cap([(37, 48), (51, 48)], 2.6, 'armor2')                  # belt
    f.dot(44, 48, 1.0, 'gold')
    f.cap([(39, 51.5), (39.5, 53.5)], 1.4, 'bone')              # skull trophy
    f.cap([(42, 51), (46, 57), (45, 58)], [(0, 3.4), (1, 2.2)], 'cloth')   # loin
    for x in range(38, 52, 3):                                  # necklace
        f.dot(x, 21.5, 0.7, 'bone')

    # hide texture: mottled spots + fishnet on the legs
    f.mottle(seed=7, mats=['skin', 'skin2'], density=0.42, k=0.62, cell=2.4)
    f.darken_pattern(
        lambda px, py: (py > 46) & ((np.abs((px + py) % 4) < 0.7) | (np.abs((px - py) % 4) < 0.7)),
        ['skin', 'skin2'], k=0.55)
    return f


def pred_dead():
    f = Frame(84, 24)
    fl = 22
    f.cap([(10, fl - 9), (18, fl - 9)], 4.6, 'metal')           # mask
    f.cap([(6, fl - 8), (10, fl - 8)], 3.0, 'metal2')           # snout (left)
    f.cap([(8, fl - 10.5), (14, fl - 10.5)], 0.6, 'armor2')     # eye slit
    f.cap([(22, fl - 7), (46, fl - 7)], [(0, 4.6), (0.5, 5.2), (1, 4.0)], 'skin')
    f.cap([(46, fl - 7), (58, fl - 5)], 3.2, 'skin2')
    f.cap([(34, fl - 11), (30, fl - 18), (36, fl - 21)], [(0, 3.3), (1, 2.0)], 'skin')
    f.cap([(44, fl - 11), (43, fl - 17), (50, fl - 19)], [(0, 2.9), (1, 1.9)], 'skin2')
    f.cap([(62, fl - 14), (74, fl - 14)], 2.2, 'armor')         # caster knocked off
    f.cap([(73, fl - 14), (75, fl - 14)], 2.6, 'armor2')
    for i, ex in enumerate([2, 4, 8]):                          # dreads splayed
        f.cap([(10, fl - 12 + i), (ex, fl - 2 - i * 3)], 1.1, 'dread')
    f.cap([(30, fl - 4.5), (40, fl - 4.5)], 1.8, 'armor2')      # belt
    f.dot(13, fl - 12, 0.5, 'red')
    f.mottle(seed=11, mats=['skin', 'skin2'], density=0.42, k=0.62, cell=2.4)
    return f


# ====================== output ======================

FRAMES = [
    ('AlienWalkA', lambda: alien('walkA')),
    ('AlienWalkB', lambda: alien('walkB')),
    ('AlienAttack', lambda: alien('attack')),
    ('AlienDead', alien_dead),
    ('PredWalkA', lambda: pred('walkA')),
    ('PredWalkB', lambda: pred('walkB')),
    ('PredAttack', lambda: pred('attack')),
    ('PredFire', lambda: pred('fire')),
    ('PredDead', pred_dead),
]


def main():
    os.makedirs(ASSETS, exist_ok=True)
    imgs = []
    for name, fn in FRAMES:
        frame = fn()
        img = frame.save(os.path.join(ASSETS, name + '.png'))
        imgs.append((name, img))
        print(f'{name}: {img.size}')
    pad = 16
    W = sum(i.width for _, i in imgs) + pad * (len(imgs) + 1)
    H = max(i.height for _, i in imgs) + pad * 2
    sheet = Image.new('RGB', (W, H), (40, 40, 48))
    x = pad
    for _, i in imgs:
        sheet.paste(i, (x, H - pad - i.height), i)
        x += i.width + pad
    sheet.save('/tmp/sprites_real.png')
    print('contact sheet -> /tmp/sprites_real.png', sheet.size)


main()
