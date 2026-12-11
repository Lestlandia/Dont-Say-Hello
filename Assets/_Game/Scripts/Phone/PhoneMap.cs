using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    /// Draws the phone's dark-mode map app into a small point-filtered texture: streets, a blue route,
    /// the destination pin, the player's dot with heading arrow (heading-up map), a 01:xx clock, battery,
    /// distance left and a "Recalculating route" banner. PhoneViewmodel shows this texture.
    /// The route follows the streets (A* over the street segments) and is recalculated, with the
    /// "Recalculating route" banner, when you wander off it. Without streets it is a straight line.
    /// Two destinations ("Phone: switch destination" key / mouse wheel while the phone is up): OFFICE, or CIGARETTES =
    /// the nearest cigarette machine that still sells, by walking distance along the streets (picked again on every reroute).
    /// Put on the player's Camera (next to PhoneViewmodel).
    public class PhoneMap : MonoBehaviour
    {
        [Header("World")]
        [Tooltip("Whose position/heading the map follows. Empty = PlayerController.Instance.")]
        public Transform player;
        [Tooltip("The office: where the route leads on OFFICE (shown as a pin).")]
        public Transform destination;
        [Tooltip("Streets as line segments in world XZ: (x0, z0, x1, z1) in metres.")]
        public Vector4[] streets = new Vector4[0];
        /// Name per entry of 'streets' (same index); the street you are on is shown under the status bar.
        public string[] streetNames = new string[0];
        [Tooltip("Street pieces the generator wasn't sure about (over water / at a building line): used for routing only where the NavMesh is walkable.")]
        public Vector4[] maybeStreets = new Vector4[0];
        /// Building outlines in world XZ (metres), filled as blocks; set by CityRuntime. Null (hand-made test scenes) =
        /// the old faint 20 m pattern, so the map isn't empty there.
        [System.NonSerialized] public Vector2[][] buildings;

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
        [Tooltip("Key that shows the 'Recalculating route' banner for testing (only while the phone is up; ignored while it is also the Energy drink key).")]
        public Key testRecalculateKey = Key.R;

        [Header("Routing")]
        [Tooltip("Off the route by more than this (m) = recalculate.")]
        public float offRouteDistance = 14f;
        [Tooltip("Seconds between route checks.")]
        public float routeInterval = 0.5f;
        [Header("Cigarette machines")]
        [Tooltip("Show a small square for cigarette machines you have already seen.")]
        public bool showSeenMachines = false;
        [Tooltip("Within this distance (m) of a machine's front the CIGARETTES route ends (arrived).")]
        public float machineArriveDistance = 2f;
        [Tooltip("Seconds \"NO MACHINES\" stays in the header when switching finds none.")]
        public float noMachinesSeconds = 2f;

        public enum Dest { Office, Cigarettes }
        /// Where the route leads: the office (`destination`) or the nearest usable cigarette machine.
        public Dest DestMode { get; private set; } = Dest.Office;
        /// The machine the CIGARETTES route leads to (null on OFFICE).
        public CigaretteMachine TargetMachine { get; private set; }
        /// Standing in front of the target machine: that route has ended.
        public bool Arrived { get; private set; }
        /// "NO MACHINES" is showing in the header.
        public bool NoMachinesShowing => noMachinesT > 0f;
        /// Where the route leads right now (the office pin or the machine's front).
        public Vector3 TargetPosition => DestMode == Dest.Cigarettes && TargetMachine != null ? TargetMachine.Front : destination != null ? destination.position : Vector3.zero;
        bool HasTarget => DestMode == Dest.Cigarettes ? TargetMachine != null : destination != null;
        float noMachinesT, wheelCooldown, headerSince;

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
            DevConsole.Register("phonedest", "Switch the phone route between OFFICE and the nearest cigarette machine", a =>
            {
                var m = FindAnyObjectByType<PhoneMap>(); if (m == null) { DevConsole.PrintError("No PhoneMap."); return; }
                bool ok = m.SwitchDestination();
                DevConsole.Print(ok ? $"Phone: {m.DestMode}{(m.TargetMachine != null ? $" ({m.TargetMachine.transform.position:F0})" : "")}" : "Phone: no usable machine reachable");
            });
        }

        /// OFFICE <-> CIGARETTES. False = no usable machine is reachable: "NO MACHINES" shows briefly, the route stays on the office.
        public bool SwitchDestination()
        {
            headerSince = Time.time; timer = 0f;
            if (DestMode == Dest.Cigarettes) { SetOffice(); if (viewmodel != null) viewmodel.Click(true); return true; }
            var m = NearestMachine(out _);
            if (m == null) { noMachinesT = noMachinesSeconds; if (viewmodel != null) viewmodel.Click(false); return false; }
            DestMode = Dest.Cigarettes; TargetMachine = m; Arrived = false; noMachinesT = 0f;
            route.Clear(); routeTimer = 0f;
            if (viewmodel != null) viewmodel.Click(true);
            return true;
        }

        /// Route to the office again (after a purchase, or when no machine is left).
        public void SetOffice()
        {
            DestMode = Dest.Office; TargetMachine = null; Arrived = false;
            route.Clear(); routeTimer = 0f; timer = 0f; headerSince = Time.time;
        }

        /// Only while the phone is up, on and showing the map.
        bool CanSwitch(bool up)
        {
            if (DevConsole.IsOpen) return false;
            if (viewmodel == null) return up;
            return viewmodel.IsRaised && viewmodel.State == PhoneViewmodel.Power.On && viewmodel.CallText == null && !viewmodel.ChaseLocked;
        }

        bool SwitchPressed()
        {
            if (Controls.Pressed(Controls.Act.PhoneDestination)) return true;
            var ms = Mouse.current;
            if (ms == null || PauseMenu.Paused || Controls.Rebinding || wheelCooldown > 0f) return false;
            if (Mathf.Abs(ms.scroll.ReadValue().y) < 0.01f) return false;
            wheelCooldown = 0.3f;   // one notch = one switch
            return true;
        }

        void OnDestroy() { if (Texture != null) Destroy(Texture); }

        void OnEnable() { CigaretteMachine.Bought += OnMachineBought; }
        void OnDisable() { CigaretteMachine.Bought -= OnMachineBought; }

        /// Bought a pack: back to the office.
        void OnMachineBought(CigaretteMachine m) { if (DestMode == Dest.Cigarettes) SetOffice(); }

        /// Change the screen resolution (PhoneViewmodel matches it to the phone sprite's screen).
        public void Resize(Vector2Int size)
        {
            size = new Vector2Int(Mathf.Max(24, size.x), Mathf.Max(40, size.y));
            if (Texture != null && size == screenSize) return;
            screenSize = size;
            if (Texture != null) Destroy(Texture);
            Texture = new Texture2D(screenSize.x, screenSize.y, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "PhoneScreen" };
            px = new Color32[screenSize.x * screenSize.y];
            Redraw();
        }

        /// Show the "Recalculating route" banner (later: called by the real routing when you go off-route).
        public void ShowRecalculating(float seconds = 2.5f) => recalcTimer = seconds;

        /// The current route (world points from you to the destination), recalculated every few seconds.
        public System.Collections.Generic.IReadOnlyList<Vector3> CurrentRoute => route;

        /// Recalculate the route right now (used by the dynamic first-encounter placement).
        public void PlanNow()
        {
            if (player == null || streets == null || streets.Length == 0) return;
            if (DestMode == Dest.Office && destination == null) return;
            if (graphFor != streets || nodes == null) BuildGraph();
            Arrived = false;   // checked again on the next route update
            Plan();
            routeTimer = routeInterval;
        }

        void Update()
        {
            recalcTimer -= Time.deltaTime;
            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            bool up = viewmodel == null || viewmodel.IsRaised;
            if (up && kb != null && testRecalculateKey != Key.None && kb[testRecalculateKey].wasPressedThisFrame && !Controls.Pressed(Controls.Act.UseDrink)) ShowRecalculating();   // R is also the Energy drink key: drinking wins
            noMachinesT -= Time.deltaTime; wheelCooldown -= Time.deltaTime;
            if (CanSwitch(up) && SwitchPressed()) SwitchDestination();

            UpdateGhost(up);
            UpdateRoute();

            timer -= Time.deltaTime;
            if ((timer <= 0f || ghostT > 0f) && up) { timer = 1f / Mathf.Max(refreshRate, 1f); Redraw(); }
        }

        void Redraw()
        {
            int w = screenSize.x, h = screenSize.y;
            if (viewmodel != null) battery = Mathf.CeilToInt(viewmodel.Charge * 100f);
            if (viewmodel != null && viewmodel.Mode != PhoneViewmodel.ScreenMode.Map) { DrawPowerScreen(viewmodel.Mode); return; }
            if (viewmodel != null && viewmodel.CallText != null) { DrawCallScreen(); return; }
            for (int i = 0; i < px.Length; i++) px[i] = BG;

            if (player != null)
            {
                if (buildings != null) DrawBuildings(w, h);
                else
                    // no outlines (hand-made test scenes): a faint 20 m pattern so the map doesn't look empty
                    for (int y = 12; y < h - 9; y++)
                        for (int x = 0; x < w; x++)
                        {
                            Vector3 wp = ScreenToWorld(x, y);
                            if (Mathf.Repeat(wp.x, 20f) > 3f && Mathf.Repeat(wp.z, 20f) > 3f) px[y * w + x] = Block;
                        }

                // only streets near you (big generated cities have thousands of segments)
                float reach = Mathf.Max(w, h) * metresPerPixel;
                Vector3 pp = player.position;
                foreach (var s in streets)
                {
                    if (Mathf.Max(s.x, s.z) < pp.x - reach || Mathf.Min(s.x, s.z) > pp.x + reach ||
                        Mathf.Max(s.y, s.w) < pp.z - reach || Mathf.Min(s.y, s.w) > pp.z + reach) continue;
                    var a = WorldToScreen(new Vector3(s.x, 0, s.y));
                    var b = WorldToScreen(new Vector3(s.z, 0, s.w));
                    Line(a, b, 2, StreetEdge);
                    Line(a, b, 1, Street);
                }

                Vector2 me = MePos();
                if (HasTarget)
                {
                    var d = WorldToScreen(TargetPosition);
                    if (Arrived) { }   // the route has ended: just the pin
                    else if (route.Count >= 2)
                    {
                        // drawn from you along the streets to the pin
                        Vector2 prev = me;
                        for (int i = 1; i < route.Count; i++) { var q = WorldToScreen(route[i]); Line(prev, q, 3, RouteDark); prev = q; }
                        prev = me;
                        for (int i = 1; i < route.Count; i++) { var q = WorldToScreen(route[i]); Line(prev, q, 1, Route); prev = q; }
                        DistanceLeft = routeLength;
                    }
                    else
                    {
                        Line(me, d, 3, RouteDark);
                        DashedLine(me, d, 2, Route, 4, 2);
                        Vector3 delta = TargetPosition - player.position; delta.y = 0f;
                        DistanceLeft = delta.magnitude;
                    }
                    DrawPin(d);
                }
                if (showSeenMachines)
                    foreach (var cm in CigaretteMachine.All)
                    {
                        if (!cm.Seen) continue;
                        var q = WorldToScreen(cm.transform.position);
                        int qx = Mathf.RoundToInt(q.x), qy = Mathf.RoundToInt(q.y);
                        for (int yy = -1; yy <= 1; yy++)
                            for (int xx = -1; xx <= 1; xx++)
                            {
                                int X = qx + xx, Y = qy + yy;
                                if (X >= 0 && Y >= 12 && X < w && Y < h - 9) px[Y * w + X] = (xx == 0 && yy == 0) ? (cm.Empty ? Street : BG) : (cm.Empty ? Street : White);
                            }
                    }
                if (ghostT > 0f && GhostVisible()) DrawDot(WorldToScreen(GhostWorld()), false);
                DrawMe(me);
            }

            // Status bar, destination header
            DrawStatusBar();
            DrawHeader();

            // the street you are on (scrolls if it is wider than the screen)
            string here = CurrentStreet();
            if (!string.IsNullOrEmpty(here))
            {
                for (int y = h - 26; y < h - 17; y++) for (int x = 0; x < w; x++) px[y * w + x] = BG;
                int tw = PixelFont.Width(here), sx = 2;
                if (tw > w - 4) { int k = (int)(Time.time * 14f) % (tw + 30); sx = 2 - Mathf.Max(0, k - 14); }   // pause, then scroll
                PixelFont.Draw(px, w, h, here, sx, h - 19, Grey);
            }

            // Bottom panel: distance
            for (int y = 0; y < 11; y++) for (int x = 0; x < w; x++) px[y * w + x] = Bar;
            string dist = !HasTarget ? "NO ROUTE" : Arrived ? "ARRIVED" : DistanceLeft >= 1000f ? $"{DistanceLeft / 1000f:0.0} KM" : $"{Mathf.RoundToInt(DistanceLeft)} M";
            PixelFont.Draw(px, w, h, dist, 2, 7, White);
            if (HasTarget && !Arrived) PixelFont.Draw(px, w, h, $"{Minutes()} MIN", w - 2 - PixelFont.Width("9 MIN"), 7, Grey);

            // Recalculating banner
            if (Recalculating)
            {
                int top = h - 19, bottom = h - 33;   // under the destination header
                for (int y = bottom; y <= top; y++) for (int x = 1; x < w - 1; x++) px[y * w + x] = Banner;
                bool blink = ((int)(Time.time * 3f) & 1) == 0;
                PixelFont.Draw(px, w, h, "RECALCULATING", 2, top - 2, White);
                PixelFont.Draw(px, w, h, blink ? "ROUTE..." : "ROUTE", 2, top - 8, Grey);
            }

            Texture.SetPixels32(px);
            Texture.Apply(false);
        }

        // ---------- buildings: the real outlines, filled (the map used to stamp a made-up 20 m grid of squares everywhere,
        // over parks, squares and water too)
        const float BucketSize = 32f;
        System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<int>> buckets;
        Vector2[][] bucketsFor;
        int[] drawnStamp; int drawStamp;
        readonly System.Collections.Generic.List<float> scanX = new System.Collections.Generic.List<float>();
        Vector2[] screenPoly = new Vector2[16];

        static long BucketKey(int bx, int by) => ((long)bx << 32) ^ (uint)by;

        void BuildBuckets()
        {
            bucketsFor = buildings;
            buckets = new System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<int>>();
            drawnStamp = new int[buildings.Length]; drawStamp = 0;
            for (int i = 0; i < buildings.Length; i++)
            {
                var poly = buildings[i]; if (poly == null || poly.Length < 3) continue;
                Vector2 mn = poly[0], mx = poly[0];
                foreach (var q in poly) { mn = Vector2.Min(mn, q); mx = Vector2.Max(mx, q); }
                int x0 = Mathf.FloorToInt(mn.x / BucketSize), x1 = Mathf.FloorToInt(mx.x / BucketSize);
                int y0 = Mathf.FloorToInt(mn.y / BucketSize), y1 = Mathf.FloorToInt(mx.y / BucketSize);
                for (int by = y0; by <= y1; by++)
                    for (int bx = x0; bx <= x1; bx++)
                    {
                        long k = BucketKey(bx, by);
                        if (!buckets.TryGetValue(k, out var list)) buckets[k] = list = new System.Collections.Generic.List<int>();
                        list.Add(i);
                    }
            }
        }

        /// Fills every building outline near you (the map turns with you) in the block colour, under the streets.
        void DrawBuildings(int w, int h)
        {
            if (bucketsFor != buildings || buckets == null) BuildBuckets();
            float reach = Mathf.Max(w, h) * metresPerPixel;
            Vector3 pp = player.position;
            int x0 = Mathf.FloorToInt((pp.x - reach) / BucketSize), x1 = Mathf.FloorToInt((pp.x + reach) / BucketSize);
            int y0 = Mathf.FloorToInt((pp.z - reach) / BucketSize), y1 = Mathf.FloorToInt((pp.z + reach) / BucketSize);
            drawStamp++;
            for (int by = y0; by <= y1; by++)
                for (int bx = x0; bx <= x1; bx++)
                {
                    if (!buckets.TryGetValue(BucketKey(bx, by), out var list)) continue;
                    foreach (int i in list)
                    {
                        if (drawnStamp[i] == drawStamp) continue;   // spans several buckets: once is enough
                        drawnStamp[i] = drawStamp;
                        FillPolygon(buildings[i], w, h);
                    }
                }
        }

        /// Even-odd scanline fill of a world polygon (convex or not) at pixel centres, inside the map area (rows 12 .. h-10).
        void FillPolygon(Vector2[] poly, int w, int h)
        {
            int n = poly.Length;
            if (screenPoly.Length < n) screenPoly = new Vector2[n * 2];
            float minY = float.MaxValue, maxY = float.MinValue, minX = float.MaxValue, maxX = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                var q = WorldToScreen(new Vector3(poly[i].x, 0f, poly[i].y));
                screenPoly[i] = q;
                minY = Mathf.Min(minY, q.y); maxY = Mathf.Max(maxY, q.y); minX = Mathf.Min(minX, q.x); maxX = Mathf.Max(maxX, q.x);
            }
            int ya = Mathf.Max(12, Mathf.CeilToInt(minY - 0.5f)), yb = Mathf.Min(h - 10, Mathf.FloorToInt(maxY - 0.5f));
            if (ya > yb || maxX < 0f || minX > w) return;
            for (int y = ya; y <= yb; y++)
            {
                float cy = y + 0.5f;
                scanX.Clear();
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = screenPoly[i], b = screenPoly[(i + 1) % n];
                    if ((a.y <= cy) == (b.y <= cy)) continue;   // edge doesn't cross this row
                    scanX.Add(a.x + (cy - a.y) / (b.y - a.y) * (b.x - a.x));
                }
                if (scanX.Count < 2) continue;
                scanX.Sort();
                for (int k = 0; k + 1 < scanX.Count; k += 2)
                {
                    int xa = Mathf.Max(0, Mathf.CeilToInt(scanX[k] - 0.5f)), xb = Mathf.Min(w - 1, Mathf.FloorToInt(scanX[k + 1] - 0.5f));
                    for (int x = xa; x <= xb; x++) px[y * w + x] = Block;
                }
            }
        }

        /// Offline preview for the editor tools: draws the map as seen from `at` (position + heading) and returns the
        /// screen pixels (row 0 = bottom). Works without play mode.
        public Color32[] RenderPreview(Transform at)
        {
            if (px == null || px.Length != screenSize.x * screenSize.y) px = new Color32[screenSize.x * screenSize.y];
            if (Texture == null || Texture.width != screenSize.x || Texture.height != screenSize.y)
                Texture = new Texture2D(screenSize.x, screenSize.y, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            player = at;
            Redraw();
            return (Color32[])px.Clone();
        }

        /// Minutes left at walking pace (header and bottom bar).
        public int Minutes() => Mathf.CeilToInt(DistanceLeft / WalkSpeed() / 60f);

        /// "OFFICE · 7 MIN" / "CIGS · 3 MIN" / blinking "NO MACHINES" (slides back and forth if ever wider than the screen).
        void DrawHeader()
        {
            int w = screenSize.x, h = screenSize.y;
            for (int y = h - 17; y < h - 8; y++) for (int x = 0; x < w; x++) px[y * w + x] = Block;
            if (NoMachinesShowing) { DrawHeaderLine(px, w, h, h - 10, "NO MACHINES", null, ((int)(noMachinesT * 4f) & 1) == 0 ? White : Grey, Grey, 0f); return; }
            string right = HasTarget && !Arrived ? $"{Minutes()} MIN" : null;
            DrawHeaderLine(px, w, h, h - 10, DestMode == Dest.Cigarettes ? "CIGS" : "OFFICE", right, White, Grey, Time.time - headerSince);
        }

        /// One header line: name, a middle dot, then `right`. Words 3 px apart (the font's own space is too wide for 52 px).
        /// Wider than the screen: holds, slides to the end, holds, slides back. `time` = seconds since the text changed.
        public static void DrawHeaderLine(Color32[] px, int w, int h, int yTop, string name, string right, Color32 nameCol, Color32 rightCol, float time)
        {
            int total = TightWidth(name) + (right != null ? 5 + TightWidth(right) : 0);
            int x = 2, over = total - (w - 4);
            if (over > 0)
            {
                const float speed = 12f, hold = 1.4f;
                float slide = over / speed, k = Mathf.Repeat(time, 2f * (hold + slide));
                float off = k < hold ? 0f : k < hold + slide ? (k - hold) * speed : k < 2f * hold + slide ? over : over - (k - 2f * hold - slide) * speed;
                x -= Mathf.RoundToInt(off);
            }
            x = DrawTight(px, w, h, name, x, yTop, nameCol);
            if (right == null) return;
            int dx = x + 2, dy = yTop - 3;                         // the dot, 2 px clear on both sides
            if (dx >= 0 && dx < w && dy >= 0 && dy < h) px[dy * w + dx] = rightCol;
            DrawTight(px, w, h, right, x + 5, yTop, rightCol);
        }

        static int DrawTight(Color32[] px, int w, int h, string s, int x, int yTop, Color32 col)
        {
            var words = s.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                PixelFont.Draw(px, w, h, words[i], x, yTop, col);
                x += PixelFont.Width(words[i]) + (i < words.Length - 1 ? 3 : 0);
            }
            return x;
        }

        public static int TightWidth(string s)
        {
            var words = s.Split(' '); int x = 3 * (words.Length - 1);
            foreach (var wd in words) x += PixelFont.Width(wd);
            return x;
        }

        /// minutes left at your own walking pace (not a real-world 1.3 m/s, which showed more than twice the real time)
        static float WalkSpeed() => PlayerController.Instance != null ? Mathf.Max(1f, PlayerController.Instance.walkSpeed) : 3f;

        void DrawStatusBar()
        {
            int w = screenSize.x, h = screenSize.y;
            for (int y = h - 8; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = Bar;
            int minutes = clockStart.x * 60 + clockStart.y + (int)(Time.time / 60f);
            string clock = $"{minutes / 60 % 24:00}:{minutes % 60:00}";
            PixelFont.Draw(px, w, h, clock, 2, h - 2, White);
            DrawBattery(w - 11, h - 6);
            string pct = battery + "%";
            int pw = PixelFont.Width(pct);
            if (2 + PixelFont.Width(clock) + 3 < w - 13 - pw) PixelFont.Draw(px, w, h, pct, w - 13 - pw, h - 2, battery <= 20 ? Grey : White);
        }

        void Fill(Color32 c) { for (int i = 0; i < px.Length; i++) px[i] = c; }

        void TextCentered(string s, int yTop, Color32 c) => PixelFont.Draw(px, screenSize.x, screenSize.y, s, (screenSize.x - PixelFont.Width(s)) / 2, yTop, c);

        /// Black (off), the boot cycle (black, logo, loading bar) or the empty battery.
        void DrawPowerScreen(PhoneViewmodel.ScreenMode mode)
        {
            int w = screenSize.x, h = screenSize.y;
            Fill(new Color32(0, 0, 0, 255));
            int cx = w / 2, cy = h / 2 + 6;
            if (mode == PhoneViewmodel.ScreenMode.Boot)
            {
                float k = viewmodel.BootProgress;
                if (k < 0.18f) { Apply(); return; }                       // black first
                float fade = Mathf.Clamp01((k - 0.18f) / 0.1f);
                Color32 logo = Color32.Lerp(new Color32(0, 0, 0, 255), White, fade);
                // logo: a big map pin in a ring
                for (int y = -11; y <= 11; y++)
                    for (int x = -11; x <= 11; x++)
                    {
                        int r2 = x * x + y * y;
                        if (r2 <= 121 && r2 >= 90) SetBar(cx + x, cy + y, logo);
                    }
                for (int y = 0; y <= 12; y++)
                {
                    int half = y <= 8 ? Mathf.Min(4, (y + 1) / 2) : 12 - y;
                    for (int x = -half; x <= half; x++) SetBar(cx + x, cy - 7 + y, logo);
                }
                for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) SetBar(cx + x, cy + 2 + y, new Color32(0, 0, 0, 255));
                if (k > 0.45f)
                {
                    float bar = Mathf.Clamp01((k - 0.45f) / 0.55f);
                    bar = Mathf.Floor(bar * 10f) / 10f;                   // jumps in steps like a real loader
                    int bw = w - 16, bx = 8, by = cy - 22;
                    for (int x = 0; x < bw; x++) { SetBar(bx + x, by, Grey); SetBar(bx + x, by + 3, Grey); }
                    SetBar(bx - 1, by + 1, Grey); SetBar(bx - 1, by + 2, Grey); SetBar(bx + bw, by + 1, Grey); SetBar(bx + bw, by + 2, Grey);
                    int fill = Mathf.RoundToInt(bw * bar);
                    for (int x = 0; x < fill; x++) { SetBar(bx + x, by + 1, White); SetBar(bx + x, by + 2, White); }
                    TextCentered("STARTING", by - 4, Grey);
                }
            }
            else if (mode == PhoneViewmodel.ScreenMode.Empty)
            {
                bool on = ((int)(Time.time * 3f) & 1) == 0;
                Color32 c = on ? White : Grey;
                int bw = 22, bh = 11, bx = cx - bw / 2, by = cy - bh / 2;
                for (int x = 0; x < bw; x++) { SetBar(bx + x, by, c); SetBar(bx + x, by + bh - 1, c); }
                for (int y = 0; y < bh; y++) { SetBar(bx, by + y, c); SetBar(bx + bw - 1, by + y, c); }
                for (int y = 3; y < bh - 3; y++) { SetBar(bx + bw, by + y, c); SetBar(bx + bw + 1, by + y, c); }
                for (int y = 2; y < bh - 2; y++) SetBar(bx + 2, by + y, c);   // one sliver left
                TextCentered($"{battery}%", by - 4, Grey);
                TextCentered("CHARGE", by - 12, Grey);
                TextCentered($"TO {Mathf.RoundToInt(viewmodel.bootMinCharge * 100f)}%", by - 18, Grey);
            }
            Apply();
        }

        /// Incoming / running call from an unknown number.
        void DrawCallScreen()
        {
            int w = screenSize.x, h = screenSize.y;
            Fill(BG);
            DrawStatusBar();
            bool ringing = viewmodel.CallAnsweredAt <= 0f;
            TextCentered(ringing ? "INCOMING" : "CALL", h - 16, Grey);
            TextCentered("UNKNOWN", h - 30, White);
            TextCentered("NUMBER", h - 37, White);
            // caller picture: grey head-and-shoulders silhouette
            int cx = w / 2, cy = h / 2 - 4;
            for (int y = -9; y <= 9; y++)
                for (int x = -9; x <= 9; x++)
                {
                    int r2 = x * x + y * y;
                    if (r2 > 81) continue;
                    bool head = (x * x + (y - 2) * (y - 2)) <= 12;
                    bool body = y < -3 && x * x + (y + 10) * (y + 10) <= 40;
                    SetBar(cx + x, cy + y, head || body ? Grey : Block);
                }
            if (ringing)
            {
                bool blink = ((int)(Time.time * 2f) & 1) == 0;
                if (blink) { TextCentered(Controls.KeyName(Controls.Act.Phone).ToUpperInvariant(), 9, White); }
                TextCentered("ANSWER", h - 44, Grey);
            }
            else
            {
                int s = Mathf.Max(0, (int)(Time.time - viewmodel.CallAnsweredAt));
                TextCentered($"{s / 60:00}:{s % 60:00}", 9, White);
            }
            Apply();
        }

        void Apply() { Texture.SetPixels32(px); Texture.Apply(false); }

        // ---------- routing over the street segments ----------

        readonly System.Collections.Generic.List<Vector3> route = new System.Collections.Generic.List<Vector3>();
        float routeLength, routeTimer;
        Vector4[] graphFor;
        System.Collections.Generic.List<Vector2> nodes;
        System.Collections.Generic.List<System.Collections.Generic.List<(int to, float len)>> adj;
        Vector3 routeDest;

        void BuildGraph()
        {
            graphFor = streets; graphVersion++;
            nodes = new System.Collections.Generic.List<Vector2>();
            adj = new System.Collections.Generic.List<System.Collections.Generic.List<(int, float)>>();
            var lookup = new System.Collections.Generic.Dictionary<Vector2Int, int>();
            int Node(Vector2 p)
            {
                var key = new Vector2Int(Mathf.RoundToInt(p.x * 2f), Mathf.RoundToInt(p.y * 2f));   // snap ends within 0.5 m
                if (lookup.TryGetValue(key, out int i)) return i;
                i = nodes.Count; nodes.Add(p); adj.Add(new System.Collections.Generic.List<(int, float)>()); lookup[key] = i; return i;
            }
            foreach (var s in streets)
            {
                int a = Node(new Vector2(s.x, s.y)), b = Node(new Vector2(s.z, s.w));
                if (a == b) continue;
                float len = Vector2.Distance(nodes[a], nodes[b]);
                adj[a].Add((b, len)); adj[b].Add((a, len));
            }
            AddedMaybe = 0;
            if (maybeStreets != null)
                foreach (var s in maybeStreets)
                {
                    Vector2 a = new Vector2(s.x, s.y), b = new Vector2(s.z, s.w);
                    if (!Walkable(a, b)) continue;
                    int na = Node(a), nb = Node(b); if (na == nb) continue;
                    float len = Vector2.Distance(nodes[na], nodes[nb]);
                    adj[na].Add((nb, len)); adj[nb].Add((na, len)); AddedMaybe++;
                }
            LinkedDeadEnds = LinkDeadEnds();
            BuildSnapGrid();
        }

        /// Loading screen: the street graph (with the NavMesh checks of LinkDeadEnds, ~200 ms on a Gargantuan town) and the
        /// building buckets (~25 ms) are made now, not in the first frames of play / the first time the phone comes up.
        public void Prepare()
        {
            if (streets != null && streets.Length > 0 && (graphFor != streets || nodes == null)) BuildGraph();
            if (buildings != null && (bucketsFor != buildings || buckets == null)) BuildBuckets();
            if (streets != null && streetGridFor != streets) BuildStreetGrid();
        }

        // Closest street piece: a grid of the graph's edges (24 m cells) searched in rings around the point, instead of
        // every edge of the town (70k on Gargantuan) twice per reroute.
        const float SnapCell = 24f;
        System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<int>> snapGrid;
        readonly System.Collections.Generic.List<(int a, int b)> snapEdges = new System.Collections.Generic.List<(int, int)>();

        void BuildSnapGrid()
        {
            snapGrid = new System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<int>>();
            snapEdges.Clear();
            for (int i = 0; i < nodes.Count; i++)
                foreach (var (j, _) in adj[i])
                {
                    if (j < i) continue;
                    int e = snapEdges.Count; snapEdges.Add((i, j));
                    Vector2 a = nodes[i], b = nodes[j];
                    int x0 = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / SnapCell), x1 = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / SnapCell);
                    int y0 = Mathf.FloorToInt(Mathf.Min(a.y, b.y) / SnapCell), y1 = Mathf.FloorToInt(Mathf.Max(a.y, b.y) / SnapCell);
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            long k = BucketKey(x, y);
                            if (!snapGrid.TryGetValue(k, out var l)) snapGrid[k] = l = new System.Collections.Generic.List<int>();
                            l.Add(e);
                        }
                }
        }

        System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<int>> streetGrid;
        Vector4[] streetGridFor;
        void BuildStreetGrid()
        {
            streetGridFor = streets;
            streetGrid = new System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<int>>();
            for (int i = 0; i < streets.Length; i++)
            {
                var s = streets[i];
                int x0 = Mathf.FloorToInt(Mathf.Min(s.x, s.z) / SnapCell), x1 = Mathf.FloorToInt(Mathf.Max(s.x, s.z) / SnapCell);
                int y0 = Mathf.FloorToInt(Mathf.Min(s.y, s.w) / SnapCell), y1 = Mathf.FloorToInt(Mathf.Max(s.y, s.w) / SnapCell);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        long k = BucketKey(x, y);
                        if (!streetGrid.TryGetValue(k, out var l)) streetGrid[k] = l = new System.Collections.Generic.List<int>();
                        l.Add(i);
                    }
            }
        }

        /// How many loose street ends were joined to a nearby street (see LinkDeadEnds).
        public int LinkedDeadEnds { get; private set; }
        /// How many of the doubtful street pieces turned out walkable and were added.
        public int AddedMaybe { get; private set; }

        /// The street centre-lines come from a traced raster, so some streets stop a few metres short of the
        /// junction they belong to, some junctions are two pieces that never touch, and a few streets are missing
        /// a stretch. Those gaps made the route go around whole blocks, or found no route at all. Join:
        ///  - any node to a street within 3 m that is far away along the graph,
        ///  - a loose end to a street up to 8 m away in any direction, or up to 40 m straight ahead,
        /// but only where the NavMesh says you can walk straight across.
        int LinkDeadEnds()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int linked = 0, n0 = nodes.Count;
            const float cell = 10f;
            var grid = new System.Collections.Generic.Dictionary<Vector2Int, System.Collections.Generic.List<(int, int)>>();
            for (int j = 0; j < n0; j++)
                foreach (var (k, _) in adj[j])
                {
                    if (k < j) continue;
                    Vector2 a = nodes[j], b = nodes[k];
                    int x0 = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / cell), x1 = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / cell);
                    int y0 = Mathf.FloorToInt(Mathf.Min(a.y, b.y) / cell), y1 = Mathf.FloorToInt(Mathf.Max(a.y, b.y) / cell);
                    for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++)
                    {
                        var key = new Vector2Int(x, y);
                        if (!grid.TryGetValue(key, out var l)) grid[key] = l = new System.Collections.Generic.List<(int, int)>();
                        l.Add((j, k));
                    }
                }
            var dist = new System.Collections.Generic.Dictionary<int, float>();
            var frontier = new System.Collections.Generic.List<int>();
            for (int i = 0; i < n0; i++)
            {
                bool loose = adj[i].Count == 1;
                float reach = loose ? 40f : 3f;
                Vector2 p = nodes[i];
                Vector2 ahead = loose ? (p - nodes[adj[i][0].to]).normalized : Vector2.zero;
                // graph distances from this node, far enough to tell "already joined nearby" from "a gap"
                float limit = loose ? 3f * reach + 20f : 30f;
                dist.Clear(); dist[i] = 0f; frontier.Clear(); frontier.Add(i);
                while (frontier.Count > 0)
                {
                    int bi = 0; for (int k = 1; k < frontier.Count; k++) if (dist[frontier[k]] < dist[frontier[bi]]) bi = k;
                    int u = frontier[bi]; frontier.RemoveAt(bi);
                    foreach (var (v, l) in adj[u])
                    {
                        float nd = dist[u] + l; if (nd > limit) continue;
                        if (!dist.TryGetValue(v, out float od) || nd < od) { dist[v] = nd; frontier.Add(v); }
                    }
                }
                int bj = -1, bk = -1; float bd = reach; Vector2 bq = default;
                int cx0 = Mathf.FloorToInt((p.x - reach) / cell), cx1 = Mathf.FloorToInt((p.x + reach) / cell);
                int cy0 = Mathf.FloorToInt((p.y - reach) / cell), cy1 = Mathf.FloorToInt((p.y + reach) / cell);
                for (int x = cx0; x <= cx1; x++) for (int y = cy0; y <= cy1; y++)
                {
                    if (!grid.TryGetValue(new Vector2Int(x, y), out var segs)) continue;
                    foreach (var (j, k) in segs)
                    {
                        if (j == i || k == i || !adj[j].Exists(e => e.to == k)) continue;
                        Vector2 a = nodes[j], b = nodes[k], ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                        Vector2 q = a + ab * t; float d = (q - p).magnitude;
                        if (d >= bd || d < 0.05f) continue;
                        if (d > 8f && Vector2.Angle(ahead, q - p) > 30f) continue;   // long joins only straight on
                        float gj = dist.TryGetValue(j, out var x1g) ? x1g + (q - a).magnitude : float.MaxValue;
                        float gk = dist.TryGetValue(k, out var x2g) ? x2g + (q - b).magnitude : float.MaxValue;
                        if (Mathf.Min(gj, gk) < d * 3f + (loose ? 3f : 10f)) continue;   // already joined nearby
                        bd = d; bj = j; bk = k; bq = q;
                    }
                }
                if (bj < 0 || !Walkable(p, bq)) continue;
                // split the street at q and join the node to it
                int qn = (bq - nodes[bj]).sqrMagnitude < 1e-4f ? bj : (bq - nodes[bk]).sqrMagnitude < 1e-4f ? bk : -1;
                if (qn < 0)
                {
                    qn = nodes.Count; nodes.Add(bq); adj.Add(new System.Collections.Generic.List<(int, float)>());
                    adj[bj].RemoveAll(e => e.to == bk); adj[bk].RemoveAll(e => e.to == bj);
                    float l1 = (bq - nodes[bj]).magnitude, l2 = (bq - nodes[bk]).magnitude;
                    adj[bj].Add((qn, l1)); adj[qn].Add((bj, l1)); adj[bk].Add((qn, l2)); adj[qn].Add((bk, l2));
                    var key = new Vector2Int(Mathf.FloorToInt(bq.x / cell), Mathf.FloorToInt(bq.y / cell));
                    if (grid.TryGetValue(key, out var l)) { l.Add((bj, qn)); l.Add((qn, bk)); }
                }
                adj[i].Add((qn, bd)); adj[qn].Add((i, bd));
                linked++;
            }
            Debug.Log($"[PhoneMap] joined {linked} street gaps in {sw.ElapsedMilliseconds} ms ({n0} nodes)");
            return linked;
        }

        static bool Walkable(Vector2 a, Vector2 b)
        {
            Vector3 A = new Vector3(a.x, 0.2f, a.y), B = new Vector3(b.x, 0.2f, b.y);
            if (!UnityEngine.AI.NavMesh.SamplePosition(A, out var ha, 2f, UnityEngine.AI.NavMesh.AllAreas)) return false;
            if (!UnityEngine.AI.NavMesh.SamplePosition(B, out var hb, 2f, UnityEngine.AI.NavMesh.AllAreas)) return false;
            // both ends really on walkable ground (not just near the bank of the river or a wall)
            if (new Vector2(ha.position.x - a.x, ha.position.z - a.y).magnitude > 1.2f || new Vector2(hb.position.x - b.x, hb.position.z - b.y).magnitude > 1.2f) return false;
            return !UnityEngine.AI.NavMesh.Raycast(ha.position, hb.position, out _, UnityEngine.AI.NavMesh.AllAreas);
        }

        /// Closest point on any street segment; returns the segment's two node ids.
        bool Snap(Vector2 p, out Vector2 on, out int na, out int nb)
        {
            on = p; na = nb = -1; float best = float.MaxValue;
            if (snapGrid != null)
            {
                int cx = Mathf.FloorToInt(p.x / SnapCell), cy = Mathf.FloorToInt(p.y / SnapCell);
                Vector2 bOn = p; int bA = -1, bB = -1;
                void Cell(int x, int y)
                {
                    if (!snapGrid.TryGetValue(BucketKey(x, y), out var list)) return;
                    foreach (int e in list)
                    {
                        var (i, j) = snapEdges[e];
                        Vector2 a = nodes[i], b = nodes[j], ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                        Vector2 q = a + ab * t; float d = (q - p).sqrMagnitude;
                        if (d < best) { best = d; bOn = q; bA = i; bB = j; }
                    }
                }
                for (int r = 0; r <= 60; r++)
                {
                    if (r == 0) Cell(cx, cy);
                    else
                    {
                        for (int x = cx - r; x <= cx + r; x++) { Cell(x, cy - r); Cell(x, cy + r); }
                        for (int y = cy - r + 1; y <= cy + r - 1; y++) { Cell(cx - r, y); Cell(cx + r, y); }
                    }
                    // anything in the rings further out is at least r cells away
                    if (bA >= 0 && best <= (r * SnapCell) * (r * SnapCell)) break;
                }
                if (bA >= 0) { on = bOn; na = bA; nb = bB; return true; }
            }
            for (int i = 0; i < nodes.Count; i++)
                foreach (var (j, _) in adj[i])
                {
                    if (j < i) continue;
                    Vector2 a = nodes[i], b = nodes[j], ab = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                    Vector2 q = a + ab * t; float d = (q - p).sqrMagnitude;
                    if (d < best) { best = d; on = q; na = i; nb = j; }
                }
            return na >= 0;
        }

        string currentStreet; float streetCheck = -1f;
        string CurrentStreet()
        {
            if (player == null || streetNames == null || streetNames.Length != streets.Length) return null;
            if (Time.time - streetCheck < 0.4f) return currentStreet;
            streetCheck = Time.time;
            var p = new Vector2(player.position.x, player.position.z); float best = 14f; string nm = null;
            if (streetGridFor != streets || streetGrid == null) BuildStreetGrid();
            // 14 m < one 24 m cell: the 3 x 3 cells around you hold every street that close
            int cx = Mathf.FloorToInt(p.x / SnapCell), cy = Mathf.FloorToInt(p.y / SnapCell);
            for (int gy = cy - 1; gy <= cy + 1; gy++)
                for (int gx = cx - 1; gx <= cx + 1; gx++)
                {
                    if (!streetGrid.TryGetValue(BucketKey(gx, gy), out var list)) continue;
                    foreach (int i in list)
                    {
                        Vector2 a = new Vector2(streets[i].x, streets[i].y), b = new Vector2(streets[i].z, streets[i].w), ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                        float d = (a + ab * t - p).magnitude;
                        if (d < best && !string.IsNullOrEmpty(streetNames[i])) { best = d; nm = streetNames[i]; }
                    }
                }
            if (nm != null) currentStreet = PhoneText(nm);
            return currentStreet;
        }

        /// Upper case for the phone's pixel font; umlauts it can't draw are spelled out (Ä -> AE, ß -> SS).
        static string PhoneText(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch0 in s.ToUpperInvariant())
            {
                char ch = ch0;
                if (PixelFont.Has(ch)) { sb.Append(ch); continue; }
                switch (ch) { case 'Ä': sb.Append("AE"); break; case 'Ö': sb.Append("OE"); break; case 'Ü': sb.Append("UE"); break; case 'ß': sb.Append("SS"); break; default: sb.Append(ch); break; }
            }
            return sb.ToString();
        }

        void UpdateRoute()
        {
            if (DestMode == Dest.Cigarettes && player != null)
            {
                // the machine went empty / away: the next nearest one, or back to the office
                if (TargetMachine == null || !TargetMachine.Usable) { Arrived = false; PickMachineOrOffice(); }
                if (TargetMachine != null)
                {
                    Vector3 f = TargetMachine.Front - player.position; f.y = 0f;
                    float d = f.magnitude;
                    if (!Arrived && d < machineArriveDistance) { Arrived = true; route.Clear(); routeLength = 0f; }
                    else if (Arrived && d > machineArriveDistance + 2.5f) { Arrived = false; route.Clear(); routeTimer = 0f; }
                    if (Arrived) { DistanceLeft = d; return; }   // standing in front of it: that route has ended
                }
            }
            if (player == null || !HasTarget || streets == null || streets.Length == 0) { route.Clear(); searching = false; return; }
            Vector3 goal = TargetPosition;
            if (searching)
            {
                // a reroute still being searched (a little every frame): carry on unless the destination changed
                if (sVersion == graphVersion && (goal - sGoal).sqrMagnitude < 1f) { ContinuePlan(); return; }
                searching = false; routeTimer = 0f;
            }
            routeTimer -= Time.deltaTime;
            if (routeTimer > 0f && route.Count >= 2 && (goal - routeDest).sqrMagnitude < 1f) { TrimRoute(); return; }
            routeTimer = routeInterval;
            if (graphFor != streets || nodes == null) BuildGraph();
            if (route.Count >= 2 && DistanceToRoute(player.position) > offRouteDistance) { ShowRecalculating(); route.Clear(); }
            if (route.Count >= 2 && (goal - routeDest).sqrMagnitude < 1f) { TrimRoute(); return; }
            Plan(true);
        }

        /// CIGARETTES: the nearest usable machine from here; none = back to OFFICE with "NO MACHINES" in the header.
        void PickMachineOrOffice()
        {
            var m = NearestMachine(out _);
            if (m != null) { if (m != TargetMachine) route.Clear(); TargetMachine = m; return; }
            SetOffice(); noMachinesT = noMachinesSeconds;
        }

        void Plan() => Plan(false);

        /// sliced = the search runs a little per frame (UpdateRoute): a reroute on a Gargantuan town (70k street nodes)
        /// searched for 20-30 ms in one frame, a hitch every time you left the route. PlanNow and the console stay instant.
        void Plan(bool sliced)
        {
            searching = false;
            if (DestMode == Dest.Cigarettes) PickMachineOrOffice();   // every reroute picks the nearest machine again
            route.Clear(); routeLength = 0f;
            if (!HasTarget) return;
            Vector3 goal = TargetPosition;
            Vector2 p = new Vector2(player.position.x, player.position.z), d = new Vector2(goal.x, goal.z);
            if (!Snap(p, out var ps, out int pa, out int pb) || !Snap(d, out var ds, out int da, out int db)) return;
            routeDest = goal;
            // you and the door on the same street segment: straight along it
            if ((pa == da && pb == db) || (pa == db && pb == da))
            {
                route.Add(player.position); route.Add(new Vector3(ps.x, 0f, ps.y)); route.Add(new Vector3(ds.x, 0f, ds.y)); route.Add(goal);
                RecomputeLength(); return;
            }
            if (sliced)
            {
                BeginSliced(ps, pa, pb, da, db, ds);
                sPs = ps; sDs = ds; sGoal = goal; sVersion = graphVersion; searching = true;
                ContinuePlan();   // a small town is done right away
                return;
            }
            int goalNode = Search(ps, pa, pb, da, db, ds);
            if (goalNode >= 0) BuildRoute(goalNode, from, ps, ds, goal);
        }

        void BuildRoute(int goalNode, int[] fromNode, Vector2 ps, Vector2 ds, Vector3 goal)
        {
            route.Clear();
            var pts = new System.Collections.Generic.List<Vector2>();
            for (int c = goalNode; c >= 0; c = fromNode[c]) pts.Add(nodes[c]);
            pts.Reverse();
            route.Add(player.position);
            route.Add(new Vector3(ps.x, 0f, ps.y));
            foreach (var q in pts) route.Add(new Vector3(q.x, 0f, q.y));
            route.Add(new Vector3(ds.x, 0f, ds.y));
            route.Add(goal);
            RecomputeLength();
        }

        // ---- the sliced search (own arrays: StreetDistance / NearestMachine may run while it is under way)
        float[] sg; int[] sfrom; bool[] sclosed;
        readonly System.Collections.Generic.List<(float f, int n)> sheap = new System.Collections.Generic.List<(float, int)>();
        bool searching; int sGoalA, sGoalB, sVersion; Vector2 sAim, sPs, sDs; Vector3 sGoal;
        const double SliceMs = 1.0;

        void BeginSliced(Vector2 ps, int pa, int pb, int goalA, int goalB, Vector2 aim)
        {
            int n = nodes.Count;
            if (sg == null || sg.Length < n) { sg = new float[n]; sfrom = new int[n]; sclosed = new bool[n]; }
            for (int i = 0; i < n; i++) { sg[i] = float.MaxValue; sfrom[i] = -1; sclosed[i] = false; }
            sheap.Clear(); sGoalA = goalA; sGoalB = goalB; sAim = aim;
            sg[pa] = Vector2.Distance(ps, nodes[pa]); sg[pb] = Mathf.Min(sg[pb], Vector2.Distance(ps, nodes[pb]));
            Push(sheap, pa, sg[pa] + Vector2.Distance(nodes[pa], aim)); Push(sheap, pb, sg[pb] + Vector2.Distance(nodes[pb], aim));
        }

        /// -2 = not finished (time is up for this frame), -1 = no route, else the goal node reached.
        int StepSliced(double budgetMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); int k = 0;
            while (sheap.Count > 0)
            {
                if ((++k & 127) == 0 && sw.Elapsed.TotalMilliseconds > budgetMs) return -2;
                int cur = Pop(sheap);
                if (sclosed[cur]) continue; sclosed[cur] = true;
                if (cur == sGoalA || cur == sGoalB) return cur;
                foreach (var (to, len) in adj[cur])
                {
                    if (sclosed[to]) continue;
                    float ng = sg[cur] + len;
                    if (ng < sg[to]) { sg[to] = ng; sfrom[to] = cur; Push(sheap, to, ng + Vector2.Distance(nodes[to], sAim)); }
                }
            }
            return -1;
        }

        void ContinuePlan()
        {
            int r = StepSliced(SliceMs);
            if (r == -2) return;
            searching = false;
            if (r >= 0) BuildRoute(r, sfrom, sPs, sDs, sGoal);
        }

        /// A* (binary heap) from both ends of your segment (pa, pb; you at ps) until goalA or goalB is reached.
        /// goalA = -1: plain Dijkstra over the whole graph (walking distance to every node in g). Returns the goal node or -1.
        int Search(Vector2 ps, int pa, int pb, int goalA, int goalB, Vector2 aim)
        {
            int n = nodes.Count;
            if (g == null || g.Length < n) { g = new float[n]; from = new int[n]; closed = new bool[n]; }
            for (int i = 0; i < n; i++) { g[i] = float.MaxValue; from[i] = -1; closed[i] = false; }
            heap.Clear();
            bool full = goalA < 0;
            g[pa] = Vector2.Distance(ps, nodes[pa]); g[pb] = Mathf.Min(g[pb], Vector2.Distance(ps, nodes[pb]));
            Push(heap, pa, g[pa] + (full ? 0f : Vector2.Distance(nodes[pa], aim))); Push(heap, pb, g[pb] + (full ? 0f : Vector2.Distance(nodes[pb], aim)));
            while (heap.Count > 0)
            {
                int cur = Pop(heap);
                if (closed[cur]) continue; closed[cur] = true;
                if (!full && (cur == goalA || cur == goalB)) return cur;
                foreach (var (to, len) in adj[cur])
                {
                    if (closed[to]) continue;
                    float ng = g[cur] + len;
                    if (ng < g[to]) { g[to] = ng; from[to] = cur; Push(heap, to, ng + (full ? 0f : Vector2.Distance(nodes[to], aim))); }
                }
            }
            return -1;
        }

        /// Walking distance along the street graph between two points (each snapped onto its nearest street). -1 = not connected.
        public float StreetDistance(Vector3 a, Vector3 b)
        {
            if (streets == null || streets.Length == 0) return -1f;
            if (graphFor != streets || nodes == null) BuildGraph();
            Vector2 p = new Vector2(a.x, a.z), d = new Vector2(b.x, b.z);
            if (!Snap(p, out var ps, out int pa, out int pb) || !Snap(d, out var ds, out int da, out int db)) return -1f;
            float ends = Vector2.Distance(p, ps) + Vector2.Distance(d, ds);
            if ((pa == da && pb == db) || (pa == db && pb == da)) return Vector2.Distance(ps, ds) + ends;
            int goal = Search(ps, pa, pb, da, db, ds);
            return goal < 0 ? -1f : g[goal] + Vector2.Distance(nodes[goal], ds) + ends;
        }

        /// The usable cigarette machine with the shortest walk from you along the streets (the same graph the route uses;
        /// a NavMesh path where there are no streets). Null = none usable or none reachable. `length` = walking metres.
        public CigaretteMachine NearestMachine(out float length)
        {
            length = float.MaxValue;
            CigaretteMachine best = null;
            if (player == null) return null;
            bool any = false;
            foreach (var m in CigaretteMachine.All) if (m != null && m.Usable) { any = true; break; }
            if (!any) return null;
            if (streets != null && streets.Length > 0)
            {
                if (graphFor != streets || nodes == null) BuildGraph();
                Vector2 p = new Vector2(player.position.x, player.position.z);
                if (!Snap(p, out var ps, out int pa, out int pb)) return null;
                // Dijkstra from you that stops as soon as no machine closer than the best one so far can come (searching
                // all 70k street nodes of a Gargantuan town took 30 ms, on every reroute in CIGS mode)
                var cand = new System.Collections.Generic.List<(CigaretteMachine m, Vector2 ms, float extra)>();
                var at = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<int>>();
                foreach (var m in CigaretteMachine.All)
                {
                    if (m == null || !m.Usable) continue;
                    var (ms, ma, mb) = MachineSnap(m);
                    if (ma < 0) continue;
                    Vector3 f = m.Front;
                    float extra = Vector2.Distance(ms, new Vector2(f.x, f.z));
                    if ((ma == pa && mb == pb) || (ma == pb && mb == pa))   // same street piece
                    {
                        float dd = Vector2.Distance(ps, ms) + extra;
                        if (dd < length) { length = dd; best = m; }
                        continue;
                    }
                    int ci = cand.Count; cand.Add((m, ms, extra));
                    foreach (int nd in new[] { ma, mb }) { if (!at.TryGetValue(nd, out var l)) at[nd] = l = new System.Collections.Generic.List<int>(); l.Add(ci); }
                }
                if (cand.Count == 0) return best;
                int n = nodes.Count;
                if (g == null || g.Length < n) { g = new float[n]; from = new int[n]; closed = new bool[n]; }
                for (int i = 0; i < n; i++) { g[i] = float.MaxValue; from[i] = -1; closed[i] = false; }
                heap.Clear();
                g[pa] = Vector2.Distance(ps, nodes[pa]); g[pb] = Mathf.Min(g[pb], Vector2.Distance(ps, nodes[pb]));
                Push(heap, pa, g[pa]); Push(heap, pb, g[pb]);
                while (heap.Count > 0)
                {
                    int cur = Pop(heap);
                    if (closed[cur]) continue; closed[cur] = true;
                    if (g[cur] >= length) break;   // every machine still to come is further away than the best one
                    if (at.TryGetValue(cur, out var here))
                        foreach (int ci in here)
                        {
                            var cd = cand[ci];
                            float dd = g[cur] + Vector2.Distance(nodes[cur], cd.ms) + cd.extra;
                            if (dd < length) { length = dd; best = cd.m; }
                        }
                    foreach (var (to, len) in adj[cur])
                    {
                        if (closed[to]) continue;
                        float ng = g[cur] + len;
                        if (ng < g[to]) { g[to] = ng; from[to] = cur; Push(heap, to, ng); }
                    }
                }
                return best;
            }
            foreach (var m in CigaretteMachine.All)
            {
                if (m == null || !m.Usable) continue;
                float d = NavLength(player.position, m.Front);
                if (d >= 0f && d < length) { length = d; best = m; }
            }
            return best;
        }

        /// Machines don't move: their closest street piece is cached per graph.
        readonly System.Collections.Generic.Dictionary<CigaretteMachine, (Vector2 on, int a, int b)> machineSnaps = new System.Collections.Generic.Dictionary<CigaretteMachine, (Vector2, int, int)>();
        int graphVersion, machineSnapsVersion = -1;
        (Vector2 on, int a, int b) MachineSnap(CigaretteMachine m)
        {
            if (machineSnapsVersion != graphVersion) { machineSnaps.Clear(); machineSnapsVersion = graphVersion; }
            if (!machineSnaps.TryGetValue(m, out var r))
            {
                Vector3 f = m.Front;
                Snap(new Vector2(f.x, f.z), out var on, out int a, out int b);
                machineSnaps[m] = r = (on, a, b);
            }
            return r;
        }

        static float NavLength(Vector3 a, Vector3 b)
        {
            if (!UnityEngine.AI.NavMesh.SamplePosition(a, out var ha, 3f, UnityEngine.AI.NavMesh.AllAreas) || !UnityEngine.AI.NavMesh.SamplePosition(b, out var hb, 3f, UnityEngine.AI.NavMesh.AllAreas)) return -1f;
            var path = new UnityEngine.AI.NavMeshPath();
            if (!UnityEngine.AI.NavMesh.CalculatePath(ha.position, hb.position, UnityEngine.AI.NavMesh.AllAreas, path) || path.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) return -1f;
            float len = 0f;
            for (int i = 1; i < path.corners.Length; i++) len += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return len;
        }

        float[] g; int[] from; bool[] closed;
        readonly System.Collections.Generic.List<(float f, int n)> heap = new System.Collections.Generic.List<(float, int)>();
        static void Push(System.Collections.Generic.List<(float f, int n)> heap, int node, float f)
        {
            heap.Add((f, node)); int i = heap.Count - 1;
            while (i > 0) { int p = (i - 1) / 2; if (heap[p].f <= heap[i].f) break; (heap[p], heap[i]) = (heap[i], heap[p]); i = p; }
        }
        static int Pop(System.Collections.Generic.List<(float f, int n)> heap)
        {
            int top = heap[0].n; int last = heap.Count - 1; heap[0] = heap[last]; heap.RemoveAt(last);
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, m = i;
                if (l < heap.Count && heap[l].f < heap[m].f) m = l;
                if (r < heap.Count && heap[r].f < heap[m].f) m = r;
                if (m == i) break;
                (heap[m], heap[i]) = (heap[i], heap[m]); i = m;
            }
            return top;
        }

        /// Drop route points you've already passed, keep the first point = you.
        void TrimRoute()
        {
            if (route.Count < 3) return;
            Vector3 p = player.position; p.y = 0f;
            int best = 1; float bd = float.MaxValue;
            for (int i = 1; i < route.Count - 1; i++)
            {
                float dd = DistToSeg(p, route[i], route[i + 1]);
                if (dd < bd) { bd = dd; best = i; }
            }
            // the line starts where you are along that segment: it never runs back to a point you've already walked past
            {
                Vector3 a = route[best], b = route[best + 1]; a.y = b.y = 0f; Vector3 ab = b - a;
                float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                if (t > 0f && best + 1 < route.Count - 1) route[best] = a + ab * t;
            }
            if (best > 1) route.RemoveRange(1, best - 1);
            route[0] = player.position;
            RecomputeLength();
        }

        void RecomputeLength()
        {
            routeLength = 0f;
            for (int i = 1; i < route.Count; i++) { var a = route[i - 1]; var b = route[i]; a.y = b.y = 0f; routeLength += Vector3.Distance(a, b); }
        }

        float DistanceToRoute(Vector3 p)
        {
            p.y = 0f; float best = float.MaxValue;
            for (int i = 1; i < route.Count - 1; i++) best = Mathf.Min(best, DistToSeg(p, route[i], route[i + 1]));
            return best;
        }

        static float DistToSeg(Vector3 p, Vector3 a, Vector3 b)
        {
            a.y = b.y = 0f; Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            return Vector3.Distance(p, a + ab * t);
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
            if (!low || !RunState.EventsUnlocked || !Difficulty.GhostDot) { ghostTimer = -1f; return; }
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
            cy = Mathf.Clamp(cy, 13, screenSize.y - 33);   // below the header and the street name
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
