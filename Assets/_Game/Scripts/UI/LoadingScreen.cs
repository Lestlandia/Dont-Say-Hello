using UnityEngine;

namespace DontSayHello
{
    /// Town loading screen (IMGUI, drawn in code): black screen, the status line in the game font, a thin grey progress
    /// bar with a percentage under it, and the seed line. When the town is ready (waitKey) the bar is full and the status
    /// reads "Press any key to begin" without the animated dots. Sizes follow MenuGUI.U (720p = 1), so 720p and 1440p
    /// ultrawide look the same; the bar width is capped so it does not stretch across an ultrawide screen.
    public static class LoadingScreen
    {
        static Texture2D white;
        static GUIStyle status, pct;

        static readonly Color Ink = new Color(0.8f, 0.8f, 0.8f);     // today's status colour
        static readonly Color Dim = new Color(0.45f, 0.45f, 0.45f);  // MenuGUI.Small grey
        static readonly Color Track = new Color(0.18f, 0.18f, 0.18f);

        public static void Draw(string status, float progress01, bool waitKey) => Draw(status, progress01, waitKey, null, null);

        /// seedLine / warning: optional grey lines under the bar (today: "Seed ..." and the seed warning).
        public static void Draw(string statusText, float progress01, bool waitKey, string seedLine, string warning)
        {
            GUI.depth = -1000;
            MenuGUI.Black();
            float u = MenuGUI.U;
            int px = Mathf.Max(1, Mathf.RoundToInt(u));   // one "pixel" of the pixel font at this resolution
            Styles(u);

            float p = waitKey ? 1f : Mathf.Clamp01(float.IsNaN(progress01) ? 0f : progress01);
            float cy = Screen.height * 0.45f;

            // status line (animated dots while loading, as before)
            string s = statusText ?? "";
            if (!waitKey) s += new string('.', (int)(Time.unscaledTime * 2f) % 4);
            GUI.Label(new Rect(0, cy - 26f * u, Screen.width, 40f * u), s, status);

            // progress bar: thin track, filled part, both snapped to whole pixels
            float bw = Mathf.Round(Mathf.Min(Screen.width * 0.5f, 420f * u)), bh = 3 * px;
            float bx = Mathf.Round((Screen.width - bw) * 0.5f), by = Mathf.Round(cy + 24f * u);
            Rect(new Rect(bx, by, bw, bh), Track);
            float fw = Mathf.Round(bw * p);
            if (fw > 0f) Rect(new Rect(bx, by, fw, bh), waitKey ? Ink : new Color(0.7f, 0.7f, 0.7f));

            GUI.Label(new Rect(0, by + bh + 6f * u, Screen.width, 24f * u), $"{Mathf.FloorToInt(p * 100f)}%", pct);

            float y = by + bh + 36f * u;
            if (!string.IsNullOrEmpty(seedLine)) { GUI.Label(new Rect(0, y, Screen.width, 24f * u), seedLine, MenuGUI.Small); y += 26f * u; }
            if (!string.IsNullOrEmpty(warning)) GUI.Label(new Rect(0, y, Screen.width, 24f * u), warning, MenuGUI.Small);
        }

        static void Styles(float u)
        {
            int big = Mathf.Max(16, Mathf.RoundToInt(24f * u)), small = Mathf.Max(12, Mathf.RoundToInt(16f * u));
            if (status == null || status.fontSize != big)
                status = new GUIStyle { font = GameAssets.GameFont, fontSize = big, alignment = TextAnchor.MiddleCenter, normal = { textColor = Ink } };
            if (pct == null || pct.fontSize != small)
                pct = new GUIStyle { font = GameAssets.GameFont, fontSize = small, alignment = TextAnchor.MiddleCenter, normal = { textColor = Dim } };
        }

        static void Rect(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = old;
        }
    }
}
