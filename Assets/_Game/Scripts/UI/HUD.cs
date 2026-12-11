using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DontSayHello
{
    /// Test HUD: sanity bar, stamina bar, cigarettes, interact prompt and centre messages.
    /// The console command "hud" toggles a debug overlay with movement mode, noise values, rates, FPS and a short event log.
    /// Builds its own overlay canvas at runtime. Put on any GameObject (e.g. an empty "HUD").
    [DisallowMultipleComponent]
    public class HUD : MonoBehaviour
    {
        [Tooltip("Player to read from. Empty = PlayerController.Instance.")]
        public PlayerController player;
        [Tooltip("Show sanity / stamina bars and cigarette count.")]
        public bool showBars = true;
        [Tooltip("Show the debug overlay at start. Console command: hud")]
        public bool showDebug = false;
        [Tooltip("Optional font. Empty = Unity's built-in LegacyRuntime font.")]
        public Font font;
        [Tooltip("Text scale multiplier.")]
        [Range(0.5f, 3f)] public float scale = 1f;
        [Tooltip("Whole-number pixel scale of the sanity/stamina meters. 0 = auto (screen height / 540, at least 1).")]
        [Range(0, 8)] public int meterScale = 0;
        [Tooltip("Gap from the bottom-left screen corner, in art pixels.")]
        public Vector2 meterMargin = new Vector2(8, 8);

        static HUD instance;
        static readonly Queue<string> log = new Queue<string>();

        Sanity sanity;
        Stamina stamina;
        Smoking smoking;
        NoiseEmitter noise;
        Interactor interactor;

        RectTransform barsRoot;
        Canvas meterCanvas;
        BlockMeter sanityMeter, staminaMeter;
        int appliedScale = -1;
        Text cigText, promptText, messageText, debugText;
        float messageTimer;
        float fps;

        /// Show a message in the centre of the screen for a few seconds.
        public static void ShowMessage(string text, float seconds = 2f)
        {
            if (instance == null) { Debug.Log(text); return; }
            instance.messageText.text = text;
            instance.messageTimer = seconds;
            Log(text);
        }

        /// Add a line to the debug overlay's event log.
        public static void Log(string text)
        {
            log.Enqueue($"{text}  {Time.time:0.0}");
            while (log.Count > 8) log.Dequeue();
        }

        void Awake()
        {
            instance = this;
            useGUILayout = false;   // the debug overlay is drawn by hand
            font = GameAssets.Resolve(font);   // older scenes saved the built-in font
            Build();
        }

        void Start()
        {
            if (player == null) player = PlayerController.Instance;
            if (player != null)
            {
                sanity = player.GetComponent<Sanity>();
                stamina = player.GetComponent<Stamina>();
                smoking = player.GetComponent<Smoking>();
                noise = player.GetComponent<NoiseEmitter>();
                interactor = player.GetComponent<Interactor>();
            }
        }

        void OnDestroy() { if (instance == this) instance = null; }

        void Build()
        {
            var canvasGO = new GameObject("HUD Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720) / scale;
            scaler.matchWidthOrHeight = 1f;
            var root = canvasGO.transform;

            BuildMeters();

            // Interaction prompt, centre-low
            promptText = NewText("Prompt", root, 20, TextAnchor.MiddleCenter);
            Place(promptText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -60), new Vector2(600, 30));

            // Message, upper centre
            messageText = NewText("Message", root, 30, TextAnchor.MiddleCenter);
            Place(messageText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 120), new Vector2(1000, 50));

            // Debug overlay, top left
            debugText = NewText("Debug", root, 15, TextAnchor.UpperLeft);
            debugText.rectTransform.pivot = new Vector2(0, 1);
            Place(debugText.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(16, -16), new Vector2(560, 400));

            // Crosshair dot
            var dot = NewImage("Crosshair", root, new Color(1, 1, 1, 0.5f));
            Place(dot.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(3, 3));
        }

        /// Sanity + stamina block meters (art: Sprites/Resources/Hud) on their own canvas with a whole-number scale,
        /// so the pixel art stays crisp. Bottom-left: stamina at the bottom, sanity above it, cigarettes above that.
        void BuildMeters()
        {
            var go = new GameObject("HUD Meters", typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform, false);
            meterCanvas = go.GetComponent<Canvas>();
            meterCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            meterCanvas.sortingOrder = 99;
            meterCanvas.pixelPerfect = true;
            go.GetComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;

            barsRoot = NewRect("Meters", go.transform, Vector2.zero, Vector2.zero, meterMargin, new Vector2(224, 100));
            var frame = BlockMeter.Load("Hud/bar");
            var block = BlockMeter.Load("Hud/bar_bloock");
            staminaMeter = Meter("Stamina", BlockMeter.Load("Hud/Stamina_ico"), frame, block, 0f);
            sanityMeter = Meter("Sanity", BlockMeter.Load("Hud/Sanity_ico"), frame, block, staminaMeter.Size.y + 4f);

            cigText = NewText("Cigs", barsRoot, 11, TextAnchor.LowerLeft);
            cigText.GetComponent<Outline>().effectDistance = new Vector2(1, -1);
            cigText.rectTransform.pivot = Vector2.zero;
            Place(cigText.rectTransform, Vector2.zero, Vector2.zero, new Vector2(0, sanityMeter.GetComponent<RectTransform>().anchoredPosition.y + sanityMeter.Size.y + 3f), new Vector2(224, 14));
            ApplyMeterScale();
        }

        BlockMeter Meter(string name, Sprite icon, Sprite frame, Sprite block, float y)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(barsRoot, false);
            Place((RectTransform)go.transform, Vector2.zero, Vector2.zero, new Vector2(0, y), Vector2.zero);
            ((RectTransform)go.transform).pivot = Vector2.zero;
            var m = go.AddComponent<BlockMeter>();
            m.icon = icon; m.frame = frame; m.block = block;
            m.Build();
            return m;
        }

        void ApplyMeterScale()
        {
            int k = meterScale > 0 ? meterScale : Mathf.Max(1, Screen.height / 540);
            if (k == appliedScale) return;
            appliedScale = k;
            meterCanvas.GetComponent<CanvasScaler>().scaleFactor = k;
            barsRoot.anchoredPosition = meterMargin;
        }

        void Update()
        {
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);

            barsRoot.gameObject.SetActive(showBars && legacyMeters);   // the old block meters (Sprites/Resources/Hud) are kept but off: StatusHud draws the HUD
            if (showBars && legacyMeters)
            {
                ApplyMeterScale();
                if (sanity != null) sanityMeter.Set(sanity.Normalized);
                if (stamina != null && stamina.baseMax > 0f)
                    staminaMeter.Set(stamina.Current / stamina.baseMax, stamina.Max / stamina.baseMax, stamina.Exhausted);
                // only rebuild the string when it changes (no garbage every frame)
                int cigKey = smoking == null ? -1 : smoking.cigarettes * 2 + (smoking.IsSmoking ? 1 : 0);
                if (cigKey != lastCigKey)
                {
                    lastCigKey = cigKey;
                    cigText.text = smoking != null
                        ? $"Cigarettes: {smoking.cigarettes}" + (smoking.IsSmoking ? "" : $"   {Controls.Tag(Controls.Act.Smoke)} smoke")   // no burn percentage: the cigarette in the mouth shows it (Alexander)
                        : "";
                }
            }

            string prompt = interactor != null && interactor.Current != null ? interactor.Current.Prompt : "";
            if (prompt != lastPrompt) { lastPrompt = prompt; promptText.text = prompt; }

            messageTimer -= Time.deltaTime;
            float ma = Mathf.Clamp01(messageTimer);
            var mc = messageText.color;
            if (mc.a != ma) { mc.a = ma; messageText.color = mc; }   // don't dirty the canvas every frame

            if (debugText.gameObject.activeSelf) debugText.gameObject.SetActive(false);   // drawn as pixel art in OnGUI instead
            debugTimer -= Time.unscaledDeltaTime;
            if (showDebug && debugTimer <= 0f) { debugTimer = 0.25f; BuildDebug(); debugDirty = true; }   // 4x a second is plenty
        }
        int lastCigKey = int.MinValue; string lastPrompt; float debugTimer;

        // ---------- debug overlay: shadowed pixel text straight over the game (no panel), game font, one scale step
        // below the console. Top-left: state; top-right: event log (the meters sit bottom-left, the phone bottom-right).
        // Muted colours here only: grey labels, white values, green ok, amber armed/cooldown, orange encounter,
        // red chase, cyan rare events / car / lamp, magenta Right Behind. Drawn with GUI.DrawTexture: never takes input.
        readonly PixelCanvas debugCanvas = new PixelCanvas();
        readonly List<(string text, Color32 col)> debugTop = new List<(string, Color32)>();
        readonly List<string> debugLog = new List<string>();
        bool debugDirty; int debugScale, debugW, debugH;

        public static readonly Color32 DbgLabel = new Color32(150, 150, 150, 255), DbgValue = new Color32(232, 232, 232, 255),
            DbgOk = new Color32(125, 190, 120, 255), DbgArmed = new Color32(214, 172, 84, 255), DbgEncounter = new Color32(222, 132, 64, 255),
            DbgDanger = new Color32(214, 74, 64, 255), DbgEvent = new Color32(96, 190, 204, 255), DbgBehind = new Color32(200, 104, 200, 255),
            DbgShadow = new Color32(0, 0, 0, 255);

        /// One step smaller than the console: 2 at 1080p, 3 at 1440p, 5 at 4K.
        public static int DebugScale => Mathf.Max(1, PixelCanvas.Scale - 1);

        [Tooltip("Show the old block meters (Sprites/Resources/Hud) instead of the pixel HUD.")]
        public bool legacyMeters = false;
        readonly PixelCanvas statusCanvas = new PixelCanvas();
        int statusKey = int.MinValue, statusScale;
        [Tooltip("Gap from the bottom-left screen corner, in HUD pixels.")]
        public int statusMargin = 5;

        /// The survival HUD (cigarette + count, Crimson Stag cans, sanity, stamina): repainted only when a block or a count changes.
        void DrawStatus()
        {
            if (!showBars || legacyMeters) return;
            if (GameSession.Instance != null && !GameSession.Instance.CanPause) return;   // dying / won / game over: no HUD
            float san = sanity != null ? sanity.Normalized : 0f;
            float sta = stamina != null && stamina.baseMax > 0f ? stamina.Current / stamina.baseMax : 0f;
            float cap = stamina != null && stamina.baseMax > 0f ? stamina.Max / stamina.baseMax : 1f;
            int cigs = smoking != null ? smoking.cigarettes : 0;
            int B = StatusHud.Blocks;
            int drinks = CrimsonStag.Carried;
            int key = (((Mathf.CeilToInt(san * B - 0.001f) * 32 + Mathf.CeilToInt(sta * B - 0.001f)) * 32 + Mathf.CeilToInt(cap * B - 0.001f)) * 1000 + cigs) * 3 + Mathf.Clamp(drinks, 0, 2);
            int k = PixelCanvas.Scale;
            if (key != statusKey || statusCanvas.Tex == null) { statusKey = key; StatusHud.Paint(statusCanvas, san, sta, cap, cigs, drinks); }
            statusScale = k;
            GUI.depth = -30;
            statusCanvas.Draw(statusMargin * k, Screen.height - (statusMargin + StatusHud.Height) * k, k);
        }

        void OnGUI()
        {
            if (Event.current.type == EventType.Repaint) DrawStatus();
            if (!showDebug || Event.current.type != EventType.Repaint) return;
            int k = DebugScale, w = Screen.width / k, h = Screen.height / k;
            if (debugDirty || k != debugScale || w != debugW || h != debugH)
            {
                debugDirty = false; debugScale = k; debugW = w; debugH = h;
                debugLog.Clear(); debugLog.AddRange(log);
                PaintDebug(debugCanvas, debugTop, debugLog, w, h);
            }
            GUI.depth = -40;
            debugCanvas.Draw(0, 0, k);
        }

        /// Draws both blocks into a transparent screen-sized canvas (tested offscreen by the preview tool).
        public static void PaintDebug(PixelCanvas c, List<(string text, Color32 col)> top, List<string> logLines, int screenW, int screenH)
        {
            const int M = 4, LH = PixelCanvas.LineH;
            c.Resize(screenW, screenH);
            c.Clear();
            var rows = new List<string>();
            int y = M, maxW = Mathf.Max(80, screenW * 52 / 100), bottom = screenH - M - LH;
            foreach (var (text, col) in top)
            {
                rows.Clear(); PixelCanvas.Wrap(text, maxW, rows);
                for (int i = 0; i < rows.Count && y <= bottom; i++, y += LH) LabelValue(c, rows[i], M, y, col, i == 0);
            }
            // log: newest at the top, right-aligned in the top-right corner, colour by what it is about
            int logW = Mathf.Max(80, screenW * 40 / 100); y = M;
            for (int i = logLines.Count - 1; i >= 0 && y <= bottom; i--)
            {
                rows.Clear(); PixelCanvas.Wrap(logLines[i], logW, rows);
                var col = LogColour(logLines[i]);
                foreach (var r in rows) { if (y > bottom) break; Shadowed(c, r, screenW - M - PixelFont.Width(r), y, col); y += LH; }
            }
            c.Apply();
        }

        /// "Label: value" -> grey label, value in the line's colour; a line without ':' is all in its colour.
        static void LabelValue(PixelCanvas c, string row, int x, int y, Color32 col, bool first)
        {
            int k = first ? row.IndexOf(": ", System.StringComparison.Ordinal) : -1;
            if (k > 0 && k < 28) { x = Shadowed(c, row.Substring(0, k + 1), x, y, DbgLabel); x += PixelFont.Width(" ") + 1; row = row.Substring(k + 2); }
            Shadowed(c, row, x, y, col);
        }

        static int Shadowed(PixelCanvas c, string s, int x, int y, Color32 col) { c.Text(s, x + 1, y + 1, DbgShadow); return c.Text(s, x, y, col); }

        public static Color32 LogColour(string line)
        {
            string l = line.ToLowerInvariant();
            if (l.Contains("right behind")) return DbgBehind;
            if (l.Contains("chase") || l.Contains("caught") || l.Contains("hit by")) return DbgDanger;
            if (l.Contains("car") || l.Contains("lamp") || l.Contains("event") || l.Contains("passer") || l.Contains("dog") || l.Contains("call")) return DbgEvent;
            if (l.Contains("spawn") || l.Contains("encounter") || l.Contains("echo") || l.Contains("step out") || l.Contains("shadow")) return DbgEncounter;
            if (l.Contains("cooldown") || l.Contains("armed")) return DbgArmed;
            return DbgValue;
        }

        void BuildDebug()
        {
            var t = debugTop; t.Clear();
            void Add(string s, Color32 c) => t.Add((s, c));
            Add($"DEBUG: dbg in the console to hide   quality {GameQuality.Current}", DbgValue);
            Add("Perf: " + PerfStats.Line(), DbgValue);
            if (player != null) Add($"Move: {player.Mode}  {player.CurrentSpeed:0.0} m/s", DbgValue);
            if (noise != null) Add($"Step noise: {noise.LastNoise:0.0}  steps {noise.StepCount}", DbgValue);
            var l = NoiseListener.Closest;
            if (l != null && player != null)
            {
                float d = Vector3.Distance(player.transform.position, l.transform.position);
                Add($"Listener: '{l.name}' {l.Level:0.0}/{l.maxLevel:0} {Meter(l.Normalized)} {d:0.0} m{(d > l.hearingRadius ? " (out of range)" : "")}", l.Normalized > 0.6f ? DbgArmed : DbgValue);
            }
            if (sanity != null) Add($"Sanity: {sanity.Value:0.0}  {sanity.CurrentRate:+0.00;-0.00;0}/s", sanity.Value < 25f ? DbgDanger : sanity.CurrentRate < -0.01f ? DbgArmed : DbgOk);
            if (stamina != null) Add($"Stamina: {stamina.Current:0}/{stamina.Max:0}{(stamina.Exhausted ? "  EXHAUSTED" : "")}", stamina.Exhausted ? DbgArmed : DbgValue);
            if (smoking != null && smoking.Phase != SmokePhase.None) Add($"Smoking: {smoking.Phase} {smoking.PhaseT:0.00}  cig {smoking.Progress01 * 100f:0}%", DbgValue);   // the burn percentage lives here only (Alexander)
            var st = StalkerAI.Instance;
            if (st != null)
            {
                var sc = st.State == StalkerState.Chase || st.State == StalkerState.Caught ? DbgDanger
                       : st.Encounter == EncounterType.RightBehind ? DbgBehind : st.Active ? DbgEncounter : DbgOk;
                Add($"Stalker: {st.State} ({st.Encounter})  {(st.Active ? st.DistanceToPlayer.ToString("0.0") + " m" : "-")}  seen {(st.IsSeen ? "YES" : "no")}", sc);
                if (st.State == StalkerState.Chase)
                    Add($"Give up: unseen {st.LosLostTimer:0.0}/{st.losLostDelay:0.0}s  chance {st.despawnChance:0%}  over {st.giveUpDistance:0} m  last {st.LastGiveUpRoll}", DbgDanger);
            }
            var dir = StalkerDirector.Instance;
            if (dir != null)
            {
                string mode = dir.useAlleyRolls ? $"rolls {dir.alleyChance:0%} within {dir.alleyRadius:0} m, cooldown {dir.CooldownLeft:0}s" : $"next roll {dir.TimeToNextRoll:0}s  chance {dir.LastChance:0%}";
                var dc = !dir.directorEnabled ? DbgLabel : dir.Suspended || dir.CooldownLeft > 0f ? DbgArmed : DbgOk;
                Add($"Director: {(dir.directorEnabled ? (dir.Suspended ? "suspended" : "on") : "OFF")}  {mode}  last {dir.LastType}", dc);
                if (dir.RightBehindArmed) Add(dir.RightBehindLine.Replace("Right Behind ARMED", "Right Behind: ARMED"), DbgBehind);
                if (!string.IsNullOrEmpty(ScriptedEncounter.DebugLine)) Add(ScriptedEncounter.DebugLine, ScriptedEncounter.DebugLine.EndsWith("done") ? DbgOk : DbgArmed);
                if (!string.IsNullOrEmpty(StalkerAI.LastRejected)) Add("Refused: " + StalkerAI.LastRejected, DbgLabel);
                if (dir.WaitUnseenTimer > 0f) Add($"Waiting ahead: unseen {dir.WaitUnseenTimer:0}/{dir.waitAheadUnseenReplace:0} s", DbgEncounter);
                foreach (var r in dir.RecentRolls) Add("  roll " + r, DbgLabel);
            }
            if (CarEvent.Instance != null) Add(CarEvent.DebugLine, CarEvent.Instance.Car != null ? (CarEvent.Instance.Car.brain.state == CarBrain.State.Braking ? DbgDanger : DbgEvent) : CarEvent.Instance.PlayerOnRoad ? DbgArmed : DbgLabel);
            var ps1 = PS1Camera.Instance;
            if (ps1 != null)
            {
                var g = ps1.GetComponent<SanityGlitch>();
                Add($"PS1: {(ps1.ps1Enabled ? "on" : "off")}  glitch {(g != null ? g.Amount : 0f):0.00}", DbgValue);
            }
        }

        static string Meter(float t)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(t * 10), 0, 10);
            return "[" + new string('#', n) + new string('.', 10 - n) + "]";
        }

        // ---------- UI helpers ----------

        Text NewText(string name, Transform parent, int size, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Outline));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font; t.fontSize = size; t.alignment = anchor; t.color = Color.white;
            t.raycastTarget = false; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
            go.GetComponent<Outline>().effectColor = new Color(0, 0, 0, 0.8f);
            return t;
        }

        static Image NewImage(string name, Transform parent, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = c; img.raycastTarget = false;
            return img;
        }

        static RectTransform NewRect(string name, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>();
            r.pivot = Vector2.zero;
            Place(r, aMin, aMax, pos, size);
            return r;
        }

        static void Place(RectTransform r, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size)
        {
            r.anchorMin = aMin; r.anchorMax = aMax; r.anchoredPosition = pos; r.sizeDelta = size;
        }
    }
}
