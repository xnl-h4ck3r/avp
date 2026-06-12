"""Synthesize the fight sound effects -> assets/sfx/*.wav.

All sounds are generated from scratch (layered oscillators, filtered noise,
saturation, formant filters, echo) so they are free of any rights issues.
44100 Hz, 16-bit mono.
"""
import os
import wave
import numpy as np
from scipy import signal

SR = 44100
ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets', 'sfx')
rng = np.random.default_rng(11)


# ---------------- building blocks ----------------

def t_axis(dur):
    n = int(dur * SR)
    return n, np.arange(n) / SR


def env(n, attack=0.004, decay=5.0, curve=1.0):
    t = np.linspace(0, 1, n)
    a = np.clip(t / max(attack, 1e-9), 0, 1) ** 0.7
    return a * np.exp(-(t ** curve) * decay)


def pitch_sweep(f0, f1, n, shape=1.0):
    """Sine with exponential-ish pitch drop f0 -> f1."""
    u = np.linspace(0, 1, n) ** shape
    f = f0 * (f1 / f0) ** u
    return np.sin(2 * np.pi * np.cumsum(f) / SR), f


def saw_stack(f_contour, detunes):
    ph0 = rng.uniform(0, 1, len(detunes))
    out = np.zeros_like(f_contour)
    for d, p0 in zip(detunes, ph0):
        ph = np.cumsum(f_contour * d) / SR + p0
        out += 2 * (ph % 1) - 1
    return out / len(detunes)


def bp(x, lo, hi, order=2):
    sos = signal.butter(order, [lo, hi], 'bandpass', fs=SR, output='sos')
    return signal.sosfilt(sos, x)


def lp(x, fc, order=2):
    sos = signal.butter(order, fc, 'lowpass', fs=SR, output='sos')
    return signal.sosfilt(sos, x)


def hp(x, fc, order=2):
    sos = signal.butter(order, fc, 'highpass', fs=SR, output='sos')
    return signal.sosfilt(sos, x)


def sweep_bp(x, f_hi, f_lo, q=8.0):
    """Resonant bandpass whose center falls f_hi -> f_lo over the sound."""
    n = len(x)
    out = np.zeros(n)
    chunks = 24
    edges = np.linspace(0, n, chunks + 1).astype(int)
    centers = f_hi * (f_lo / f_hi) ** np.linspace(0, 1, chunks)
    zi = None
    for (a, b), fc in zip(zip(edges, edges[1:]), centers):
        sos = signal.butter(2, [fc / np.sqrt(1 + 1 / q), fc * np.sqrt(1 + 1 / q)],
                            'bandpass', fs=SR, output='sos')
        if zi is None:
            zi = signal.sosfilt_zi(sos) * x[a]
        seg, zi = signal.sosfilt(sos, x[a:b], zi=zi)
        out[a:b] = seg
    return out


def sat(x, drive=2.5):
    return np.tanh(x * drive)


def echo(x, taps=((0.055, 0.35), (0.118, 0.18), (0.21, 0.09))):
    n = len(x)
    extra = int(max(d for d, _ in taps) * SR) + 1
    out = np.concatenate([x, np.zeros(extra)])
    for d, g in taps:
        k = int(d * SR)
        out[k:k + n] += x * g
    return out


def norm(x, peak=0.88):
    return x / (np.abs(x).max() + 1e-9) * peak


def save(name, x):
    pcm = (norm(x) * 32767).astype(np.int16)
    with wave.open(os.path.join(ASSETS, name), 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())
    print(name, f'{len(x)/SR*1000:.0f}ms')


# ---------------- the sounds ----------------

def make_hit(name, sub0, sub1, smack_lo, smack_hi, dur=0.16):
    n, t = t_axis(dur)
    click = hp(rng.standard_normal(n) * env(n, decay=320), 2500)        # 3ms snap
    smack = bp(rng.standard_normal(n), smack_lo, smack_hi) * env(n, decay=46)
    thump, _ = pitch_sweep(sub0, sub1, n, shape=0.6)
    thump *= env(n, decay=15)
    mix = sat(1.1 * thump + 0.9 * smack + 0.6 * click, 3.0)
    save(name, echo(mix, taps=((0.04, 0.16), (0.09, 0.07))))


def make_bite():
    n, t = t_axis(0.42)
    # bone crunch: cluster of irregular clicks, each through its own filter
    crunch = np.zeros(n)
    pos = 0.004
    for _ in range(9):
        k = int(pos * SR)
        ln = int(0.012 * SR)
        if k + ln >= n:
            break
        burst = rng.standard_normal(ln) * env(ln, decay=26)
        fc = rng.uniform(700, 2600)
        crunch[k:k + ln] += bp(burst, fc * 0.7, fc * 1.4) * rng.uniform(0.6, 1.0)
        pos += rng.uniform(0.006, 0.03)
    # wet squelch: resonant noise sweep falling into the body
    squelch = sweep_bp(rng.standard_normal(n), 1500, 130, q=5) * env(n, attack=0.01, decay=6)
    # deep impact under it all
    thud, _ = pitch_sweep(110, 38, n, shape=0.5)
    thud *= env(n, decay=8)
    save('bite.wav', echo(sat(1.5 * crunch + 1.2 * squelch + 0.9 * thud, 2.2)))


def make_laser():
    # charge-up whine, then the blast
    n1, t1 = t_axis(0.26)
    f_chg = 300 * (1500 / 300) ** np.linspace(0, 1, n1)
    chg = np.sin(2 * np.pi * np.cumsum(f_chg * (1 + 0.04 * np.sin(2 * np.pi * 27 * t1))) / SR)
    chg *= np.linspace(0.08, 0.5, n1)

    n2, t2 = t_axis(0.5)
    f_zap = 2200 * (140 / 2200) ** (np.linspace(0, 1, n2) ** 0.65)
    body = saw_stack(f_zap, [1.0, 1.011, 0.989, 0.5])
    ring = body * np.sin(2 * np.pi * 95 * t2)                  # ring-mod grit
    sizzle = hp(rng.standard_normal(n2), 3800) * env(n2, decay=5) * 0.5
    zap = (0.9 * body + 0.5 * ring) * env(n2, attack=0.002, decay=4.2) + sizzle
    save('laser.wav', echo(sat(np.concatenate([chg, zap]), 2.4),
                           taps=((0.07, 0.3), (0.15, 0.16), (0.26, 0.08))))


def make_explode():
    n, t = t_axis(1.25)
    crack = hp(rng.standard_normal(n) * env(n, decay=180), 1500)        # initial snap
    sub, _ = pitch_sweep(75, 26, n, shape=0.45)
    sub = sat(sub * env(n, attack=0.002, decay=3.2), 3.5)               # overdriven boom
    body = sweep_bp(rng.standard_normal(n), 3200, 120, q=2.5) * env(n, decay=3.4)
    # debris crackle: sparse gated noise in the tail
    gate = (rng.random(n) < 0.0015).astype(float)
    gate = lp(gate, 30) * 60
    crackle = bp(rng.standard_normal(n), 1200, 4200) * gate * env(n, attack=0.05, decay=2.2)
    rumble = lp(rng.standard_normal(n), 140) * env(n, attack=0.02, decay=2.0)
    mix = 1.3 * sub + 0.9 * body + 0.8 * crack + 0.5 * crackle + 1.1 * rumble
    save('explode.wav', echo(sat(mix, 1.8), taps=((0.09, 0.3), (0.2, 0.18), (0.37, 0.09))))


def make_roar():
    n, t = t_axis(1.15)
    # pitch contour: rise into the bellow, sag at the end
    u = np.linspace(0, 1, n)
    f0 = 62 + 46 * np.sin(np.clip(u * 1.25, 0, 1) * np.pi) ** 0.8
    src = saw_stack(f0, [1.0, 1.007, 0.994, 2.002])
    # throat growl: irregular fast amplitude modulation
    growl = 1 + 0.45 * np.sin(2 * np.pi * 43 * t + 3 * np.sin(2 * np.pi * 7 * t))
    src *= growl
    # formant body: parallel resonances like a huge vocal tract
    voice = (1.0 * bp(src, 220, 460) + 0.75 * bp(src, 650, 1150)
             + 0.4 * bp(src, 1600, 2400) + 0.55 * lp(src, 160))
    # breath/hiss layer
    breath = bp(rng.standard_normal(n), 1800, 5200) * 0.16 * growl
    e = env(n, attack=0.07, decay=2.0, curve=1.3)
    save('roar.wav', echo(sat((voice + breath) * e, 2.6),
                          taps=((0.08, 0.28), (0.17, 0.14), (0.3, 0.07))))


def main():
    os.makedirs(ASSETS, exist_ok=True)
    make_hit('hit1.wav', 150, 42, 700, 2200)          # heavy body blow
    make_hit('hit2.wav', 210, 65, 1200, 3400, 0.13)   # sharper crack
    make_bite()
    make_laser()
    make_explode()
    make_roar()


main()
