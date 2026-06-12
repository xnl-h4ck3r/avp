"""Rebuild assets/*.png from the Capcom AvP arcade sprite sheets.

The sheets (downloaded manually, e.g. to /tmp) are not committed to the
repo; this script records which frames were chosen and how they were
processed so the assets can be regenerated. Sprites are for personal use.

Sheet sources (The Spriters Resource, game: Arcade / Alien vs. Predator):
  alien_sheet.png  - asset 25157 "Alien Warrior"  (green background)
  pred_sheet.png   - asset 52834 "Predator Warrior" (blue background)

Output: RGBA PNGs at SCALE px per arcade pixel, facing RIGHT (both sheets
already face right). Numbered frames form animation cycles. Each crop is
reduced to its main connected blob (3px tolerance) so tails of neighboring
frames on the sheet don't bleed in. C# Sprites.MapScale must equal SCALE.
"""
import os
import numpy as np
from PIL import Image
from scipy import ndimage

ALIEN_SHEET = '/tmp/alien_sheet.png'
PRED_SHEET = '/tmp/pred_sheet.png'
ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets')
SCALE = 2

ALIEN_WALK = [  # 8-frame crawl cycle, sheet row 1
    (2, 4, 135, 76), (142, 5, 279, 76), (292, 5, 436, 78), (446, 4, 582, 76),
    (590, 3, 721, 75), (729, 5, 866, 78), (871, 4, 1015, 79), (1002, 5, 1141, 79),
]
ALIEN_ATTACK = [  # tail whip: coil -> tail raised -> lunging strike, tail
    # arcing overhead toward the enemy (all frames face right throughout)
    (1, 299, 112, 392), (119, 293, 216, 392), (410, 605, 539, 694),
]
PRED_WALK = [  # 8-frame walk cycle with spear
    (21, 234, 119, 330), (126, 233, 222, 330), (231, 233, 348, 331),
    (353, 232, 470, 331), (474, 233, 602, 331), (608, 233, 736, 330),
    (744, 234, 872, 330), (876, 233, 1004, 330),
]
PRED_ATTACK = [  # wrist-blade lunge: guard -> wind-up -> full thrust
    (12, 1838, 91, 1929), (293, 1838, 380, 1929), (389, 1841, 522, 1929),
]
PRED_FIRE = [  # overhead throw: wind-up -> release
    (1315, 500, 1413, 647), (1443, 500, 1542, 645),
]

# regions (crop-local px polygons) wiped from a frame after cutting:
# PredFire1 donates the torso for the corpse-drag pose: both the spear and
# the whole raised arm are removed; a new arm trailing down-behind is drawn
# onto the composite instead (see build_drag_frames).
ERASE = {
    'PredFire1': [
        [(60, 0), (98, 0), (98, 42), (68, 48), (60, 40)],   # spear shaft
        [(57, 28), (86, 28), (86, 82), (70, 82), (64, 66), (55, 48)], # raised arm+fist
    ],
}

PICKS = {}
for i, b in enumerate(ALIEN_WALK):
    PICKS[f'AlienWalk{i + 1}'] = (ALIEN_SHEET, b)
for i, b in enumerate(ALIEN_ATTACK):
    PICKS[f'AlienAttack{i + 1}'] = (ALIEN_SHEET, b)
PICKS['AlienDead'] = (ALIEN_SHEET, (1152, 432, 1298, 490))
for i, b in enumerate(PRED_WALK):
    PICKS[f'PredWalk{i + 1}'] = (PRED_SHEET, b)
for i, b in enumerate(PRED_ATTACK):
    PICKS[f'PredAttack{i + 1}'] = (PRED_SHEET, b)
for i, b in enumerate(PRED_FIRE):
    PICKS[f'PredFire{i + 1}'] = (PRED_SHEET, b)
PICKS['PredDead'] = (PRED_SHEET, (1114, 1543, 1254, 1584))


def main_blob(alpha):
    """Keep the largest connected pixel group (3px bridging, so a spear a
    couple of pixels from the hand stays attached); drop stray slivers
    bleeding in from neighboring sheet frames."""
    lab, n = ndimage.label(ndimage.binary_dilation(alpha > 0, iterations=3))
    if n <= 1:
        return alpha
    sizes = ndimage.sum_labels(alpha > 0, lab, index=range(1, n + 1))
    keep = lab == (1 + int(np.argmax(sizes)))
    return np.where(keep, alpha, 0)


# --- drag-walk frames -------------------------------------------------
# Winners drag the corpse while walking: clean walk frames plus a painted
# arm trailing down-behind to the gripped corpse. Arm joints are given as
# (x, height-above-floor) so frames of slightly different heights align.
# Each arm segment has its own style so it reads as a limb, not a stick:
# the predator gets a skin upper arm, metal gauntlet forearm and skin claw.
PRED_SKIN = ((196, 158, 104), (140, 106, 66), (52, 40, 26))
PRED_METAL = ((148, 154, 164), (84, 90, 100), (30, 33, 40))
ALIEN_CHITIN = ((36, 44, 55), (24, 30, 38), (13, 16, 21))

PRED_ARM = dict(
    joints=[(53, 72), (43, 54), (33, 35)], radii=[4.2, 3.0, 2.2],
    styles=[PRED_SKIN, PRED_METAL], hand=PRED_SKIN)
ALIEN_ARM = dict(
    joints=[(80, 44), (68, 32), (58, 22)], radii=[3.0, 2.3, 1.8],
    styles=[ALIEN_CHITIN, ALIEN_CHITIN], hand=ALIEN_CHITIN)

DRAG = {
    'PredDrag1': ('PredWalk5', PRED_ARM),
    'PredDrag2': ('PredWalk6', PRED_ARM),
    'PredDrag3': ('PredWalk7', PRED_ARM),
    'PredDrag4': ('PredWalk8', PRED_ARM),
    'AlienDrag1': ('AlienWalk1', ALIEN_ARM),
    'AlienDrag2': ('AlienWalk5', ALIEN_ARM),
}
# grip anchors (x, height-above-floor) -> Sprites:
#   PredGripHand = (33, 35)   AlienGripHand = (58, 22)


def draw_arm(canvas, arm):
    h_frame = canvas.shape[0] // 1
    joints, radii = arm['joints'], arm['radii']
    pts = [(x, canvas.shape[0] - 1 - yfloor) for x, yfloor in joints]

    def disc(cx, cy, r, color):
        h, w = canvas.shape[:2]
        for y in range(int(cy - r), int(cy + r) + 1):
            for x in range(int(cx - r), int(cx + r) + 1):
                if 0 <= x < w and 0 <= y < h and (x - cx) ** 2 + (y - cy) ** 2 <= r * r:
                    canvas[y, x] = (*color, 255)

    def stroke(p0, p1, r0, r1, color, grow=0.0):
        steps = int(max(abs(p1[0] - p0[0]), abs(p1[1] - p0[1])) * 2) + 1
        for i in range(steps + 1):
            t = i / steps
            disc(p0[0] + (p1[0] - p0[0]) * t, p0[1] + (p1[1] - p0[1]) * t,
                 r0 + (r1 - r0) * t + grow, color)

    # outline pass, then per-segment fill + shade
    for seg in range(2):
        line = arm['styles'][seg][2]
        stroke(pts[seg], pts[seg + 1], radii[seg], radii[seg + 1], line, grow=0.9)
    for seg in range(2):
        fill, shade, _ = arm['styles'][seg]
        stroke(pts[seg], pts[seg + 1], radii[seg], radii[seg + 1], fill)
        p0 = (pts[seg][0] + 1, pts[seg][1] + 2)
        p1 = (pts[seg + 1][0] + 1, pts[seg + 1][1] + 2)
        stroke(p0, p1, radii[seg] * 0.45, radii[seg + 1] * 0.45, shade)
    # clawed hand at the tip, reaching to the corpse
    hf, hs, hl = arm['hand']
    hx, hy = pts[2]
    disc(hx, hy, radii[2] + 1.6, hl)
    disc(hx, hy, radii[2] + 0.7, hf)
    disc(hx - 2, hy + 2, 1.2, hl)
    disc(hx - 1, hy + 3, 0.9, hf)


def build_drag_frames(rgba):
    """rgba: dict name -> (H,W,4) uint8 arrays of already-processed frames."""
    for out, (walk_name, arm) in DRAG.items():
        canvas = rgba[walk_name].copy()
        if arm is PRED_ARM:
            # wipe the spear's rear half — it pokes out behind him and reads
            # as a stray stick. No painted arm: every attempt reads as a
            # detached stick; the corpse is overlapped under his trailing
            # leg at runtime instead.
            canvas[36:55, 0:47] = 0
        # the alien keeps its clean crawl frames: on its low silhouette a
        # painted arm reads as a stick, and the corpse right behind carries
        # the drag on its own
        img = Image.fromarray(canvas, 'RGBA')
        img = img.resize((img.width * SCALE, img.height * SCALE), Image.NEAREST)
        img.save(os.path.join(ASSETS, out + '.png'))
        print(out, img.size)


def _paste(canvas, src, x, y):
    h, w = src.shape[:2]
    x0, y0 = max(0, x), max(0, y)
    x1 = min(canvas.shape[1], x + w)
    y1 = min(canvas.shape[0], y + h)
    if x1 <= x0 or y1 <= y0:
        return
    sub = src[y0 - y:y1 - y, x0 - x:x1 - x]
    m = sub[:, :, 3] > 0
    canvas[y0:y1, x0:x1][m] = sub[m]


def main():
    os.makedirs(ASSETS, exist_ok=True)
    sheets = {}
    rgba = {}
    for name, (path, (x0, y0, x1, y1)) in PICKS.items():
        if path not in sheets:
            a = np.asarray(Image.open(path).convert('RGB')).astype(int)
            sheets[path] = (a, a[0, 0])
        a, bg = sheets[path]
        crop = a[y0:y1, x0:x1]
        alpha = (np.abs(crop - bg).sum(axis=2) > 40).astype(np.uint8) * 255
        alpha = main_blob(alpha)
        for poly in ERASE.get(name, []):
            from PIL import ImageDraw
            m = Image.new('L', (alpha.shape[1], alpha.shape[0]), 0)
            ImageDraw.Draw(m).polygon(poly, fill=255)
            alpha[np.asarray(m) > 0] = 0
        frame = np.dstack([crop.astype(np.uint8), alpha.astype(np.uint8)])
        rgba[name] = frame
        img = Image.fromarray(frame, 'RGBA')
        img = img.resize((img.width * SCALE, img.height * SCALE), Image.NEAREST)
        img.save(os.path.join(ASSETS, name + '.png'))
        print(name, img.size)
    build_drag_frames(rgba)


if __name__ == '__main__':
    main()
