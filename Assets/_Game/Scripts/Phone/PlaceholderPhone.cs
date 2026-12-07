using UnityEngine;

namespace DontSayHello
{
    /// Generates a crude pixel-art left hand holding a late-2010s Android phone (84x128 px).
    public static class PlaceholderPhone
    {
        const int W = 84, H = 128;
        static readonly Color32 Skin = new Color32(214, 160, 128, 255);
        static readonly Color32 SkinDark = new Color32(150, 98, 78, 255);
        static readonly Color32 Sleeve = new Color32(38, 40, 52, 255);
        static readonly Color32 Body = new Color32(26, 26, 30, 255);
        static readonly Color32 Rim = new Color32(70, 70, 78, 255);
        static readonly Color32 Lens = new Color32(10, 10, 14, 255);

        public static Sprite Make(out RectInt screen)
        {
            var px = new Color32[W * H];
            screen = new RectInt(16, 26, 52, 92);

            // Sleeve + wrist coming in from the bottom-left
            Ellipse(px, 6, -6, 22, 16, Sleeve);
            // Palm behind the phone's lower half
            Ellipse(px, 24, 14, 22, 18, SkinDark);
            Ellipse(px, 24, 15, 21, 17, Skin);

            // Phone body with rounded corners, thin lighter rim
            RoundRect(px, 13, 18, 58, 110, 5, Rim);
            RoundRect(px, 14, 19, 56, 108, 4, Body);
            // Earpiece + front camera
            Rect(px, 36, 122, 12, 1, Rim);
            Rect(px, 52, 122, 2, 2, Lens);

            // Fingers wrapping the right edge
            for (int i = 0; i < 3; i++)
            {
                int y = 44 + i * 17;
                Ellipse(px, 73, y, 6, 7, SkinDark);
                Ellipse(px, 73, y + 1, 5, 6, Skin);
            }
            // Thumb on the left edge
            Ellipse(px, 12, 54, 6, 11, SkinDark);
            Ellipse(px, 12, 55, 5, 10, Skin);

            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "PhoneHand" };
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, W, H), Vector2.zero, 32f);
        }

        static void Set(Color32[] px, int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            px[y * W + x] = c;
        }

        static void Rect(Color32[] px, int x, int y, int w, int h, Color32 c)
        {
            for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) Set(px, i, j, c);
        }

        static void RoundRect(Color32[] px, int x, int y, int w, int h, int r, Color32 c)
        {
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int dx = i < r ? r - i : i >= w - r ? i - (w - r - 1) : 0;
                    int dy = j < r ? r - j : j >= h - r ? j - (h - r - 1) : 0;
                    if (dx * dx + dy * dy <= r * r) Set(px, x + i, y + j, c);
                }
        }

        static void Ellipse(Color32[] px, int cx, int cy, int rx, int ry, Color32 c)
        {
            for (int j = -ry; j <= ry; j++)
                for (int i = -rx; i <= rx; i++)
                    if (i * i / (float)(rx * rx) + j * j / (float)(ry * ry) <= 1f) Set(px, cx + i, cy + j, c);
        }
    }
}
