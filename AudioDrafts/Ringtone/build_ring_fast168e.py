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
A1 = [('G4', 1), ('A4', .25), ('G4', .25), ('G4', 1.5)]   # 168e: C---DCC----- (rows as typed)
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

def build(fname, title, speed, ins, voices, hz=60.0, sil=None):
    ev, rows = events(); total = rows + (SIL if sil is None else sil)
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
            fx = [(0xEC, cut)] if d > 1 else []   # 1-row notes: no gate, the next note retriggers them
            if kind == 'shadow': fx = [(0xE5, 0x87), (0xEC, cut), (0x04, 0x23)]
            if kind == 'harm' and d >= 2: delay = 1; fx = [(0xEC, max(1, d * speed - 2 - speed))]
            if kind == 'harm' and d < 2: continue
            cells[ch][r + delay] = (note, ins_i, None, fx)
    c0 = cells[0][total - 1]
    cells[0][total - 1] = (None, None, None, [STOP]) if c0 is None else (c0[0], c0[1], c0[2], c0[3] + [STOP])
    data = module(title, 'draft', cells, [0x04], hz, speed, ins, names=['Pulse 1', 'Pulse 2', 'Wave', 'Noise'], beat=(RPB, RPB * 3))
    open(os.path.join(OUT, fname), 'wb').write(data)
    return {'file': fname, 'rows': total, 'speed': speed, 'hz': hz, 'bpm': hz * 60 / (RPB * speed), 'seconds': total * speed / hz}

info = []
UNS = lambda: [gb_instrument('Cold - 25% pulse, slow decay', 12, 6, macros=[(DUTY, [1], False)]),
               gb_instrument('Detuned shadow - 25%, soft', 7, 7, macros=[(DUTY, [1], False)])]
# 03 unsettling, faster: same speed 8 (same note cuts, decay and wobble per tick... see note), tempo set by the tick rate
for bpm in (168,):
    hz = bpm * RPB * 8 / 60.0
    sil = round(0.6 / (8 / hz))
    info.append(build('ringtone_augustin_03_unsettling_fast%de.fur' % bpm, 'Ringtone 03 - Augustin unsettling %d e' % bpm, 8,
        UNS(), [(0, 0, 'lead'), (1, 1, 'shadow')], hz=hz, sil=sil))
json.dump(info, open(os.path.join(OUT, 'ring_info_fast168e.json'), 'w'), indent=1)
print(json.dumps(info))
