"""Polish sounds (issue #157), synthesized here (ours). Same rules as build_sfx.py: soft, warm, not shrill.
Usage: venv/bin/python build_sfx_polish.py <output dir (Assets/_Project/Audio/Sfx)>
"""
import os, subprocess, sys, tempfile
import numpy as np
from scipy.io import wavfile
from scipy import signal

SR = 44100
rng = np.random.default_rng(157)
OUT = sys.argv[1]


def t(dur):
    return np.arange(int(dur * SR)) / SR


def lp(x, f, order=2):
    b, a = signal.butter(order, f / (SR / 2), "low")
    return signal.lfilter(b, a, x)


def place(dst, src, at):
    i = int(at * SR)
    n = min(len(src), len(dst) - i)
    dst[i:i + n] += src[:n]


def mallet(f, dur=0.4, bright=0.25):
    tt = t(dur)
    y = np.sin(2 * np.pi * f * tt) * np.exp(-tt * 13)
    y += 0.15 * np.sin(2 * np.pi * 2 * f * tt) * np.exp(-tt * 22)
    y += bright * 0.5 * np.sin(2 * np.pi * 3.93 * f * tt) * np.exp(-tt * 45)
    y *= np.minimum(1, tt / 0.004)
    return lp(y, 3200)


def soft_bell(f, dur, decay=2.0):
    tt = t(dur)
    y = np.zeros_like(tt)
    for ratio, amp, d in ((1, 1, 1), (2.0, 0.3, 1.6), (3.0, 0.12, 2.4)):
        y += amp * np.sin(2 * np.pi * f * ratio * tt) * np.exp(-tt * decay * d)
    return y * np.minimum(1, tt / 0.01)


def normalize(x, db=-12):
    w = int(0.05 * SR)
    e = np.sqrt(np.convolve(x ** 2, np.ones(w) / w, mode="same")).max()
    x = x * (10 ** (db / 20) / e)
    peak = np.abs(x).max()
    return x * (10 ** (-1 / 20) / peak) if peak > 10 ** (-1 / 20) else x


def save(folder, name, x):
    x = normalize(np.asarray(x, dtype=np.float64))
    path = os.path.join(OUT, folder, name + ".ogg")
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tmp:
        wavfile.write(tmp.name, SR, (x * 32767).astype(np.int16))
        subprocess.run(["oggenc", "-Q", "-q", "5", "-o", path, tmp.name], check=True)
        os.unlink(tmp.name)
    print(path)


def crate_refused():
    """Two low, dull wooden knocks, the second lower: "nuh-uh"."""
    out = np.zeros(int(0.45 * SR))
    place(out, mallet(220, 0.25, 0.05), 0.0)
    place(out, mallet(175, 0.3, 0.05) * 0.9, 0.12)
    return lp(out, 1800)


def three_stars():
    """Warm little fanfare: quick C-E-G-C arpeggio, then a held C major chord of soft bells + a few high glints."""
    out = np.zeros(int(2.2 * SR))
    for k, f in enumerate((523, 659, 784, 1047)):
        place(out, mallet(f, 0.5, 0.2) * (0.8 + 0.05 * k), 0.09 * k)
    chord = sum(soft_bell(f, 1.8, 1.6) for f in (523, 659, 784)) * 0.35
    place(out, chord, 0.36)
    for _ in range(7):
        f = rng.choice((1568, 2093, 1319))
        place(out, soft_bell(f, 0.5, 6) * rng.uniform(0.05, 0.1), rng.uniform(0.4, 1.2))
    return lp(out, 4500)


save("Counters", "Crate_Refused_01", crate_refused())
save("Orders", "Results_ThreeStars_01", three_stars())
