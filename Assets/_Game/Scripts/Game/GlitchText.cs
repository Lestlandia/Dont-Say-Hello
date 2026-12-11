using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Menu text lines (the Start Game tooltips) with two inline tags, nestable, never drawn themselves:
    /// <red>..</red> = the blood red (the one colour the menus may use), and <glitch=1..3>..</glitch> = animated glitch
    /// on those letters only: they flicker into other glyphs for a frame or two, the run jitters 1-2 px sideways, and at
    /// 3 there are slice offsets and letters dropping out. Re-rolled 10x a second; 1 = rare, 2 = often, 3 = constant.
    /// Everything is measured from the clean text, so a glitch never changes a panel's size.
    public static class GlitchText
    {
        /// The blood red (as the death screen's blood drops); only inside <red>.
        public static readonly Color Red = new Color(0.7f, 0.03f, 0.04f);

        // glitch chances per tick by level 1..3: a letter flickers, the run jitters, a slice, a letter drops out
        static readonly float[] Flicker = { 0f, 0.03f, 0.10f, 0.22f };
        static readonly float[] Jitter = { 0f, 0.06f, 0.30f, 0.70f };
        const float SliceChance = 0.35f, DropChance = 0.05f;
        // stand-ins for a flickering letter: all of them exist in mousetrap (checked against its character map)
        const string Pool = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789#%&$@?!/\\|<>*+=~^";

        sealed class Line { public string clean; public bool[] red; public byte[] glitch; public bool plain; public int seed; }
        static readonly Dictionary<string, Line> lines = new Dictionary<string, Line>();
        static readonly Dictionary<(string, int), float[]> layouts = new Dictionary<(string, int), float[]>();
        static readonly string[] single = new string[128];
        static string pool;

        /// The line without its tags (what is measured).
        public static string Clean(string raw) => Parse(raw).clean;

        /// Draws one line into r with `st` (upper-left aligned) in `color`; tagged parts as described above.
        public static void Draw(Rect r, string raw, GUIStyle st, Color color)
        {
            var l = Parse(raw);
            if (l.plain) { Label(r, l.clean, st, color); return; }
            var xs = Layout(l, st);
            float t = Time.unscaledTime * 10f;
            int tick = Mathf.FloorToInt(t), n = l.clean.Length;
            float inTick = t - tick;
            for (int a = 0; a < n;)
            {
                int b = a + 1;
                while (b < n && l.red[b] == l.red[a] && l.glitch[b] == l.glitch[a]) b++;
                var c = l.red[a] ? Red : color;
                if (l.glitch[a] == 0) Label(new Rect(r.x + xs[a], r.y, r.width - xs[a], r.height), l.clean.Substring(a, b - a), st, c);
                else Run(l, a, b, l.glitch[a], r, xs, st, c, tick, inTick);
                a = b;
            }
        }

        static void Run(Line l, int a, int b, int g, Rect r, float[] xs, GUIStyle st, Color c, int tick, float inTick)
        {
            float px = Mathf.Max(1f, Mathf.Round(MenuGUI.U)), lineH = Mathf.Max(st.lineHeight, r.height);
            uint h = Hash(l.seed, a, tick);
            float jit = R01(h, 1) < Jitter[g] ? (R01(h, 2) < 0.5f ? -1f : 1f) * px * (R01(h, 3) < 0.5f ? 1f : 2f) : 0f;
            int sa = -1, sb = -1; float so = 0f;
            if (g >= 3 && R01(h, 4) < SliceChance)
            {
                sa = a + (int)(R01(h, 5) * (b - a));
                sb = Mathf.Min(b, sa + 2 + (int)(R01(h, 6) * 5f));
                so = (R01(h, 7) < 0.5f ? -1f : 1f) * px * (2f + (int)(R01(h, 8) * 3f));
            }
            for (int k = a; k < b; k++)
            {
                char ch = l.clean[k];
                if (ch == ' ') continue;
                uint hk = Hash(l.seed, k, tick);
                if (g >= 3 && R01(hk, 1) < DropChance) continue;   // gone for this tick
                // another glyph for one or two frames' worth (17 / 33 ms) at the start of the tick
                if (R01(hk, 2) < Flicker[g] && inTick < (R01(hk, 3) < 0.5f ? 0.17f : 0.33f)) ch = Sub(hk);
                string s = One(ch);
                float x = Mathf.Round(r.x + xs[k] + jit), w = (xs[k + 1] - xs[k]) * 2f + 8f * px;
                if (k >= sa && k < sb)
                {
                    // cut through the middle: the lower half shoved sideways
                    float half = Mathf.Round(lineH * 0.5f);
                    GUI.BeginGroup(new Rect(x, r.y, w, half)); Label(new Rect(0f, 0f, w, lineH), s, st, c); GUI.EndGroup();
                    GUI.BeginGroup(new Rect(x + so, r.y + half, w, lineH - half)); Label(new Rect(0f, -half, w, lineH), s, st, c); GUI.EndGroup();
                }
                else Label(new Rect(x, r.y, w, lineH), s, st, c);
            }
        }

        static Line Parse(string raw)
        {
            if (raw == null) raw = "";
            if (lines.TryGetValue(raw, out var l)) return l;
            var sb = new System.Text.StringBuilder(raw.Length);
            var red = new List<bool>(); var gl = new List<byte>(); var stack = new List<byte>();
            int redDepth = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '<')
                {
                    int e = raw.IndexOf('>', i);
                    if (e > i)
                    {
                        string tag = raw.Substring(i + 1, e - i - 1).Trim().ToLowerInvariant();
                        bool known = true;
                        if (tag == "red") redDepth++;
                        else if (tag == "/red") redDepth = Mathf.Max(0, redDepth - 1);
                        else if (tag.StartsWith("glitch=") && int.TryParse(tag.Substring(7).Trim(), out int lv)) stack.Add((byte)Mathf.Clamp(lv, 1, 3));
                        else if (tag == "glitch") stack.Add(1);
                        else if (tag == "/glitch") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); }
                        else known = false;   // not one of ours: shown as it is
                        if (known) { i = e; continue; }
                    }
                }
                sb.Append(raw[i]); red.Add(redDepth > 0); gl.Add(stack.Count > 0 ? stack[stack.Count - 1] : (byte)0);
            }
            l = new Line { clean = sb.ToString(), red = red.ToArray(), glitch = gl.ToArray(), plain = true, seed = Fnv(raw) };
            for (int i = 0; i < l.red.Length && l.plain; i++) if (l.red[i] || l.glitch[i] != 0) l.plain = false;
            lines[raw] = l;
            return l;
        }

        /// x of every letter (and the end) as IMGUI lays the clean line out, relative to its start.
        static float[] Layout(Line l, GUIStyle st)
        {
            if (layouts.TryGetValue((l.clean, st.fontSize), out var xs)) return xs;
            var gc = new GUIContent(l.clean);
            var area = new Rect(0f, 0f, 100000f, 1000f);
            xs = new float[l.clean.Length + 1];
            float x0 = st.GetCursorPixelPosition(area, gc, 0).x;
            for (int i = 0; i <= l.clean.Length; i++) xs[i] = st.GetCursorPixelPosition(area, gc, i).x - x0;
            layouts[(l.clean, st.fontSize)] = xs;
            return xs;
        }

        static void Label(Rect r, string s, GUIStyle st, Color c)
        {
            var keep = st.normal.textColor;
            st.normal.textColor = c;
            GUI.Label(r, s, st);
            st.normal.textColor = keep;
        }

        static char Sub(uint h)
        {
            if (pool == null)
            {
                var f = GameAssets.GameFont; var sb = new System.Text.StringBuilder();
                foreach (char ch in Pool) if (f == null || f.HasCharacter(ch)) sb.Append(ch);
                pool = sb.Length > 0 ? sb.ToString() : "#";
            }
            return pool[(int)(R01(h, 9) * pool.Length) % pool.Length];
        }

        static string One(char ch) => ch < 128 ? single[ch] ?? (single[ch] = ch.ToString()) : ch.ToString();

        static int Fnv(string s) { unchecked { uint h = 2166136261; foreach (char ch in s) { h ^= ch; h *= 16777619; } return (int)h; } }

        static uint Hash(int seed, int k, int tick)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ (uint)(k + 1) * 0x85EBCA77u ^ (uint)tick * 0xC2B2AE3Du;
                h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
                return h;
            }
        }

        /// A 0..1 number from h, a different one per salt.
        static float R01(uint h, uint salt)
        {
            unchecked
            {
                h ^= salt * 0x27D4EB2Fu; h ^= h >> 16; h *= 0x7FEB352Du; h ^= h >> 15; h *= 0x846CA68Bu; h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }
    }
}
