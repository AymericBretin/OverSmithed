"""Builds every sound effect of OverSmithed (FLOW-11) into Assets/_Project/Audio/Sfx.
Kenney CC0 packs (picked files, trimmed, normalized) + sounds synthesized here (noise / sine based, ours).
Usage: venv/bin/python build_sfx.py <kenney extract dir> <output dir>
"""
import os, subprocess, sys, glob, tempfile
import numpy as np
from scipy.io import wavfile
from scipy import signal

SR = 44100
rng = np.random.default_rng(7)
KEN, OUT = sys.argv[1], sys.argv[2]
SOURCES = {}  # output file -> source text (a later version of a sound replaces the first one)


# ---------------------------------------------------------------- helpers
def load(name):
    hits = glob.glob(os.path.join(KEN, "**", name), recursive=True)
    assert hits, name
    raw = subprocess.run(["ffmpeg", "-v", "quiet", "-i", hits[0], "-ac", "1", "-ar", str(SR), "-f", "f32le", "-"],
                         capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype=np.float32).astype(np.float64)


def trim(x, db=-50, tail_fade=0.02):
    a = np.abs(x)
    thr = a.max() * 10 ** (db / 20)
    idx = np.where(a > thr)[0]
    x = x[max(0, idx[0] - 32): idx[-1] + 1].copy()
    n = min(len(x), int(tail_fade * SR))
    x[-n:] *= np.linspace(1, 0, n)
    n = min(len(x), 32)
    x[:n] *= np.linspace(0, 1, n)
    return x


def t(dur):
    return np.arange(int(dur * SR)) / SR


def noise(dur):
    return rng.standard_normal(int(dur * SR))


def bp(x, lo, hi, order=2):
    sos = signal.butter(order, [lo, hi], btype="band", fs=SR, output="sos")
    return signal.sosfilt(sos, x)


def lp(x, f, order=2):
    return signal.sosfilt(signal.butter(order, f, btype="low", fs=SR, output="sos"), x)


def hp(x, f, order=2):
    return signal.sosfilt(signal.butter(order, f, btype="high", fs=SR, output="sos"), x)


def svf_sweep(x, f_curve, q=1.2):
    """Band-pass with a moving centre (state variable filter), f_curve = Hz per sample."""
    y = np.zeros_like(x)
    low = band = 0.0
    damp = 1.0 / q
    fc = 2 * np.sin(np.pi * np.clip(f_curve, 20, SR / 6) / SR)
    for i in range(len(x)):
        f = fc[i]
        low += f * band
        high = x[i] - low - damp * band
        band += f * high
        y[i] = band
    return y


def env_ad(n, attack, decay_curve=3.0):
    a = int(attack * SR)
    e = np.ones(n)
    if a > 0:
        e[:a] = np.linspace(0, 1, a)
    d = n - a
    e[a:] = np.exp(-decay_curve * np.linspace(0, 1, d))
    return e


def bell(f0, dur, partials=((1, 1.0, 1.0), (2.0, 0.5, 1.6), (2.76, 0.35, 2.2), (5.4, 0.18, 3.5), (8.93, 0.08, 5.0)),
         decay=2.5):
    tt = t(dur)
    y = np.zeros_like(tt)
    for ratio, amp, dk in partials:
        y += amp * np.sin(2 * np.pi * f0 * ratio * tt + rng.uniform(0, 6)) * np.exp(-decay * dk * tt / dur * 3)
    y *= np.minimum(1, tt / 0.002)
    return y


def mix(*parts):
    n = max(len(p) for p in parts)
    out = np.zeros(n)
    for p in parts:
        out[:len(p)] += p
    return out


def place(dst, src, at):
    i = int(at * SR)
    end = min(len(dst), i + len(src))
    dst[i:end] += src[: end - i]
    return dst


def resample_pitch(x, ratio):
    n = int(len(x) / ratio)
    return np.interp(np.linspace(0, len(x) - 1, n), np.arange(len(x)), x)


def make_loop(x, fade):
    """x is (loop + fade) long: the tail is cross-faded into the head, so the loop has no seam."""
    f = int(fade * SR)
    body = x[:-f].copy()
    w = np.sin(np.linspace(0, np.pi / 2, f))
    body[:f] = body[:f] * w + x[-f:] * np.cos(np.linspace(0, np.pi / 2, f))
    return body


def normalize(x, loop=False, sparse=False):
    if sparse:
        # A loop made of separate events (no continuous bed): its loudest 50 ms at -20 dBFS.
        w = int(0.05 * SR)
        e = np.sqrt(np.convolve(x ** 2, np.ones(w) / w, mode="same")).max()
        x = x * (10 ** (-20 / 20) / e)
    elif loop:
        rms = np.sqrt((x ** 2).mean())
        x = x * (10 ** (-22 / 20) / rms)
    else:
        w = int(0.05 * SR)
        e = np.sqrt(np.convolve(x ** 2, np.ones(w) / w, mode="same")).max()
        x = x * (10 ** (-12 / 20) / e)
    peak = np.abs(x).max()
    if peak > 10 ** (-1 / 20):
        x = x * (10 ** (-1 / 20) / peak)
    return x


def save(folder, name, x, source, loop=False, sparse=False):
    x = normalize(np.asarray(x, dtype=np.float64), loop, sparse)
    d = os.path.join(OUT, folder)
    os.makedirs(d, exist_ok=True)
    path = os.path.join(d, name + ".ogg")
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tmp:
        wavfile.write(tmp.name, SR, (x * 32767).astype(np.int16))
        subprocess.run(["oggenc", "-Q", "-q", "5", "-o", path, tmp.name], check=True)
        os.unlink(tmp.name)
    SOURCES[f"{folder}/{name}.ogg"] = source


def kenney(folder, name, file, pack, gain_trim=True):
    x = load(file)
    save(folder, name, trim(x) if gain_trim else x, f"Kenney {pack} (CC0): {file}")


# ---------------------------------------------------------------- synth sounds
def whoosh(dur, f0, f1, q=1.5, attack=0.45):
    n = int(dur * SR)
    curve = np.geomspace(f0, f1, n)
    y = svf_sweep(noise(dur), curve, q)
    pos = np.linspace(0, 1, n)
    e = np.where(pos < attack, np.sin(pos / attack * np.pi / 2) ** 2, np.cos((pos - attack) / (1 - attack) * np.pi / 2) ** 2)
    return y * e


def crackles(dur, rate, lo=1500, size=(0.002, 0.012), low_pop=0.25):
    y = np.zeros(int(dur * SR))
    count = rng.poisson(rate * dur)
    for _ in range(count):
        at = rng.uniform(0, dur - 0.05)
        length = rng.uniform(*size)
        amp = min(1.0, rng.pareto(2.2) * 0.25 + 0.05)
        c = hp(noise(length + 0.01), lo) * np.exp(-np.linspace(0, 6, int((length + 0.01) * SR)))
        if rng.random() < low_pop:
            c = lp(noise(0.03), 600) * np.exp(-np.linspace(0, 5, int(0.03 * SR))) * 2
        place(y, c * amp, at)
    return y


def slow_mod(dur, rate, depth, seed_shift=0):
    n = int(dur * SR)
    k = max(4, int(dur * rate))
    pts = rng.uniform(1 - depth, 1, k + 1)
    return np.interp(np.linspace(0, k, n), np.arange(k + 1), pts)


def fire_bed(dur, roar=0.6, crackle_rate=14):
    bed = lp(noise(dur), 380) * slow_mod(dur, 3, 0.5) * 0.9
    body = bp(noise(dur), 250, 1100) * slow_mod(dur, 5, 0.6) * roar
    return bed + body + crackles(dur, crackle_rate) * 1.6


def saw_stroke(dur, teeth):
    tt = t(dur)
    rate = teeth * (1 + 0.15 * np.sin(np.pi * tt / dur))
    phase = np.cumsum(rate) / SR
    rasp = (np.mod(phase, 1) < 0.35).astype(float)
    y = bp(noise(dur), 1800, 5500) * (0.35 + rasp) + bp(noise(dur), 500, 1200) * 0.3
    e = np.sin(np.pi * np.clip(tt / dur, 0, 1)) ** 1.5
    return y * e


def snip():
    out = np.zeros(int(0.22 * SR))
    for k, at in enumerate((0.0, rng.uniform(0.05, 0.07))):
        f = rng.uniform(3800, 5200) * (1.08 if k else 1)
        ping = bell(f, 0.06, partials=((1, 1, 1), (1.53, 0.6, 1.4), (2.31, 0.4, 2)), decay=6) * 0.5
        click = hp(noise(0.012), 2500) * np.exp(-np.linspace(0, 7, int(0.012 * SR)))
        place(out, ping, at)
        place(out, click * 1.2, at)
    return out


def anvil(i):
    hit = trim(load(f"impactMetal_heavy_00{i}.ogg"))
    f0 = [1180, 1250, 1320, 1215][i % 4]
    ring = bell(f0, 0.55, partials=((1, 1, 1), (1.58, 0.7, 1.3), (2.36, 0.5, 1.8), (3.41, 0.3, 2.4), (4.7, 0.15, 3)),
                decay=2.2)
    out = np.zeros(int(0.6 * SR))
    place(out, hit, 0)
    place(out, ring * 0.45, 0.002)
    return out


def shop_bell():
    out = np.zeros(int(1.1 * SR))
    for at, f in ((0.0, 1568), (0.13, 1568 * 1.002)):
        place(out, bell(f, 0.9, decay=2.2), at)
    return out


def ding(f, dur=0.7):
    return bell(f, dur, partials=((1, 1, 1), (2.0, 0.35, 1.5), (3.0, 0.15, 2.2), (4.2, 0.08, 3)), decay=2.0)


def sparkle():
    out = np.zeros(int(0.8 * SR))
    for k, f in enumerate((1318, 1661, 1976, 2637)):
        place(out, ding(f, 0.45) * (0.8 - 0.1 * k), 0.055 * k)
    return out + hp(noise(0.8), 6000) * np.exp(-np.linspace(0, 6, int(0.8 * SR))) * 0.05


def wood_block(f=880):
    tt = t(0.12)
    y = np.sin(2 * np.pi * f * tt) * np.exp(-tt * 45) + 0.4 * np.sin(2 * np.pi * f * 2.6 * tt) * np.exp(-tt * 70)
    return y + hp(noise(0.12), 2000) * np.exp(-tt * 300) * 0.4


def gong(f0=196, dur=2.2):
    p = ((1, 1, 1), (1.47, 0.6, 1.2), (2.09, 0.5, 1.5), (2.56, 0.35, 1.9), (3.3, 0.25, 2.4), (4.15, 0.15, 3))
    y = bell(f0, dur, partials=p, decay=1.2)
    return y + lp(noise(dur), 900) * np.exp(-t(dur) * 18) * 0.3


def go_bell():
    out = np.zeros(int(1.4 * SR))
    place(out, ding(1046, 1.3), 0)
    place(out, ding(1568, 1.2) * 0.6, 0.0)
    place(out, gong(262, 1.3) * 0.5, 0)
    return out


def end_bell():
    out = np.zeros(int(2.0 * SR))
    for k in range(3):
        place(out, mix(ding(1175, 1.2), ding(1760, 1.0) * 0.4), 0.28 * k)
    return out


def fall_whistle():
    dur = 0.9
    tt = t(dur)
    f = 1700 * (260 / 1700) ** (tt / dur) * (1 + 0.012 * np.sin(2 * np.pi * 7 * tt))
    y = np.sin(2 * np.pi * np.cumsum(f) / SR)
    e = np.minimum(1, tt / 0.04) * np.minimum(1, (dur - tt) / 0.15)
    return y * e * 0.6 + whoosh(dur, 400, 200, 1) * 0.15


def poof(dur=0.45, f0=2500, f1=250):
    n = int(dur * SR)
    y = svf_sweep(noise(dur), np.geomspace(f0, f1, n), 0.8)
    return y * env_ad(n, 0.012, 4.5)


def pop_up():
    dur = 0.18
    tt = t(dur)
    f = 300 * (5 ** (tt / dur))
    y = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.sin(np.pi * tt / dur)
    return mix(y, poof(0.25, 1800, 400) * 0.4)


def steam(dur=1.3):
    n = int(dur * SR)
    y = hp(noise(dur), 2500) * 0.8 + bp(noise(dur), 700, 2000) * 0.35
    e = env_ad(n, 0.03, 2.6) * slow_mod(dur, 18, 0.35)
    return mix(y * e, poof(0.35, 1500, 200) * 0.6)


def fire_start():
    dur = 1.0
    y = whoosh(dur, 180, 900, 0.9, 0.3) * 1.4 + crackles(dur, 40) * 1.8
    return y + lp(noise(dur), 300) * env_ad(int(dur * SR), 0.15, 3)


def burnt():
    out = poof(0.6, 1200, 150)
    return out + crackles(0.6, 30) * np.linspace(1, 0, int(0.6 * SR)) * 1.5


def sad_horn():
    return trim(load("jingles_PIZZI09.ogg"))


def grind_loop(dur=6.0, fade=0.5):
    total = dur + fade
    n = int(total * SR)
    tt = t(total)
    wheel = 0.6 + 0.4 * np.sin(2 * np.pi * (8 / 1) * tt) ** 2      # one bump per wheel turn (8 Hz)
    stone = bp(noise(total), 1400, 4200) * wheel * slow_mod(total, 6, 0.35)
    screech = bp(noise(total), 5000, 9000) * slow_mod(total, 4, 0.8) * 0.35
    hum = np.sin(2 * np.pi * 95 * tt) * 0.12 + np.sin(2 * np.pi * 190 * tt) * 0.05
    rumble = lp(noise(total), 250) * 0.4
    grit = crackles(total, 25, lo=3000, size=(0.001, 0.004), low_pop=0) * 0.8
    return make_loop(stone + screech + hum + rumble + grit, fade)


def warning_loop(dur=4.0, fade=0.4):
    total = dur + fade
    tt = t(total)
    sizzle = hp(noise(total), 3000) * (0.55 + 0.45 * np.sin(2 * np.pi * 2.0 * tt) ** 2)
    pops = crackles(total, 22, lo=2500) * 1.3
    bubble = bp(noise(total), 300, 900) * slow_mod(total, 8, 0.7) * 0.4
    return make_loop(sizzle + pops + bubble, fade)


def river(total):
    y = bp(noise(total), 300, 2600) * slow_mod(total, 9, 0.5) * 0.5
    y += lp(noise(total), 300) * 0.5
    for _ in range(int(total * 35)):  # bubbles: tiny rising chirps
        d = rng.uniform(0.015, 0.05)
        tt = t(d)
        f0 = rng.uniform(500, 1600)
        f = f0 * (1 + 2.2 * tt / d)
        b = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-tt / d * 4)
        place(y, b * rng.uniform(0.05, 0.25), rng.uniform(0, total - 0.06))
    return y


def birds(total, count):
    y = np.zeros(int(total * SR))
    for _ in range(count):
        at = rng.uniform(0.3, total - 1.2)
        f0 = rng.uniform(2600, 4200)
        for k in range(rng.integers(2, 6)):
            d = rng.uniform(0.05, 0.11)
            tt = t(d)
            f = f0 * (1 + rng.uniform(0.2, 0.5) * np.sin(np.pi * tt / d)) * rng.uniform(0.95, 1.1)
            c = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.sin(np.pi * tt / d) ** 2
            place(y, c * rng.uniform(0.06, 0.12), at + k * rng.uniform(0.1, 0.16))
    return y


def wind(total):
    n = int(total * SR)
    center = 250 + 550 * slow_mod(total, 0.6, 0.9)
    y = svf_sweep(lp(noise(total), 2500), center, 2.5) * slow_mod(total, 0.5, 0.6)
    y += lp(noise(total), 200) * 0.4 * slow_mod(total, 0.4, 0.5)
    whistle = svf_sweep(noise(total), 1200 + 500 * slow_mod(total, 0.3, 0.9), 14) * 0.25 * slow_mod(total, 0.3, 0.95)
    return y + whistle


def lava(total):
    y = lp(noise(total), 110) * 1.6 * slow_mod(total, 1, 0.4)
    for _ in range(int(total * 2.2)):  # blorps
        d = rng.uniform(0.09, 0.2)
        tt = t(d)
        f = rng.uniform(70, 120) * (1 + 1.3 * tt / d)
        b = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.sin(np.pi * tt / d) * np.exp(-tt / d * 1.5)
        place(y, b * rng.uniform(0.25, 0.6), rng.uniform(0, total - 0.25))
    return y + crackles(total, 6, lo=1200) * 0.8


def village(total):
    room = lp(noise(total), 500) * 0.25 * slow_mod(total, 0.5, 0.4)
    hearth = fire_bed(total, roar=0.25, crackle_rate=6) * 0.45
    return room + hearth + birds(total, 2) * 0.6


# ---------------------------------------------------------------- the list
def build():
    S = "synthesized for OverSmithed (FLOW-11, noise / sine synthesis, ours)"
    # UI
    for i, f in enumerate(["rollover4.ogg", "rollover5.ogg"], 1):
        kenney("UI", f"UI_Move_{i:02}", f, "UI Audio")
    for i, f in enumerate(["select_005.ogg", "select_004.ogg"], 1):
        kenney("UI", f"UI_Click_{i:02}", f, "Interface Sounds")
    for i, f in enumerate(["back_002.ogg", "back_004.ogg"], 1):
        kenney("UI", f"UI_Back_{i:02}", f, "Interface Sounds")
    for i, f in enumerate(["error_005.ogg", "error_006.ogg"], 1):
        kenney("UI", f"UI_Error_{i:02}", f, "Interface Sounds")
    for i, f in enumerate(["bookFlip1.ogg", "bookFlip3.ogg"], 1):
        kenney("UI", f"UI_Open_{i:02}", f, "RPG Audio")
    for i in range(3):
        kenney("UI", f"UI_Shutter_{i + 1:02}", f"impactWood_heavy_00{i}.ogg", "Impact Sounds")
    kenney("UI", "UI_ShutterLift_01", "creak3.ogg", "RPG Audio")
    # Lobby / map
    kenney("Lobby", "Lobby_Join_01", "jingles_PIZZI08.ogg", "Music Jingles")
    kenney("Lobby", "Lobby_Leave_01", "jingles_PIZZI00.ogg", "Music Jingles")
    for i, f in enumerate(["cloth1.ogg", "cloth2.ogg", "cloth3.ogg"], 1):
        kenney("Lobby", f"Lobby_Skin_{i:02}", f, "RPG Audio")
    for i, f in enumerate(["glass_002.ogg", "glass_003.ogg"], 1):
        kenney("Map", f"Map_Node_{i:02}", f, "Interface Sounds")
    kenney("Map", "Map_Start_01", "jingles_PIZZI02.ogg", "Music Jingles")
    # Players
    for i, f in enumerate(["handleSmallLeather.ogg", "handleSmallLeather2.ogg"], 1):
        kenney("Players", f"Player_Pickup_{i:02}", f, "RPG Audio")
    for i in range(3):
        save("Players", f"Player_Throw_{i + 1:02}", whoosh(0.32, 500, 2600 + 300 * i, 1.6, 0.55), S)
    for i in range(2):
        save("Players", f"Player_Dash_{i + 1:02}", whoosh(0.28, 300, 1300 + 200 * i, 1.1, 0.35), S)
    save("Players", "Player_Fall_01", fall_whistle(), S)
    save("Players", "Player_Respawn_01", pop_up(), S)
    # Item impacts (place on a counter / land on the floor), by material
    mats = {
        "Metal": "impactMetal_light_00{}.ogg", "Wood": "impactWood_light_00{}.ogg",
        "Soft": "impactSoft_medium_00{}.ogg", "Stone": "impactGeneric_light_00{}.ogg",
        "Plate": "impactPlate_light_00{}.ogg", "Glass": "impactGlass_light_00{}.ogg",
    }
    for mat, pattern in mats.items():
        for i in range(3):
            kenney("Items", f"Item_{mat}_{i + 1:02}", pattern.format(i), "Impact Sounds")
    # Counters
    for i in range(3):
        kenney("Counters", f"Crate_Take_{i + 1:02}", f"impactPlank_medium_00{i}.ogg", "Impact Sounds")
        kenney("Counters", f"Trash_{i + 1:02}", f"impactTin_medium_00{i}.ogg", "Impact Sounds")
        kenney("Counters", f"TrayReturn_{i + 1:02}", f"impactPlate_heavy_00{i}.ogg", "Impact Sounds")
    save("Counters", "Tray_Complete_01", sparkle(), S)
    # Stations
    for i in range(4):
        save("Stations", f"Anvil_Strike_{i + 1:02}", anvil(i % 3 if i < 3 else 1),
             "Kenney Impact Sounds (CC0) impactMetal_heavy + synthesized ring (ours)")
    for i in range(3):
        save("Stations", f"Saw_Stroke_{i + 1:02}", saw_stroke(0.3 + 0.04 * i, 70 + 10 * i), S)
        save("Stations", f"Sew_Snip_{i + 1:02}", snip(), S)
    save("Stations", "Grindstone_Loop", grind_loop(), S, loop=True)
    save("Stations", "Furnace_Loop", make_loop(fire_bed(8.5, 0.5, 10), 0.5), S, loop=True)
    save("Stations", "Furnace_Warning_Loop", warning_loop(), S, loop=True)
    save("Stations", "Fire_Loop", make_loop(fire_bed(8.5, 1.3, 30), 0.5), S, loop=True)
    save("Stations", "Fire_Start_01", fire_start(), S)
    save("Stations", "Item_Burnt_01", burnt(), S)
    save("Stations", "Steam_Hiss_01", steam(), S)
    save("Stations", "Station_Done_01", mix(ding(2093, 0.6), ding(2637, 0.5) * 0.35), S)
    # Orders / shift
    save("Orders", "Order_New_01", shop_bell(), S)
    for i, f in enumerate(["handleCoins.ogg", "handleCoins2.ogg"], 1):
        kenney("Orders", f"Order_Delivered_{i:02}", f, "RPG Audio")
    save("Orders", "Order_Lost_01", sad_horn(), "Kenney Music Jingles (CC0): jingles_PIZZI09.ogg")
    save("Orders", "Shift_Count_01", wood_block(), S)
    save("Orders", "Shift_Go_01", go_bell(), S)
    kenney("Orders", "Shift_Tick_01", "tick_004.ogg", "Interface Sounds")
    save("Orders", "Shift_End_01", end_bell(), S)
    save("Orders", "Results_Star_01", mix(ding(1568, 0.8), sparkle() * 0.3), S)
    for i, f in enumerate(["chips-stack-1.ogg", "chips-stack-2.ogg", "chips-stack-5.ogg"], 1):
        kenney("Orders", f"Results_Coin_{i:02}", f, "Casino Audio")
    # Ambiences (seamless loops)
    save("Ambience", "Amb_Village", make_loop(village(20.8), 0.8), S, loop=True)
    save("Ambience", "Amb_Forest", make_loop(river(20.8) + birds(20.8, 7), 0.8), S, loop=True)
    save("Ambience", "Amb_Islands", make_loop(wind(20.8), 0.8), S, loop=True)
    save("Ambience", "Amb_Castle", make_loop(lava(20.8), 0.8), S, loop=True)

    build_v2()
    build_v3()

    with open(os.path.join(OUT, "SOURCES.md"), "w") as f:
        f.write("# Sound effect sources (FLOW-11)\n\n")
        f.write("Kenney packs: https://kenney.nl/assets (Interface Sounds, UI Audio, Impact Sounds, RPG Audio, "
                "Casino Audio, Music Jingles), license CC0 1.0.\n")
        f.write("Synthesized sounds: made for OverSmithed with a script (filtered noise, sines), free to use.\n\n")
        for path, src in sorted(SOURCES.items()):
            f.write(f"- `{path}`: {src}\n")


# ---------------------------------------------------------------- v2 (Aymeric's feedback, 2026-12-05)
# Menu sounds must be soft, warm and not high: a wooden mallet family. Louder, rounder furnace; quieter Village hearth;
# an alarm bell for the overheat warning. Made after the v1 list (its random numbers stay the same) and replaces files.
def mallet(f, dur=0.4, bright=0.25):
    tt = t(dur)
    y = np.sin(2 * np.pi * f * tt) * np.exp(-tt * 13)
    y += 0.15 * np.sin(2 * np.pi * 2 * f * tt) * np.exp(-tt * 22)
    y += bright * 0.5 * np.sin(2 * np.pi * 3.93 * f * tt) * np.exp(-tt * 45)
    y *= np.minimum(1, tt / 0.004)
    return lp(y, 3200)


def notes(freqs, step, dur=0.45, bright=0.2):
    out = np.zeros(int((step * (len(freqs) - 1) + dur) * SR))
    for k, f in enumerate(freqs):
        place(out, mallet(f, dur, bright) * (1 - 0.12 * k), step * k)
    return out


def alarm_bell():
    p = ((1, 1, 1), (2.0, 0.35, 1.6), (2.76, 0.25, 2.2), (4.1, 0.08, 3))
    y = bell(880, 0.45, partials=p, decay=2.4)
    strike = lp(noise(0.01), 3000) * np.exp(-np.linspace(0, 6, int(0.01 * SR))) * 0.4
    return mix(y, strike)


def forge_roar(dur=8.0, fade=0.6):
    total = dur + fade
    rumble = lp(noise(total), 140) * 2.2 * slow_mod(total, 0.8, 0.35)
    breath = slow_mod(total, 0.45, 0.6)  # bellows-like swell
    roar = bp(noise(total), 160, 650) * 1.4 * breath
    hiss = bp(noise(total), 1200, 3000) * 0.18 * breath
    return make_loop(rumble + roar + hiss + crackles(total, 16) * 1.3, fade)


def village_v2(total):
    room = lp(noise(total), 450) * 0.3 * slow_mod(total, 0.5, 0.4)
    hearth = fire_bed(total, roar=0.1, crackle_rate=2) * 0.2
    return room + hearth + birds(total, 2) * 0.7


def build_v2():
    S = "synthesized for OverSmithed (FLOW-11 v2, ours)"
    save("UI", "UI_Move_01", mallet(587, 0.3, 0.15), S)   # D5
    save("UI", "UI_Move_02", mallet(523, 0.3, 0.15), S)   # C5
    save("UI", "UI_Back_01", notes([587, 440], 0.07, 0.35, 0.15), S)
    save("Lobby", "Lobby_Join_01", notes([523, 659, 784], 0.08, 0.5), S)
    save("Lobby", "Lobby_Leave_01", notes([784, 659, 523], 0.08, 0.5), S)
    save("Stations", "Furnace_Alarm_01", alarm_bell(), S)
    save("Stations", "Furnace_Loop", forge_roar(), S, loop=True)
    save("Ambience", "Amb_Village", make_loop(village_v2(20.8), 0.8), S, loop=True)
    for gone in ("UI/UI_Back_02.ogg", "Map/Map_Node_01.ogg", "Map/Map_Node_02.ogg"):
        SOURCES.pop(gone, None)
        path = os.path.join(OUT, gone)
        if os.path.exists(path):
            os.remove(path)


# ---------------------------------------------------------------- v3: no wind-like noise (Aymeric, 2026-12-06)
def bubbles(total, rate, lo=400, hi=1100):
    y = np.zeros(int(total * SR))
    for _ in range(int(total * rate)):
        d = rng.uniform(0.02, 0.06)
        tt = t(d)
        f = rng.uniform(lo, hi) * (1 + 1.8 * tt / d)
        b = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.sin(np.pi * tt / d) * np.exp(-tt / d * 3)
        place(y, b * rng.uniform(0.05, 0.25), rng.uniform(0, total - 0.07))
    return y


def soft_crackles(total, rate):
    """Hearth pops only: low, round, no hiss."""
    return lp(crackles(total, rate, lo=900, low_pop=0.5), 2500)


def village_v3(total):
    return soft_crackles(total, 2.5) + birds(total, 2) * 0.8


def forest_v3(total):
    return bubbles(total, 14) + birds(total, 7)


def islands_v3(total):
    return birds(total, 4)


def castle_v3(total):
    y = np.zeros(int(total * SR))
    for _ in range(int(total * 2.2)):  # lava blorps
        d = rng.uniform(0.09, 0.2)
        tt = t(d)
        f = rng.uniform(70, 120) * (1 + 1.3 * tt / d)
        b = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.sin(np.pi * tt / d) * np.exp(-tt / d * 1.5)
        place(y, b * rng.uniform(0.25, 0.6), rng.uniform(0, total - 0.25))
    return y + soft_crackles(total, 3) * 0.5


def forge_roar_v3(dur=8.0, fade=0.6):
    """A steady fire: low rumble + flicker + crackles. No slow swell (it sounded like wind)."""
    total = dur + fade
    rumble = lp(noise(total), 140) * 2.2 * slow_mod(total, 4, 0.2)
    roar = lp(bp(noise(total), 120, 500), 500) * 1.0 * slow_mod(total, 6, 0.3)
    return make_loop(rumble + roar + soft_crackles(total, 16) * 1.6, fade)


def build_v3():
    S = "synthesized for OverSmithed (FLOW-11 v3, ours)"
    save("Ambience", "Amb_Village", make_loop(village_v3(20.8), 0.8), S, loop=True, sparse=True)
    save("Ambience", "Amb_Forest", make_loop(forest_v3(20.8), 0.8), S, loop=True, sparse=True)
    save("Ambience", "Amb_Islands", make_loop(islands_v3(20.8), 0.8), S, loop=True, sparse=True)
    save("Ambience", "Amb_Castle", make_loop(castle_v3(20.8), 0.8), S, loop=True, sparse=True)
    save("Stations", "Furnace_Loop", forge_roar_v3(), S, loop=True)


build()
print(len(SOURCES), "sounds")
