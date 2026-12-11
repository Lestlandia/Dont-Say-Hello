using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// A small low-res RGBA buffer for crisp pixel UI (dev console, debug overlay). Text uses the game font
    /// baked into PixelFont (mousetrap, 8 px rows). Drawn with point filtering at a whole-number scale,
    /// so every art pixel stays a sharp square like the PS1 picture and the block-meter HUD.
    /// Coordinates are art pixels with (0, 0) at the TOP left.
    public sealed class PixelCanvas
    {
        public const int LineH = 10;   // 8 px glyph rows + 2 px gap
        public Texture2D Tex { get; private set; }
        public int W { get; private set; }
        public int H { get; private set; }
        Color32[] px;

        /// Art pixel size on screen: 3 at 1080p, 4 at 1440p, 6 at 4K, never below 2.
        public static int Scale => Mathf.Max(2, Mathf.RoundToInt(Screen.height / 360f));

        public void Resize(int w, int h)
        {
            w = Mathf.Max(1, w); h = Mathf.Max(1, h);
            if (Tex != null && W == w && H == h) return;
            if (Tex != null) Object.Destroy(Tex);
            W = w; H = h;
            Tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            px = new Color32[w * h];
        }

        public void Clear() => System.Array.Clear(px, 0, px.Length);

        public void Fill(int x, int y, int w, int h, Color32 c)
        {
            int x0 = Mathf.Max(0, x), x1 = Mathf.Min(W, x + w), y0 = Mathf.Max(0, y), y1 = Mathf.Min(H, y + h);
            for (int yy = y0; yy < y1; yy++)
            {
                int row = (H - 1 - yy) * W;
                for (int xx = x0; xx < x1; xx++) px[row + xx] = c;
            }
        }

        /// 1 px outline.
        public void Frame(int x, int y, int w, int h, Color32 c)
        {
            Fill(x, y, w, 1, c); Fill(x, y + h - 1, w, 1, c);
            Fill(x, y, 1, h, c); Fill(x + w - 1, y, 1, h, c);
        }

        /// Text with its top-left corner at (x, y). Returns the x after the last glyph.
        public int Text(string s, int x, int y, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return x;
            PixelFont.Draw(px, W, H, s, x, H - 1 - y, c);
            return x + PixelFont.Width(s) + 1;
        }

        public void Apply() { Tex.SetPixels32(px); Tex.Apply(false); }

        /// Draws the buffer at screen position (sx, sy) at scale k (call from OnGUI, Repaint).
        public void Draw(float sx, float sy, int k) { if (Tex != null) GUI.DrawTexture(new Rect(sx, sy, W * k, H * k), Tex); }

        /// Splits a line into rows no wider than maxW pixels (at spaces where possible).
        public static void Wrap(string s, int maxW, List<string> into)
        {
            if (string.IsNullOrEmpty(s)) { into.Add(""); return; }
            int start = 0;
            while (start < s.Length)
            {
                if (PixelFont.Width(s.Substring(start)) <= maxW) { into.Add(s.Substring(start)); return; }
                int end = start, lastSpace = -1, w = 0;
                while (end < s.Length)
                {
                    int cw = PixelFont.Width(s[end].ToString()) + 1;
                    if (w + cw - 1 > maxW) break;
                    if (s[end] == ' ') lastSpace = end;
                    w += cw; end++;
                }
                if (end == start) end = start + 1;                     // one glyph wider than the field
                else if (lastSpace > start && end < s.Length) end = lastSpace + 1;
                into.Add(s.Substring(start, end - start).TrimEnd());
                start = end;
            }
        }

        // ---- shared greyscale palette (red stays reserved for blood and jumpscares)
        public static readonly Color32 PanelBg = new Color32(8, 8, 8, 222);
        public static readonly Color32 Border = new Color32(150, 150, 150, 255);
        public static readonly Color32 BorderInner = new Color32(34, 34, 34, 255);
        public static readonly Color32 Rule = new Color32(64, 64, 64, 255);
        public static readonly Color32 Bright = new Color32(236, 236, 236, 255);
        public static readonly Color32 Normal = new Color32(186, 186, 186, 255);
        public static readonly Color32 Dim = new Color32(105, 105, 105, 255);
        public static readonly Color32 Ink = new Color32(0, 0, 0, 255);

        /// The panel look: near-black, 1 px grey border with a dark inner line (like the meter frames).
        public void Panel(int x, int y, int w, int h)
        {
            Fill(x, y, w, h, PanelBg);
            Frame(x, y, w, h, Border);
            Frame(x + 1, y + 1, w - 2, h - 2, BorderInner);
        }
    }
}
