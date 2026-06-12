"""Generate the avp sprite pixel-maps and emit C# string arrays.

Both characters are generated FACING RIGHT (canonical); the C# flips them for
left-facing. Shapes are built from parametric "tubes" (smoothed polylines with
varying radius), auto-outlined, band-shaded, then detailed.

Run: python3 avp_art.py
  -> /tmp/sprites_big.png   preview contact sheet
  -> /tmp/sprites_cs.txt    C# array bodies for Sprites.cs
"""
import math
from PIL import Image

ALIEN_PAL = {
    'k': (13, 16, 21), 'd': (36, 44, 55), 'h': (64, 78, 94), 'g': (100, 120, 140),
    'w': (148, 170, 190), 't': (225, 225, 212), 'r': (60, 12, 16), 's': (172, 180, 188),
}
PRED_PAL = {
    'k': (12, 13, 16), 'S': (196, 158, 104), 'K': (146, 110, 68), 'D': (96, 66, 40),
    'H': (52, 40, 28), 'h': (104, 80, 52), 'M': (176, 184, 194), 'm': (108, 116, 128),
    'A': (92, 98, 108), 'a': (48, 52, 60), 'G': (212, 172, 56), 'B': (228, 232, 240),
    'E': (255, 48, 32), 'N': (40, 36, 32),
}


def smooth(pts, n=2):
    """Chaikin corner cutting for soft curves."""
    for _ in range(n):
        out = [pts[0]]
        for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
            out.append((x0 * 0.75 + x1 * 0.25, y0 * 0.75 + y1 * 0.25))
            out.append((x0 * 0.25 + x1 * 0.75, y0 * 0.25 + y1 * 0.75))
        out.append(pts[-1])
        pts = out
    return pts


def interp(ctrl, t):
    """Piecewise-linear interpolation over [(t0,v0),...]."""
    for (t0, v0), (t1, v1) in zip(ctrl, ctrl[1:]):
        if t0 <= t <= t1:
            f = (t - t0) / (t1 - t0) if t1 > t0 else 0
            return v0 + (v1 - v0) * f
    return ctrl[-1][1]


class G:
    def __init__(self, w, h):
        self.w, self.h = w, h
        self.g = [['.'] * w for _ in range(h)]

    def set(self, x, y, c):
        x, y = round(x), round(y)
        if 0 <= x < self.w and 0 <= y < self.h:
            self.g[y][x] = c

    def get(self, x, y):
        x, y = round(x), round(y)
        if 0 <= x < self.w and 0 <= y < self.h:
            return self.g[y][x]
        return '.'

    def disc(self, cx, cy, r, c, only=None):
        for y in range(int(cy - r), int(cy + r) + 2):
            for x in range(int(cx - r), int(cx + r) + 2):
                if (x - cx) ** 2 + (y - cy) ** 2 <= r * r + 0.4:
                    if only is None or self.get(x, y) in only:
                        self.set(x, y, c)

    def tube(self, pts, radii, c, only=None, smooth_n=2):
        """Polyline through pts; radius interpolated along length. Returns the
        smoothed point list so callers can decorate along it."""
        pts = smooth(pts, smooth_n)
        total = sum(math.dist(a, b) for a, b in zip(pts, pts[1:])) or 1
        acc = 0.0
        rc = radii if isinstance(radii, list) else [(0, radii), (1, radii)]
        for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
            seg = math.dist((x0, y0), (x1, y1))
            steps = max(2, int(seg * 2))
            for i in range(steps + 1):
                t = i / steps
                d = (acc + seg * t) / total
                self.disc(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t,
                          interp(rc, d), c, only)
            acc += seg
        return pts

    def ell(self, cx, cy, rx, ry, c, only=None):
        for y in range(int(cy - ry), int(cy + ry) + 2):
            for x in range(int(cx - rx), int(cx + rx) + 2):
                if ((x - cx) / rx) ** 2 + ((y - cy) / ry) ** 2 <= 1.0:
                    if only is None or self.get(x, y) in only:
                        self.set(x, y, c)

    def rect(self, x0, y0, x1, y1, c, only=None):
        for y in range(int(y0), int(y1) + 1):
            for x in range(int(x0), int(x1) + 1):
                if only is None or self.get(x, y) in only:
                    self.set(x, y, c)

    def poly(self, pts, c, only=None):
        ys = [p[1] for p in pts]
        for y in range(int(min(ys)), int(max(ys)) + 1):
            xs = []
            n = len(pts)
            for i in range(n):
                x0, y0 = pts[i]
                x1, y1 = pts[(i + 1) % n]
                if (y0 <= y < y1) or (y1 <= y < y0):
                    xs.append(x0 + (x1 - x0) * (y - y0) / (y1 - y0))
            xs.sort()
            for a, b in zip(xs[::2], xs[1::2]):
                for x in range(int(a), int(b) + 1):
                    if only is None or self.get(x, y) in only:
                        self.set(x, y, c)

    def clearpoly(self, pts):
        self.poly(pts, '.')

    def outline(self, oc='k'):
        out = []
        for y in range(self.h):
            for x in range(self.w):
                if self.g[y][x] == '.':
                    continue
                edge = False
                for dy in (-1, 0, 1):
                    for dx in (-1, 0, 1):
                        nx, ny = x + dx, y + dy
                        if nx < 0 or ny < 0 or nx >= self.w or ny >= self.h \
                                or self.g[ny][nx] == '.':
                            edge = True
                if edge:
                    out.append((x, y))
        for x, y in out:
            self.g[y][x] = oc

    def band_shade(self, x0, x1, y0, y1, bands, base='d'):
        """Within each column run of `base` cells, recolor by depth fraction.
        bands = [(frac_lt, char), ...]. Runs shorter than 6px only get a top
        highlight so thin limbs don't glow."""
        for x in range(x0, x1 + 1):
            y = y0
            while y <= y1:
                if self.get(x, y) != base:
                    y += 1
                    continue
                run0 = y
                while y <= y1 and self.get(x, y) == base:
                    y += 1
                run = y - run0
                if run < 6:
                    if run >= 3:
                        self.set(x, run0, 'h')
                    continue
                for i in range(run):
                    f = i / (run - 1)
                    for frac, ch in bands:
                        if f < frac:
                            self.set(x, run0 + i, ch)
                            break

    def rows(self):
        return [''.join(r).rstrip('.') for r in self.g]


# ======================================================================
# ALIEN — H.R. Giger xenomorph, side profile facing right. Canvas 104x60.
# Floor at y=58. The head is the star: a long smooth biomech cranium
# sweeping back well past the shoulders.
# ======================================================================

A_W, A_H = 104, 60
A_FLOOR = 58

def alien_head(g, open_mouth, rear=0.0):
    """Draw the cranium; returns (F, B, cols) where cols[x] = (top, bot)."""
    F, B = 101, 40                      # face front x, cranium tip x
    CYF, CYB = 15 - rear * 4, 8 - rear * 6
    R = [(0.0, 6.6), (0.18, 8.2), (0.45, 7.9), (0.7, 6.0), (0.9, 3.2), (1.0, 1.2)]
    cols = {}
    for x in range(B, F + 1):
        u = (F - x) / (F - B)
        cy = CYF + (CYB - CYF) * u + max(0.0, 0.14 - u) * 20   # face droops
        r = interp(R, u)
        cols[x] = (int(cy - r), int(cy + r))
        for y in range(int(cy - r), int(cy + r) + 1):
            g.set(x, y, 'd')
    if open_mouth:
        # carve a roaring wedge out of the front-bottom, refill as dark gullet
        for x in range(F - 16, F + 1):
            top, bot = cols[x]
            wedge = (x - (F - 16)) * 6 // 16
            for y in range(bot - wedge, bot + 1):
                g.set(x, y, 'r' if y > bot - wedge else 'd')
    return F, B, cols

def alien_head_detail(g, open_mouth, F, B, cols):
    # band shading over the cranium: bright specular along the top
    g.band_shade(B, F, 0, A_FLOOR,
                 [(0.10, 'w'), (0.30, 'g'), (0.55, 'h'), (0.85, 'd'), (1.1, 'k')])
    if not open_mouth:
        # skeletal grin pinned to the underside of the snout
        for i, x in enumerate(range(F - 18, F + 1)):
            top, bot = cols[x]
            g.set(x, bot, 'k')
            g.set(x, bot - 1, 't' if i % 2 == 0 else 'r')
            if x > F - 12:
                g.set(x, bot - 2, 't' if i % 2 == 1 else 'r')
    else:
        # roaring: teeth along the wedge top edge + slim lower jaw below
        for i, x in enumerate(range(F - 15, F + 1)):
            top, bot = cols[x]
            wedge = (x - (F - 16)) * 6 // 16
            g.set(x, bot - wedge, 't' if i % 2 == 0 else 'r')
        for i, x in enumerate(range(F - 13, F + 1)):
            top, bot = cols[x]
            g.set(x, bot + 1, 'd')
            g.set(x, bot + 2, 'k')
            if i % 2 == 0:
                g.set(x, bot, 't')
    # hollow cheek crease sweeping back from the mouth corner
    mtop, mbot = cols[F - 14]
    for x, y in smooth([(F - 15, mbot - 1), (F - 24, mbot - 4), (F - 32, mbot - 8)]):
        if g.get(x, y) in 'dh':
            g.set(x, y, 'k')

def alien_far_limbs(g, pose):
    if pose == 'attack':
        g.tube([(40, 30), (32, 38), (38, 46)], [(0, 3), (1, 2)], 'k')
        g.tube([(32, 44), (20, 50), (24, 56), (34, 58)],
               [(0, 4), (0.5, 2.5), (1, 1.5)], 'k')
    else:
        sw = 4 if pose == 'walkA' else -4
        g.tube([(40, 30), (34 - sw, 40), (40 - sw, 48)], [(0, 3), (1, 2)], 'k')
        g.tube([(32, 44), (22 - sw, 52), (26 - sw, 56), (36 - sw, 58)],
               [(0, 4.5), (0.5, 2.5), (1, 1.5)], 'k')

def alien_tail(g, pose):
    if pose == 'walkA':
        pts = [(34, 46), (18, 53), (6, 50), (0, 41)]
    elif pose == 'walkB':
        pts = [(34, 46), (16, 50), (4, 54), (0, 50)]
    else:  # attack: scorpion arch over the back, blade aimed forward
        pts = [(34, 46), (16, 40), (8, 22), (16, 8), (28, 4)]
    sm = g.tube(pts, [(0, 3.6), (0.7, 2.0), (1, 1.1)], 'd')
    # bony segment ticks along the curve
    acc = 0.0
    for (x0, y0), (x1, y1) in zip(sm, sm[1:]):
        seg = math.dist((x0, y0), (x1, y1))
        steps = max(1, int(seg))
        for i in range(steps):
            if int(acc + seg * i / steps) % 5 == 0:
                g.set(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps, 'k')
        acc += seg
    # blade tip
    (ex, ey), (px, py) = sm[-1], sm[-3]
    n = math.hypot(ex - px, ey - py) or 1
    dx, dy = (ex - px) / n, (ey - py) / n
    g.poly([(ex - dy * 2.5, ey + dx * 2.5), (ex + dy * 2.5, ey - dx * 2.5),
            (ex + dx * 7, ey + dy * 7)], 'd')

def alien_body(g, pose):
    cr = 2 if pose == 'attack' else 0
    # spine/torso: hunched curve from the neck down to the pelvis
    g.tube([(52, 24 + cr), (44, 30 + cr), (40, 40), (36, 46)],
           [(0, 6.5), (0.4, 7.0), (1, 5.0)], 'd')
    g.ell(36, 45, 6, 5, 'd')                                  # pelvis
    # dorsal tubes: two near (mid grey) + two far (black)
    g.tube([(46, 24 + cr), (38, 8 + cr)], [(0, 2.8), (1, 1.2)], 'k')
    g.tube([(42, 27 + cr), (30, 13 + cr)], [(0, 2.4), (1, 1.0)], 'k')
    g.tube([(48, 23 + cr), (43, 7 + cr)], [(0, 2.2), (1, 1.0)], 'd')
    g.tube([(44, 26 + cr), (34, 11 + cr)], [(0, 2.0), (1, 0.9)], 'd')

def alien_near_limbs(g, pose):
    if pose == 'attack':
        # both arms raised to grapple
        g.tube([(50, 28), (62, 20), (74, 12)], [(0, 3.4), (1, 2.0)], 'd')
        for fx, fy in [(80, 8), (82, 12), (78, 16)]:
            g.tube([(74, 12), (fx, fy)], 1.1, 'd')
        g.tube([(38, 46), (52, 50), (48, 56)], [(0, 5), (1, 3)], 'd')   # crouched leg
        g.tube([(48, 56), (60, 58)], 2.0, 'd')
    else:
        sw = 4 if pose == 'walkA' else -4
        # near arm: shoulder -> high elbow -> long forearm -> clawed hand
        g.tube([(50, 28), (60 + sw // 2, 36), (68 + sw, 46)], [(0, 3.4), (1, 2.0)], 'd')
        for fx, fy in [(74 + sw, 50), (76 + sw, 47), (72 + sw, 52)]:
            g.tube([(68 + sw, 46), (fx, fy)], 1.0, 'd')
        g.tube([(60 + sw // 2, 36), (64 + sw // 2, 31)], 1.4, 'd')      # elbow spike
        # near leg: digitigrade Z
        g.tube([(38, 44), (52 + sw, 51)], [(0, 5.5), (1, 4)], 'd')      # thigh
        g.tube([(52 + sw, 51), (46 + sw, 56)], 3.0, 'd')                # shin back
        g.tube([(46 + sw, 56), (56 + sw, 58)], 2.2, 'd')                # foot
        g.tube([(56 + sw, 58), (62 + sw, 57)], 1.2, 'd')                # toe claws

def alien(pose):
    g = G(A_W, A_H)
    alien_far_limbs(g, pose)
    alien_tail(g, pose)
    alien_body(g, pose)
    alien_near_limbs(g, pose)
    rear = 1.0 if pose == 'attack' else 0.0
    F, B, cols = alien_head(g, pose == 'attack', rear)
    g.tube([(56, 20 - rear * 4), (47, 28)], [(0, 5.0), (1, 6.0)], 'd')  # neck
    g.outline('k')
    # torso band shading + rib cage
    g.band_shade(28, 56, 18, 50, [(0.18, 'h'), (0.75, 'd'), (1.1, 'k')])
    for i in range(4):
        for x, y in smooth([(44 - i * 2, 28 + i * 5), (52 - i, 31 + i * 5),
                            (56 - i, 35 + i * 5)]):
            if g.get(x, y) == 'd':
                g.set(x, y, 'h')
    alien_head_detail(g, pose == 'attack', F, B, cols)
    return g

def alien_dead():
    g = G(A_W, 26)
    fl = 24
    # tail stretched out left
    g.tube([(34, fl - 6), (16, fl - 3), (2, fl - 4)], [(0, 3), (1, 1.2)], 'd')
    # crumpled body
    g.ell(40, fl - 7, 14, 6, 'd')
    # legs folded upward
    g.tube([(30, fl - 10), (24, fl - 18), (32, fl - 22)], [(0, 4), (1, 2)], 'd')
    g.tube([(44, fl - 10), (42, fl - 18), (50, fl - 20)], [(0, 3.5), (1, 2)], 'd')
    # arm flopped
    g.tube([(52, fl - 8), (60, fl - 4)], 2, 'd')
    # the long head resting on the ground, chin up
    F, B, CY = 100, 50, fl - 7
    R = [(0.0, 6.5), (0.2, 8.0), (0.5, 7.6), (0.75, 5.6), (0.92, 3.0), (1.0, 1.2)]
    for x in range(B, F + 1):
        u = (F - x) / (F - B)
        r = interp(R, u)
        for y in range(int(CY - r), int(CY + r) + 1):
            g.set(x, y, 'd')
    g.outline('k')
    g.band_shade(B, F, 0, fl,
                 [(0.12, 'w'), (0.34, 'g'), (0.6, 'h'), (0.9, 'd'), (1.1, 'k')])
    for i, x in enumerate(range(F - 12, F)):
        u = (F - x) / (F - B)
        bot = CY + interp(R, u)
        g.set(x, bot - 1, 't' if i % 2 == 0 else 'r')
    return g


# ======================================================================
# PREDATOR — Yautja hunter, side profile facing right. Canvas 84x68.
# Floor at y=66. Bio-mask, dreadlock mane, plasma caster, mottled skin,
# fishnet limbs, wrist blades.
# ======================================================================

P_W, P_H = 84, 68
P_FLOOR = 66

def pred_caster(g, raised):
    """Plasma caster floating over the far shoulder, clear of the head."""
    if raised:
        g.poly([(20, 4), (32, 0), (33, 6), (21, 10)], 'A')      # body, tilted up
        g.tube([(32, 2), (46, 0)], 1.7, 'A', smooth_n=0)        # barrel
        g.rect(45, 0, 47, 2, 'a')                               # muzzle
        g.tube([(24, 9), (30, 20)], 2.0, 'a')                   # mount arm
        g.rect(20, 4, 32, 5, 'a', only='A')
    else:
        g.rect(20, 2, 32, 8, 'A')
        g.tube([(32, 4), (46, 3)], 1.7, 'A', smooth_n=0)
        g.rect(45, 2, 47, 5, 'a')
        g.tube([(24, 8), (30, 20)], 2.0, 'a')
        g.rect(20, 2, 32, 3, 'a', only='A')

def pred_mask(g):
    """Compact angular bio-mask in profile with eye slit and snout."""
    g.tube([(45, 21), (45, 23)], 2.2, 'K', smooth_n=0)          # neck
    g.poly([(40, 8), (48, 6), (54, 10), (54, 14), (50, 19), (42, 19), (39, 14)], 'M')
    g.rect(43, 13, 53, 18, 'm', only='M')                       # lower shade
    g.rect(45, 10, 53, 11, 'a', only='Mm')                      # eye slit
    g.set(53, 10, 'k')
    g.set(48, 15, 'k'); g.set(50, 15, 'k')                      # vents
    g.rect(39, 8, 41, 11, 'a')                                  # tri-laser unit
    g.set(42, 9, 'E')

def pred_dreads(g):
    """Mane of dreadlocks falling back and to the sides."""
    strands = [
        ((41, 8), (30, 16), (26, 30)), ((43, 7), (33, 18), (29, 33)),
        ((45, 6), (36, 16), (32, 33)), ((47, 6), (40, 18), (36, 31)),
        ((49, 7), (44, 18), (41, 27)), ((51, 9), (49, 16), (47, 23)),
    ]
    for pts in strands:
        g.tube(list(pts), 1.5, 'H')
    for i, pts in enumerate(strands):
        sm = smooth(list(pts), 2)
        for j, (x, y) in enumerate(sm):
            if j % 6 == 3 and g.get(x, y) == 'H':
                g.set(x, y, 'G' if (i + j) % 3 == 0 else 'h')

def pred_legs(g, pose):
    """Near leg light, far leg dark."""
    if pose == 'walkA':
        near, far = [(48, 46), (56, 55), (53, 64)], [(38, 46), (30, 55), (33, 64)]
        nf, ff = (50, 60), (28, 38)
    elif pose == 'walkB':
        near, far = [(48, 46), (50, 55), (48, 64)], [(38, 46), (36, 55), (38, 64)]
        nf, ff = (45, 55), (33, 43)
    elif pose == 'attack':
        near, far = [(50, 46), (62, 54), (60, 64)], [(38, 46), (24, 54), (20, 64)]
        nf, ff = (57, 68), (16, 26)
    else:  # fire: braced
        near, far = [(48, 46), (58, 54), (56, 64)], [(38, 46), (28, 54), (29, 64)]
        nf, ff = (53, 64), (26, 36)
    g.tube(near, [(0, 5.5), (0.5, 4.0), (1, 3.0)], 'S')
    g.tube(far, [(0, 5.0), (0.5, 3.6), (1, 2.8)], 'K')
    g.rect(nf[0] - 4, 64, nf[1] + 1, P_FLOOR, 'a')              # boots
    g.rect(ff[0] - 3, 64, ff[1] + 1, P_FLOOR, 'a')

def pred_arms(g, pose):
    """Near arm with gauntlet; returns wrist-blade segments to draw last."""
    if pose == 'attack':
        g.tube([(52, 26), (62, 27)], [(0, 4.5), (1, 3.4)], 'S')
        g.rect(60, 23, 70, 31, 'a')                             # gauntlet
        g.rect(60, 23, 70, 24, 'A', only='a')
        g.set(63, 27, 'G'); g.set(66, 27, 'G')
        g.ell(72, 27, 2.5, 2.5, 'S')                            # fist
        return [((70, 24), (83, 20)), ((70, 29), (83, 26))]
    if pose == 'fire':
        g.tube([(52, 26), (56, 36), (52, 42)], [(0, 4.5), (1, 2.8)], 'S')
        g.rect(48, 40, 58, 46, 'a')
        g.rect(48, 40, 58, 41, 'A', only='a')
        return []
    g.tube([(52, 26), (58, 36), (56, 44)], [(0, 4.5), (1, 2.8)], 'S')
    g.rect(52, 42, 62, 49, 'a')                                 # gauntlet
    g.rect(52, 42, 62, 43, 'A', only='a')
    g.set(55, 45, 'G'); g.set(58, 45, 'G')
    g.ell(63, 47, 2.5, 2.5, 'S')
    return [((62, 44), (74, 40)), ((62, 47), (74, 44))]

def pred(pose):
    g = G(P_W, P_H)
    pred_caster(g, pose == 'fire')
    g.tube([(34, 26), (28, 36), (30, 44)], [(0, 4), (1, 2.5)], 'K')  # far arm
    g.ell(30, 45, 2, 2, 'K')
    pred_legs(g, pose)
    # torso: V-shape, broad shoulders to belt
    g.poly([(30, 20), (56, 20), (54, 34), (52, 46), (36, 46), (32, 34)], 'S')
    g.ell(43, 22, 13, 5, 'S')                                   # traps/shoulders
    blades = pred_arms(g, pose)
    g.rect(36, 46, 52, 50, 'a')                                 # belt
    g.poly([(40, 50), (50, 50), (47, 58), (43, 58)], 'N')       # loin cloth
    pred_mask(g)
    g.outline('k')

    # ---- details over the outlined figure ----
    pred_dreads(g)
    pred_mask(g)                                                # mask over dreads
    # musculature: pec shadow + ab grid
    g.tube([(38, 28), (50, 28)], 0.6, 'K', only='S')
    for yy in (32, 36, 40):
        g.tube([(40, yy), (50, yy)], 0.5, 'K', only='S')
    g.tube([(45, 30), (45, 44)], 0.5, 'K', only='S')
    # mottled hide: dark speckle clusters
    for mx, my in [(33, 22), (53, 22), (36, 26), (52, 32), (34, 32),
                   (50, 49), (40, 48), (55, 52), (30, 52), (58, 58), (26, 56)]:
        g.set(mx, my, 'D'); g.set(mx + 1, my, 'D'); g.set(mx, my + 1, 'D')
    for mx, my in [(36, 22), (50, 24), (44, 26), (54, 56), (28, 58)]:
        g.set(mx, my, 'D')
    # fishnet diamonds on the legs
    for y in range(46, 64):
        for x in range(14, 70):
            if g.get(x, y) in 'SK' and ((x + y) % 4 == 0 or (x - y) % 4 == 0):
                g.set(x, y, 'N')
    # belt buckle + skull trophy
    g.set(43, 48, 'G'); g.set(44, 48, 'G')
    g.rect(38, 51, 40, 53, 'B'); g.set(39, 53, 'k')
    # necklace beads
    for x in range(38, 52, 3):
        g.set(x, 21, 'B')
    # gold trim on the caster
    g.tube([(22, 9), (30, 9)], 0.5, 'G', only='Aa')
    # wrist blades drawn last so nothing covers them
    for p0, p1 in blades:
        g.tube([p0, p1], 0.9, 'B', smooth_n=0)
        g.tube([(p0[0], p0[1] + 1), (p1[0], p1[1] + 1)], 0.4, 'k', smooth_n=0)
    return g

def pred_dead():
    g = G(P_W, 24)
    fl = 22
    # sprawled on his back, head left
    g.poly([(6, fl - 12), (18, fl - 14), (22, fl - 8), (18, fl - 3), (8, fl - 4)], 'M')
    g.rect(10, fl - 8, 20, fl - 4, 'm', only='M')
    g.rect(20, fl - 11, 48, fl - 3, 'S')
    g.tube([(50, fl - 8), (60, fl - 5)], 3.5, 'K')              # legs out
    g.tube([(34, fl - 11), (30, fl - 18), (36, fl - 21)], [(0, 3.5), (1, 2.2)], 'S')
    g.tube([(44, fl - 11), (43, fl - 17), (50, fl - 19)], [(0, 3), (1, 2)], 'K')
    g.rect(62, fl - 16, 74, fl - 12, 'A')                       # caster knocked off
    g.rect(72, fl - 17, 75, fl - 11, 'a')
    g.outline('k')
    # dreads splayed on the ground
    for i, ex in enumerate([2, 4, 8]):
        g.tube([(8, fl - 12 + i), (ex, fl - 2 - i * 3)], 1.2, 'H')
    g.rect(24, fl - 10, 46, fl - 9, 'K', only='S')
    for y in range(fl - 8, fl - 3):
        for x in range(22, 58):
            if g.get(x, y) in 'SK' and ((x + y) % 4 == 0 or (x - y) % 4 == 0):
                g.set(x, y, 'N')
    g.rect(30, fl - 6, 40, fl - 4, 'a')                         # belt
    g.set(20, fl - 12, 'E')
    return g


# ====================== preview + emit ======================

FRAMES = [
    ('AlienWalkA', alien('walkA'), ALIEN_PAL),
    ('AlienWalkB', alien('walkB'), ALIEN_PAL),
    ('AlienAttack', alien('attack'), ALIEN_PAL),
    ('AlienDead', alien_dead(), ALIEN_PAL),
    ('PredWalkA', pred('walkA'), PRED_PAL),
    ('PredWalkB', pred('walkB'), PRED_PAL),
    ('PredAttack', pred('attack'), PRED_PAL),
    ('PredFire', pred('fire'), PRED_PAL),
    ('PredDead', pred_dead(), PRED_PAL),
]

def preview():
    scale, pad = 4, 12
    imgs = []
    for name, g, pal in FRAMES:
        img = Image.new('RGB', (g.w * scale, g.h * scale), (40, 40, 48))
        px = img.load()
        for y in range(g.h):
            for x in range(g.w):
                c = pal.get(g.g[y][x])
                if not c:
                    continue
                for dy in range(scale):
                    for dx in range(scale):
                        px[x * scale + dx, y * scale + dy] = c
        imgs.append(img)
    W = sum(i.width for i in imgs) + pad * (len(imgs) + 1)
    H = max(i.height for i in imgs) + pad * 2
    sheet = Image.new('RGB', (W, H), (40, 40, 48))
    x = pad
    for i in imgs:
        sheet.paste(i, (x, H - pad - i.height))
        x += i.width + pad
    sheet.save('/tmp/sprites_big.png')
    print('preview -> /tmp/sprites_big.png', sheet.size)

def emit():
    with open('/tmp/sprites_cs.txt', 'w') as f:
        for name, g, _ in FRAMES:
            f.write(f'    private static readonly string[] {name} =\n    {{\n')
            for r in g.rows():
                f.write(f'        "{r}",\n')
            f.write('    };\n\n')
    print('C# arrays -> /tmp/sprites_cs.txt')

preview()
emit()
