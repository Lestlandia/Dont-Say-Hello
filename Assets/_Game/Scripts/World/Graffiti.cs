using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Spray pieces on stalker-alley walls (placed by the generator: CityMesher.AlleyGraffiti, 40% of the alleys).
    /// The pieces are data: Resources/Graffiti.txt names a doodle mask, an optional blush mask and the text lines.
    /// Each piece is composed once into a texture: the doodle in white spray (~222 grey), the blush in grey (~140),
    /// the text in the game's pixel letters (mousetrap) with a little tilt and bounce per letter, a dithered overspray
    /// halo and a few drips. Drawn with the PS1 Lit shader (fog, vertex snap) on a quad 3 cm off the wall, alpha clipped.
    public static class Graffiti
    {
        public const float Width = 1.7f, Height = 2.0f;
        const int TW = 256, TH = 304;
        static readonly Color32 Paint = new Color32(222, 222, 224, 255), Blush = new Color32(140, 140, 144, 255);

        class Piece { public string name, doodle, blush; public string[] text; public Material mat; }
        static List<Piece> pieces;
        static Mesh quad;

        public static int Count { get { Load(); return pieces.Count; } }

        /// Loading screen: composes every piece's texture now (7-8 ms each: a hitch the first time a piece came into view).
        public static void Prewarm()
        {
            Load();
            foreach (var pc in pieces) if (pc.mat == null) pc.mat = MakeMaterial(pc);
        }

        public static GameObject Create(Transform parent, Vector3 pos, float yaw, int pick)
        {
            Load();
            if (pieces.Count == 0) return null;
            var pc = pieces[(pick & 0x7fffffff) % pieces.Count];
            if (pc.mat == null) pc.mat = MakeMaterial(pc);
            if (pc.mat == null) return null;
            var go = new GameObject("Graffiti " + pc.name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            go.AddComponent<MeshFilter>().sharedMesh = Quad();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = pc.mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        /// A quad facing +Z of its object (the piece's yaw points out of the wall), centred, Width x Height.
        static Mesh Quad()
        {
            if (quad != null) return quad;
            float w = Width * 0.5f, h = Height * 0.5f;
            quad = new Mesh { name = "Graffiti quad" };
            quad.vertices = new[] { new Vector3(w, -h, 0f), new Vector3(-w, -h, 0f), new Vector3(-w, h, 0f), new Vector3(w, h, 0f) };
            quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            quad.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            quad.RecalculateBounds();
            return quad;
        }

        static void Load()
        {
            if (pieces != null) return;
            pieces = new List<Piece>();
            var ta = Resources.Load<TextAsset>("Graffiti");
            if (ta == null) return;
            Piece cur = null;
            foreach (var raw in ta.text.Replace("\r", "").Split('\n'))
            {
                var ln = raw.Trim();
                if (ln.Length == 0 || ln.StartsWith("#")) continue;
                if (ln.StartsWith("[") && ln.EndsWith("]")) { cur = new Piece { name = ln.Substring(1, ln.Length - 2).Trim() }; pieces.Add(cur); continue; }
                int eq = ln.IndexOf('='); if (eq < 0 || cur == null) continue;
                string k = ln.Substring(0, eq).Trim().ToLowerInvariant(), v = ln.Substring(eq + 1).Trim();
                if (k == "doodle") cur.doodle = v;
                else if (k == "blush") cur.blush = v;
                else if (k == "text") { var parts = v.Split('|'); for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Trim(); cur.text = parts; }
            }
            pieces.RemoveAll(p => string.IsNullOrEmpty(p.doodle) && (p.text == null || p.text.Length == 0));
        }

        static Texture2D Mask(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var ga = GameAssets.Get();
            if (ga == null || ga.graffitiMasks == null) return null;
            foreach (var t in ga.graffitiMasks) if (t != null && t.name == name) return t;
            return null;
        }

        static Material MakeMaterial(Piece pc)
        {
            var tex = Compose(pc);
            var sh = Shader.Find("DontSayHello/PS1 Lit");
            if (sh == null) return null;
            var m = new Material(sh) { name = "Graffiti " + pc.name };
            m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 1f);
            if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", 0.5f);
            if (m.HasProperty("_AffineAmount")) m.SetFloat("_AffineAmount", 0f);
            // a trace of its own light: fresh paint still reads in a dark alley (the walls around it stay dark)
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", new Color(0.07f, 0.07f, 0.075f));
            m.renderQueue = 2460;   // after the opaque walls (alpha-test queue)
            return m;
        }

        static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
        static float Dither(int x, int y) => (Bayer[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f;

        static Texture2D Compose(Piece pc)
        {
            var rng = new System.Random(pc.name.GetHashCode() & 0x7fffffff ^ 1871);
            var paint = new float[TW * TH]; var blush = new float[TW * TH];
            // doodle (96 px masks) x2 at the top, centred; y = 0 is the bottom row
            int doodleTop = TH - 6, scale = 2;
            int dSize = 0;
            var dm = Mask(pc.doodle); var bm = Mask(pc.blush);
            if (dm != null)
            {
                dSize = dm.width * scale;
                int x0 = (TW - dSize) / 2, y0 = doodleTop - dm.height * scale;
                Stamp(paint, dm, x0, y0, scale);
                if (bm != null) Stamp(blush, bm, x0, y0, scale);
            }
            // text: rows of letters under the doodle, each letter tilted and bounced a little, 4 px per font pixel
            if (pc.text != null)
            {
                int s = pc.text.Length > 2 ? 3 : 4, lineH = PixelFont.MtRows * s + 4;
                int top = (dm != null ? doodleTop - dm.height * scale : TH - 8) - 6;
                var drips = new List<(int x, int y)>();
                for (int li = 0; li < pc.text.Length; li++)
                {
                    string line = pc.text[li];
                    int lw = PixelFont.Width(line) * s;
                    if (lw > TW - 8) { s = Mathf.Max(2, (TW - 8) / Mathf.Max(1, PixelFont.Width(line))); lw = PixelFont.Width(line) * s; }
                    int x = (TW - lw) / 2 + rng.Next(-6, 7), yTop = top - li * lineH;
                    foreach (char ch in line)
                    {
                        if (!PixelFont.Glyph(ch, out int gw, out int rows, out string bits)) { x += 4 * s; continue; }
                        float ang = (float)(rng.NextDouble() * 2 - 1) * 9f * Mathf.Deg2Rad, ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                        int bounce = rng.Next(-2, 3);
                        float cx = gw * s * 0.5f, cy = rows * s * 0.5f;
                        for (int gy = 0; gy < rows; gy++)
                            for (int gx = 0; gx < gw; gx++)
                            {
                                if (bits[gy * gw + gx] != '1') continue;
                                for (int sy = 0; sy < s; sy++)
                                    for (int sx = 0; sx < s; sx++)
                                    {
                                        float lx = gx * s + sx - cx, ly = -(gy * s + sy) + cy;
                                        int px = x + Mathf.RoundToInt(cx + lx * ca - ly * sa), py = yTop - Mathf.RoundToInt(cy - (lx * sa + ly * ca)) + bounce;
                                        Set(paint, px, py, 1f);
                                        if (gy == rows - 1 || (gy + 1 < rows && bits[(gy + 1) * gw + gx] != '1')) if (sy == s - 1 && rng.NextDouble() < 0.02) drips.Add((px, py));
                                    }
                            }
                        x += (gw + 1) * s;
                    }
                }
                // a few drips running down from letter bottoms
                for (int i = 0; i < drips.Count && i < 5; i++)
                {
                    var d = drips[rng.Next(drips.Count)];
                    int len = rng.Next(6, 20);
                    for (int k = 1; k <= len; k++) { float a = 1f - k / (float)(len + 2); Set(paint, d.x, d.y - k, a > 0.35f ? 1f : a * 1.6f); if (k < len / 2) Set(paint, d.x + 1, d.y - k, 1f); }
                }
            }
            // overspray: a soft halo around every stroke, dithered (alpha clip turns it into PS1 stipple)
            var halo = Blur(paint, 3);
            var px32 = new Color32[TW * TH];
            for (int y = 0; y < TH; y++)
                for (int x = 0; x < TW; x++)
                {
                    int i = y * TW + x;
                    var c = new Color32(Paint.r, Paint.g, Paint.b, 0);
                    if (paint[i] >= 0.5f) c.a = 255;
                    else if (blush[i] > Dither(x, y) * 0.9f + 0.05f) { c = Blush; c.a = 255; }
                    else if (halo[i] * 0.55f > Dither(x, y) + 0.08f) c.a = 255;
                    px32[i] = c;
                }
            var tex = new Texture2D(TW, TH, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Graffiti " + pc.name };
            tex.SetPixels32(px32);
            tex.Apply(false, true);
            return tex;
        }

        static void Set(float[] a, int x, int y, float v) { if (x >= 0 && y >= 0 && x < TW && y < TH) a[y * TW + x] = Mathf.Max(a[y * TW + x], v); }

        static void Stamp(float[] dst, Texture2D mask, int x0, int y0, int scale)
        {
            Color32[] src;
            try { src = mask.GetPixels32(); } catch { return; }   // not readable: GameAssetsBuilder imports them readable
            int w = mask.width, h = mask.height;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float v = src[y * w + x].r / 255f;
                    if (v <= 0f) continue;
                    for (int sy = 0; sy < scale; sy++) for (int sx = 0; sx < scale; sx++) Set(dst, x0 + x * scale + sx, y0 + y * scale + sy, v);
                }
        }

        static float[] Blur(float[] a, int r)
        {
            var tmp = new float[a.Length]; var o = new float[a.Length];
            for (int y = 0; y < TH; y++)
                for (int x = 0; x < TW; x++)
                {
                    float s = 0; int n = 0;
                    for (int k = -r; k <= r; k++) { int xx = x + k; if (xx < 0 || xx >= TW) continue; s += a[y * TW + xx]; n++; }
                    tmp[y * TW + x] = s / n;
                }
            for (int y = 0; y < TH; y++)
                for (int x = 0; x < TW; x++)
                {
                    float s = 0; int n = 0;
                    for (int k = -r; k <= r; k++) { int yy = y + k; if (yy < 0 || yy >= TH) continue; s += tmp[yy * TW + x]; n++; }
                    o[y * TW + x] = s / n;
                }
            return o;
        }
    }
}
