using UnityEngine;

namespace DontSayHello
{
    /// Generates crude 64x64 pixel-art hand frames so the viewmodel works before real art exists.
    public static class PlaceholderHands
    {
        public enum Pose { Idle, Lighter, Drag, Exhale }

        const int S = 64;
        static readonly Color Skin = new Color32(214, 160, 128, 255);
        static readonly Color SkinDark = new Color32(150, 98, 78, 255);
        static readonly Color Sleeve = new Color32(38, 40, 52, 255);
        static readonly Color SleeveDark = new Color32(22, 22, 30, 255);
        static readonly Color Paper = new Color32(235, 232, 220, 255);
        static readonly Color Filter = new Color32(196, 128, 60, 255);
        static readonly Color LighterBody = new Color32(170, 30, 30, 255);
        static readonly Color Metal = new Color32(180, 180, 190, 255);
        static readonly Color Smoke = new Color(0.75f, 0.75f, 0.8f, 0.55f);

        public static Sprite Make(Pose pose, int frame)
        {
            var px = new Color[S * S];
            // Sleeve coming in from the bottom right
            Rect(px, 30, 0, 30, 18, Sleeve);
            Rect(px, 30, 0, 3, 18, SleeveDark);
            // Hand (fist)
            Ellipse(px, 40, 24, 13, 10, SkinDark);
            Ellipse(px, 40, 25, 12, 9, Skin);
            // Knuckle lines
            for (int i = 0; i < 3; i++) Rect(px, 32 + i * 6, 30, 1, 3, SkinDark);
            // Thumb
            Ellipse(px, 29, 26, 5, 4, SkinDark);
            Ellipse(px, 29, 27, 4, 3, Skin);

            switch (pose)
            {
                case Pose.Idle:
                    Cigarette(px, 26, 33, 0f);
                    break;
                case Pose.Lighter:
                    Rect(px, 22, 30, 7, 11, LighterBody);
                    Rect(px, 22, 41, 7, 2, Metal);
                    // flickering flame
                    int h = frame == 0 ? 7 : 5;
                    Ellipse(px, 25, 46 + (frame == 0 ? 1 : 0), 2, h / 2 + 1, new Color(1f, 0.6f, 0.1f));
                    Ellipse(px, 25, 46, 1, h / 2, new Color(1f, 0.95f, 0.6f));
                    Cigarette(px, 18, 50, 0.6f);
                    break;
                case Pose.Drag:
                    Cigarette(px, 24, 35, 0.4f + frame * 0.3f);
                    break;
                case Pose.Exhale:
                    Cigarette(px, 26, 33, 0.3f);
                    // drifting smoke puffs
                    float t = frame / 2f;
                    Ellipse(px, 20 - frame * 2, 44 + frame * 5, 4 + frame, 3 + frame, Smoke);
                    Ellipse(px, 14 - frame * 3, 50 + frame * 4, 3 + frame, 3, Smoke * new Color(1, 1, 1, 1f - t * 0.5f));
                    break;
            }

            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = $"Hand_{pose}_{frame}"
            };
            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0f), 32f);
        }

        // Diagonal cigarette held between fingers; ember brightness 0-1.
        static void Cigarette(Color[] px, int x, int y, float ember)
        {
            for (int i = 0; i < 12; i++)
            {
                int cx = x + 10 - i, cy = y - 5 + i / 2;
                Color c = i < 3 ? Filter : Paper;
                Set(px, cx, cy, c); Set(px, cx, cy + 1, c);
            }
            int ex = x - 2, ey = y + 1;
            Color emberCol = Color.Lerp(new Color(0.35f, 0.1f, 0.05f), new Color(1f, 0.55f, 0.1f), ember);
            Set(px, ex, ey, emberCol); Set(px, ex, ey + 1, emberCol);
            if (ember > 0.5f)
            {
                var glow = new Color(1f, 0.4f, 0.05f, (ember - 0.5f));
                Blend(px, ex - 1, ey, glow); Blend(px, ex, ey + 2, glow); Blend(px, ex - 1, ey + 1, glow); Blend(px, ex, ey - 1, glow);
            }
        }

        static void Set(Color[] px, int x, int y, Color c)
        {
            if (x < 0 || y < 0 || x >= S || y >= S) return;
            px[y * S + x] = c;
        }

        static void Blend(Color[] px, int x, int y, Color c)
        {
            if (x < 0 || y < 0 || x >= S || y >= S) return;
            var d = px[y * S + x];
            px[y * S + x] = new Color(Mathf.Lerp(d.r, c.r, c.a), Mathf.Lerp(d.g, c.g, c.a), Mathf.Lerp(d.b, c.b, c.a), Mathf.Max(d.a, c.a));
        }

        static void Rect(Color[] px, int x, int y, int w, int h, Color c)
        {
            for (int j = y; j < y + h; j++)
                for (int i = x; i < x + w; i++) Set(px, i, j, c);
        }

        static void Ellipse(Color[] px, int cx, int cy, int rx, int ry, Color c)
        {
            for (int j = -ry; j <= ry; j++)
                for (int i = -rx; i <= rx; i++)
                    if ((i * i) / (float)(rx * rx + 0.01f) + (j * j) / (float)(ry * ry + 0.01f) <= 1f)
                    {
                        if (c.a < 1f) Blend(px, cx + i, cy + j, c); else Set(px, cx + i, cy + j, c);
                    }
        }
    }
}
