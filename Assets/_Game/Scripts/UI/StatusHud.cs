using UnityEngine;

namespace DontSayHello
{
    /// The survival HUD (bottom left): a cigarette with the count ("x20") (+ a Crimson Stag can and its count while you
    /// carry one), a brain + sanity bar and a runner + stamina
    /// bar, drawn as crisp pixel art into a small PixelCanvas at the same whole-number scale as the console / debug
    /// overlay (layout D1, approved by Alexander). No flashing, no fades: blocks are simply on or off.
    /// Layout in virtual pixels, (0,0) = top left of the block: cigarette row at (1,1), sanity icon at y 9, stamina
    /// icon at y 24, icons centred in a 17 px slot from x 1, bars at x 21 centred on the 12 px icon height.
    public static class StatusHud
    {
        /// Bar block height in pixels (4 = layout D1; 3 also works).
        public const int BarH = 4;
        public const int Blocks = 25, BlockW = 2;
        // the layout's y values + 1: one spare row on top for the count text's outline (it sits 1 px above the cigarette)
        public const int BarX = 21, CigY = 2, SanityY = 10, StaminaY = 25, SlotX = 1, SlotW = 17, IconH = 12;
        public static int Width => BarX + Blocks * (BlockW + 1) + 1 + 1;
        public const int Height = StaminaY + IconH + 2;

        public static readonly Color32 Lit = new Color32(225, 226, 230, 255), Rim = new Color32(200, 202, 208, 255),
            FillC = new Color32(150, 152, 160, 255), Dim = new Color32(58, 58, 62, 255), Dark = new Color32(10, 10, 12, 255);

        // '#' = LIT, '+' = FILL, '-' = RIM (speed lines: shadow only, no outline), '.' = transparent
        static readonly string[] Brain =
        {
            "...###.###...",
            ".#####.#####.",
            "##++##.##++##",
            "#+##+#.#+##+#",
            "#+#++#.#++#+#",
            "##+###.###+##",
            "#++#+#.#+#++#",
            "####+#.#+####",
            "##++##.##++##",
            ".#+###.###+#.",
            "..####.####..",
            "....##.##....",
        };
        static readonly string[] Runner =
        {
            "..............##.",
            "..............##.",
            "..........####...",
            ".........######.#",
            "----....#.####.#.",
            ".......#..###....",
            "---.......####...",
            ".........##..##..",
            "----....##....#..",
            ".......##.....##.",
            "......##.........",
            ".....##..........",
        };
        // F = FILL, R = RIM, L = LIT, D = DIM
        static readonly string[] Cigarette =
        {
            "FRFRFLLLLLLLLLLLLLDR",
            "RFRRFLLLLLLLLLLLLLDR",
            "FRFRRLLLLLLLLLLLLLDR",
            "RRFRFLLLLLLLLLLLLLDR",
        };

        // Crimson Stag can (approved draft): R rim, L lit, F fill, D the dim band; shown after the cigarette count while you carry one
        static readonly string[] Can =
        {
            ".RRR.",
            "FLLLF",
            "FDDDF",
            "FDLDF",
            "FDDDF",
            "FLLLF",
            ".FFF.",
        };

        static Color32? Pal(char ch)
        {
            switch (ch)
            {
                case '#': case 'L': return Lit;
                case '+': case 'F': return FillC;
                case '-': case 'R': return Rim;
                case 'D': return Dim;
                default: return null;
            }
        }

        /// A glyph with a 1 px DARK outline (8 neighbours) under it; '-' pixels only cast a DARK shadow at (+1,+1).
        static void Glyph(PixelCanvas c, string[] g, int x0, int y0)
        {
            for (int y = 0; y < g.Length; y++)
                for (int x = 0; x < g[y].Length; x++)
                {
                    char ch = g[y][x];
                    if (ch == '.') continue;
                    if (ch == '-') { c.Fill(x0 + x + 1, y0 + y + 1, 1, 1, Dark); continue; }
                    c.Fill(x0 + x - 1, y0 + y - 1, 3, 3, Dark);
                }
            for (int y = 0; y < g.Length; y++)
                for (int x = 0; x < g[y].Length; x++)
                {
                    var col = Pal(g[y][x]);
                    if (col.HasValue) c.Fill(x0 + x, y0 + y, 1, 1, col.Value);
                }
        }

        static void Centred(PixelCanvas c, string[] g, int rowY)
        {
            int w = g[0].Length;
            Glyph(c, g, SlotX + (SlotW - w) / 2, rowY + (IconH - g.Length) / 2);
        }

        /// level 0..1; cap 0..1 = blocks above it can't be filled right now (stamina limited by low sanity): left dark.
        static void Bar(PixelCanvas c, int rowY, float level, float cap = 1f)
        {
            int y = rowY + (IconH - (BarH + 2)) / 2;
            int w = Blocks * (BlockW + 1) + 1;
            c.Fill(BarX, y, w, BarH + 2, Dark);
            int on = Mathf.CeilToInt(Mathf.Clamp01(level) * Blocks - 0.001f);
            int capN = Mathf.CeilToInt(Mathf.Clamp01(cap) * Blocks - 0.001f);
            for (int i = 0; i < Blocks; i++)
            {
                int bx = BarX + 1 + i * (BlockW + 1);
                if (i < on) { c.Fill(bx, y + 1, BlockW, BarH, FillC); c.Fill(bx, y + 1, BlockW, 1, Rim); }
                else if (i < capN) c.Fill(bx, y + 1, BlockW, BarH, Dim);
            }
        }

        static void OutlinedText(PixelCanvas c, string s, int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) if (dx != 0 || dy != 0) c.Text(s, x + dx, y + dy, Dark);
            c.Text(s, x, y, Lit);
        }

        /// Paints the whole block into `c` (resized to Width x Height, transparent background).
        /// drinks: Crimson Stag cans carried; the can + "xN" sit after the cigarette count, only while you have one.
        public static void Paint(PixelCanvas c, float sanity, float stamina, float staminaCap, int cigarettes, int drinks = 0)
        {
            c.Resize(Width, Height);
            c.Clear();
            Glyph(c, Cigarette, 1, CigY);
            string cig = "x" + cigarettes;
            int tx = 1 + Cigarette[0].Length + 3;
            OutlinedText(c, cig, tx, CigY - 1);
            if (drinks > 0)
            {
                int cx = tx + PixelFont.Width(cig) + 6;
                Glyph(c, Can, cx, CigY - 1);
                OutlinedText(c, "x" + drinks, cx + Can[0].Length + 3, CigY - 1);
            }
            Centred(c, Brain, SanityY);
            Bar(c, SanityY, sanity);
            Centred(c, Runner, StaminaY);
            Bar(c, StaminaY, stamina, staminaCap);
            c.Apply();
        }
    }
}
