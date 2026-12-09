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
            log.Enqueue($"{Time.time,7:0.0}  {text}");
            while (log.Count > 8) log.Dequeue();
        }

        void Awake()
        {
            instance = this;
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

            barsRoot.gameObject.SetActive(showBars);
            if (showBars)
            {
                ApplyMeterScale();
                if (sanity != null) sanityMeter.Set(sanity.Normalized);
                if (stamina != null && stamina.baseMax > 0f)
                    staminaMeter.Set(stamina.Current / stamina.baseMax, stamina.Max / stamina.baseMax, stamina.Exhausted);
                // only rebuild the string when it changes (no garbage every frame)
                int cigKey = smoking == null ? -1 : smoking.cigarettes * 1000 + (smoking.IsSmoking ? 1 + Mathf.RoundToInt(smoking.Progress01 * 100f) : 0);
                if (cigKey != lastCigKey)
                {
                    lastCigKey = cigKey;
                    cigText.text = smoking != null
                        ? $"Cigarettes: {smoking.cigarettes}" + (smoking.IsSmoking ? $"   (smoking {smoking.Progress01 * 100f:0}%)" : $"   {Controls.Tag(Controls.Act.Smoke)} smoke")
                        : "";
                }
            }

            string prompt = interactor != null && interactor.Current != null ? interactor.Current.Prompt : "";
            if (prompt != lastPrompt) { lastPrompt = prompt; promptText.text = prompt; }

            messageTimer -= Time.deltaTime;
            float ma = Mathf.Clamp01(messageTimer);
            var mc = messageText.color;
            if (mc.a != ma) { mc.a = ma; messageText.color = mc; }   // don't dirty the canvas every frame

            debugText.gameObject.SetActive(showDebug);
            debugTimer -= Time.unscaledDeltaTime;
            if (showDebug && debugTimer <= 0f) { debugTimer = 0.25f; debugText.text = BuildDebug(); }   // 4x a second is plenty
        }
        int lastCigKey = int.MinValue; string lastPrompt; float debugTimer;

        string BuildDebug()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"<b>DEBUG</b>  (console: hud)   quality {GameQuality.Current}");
            sb.AppendLine(PerfStats.Line());
            if (player != null) sb.AppendLine($"Mode: {player.Mode}   Speed: {player.CurrentSpeed:0.0} m/s");
            if (noise != null) sb.AppendLine($"Step noise: {noise.LastNoise:0.0}   Steps: {noise.StepCount}");
            var l = NoiseListener.Closest;
            if (l != null && player != null)
            {
                float d = Vector3.Distance(player.transform.position, l.transform.position);
                sb.AppendLine($"Listener '{l.name}': {l.Level:0.0}/{l.maxLevel:0}  {Meter(l.Normalized)}  ({d:0.0} m{(d > l.hearingRadius ? ", out of range" : "")})");
            }
            if (sanity != null) sb.AppendLine($"Sanity: {sanity.Value:0.0}  rate {sanity.CurrentRate:+0.00;-0.00;0}/s");
            if (stamina != null) sb.AppendLine($"Stamina: {stamina.Current:0}/{stamina.Max:0}{(stamina.Exhausted ? "  EXHAUSTED" : "")}");
            if (smoking != null) sb.AppendLine($"Smoking: {smoking.Phase} {smoking.PhaseT:0.00}");
            var st = StalkerAI.Instance;
            if (st != null)
                sb.AppendLine($"Stalker: {st.State} ({st.Encounter})  dist {(st.Active ? st.DistanceToPlayer.ToString("0.0") + " m" : "-")}  seen: {(st.IsSeen ? "YES" : "no")}");
            if (st != null)
                sb.AppendLine($"Give up: out of his sight {(st.State == StalkerState.Chase ? st.LosLostTimer.ToString("0.0") : "-")}/{st.losLostDelay:0.0}s  chance {st.despawnChance:0%}  over {st.giveUpDistance:0} m  last roll: {st.LastGiveUpRoll}");
            var dir = StalkerDirector.Instance;
            if (dir != null)
            {
                string mode = dir.useAlleyRolls ? $"spawn point rolls {dir.alleyChance:0%} within {dir.alleyRadius:0} m, cooldown {dir.CooldownLeft:0}s" : $"legacy timer, next roll {dir.TimeToNextRoll:0}s  chance {dir.LastChance:0%}";
                sb.AppendLine($"Director: {(dir.directorEnabled ? (dir.Suspended ? "suspended (scripted)" : "on") : "OFF")}  {mode}  last: {dir.LastType}");
                if (!string.IsNullOrEmpty(ScriptedEncounter.DebugLine)) sb.AppendLine(ScriptedEncounter.DebugLine);
                if (!string.IsNullOrEmpty(StalkerAI.LastRejected)) sb.AppendLine("Spawn refused: " + StalkerAI.LastRejected);
                if (dir.WaitUnseenTimer > 0f) sb.AppendLine($"Waiting ahead: unseen {dir.WaitUnseenTimer:0}/{dir.waitAheadUnseenReplace:0} s");
                foreach (var r in dir.RecentRolls) sb.AppendLine("  roll " + r);
            }
            if (st != null || dir != null) sb.AppendLine("Console (^ key): spawn [glimpse|deeper|emerge]  chase  despawn  reset  director  help");
            var ps1 = PS1Camera.Instance;
            if (ps1 != null)
            {
                var g = ps1.GetComponent<SanityGlitch>();
                sb.AppendLine($"PS1: {(ps1.ps1Enabled ? "on" : "off")} (ps1)   Glitch: {(g != null ? g.Amount : 0f):0.00}");
            }
            sb.AppendLine();
            foreach (var line in log) sb.AppendLine(line);
            return sb.ToString();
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
