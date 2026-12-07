using UnityEngine;

namespace DontSayHello
{
    /// Generates placeholder "shadow person" frames: a featureless human silhouette (alpha mask with a
    /// soft rim that the shadow shader turns into flickering edges). 64x128 px = 1 x 2 m.
    public static class StalkerSprites
    {
        public enum Pose { Idle, Walk, Run }

        public const int W = 64, H = 128;

        public static Texture2D[] MakeSet(Pose pose)
        {
            int n = pose == Pose.Idle ? 2 : 4;
            var set = new Texture2D[n];
            for (int i = 0; i < n; i++) set[i] = Make(pose, i, n);
            return set;
        }

        public static Texture2D Make(Pose pose, int frame, int frameCount)
        {
            var a = new float[W * H];
            float phase = frame / (float)frameCount * Mathf.PI * 2f;

            float sway = 0f, bob = 0f, lift = 0f, armSwing = 0f, headDrop = 0f;
            bool armsBent = false;
            switch (pose)
            {
                case Pose.Idle: sway = frame == 0 ? 0f : 0.8f; break;
                case Pose.Walk: bob = Mathf.Abs(Mathf.Sin(phase)) * 1.5f; lift = 7f; armSwing = 2.5f; break;
                case Pose.Run: bob = Mathf.Abs(Mathf.Sin(phase)) * 3f; lift = 15f; armSwing = 5f; headDrop = 3f; armsBent = true; break;
            }

            float cx = 32f + sway;
            float hip = 62f + bob, shoulder = 101f + bob - headDrop * 0.5f;

            // Legs (seen from behind: the lifted foot looks shorter)
            float liftL = Mathf.Max(0f, Mathf.Sin(phase)) * lift;
            float liftR = Mathf.Max(0f, Mathf.Sin(phase + Mathf.PI)) * lift;
            Capsule(a, 27f + sway * 0.3f, hip, 27.5f, 2f + liftL, 4.6f, 3.4f);
            Capsule(a, 37f + sway * 0.3f, hip, 36.5f, 2f + liftR, 4.6f, 3.4f);

            // Torso: tapered from shoulders to hips
            for (int y = (int)hip - 2; y <= (int)shoulder + 2; y++)
            {
                float t = Mathf.InverseLerp(hip - 2, shoulder + 2, y);
                float half = Mathf.Lerp(11f, 15.5f, Mathf.SmoothStep(0f, 1f, t));
                if (y > shoulder - 2) half -= (y - (shoulder - 2)) * 1.8f; // rounded shoulders
                Fill(a, cx - half, cx + half, y);
            }

            // Neck + bowed head
            Capsule(a, cx, shoulder, cx, shoulder + 6f, 3.2f, 3.2f);
            Ellipse(a, cx, shoulder + 13f - headDrop, 7f, 8.5f);

            // Arms hanging (walk/run swing)
            float swingL = Mathf.Sin(phase) * armSwing, swingR = -swingL;
            if (armsBent)
            {
                Capsule(a, cx - 14f, shoulder - 3f, cx - 18f, shoulder - 22f + swingL, 3.4f, 3f);
                Capsule(a, cx - 18f, shoulder - 22f + swingL, cx - 13f, shoulder - 32f + swingL * 1.5f, 3f, 2.8f);
                Capsule(a, cx + 14f, shoulder - 3f, cx + 18f, shoulder - 22f + swingR, 3.4f, 3f);
                Capsule(a, cx + 18f, shoulder - 22f + swingR, cx + 13f, shoulder - 32f + swingR * 1.5f, 3f, 2.8f);
            }
            else
            {
                Capsule(a, cx - 14.5f, shoulder - 3f, cx - 17f + swingL * 0.3f, shoulder - 42f + Mathf.Abs(swingL), 3.6f, 2.8f);
                Capsule(a, cx + 14.5f, shoulder - 3f, cx + 17f + swingR * 0.3f, shoulder - 42f + Mathf.Abs(swingR), 3.6f, 2.8f);
            }

            // Soft rim (two box blurs) for the shader's flickering edge
            a = Blur(Blur(a));

            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = $"Shadow_{pose}_{frame}"
            };
            var px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, (byte)(Mathf.Clamp01(a[i]) * 255));
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        static void Fill(float[] a, float x0, float x1, int y)
        {
            if (y < 0 || y >= H) return;
            for (int x = Mathf.Max(0, Mathf.RoundToInt(x0)); x <= Mathf.Min(W - 1, Mathf.RoundToInt(x1)); x++) a[y * W + x] = 1f;
        }

        static void Ellipse(float[] a, float cx, float cy, float rx, float ry)
        {
            for (int y = (int)(cy - ry) - 1; y <= (int)(cy + ry) + 1; y++)
                for (int x = (int)(cx - rx) - 1; x <= (int)(cx + rx) + 1; x++)
                {
                    if (x < 0 || y < 0 || x >= W || y >= H) continue;
                    float dx = (x - cx) / rx, dy = (y - cy) / ry;
                    if (dx * dx + dy * dy <= 1f) a[y * W + x] = 1f;
                }
        }

        /// Thick line with radius r0 at the start and r1 at the end.
        static void Capsule(float[] a, float x0, float y0, float x1, float y1, float r0, float r1)
        {
            var p0 = new Vector2(x0, y0); var p1 = new Vector2(x1, y1);
            float rmax = Mathf.Max(r0, r1);
            int minX = (int)(Mathf.Min(x0, x1) - rmax) - 1, maxX = (int)(Mathf.Max(x0, x1) + rmax) + 1;
            int minY = (int)(Mathf.Min(y0, y1) - rmax) - 1, maxY = (int)(Mathf.Max(y0, y1) + rmax) + 1;
            Vector2 d = p1 - p0; float len2 = Mathf.Max(d.sqrMagnitude, 1e-4f);
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    if (x < 0 || y < 0 || x >= W || y >= H) continue;
                    var p = new Vector2(x, y);
                    float t = Mathf.Clamp01(Vector2.Dot(p - p0, d) / len2);
                    float r = Mathf.Lerp(r0, r1, t);
                    if ((p - (p0 + d * t)).sqrMagnitude <= r * r) a[y * W + x] = 1f;
                }
        }

        static float[] Blur(float[] a)
        {
            var b = new float[a.Length];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float s = 0f; int c = 0;
                    for (int j = -1; j <= 1; j++)
                        for (int i = -1; i <= 1; i++)
                        {
                            int xx = x + i, yy = y + j;
                            if (xx < 0 || yy < 0 || xx >= W || yy >= H) { c++; continue; }
                            s += a[yy * W + xx]; c++;
                        }
                    b[y * W + x] = s / c;
                }
            return b;
        }
    }
}
