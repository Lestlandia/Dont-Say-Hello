#!/usr/bin/env python3
# Phone boot chime drafts as .fur modules (uses furwrite.py from the Furnace Claude folder, read only).
import sys, math, os
sys.path.insert(0, "/mnt/EpsteinData/Furnace Claude")
from furwrite import module, gb_instrument, macro_instrument, wavetable
NAMES = ['C-', 'C#', 'D-', 'D#', 'E-', 'F-', 'F#', 'G-', 'G#', 'A-', 'A#', 'B-']
def N(s):
    s = s if s[1] in '#-' else s[0] + '-' + s[1:]
    return NAMES.index(s[:2]) + 12 * (int(s[2:]) + 5)
OUT = sys.argv[1]
ROWS = 64
STOP = (0xFF, 0x00)
OFF = 180  # note off

def grid(nch):
    return [[None] * ROWS for _ in range(nch)]

def put(cells, ch, row, note, ins, vol=None, fx=()):
    cells[ch][row] = (note, ins, vol, list(fx))

def stop(cells, row):
    c = cells[0][row]
    if c is None: cells[0][row] = (None, None, None, [STOP])
    else: cells[0][row] = (c[0], c[1], c[2], c[3] + [STOP])

def save(name, data):
    open(os.path.join(OUT, name), 'wb').write(data); print(name, len(data))

VOL, ARP, DUTY, WAVE, PITCH = 0, 1, 2, 3, 4

def soft(blk):
    """GB: the volume macro only works with 'use software envelope' on (GB feature, 3rd byte, bit 0)."""
    i = blk.index(b'GB\x04\x00') + 4
    return blk[:i + 2] + bytes([blk[i + 2] | 1]) + blk[i + 3:]

# 1) Game Boy: bright rising major arpeggio, echo on pulse 2 -------------------------------------------
c = grid(4)
ins = [gb_instrument('Chime - 50% pulse, fast decay', 13, 2, macros=[(DUTY, [2], False)]),
       gb_instrument('Echo - 25% pulse, soft', 6, 3, macros=[(DUTY, [1], False)])]
for i, n in enumerate(['C5', 'E5', 'G5', 'C6']):
    put(c, 0, i * 3, N(n), 0, fx=[(0, 0)])
    put(c, 1, i * 3 + 2, N(n), 1)
put(c, 0, 12, N('G6'), 0); put(c, 1, 14, N('G6'), 1)
stop(c, 26)
save('chime_01_gameboy_bright.fur', module('Boot chime 01 - Game Boy bright', 'draft', c, [0x04], 60.0, 3, ins,
     names=['Pulse 1', 'Pulse 2', 'Wave', 'Noise']))

# 2) Game Boy wave channel: soft, slow fifth + octave, rounded wave ---------------------------------------
c = grid(4)
wv = [round(7.5 + 7.5 * (math.sin(2 * math.pi * i / 32) * 0.85 + 0.15 * math.sin(4 * math.pi * i / 32))) for i in range(32)]
ins = [soft(gb_instrument('Soft wave - fade', 15, 0, macros=[(VOL, [15, 15, 14, 14, 13, 12, 12, 11, 10, 10, 9, 8, 8, 7, 6, 6, 5, 4, 4, 3, 2, 2, 1, 1, 0], False), (WAVE, [0], False)])),
       gb_instrument('Soft pulse - 12.5%, quiet', 5, 4, macros=[(DUTY, [0], False)])]
# the GB wave channel sounds an octave below the written note: write an octave up
for r, n in [(0, 'F5'), (6, 'C6'), (12, 'F6')]:
    put(c, 2, r, N(n), 0)
put(c, 1, 12, N('A5'), 1)
put(c, 2, 26, OFF, None)
stop(c, 27)
save('chime_02_gameboy_soft.fur', module('Boot chime 02 - Game Boy soft wave', 'draft', c, [0x04], 60.0, 3, ins, wave_blocks=[wavetable('Round', wv)],
     names=['Pulse 1', 'Pulse 2', 'Wave', 'Noise']))

# 3) NES: two-voice retro start-up with triangle bass (pulses sound an octave above the written note) ------------
NES = 34
c = grid(5)
ins = [macro_instrument('Lead - 25%, decay', NES, [(VOL, [15, 13, 11, 10, 9, 8, 7, 6, 5, 4, 4, 3, 3, 2, 2, 1, 1, 0], False), (DUTY, [1], False)]),
       macro_instrument('Harmony - 12.5%, soft', NES, [(VOL, [9, 8, 7, 6, 5, 5, 4, 4, 3, 3, 2, 2, 1, 1, 0], False), (DUTY, [0], False)]),
       macro_instrument('Triangle bass', NES, [(VOL, [15] * 10 + [0], False)])]
W = lambda s: N(s) - 12
for r, a, b in [(0, 'G5', 'D5'), (3, 'B5', 'G5'), (6, 'D6', 'B5'), (9, 'G6', 'D6')]:
    put(c, 0, r, W(a), 0); put(c, 1, r, W(b), 1)
put(c, 2, 0, N('G3'), 2); put(c, 2, 9, N('G4'), 2)
stop(c, 24)
save('chime_03_nes_retro.fur', module('Boot chime 03 - NES retro', 'draft', c, [0x06], 60.0, 3, ins,
     names=['Pulse 1', 'Pulse 2', 'Triangle', 'Noise', 'DPCM']))

# 4) NES + VRC6: warm saw swell into a held major chord ----------------------------------------------------
VRC6, SAW = 12, 26
c = grid(8)
ins = [macro_instrument('Saw swell', SAW, [(VOL, [4, 8, 12, 16, 20, 24, 28, 30, 30, 29, 28, 27, 26, 25, 24, 22, 20, 18, 16, 14, 12, 10, 8, 6, 4, 2, 0], False)]),
       macro_instrument('VRC6 pulse - soft swell', VRC6, [(VOL, [2, 4, 6, 8, 10, 11, 12, 12, 11, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0], False), (DUTY, [3], False)]),
       macro_instrument('Sparkle - NES 12.5%', NES, [(VOL, [8, 6, 4, 3, 2, 1, 0], False), (DUTY, [0], False), (ARP, [0, 12], False, 0)])]
put(c, 7, 0, W('D4'), 0)                     # saw
put(c, 5, 2, W('F#4'), 1); put(c, 6, 4, W('A4'), 1)
put(c, 0, 8, W('D6'), 2); put(c, 0, 11, W('A6'), 2)
stop(c, 28)
save('chime_04_vrc6_warm.fur', module('Boot chime 04 - VRC6 warm swell', 'draft', c, [0x06, 0x88], 60.0, 3, ins,
     names=['Pulse 1', 'Pulse 2', 'Triangle', 'Noise', 'DPCM', 'VRC6 Pulse 1', 'VRC6 Pulse 2', 'VRC6 Saw']))

# 5) PC Engine wavetable: glassy bell arpeggio --------------------------------------------------------
PCE = 5
c = grid(6)
bell = [math.sin(2 * math.pi * i / 32) + 0.5 * math.sin(2 * math.pi * 3 * i / 32) + 0.25 * math.sin(2 * math.pi * 5 * i / 32) for i in range(32)]
lo, hi = min(bell), max(bell)
bw = [round(31 * (v - lo) / (hi - lo)) for v in bell]
decay = [31, 28, 26, 24, 22, 20, 19, 18, 17, 16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0]
ins = [macro_instrument('Bell - wave 0, decay', PCE, [(VOL, decay, False), (WAVE, [0], False)]),
       macro_instrument('Bell echo - quiet', PCE, [(VOL, [v // 3 for v in decay], False), (WAVE, [0], False)])]
for i, n in enumerate(['E5', 'B5', 'G#5', 'E6']):
    put(c, 0, i * 4, N(n), 0); put(c, 1, i * 4 + 2, N(n), 1)
put(c, 2, 0, N('E4'), 0)
stop(c, 30)
save('chime_05_pcengine_bell.fur', module('Boot chime 05 - PC Engine bell', 'draft', c, [0x05], 60.0, 3, ins, wave_blocks=[wavetable('Bell', bw, 31)],
     names=['Ch 1', 'Ch 2', 'Ch 3', 'Ch 4', 'Ch 5', 'Ch 6']))

# 6) Game Boy: unsettling - minor, falling, second voice slightly detuned (E5xx fine pitch) ----------------------
c = grid(4)
ins = [gb_instrument('Cold - 25% pulse, slow decay', 12, 3, macros=[(DUTY, [1], False)]),
       gb_instrument('Detuned shadow - 25%, soft', 8, 4, macros=[(DUTY, [1], False)]),
       soft(gb_instrument('Low wave', 15, 0, macros=[(VOL, [15, 15, 14, 14, 13, 13, 12, 12, 11, 11, 10, 10, 9, 9, 8, 8, 7, 7, 6, 6, 5, 5, 4, 4, 3, 3, 2, 2, 1, 1, 0], False), (WAVE, [0], False)]))]
for r, n in [(0, 'A5'), (4, 'E5'), (8, 'C5'), (14, 'D#5')]:    # A minor falling, ending on the tritone
    put(c, 0, r, N(n), 0); put(c, 1, r + 1, N(n), 1, fx=[(0xE5, 0x86)])
put(c, 2, 14, N('A4'), 2)
put(c, 2, 33, OFF, None)
stop(c, 34)
save('chime_06_gameboy_unsettling.fur', module('Boot chime 06 - Game Boy unsettling', 'draft', c, [0x04], 60.0, 3, ins, wave_blocks=[wavetable('Round', wv)],
     names=['Pulse 1', 'Pulse 2', 'Wave', 'Noise']))
