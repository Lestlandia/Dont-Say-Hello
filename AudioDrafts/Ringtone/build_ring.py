#!/usr/bin/env python3
# "O du lieber Augustin" phone ringtone drafts, Game Boy, as .fur (furwrite.py, read only).
import sys, os, json
sys.path.insert(0, "/mnt/EpsteinData/Furnace Claude")
from furwrite import module, gb_instrument
NAMES = ['C-', 'C#', 'D-', 'D#', 'E-', 'F-', 'F#', 'G-', 'G#', 'A-', 'A#', 'B-']
def N(s):
    s = s if s[1] in '#-' else s[0] + '-' + s[1:]
    return NAMES.index(s[:2]) + 12 * (int(s[2:]) + 5)
OUT = sys.argv[1]
OFF = 180; STOP = (0xFF, 0x00)
DUTY = 2
RPB = 4                      # rows per quarter note, 3/4 -> 12 rows per bar
T = 17                       # written in C, played in F an octave up (C5..D6)
# (note, quarters): bars as in the brief
A1 = [('G4', .75), ('A4', .25), ('G4', 1), ('F4', 1)]
EC = [('E4', 1), ('C4', 1), ('C4', 1)]
DG = [('D4', 1), ('G3', 1), ('G3', 1)]
END = [('C4', 3)]
melody = (A1 + EC + DG + EC + A1 + EC + DG + END +          # A
          DG + EC + DG + EC + A1 + EC + DG + END)           # B
SCALE_C = [0, 2, 4, 5, 7, 9, 11]
def third_below(n):          # diatonic third below, in C (before transposing)
    pc, octv = n % 12, n // 12
    i = SCALE_C.index(pc)
    j = i - 2
    return SCALE_C[j % 7] + 12 * (octv + (j // 7))
def events():
    r = 0; ev = []
    for name, q in melody:
        d = int(round(q * RPB)); ev.append((r, N(name), d)); r += d
    return ev, r
SIL = 5                      # rows of silence before the loop repeats (~0.6 s)

def build(fname, title, speed, ins, voices):
    ev, rows = events(); total = rows + SIL
    cells = [[None] * total for _ in range(4)]
    for ch, ins_i, kind in voices:
        for (r, n, d) in ev:
            note = n + T
            delay = 0
            if kind == 'harm':
                note = third_below(n) + T
            if kind in ('echo', 'shadow'):
                if d < 2: continue
                delay = 1
            cut = max(1, d * speed - (2 if kind != 'shadow' else 1) - delay * speed)
            fx = [(0xEC, cut)]
            if kind == 'shadow': fx = [(0xE5, 0x87), (0xEC, cut), (0x04, 0x23)]
            if kind == 'harm' and d >= 2: delay = 1; fx = [(0xEC, max(1, d * speed - 2 - speed))]
            if kind == 'harm' and d < 2: continue
            cells[ch][r + delay] = (note, ins_i, None, fx)
    c0 = cells[0][total - 1]
    cells[0][total - 1] = (None, None, None, [STOP]) if c0 is None else (c0[0], c0[1], c0[2], c0[3] + [STOP])
    data = module(title, 'draft', cells, [0x04], 60.0, speed, ins, names=['Pulse 1', 'Pulse 2', 'Wave', 'Noise'], beat=(RPB, RPB * 3))
    open(os.path.join(OUT, fname), 'wb').write(data)
    return {'file': fname, 'rows': total, 'speed': speed, 'seconds': total * speed / 60.0}

info = []
# 1) classic monophonic 50 % pulse, steady (old-Nokia feel)
info.append(build('ringtone_augustin_01_mono.fur', 'Ringtone 01 - Augustin mono', 7,
    [gb_instrument('Ring - 50% pulse, steady', 12, 0, macros=[(DUTY, [2], False)])],
    [(0, 0, 'lead')]))
# 2) pulse melody + soft 25 % harmony a third below, one row behind (boot chime style)
info.append(build('ringtone_augustin_02_harmony.fur', 'Ringtone 02 - Augustin harmony', 7,
    [gb_instrument('Ring - 50% pulse, slow decay', 13, 5, macros=[(DUTY, [2], False)]),
     gb_instrument('Harmony - 25% pulse, soft', 6, 6, macros=[(DUTY, [1], False)])],
    [(0, 0, 'lead'), (1, 1, 'harm')]))
# 3) unsettling: slower, second voice detuned a few cents, trailing a row, slight wobble
info.append(build('ringtone_augustin_03_unsettling.fur', 'Ringtone 03 - Augustin unsettling', 8,
    [gb_instrument('Cold - 25% pulse, slow decay', 12, 6, macros=[(DUTY, [1], False)]),
     gb_instrument('Detuned shadow - 25%, soft', 7, 7, macros=[(DUTY, [1], False)])],
    [(0, 0, 'lead'), (1, 1, 'shadow')]))
json.dump(info, open(os.path.join(OUT, 'ring_info.json'), 'w'), indent=1)
print(json.dumps(info))
