using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Tiny 3x5 pixel font for drawing text straight into low-res textures (phone screen). Uppercase only.
    public static partial class PixelFont
    {
        public const int GlyphW = 3, GlyphH = 5, Advance = 4;

        static readonly Dictionary<char, string> glyphs = new Dictionary<char, string>
        {
            {'0',"111101101101111"},{'1',"010110010010111"},{'2',"111001111100111"},{'3',"111001111001111"},
            {'4',"101101111001001"},{'5',"111100111001111"},{'6',"111100111101111"},{'7',"111001010010010"},
            {'8',"111101111101111"},{'9',"111101111001111"},
            {'A',"010101111101101"},{'B',"110101110101110"},{'C',"011100100100011"},{'D',"110101101101110"},
            {'E',"111100110100111"},{'F',"111100110100100"},{'G',"011100101101011"},{'H',"101101111101101"},
            {'I',"111010010010111"},{'J',"001001001101010"},{'K',"101101110101101"},{'L',"100100100100111"},
            {'M',"101111111101101"},{'N',"110101101101101"},{'O',"010101101101010"},{'P',"110101110100100"},
            {'Q',"010101101110011"},{'R',"110101110101101"},{'S',"011100010001110"},{'T',"111010010010010"},
            {'U',"101101101101111"},{'V',"101101101101010"},{'W',"101101111111101"},{'X',"101101010101101"},
            {'Y',"101101010010010"},{'Z',"111001010100111"},
            {':',"000010000010000"},{'.',"000000000000010"},{'-',"000000111000000"},{'%',"101001010100101"},
            {'/',"001001010100100"},{' ',"000000000000000"},{'>',"100010001010100"},{'\'',"010010000000000"},
            {'?',"110001010000010"},{'!',"010010010000010"},{',',"000000000010100"},
            {'@',"111101111100111"},{'&',"010101010101011"},{'~',"000011110000000"},
        };

        /// Draws text with its top-left corner at (x, yTop) in a W x H pixel buffer (y = 0 is the bottom row).
        /// Uses the game font (mousetrap, baked: 6 px caps + 2 px descenders); the old 3x5 glyphs only as a fallback.
        public static void Draw(Color32[] px, int w, int h, string text, int x, int yTop, Color32 col)
        {
            foreach (char ch in text)
            {
                int gw, rows; string g;
                if (ch == '|') { gw = 1; rows = MtRows; g = "01111110"; }   // not in mousetrap: a cap-height bar
                else if (mt.TryGetValue(ch, out var m)) { gw = m.w; rows = MtRows; g = m.bits; }
                else if (glyphs.TryGetValue(char.ToUpperInvariant(ch), out g)) { gw = GlyphW; rows = GlyphH; }
                else { x += Advance; continue; }
                for (int gy = 0; gy < rows; gy++)
                    for (int gx = 0; gx < gw; gx++)
                        if (g[gy * gw + gx] == '1')
                        {
                            int px_ = x + gx, py = yTop - gy;
                            if (px_ >= 0 && py >= 0 && px_ < w && py < h) px[py * w + px_] = col;
                        }
                x += gw + 1;
            }
        }

        public static bool Has(char ch) => mt.ContainsKey(ch);

        /// One glyph's bits (rows top-down, '1' = ink): mousetrap first, the old 3x5 glyphs as a fallback.
        public static bool Glyph(char ch, out int w, out int rows, out string bits)
        {
            if (mt.TryGetValue(ch, out var m)) { w = m.w; rows = MtRows; bits = m.bits; return true; }
            if (glyphs.TryGetValue(char.ToUpperInvariant(ch), out bits)) { w = GlyphW; rows = GlyphH; return true; }
            w = rows = 0; bits = null; return false;
        }

        static int CharW(char ch) => ch == '|' ? 1 : mt.TryGetValue(ch, out var m) ? m.w : GlyphW;
        public static int Width(string text) { int x = 0; foreach (char ch in text) x += CharW(ch) + 1; return Mathf.Max(0, x - 1); }

    }
}
