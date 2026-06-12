"""Build the logo assets from the AVP film logo (personal use).

Input: /tmp/avp_logo.jpg (1920x1080, silver mark on black,
       https://logodix.com/logo/782580.jpg)
Output:
  assets/Logo.png  - tight RGBA crop, black -> transparent (title card)
  assets/avp.ico   - multi-size icon of the AVP mark (tray + exe icon)
"""
import os
import numpy as np
from PIL import Image
from scipy import ndimage

SRC = '/tmp/avp_logo.jpg'
ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets')


def main():
    im = Image.open(SRC).convert('RGB')
    a = np.asarray(im).astype(float)
    # smooth before masking: the source is a JPEG, and its 8x8 block noise
    # around the mark otherwise becomes a grid of semi-transparent specks
    lum = ndimage.gaussian_filter(a.sum(axis=2) / 3, 1.2)

    # alpha from smoothed luminance, with a higher floor than the noise
    alpha = np.clip((lum - 26) * 5.0, 0, 255)

    # despeckle: JPEG noise forms small, dim components; real glyphs (even
    # the thin "I" and the "." after VS) are bright. Keep a component if it
    # is big, or small-but-bright.
    mask = alpha > 30
    lab, n = ndimage.label(mask)
    if n:
        idx = range(1, n + 1)
        sizes = np.asarray(ndimage.sum_labels(mask, lab, index=idx))
        brightest = np.asarray(ndimage.maximum(alpha, lab, index=idx))
        keep = np.zeros(n + 1, bool)
        keep[1:] = (sizes > 400) | ((sizes > 12) & (brightest > 200))
        alpha = np.where(keep[lab], alpha, 0)

    # tight bounding box of what survived
    ys, xs = np.where(alpha > 0)
    pad = 12
    y0, x0 = max(0, ys.min() - pad), max(0, xs.min() - pad)
    y1 = min(a.shape[0], ys.max() + 1 + pad)
    x1 = min(a.shape[1], xs.max() + 1 + pad)

    rgba = np.dstack([a[y0:y1, x0:x1].astype(np.uint8),
                      alpha[y0:y1, x0:x1].astype(np.uint8)])
    logo = Image.fromarray(rgba, 'RGBA')
    logo.save(os.path.join(ASSETS, 'Logo.png'))
    print('Logo.png', logo.size)

    # icons use only the big AVP letters — the subtitle would shrink them.
    # Split at the widest run of fully transparent rows inside the crop.
    la = np.asarray(logo)[:, :, 3]
    empty = (la.sum(axis=1) == 0).astype(int)
    runs, best, cur = [], (0, 0), None
    for y, e in enumerate(empty):
        if e and cur is None:
            cur = y
        if not e and cur is not None:
            if y - cur > best[1] - best[0]:
                best = (cur, y)
            cur = None
    markBottom = best[0] if best[1] > best[0] else logo.height
    mark = logo.crop((0, 0, logo.width, markBottom))
    bbox = mark.getbbox()
    if bbox:
        mark = mark.crop(bbox)
    print('icon mark', mark.size)

    # the mark is ~4:1 wide; a square fit leaves the letters a thin strip.
    # A 1.5x vertical stretch keeps them readable and much bigger at 16px.
    mark = mark.resize((mark.width, int(mark.height * 1.5)), Image.LANCZOS)
    side = max(mark.size)
    sq = Image.new('RGBA', (side, side), (0, 0, 0, 0))
    sq.paste(mark, ((side - mark.width) // 2, (side - mark.height) // 2), mark)

    sq.resize((512, 512), Image.LANCZOS).save(
        os.path.join(ASSETS, 'AVP.icns'),
        sizes=[(16, 16), (32, 32), (64, 64), (128, 128), (256, 256), (512, 512)])
    print('AVP.icns')

    ico_path = os.path.join(ASSETS, 'avp.ico')
    sq.save(ico_path, sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64)])
    print('avp.ico', os.path.getsize(ico_path), 'bytes')


main()
