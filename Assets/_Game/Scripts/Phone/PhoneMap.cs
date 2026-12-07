using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    /// Draws the phone's dark-mode map app into a small point-filtered texture: streets, a blue route,
    /// the destination pin, the player's dot with heading arrow (heading-up map), a 01:xx clock, battery,
    /// distance left and a "Recalculating route" banner. PhoneViewmodel shows this texture.
    /// Stub for now: the route is a straight line from the player to the destination.
    /// Put on the player's Camera (next to PhoneViewmodel).
    public class PhoneMap : MonoBehaviour
    {
        [Header("World")]
        [Tooltip("Whose position/heading the map follows. Empty = PlayerController.Instance.")]
        public Transform player;
        [Tooltip("Where the route leads (shown as a pin).")]
        public Transform destination;
        [Tooltip("Streets as line segments in world XZ: (x0, z0, x1, z1) in metres.")]
        public Vector4[] streets = new Vector4[0];

        [Header("Screen")]
        [Tooltip("Screen texture size in pixels.")]
        public Vector2Int screenSize = new Vector2Int(52, 92);
        [Tooltip("Metres per screen pixel (zoom).")]
        public float metresPerPixel = 1.2f;
        [Tooltip("Redraws per second.")]
        public float refreshRate = 12f;

        [Header("Status bar")]
        [Tooltip("In-game clock start (hours, minutes). Advances one minute per real minute.")]
        public Vector2Int clockStart = new Vector2Int(1, 12);
        [Tooltip("Battery level 0-100.")]
        [Range(0, 100)] public int battery = 23;

        [Header("Low sanity: a second dot behind you")]
        [Tooltip("Below this sanity (0-100) a second dot sometimes flashes on the map just behind you, with a screen glitch and a stinger.")]
        [Range(0f, 100f)] public float ghostSanityBelow = 25f;
        [Tooltip("Seconds between flashes while sanity is low and the phone is up (random between min and max; at 0 sanity half as long).")]
        public float ghostMinInterval = 20f;
        public float ghostMaxInterval = 45f;
        [Tooltip("How far behind you along your path the dot appears (m).")]
        public float ghostBehind = 6f;
        [Tooltip("How long the dot is visible (s); it flickers twice in that time.")]
        public float ghostFlashTime = 0.35f;

        [Header("Debug")]
        [Tooltip("Key that shows the 'Recalculating route' banner for testing (only while the phone is up).")]
        public Key testRecalculateKey = Key.R;

        public Texture2D Texture { get; private set; }
        public bool Recalculating => recalcTimer > 0f;
        public float DistanceLeft { get; private set; }

        Color32[] px;
        float timer, recalcTimer;
        float ghostTimer = -1f, ghostT, crumbTimer;
        readonly System.Collections.Generic.List<Vector3> crumbs = new System.Collections.Generic.List<Vector3>();
        PhoneViewmodel viewmodel;

        static readonly Color32 BG = new Color32(14, 16, 22, 255);
        static readonly Color32 Block = new Color32(22, 25, 33, 255);
        static readonly Color32 Street = new Color32(62, 66, 78, 255);
        static readonly Color32 StreetEdge = new Color32(40, 43, 52, 255);
        // Readable in greyscale: route = bright line with a black outline, pin = white teardrop with a black hole,
        // you = white dot + arrow with a black ring. Streets are mid grey on a near-black background.
        static readonly Color32 Route = new Color32(225, 225, 225, 255);
        static readonly Color32 RouteDark = new Color32(0, 0, 0, 255);
        static readonly Color32 Pin = new Color32(255, 255, 255, 255);
        static readonly Color32 Me = new Color32(255, 255, 255, 255);
        static readonly Color32 Hole = new Color32(0, 0, 0, 255);
        static readonly Color32 White = new Color32(230, 232, 236, 255);
        static readonly Color32 Grey = new Color32(140, 145, 155, 255);
        static readonly Color32 Bar = new Color32(6, 7, 10, 255);
        static readonly Color32 Banner = new Color32(40, 44, 56, 255);

        void Awake()
        {
            Texture = new Texture2D(screenSize.x, screenSize.y, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "PhoneScreen"
            };
            px = new Color32[screenSize.x * screenSize.y];
            viewmodel = GetComponent<PhoneViewmodel>();
        }

        void Start()
        {
            if (player == null && PlayerController.Instance != null) player = PlayerController.Instance.transform;
            Redraw();
        }

        void OnDestroy() { if (Texture != null) Destroy(Texture); }

        /// Show the "Recalculating route" banner (later: called by the real routing when you go off-route).
        public void ShowRecalculating(float seconds = 2.5f) => recalcTimer = seconds;

        void Update()
        {
            recalcTimer -= Time.deltaTime;
            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            bool up = viewmodel == null || viewmodel.IsRaised;
            if (up && kb != null && testRecalculateKey != Key.None && kb[testRecalculateKey].wasPressedThisFrame) ShowRecalculating();

            UpdateGhost(up);

            timer -= Time.deltaTime;
            if ((timer <= 0f || ghostT > 0f) && up) { timer = 1f / Mathf.Max(refreshRate, 1f); Redraw(); }
        }

        void Redraw()
        {
            int w = screenSize.x, h = screenSize.y;
            for (int i = 0; i < px.Length; i++) px[i] = BG;

            // faint block pattern so the map doesn't look empty
            if (player != null)
            {
                for (int y = 12; y < h - 9; y++)
                    for (int x = 0; x < w; x++)
                    {
                        Vector3 wp = ScreenToWorld(x, y);
                        if (Mathf.Repeat(wp.x, 20f) > 3f && Mathf.Repeat(wp.z, 20f) > 3f) px[y * w + x] = Block;
                    }

                foreach (var s in streets)
                {
                    var a = WorldToScreen(new Vector3(s.x, 0, s.y));
                    var b = WorldToScreen(new Vector3(s.z, 0, s.w));
                    Line(a, b, 2, StreetEdge);
                    Line(a, b, 1, Street);
                }

                Vector2 me = MePos();
                if (destination != null)
                {
                    var d = WorldToScreen(destination.position);
                    Line(me, d, 3, RouteDark);
                    DashedLine(me, d, 2, Route, 4, 2);
                    DrawPin(d);
                    Vector3 delta = destination.position - player.position; delta.y = 0f;
                    DistanceLeft = delta.magnitude;
                }
                if (ghostT > 0f && GhostVisible()) DrawDot(WorldToScreen(GhostWorld()), false);
                DrawMe(me);
            }

            // Status bar
            for (int y = h - 8; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = Bar;
            int minutes = clockStart.x * 60 + clockStart.y + (int)(Time.time / 60f);
            string clock = $"{minutes / 60 % 24:00}:{minutes % 60:00}";
            PixelFont.Draw(px, w, h, clock, 2, h - 2, White);
            DrawBattery(w - 11, h - 6);

            // Bottom panel: distance
            for (int y = 0; y < 11; y++) for (int x = 0; x < w; x++) px[y * w + x] = Bar;
            string dist = destination == null ? "NO ROUTE" : DistanceLeft >= 1000f ? $"{DistanceLeft / 1000f:0.0} KM" : $"{Mathf.RoundToInt(DistanceLeft)} M";
            PixelFont.Draw(px, w, h, dist, 2, 7, White);
            if (destination != null) PixelFont.Draw(px, w, h, $"{Mathf.CeilToInt(DistanceLeft / 1.3f / 60f)} MIN", w - 2 - PixelFont.Width("9 MIN"), 7, Grey);

            // Recalculating banner
            if (Recalculating)
            {
                int top = h - 10, bottom = h - 24;
                for (int y = bottom; y <= top; y++) for (int x = 1; x < w - 1; x++) px[y * w + x] = Banner;
                bool blink = ((int)(Time.time * 3f) & 1) == 0;
                PixelFont.Draw(px, w, h, "RECALCULATING", 2, top - 2, White);
                PixelFont.Draw(px, w, h, blink ? "ROUTE..." : "ROUTE", 2, top - 8, Grey);
            }

            Texture.SetPixels32(px);
            Texture.Apply(false);
        }

        // ---------- projection (heading-up: the player's facing is screen-up) ----------

        Vector2 MePos() => new Vector2(screenSize.x / 2f, 30f);

        Vector2 WorldToScreen(Vector3 wp)
        {
            Vector3 rel = wp - player.position;
            Vector3 fwd = player.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            return MePos() + new Vector2(Vector3.Dot(rel, right), Vector3.Dot(rel, fwd)) / metresPerPixel;
        }

        Vector3 ScreenToWorld(int x, int y)
        {
            Vector2 d = (new Vector2(x, y) - MePos()) * metresPerPixel;
            Vector3 fwd = player.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            return player.position + right * d.x + fwd * d.y;
        }

        // ---------- drawing ----------

        void Set(int x, int y, Color32 c)
        {
            if (x < 0 || y < 11 || x >= screenSize.x || y >= screenSize.y - 8) return; // keep map out of the bars
            px[y * screenSize.x + x] = c;
        }

        void Line(Vector2 a, Vector2 b, int radius, Color32 c)
        {
            float len = Vector2.Distance(a, b);
            int steps = Mathf.Max(1, Mathf.CeilToInt(len));
            if (steps > 2000) steps = 2000;
            for (int i = 0; i <= steps; i++)
            {
                Vector2 p = Vector2.Lerp(a, b, i / (float)steps);
                int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
                for (int y = -radius + 1; y < radius; y++)
                    for (int x = -radius + 1; x < radius; x++) Set(cx + x, cy + y, c);
            }
        }

        void DashedLine(Vector2 a, Vector2 b, int radius, Color32 c, int on, int off)
        {
            float len = Vector2.Distance(a, b);
            int steps = Mathf.Min(2000, Mathf.Max(1, Mathf.CeilToInt(len)));
            for (int i = 0; i <= steps; i++)
            {
                if (i % (on + off) >= on) continue;
                Vector2 p = Vector2.Lerp(a, b, i / (float)steps);
                int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
                for (int y = -radius + 1; y < radius; y++)
                    for (int x = -radius + 1; x < radius; x++) Set(cx + x, cy + y, c);
            }
        }

        // ---------- the second dot ----------

        void UpdateGhost(bool phoneUp)
        {
            if (player == null) return;
            // breadcrumb trail of where you walked (newest last)
            crumbTimer -= Time.deltaTime;
            if (crumbTimer <= 0f)
            {
                crumbTimer = 0.25f;
                if (crumbs.Count == 0 || Vector3.Distance(crumbs[crumbs.Count - 1], player.position) > 0.3f) crumbs.Add(player.position);
                if (crumbs.Count > 80) crumbs.RemoveAt(0);
            }
            if (ghostT > 0f) ghostT -= Time.deltaTime;

            var san = player.GetComponent<Sanity>();
            bool low = san != null && san.Value < ghostSanityBelow;
            if (!low) { ghostTimer = -1f; return; }
            if (ghostTimer < 0f) ghostTimer = NextGhostDelay(san);
            if (!phoneUp) return;                   // only counts down while you can see the map
            ghostTimer -= Time.deltaTime;
            if (ghostTimer <= 0f) { TriggerGhost(); ghostTimer = NextGhostDelay(san); }
        }

        float NextGhostDelay(Sanity san) =>
            Random.Range(ghostMinInterval, ghostMaxInterval) * Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(san.Value / Mathf.Max(1f, ghostSanityBelow)));

        /// Flash the second dot now, with a screen glitch and a stinger (also the console command "gpsghost").
        public void TriggerGhost()
        {
            ghostT = ghostFlashTime;
            var g = FindAnyObjectByType<SanityGlitch>();
            if (g != null) g.Burst(0.45f, 0.9f);
            if (StalkerAI.Instance != null) StalkerAI.Instance.PlayStinger();
            HUD.Log("Phone: second dot");
        }

        /// two quick flickers within the flash time
        bool GhostVisible()
        {
            float k = 1f - ghostT / Mathf.Max(0.01f, ghostFlashTime);
            return k < 0.3f || (k > 0.5f && k < 0.85f);
        }

        /// A point `ghostBehind` metres back along your recent path.
        Vector3 GhostWorld()
        {
            float need = ghostBehind;
            Vector3 prev = player.position;
            for (int i = crumbs.Count - 1; i >= 0; i--)
            {
                float d = Vector3.Distance(prev, crumbs[i]);
                if (d >= need) return Vector3.Lerp(prev, crumbs[i], need / Mathf.Max(d, 1e-4f));
                need -= d; prev = crumbs[i];
            }
            Vector3 back = -player.forward; back.y = 0f;
            return prev + back.normalized * need;
        }

        void DrawMe(Vector2 p) => DrawDot(p, true);

        /// The "you" dot (white with a black ring); the second dot looks the same but has no heading arrow.
        void DrawDot(Vector2 p, bool arrow)
        {
            int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
            for (int y = -3; y <= 3; y++)
                for (int x = -3; x <= 3; x++)
                    if (x * x + y * y <= 10) Set(cx + x, cy + y, Hole); // black ring
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                    if (x * x + y * y <= 5) Set(cx + x, cy + y, Me);
            if (!arrow) return;
            // heading arrow (always up)
            for (int i = 0; i < 3; i++)
                for (int x = -i; x <= i; x++) Set(cx + x, cy + 6 - i, Me);
        }

        void DrawPin(Vector2 p)
        {
            int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
            // clamp to the map edge so the pin stays visible
            cx = Mathf.Clamp(cx, 3, screenSize.x - 4);
            cy = Mathf.Clamp(cy, 13, screenSize.y - 14);
            for (int y = 0; y <= 6; y++)
            {
                int half = y < 2 ? y / 2 : Mathf.Min(2, 4 - Mathf.Abs(y - 4));
                for (int x = -half; x <= half; x++) Set(cx + x, cy + y, Pin);
            }
            Set(cx, cy + 4, Hole); Set(cx, cy + 3, Hole); // black hole in the pin's head
        }

        void DrawBattery(int x, int y)
        {
            Color32 c = battery <= 20 && ((int)(Time.time * 2f) & 1) == 0 ? Grey : White; // low battery blinks
            for (int i = 0; i < 8; i++) { SetBar(x + i, y, c); SetBar(x + i, y + 4, c); }
            for (int j = 0; j <= 4; j++) { SetBar(x, y + j, c); SetBar(x + 7, y + j, c); }
            SetBar(x + 8, y + 1, c); SetBar(x + 8, y + 2, c); SetBar(x + 8, y + 3, c);
            int fill = Mathf.RoundToInt(battery / 100f * 6f);
            for (int i = 1; i <= fill; i++) for (int j = 1; j <= 3; j++) SetBar(x + i, y + j, c);
        }

        void SetBar(int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= screenSize.x || y >= screenSize.y) return;
            px[y * screenSize.x + x] = c;
        }
    }
}
