import sys, json, numpy as np
from scipy.io import wavfile
from scipy import signal
sys.path.insert(0, sys.argv[1])
D = sys.argv[1]; OUT = sys.argv[2]
info = json.load(open(D + '/' + (sys.argv[3] if len(sys.argv) > 3 else 'ring_info.json')))
sr = 44100
def hp(x, f, o): return signal.sosfilt(signal.butter(o, f, 'highpass', fs=sr, output='sos'), x)
def lp(x, f, o): return signal.sosfilt(signal.butter(o, f, 'lowpass', fs=sr, output='sos'), x)
def peak(x, f, g, q):
    A = 10 ** (g / 40); w = 2 * np.pi * f / sr; al = np.sin(w) / (2 * q)
    b = [1 + al * A, -2 * np.cos(w), 1 - al * A]; a = [1 + al / A, -2 * np.cos(w), 1 - al / A]
    return signal.lfilter(np.array(b) / a[0], np.array(a) / a[0], x)
def softclip(x, d): return np.tanh(x * d) / np.tanh(d)
def comp(x, thr_db, ratio, att=0.003, rel=0.06):
    env = 0.0; out = np.empty_like(x); thr = 10 ** (thr_db / 20)
    ka, kr = np.exp(-1 / (att * sr)), np.exp(-1 / (rel * sr))
    for i, v in enumerate(x):
        a = abs(v); env = ka * env + (1 - ka) * a if a > env else kr * env + (1 - kr) * a
        out[i] = v * (1.0 if env <= thr else (thr * (env / thr) ** (1 / ratio)) / env)
    return out
def reflect(x, ms, mix):
    d = int(ms / 1000 * sr); y = x.copy(); y[d:] += mix * lp(x, 3000, 2)[:-d]; return y
def grit(x, rate=11025, mix=0.18):
    step = sr / rate; idx = (np.floor(np.arange(len(x)) / step) * step).astype(int)
    return (1 - mix) * x + mix * x[np.clip(idx, 0, len(x) - 1)]
def norm(x, db=-3.0): return x / (np.abs(x).max() or 1) * 10 ** (db / 20)
def chainC(x):   # exactly the boot chime's version C chain
    C = hp(x, 700, 6); C = lp(C, 4000, 6); C = peak(C, 2300, 8, 3.0); C = peak(C, 1100, 3, 1.2)
    C = softclip(norm(C, 0), 2.8); C = comp(C, -14, 4); C = reflect(C, 9, 0.16); C = grit(C)
    return lp(C, 6000, 2)
for it in info:
    base = it['file'][:-4]
    n = int(round(it['rows'] * it['speed'] / it.get('hz', 60.0) * sr))
    s, x = wavfile.read(D + '/' + base + '_raw.wav'); assert s == sr
    x = x.astype(np.float64); x = x.mean(axis=1) if x.ndim > 1 else x
    x = x[:n]; x = np.pad(x, (0, n - len(x)))
    clean = norm(x)
    wavfile.write(OUT + '/' + base + '.wav', sr, (clean * 32767).astype(np.int16))
    # loop-safe: run the chain over three copies, keep the middle one (filters/compressor settled, wraps cleanly)
    # (the chain's normalise steps see the 3x signal: same peak as one loop)
    y = chainC(np.concatenate([x, x, x]))[n:2 * n]
    y = norm(y)
    wavfile.write(OUT + '/' + base + '_phoneC.wav', sr, (y * 32767).astype(np.int16))
    j = np.abs(y[-200:]).max(), np.abs(y[:200]).max()
    print(base, f'{n/sr:.3f}s', 'edge', f'{j[0]:.4f}/{j[1]:.4f}')
