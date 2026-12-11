using UnityEngine;

namespace DontSayHello
{
    /// The pixel icons of the Start Game page: the difficulty faces (Restless, Insomniac; Incubus is Alexander's head
    /// sprite with photo eyes) and the town sizes. Pixel maps: '#' light, 'k' dark (faces) / dim windows (towns),
    /// '+' grey fill, '.' empty; every painted pixel gets a 1-px dark outline (8-neighbour). Point-filtered, shown at
    /// whole-pixel scale.
    public static class MenuIcons
    {
        static readonly string[][] Faces =
        {
            new[] {   // Restless: heavy, drooping lids
                ".......#######.......",
                ".....###########.....",
                "....#############....",
                "...###############...",
                "..#################..",
                ".###################.",
                ".###################.",
                "#####################",
                "##kkkkkk#####kkkkkk##",
                "###kkkk#######kkkk###",
                "####kk#########kk####",
                "#####################",
                "#####################",
                "#####################",
                "#####################",
                ".###################.",
                ".###################.",
                "..#################..",
                "...###############...",
                "....#############....",
                ".....###########.....",
            },
            new[] {   // Insomniac: wide-open eyes, dark rings
                ".......#######.......",
                ".....###########.....",
                "....#############....",
                "...###############...",
                "..#################..",
                ".###################.",
                ".##kkkkk#####kkkkk##.",
                "##k#####k###k#####k##",
                "##k##kk#k###k#kk##k##",
                "##k##kk#k###k#kk##k##",
                "##k#####k###k#####k##",
                "###kkkkk#####kkkkk###",
                "##+++++#######+++++##",
                "###+++#########+++###",
                "#####################",
                ".###################.",
                ".###################.",
                "..#################..",
                "...###############...",
                "....#############....",
                ".....###########.....",
            },
        };

        static readonly string[][] Towns =
        {
            new[] {   // Small: one house
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                ".............#.............",
                "............###............",
                "...........#####...........",
                "..........#######..........",
                "..........#######..........",
                "..........#######..........",
                "..........#k#k#k#..........",
                "..........#######..........",
                "..........#######..........",
                "..........#k#k#k#..........",
                "..........#######..........",
                "..........#######..........",
            },
            new[] {   // Medium
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                ".................#.........",
                "................###........",
                "...............#####.......",
                ".........#....#######......",
                "........###...#######......",
                ".......#####..#######......",
                "......#######.#k#k#k#......",
                "......#######.#######......",
                "......#######.#######......",
                "......#k#k#k#.#k#k#k#......",
                "......#######.#######......",
                "......#######.#######......",
                "......#k#k#k#.#k#k#k#......",
                "......#######.#######......",
                "......#######.#######......",
            },
            new[] {   // Big
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "...........................",
                "..........#######..........",
                "..........#######...##.....",
                ".....##...#k#k#k#..####....",
                "....####..#######.######...",
                "...######.#######.######...",
                "...######.#k#k#k#.######...",
                "...######.#######.#k#k##...",
                "...#k#k##.#######.######...",
                "...######.#k#k#k#.######...",
                "...######.#######.#k#k##...",
                "...#k#k##.#######.######...",
                "...######.#k#k#k#.######...",
                "...######.#######.#k#k##...",
                "...######.#######.######...",
            },
            new[] {   // Giant
                "...........................",
                "...........................",
                "...........................",
                ".............#####.........",
                ".............#####.........",
                ".............#k#k#.........",
                ".............#####.........",
                ".............#####...##....",
                ".............#k#k#..####...",
                "...#...#####.#####.######..",
                "..###..#####.#####.######..",
                ".#####.#k#k#.#k#k#.######..",
                ".#####.#####.#####.#k#k##..",
                ".#####.#####.#####.######..",
                ".#k#k#.#k#k#.#k#k#.######..",
                ".#####.#####.#####.#k#k##..",
                ".#####.#####.#####.######..",
                ".#k#k#.#k#k#.#k#k#.######..",
                ".#####.#####.#####.#k#k##..",
                ".#####.#####.#####.######..",
                ".#####.#####.#####.######..",
            },
            new[] {   // Gargantuan
                "...........................",
                ".......#...####............",
                ".......#...####............",
                ".......#...#k##............",
                ".......#...####.......#####",
                ".......#...####...#...#####",
                ".....#####.#k##..###..#k#k#",
                ".....#####.####.#####.#####",
                ".....#k#k#.####.#####.#####",
                ".....#####.#k##.#####.#k#k#",
                ".....#####.####.#k#k#.#####",
                "####.#k#k#.####.#####.#####",
                "####.#####.#k##.#####.#k#k#",
                "#k##.#####.####.#k#k#.#####",
                "####.#k#k#.####.#####.#####",
                "####.#####.#k##.#####.#k#k#",
                "#k##.#####.####.#k#k#.#####",
                "####.#k#k#.####.#####.#####",
                "####.#####.#k##.#####.#k#k#",
                "#k##.#####.####.#k#k#.#####",
                "####.#####.####.#####.#####",
            },
        };

        static readonly Color Lit = new Color(225f / 255f, 226f / 255f, 230f / 255f);
        static readonly Color Dark = new Color(10f / 255f, 10f / 255f, 12f / 255f);
        static readonly Color Dim = new Color(58f / 255f, 58f / 255f, 62f / 255f);
        static readonly Color Fill = new Color(150f / 255f, 152f / 255f, 160f / 255f);
        static readonly Texture2D[] faceCache = new Texture2D[2], townCache = new Texture2D[5];
        static Texture2D fadedEye;

        /// Restless / Insomniac face with its outline (map size + 2 px each way). Incubus has no map: see DrawFace.
        static Texture2D Face(int i) => faceCache[i] != null ? faceCache[i] : faceCache[i] = Bake(Faces[i], Dark, "Difficulty " + (Difficulty.Level)i);

        /// The town for a map size (0 Small .. 4 Gargantuan): Alexander's isometric sprite (Sprites/Menu/size_iso_*,
        /// 9x19 up to 36x48: they grow on purpose), or the older 29 x 23 pixel map if the sprite is missing.
        public static Texture2D Town(int size)
        {
            var ga = GameAssets.Get();
            if (ga != null && ga.sizeIcons != null && size < ga.sizeIcons.Length && ga.sizeIcons[size] != null) return ga.sizeIcons[size];
            return townCache[size] != null ? townCache[size] : townCache[size] = Bake(Towns[size], Dim, "Town " + size);
        }

        /// The tallest / widest town (all five share one scale, so this one decides it).
        public static Vector2Int TownMax()
        {
            var m = Vector2Int.zero;
            for (int i = 0; i < 5; i++) { var t = Town(i); m = Vector2Int.Max(m, new Vector2Int(t.width, t.height)); }
            return m;
        }

        /// Height in icon pixels of the face, for lining the cards up (Incubus is taller: horns).
        public static int FaceHeight(Difficulty.Level l)
        {
            if (l == Difficulty.Level.Incubus && GameAssets.Get() != null && GameAssets.Get().incubusHead != null) return GameAssets.Get().incubusHead.height;
            return Faces[l == Difficulty.Level.Incubus ? 1 : (int)l].Length + 2;
        }

        /// Draws the face with its bottom-centre at (cx, bottom), k screen pixels per icon pixel.
        public static void DrawFace(Difficulty.Level l, float cx, float bottom, int k)
        {
            var ga = GameAssets.Get();
            Texture2D head = l == Difficulty.Level.Incubus && ga != null ? ga.incubusHead : null;
            if (head == null)
            {
                var t = Face(l == Difficulty.Level.Incubus ? 1 : (int)l);
                GUI.DrawTexture(new Rect(Mathf.Round(cx - t.width * k * 0.5f), Mathf.Round(bottom - t.height * k), t.width * k, t.height * k), t);
                return;
            }
            // his head sprite as it is, pixel for pixel...
            var hr = new Rect(Mathf.Round(cx - head.width * k * 0.5f), Mathf.Round(bottom - head.height * k), head.width * k, head.height * k);
            GUI.DrawTexture(hr, head);
            // ...and the photo eyes on top at full screen resolution: 7.0 x 4.5 icon px each, centred on row 15 from the
            // top, 0.8 icon px either side of the centre line (x = 11.5 on the 23-px head)
            const float EyeW = 7.0f, EyeH = 4.5f, Inner = 0.8f, Row = 15f, Mid = 11.5f;
            float y = hr.y + (Row - EyeH * 0.5f) * k, w = EyeW * k, h = EyeH * k;
            var left = new Rect(hr.x + (Mid - Inner - EyeW) * k, y, w, h);
            var right = new Rect(hr.x + (Mid + Inner) * k, y, w, h);
            var anim = Difficulty.Current == Difficulty.Level.Incubus ? Faded(ga.incubusEyeAnim, AnimCols, AnimRows, ref fadedAnim, "Incubus eye anim (faded)") : null;
            if (anim != null)
            {
                // picked: the eye film loops at 20 fps, the same frame in both spots and NOT mirrored, so both look the same way
                int f = (int)(Time.unscaledTime / AnimFrame) % (AnimCols * AnimRows);
                var uv = new Rect((f % AnimCols) / (float)AnimCols, 1f - (f / AnimCols + 1) / (float)AnimRows, 1f / AnimCols, 1f / AnimRows);
                GUI.DrawTextureWithTexCoords(left, anim, uv);
                GUI.DrawTextureWithTexCoords(right, anim, uv);
                return;
            }
            var eye = Faded(ga.incubusEye, 1, 1, ref fadedEye, "Incubus eye (faded)");
            if (eye == null) return;
            GUI.DrawTexture(left, eye);
            GUI.DrawTextureWithTexCoords(right, eye, new Rect(1f, 0f, -1f, 1f));   // the right one mirrored
        }

        // Sprites/Menu/incubus_eye_anim.png: 64 frames of the eye film (from Source/incubus_eye_anim.gif), 8 x 8, top-left first
        const int AnimCols = 8, AnimRows = 8;
        const float AnimFrame = 0.05f;
        static Texture2D fadedAnim;

        /// The eye photo (or every frame of a cols x rows sheet) as grey + an elliptical alpha that fades it softly into
        /// the black head. With mips: it is drawn a lot smaller than the photo (the faded cell edges keep frames apart).
        static Texture2D Faded(Texture2D src, int cols, int rows, ref Texture2D cache, string name)
        {
            if (cache != null || src == null || !src.isReadable) return cache;
            int w = src.width, h = src.height, cw = w / cols, ch = h / rows;
            var s = src.GetPixels32();
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int cx = x % cw, cy = y % ch;
                    float dx = (cx + 0.5f) / cw * 2f - 1f, dy = (cy + 0.5f) / ch * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = x >= cols * cw || y >= rows * ch ? 0f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.62f, 1f, r));
                    var c = s[y * w + x];
                    byte g = (byte)Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    px[y * w + x] = new Color32(g, g, g, (byte)Mathf.RoundToInt(a * 255f));
                }
            cache = new Texture2D(w, h, TextureFormat.RGBA32, true) { filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, name = name };
            cache.SetPixels32(px);
            cache.Apply(true, true);
            return cache;
        }

        static Texture2D Bake(string[] map, Color dark, string name)
        {
            int h = map.Length, w = map[0].Length;
            var tex = new Texture2D(w + 2, h + 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = name };
            var px = new Color[(w + 2) * (h + 2)];
            bool Painted(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && map[y][x] != '.';
            for (int y = -1; y <= h; y++)
                for (int x = -1; x <= w; x++)
                {
                    Color c = Color.clear;
                    if (Painted(x, y)) c = map[y][x] == '#' ? Lit : map[y][x] == '+' ? Fill : dark;
                    else
                        for (int dy = -1; dy <= 1 && c.a == 0f; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                if (Painted(x + dx, y + dy)) { c = Dark; break; }
                    // texture rows go bottom-up, the map top-down
                    px[(h - y) * (w + 2) + (x + 1)] = c;
                }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
